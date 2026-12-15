using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Atya.Admin.Authorization;
using Atya.Admin.Identity;
using Atya.Admin.Modules;
using Atya.Admin.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Atya.Admin.Tests;

[Collection(PostgresGroup.Name)]
public sealed class UsersEndpointTests(PostgresFixture postgres)
{
    private const string AdminEmail = "admin@example.test";
    private const string Password = "correct-horse-battery";
    private const string NewPassword = "another-long-passphrase";

    private static readonly Uri Login = new("/api/admin/auth/login", UriKind.Relative);
    private static readonly Uri Me = new("/api/admin/auth/me", UriKind.Relative);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Uri Url(string path = "") => new("/api/admin/users" + path, UriKind.Relative);

    [Fact]
    public async Task List_pages_searches_and_sorts()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        await CreateUserAsync(factory, "alice@example.test", "Alice Zed", createdAt: DateTimeOffset.UtcNow.AddDays(-3));
        await CreateUserAsync(factory, "bob@example.test", "Bob Yarrow", createdAt: DateTimeOffset.UtcNow.AddDays(-2));
        await CreateUserAsync(factory, "carol@sample.test", "Carol Xavier", createdAt: DateTimeOffset.UtcNow.AddDays(-1));
        using HttpClient client = await SignInAsync(factory, AdminEmail);

        AdminPagedResult<UserResponse> all = (await client.GetFromJsonAsync<AdminPagedResult<UserResponse>>(Url(), Ct))!;
        all.TotalCount.Should().Be(4);
        all.PageNumber.Should().Be(1);
        all.PageSize.Should().Be(20);
        all.TotalPages.Should().Be(1);
        all.Items.Select(u => u.Email).First().Should().Be(AdminEmail, "createdAt desc is the default and the bootstrap admin was created last");

        AdminPagedResult<UserResponse> byEmail = (await client.GetFromJsonAsync<AdminPagedResult<UserResponse>>(Url("?sort=email&pageSize=2&page=2"), Ct))!;
        byEmail.Items.Select(u => u.Email).Should().Equal("bob@example.test", "carol@sample.test");
        byEmail.TotalCount.Should().Be(4);
        byEmail.TotalPages.Should().Be(2);
        byEmail.PageNumber.Should().Be(2);

        AdminPagedResult<UserResponse> byNameDesc = (await client.GetFromJsonAsync<AdminPagedResult<UserResponse>>(Url("?sort=displayName&dir=desc"), Ct))!;
        byNameDesc.Items.Select(u => u.DisplayName).First().Should().Be("Test Admin");

        AdminPagedResult<UserResponse> oldestFirst = (await client.GetFromJsonAsync<AdminPagedResult<UserResponse>>(Url("?sort=createdAt&dir=asc"), Ct))!;
        oldestFirst.Items.Select(u => u.Email).First().Should().Be("alice@example.test");

        AdminPagedResult<UserResponse> byDomain = (await client.GetFromJsonAsync<AdminPagedResult<UserResponse>>(Url("?search=SAMPLE.TEST"), Ct))!;
        byDomain.Items.Should().ContainSingle().Which.Email.Should().Be("carol@sample.test");

        AdminPagedResult<UserResponse> byName = (await client.GetFromJsonAsync<AdminPagedResult<UserResponse>>(Url("?search=bob%20yar"), Ct))!;
        byName.Items.Should().ContainSingle().Which.Email.Should().Be("bob@example.test");

        AdminPagedResult<UserResponse> none = (await client.GetFromJsonAsync<AdminPagedResult<UserResponse>>(Url("?search=nobody-here"), Ct))!;
        none.Items.Should().BeEmpty();
        none.TotalCount.Should().Be(0);
    }

    [Fact]
    public async Task List_returns_roles_and_status_fields_in_camel_case()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory, AdminEmail);

        string json = await client.GetStringAsync(Url(), Ct);
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement item = document.RootElement.GetProperty("items")[0];

        item.GetProperty("email").GetString().Should().Be(AdminEmail);
        item.GetProperty("isDisabled").GetBoolean().Should().BeFalse();
        item.GetProperty("isLockedOut").GetBoolean().Should().BeFalse();
        item.GetProperty("roles").EnumerateArray().Select(r => r.GetString()).Should().Equal(AdminPermissions.SuperAdminRole);
        document.RootElement.TryGetProperty("totalPages", out _).Should().BeTrue();
    }

    [Theory]
    [InlineData("?pageSize=101", "pageSize")]
    [InlineData("?pageSize=0", "pageSize")]
    [InlineData("?page=0", "page")]
    [InlineData("?sort=password", "sort")]
    [InlineData("?dir=sideways", "dir")]
    public async Task List_rejects_bad_query_values_with_a_field_error(string query, string field)
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory, AdminEmail);

        HttpResponseMessage response = await client.GetAsync(Url(query), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(response)).Should().ContainKey(field);
    }

    [Fact]
    public async Task A_locked_out_user_is_flagged_but_not_disabled()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "locked@example.test", "Locked");
        using HttpClient client = await SignInAsync(factory, AdminEmail);
        using (HttpClient anonymous = factory.CreateClient())
        {
            anonymous.DefaultRequestHeaders.Add("X-Atya-Admin", "1");
            for (int i = 0; i < 5; i++)
            {
                await anonymous.PostAsJsonAsync(Login, new LoginRequest("locked@example.test", "wrong-password-123"), Ct);
            }
        }

        UserResponse user = (await client.GetFromJsonAsync<UserResponse>(Url("/" + id), Ct))!;

        user.IsLockedOut.Should().BeTrue();
        user.IsDisabled.Should().BeFalse();
    }

    [Fact]
    public async Task Get_returns_the_user_and_404_for_an_unknown_id()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "alice@example.test", "Alice");
        using HttpClient client = await SignInAsync(factory, AdminEmail);

        UserResponse user = (await client.GetFromJsonAsync<UserResponse>(Url("/" + id), Ct))!;
        HttpResponseMessage missing = await client.GetAsync(Url("/" + Guid.NewGuid()), Ct);

        user.Email.Should().Be("alice@example.test");
        user.DisplayName.Should().Be("Alice");
        missing.StatusCode.Should().Be(HttpStatusCode.NotFound);
        missing.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
    }

    [Fact]
    public async Task Create_returns_201_with_location_and_the_new_user_can_sign_in()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory, AdminEmail);

        HttpResponseMessage response = await client.PostAsJsonAsync(Url(), new CreateUserRequest("  New.User@Example.test ", "  New User  ", Password), Ct);
        UserResponse? created = await response.Content.ReadFromJsonAsync<UserResponse>(Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        response.Headers.Location!.ToString().Should().Be($"/api/admin/users/{created!.Id}");
        created.Email.Should().Be("New.User@Example.test");
        created.DisplayName.Should().Be("New User");
        created.Roles.Should().BeEmpty();
        created.IsDisabled.Should().BeFalse();
        created.CreatedAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));

        using HttpClient newUser = await SignInAsync(factory, "new.user@example.test");
        (await newUser.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Create_rejects_a_duplicate_email_ignoring_case()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory, AdminEmail);

        HttpResponseMessage response = await client.PostAsJsonAsync(Url(), new CreateUserRequest(AdminEmail.ToUpperInvariant(), "Dup", Password), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(response))["email"].Should().Equal("This email is already in use.");
    }

    [Fact]
    public async Task Create_rejects_a_weak_password_under_the_password_field()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory, AdminEmail);

        HttpResponseMessage response = await client.PostAsJsonAsync(Url(), new CreateUserRequest("weak@example.test", "Weak", "short"), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        Dictionary<string, string[]> errors = await ErrorsAsync(response);
        errors.Should().ContainKey("password");
        errors["password"].Should().Contain(m => m.Contains("12", StringComparison.Ordinal));
        errors.Should().NotContainKey("email");
    }

    [Fact]
    public async Task Create_returns_a_field_error_for_every_invalid_field()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory, AdminEmail);

        HttpResponseMessage empty = await client.PostAsJsonAsync(Url(), new CreateUserRequest("", " ", ""), Ct);
        HttpResponseMessage invalid = await client.PostAsJsonAsync(
            Url(),
            new CreateUserRequest("not-an-email", new string('x', 101), Password),
            Ct);
        HttpResponseMessage tooLong = await client.PostAsJsonAsync(Url(), new CreateUserRequest(new string('a', 250) + "@example.test", "Long", Password), Ct);

        (await ErrorsAsync(empty)).Keys.Should().BeEquivalentTo("email", "displayName", "password");
        (await ErrorsAsync(invalid)).Keys.Should().BeEquivalentTo("email", "displayName");
        (await ErrorsAsync(tooLong)).Keys.Should().BeEquivalentTo("email");
    }

    [Fact]
    public async Task Update_changes_email_and_display_name_and_enforces_uniqueness()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "alice@example.test", "Alice");
        await CreateUserAsync(factory, "bob@example.test", "Bob");
        using HttpClient client = await SignInAsync(factory, AdminEmail);

        HttpResponseMessage ok = await client.PutAsJsonAsync(Url("/" + id), new UpdateUserRequest("alice.new@example.test", " Alice New "), Ct);
        HttpResponseMessage sameEmail = await client.PutAsJsonAsync(Url("/" + id), new UpdateUserRequest("ALICE.NEW@example.test", "Alice Again"), Ct);
        HttpResponseMessage duplicate = await client.PutAsJsonAsync(Url("/" + id), new UpdateUserRequest("bob@example.test", "Alice"), Ct);
        HttpResponseMessage missing = await client.PutAsJsonAsync(Url("/" + Guid.NewGuid()), new UpdateUserRequest("x@example.test", "X"), Ct);
        HttpResponseMessage invalid = await client.PutAsJsonAsync(Url("/" + id), new UpdateUserRequest("", ""), Ct);

        ok.StatusCode.Should().Be(HttpStatusCode.OK);
        UserResponse? updated = await ok.Content.ReadFromJsonAsync<UserResponse>(Ct);
        updated!.Email.Should().Be("alice.new@example.test");
        updated.DisplayName.Should().Be("Alice New");
        sameEmail.StatusCode.Should().Be(HttpStatusCode.OK);
        duplicate.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(duplicate))["email"].Should().Equal("This email is already in use.");
        missing.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ErrorsAsync(invalid)).Keys.Should().BeEquivalentTo("email", "displayName");

        using HttpClient signedIn = await SignInAsync(factory, "alice.new@example.test");
        (await signedIn.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Disabled_user_cannot_sign_in_until_enabled()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "alice@example.test", "Alice");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        (await admin.PostAsync(Url($"/{id}/disable"), content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        UserResponse user = (await admin.GetFromJsonAsync<UserResponse>(Url("/" + id), Ct))!;
        user.IsDisabled.Should().BeTrue();
        user.IsLockedOut.Should().BeFalse();

        using HttpClient anonymous = NewClient(factory);
        HttpResponseMessage rightPassword = await anonymous.PostAsJsonAsync(Login, new LoginRequest("alice@example.test", Password), Ct);
        HttpResponseMessage wrongPassword = await anonymous.PostAsJsonAsync(Login, new LoginRequest("alice@example.test", "wrong-password-123"), Ct);
        rightPassword.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await rightPassword.Content.ReadAsStringAsync(Ct)).Should().Contain("This account is disabled.");
        wrongPassword.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await wrongPassword.Content.ReadAsStringAsync(Ct)).Should().Contain("Invalid email or password.");

        (await admin.PostAsync(Url($"/{id}/enable"), content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        UserResponse enabled = (await admin.GetFromJsonAsync<UserResponse>(Url("/" + id), Ct))!;
        enabled.IsDisabled.Should().BeFalse();
        using HttpClient again = await SignInAsync(factory, "alice@example.test");
        (await again.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Disable_and_enable_return_404_for_an_unknown_id()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        (await admin.PostAsync(Url($"/{Guid.NewGuid()}/disable"), content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.PostAsync(Url($"/{Guid.NewGuid()}/enable"), content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.PostAsJsonAsync(Url($"/{Guid.NewGuid()}/reset-password"), new ResetPasswordRequest(NewPassword), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Revoke_sessions_ends_an_open_session_but_the_user_can_sign_in_again()
    {
        await using DemoHostFactory baseFactory = await CreateHostAsync();
        await using WebApplicationFactory<Program> factory = WithImmediateSecurityStampCheck(baseFactory);
        Guid id = await CreateUserAsync(baseFactory, "alice@example.test", "Alice");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        using HttpClient alice = await SignInAsync(factory, "alice@example.test");
        (await alice.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        string stampBefore = await SecurityStampAsync(baseFactory, id);

        HttpResponseMessage response = await admin.PostAsync(Url($"/{id}/revoke-sessions"), content: null, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await SecurityStampAsync(baseFactory, id)).Should().NotBe(stampBefore);
        (await alice.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using HttpClient again = await SignInAsync(factory, "alice@example.test");
        (await again.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Revoking_your_own_sessions_is_allowed_and_ends_your_session()
    {
        await using DemoHostFactory baseFactory = await CreateHostAsync();
        await using WebApplicationFactory<Program> factory = WithImmediateSecurityStampCheck(baseFactory);
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        Guid adminId = await IdOfAsync(baseFactory, AdminEmail);

        (await admin.PostAsync(Url($"/{adminId}/revoke-sessions"), content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await admin.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Unlock_clears_a_lockout_so_the_user_can_sign_in()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "locked@example.test", "Locked");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        using HttpClient anonymous = NewClient(factory);
        for (int i = 0; i < 5; i++)
        {
            await anonymous.PostAsJsonAsync(Login, new LoginRequest("locked@example.test", "wrong-password-123"), Ct);
        }

        (await anonymous.PostAsJsonAsync(Login, new LoginRequest("locked@example.test", Password), Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await admin.GetFromJsonAsync<UserResponse>(Url("/" + id), Ct))!.IsLockedOut.Should().BeTrue();

        HttpResponseMessage unlock = await admin.PostAsync(Url($"/{id}/unlock"), content: null, Ct);

        unlock.StatusCode.Should().Be(HttpStatusCode.NoContent);
        UserResponse user = (await admin.GetFromJsonAsync<UserResponse>(Url("/" + id), Ct))!;
        user.IsLockedOut.Should().BeFalse();
        user.IsDisabled.Should().BeFalse();
        (await anonymous.PostAsJsonAsync(Login, new LoginRequest("locked@example.test", Password), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Unlock_refuses_a_disabled_user()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "alice@example.test", "Alice");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        (await admin.PostAsync(Url($"/{id}/disable"), content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        HttpResponseMessage response = await admin.PostAsync(Url($"/{id}/unlock"), content: null, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(response)).Should().Be("This account is disabled. Enable it instead.");
        (await admin.GetFromJsonAsync<UserResponse>(Url("/" + id), Ct))!.IsDisabled.Should().BeTrue();
    }

    [Fact]
    public async Task Revoke_sessions_and_unlock_return_404_for_an_unknown_id_and_need_write_permission()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "alice@example.test", "Alice");
        await CreateUserAsync(factory, "reader@example.test", "Reader", permissions: [AdminPermissions.AdminAccess, UsersModule.ReadPermission]);
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        using HttpClient reader = await SignInAsync(factory, "reader@example.test");

        (await admin.PostAsync(Url($"/{Guid.NewGuid()}/revoke-sessions"), content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.PostAsync(Url($"/{Guid.NewGuid()}/unlock"), content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await reader.PostAsync(Url($"/{id}/revoke-sessions"), content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await reader.PostAsync(Url($"/{id}/unlock"), content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Last_sign_in_is_null_until_the_user_signs_in()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "alice@example.test", "Alice");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        (await admin.GetFromJsonAsync<UserResponse>(Url("/" + id), Ct))!.LastSignInAt.Should().BeNull();

        using HttpClient anonymous = NewClient(factory);
        await anonymous.PostAsJsonAsync(Login, new LoginRequest("alice@example.test", "wrong-password-123"), Ct);
        (await admin.GetFromJsonAsync<UserResponse>(Url("/" + id), Ct))!.LastSignInAt.Should().BeNull("a failed sign-in does not count");

        await anonymous.PostAsJsonAsync(Login, new LoginRequest("alice@example.test", Password), Ct);
        (await admin.GetFromJsonAsync<UserResponse>(Url("/" + id), Ct))!.LastSignInAt
            .Should().NotBeNull().And.BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task Sorting_by_last_sign_in_puts_users_who_never_signed_in_last_in_both_directions()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        await CreateUserAsync(factory, "never@example.test", "Never");
        await CreateUserAsync(factory, "early@example.test", "Early");
        await CreateUserAsync(factory, "late@example.test", "Late");
        using HttpClient early = await SignInAsync(factory, "early@example.test");
        await Task.Delay(50, Ct);
        using HttpClient late = await SignInAsync(factory, "late@example.test");
        await Task.Delay(50, Ct);
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        AdminPagedResult<UserResponse> asc = (await admin.GetFromJsonAsync<AdminPagedResult<UserResponse>>(Url("?sort=lastSignInAt&dir=asc"), Ct))!;
        AdminPagedResult<UserResponse> desc = (await admin.GetFromJsonAsync<AdminPagedResult<UserResponse>>(Url("?sort=lastSignInAt&dir=desc"), Ct))!;

        asc.Items.Select(u => u.Email).Should().Equal("early@example.test", "late@example.test", AdminEmail, "never@example.test");
        desc.Items.Select(u => u.Email).Should().Equal(AdminEmail, "late@example.test", "early@example.test", "never@example.test");
    }

    [Fact]
    public async Task Disabling_yourself_is_refused()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        Guid adminId = await IdOfAsync(factory, AdminEmail);

        HttpResponseMessage response = await admin.PostAsync(Url($"/{adminId}/disable"), content: null, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(response)).Should().Be("You cannot disable your own account.");
    }

    [Fact]
    public async Task The_last_enabled_super_admin_cannot_be_disabled_but_one_of_two_can()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid adminId = await IdOfAsync(factory, AdminEmail);
        string[] writer = [AdminPermissions.AdminAccess, UsersModule.WritePermission];
        Guid managerId = await CreateUserAsync(factory, "manager@example.test", "Manager", permissions: writer);
        Guid otherId = await CreateUserAsync(factory, "other@example.test", "Other", permissions: writer);
        await AddToRoleAsync(factory, managerId, AdminPermissions.SuperAdminRole);
        await AddToRoleAsync(factory, otherId, AdminPermissions.SuperAdminRole);
        using HttpClient manager = await SignInAsync(factory, "manager@example.test");
        using HttpClient other = await SignInAsync(factory, "other@example.test");
        await DisableWithoutEndingSessionAsync(factory, otherId); // "other" is a super-admin, but no longer counts as enabled

        // The admin is now the only enabled super-admin besides the manager: one of two can be disabled.
        (await manager.PostAsync(Url($"/{adminId}/disable"), content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        // The manager is the last enabled super-admin; another super-admin may not disable them either.
        HttpResponseMessage last = await other.PostAsync(Url($"/{managerId}/disable"), content: null, Ct);
        last.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(last)).Should().Be("At least one enabled super-admin must remain.");
    }

    [Fact]
    public async Task Deleting_a_user_removes_them_and_their_roles_and_sessions()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "doomed@example.test", "Doomed", permissions: [AdminPermissions.AdminAccess, UsersModule.ReadPermission]);
        // R10: the deleter must hold everything the target holds.
        await CreateUserAsync(factory, "deleter@example.test", "Deleter", permissions: [AdminPermissions.AdminAccess, UsersModule.ReadPermission, UsersModule.DeletePermission]);
        using HttpClient deleter = await SignInAsync(factory, "deleter@example.test");

        (await deleter.DeleteAsync(Url($"/{id}"), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        (await admin.GetAsync(Url($"/{id}"), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.DeleteAsync(Url($"/{id}"), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        using HttpClient ghost = NewClient(factory);
        (await ghost.PostAsJsonAsync(Login, new LoginRequest("doomed@example.test", Password), Ct)).IsSuccessStatusCode.Should().BeFalse();
    }

    [Fact]
    public async Task Deleting_yourself_or_the_last_enabled_super_admin_is_refused()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid adminId = await IdOfAsync(factory, AdminEmail);
        string[] deleter = [AdminPermissions.AdminAccess, UsersModule.DeletePermission];
        Guid actorId = await CreateUserAsync(factory, "deleter@example.test", "Deleter", permissions: deleter);
        Guid otherId = await CreateUserAsync(factory, "other@example.test", "Other", permissions: deleter);
        await AddToRoleAsync(factory, actorId, AdminPermissions.SuperAdminRole);
        await AddToRoleAsync(factory, otherId, AdminPermissions.SuperAdminRole);
        using HttpClient actor = await SignInAsync(factory, "deleter@example.test");
        using HttpClient other = await SignInAsync(factory, "other@example.test");
        await DisableWithoutEndingSessionAsync(factory, otherId);

        HttpResponseMessage self = await actor.DeleteAsync(Url($"/{actorId}"), Ct);
        self.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(self)).Should().Be("You cannot delete your own account.");

        // With a second enabled super-admin, one may be deleted; then the actor is the last one.
        (await actor.DeleteAsync(Url($"/{adminId}"), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        HttpResponseMessage last = await other.DeleteAsync(Url($"/{actorId}"), Ct);
        last.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(last)).Should().Be("At least one enabled super-admin must remain.");
    }

    [Fact]
    public async Task Deleting_a_user_needs_the_delete_permission()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "target@example.test", "Target");
        await CreateUserAsync(factory, "writer@example.test", "Writer", permissions: [AdminPermissions.AdminAccess, UsersModule.WritePermission]);
        using HttpClient writer = await SignInAsync(factory, "writer@example.test");

        (await writer.DeleteAsync(Url($"/{id}"), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        factory.Services.GetRequiredService<IAdminManifest>().Permissions
            .Should().Contain(p => p.Name == UsersModule.DeletePermission && p.IsDangerous && p.DisplayName == "Delete users");
    }

    [Fact]
    public async Task R10_a_user_manager_cannot_touch_users_who_hold_more_than_they_do()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid adminId = await IdOfAsync(factory, AdminEmail);
        Guid rolesWriter = await CreateUserAsync(factory, "roles@example.test", "Roles", permissions: ["access.roles.write"]);
        await CreateUserAsync(factory, "caller@example.test", "Caller", permissions:
            [AdminPermissions.AdminAccess, UsersModule.ReadPermission, UsersModule.WritePermission, UsersModule.AdvancedPermission, UsersModule.DeletePermission]);
        using HttpClient caller = await SignInAsync(factory, "caller@example.test");
        const string Detail = "You can only manage users whose permissions you all hold.";

        foreach (Guid target in new[] { adminId, rolesWriter })
        {
            (string Name, HttpResponseMessage Response)[] attempts =
            [
                ("update", await caller.PutAsJsonAsync(Url($"/{target}"), new UpdateUserRequest("takeover@example.test", "X"), Ct)),
                ("disable", await caller.PostAsync(Url($"/{target}/disable"), content: null, Ct)),
                ("enable", await caller.PostAsync(Url($"/{target}/enable"), content: null, Ct)),
                ("reset-password", await caller.PostAsJsonAsync(Url($"/{target}/reset-password"), new ResetPasswordRequest(NewPassword), Ct)),
                ("revoke-sessions", await caller.PostAsync(Url($"/{target}/revoke-sessions"), content: null, Ct)),
                ("unlock", await caller.PostAsync(Url($"/{target}/unlock"), content: null, Ct)),
                ("account", await caller.PutAsJsonAsync(Url($"/{target}/account"), new UpdateAccountRequest("x", false, null, false, false, true, null, 0), Ct)),
                ("claims add", await caller.PostAsJsonAsync(Url($"/{target}/claims"), new UserClaimRequest("department", "sales"), Ct)),
                ("claims replace", await caller.PutAsJsonAsync(Url($"/{target}/claims"), new ReplaceUserClaimRequest("a", "b", "c", "d"), Ct)),
                ("claims remove", await caller.PostAsJsonAsync(Url($"/{target}/claims/remove"), new UserClaimRequest("department", "sales"), Ct)),
                ("delete", await caller.DeleteAsync(Url($"/{target}"), Ct)),
            ];

            foreach ((string name, HttpResponseMessage response) in attempts)
            {
                response.StatusCode.Should().Be(HttpStatusCode.BadRequest, $"{name} on {target}");
                (await DetailAsync(response)).Should().Be(Detail, $"{name} on {target}");
            }
        }

        // The password was not changed.
        using HttpClient stillAdmin = await SignInAsync(factory, AdminEmail);
        (await stillAdmin.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        // An unknown id is a 404 before the rule is applied.
        (await caller.DeleteAsync(Url($"/{Guid.NewGuid()}"), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task R10_a_user_manager_can_manage_users_whose_permissions_they_all_hold()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        string[] callerPermissions = [AdminPermissions.AdminAccess, UsersModule.ReadPermission, UsersModule.WritePermission, UsersModule.AdvancedPermission, UsersModule.DeletePermission];
        await CreateUserAsync(factory, "caller@example.test", "Caller", permissions: callerPermissions);
        Guid subset = await CreateUserAsync(factory, "subset@example.test", "Subset", permissions: [AdminPermissions.AdminAccess, UsersModule.ReadPermission]);
        Guid nobody = await CreateUserAsync(factory, "nobody@example.test", "Nobody");
        using HttpClient caller = await SignInAsync(factory, "caller@example.test");

        (await caller.PutAsJsonAsync(Url($"/{subset}"), new UpdateUserRequest("subset@example.test", "Renamed"), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await caller.PostAsync(Url($"/{subset}/disable"), content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await caller.PostAsync(Url($"/{subset}/enable"), content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await caller.PostAsJsonAsync(Url($"/{subset}/reset-password"), new ResetPasswordRequest(NewPassword), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await caller.PostAsJsonAsync(Url($"/{subset}/claims"), new UserClaimRequest("department", "sales"), Ct)).StatusCode.Should().Be(HttpStatusCode.Created);
        (await caller.DeleteAsync(Url($"/{nobody}"), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await caller.DeleteAsync(Url($"/{subset}"), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Acting on yourself passes R10, so the existing self rule applies.
        Guid callerId = await IdOfAsync(factory, "caller@example.test");
        HttpResponseMessage self = await caller.PostAsync(Url($"/{callerId}/disable"), content: null, Ct);
        (await DetailAsync(self)).Should().Be("You cannot disable your own account.");
    }

    [Fact]
    public async Task R10_ignores_stale_permissions_no_module_declares()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        string[] callerPermissions = [AdminPermissions.AdminAccess, UsersModule.ReadPermission, UsersModule.WritePermission];
        await CreateUserAsync(factory, "caller@example.test", "Caller", permissions: callerPermissions);
        Guid stale = await CreateUserAsync(factory, "stale@example.test", "Stale", permissions: [UsersModule.ReadPermission, "removed-module.thing.read"]);
        using HttpClient caller = await SignInAsync(factory, "caller@example.test");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        (await caller.PostAsJsonAsync(Url($"/{stale}/reset-password"), new ResetPasswordRequest(NewPassword), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await admin.PostAsync(Url($"/{stale}/disable"), content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task R10_a_super_admin_can_manage_everyone_subject_to_the_existing_rules()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        Guid adminId = await IdOfAsync(factory, AdminEmail);
        Guid rolesWriter = await CreateUserAsync(factory, "roles@example.test", "Roles", permissions: ["access.roles.write"]);
        Guid second = await CreateUserAsync(factory, "second@example.test", "Second");
        await AddToRoleAsync(factory, second, AdminPermissions.SuperAdminRole);

        (await admin.PostAsJsonAsync(Url($"/{rolesWriter}/reset-password"), new ResetPasswordRequest(NewPassword), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await admin.PostAsJsonAsync(Url($"/{second}/reset-password"), new ResetPasswordRequest(NewPassword), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await admin.PostAsync(Url($"/{second}/disable"), content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        HttpResponseMessage self = await admin.DeleteAsync(Url($"/{adminId}"), Ct);
        (await DetailAsync(self)).Should().Be("You cannot delete your own account.");
        (await admin.DeleteAsync(Url($"/{rolesWriter}"), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Disabling_a_user_ends_their_existing_session()
    {
        await using DemoHostFactory baseFactory = await CreateHostAsync();
        await using WebApplicationFactory<Program> factory = WithImmediateSecurityStampCheck(baseFactory);
        Guid id = await CreateUserAsync(baseFactory, "alice@example.test", "Alice");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        using HttpClient alice = await SignInAsync(factory, "alice@example.test");
        (await alice.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        string stampBefore = await SecurityStampAsync(baseFactory, id);

        (await admin.PostAsync(Url($"/{id}/disable"), content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await SecurityStampAsync(baseFactory, id)).Should().NotBe(stampBefore);
        (await alice.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Security_stamp_is_validated_at_least_every_minute()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        factory.CreateClient().Dispose();

        SecurityStampValidatorOptions options = factory.Services.GetRequiredService<IOptions<SecurityStampValidatorOptions>>().Value;

        options.ValidationInterval.Should().Be(TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task Reset_password_replaces_the_password_and_ends_existing_sessions()
    {
        await using DemoHostFactory baseFactory = await CreateHostAsync();
        await using WebApplicationFactory<Program> factory = WithImmediateSecurityStampCheck(baseFactory);
        Guid id = await CreateUserAsync(baseFactory, "alice@example.test", "Alice");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        using HttpClient alice = await SignInAsync(factory, "alice@example.test");
        string stampBefore = await SecurityStampAsync(baseFactory, id);

        HttpResponseMessage reset = await admin.PostAsJsonAsync(Url($"/{id}/reset-password"), new ResetPasswordRequest(NewPassword), Ct);

        reset.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await SecurityStampAsync(baseFactory, id)).Should().NotBe(stampBefore);
        (await alice.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using HttpClient anonymous = NewClient(factory);
        (await anonymous.PostAsJsonAsync(Login, new LoginRequest("alice@example.test", Password), Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.PostAsJsonAsync(Login, new LoginRequest("alice@example.test", NewPassword), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Reset_password_rejects_a_weak_password_under_new_password()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "alice@example.test", "Alice");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        HttpResponseMessage weak = await admin.PostAsJsonAsync(Url($"/{id}/reset-password"), new ResetPasswordRequest("short"), Ct);
        HttpResponseMessage empty = await admin.PostAsJsonAsync(Url($"/{id}/reset-password"), new ResetPasswordRequest(""), Ct);

        weak.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(weak)).Should().ContainKey("newPassword");
        empty.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(empty)).Should().ContainKey("newPassword");

        using HttpClient stillWorks = await SignInAsync(factory, "alice@example.test");
        (await stillWorks.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Read_permission_allows_reading_but_not_writing()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "alice@example.test", "Alice");
        await CreateUserAsync(factory, "reader@example.test", "Reader", permissions: [AdminPermissions.AdminAccess, UsersModule.ReadPermission]);
        using HttpClient reader = await SignInAsync(factory, "reader@example.test");

        (await reader.GetAsync(Url(), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await reader.GetAsync(Url("/" + id), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await reader.PostAsJsonAsync(Url(), new CreateUserRequest("x@example.test", "X", Password), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await reader.PutAsJsonAsync(Url("/" + id), new UpdateUserRequest("x@example.test", "X"), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await reader.PostAsync(Url($"/{id}/disable"), content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await reader.PostAsync(Url($"/{id}/enable"), content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await reader.PostAsJsonAsync(Url($"/{id}/reset-password"), new ResetPasswordRequest(NewPassword), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Write_permission_alone_does_not_allow_reading()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "alice@example.test", "Alice");
        await CreateUserAsync(factory, "writer@example.test", "Writer", permissions: [AdminPermissions.AdminAccess, UsersModule.WritePermission]);
        using HttpClient writer = await SignInAsync(factory, "writer@example.test");

        (await writer.GetAsync(Url(), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await writer.GetAsync(Url("/" + id), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await writer.PutAsJsonAsync(Url("/" + id), new UpdateUserRequest("alice@example.test", "Alice 2"), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Manifest_lists_the_users_permissions_and_navigation()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        AdminManifestResponse manifest = (await admin.GetFromJsonAsync<AdminManifestResponse>(new Uri("/api/admin/manifest", UriKind.Relative), Ct))!;

        manifest.Permissions.Should().Contain(p => p.Name == UsersModule.ReadPermission && !p.IsDangerous);
        manifest.Permissions.Should().Contain(p => p.Name == UsersModule.WritePermission && p.IsDangerous);
        manifest.Navigation.Should().Contain(n => n.Id == "users.list" && n.Route == "/users" && n.Permission == UsersModule.ReadPermission);
    }

    private static async Task<Dictionary<string, string[]>> ErrorsAsync(HttpResponseMessage response)
    {
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return document.RootElement.GetProperty("errors").EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.EnumerateArray().Select(e => e.GetString()!).ToArray());
    }

    private static async Task<string?> DetailAsync(HttpResponseMessage response)
    {
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return document.RootElement.GetProperty("detail").GetString();
    }

    private async Task<DemoHostFactory> CreateHostAsync() =>
        new(await postgres.CreateDatabaseAsync(), new Dictionary<string, string?>
        {
            ["Admin:Bootstrap:Email"] = AdminEmail,
            ["Admin:Bootstrap:Password"] = Password,
            ["Admin:Bootstrap:DisplayName"] = "Test Admin",
        });

    /// <summary>A host on the same database that validates the security stamp on every request instead of once a minute.</summary>
    private static WebApplicationFactory<Program> WithImmediateSecurityStampCheck(DemoHostFactory factory) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.Zero)));

    private static HttpClient NewClient(WebApplicationFactory<Program> factory)
    {
        HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        client.DefaultRequestHeaders.Add("X-Atya-Admin", "1");
        return client;
    }

    private static async Task<HttpClient> SignInAsync(WebApplicationFactory<Program> factory, string email)
    {
        HttpClient client = NewClient(factory);
        HttpResponseMessage login = await client.PostAsJsonAsync(Login, new LoginRequest(email, Password), Ct);
        login.EnsureSuccessStatusCode();
        return client;
    }

    private static async Task<Guid> CreateUserAsync(
        WebApplicationFactory<Program> factory,
        string email,
        string displayName,
        DateTimeOffset? createdAt = null,
        string[]? permissions = null)
    {
        factory.CreateClient().Dispose(); // ensure the host (and migrations, bootstrap admin) started
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        RoleManager<AdminRole> roles = scope.ServiceProvider.GetRequiredService<RoleManager<AdminRole>>();

        var user = new AdminUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            DisplayName = displayName,
            CreatedAt = createdAt ?? DateTimeOffset.UtcNow,
        };
        (await users.CreateAsync(user, Password)).Succeeded.Should().BeTrue();

        if (permissions is { Length: > 0 })
        {
            var role = new AdminRole { Name = "role-" + Guid.NewGuid().ToString("N") };
            (await roles.CreateAsync(role)).Succeeded.Should().BeTrue();
            foreach (string permission in permissions)
            {
                await roles.AddClaimAsync(role, new Claim(AdminPermissions.ClaimType, permission));
            }

            await users.AddToRoleAsync(user, role.Name!);
        }

        return user.Id;
    }

    private static async Task<Guid> IdOfAsync(WebApplicationFactory<Program> factory, string email)
    {
        factory.CreateClient().Dispose();
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        return (await users.FindByEmailAsync(email))!.Id;
    }

    private static async Task AddToRoleAsync(WebApplicationFactory<Program> factory, Guid userId, string role)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        AdminUser user = (await users.FindByIdAsync(userId.ToString()))!;
        (await users.AddToRoleAsync(user, role)).Succeeded.Should().BeTrue();
    }

    /// <summary>Disables in the database only: the user's session stays valid, so they are a super-admin who no longer counts as enabled.</summary>
    private static async Task DisableWithoutEndingSessionAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        AdminUser user = (await users.FindByIdAsync(userId.ToString()))!;
        user.LockoutEnabled = true;
        user.LockoutEnd = DateTimeOffset.MaxValue;
        (await users.UpdateAsync(user)).Succeeded.Should().BeTrue();
    }

    private static async Task<string> SecurityStampAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        return (await users.FindByIdAsync(userId.ToString()))!.SecurityStamp!;
    }
}
