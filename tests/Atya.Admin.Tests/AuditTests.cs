using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using Atya.Admin.Access;
using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.Identity;
using Atya.Admin.Modules;
using Atya.Admin.Settings;
using Atya.Admin.Users;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Atya.Admin.Tests;

/// <summary>Unit tests that need no database.</summary>
public sealed class AuditPipelineTests
{
    [Fact]
    public void The_context_limits_what_it_keeps_and_snapshots_values()
    {
        var context = new AdminAuditContext();

        context.Target("user", new string('i', 1000), new string('l', 1000));
        context.Note(new string('n', 5000));
        context.Change("big", null, new string('x', 5000));
        context.Change("list", null, new List<string> { "a", "b" });
        context.Change("flag", false, true);

        context.TargetId!.Length.Should().Be(AdminAuditContext.MaxIdLength);
        context.TargetLabel!.Length.Should().Be(AdminAuditContext.MaxLabelLength);
        context.NoteText!.Length.Should().Be(AdminAuditContext.MaxNoteLength);
        context.Changes.Should().HaveCount(3);
        context.Changes[0].Old.ValueKind.Should().Be(JsonValueKind.Null);
        context.Changes[0].New.GetString()!.Length.Should().Be(AdminAuditContext.MaxValueLength);
        context.Changes[1].New.GetArrayLength().Should().Be(2);
        context.Changes[2].Old.ValueKind.Should().Be(JsonValueKind.False);
        context.Changes[2].New.ValueKind.Should().Be(JsonValueKind.True);
    }

    [Fact]
    public void An_actor_override_wins_even_when_it_has_no_id()
    {
        var context = new AdminAuditContext();
        context.ActorOverridden.Should().BeFalse();

        context.Actor(null, "someone@example.test");

        context.ActorOverridden.Should().BeTrue();
        context.ActorId.Should().BeNull();
        context.ActorEmail.Should().Be("someone@example.test");
    }

    [Theory]
    [InlineData(200)]
    [InlineData(204)]
    [InlineData(400)]
    [InlineData(404)]
    public void The_status_code_is_read_from_the_endpoint_result_even_inside_Results_unions(int status)
    {
        var http = new DefaultHttpContext();
        IResult inner = Results.StatusCode(status);

        AdminAuditFilter.StatusOf(inner, http).Should().Be(status);
        AdminAuditFilter.StatusOf(Results.Problem(statusCode: status), http).Should().Be(status);
    }

    [Fact]
    public void Every_state_changing_endpoint_of_the_demo_modules_is_audited_and_startup_validation_passes()
    {
        // No database needed: only the endpoints are mapped, nothing is started.
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Admin"] = "Host=unused;Database=unused" });
        builder.Services.AddAtyaAdmin(admin => admin
            .AddModule<Atya.Admin.SystemInfo.SystemInfoModule>()
            .AddModule<UsersModule>()
            .AddModule<AccessModule>()
            .AddModule<SettingsModule>()
            .AddModule<AuditModule>()
            .AddModule<Atya.Admin.Email.EmailModule>());
        using WebApplication app = builder.Build();
        app.MapAtyaAdmin();
        var endpoints = new CompositeEndpointDataSource(((IEndpointRouteBuilder)app).DataSources);
        IAdminManifest manifest = app.Services.GetRequiredService<IAdminManifest>();

        Action validate = () => AdminEndpointValidator.Validate(endpoints, AdminEndpointRouteBuilderExtensions.ApiPrefix, manifest.Permissions.Select(p => p.Name).ToList());

        validate.Should().NotThrow();
        string[] actions = endpoints.Endpoints.Select(e => e.Metadata.GetMetadata<AdminAuditAction>()?.Name).OfType<string>().ToArray();
        actions.Should().BeEquivalentTo(
        [
            "auth.login", "auth.login.two-factor", "auth.login.passkey", "auth.login.passkey.options", "auth.logout",
            "auth.invitation.check", "auth.invitation.accept", "auth.password.forgot", "auth.password.reset", "auth.email.confirm", "account.email.send-verification",
            "account.profile", "account.change-password", "account.sign-out-others", "account.sessions.revoke",
            "account.two-factor.setup", "account.two-factor.enable", "account.two-factor.disable", "account.two-factor.recovery-codes", "account.two-factor.forget-browser",
            "account.passkeys.creation-options", "account.passkeys.add", "account.passkeys.rename", "account.passkeys.remove",
            "users.invite", "users.invite.resend", "users.invite.revoke", "users.email.send-verification",
            "users.create", "users.update", "users.delete", "users.disable", "users.enable", "users.reset-password", "users.revoke-sessions", "users.unlock", "users.profile.update", "users.profile.self-update",
            "users.account.update", "users.claims.add", "users.claims.replace", "users.claims.remove", "users.passkeys.remove", "users.sessions.revoke",
            "access.roles.create", "access.roles.update", "access.roles.delete", "access.roles.duplicate", "access.users.roles.update",
            "settings.update", "settings.reset",
            "email.test", "email.templates.update", "email.templates.reset", "email.templates.test",
        ]);
        AuditEndpoints.ActionNames(endpoints).Should().Equal(actions.Order(StringComparer.Ordinal));
        app.Services.GetRequiredService<IAdminAuditLog>().Should().BeOfType<DatabaseAdminAuditLog>();
    }

    [Fact]
    public async Task The_filter_records_every_outcome_once_and_only_for_audited_endpoints()
    {
        var recorded = new List<AdminAuditEntry>();
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton<IAdminAuditLog>(new CapturingAuditLog(recorded));
        builder.Services.AddScoped<IAdminAuditContext, AdminAuditContext>();
        builder.Services.AddSingleton(TimeProvider.System);
        await using WebApplication app = builder.Build();
        RouteGroupBuilder group = app.MapGroup("/api").AddEndpointFilter<AdminAuditFilter>().WithMetadata(new AdminModuleEndpointMetadata("orders"));
        group.MapPost("/ok", (IAdminAuditContext audit) =>
        {
            audit.Target("order", "o-1", "Order 1");
            audit.Change("status", "open", "closed");
            audit.Note("Closed");
            return Results.Ok(new { fine = true });
        }).Audited("orders.close");
        group.MapPost("/bad", (IAdminAuditContext audit) =>
        {
            audit.Target("order", "o-2", null);
            return Results.Problem(statusCode: 409);
        }).Audited("orders.reopen");
        group.MapPost("/boom", (IAdminAuditContext audit) =>
        {
            audit.Target("order", "o-3", null);
            throw new InvalidOperationException("boom");
#pragma warning disable CS0162 // the lambda needs a result type
            return Results.Ok();
#pragma warning restore CS0162
        }).Audited("orders.explode");
        group.MapPost("/read-only-name", () => Results.Ok());
        await app.StartAsync(Ct);
        using HttpClient client = app.GetTestClient();
        client.DefaultRequestHeaders.UserAgent.ParseAdd("unit-test/1.0");

        (await client.PostAsync(new Uri("/api/ok", UriKind.Relative), null, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.PostAsync(new Uri("/api/bad", UriKind.Relative), null, Ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        Func<Task> boom = async () => await client.PostAsync(new Uri("/api/boom", UriKind.Relative), null, Ct); // the test server surfaces the exception
        await boom.Should().ThrowAsync<InvalidOperationException>().WithMessage("boom");
        (await client.PostAsync(new Uri("/api/read-only-name", UriKind.Relative), null, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        recorded.Select(e => e.Action).Should().Equal("orders.close", "orders.reopen", "orders.explode");
        recorded.Select(e => e.Outcome).Should().Equal("succeeded", "failed", "failed");
        recorded.Select(e => e.StatusCode).Should().Equal(200, 409, 500);
        recorded.Should().OnlyContain(e => e.ModuleId == "orders" && e.UserAgent == "unit-test/1.0" && e.TraceId != null && e.ActorId == null);
        recorded[0].TargetType.Should().Be("order");
        recorded[0].TargetId.Should().Be("o-1");
        recorded[0].TargetLabel.Should().Be("Order 1");
        recorded[0].Note.Should().Be("Closed");
        recorded[0].Changes.Should().ContainSingle().Which.Field.Should().Be("status");
        recorded[1].Changes.Should().BeNull();
        recorded[2].TargetId.Should().Be("o-3");
    }

    private sealed class CapturingAuditLog(List<AdminAuditEntry> entries) : IAdminAuditLog
    {
        public ValueTask RecordAsync(AdminAuditEntry entry, CancellationToken cancellationToken = default)
        {
            entries.Add(entry);
            return ValueTask.CompletedTask;
        }
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Forbid_and_plain_values_have_a_status_too()
    {
        var http = new DefaultHttpContext();

        AdminAuditFilter.StatusOf(Results.Forbid(), http).Should().Be(403);
        AdminAuditFilter.StatusOf(new { Any = 1 }, http).Should().Be(200);
        AdminAuditFilter.StatusOf(null, http).Should().Be(200);
    }
}

[Collection(PostgresGroup.Name)]
public sealed partial class AuditTests(PostgresFixture postgres)
{
    private const string AdminEmail = "admin@example.test";
    private const string Password = "correct-horse-battery";

    private static readonly Uri Login = new("/api/admin/auth/login", UriKind.Relative);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Uri Url(string path = "") => new("/api/admin/audit" + path, UriKind.Relative);

    [Fact]
    public async Task Startup_creates_the_audit_schema_with_one_table_and_four_indexes()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory factory = CreateHost(connectionString);
        factory.CreateClient().Dispose();

        List<string> tables = await QueryStringsAsync(connectionString, "SELECT table_name FROM information_schema.tables WHERE table_schema = 'audit' ORDER BY table_name");
        List<string> indexes = await QueryStringsAsync(connectionString, "SELECT indexname FROM pg_indexes WHERE schemaname = 'audit' AND tablename = 'audit_entries' AND indexname NOT LIKE 'PK_%' ORDER BY indexname");
        List<string> columns = await QueryStringsAsync(connectionString, "SELECT column_name || ':' || data_type FROM information_schema.columns WHERE table_schema = 'audit' AND table_name = 'audit_entries' ORDER BY ordinal_position");

        tables.Should().BeEquivalentTo("__ef_migrations_history", "audit_entries"); // collation decides the order, so compare as a set
        indexes.Should().BeEquivalentTo("ix_audit_entries_action", "ix_audit_entries_actor_id", "ix_audit_entries_occurred_at", "ix_audit_entries_target");
        columns.Should().Equal(
            "id:bigint",
            "occurred_at:timestamp with time zone",
            "action:text",
            "module_id:text",
            "outcome:text",
            "status_code:integer",
            "actor_id:uuid",
            "actor_email:text",
            "target_type:text",
            "target_id:text",
            "target_label:text",
            "changes:jsonb",
            "note:text",
            "ip:text",
            "user_agent:text",
            "trace_id:text");
    }

    [Fact]
    public async Task Every_audited_endpoint_records_exactly_one_entry_whatever_the_outcome()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory factory = CreateHost(connectionString);
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        List<(string Action, string Method, string Path)> endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<AdminAuditAction>() is not null)
            .Select(e => (
                e.Metadata.GetMetadata<AdminAuditAction>()!.Name,
                (e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["POST"]).Single(),
                RouteParameter().Replace(e.RoutePattern.RawText!, match => match.Value.Contains(":guid", StringComparison.Ordinal) ? Guid.NewGuid().ToString() : "unknown-key")))
            .OrderBy(e => e.Item1 == "auth.logout") // signing out ends the session, so it goes last
            .ToList();

        endpoints.Should().NotBeEmpty();
        endpoints.Select(e => e.Action).Should().OnlyHaveUniqueItems();
        endpoints.Select(e => e.Action).Should().Contain(["auth.login", "auth.logout", "account.profile", "users.disable", "access.roles.update", "settings.update"]);

        // The sign-in above wrote one entry already.
        long before = await CountAsync(connectionString, "action <> 'auth.login'");
        before.Should().Be(0);

        foreach ((string action, string method, string path) in endpoints)
        {
            long calls = await CountAsync(connectionString, "action = @p", action);
            using var request = new HttpRequestMessage(new HttpMethod(method), path) { Content = JsonContent.Create(new { }) };
            using HttpResponseMessage response = await admin.SendAsync(request, Ct);
            response.StatusCode.Should().NotBe(HttpStatusCode.Forbidden, $"{action} is called by a super-admin");
            response.StatusCode.Should().NotBe(HttpStatusCode.Unauthorized, $"{action} is called by a signed-in user");

            (await CountAsync(connectionString, "action = @p", action)).Should().Be(calls + 1, $"{method} {path} ({action}) must record exactly one entry");
        }

        long total = await CountAsync(connectionString, "true");
        total.Should().Be(endpoints.Count + 1, "every audited endpoint was called once, plus the sign-in of the test");
    }

    [Fact]
    public async Task Sign_in_records_the_attempted_email_and_the_actor_only_on_success()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory factory = CreateHost(connectionString);
        using HttpClient anonymous = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        anonymous.DefaultRequestHeaders.Add("X-Atya-Admin", "1");

        HttpResponseMessage unknown = await anonymous.PostAsJsonAsync(Login, new LoginRequest("nobody@example.test", "wrong-password-xyz"), Ct);
        HttpResponseMessage wrong = await anonymous.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, "wrong-password-abc"), Ct);
        HttpResponseMessage right = await anonymous.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, Password), Ct);
        unknown.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        wrong.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        right.StatusCode.Should().Be(HttpStatusCode.OK);

        AdminPagedResult<AuditEntryResponse> page = (await anonymous.GetFromJsonAsync<AdminPagedResult<AuditEntryResponse>>(Url("?action=auth.login"), Ct))!;

        page.Items.Should().HaveCount(3);
        AuditEntryResponse success = page.Items[0];
        success.Outcome.Should().Be("succeeded");
        success.StatusCode.Should().Be(200);
        success.ActorEmail.Should().Be(AdminEmail);
        success.ActorId.Should().NotBeNull();
        success.TargetType.Should().Be("user");
        success.TargetId.Should().Be(success.ActorId.ToString());
        success.ModuleId.Should().BeNull();
        success.TraceId.Should().NotBeNullOrEmpty();
        success.OccurredAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5));

        AuditEntryResponse wrongPassword = page.Items[1];
        wrongPassword.Outcome.Should().Be("failed");
        wrongPassword.StatusCode.Should().Be(401);
        wrongPassword.ActorId.Should().BeNull("nobody is signed in");
        wrongPassword.ActorEmail.Should().Be(AdminEmail);

        AuditEntryResponse unknownEmail = page.Items[2];
        unknownEmail.Outcome.Should().Be("failed");
        unknownEmail.ActorId.Should().BeNull();
        unknownEmail.ActorEmail.Should().Be("nobody@example.test");
        unknownEmail.TargetLabel.Should().Be("nobody@example.test");
        unknownEmail.TargetId.Should().BeNull();
    }

    [Fact]
    public async Task No_entry_ever_contains_an_invitation_reset_or_confirmation_token_or_link()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        var sender = new CapturingEmailSender();
        await using DemoHostFactory factory = CreateHost(connectionString, services =>
        {
            services.RemoveAll<Atya.Admin.Email.IAdminEmailSender>();
            services.AddSingleton<Atya.Admin.Email.IAdminEmailSender>(sender);
        });
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        using HttpClient anonymous = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        anonymous.DefaultRequestHeaders.Add("X-Atya-Admin", "1");
        const string acceptedPassword = "sunrise-over-the-hills-42";
        const string resetPassword = "reset-link-secret-passphrase-8";

        // Invitation: invite, check, accept.
        HttpResponseMessage invite = await admin.PostAsJsonAsync(new Uri("/api/admin/users/invite", UriKind.Relative), new InviteUserRequest("newbie@example.test", "Newbie Person", null), Ct);
        invite.StatusCode.Should().Be(HttpStatusCode.Created);
        Guid id = (await invite.Content.ReadFromJsonAsync<UserResponse>(Ct))!.Id;
        Atya.Admin.Email.AdminEmail invitation = sender.Of("admin.invitation").Single();
        (string userId, string inviteToken) = CapturingEmailSender.Link(invitation);
        await anonymous.PostAsJsonAsync(new Uri("/api/admin/auth/invitation/check", UriKind.Relative), new InvitationCheckRequest(userId, inviteToken), Ct);
        (await anonymous.PostAsJsonAsync(new Uri("/api/admin/auth/invitation/accept", UriKind.Relative), new AcceptInvitationRequest(userId, inviteToken, acceptedPassword), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Password reset: forgot (a known and an unknown address), reset.
        await anonymous.PostAsJsonAsync(new Uri("/api/admin/auth/password/forgot", UriKind.Relative), new ForgotPasswordRequest("nobody@example.test"), Ct);
        await anonymous.PostAsJsonAsync(new Uri("/api/admin/auth/password/forgot", UriKind.Relative), new ForgotPasswordRequest("newbie@example.test"), Ct);
        Atya.Admin.Email.AdminEmail resetMail = sender.Of("admin.password-reset").Single();
        (string _, string resetToken) = CapturingEmailSender.Link(resetMail);
        (await anonymous.PostAsJsonAsync(new Uri("/api/admin/auth/password/reset", UriKind.Relative), new ResetPasswordWithTokenRequest(userId, resetToken, resetPassword), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Email verification: an administrator changes the address, the new address confirms.
        (await admin.PutAsJsonAsync(new Uri("/api/admin/users/" + id, UriKind.Relative), new UpdateUserRequest("newbie.new@example.test", "Newbie Person"), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        Atya.Admin.Email.AdminEmail verification = sender.Of("admin.email-verification").Single();
        (string _, string confirmToken) = CapturingEmailSender.Link(verification);
        (await anonymous.PostAsJsonAsync(new Uri("/api/admin/auth/email/confirm", UriKind.Relative), new ConfirmEmailRequest(userId, confirmToken), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        foreach (string secret in new[] { inviteToken, resetToken, confirmToken, invitation.Values["link"], resetMail.Values["link"], verification.Values["link"], Uri.EscapeDataString(inviteToken), Uri.EscapeDataString(resetToken), Uri.EscapeDataString(confirmToken), acceptedPassword, resetPassword })
        {
            (await CountMatchingAsync(connectionString, secret)).Should().Be(0, "the audit log must never contain a one-time token, link or password");
        }

        (await CountAsync(connectionString, "action = 'auth.invitation.accept' AND outcome = 'succeeded'")).Should().Be(1);
        (await CountAsync(connectionString, "action = 'auth.password.reset' AND outcome = 'succeeded'")).Should().Be(1);
        (await CountAsync(connectionString, "action = 'auth.email.confirm' AND outcome = 'succeeded'")).Should().Be(1);
        (await CountAsync(connectionString, "action = 'users.invite' AND outcome = 'succeeded'")).Should().Be(1);
        (await CountAsync(connectionString, "action = 'auth.password.forgot'")).Should().Be(2);
        (await CountAsync(connectionString, "action = 'auth.password.forgot' AND target_id IS NOT NULL")).Should().Be(1, "only an existing user is recorded as the target");
    }

    [Fact]
    public async Task No_entry_ever_contains_a_password()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory factory = CreateHost(connectionString);
        using HttpClient anonymous = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        anonymous.DefaultRequestHeaders.Add("X-Atya-Admin", "1");
        const string wrong = "wrong-password-xyz";
        const string created = "created-user-secret-1";
        const string reset = "reset-by-admin-secret-2";
        const string changedFrom = "first-own-secret-3";
        const string changedTo = "second-own-secret-4";

        await anonymous.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, wrong), Ct);
        (await anonymous.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, Password), Ct)).EnsureSuccessStatusCode();

        HttpResponseMessage create = await anonymous.PostAsJsonAsync(new Uri("/api/admin/users", UriKind.Relative), new CreateUserRequest("holder@example.test", "Holder", created), Ct);
        create.StatusCode.Should().Be(HttpStatusCode.Created);
        Guid id = (await create.Content.ReadFromJsonAsync<UserResponse>(Ct))!.Id;
        (await anonymous.PostAsJsonAsync(new Uri($"/api/admin/users/{id}/reset-password", UriKind.Relative), new ResetPasswordRequest(reset), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        using HttpClient own = await SignInAsync(factory, "holder@example.test", reset);
        await own.PostAsJsonAsync(new Uri("/api/admin/account/change-password", UriKind.Relative), new ChangePasswordRequest(changedFrom, changedTo), Ct); // wrong current password
        (await own.PostAsJsonAsync(new Uri("/api/admin/account/change-password", UriKind.Relative), new ChangePasswordRequest(reset, changedTo), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await CountAsync(connectionString, "action = 'account.change-password'")).Should().Be(2);
        foreach (string secret in new[] { wrong, Password, created, reset, changedFrom, changedTo })
        {
            (await CountMatchingAsync(connectionString, secret)).Should().Be(0, "the audit log must never contain a password");
        }

        AuditEntryResponse resetEntry = (await anonymous.GetFromJsonAsync<AdminPagedResult<AuditEntryResponse>>(Url("?action=users.reset-password"), Ct))!.Items.Single();
        resetEntry.Note.Should().Be("Password reset by an administrator");
        resetEntry.Changes.Should().BeNull();
    }

    [Fact]
    public async Task Users_actions_record_the_target_and_what_changed()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        HttpResponseMessage create = await admin.PostAsJsonAsync(new Uri("/api/admin/users", UriKind.Relative), new CreateUserRequest("old@example.test", "Old Name", "created-user-secret-1"), Ct);
        UserResponse user = (await create.Content.ReadFromJsonAsync<UserResponse>(Ct))!;

        (await admin.PutAsJsonAsync(new Uri($"/api/admin/users/{user.Id}", UriKind.Relative), new UpdateUserRequest("new@example.test", "New Name"), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await admin.PostAsync(new Uri($"/api/admin/users/{user.Id}/disable", UriKind.Relative), null, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        AuditEntryResponse created = await SingleAsync(admin, "users.create");
        created.Outcome.Should().Be("succeeded");
        created.StatusCode.Should().Be(201);
        created.ModuleId.Should().Be("users");
        created.TargetType.Should().Be("user");
        created.TargetId.Should().Be(user.Id.ToString());
        created.TargetLabel.Should().Be("old@example.test");

        AuditEntryResponse updated = await SingleAsync(admin, "users.update");
        updated.ActorEmail.Should().Be(AdminEmail);
        updated.TargetId.Should().Be(user.Id.ToString());
        updated.TargetLabel.Should().Be("new@example.test");
        ChangesOf(updated).Should().Equal(
            ("email", "old@example.test", "new@example.test"),
            ("displayName", "Old Name", "New Name"));

        AuditEntryResponse disabled = await SingleAsync(admin, "users.disable");
        disabled.Outcome.Should().Be("succeeded");
        disabled.TargetId.Should().Be(user.Id.ToString());
        disabled.TargetLabel.Should().Be("new@example.test");
        FieldsOf(disabled).Should().Equal("isDisabled");
        ChangeValue(disabled, "isDisabled", "old").GetBoolean().Should().BeFalse();
        ChangeValue(disabled, "isDisabled", "new").GetBoolean().Should().BeTrue();

        // Everything about the user is one query away.
        AdminPagedResult<AuditEntryResponse> forUser = await GetPageAsync(admin, $"?targetType=user&targetId={user.Id}");
        forUser.Items.Select(e => e.Action).Should().Equal("users.disable", "users.update", "users.create");
    }

    [Fact]
    public async Task Failed_requests_are_recorded_with_their_status_and_the_target()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        Guid adminId = (await admin.GetFromJsonAsync<CurrentUserResponse>(new Uri("/api/admin/auth/me", UriKind.Relative), Ct))!.Id;

        (await admin.PostAsync(new Uri($"/api/admin/users/{adminId}/disable", UriKind.Relative), null, Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await admin.PostAsync(new Uri($"/api/admin/users/{Guid.NewGuid()}/disable", UriKind.Relative), null, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        AuditEntryResponse[] entries = (await GetPageAsync(admin, "?action=users.disable")).Items.ToArray();

        entries.Should().HaveCount(2);
        entries.Should().OnlyContain(e => e.Outcome == "failed");
        entries.Select(e => e.StatusCode).Should().Equal(404, 400);
        entries[0].TargetId.Should().BeNull("the user does not exist");
        entries[1].TargetId.Should().Be(adminId.ToString());
        entries[1].Changes.Should().BeNull();
    }

    [Fact]
    public async Task Role_and_assignment_actions_record_what_was_added_and_removed()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        Guid userId = (await (await admin.PostAsJsonAsync(new Uri("/api/admin/users", UriKind.Relative), new CreateUserRequest("member@example.test", "Member", "rotating-pass-phrase-1"), Ct)).Content.ReadFromJsonAsync<UserResponse>(Ct))!.Id;

        HttpResponseMessage createRole = await admin.PostAsJsonAsync(new Uri("/api/admin/access/roles", UriKind.Relative), new CreateRoleRequest("Auditors", [UsersModule.ReadPermission]), Ct);
        createRole.StatusCode.Should().Be(HttpStatusCode.Created);
        RoleResponse role = (await createRole.Content.ReadFromJsonAsync<RoleResponse>(Ct))!;

        HttpResponseMessage update = await admin.PutAsJsonAsync(
            new Uri($"/api/admin/access/roles/{role.Id}", UriKind.Relative),
            new UpdateRoleRequest("Audit readers", [AuditModule.ReadPermission], role.ConcurrencyStamp),
            Ct);
        update.StatusCode.Should().Be(HttpStatusCode.OK);

        HttpResponseMessage assign = await admin.PutAsJsonAsync(new Uri($"/api/admin/access/users/{userId}/roles", UriKind.Relative), new SetUserRolesRequest([role.Id]), Ct);
        assign.StatusCode.Should().Be(HttpStatusCode.OK);
        HttpResponseMessage unassign = await admin.PutAsJsonAsync(new Uri($"/api/admin/access/users/{userId}/roles", UriKind.Relative), new SetUserRolesRequest([]), Ct);
        unassign.StatusCode.Should().Be(HttpStatusCode.OK);

        AuditEntryResponse roleCreated = await SingleAsync(admin, "access.roles.create");
        roleCreated.TargetType.Should().Be("role");
        roleCreated.TargetId.Should().Be(role.Id.ToString());
        roleCreated.TargetLabel.Should().Be("Auditors");
        roleCreated.ModuleId.Should().Be("access");

        AuditEntryResponse roleUpdated = await SingleAsync(admin, "access.roles.update");
        roleUpdated.TargetType.Should().Be("role");
        roleUpdated.TargetId.Should().Be(role.Id.ToString());
        roleUpdated.TargetLabel.Should().Be("Audit readers");
        FieldsOf(roleUpdated).Should().BeEquivalentTo("name", "permissionsAdded", "permissionsRemoved");
        ChangeValue(roleUpdated, "name", "old").GetString().Should().Be("Auditors");
        ChangeValue(roleUpdated, "name", "new").GetString().Should().Be("Audit readers");
        ChangeValue(roleUpdated, "permissionsAdded", "new").EnumerateArray().Select(e => e.GetString()).Should().Equal(AuditModule.ReadPermission);
        ChangeValue(roleUpdated, "permissionsRemoved", "new").EnumerateArray().Select(e => e.GetString()).Should().Equal(UsersModule.ReadPermission);

        AuditEntryResponse[] assignments = (await GetPageAsync(admin, "?action=access.users.roles.update")).Items.ToArray();
        assignments.Should().HaveCount(2);
        assignments[1].TargetType.Should().Be("user");
        assignments[1].TargetId.Should().Be(userId.ToString());
        assignments[1].TargetLabel.Should().Be("member@example.test");
        FieldsOf(assignments[1]).Should().Equal("rolesAdded");
        ChangeValue(assignments[1], "rolesAdded", "new").EnumerateArray().Select(e => e.GetString()).Should().Equal("Audit readers");
        FieldsOf(assignments[0]).Should().Equal("rolesRemoved");
        ChangeValue(assignments[0], "rolesRemoved", "new").EnumerateArray().Select(e => e.GetString()).Should().Equal("Audit readers");
    }

    [Fact]
    public async Task Settings_updates_record_the_old_and_new_value()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        Uri url = new($"/api/admin/settings/{UsersModule.DefaultPageSizeSetting}", UriKind.Relative);

        HttpResponseMessage save = await admin.PutAsJsonAsync(url, new { value = 30, version = 0 }, Ct);
        save.StatusCode.Should().Be(HttpStatusCode.OK);
        HttpResponseMessage conflict = await admin.PutAsJsonAsync(url, new { value = 40, version = 0 }, Ct);
        conflict.StatusCode.Should().Be(HttpStatusCode.Conflict);

        AuditEntryResponse[] entries = (await GetPageAsync(admin, "?action=settings.update")).Items.ToArray();

        entries.Should().HaveCount(2);
        entries[0].Outcome.Should().Be("failed");
        entries[0].StatusCode.Should().Be(409);
        entries[0].Changes.Should().BeNull();
        AuditEntryResponse saved = entries[1];
        saved.ModuleId.Should().Be("settings");
        saved.TargetType.Should().Be("setting");
        saved.TargetId.Should().Be(UsersModule.DefaultPageSizeSetting);
        saved.TargetLabel.Should().Be("Default page size");
        ChangeValue(saved, "value", "old").GetInt64().Should().Be(20);
        ChangeValue(saved, "value", "new").GetInt64().Should().Be(30);

        HttpResponseMessage reset = await admin.PostAsJsonAsync(new Uri(url + "/reset", UriKind.Relative), new { version = 1 }, Ct);
        reset.StatusCode.Should().Be(HttpStatusCode.OK);
        AuditEntryResponse resetEntry = await SingleAsync(admin, "settings.reset");
        ChangeValue(resetEntry, "value", "old").GetInt64().Should().Be(30);
        ChangeValue(resetEntry, "value", "new").GetInt64().Should().Be(20);
    }

    [Fact]
    public async Task Account_actions_are_recorded_for_the_signed_in_user()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        (await admin.PutAsJsonAsync(new Uri("/api/admin/account/profile", UriKind.Relative), new UpdateProfileRequest("Renamed"), Ct)).EnsureSuccessStatusCode();
        (await admin.PostAsync(new Uri("/api/admin/account/sign-out-others", UriKind.Relative), null, Ct)).EnsureSuccessStatusCode();
        (await admin.PostAsync(new Uri("/api/admin/auth/logout", UriKind.Relative), null, Ct)).EnsureSuccessStatusCode();
        using HttpClient again = await SignInAsync(factory, AdminEmail);

        AuditEntryResponse profile = await SingleAsync(again, "account.profile");
        profile.ActorEmail.Should().Be(AdminEmail);
        profile.ModuleId.Should().BeNull();
        ChangeValue(profile, "displayName", "new").GetString().Should().Be("Renamed");

        AuditEntryResponse signOut = await SingleAsync(again, "account.sign-out-others");
        signOut.Note.Should().NotBeNullOrEmpty();

        AuditEntryResponse logout = await SingleAsync(again, "auth.logout");
        logout.ActorEmail.Should().Be(AdminEmail);
        logout.ActorId.Should().NotBeNull();
        logout.StatusCode.Should().Be(204);
    }

    [Fact]
    public async Task Entries_carry_the_user_agent_cut_to_512_characters_and_the_request_origin()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        using var request = new HttpRequestMessage(HttpMethod.Put, new Uri("/api/admin/account/profile", UriKind.Relative)) { Content = JsonContent.Create(new UpdateProfileRequest("Agent Test")) };
        request.Headers.TryAddWithoutValidation("User-Agent", new string('u', 700));

        (await admin.SendAsync(request, Ct)).EnsureSuccessStatusCode();

        AuditEntryResponse entry = await SingleAsync(admin, "account.profile");
        entry.UserAgent.Should().Be(new string('u', 512));
        entry.TraceId.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task A_failing_audit_log_never_fails_the_request()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory factory = CreateHost(connectionString, services =>
        {
            services.RemoveAll<IAdminAuditLog>();
            services.AddSingleton<IAdminAuditLog, ThrowingAuditLog>();
        });
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        HttpResponseMessage response = await admin.PutAsJsonAsync(new Uri("/api/admin/account/profile", UriKind.Relative), new UpdateProfileRequest("Still works"), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        ThrowingAuditLog.Calls.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task List_filters_pages_and_orders_newest_first()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        IAdminAuditLog log = factory.Services.GetRequiredService<IAdminAuditLog>();
        DateTimeOffset t0 = new(2030, 1, 10, 12, 0, 0, TimeSpan.Zero);
        Guid alice = Guid.NewGuid();
        Guid bob = Guid.NewGuid();
        await log.RecordAsync(Entry(t0.AddMinutes(1), "test.alpha", "succeeded", 200, alice, "alice@example.test", "user", "u-1", "Carol Smith"), Ct);
        await log.RecordAsync(Entry(t0.AddMinutes(2), "test.beta", "failed", 400, bob, "bob@example.test", "user", "u-2", "Dave Jones"), Ct);
        await log.RecordAsync(Entry(t0.AddMinutes(3), "test.alpha", "failed", 404, alice, "alice@example.test", "role", "r-1", "Support_Team"), Ct);
        await log.RecordAsync(Entry(t0.AddMinutes(4), "test.gamma", "succeeded", 204, null, null, null, null, null), Ct);
        await log.RecordAsync(Entry(t0.AddMinutes(5), "test.alpha", "succeeded", 200, bob, "bob@example.test", "user", "u-1", "Carol Smith"), Ct);

        AdminPagedResult<AuditEntryResponse> all = await GetPageAsync(admin, "?search=test.&pageSize=200");
        all.Items.Select(e => e.Action).Should().Equal("test.alpha", "test.gamma", "test.alpha", "test.beta", "test.alpha");
        all.Items.Select(e => e.OccurredAt).Should().BeInDescendingOrder();
        all.TotalCount.Should().Be(5);
        all.TotalPages.Should().Be(1);

        AdminPagedResult<AuditEntryResponse> page2 = await GetPageAsync(admin, "?search=test.&pageSize=2&page=2");
        page2.PageNumber.Should().Be(2);
        page2.PageSize.Should().Be(2);
        page2.TotalCount.Should().Be(5);
        page2.TotalPages.Should().Be(3);
        page2.Items.Select(e => e.Action).Should().Equal("test.alpha", "test.beta");
        (await GetPageAsync(admin, "?search=test.&pageSize=2&page=4")).Items.Should().BeEmpty();

        (await GetPageAsync(admin, "?action=test.alpha")).TotalCount.Should().Be(3);
        (await GetPageAsync(admin, "?action=test.alpha&outcome=failed")).Items.Should().ContainSingle().Which.StatusCode.Should().Be(404);
        (await GetPageAsync(admin, $"?search=test.&actorId={alice}")).TotalCount.Should().Be(2);
        (await GetPageAsync(admin, "?targetType=user&targetId=u-1")).TotalCount.Should().Be(2);
        (await GetPageAsync(admin, "?targetType=role")).TotalCount.Should().Be(1);
        (await GetPageAsync(admin, "?search=ALICE@EXAMPLE")).TotalCount.Should().Be(2);
        (await GetPageAsync(admin, "?search=carol")).TotalCount.Should().Be(2);
        (await GetPageAsync(admin, "?search=TEST.GAMMA")).TotalCount.Should().Be(1);
        (await GetPageAsync(admin, "?search=support_team")).TotalCount.Should().Be(1);
        (await GetPageAsync(admin, "?search=support%25team")).TotalCount.Should().Be(0, "% is not a wildcard");
        (await GetPageAsync(admin, "?search=support-team")).TotalCount.Should().Be(0);

        string from = Uri.EscapeDataString(t0.AddMinutes(2).ToString("O"));
        string to = Uri.EscapeDataString(t0.AddMinutes(4).ToString("O"));
        (await GetPageAsync(admin, $"?action=test.beta&from={from}&to={to}")).TotalCount.Should().Be(1);
        AdminPagedResult<AuditEntryResponse> window = await GetPageAsync(admin, $"?search=test.&from={from}&to={to}");
        window.Items.Select(e => e.Action).Should().Equal("test.gamma", "test.alpha", "test.beta");
        (await GetPageAsync(admin, $"?search=test.&from={to}")).Items.Select(e => e.Action).Should().Equal("test.alpha", "test.gamma");

        AuditEntryResponse first = all.Items[2];
        AuditEntryResponse fetched = (await admin.GetFromJsonAsync<AuditEntryResponse>(Url("/" + first.Id), Ct))!;
        fetched.Id.Should().Be(first.Id);
        fetched.Action.Should().Be(first.Action);
        fetched.OccurredAt.Should().Be(first.OccurredAt);
        fetched.ActorEmail.Should().Be("alice@example.test");
        fetched.Changes!.Value[0].GetProperty("field").GetString().Should().Be("flag");
    }

    [Fact]
    public async Task Invalid_queries_return_400_with_field_errors_and_unknown_ids_return_404()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        (await ErrorFieldsAsync(admin, "?pageSize=0")).Should().BeEquivalentTo("pageSize");
        (await ErrorFieldsAsync(admin, "?pageSize=201")).Should().BeEquivalentTo("pageSize");
        (await ErrorFieldsAsync(admin, "?page=0")).Should().BeEquivalentTo("page");
        (await ErrorFieldsAsync(admin, "?outcome=maybe")).Should().BeEquivalentTo("outcome");
        (await ErrorFieldsAsync(admin, "?actorId=not-a-guid")).Should().BeEquivalentTo("actorId");
        (await ErrorFieldsAsync(admin, "?from=yesterday")).Should().BeEquivalentTo("from");
        (await ErrorFieldsAsync(admin, "?to=tomorrow")).Should().BeEquivalentTo("to");
        (await ErrorFieldsAsync(admin, "?from=2030-02-01T00:00:00Z&to=2030-01-01T00:00:00Z")).Should().BeEquivalentTo("from");
        (await ErrorFieldsAsync(admin, "?pageSize=0&outcome=maybe&from=x")).Should().BeEquivalentTo("pageSize", "outcome", "from");

        (await admin.GetAsync(Url("?pageSize=200&from=2030-01-01&to=2030-01-01T23:59:59Z"), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await admin.GetAsync(Url("/999999999"), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Actions_lists_every_audited_action_known_at_startup_sorted()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        string[] actions = (await admin.GetFromJsonAsync<string[]>(Url("/actions"), Ct))!;

        actions.Should().BeInAscendingOrder(StringComparer.Ordinal);
        actions.Should().OnlyHaveUniqueItems();
        actions.Should().Contain(
        [
            "auth.login", "auth.login.two-factor", "auth.login.passkey", "auth.login.passkey.options", "auth.logout",
            "auth.invitation.check", "auth.invitation.accept", "auth.password.forgot", "auth.password.reset", "auth.email.confirm", "account.email.send-verification",
            "account.profile", "account.change-password", "account.sign-out-others", "account.sessions.revoke",
            "account.two-factor.setup", "account.two-factor.enable", "account.two-factor.disable", "account.two-factor.recovery-codes", "account.two-factor.forget-browser",
            "account.passkeys.creation-options", "account.passkeys.add", "account.passkeys.rename", "account.passkeys.remove",
            "users.invite", "users.invite.resend", "users.invite.revoke", "users.email.send-verification",
            "users.create", "users.update", "users.delete", "users.disable", "users.enable", "users.reset-password", "users.revoke-sessions", "users.unlock", "users.profile.update", "users.profile.self-update",
            "users.account.update", "users.claims.add", "users.claims.replace", "users.claims.remove", "users.passkeys.remove", "users.sessions.revoke",
            "access.roles.create", "access.roles.update", "access.roles.delete", "access.roles.duplicate", "access.users.roles.update",
            "settings.update", "settings.reset",
        ]);

        string[] mapped = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .Select(e => e.Metadata.GetMetadata<AdminAuditAction>()?.Name).OfType<string>().Distinct().Order(StringComparer.Ordinal).ToArray();
        actions.Should().Equal(mapped);
    }

    [Fact]
    public async Task The_audit_api_needs_audit_read_and_has_no_write_endpoints()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        await CreateUserAsync(factory, "viewer@example.test", AdminPermissions.AdminAccess);
        await CreateUserAsync(factory, "auditor@example.test", AdminPermissions.AdminAccess, AuditModule.ReadPermission);
        using HttpClient viewer = await SignInAsync(factory, "viewer@example.test");
        using HttpClient auditor = await SignInAsync(factory, "auditor@example.test");

        foreach (string path in new[] { "", "/1", "/actions" })
        {
            (await viewer.GetAsync(Url(path), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden, "GET /api/admin/audit" + path);
        }

        (await auditor.GetAsync(Url(), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await auditor.GetAsync(Url("/actions"), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Append-only: nothing can change or remove an entry through the API.
        foreach (HttpMethod method in new[] { HttpMethod.Post, HttpMethod.Put, HttpMethod.Patch, HttpMethod.Delete })
        {
            using var request = new HttpRequestMessage(method, Url("/1")) { Content = JsonContent.Create(new { }) };
            using HttpResponseMessage response = await auditor.SendAsync(request, Ct);
            response.StatusCode.Should().BeOneOf(HttpStatusCode.MethodNotAllowed, HttpStatusCode.NotFound, HttpStatusCode.Forbidden);
        }

        AdminManifestResponse manifest = (await auditor.GetFromJsonAsync<AdminManifestResponse>(new Uri("/api/admin/manifest", UriKind.Relative), Ct))!;
        manifest.Navigation.Should().Contain(n => n.Id == "audit.log" && n.Route == "/audit" && n.Group == "Platform");
        manifest.Permissions.Should().Contain(p => p.Name == AuditModule.ReadPermission);
    }

    [Fact]
    public async Task Retention_deletes_entries_older_than_the_setting_using_the_time_provider()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow; // before anything else, so this test's own entries are never older than "now"
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory factory = CreateHost(connectionString);
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        IAdminAuditLog log = factory.Services.GetRequiredService<IAdminAuditLog>();
        IAdminSettings settings = factory.Services.GetRequiredService<IAdminSettings>();

        (await settings.GetAsync<long>(AuditModule.RetentionDaysSetting, Ct)).Should().Be(365);
        await log.RecordAsync(Entry(now.AddDays(-400), "test.retention", "succeeded", 200), Ct);
        await log.RecordAsync(Entry(now.AddDays(-30), "test.retention", "succeeded", 200), Ct);
        await log.RecordAsync(Entry(now.AddDays(-10), "test.retention", "succeeded", 200), Ct);
        await log.RecordAsync(Entry(now.AddDays(-1), "test.retention", "succeeded", 200), Ct);

        var service = new AuditRetentionService(factory.Services.GetRequiredService<IServiceScopeFactory>(), settings, new FixedTimeProvider(now), factory.Services.GetRequiredService<ILogger<AuditRetentionService>>());

        (await service.PurgeAsync(Ct)).Should().Be(1, "only the entry older than the default 365 days goes");
        (await RetentionAgesAsync(admin, now)).Should().Equal(1, 10, 30);

        HttpResponseMessage save = await admin.PutAsJsonAsync(new Uri($"/api/admin/settings/{AuditModule.RetentionDaysSetting}", UriKind.Relative), new { value = 7, version = 0 }, Ct);
        save.StatusCode.Should().Be(HttpStatusCode.OK);
        (await settings.GetAsync<long>(AuditModule.RetentionDaysSetting, Ct)).Should().Be(7);

        (await service.PurgeAsync(Ct)).Should().Be(2);
        (await RetentionAgesAsync(admin, now)).Should().Equal(1);

        // Time moves on: the same 7 days now reach the last entry as well.
        var later = new AuditRetentionService(factory.Services.GetRequiredService<IServiceScopeFactory>(), settings, new FixedTimeProvider(now.AddDays(7)), factory.Services.GetRequiredService<ILogger<AuditRetentionService>>());
        (await later.PurgeAsync(Ct)).Should().Be(1);
        (await GetPageAsync(admin, "?action=test.retention")).TotalCount.Should().Be(0);

        // The sign-in and the settings change of this very test are far too recent to go.
        (await GetPageAsync(admin, "?action=settings.update")).TotalCount.Should().Be(1);
    }

    [Fact]
    public async Task The_retention_setting_is_declared_with_its_limits_and_the_service_is_hosted()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        SettingResponse setting = (await admin.GetFromJsonAsync<SettingResponse>(new Uri($"/api/admin/settings/{AuditModule.RetentionDaysSetting}", UriKind.Relative), Ct))!;

        setting.ModuleId.Should().Be("audit");
        setting.Group.Should().Be("Retention");
        setting.DisplayName.Should().Be("Keep entries for (days)");
        setting.Type.Should().Be("integer");
        setting.Min.Should().Be(7);
        setting.Max.Should().Be(3650);
        setting.Value!.ToString().Should().Be("365");
        (await admin.PutAsJsonAsync(new Uri($"/api/admin/settings/{AuditModule.RetentionDaysSetting}", UriKind.Relative), new { value = 6, version = 0 }, Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await admin.PutAsJsonAsync(new Uri($"/api/admin/settings/{AuditModule.RetentionDaysSetting}", UriKind.Relative), new { value = 3651, version = 0 }, Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        factory.Services.GetServices<IHostedService>().Should().ContainSingle(s => s is AuditRetentionService);
    }

    [GeneratedRegex(@"\{[^}]*\}")]
    private static partial Regex RouteParameter();

    private static AdminAuditEntry Entry(
        DateTimeOffset at,
        string action,
        string outcome,
        int status,
        Guid? actorId = null,
        string? actorEmail = null,
        string? targetType = null,
        string? targetId = null,
        string? targetLabel = null) =>
        new(
            at,
            action,
            "test",
            outcome,
            status,
            actorId,
            actorEmail,
            targetType,
            targetId,
            targetLabel,
            [new AdminAuditChange("flag", JsonSerializer.SerializeToElement(false), JsonSerializer.SerializeToElement(true))],
            null,
            "203.0.113.7",
            "test-agent",
            "trace-1");

    private static IEnumerable<(string Field, string? Old, string? New)> ChangesOf(AuditEntryResponse entry) =>
        entry.Changes!.Value.EnumerateArray().Select(c => (c.GetProperty("field").GetString()!, c.GetProperty("old").GetString(), c.GetProperty("new").GetString()));

    private static string[] FieldsOf(AuditEntryResponse entry) =>
        entry.Changes!.Value.EnumerateArray().Select(c => c.GetProperty("field").GetString()!).ToArray();

    private static JsonElement ChangeValue(AuditEntryResponse entry, string field, string side) =>
        entry.Changes!.Value.EnumerateArray().Single(c => c.GetProperty("field").GetString() == field).GetProperty(side);

    private static async Task<AdminPagedResult<AuditEntryResponse>> GetPageAsync(HttpClient client, string query) =>
        (await client.GetFromJsonAsync<AdminPagedResult<AuditEntryResponse>>(Url(query), Ct))!;

    private static async Task<AuditEntryResponse> SingleAsync(HttpClient client, string action) =>
        (await GetPageAsync(client, "?action=" + action)).Items.Single();

    private static async Task<int[]> RetentionAgesAsync(HttpClient client, DateTimeOffset now) =>
        (await GetPageAsync(client, "?action=test.retention")).Items.Select(e => (int)Math.Round((now - e.OccurredAt).TotalDays)).Order().ToArray();

    private static async Task<string[]> ErrorFieldsAsync(HttpClient client, string query)
    {
        HttpResponseMessage response = await client.GetAsync(Url(query), Ct);
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, query);
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return document.RootElement.GetProperty("errors").EnumerateObject().Select(p => p.Name).ToArray();
    }

    private static async Task<List<string>> QueryStringsAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        var values = new List<string>();
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }

    private static async Task<long> CountAsync(string connectionString, string where, string? parameter = null)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand($"SELECT count(*) FROM audit.audit_entries WHERE {where}", connection);
        if (parameter is not null)
        {
            command.Parameters.AddWithValue("p", parameter);
        }

        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    /// <summary>Counts rows whose whole text (every column) contains <paramref name="text"/>.</summary>
    private static async Task<long> CountMatchingAsync(string connectionString, string text)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("SELECT count(*) FROM audit.audit_entries e WHERE strpos(e::text, @p) > 0", connection);
        command.Parameters.AddWithValue("p", text);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    private async Task<DemoHostFactory> CreateHostAsync() => CreateHost(await postgres.CreateDatabaseAsync());

    private static DemoHostFactory CreateHost(string connectionString, Action<IServiceCollection>? configureServices = null) =>
        new(
            connectionString,
            new Dictionary<string, string?>
            {
                ["Admin:Bootstrap:Email"] = AdminEmail,
                ["Admin:Bootstrap:Password"] = Password,
            },
            configureServices: configureServices);

    private static async Task<HttpClient> SignInAsync(DemoHostFactory factory, string email, string password = Password)
    {
        HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        client.DefaultRequestHeaders.Add("X-Atya-Admin", "1");
        (await client.PostAsJsonAsync(Login, new LoginRequest(email, password), Ct)).EnsureSuccessStatusCode();
        return client;
    }

    /// <summary>Creates a user with one role that holds exactly <paramref name="permissions"/>.</summary>
    private static async Task CreateUserAsync(DemoHostFactory factory, string email, params string[] permissions)
    {
        factory.CreateClient().Dispose(); // ensure the host (and migrations) started
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        RoleManager<AdminRole> roles = scope.ServiceProvider.GetRequiredService<RoleManager<AdminRole>>();

        var user = new AdminUser { UserName = email, Email = email, CreatedAt = DateTimeOffset.UtcNow };
        (await users.CreateAsync(user, Password)).Succeeded.Should().BeTrue();

        var role = new AdminRole { Name = "role-" + Guid.NewGuid().ToString("N") };
        (await roles.CreateAsync(role)).Succeeded.Should().BeTrue();
        foreach (string permission in permissions)
        {
            await roles.AddClaimAsync(role, new Claim(AdminPermissions.ClaimType, permission));
        }

        await users.AddToRoleAsync(user, role.Name!);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class ThrowingAuditLog : IAdminAuditLog
    {
        public static int Calls { get; private set; }

        public ValueTask RecordAsync(AdminAuditEntry entry, CancellationToken cancellationToken = default)
        {
            Calls++;
            throw new InvalidOperationException("The audit store is down.");
        }
    }
}
