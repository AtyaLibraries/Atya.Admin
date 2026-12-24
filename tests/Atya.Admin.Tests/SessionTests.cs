using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Atya.Admin.Authorization;
using Atya.Admin.Identity;
using Atya.Admin.Users;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;

namespace Atya.Admin.Tests;

/// <summary>Step 9: the session registry. Every sign-in has a record; ending a record ends that session on its next request.</summary>
[Collection(PostgresGroup.Name)]
public sealed class SessionTests(PostgresFixture postgres)
{
    private const string AdminEmail = "admin@example.test";
    private const string Password = "correct-horse-battery";
    private const string NewPassword = "another-long-passphrase";
    private const string ChromeOnWindows = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";

    private static readonly Uri Login = new("/api/admin/auth/login", UriKind.Relative);
    private static readonly Uri LoginTwoFactor = new("/api/admin/auth/login/two-factor", UriKind.Relative);
    private static readonly Uri Logout = new("/api/admin/auth/logout", UriKind.Relative);
    private static readonly Uri Me = new("/api/admin/auth/me", UriKind.Relative);
    private static readonly Uri Sessions = new("/api/admin/account/sessions", UriKind.Relative);
    private static readonly Uri SignOutOthers = new("/api/admin/account/sign-out-others", UriKind.Relative);
    private static readonly Uri ChangePassword = new("/api/admin/account/change-password", UriKind.Relative);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Uri Session(Guid id) => new($"/api/admin/account/sessions/{id}", UriKind.Relative);

    private static Uri UserSessions(Guid userId) => new($"/api/admin/users/{userId}/sessions", UriKind.Relative);

    private static Uri UserSession(Guid userId, Guid sessionId) => new($"/api/admin/users/{userId}/sessions/{sessionId}", UriKind.Relative);

    // ---- Ending sessions -------------------------------------------------------------------------------------

    [Fact]
    public async Task Revoking_one_session_ends_it_on_its_next_request_and_leaves_the_other_working()
    {
        (DemoHostFactory factory, string cs) = await CreateHostAsync();
        await using DemoHostFactory _ = factory;
        using HttpClient a = await SignInAsync(factory, AdminEmail);
        using HttpClient b = await SignInAsync(factory, AdminEmail);
        List<AdminSessionResponse> list = (await b.GetFromJsonAsync<List<AdminSessionResponse>>(Sessions, Ct))!;
        list.Should().HaveCount(2);
        list[0].IsCurrent.Should().BeTrue();
        list[1].IsCurrent.Should().BeFalse();
        Guid aId = list[1].Id;
        (await a.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await b.DeleteAsync(Session(aId), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await a.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await b.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await b.GetFromJsonAsync<List<AdminSessionResponse>>(Sessions, Ct))!.Should().ContainSingle().Which.IsCurrent.Should().BeTrue();
        (await QueryAsync(cs, $"select revoked_reason from identity.sessions where id = '{aId}'")).Should().Equal("revoked");
    }

    [Fact]
    public async Task Logout_marks_the_record_signed_out()
    {
        (DemoHostFactory factory, string cs) = await CreateHostAsync();
        await using DemoHostFactory _ = factory;
        using HttpClient client = await SignInAsync(factory, AdminEmail);
        Guid id = (await client.GetFromJsonAsync<List<AdminSessionResponse>>(Sessions, Ct))!.Single().Id;

        (await client.PostAsync(Logout, content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await QueryAsync(cs, $"select revoked_reason from identity.sessions where id = '{id}'")).Should().Equal("signed-out");
        (await QueryAsync(cs, $"select (revoked_at is not null)::text from identity.sessions where id = '{id}'")).Should().Equal("true");
    }

    [Fact]
    public async Task Sign_out_others_ends_the_others_keeps_this_one_and_leaves_the_security_stamp_alone()
    {
        (DemoHostFactory factory, string cs) = await CreateHostAsync();
        await using DemoHostFactory _ = factory;
        using HttpClient current = await SignInAsync(factory, AdminEmail);
        using HttpClient other1 = await SignInAsync(factory, AdminEmail);
        using HttpClient other2 = await SignInAsync(factory, AdminEmail);
        string stampBefore = (await QueryAsync(cs, "select \"SecurityStamp\" from identity.\"AspNetUsers\" limit 1")).Single();

        (await current.PostAsync(SignOutOthers, content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await current.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await other1.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await other2.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await current.GetFromJsonAsync<List<AdminSessionResponse>>(Sessions, Ct))!.Should().ContainSingle();
        (await QueryAsync(cs, "select \"SecurityStamp\" from identity.\"AspNetUsers\" limit 1")).Single().Should().Be(stampBefore);
        (await QueryAsync(cs, "select revoked_reason from identity.sessions where revoked_at is not null")).Should().Equal("revoked-others", "revoked-others");
    }

    [Fact]
    public async Task Change_password_keeps_the_current_session_updates_its_stamp_and_hides_the_others()
    {
        (DemoHostFactory factory, string cs) = await CreateHostAsync();
        await using DemoHostFactory _ = factory;
        using HttpClient current = await SignInAsync(factory, AdminEmail);
        using HttpClient other = await SignInAsync(factory, AdminEmail);
        Guid currentId = (await current.GetFromJsonAsync<List<AdminSessionResponse>>(Sessions, Ct))!.Single(s => s.IsCurrent).Id;

        (await current.PostAsJsonAsync(ChangePassword, new ChangePasswordRequest(Password, NewPassword), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await current.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        List<AdminSessionResponse> list = (await current.GetFromJsonAsync<List<AdminSessionResponse>>(Sessions, Ct))!;
        list.Should().ContainSingle().Which.Id.Should().Be(currentId);
        string userStamp = (await QueryAsync(cs, "select \"SecurityStamp\" from identity.\"AspNetUsers\" limit 1")).Single();
        (await QueryAsync(cs, $"select security_stamp from identity.sessions where id = '{currentId}'")).Should().Equal(userStamp);
    }

    [Fact]
    public async Task A_cookie_without_the_session_claim_or_with_an_unknown_or_foreign_record_is_rejected()
    {
        (DemoHostFactory factory, _) = await CreateHostAsync();
        await using DemoHostFactory __ = factory;
        await CreateUserAsync(factory, "plain@example.test");
        using HttpClient signedIn = await SignInAsync(factory, AdminEmail);
        using HttpClient plain = await SignInAsync(factory, "plain@example.test");
        Guid realId = (await signedIn.GetFromJsonAsync<List<AdminSessionResponse>>(Sessions, Ct))!.Single().Id;
        Guid plainId = (await plain.GetFromJsonAsync<List<AdminSessionResponse>>(Sessions, Ct))!.Single().Id;

        // Control: a hand-made cookie that carries the admin's real session id is accepted, so the rejections below are about the claim.
        (await SendWithCookieAsync(factory, realId)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await SendWithCookieAsync(factory, null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await SendWithCookieAsync(factory, Guid.NewGuid())).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await SendWithCookieAsync(factory, plainId)).StatusCode.Should().Be(HttpStatusCode.Unauthorized); // the admin's cookie, another user's record
    }

    // ---- The account endpoints -------------------------------------------------------------------------------

    [Fact]
    public async Task Deleting_the_current_session_is_a_400_and_someone_elses_or_an_unknown_session_is_a_404()
    {
        (DemoHostFactory factory, _) = await CreateHostAsync();
        await using DemoHostFactory __ = factory;
        await CreateUserAsync(factory, "plain@example.test");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        using HttpClient plain = await SignInAsync(factory, "plain@example.test");
        using HttpClient adminOther = await SignInAsync(factory, AdminEmail);
        Guid adminCurrent = (await admin.GetFromJsonAsync<List<AdminSessionResponse>>(Sessions, Ct))!.Single(s => s.IsCurrent).Id;
        Guid plainSession = (await plain.GetFromJsonAsync<List<AdminSessionResponse>>(Sessions, Ct))!.Single().Id;
        Guid adminOtherId = (await adminOther.GetFromJsonAsync<List<AdminSessionResponse>>(Sessions, Ct))!.Single(s => s.IsCurrent).Id;

        HttpResponseMessage current = await admin.DeleteAsync(Session(adminCurrent), Ct);
        HttpResponseMessage foreign = await admin.DeleteAsync(Session(plainSession), Ct);
        HttpResponseMessage unknown = await admin.DeleteAsync(Session(Guid.NewGuid()), Ct);
        (await admin.DeleteAsync(Session(adminOtherId), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        HttpResponseMessage again = await admin.DeleteAsync(Session(adminOtherId), Ct);

        current.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(current)).Should().Be("Use Sign out to end the session you are using.");
        foreach (HttpResponseMessage notFound in new[] { foreign, unknown, again })
        {
            notFound.StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await DetailAsync(notFound)).Should().Be("Session not found.");
        }

        (await plain.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK); // the foreign session was not touched
    }

    [Fact]
    public async Task The_session_list_describes_the_browser_and_requires_a_sign_in()
    {
        (DemoHostFactory factory, string cs) = await CreateHostAsync();
        await using DemoHostFactory _ = factory;
        using HttpClient client = NewClient(factory);
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", ChromeOnWindows);
        (await client.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, Password, RememberMe: true), Ct)).EnsureSuccessStatusCode();

        AdminSessionResponse session = (await client.GetFromJsonAsync<List<AdminSessionResponse>>(Sessions, Ct))!.Single();

        session.Browser.Should().Be("Chrome on Windows");
        session.UserAgent.Should().Be(ChromeOnWindows);
        session.SignInMethod.Should().Be("password");
        session.RememberMe.Should().BeTrue();
        session.IsCurrent.Should().BeTrue();
        session.ExpiresAt.Should().BeCloseTo(session.CreatedAt.AddHours(12), TimeSpan.FromSeconds(1));
        session.LastSeenAt.Should().BeOnOrAfter(session.CreatedAt);
        (await QueryAsync(cs, "select remember_me::text from identity.sessions")).Should().Equal("true");

        using HttpClient anonymous = NewClient(factory);
        (await anonymous.GetAsync(Sessions, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.DeleteAsync(Session(session.Id), Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_very_long_user_agent_is_truncated_to_512_characters()
    {
        (DemoHostFactory factory, string cs) = await CreateHostAsync();
        await using DemoHostFactory _ = factory;
        using HttpClient client = NewClient(factory);
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 " + new string('x', 900));

        (await client.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, Password), Ct)).EnsureSuccessStatusCode();

        (await QueryAsync(cs, "select length(user_agent)::text from identity.sessions")).Should().Equal("512");
    }

    // ---- Administrators ----------------------------------------------------------------------------------------

    [Fact]
    public async Task An_administrator_lists_and_ends_the_sessions_of_another_user_and_the_audit_log_records_it()
    {
        (DemoHostFactory factory, string cs) = await CreateHostAsync();
        await using DemoHostFactory _ = factory;
        Guid userId = await CreateUserAsync(factory, "plain@example.test");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        using HttpClient first = await SignInAsync(factory, "plain@example.test");
        using HttpClient second = await SignInAsync(factory, "plain@example.test");

        List<AdminSessionResponse> list = (await admin.GetFromJsonAsync<List<AdminSessionResponse>>(UserSessions(userId), Ct))!;

        list.Should().HaveCount(2);
        list.Should().OnlyContain(s => !s.IsCurrent, "only the caller's own current session is current");
        (await admin.DeleteAsync(UserSession(userId, list[0].Id), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await admin.GetFromJsonAsync<List<AdminSessionResponse>>(UserSessions(userId), Ct))!.Should().ContainSingle().Which.Id.Should().Be(list[1].Id);
        (await admin.DeleteAsync(UserSession(userId, list[0].Id), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.DeleteAsync(UserSession(userId, Guid.NewGuid()), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.GetAsync(UserSessions(Guid.NewGuid()), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Exactly one of the two clients lost its session.
        HttpStatusCode[] statuses = [(await first.GetAsync(Me, Ct)).StatusCode, (await second.GetAsync(Me, Ct)).StatusCode];
        statuses.Should().BeEquivalentTo([HttpStatusCode.OK, HttpStatusCode.Unauthorized]);

        (await QueryAsync(cs, "select count(*)::text from audit.audit_entries where action = 'users.sessions.revoke' and outcome = 'succeeded' and actor_email = 'admin@example.test' and target_id = '" + userId + "' and note is not null"))
            .Should().Equal("1");
    }

    [Fact]
    public async Task An_administrator_cannot_end_their_own_current_session_through_the_user_endpoint()
    {
        (DemoHostFactory factory, _) = await CreateHostAsync();
        await using DemoHostFactory __ = factory;
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        AdminSessionResponse mine = (await admin.GetFromJsonAsync<List<AdminSessionResponse>>(Sessions, Ct))!.Single();
        Guid adminId = (await admin.GetFromJsonAsync<CurrentUserResponse>(Me, Ct))!.Id;

        (await admin.GetFromJsonAsync<List<AdminSessionResponse>>(UserSessions(adminId), Ct))!.Single().IsCurrent.Should().BeTrue();
        HttpResponseMessage response = await admin.DeleteAsync(UserSession(adminId, mine.Id), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(response)).Should().Be("Use Sign out to end the session you are using.");
    }

    [Fact]
    public async Task The_user_session_endpoints_need_users_advanced_and_manage_rights_over_the_user()
    {
        (DemoHostFactory factory, _) = await CreateHostAsync();
        await using DemoHostFactory __ = factory;
        Guid plainId = await CreateUserAsync(factory, "plain@example.test");
        await CreateUserAsync(factory, "advanced@example.test", UsersModule.AdvancedPermission);
        await CreateUserAsync(factory, "reader@example.test", UsersModule.ReadPermission, UsersModule.WritePermission);
        using HttpClient plain = await SignInAsync(factory, "plain@example.test");
        using HttpClient advanced = await SignInAsync(factory, "advanced@example.test");
        using HttpClient reader = await SignInAsync(factory, "reader@example.test");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        Guid adminId = (await admin.GetFromJsonAsync<CurrentUserResponse>(Me, Ct))!.Id;
        Guid adminSession = (await admin.GetFromJsonAsync<List<AdminSessionResponse>>(Sessions, Ct))!.Single().Id;
        Guid plainSession = (await plain.GetFromJsonAsync<List<AdminSessionResponse>>(Sessions, Ct))!.Single().Id;

        // Without users.advanced: 403 on both.
        (await reader.GetAsync(UserSessions(plainId), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await reader.DeleteAsync(UserSession(plainId, plainSession), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // R10 (the same check as the other user actions): the target is a super-admin and the caller is not.
        (await advanced.GetAsync(UserSessions(adminId), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        HttpResponseMessage denied = await advanced.DeleteAsync(UserSession(adminId, adminSession), Ct);
        denied.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(denied)).Should().Be(UsersModule.ManageOnlyHeld);
        (await admin.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        // A user whose permissions the caller holds can be managed.
        (await advanced.DeleteAsync(UserSession(plainId, plainSession), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await plain.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using HttpClient anonymous = NewClient(factory);
        (await anonymous.GetAsync(UserSessions(plainId), Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Revoke_sessions_ends_every_record_of_the_user_and_ending_an_own_session_is_audited()
    {
        (DemoHostFactory factory, string cs) = await CreateHostAsync();
        await using DemoHostFactory _ = factory;
        Guid userId = await CreateUserAsync(factory, "plain@example.test");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        using HttpClient first = await SignInAsync(factory, "plain@example.test");
        using HttpClient second = await SignInAsync(factory, "plain@example.test");

        (await admin.PostAsync(new Uri($"/api/admin/users/{userId}/revoke-sessions", UriKind.Relative), content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await QueryAsync(cs, $"select revoked_reason from identity.sessions where user_id = '{userId}'")).Should().Equal("revoked-all", "revoked-all");
        (await first.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await second.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using HttpClient adminOther = await SignInAsync(factory, AdminEmail);
        Guid other = (await admin.GetFromJsonAsync<List<AdminSessionResponse>>(Sessions, Ct))!.Single(s => !s.IsCurrent).Id;
        (await admin.DeleteAsync(Session(other), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await QueryAsync(cs, "select count(*)::text from audit.audit_entries where action = 'account.sessions.revoke' and outcome = 'succeeded' and note is not null"))
            .Should().Equal("1");
    }

    // ---- last_seen_at, idle, expired ---------------------------------------------------------------------------

    [Fact]
    public async Task Sessions_signed_in_within_the_same_second_are_listed_most_recent_first()
    {
        var clock = new TestClock();
        (DemoHostFactory factory, string _) = await CreateHostAsync(clock: clock);
        await using DemoHostFactory host = factory;
        var ids = new List<Guid>();
        List<AdminSessionResponse> list = [];
        for (int i = 0; i < 4; i++)
        {
            using HttpClient client = await SignInAsync(factory, AdminEmail);
            list = (await client.GetFromJsonAsync<List<AdminSessionResponse>>(Sessions, Ct))!;
            ids.Add(list.Single(s => s.IsCurrent).Id);
            clock.Advance(TimeSpan.FromMilliseconds(100));
        }

        ids.Reverse();
        list.Select(s => s.Id).Should().Equal(ids);
    }

    [Fact]
    public async Task Last_seen_is_written_at_most_once_a_minute()
    {
        var clock = new TestClock();
        (DemoHostFactory factory, string cs) = await CreateHostAsync(clock: clock);
        await using DemoHostFactory _ = factory;
        using HttpClient client = await SignInAsync(factory, AdminEmail);
        DateTimeOffset created = await LastSeenAsync(cs);
        DateTimeOffset start = clock.GetUtcNow(); // the sign-in time in the record is cut to whole seconds

        clock.Advance(TimeSpan.FromSeconds(30));
        (await client.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await LastSeenAsync(cs)).Should().BeCloseTo(created, TimeSpan.FromMilliseconds(5));

        clock.Advance(TimeSpan.FromSeconds(31)); // 61 seconds after sign-in
        (await client.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await LastSeenAsync(cs)).Should().BeCloseTo(start + TimeSpan.FromSeconds(61), TimeSpan.FromMilliseconds(5));

        clock.Advance(TimeSpan.FromSeconds(10));
        (await client.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await LastSeenAsync(cs)).Should().BeCloseTo(start + TimeSpan.FromSeconds(61), TimeSpan.FromMilliseconds(5));
    }

    [Fact]
    public async Task Idle_and_expired_sessions_are_not_listed()
    {
        var clock = new TestClock();
        (DemoHostFactory factory, string cs) = await CreateHostAsync(clock: clock);
        await using DemoHostFactory _ = factory;
        using HttpClient idle = await SignInAsync(factory, AdminEmail);
        using HttpClient expired = await SignInAsync(factory, AdminEmail);
        using HttpClient active = await SignInAsync(factory, AdminEmail);
        Guid expiredId = (await expired.GetFromJsonAsync<List<AdminSessionResponse>>(Sessions, Ct))!.Single(s => s.IsCurrent).Id;
        await ExecuteAsync(cs, $"update identity.sessions set expires_at = '{clock.GetUtcNow().AddMinutes(-1):O}' where id = '{expiredId}'");

        // Keep "active" busy for 40 minutes; the other two sit idle.
        for (int i = 0; i < 4; i++)
        {
            clock.Advance(TimeSpan.FromMinutes(10));
            (await active.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        List<AdminSessionResponse> list = (await active.GetFromJsonAsync<List<AdminSessionResponse>>(Sessions, Ct))!;
        list.Should().ContainSingle().Which.IsCurrent.Should().BeTrue();
        (await idle.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await expired.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ---- Retention ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task Cleanup_deletes_records_revoked_or_expired_longer_ago_than_the_retention_period()
    {
        var clock = new TestClock();
        (DemoHostFactory factory, string cs) = await CreateHostAsync(
            new Dictionary<string, string?> { ["Admin:Security:SessionRetentionDays"] = "10" }, clock);
        await using DemoHostFactory _ = factory;
        Guid userId = await CreateUserAsync(factory, "plain@example.test");
        DateTimeOffset now = clock.GetUtcNow();

        Guid oldRevoked = await InsertAsync(cs, userId, now.AddDays(-30), now.AddDays(-29), revokedAt: now.AddDays(-11));
        Guid oldExpired = await InsertAsync(cs, userId, now.AddDays(-30), now.AddDays(-11), revokedAt: null);
        Guid recentRevoked = await InsertAsync(cs, userId, now.AddDays(-30), now.AddDays(-29), revokedAt: now.AddDays(-9));
        Guid recentExpired = await InsertAsync(cs, userId, now.AddDays(-30), now.AddDays(-9), revokedAt: null);
        Guid active = await InsertAsync(cs, userId, now.AddHours(-1), now.AddHours(11), revokedAt: null);

        using IServiceScope scope = factory.Services.CreateScope();
        int deleted = await scope.ServiceProvider.GetRequiredService<AdminSessionStore>().CleanupAsync(Ct);

        // recentRevoked also expired 29 days ago, which is older than the retention period, so it goes too.
        deleted.Should().Be(3);
        List<string> left = await QueryAsync(cs, "select id::text from identity.sessions where user_id = '" + userId + "'");
        left.Should().BeEquivalentTo([recentExpired.ToString(), active.ToString()]);
        left.Should().NotContain([oldRevoked.ToString(), oldExpired.ToString(), recentRevoked.ToString()]);
    }

    [Fact]
    public async Task The_retention_period_defaults_to_30_days()
    {
        (DemoHostFactory factory, _) = await CreateHostAsync();
        await using DemoHostFactory __ = factory;
        factory.CreateClient().Dispose();

        factory.Services.GetRequiredService<IOptions<AdminOptions>>().Value.Security.SessionRetentionDays.Should().Be(30);
    }

    // ---- Sign-in methods ---------------------------------------------------------------------------------------

    [Fact]
    public async Task Every_way_of_signing_in_records_its_method()
    {
        (DemoHostFactory factory, string cs) = await CreateHostAsync();
        await using DemoHostFactory _ = factory;

        string key;
        IReadOnlyList<string> recovery;
        using (HttpClient setup = await SignInAsync(factory, AdminEmail)) // password
        {
            HttpResponseMessage started = await setup.PostAsync(new Uri("/api/admin/account/two-factor/setup", UriKind.Relative), content: null, Ct);
            TwoFactorSetupResponse setupBody = (await started.Content.ReadFromJsonAsync<TwoFactorSetupResponse>(Ct))!;
            HttpResponseMessage enabled = await setup.PostAsJsonAsync(new Uri("/api/admin/account/two-factor/enable", UriKind.Relative), new EnableTwoFactorRequest(Totp.Now(setupBody.SharedKey)), Ct);
            enabled.EnsureSuccessStatusCode();
            key = setupBody.SharedKey;
            recovery = (await enabled.Content.ReadFromJsonAsync<RecoveryCodesResponse>(Ct))!.RecoveryCodes;
        }

        using (HttpClient byCode = NewClient(factory))
        {
            (await byCode.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, Password), Ct)).EnsureSuccessStatusCode();
            (await byCode.PostAsJsonAsync(LoginTwoFactor, new TwoFactorLoginRequest(Totp.Now(key), null), Ct)).EnsureSuccessStatusCode();
            (await byCode.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        using (HttpClient byRecovery = NewClient(factory))
        {
            (await byRecovery.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, Password), Ct)).EnsureSuccessStatusCode();
            (await byRecovery.PostAsJsonAsync(LoginTwoFactor, new TwoFactorLoginRequest(null, recovery[0]), Ct)).EnsureSuccessStatusCode();
            (await byRecovery.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        (await QueryAsync(cs, "select sign_in_method from identity.sessions order by sign_in_method"))
            .Should().Equal("password", "recovery-code", "two-factor");
    }

    [Fact]
    public void The_method_comes_from_the_endpoint_when_it_chose_one_else_from_the_amr_claim()
    {
        var none = new Dictionary<object, object?>();
        AdminSignInManager.SignInMethodOf(none, [new Claim("amr", "pwd")]).Should().Be("password");
        AdminSignInManager.SignInMethodOf(none, []).Should().Be("password");
        AdminSignInManager.SignInMethodOf(none, [new Claim("amr", "mfa")]).Should().Be("two-factor");
        AdminSignInManager.SignInMethodOf(none, [new Claim("amr", "passkey")]).Should().Be("passkey");
        AdminSignInManager.SignInMethodOf(new Dictionary<object, object?> { [AdminSessionStore.MethodItem] = "recovery-code" }, [new Claim("amr", "mfa")]).Should().Be("recovery-code");
    }

    // ---- Helpers -----------------------------------------------------------------------------------------------

    private async Task<(DemoHostFactory Factory, string ConnectionString)> CreateHostAsync(Dictionary<string, string?>? extra = null, TimeProvider? clock = null)
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        var settings = new Dictionary<string, string?>
        {
            ["Admin:Bootstrap:Email"] = AdminEmail,
            ["Admin:Bootstrap:Password"] = Password,
            ["Admin:Bootstrap:DisplayName"] = "Test Admin",
        };
        foreach ((string key, string? value) in extra ?? [])
        {
            settings[key] = value;
        }

        return (new DemoHostFactory(connectionString, settings, configureServices: clock is null ? null : services => services.AddSingleton(clock)), connectionString);
    }

    private static HttpClient NewClient(WebApplicationFactory<Program> factory)
    {
        HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        client.DefaultRequestHeaders.Add("X-Atya-Admin", "1");
        return client;
    }

    private static async Task<HttpClient> SignInAsync(WebApplicationFactory<Program> factory, string email)
    {
        HttpClient client = NewClient(factory);
        (await client.PostAsJsonAsync(Login, new LoginRequest(email, Password), Ct)).EnsureSuccessStatusCode();
        return client;
    }

    /// <summary>
    /// Calls <c>/auth/me</c> with a hand-made session cookie for the bootstrap admin, optionally carrying a session id claim.
    /// Without the claim it is what a cookie issued before session records existed looks like.
    /// </summary>
    private static async Task<HttpResponseMessage> SendWithCookieAsync(WebApplicationFactory<Program> factory, Guid? sessionId)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        SignInManager<AdminUser> signIn = scope.ServiceProvider.GetRequiredService<SignInManager<AdminUser>>();
        TimeProvider time = scope.ServiceProvider.GetRequiredService<TimeProvider>();
        AdminUser admin = (await users.FindByEmailAsync(AdminEmail))!;
        ClaimsPrincipal principal = await signIn.CreateUserPrincipalAsync(admin);
        var identity = (ClaimsIdentity)principal.Identity!;
        identity.AddClaim(AdminSession.CreateSignedInAt(time));
        if (sessionId is { } id)
        {
            identity.AddClaim(new Claim(AdminSession.SessionIdClaim, id.ToString()));
        }

        CookieAuthenticationOptions cookie = scope.ServiceProvider.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(IdentityConstants.ApplicationScheme);
        var properties = new AuthenticationProperties { IssuedUtc = time.GetUtcNow(), ExpiresUtc = time.GetUtcNow().AddMinutes(30) };
        string value = cookie.TicketDataFormat.Protect(new AuthenticationTicket(principal, properties, IdentityConstants.ApplicationScheme));

        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        using var request = new HttpRequestMessage(HttpMethod.Get, Me);
        request.Headers.Add("Cookie", $"{AdminServiceCollectionExtensions.SessionCookieName}={value}");
        request.Headers.Add("X-Atya-Admin", "1");
        return await client.SendAsync(request, Ct);
    }

    /// <summary>Creates a user; with permissions, in a role that holds exactly those (plus admin.access).</summary>
    private static async Task<Guid> CreateUserAsync(WebApplicationFactory<Program> factory, string email, params string[] permissions)
    {
        factory.CreateClient().Dispose(); // ensure the host (and migrations, bootstrap admin) started
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        RoleManager<AdminRole> roles = scope.ServiceProvider.GetRequiredService<RoleManager<AdminRole>>();

        var user = new AdminUser { UserName = email, Email = email, EmailConfirmed = true, DisplayName = email, CreatedAt = DateTimeOffset.UtcNow, LockoutEnabled = true };
        (await users.CreateAsync(user, Password)).Succeeded.Should().BeTrue();
        if (permissions.Length > 0)
        {
            var role = new AdminRole { Name = "role-" + Guid.NewGuid().ToString("N") };
            (await roles.CreateAsync(role)).Succeeded.Should().BeTrue();
            foreach (string permission in permissions.Append(AdminPermissions.AdminAccess))
            {
                await roles.AddClaimAsync(role, new Claim(AdminPermissions.ClaimType, permission));
            }

            await users.AddToRoleAsync(user, role.Name!);
        }

        return user.Id;
    }

    private static async Task<string?> DetailAsync(HttpResponseMessage response)
    {
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return document.RootElement.GetProperty("detail").GetString();
    }

    private static async Task<List<string>> QueryAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(Ct);
        var values = new List<string>();
        while (await reader.ReadAsync(Ct))
        {
            values.Add(reader.GetValue(0).ToString()!);
        }

        return values;
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<DateTimeOffset> LastSeenAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("select last_seen_at from identity.sessions limit 1", connection);
        return new DateTimeOffset(DateTime.SpecifyKind((DateTime)(await command.ExecuteScalarAsync(Ct))!, DateTimeKind.Utc));
    }

    private static async Task<Guid> InsertAsync(string connectionString, Guid userId, DateTimeOffset createdAt, DateTimeOffset expiresAt, DateTimeOffset? revokedAt)
    {
        Guid id = Guid.NewGuid();
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(
            "insert into identity.sessions (id, user_id, created_at, last_seen_at, expires_at, security_stamp, sign_in_method, remember_me, revoked_at, revoked_reason) " +
            "values (@id, @user, @created, @created, @expires, 'stamp', 'password', false, @revoked, @reason)",
            connection);
        command.Parameters.Add(new NpgsqlParameter("id", NpgsqlDbType.Uuid) { Value = id });
        command.Parameters.Add(new NpgsqlParameter("user", NpgsqlDbType.Uuid) { Value = userId });
        command.Parameters.Add(new NpgsqlParameter("created", NpgsqlDbType.TimestampTz) { Value = createdAt });
        command.Parameters.Add(new NpgsqlParameter("expires", NpgsqlDbType.TimestampTz) { Value = expiresAt });
        command.Parameters.Add(new NpgsqlParameter("revoked", NpgsqlDbType.TimestampTz) { Value = (object?)revokedAt ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter("reason", NpgsqlDbType.Text) { Value = revokedAt is null ? DBNull.Value : "revoked" });
        await command.ExecuteNonQueryAsync(Ct);
        return id;
    }

    /// <summary>A clock that starts at the real time and only moves when a test moves it.</summary>
    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => now;

        public void Advance(TimeSpan by) => now += by;
    }
}
