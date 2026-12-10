using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.Identity;
using Atya.Admin.Settings;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Atya.Admin.Tests;

/// <summary><c>GET /api/admin/audit/sign-ins</c>: sign-ins and failed sign-ins per day in a time zone, and the most failed emails.</summary>
[Collection(PostgresGroup.Name)]
public sealed class SignInReportTests(PostgresFixture postgres)
{
    private const string AdminEmail = "admin@example.test";
    private const string Password = "correct-horse-battery";

    private static readonly Uri Login = new("/api/admin/auth/login", UriKind.Relative);
    private static readonly Uri LoginTwoFactor = new("/api/admin/auth/login/two-factor", UriKind.Relative);
    private static readonly Uri Logout = new("/api/admin/auth/logout", UriKind.Relative);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Uri Url(string query = "") => new("/api/admin/audit/sign-ins" + query, UriKind.Relative);

    [Fact]
    public async Task Each_sign_in_method_counts_once_and_failures_are_counted_but_not_empty_forms()
    {
        var clock = new TestClock();
        await using DemoHostFactory factory = CreateHost(clock);
        using HttpClient admin = await SignInAsync(factory, AdminEmail); // sign-in 1
        await CreateUserAsync(factory, "twofa@example.test");

        string key;

        // Password sign-in (sign-in 2), then turn on two-factor and sign out.
        using (HttpClient own = await SignInAsync(factory, "twofa@example.test"))
        {
            TwoFactorSetupResponse setup = (await (await own.PostAsync(new Uri("/api/admin/account/two-factor/setup", UriKind.Relative), content: null, Ct)).Content.ReadFromJsonAsync<TwoFactorSetupResponse>(Ct))!;
            (await own.PostAsJsonAsync(new Uri("/api/admin/account/two-factor/enable", UriKind.Relative), new EnableTwoFactorRequest(Totp.Now(setup.SharedKey)), Ct)).EnsureSuccessStatusCode();
            await own.PostAsync(Logout, content: null, Ct);
            key = setup.SharedKey;
        }

        // The password step of a two-factor sign-in is not a sign-in; the code step is (sign-in 3), once.
        using (HttpClient client = NewClient(factory))
        {
            (await client.PostAsJsonAsync(Login, new LoginRequest("twofa@example.test", Password), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
            (await client.PostAsJsonAsync(LoginTwoFactor, new TwoFactorLoginRequest(Totp.Now(key), null), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // Wrong code (failed 1), wrong password (failed 2), unknown email (failed 3), empty form (400, not counted).
        using (HttpClient client = NewClient(factory))
        {
            await client.PostAsJsonAsync(Login, new LoginRequest("twofa@example.test", Password), Ct);
            (await client.PostAsJsonAsync(LoginTwoFactor, new TwoFactorLoginRequest(Totp.Wrong(key), null), Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await client.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, "wrong-password-abc"), Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await client.PostAsJsonAsync(Login, new LoginRequest("nobody@example.test", "wrong-password-xyz"), Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await client.PostAsJsonAsync(Login, new LoginRequest("", ""), Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        // Passkey sign-ins and invitations need a browser, so their entries are written as the endpoints write them.
        Guid someone = Guid.NewGuid();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        await SeedAsync(factory, "auth.login.passkey", 200, someone, "passkey@example.test", now);        // sign-in 4
        await SeedAsync(factory, "auth.login.passkey", 401, null, "passkey@example.test", now);           // failed 4
        await SeedAsync(factory, "auth.invitation.accept", 200, someone, "invited@example.test", now);     // sign-in 5
        await SeedAsync(factory, "auth.login.passkey.options", 200, someone, "passkey@example.test", now); // never counted
        await SeedAsync(factory, "auth.logout", 204, someone, "passkey@example.test", now);                // never counted

        SignInsResponse report = (await admin.GetFromJsonAsync<SignInsResponse>(Url("?days=1"), Ct))!;

        report.Days.Should().ContainSingle();
        report.Days[0].Date.Should().Be(now.UtcDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        report.Days[0].SignIns.Should().Be(5);
        report.Days[0].Failed.Should().Be(4);
    }

    [Fact]
    public async Task Days_follow_the_calendar_of_the_time_zone_oldest_first_ending_today_with_zero_days_present()
    {
        var clock = new TestClock();
        await using DemoHostFactory factory = CreateHost(clock);
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        // Berlin is UTC+2 in June: 2026-06-16 00:30 there.
        clock.Set(DateTimeOffset.Parse("2026-06-15T22:30:00Z", System.Globalization.CultureInfo.InvariantCulture));
        await SeedAsync(factory, "auth.login", 200, Guid.NewGuid(), "a@example.test", At("2026-06-14T21:59:59Z")); // Berlin day 14
        await SeedAsync(factory, "auth.login", 200, Guid.NewGuid(), "a@example.test", At("2026-06-14T22:00:00Z")); // Berlin day 15
        await SeedAsync(factory, "auth.login", 200, Guid.NewGuid(), "a@example.test", At("2026-06-15T21:59:59Z")); // Berlin day 15
        await SeedAsync(factory, "auth.login", 401, null, "a@example.test", At("2026-06-15T22:00:00Z"));          // Berlin day 16

        SignInsResponse berlin = (await admin.GetFromJsonAsync<SignInsResponse>(Url("?days=4&timeZone=Europe/Berlin"), Ct))!;

        berlin.TimeZone.Should().Be("Europe/Berlin");
        berlin.Days.Select(d => d.Date).Should().Equal("2026-06-13", "2026-06-14", "2026-06-15", "2026-06-16");
        berlin.Days.Select(d => d.SignIns).Should().Equal(0, 1, 2, 0);
        berlin.Days.Select(d => d.Failed).Should().Equal(0, 0, 0, 1);

        SignInsResponse utc = (await admin.GetFromJsonAsync<SignInsResponse>(Url("?days=3"), Ct))!;
        utc.TimeZone.Should().Be("UTC");
        utc.Days.Select(d => d.Date).Should().Equal("2026-06-13", "2026-06-14", "2026-06-15");
        utc.Days.Select(d => d.SignIns).Should().Equal(0, 2, 1);

        SignInsResponse defaults = (await admin.GetFromJsonAsync<SignInsResponse>(Url(), Ct))!;
        defaults.Days.Should().HaveCount(14);
        defaults.Days[^1].Date.Should().Be("2026-06-15");
        defaults.Days[0].Date.Should().Be("2026-06-02");
    }

    [Fact]
    public async Task A_short_day_and_a_long_day_at_a_daylight_saving_change_are_bucketed_correctly()
    {
        var clock = new TestClock();
        await using DemoHostFactory factory = CreateHost(clock);
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        Guid id = Guid.NewGuid();

        // Spring forward: Berlin, 2026-03-29 has 23 hours (starts 03-28T23:00Z, next day starts 03-29T22:00Z).
        clock.Set(At("2026-03-30T10:00:00Z"));
        await SeedAsync(factory, "auth.login", 200, id, "a@example.test", At("2026-03-28T22:59:59Z")); // 28th
        await SeedAsync(factory, "auth.login", 200, id, "a@example.test", At("2026-03-28T23:00:00Z")); // 29th
        await SeedAsync(factory, "auth.login", 200, id, "a@example.test", At("2026-03-29T21:59:59Z")); // 29th
        await SeedAsync(factory, "auth.login", 200, id, "a@example.test", At("2026-03-29T22:00:00Z")); // 30th
        await SeedAsync(factory, "auth.login", 200, id, "a@example.test", At("2026-03-29T22:30:00Z")); // 30th (a 24-hour day would put it on the 29th)
        SignInsResponse spring = (await admin.GetFromJsonAsync<SignInsResponse>(Url("?days=3&timeZone=Europe/Berlin"), Ct))!;
        spring.Days.Select(d => d.Date).Should().Equal("2026-03-28", "2026-03-29", "2026-03-30");
        spring.Days.Select(d => d.SignIns).Should().Equal(1, 2, 2);

        // Fall back: Berlin, 2026-10-25 has 25 hours (starts 10-24T22:00Z, next day starts 10-25T23:00Z).
        clock.Set(At("2026-10-26T10:00:00Z"));
        await SeedAsync(factory, "auth.login", 200, id, "a@example.test", At("2026-10-24T21:59:59Z")); // 24th, outside the two days asked for
        await SeedAsync(factory, "auth.login", 200, id, "a@example.test", At("2026-10-24T22:00:00Z")); // 25th
        await SeedAsync(factory, "auth.login", 200, id, "a@example.test", At("2026-10-25T22:30:00Z")); // 25th (a 24-hour day would put it on the 26th)
        await SeedAsync(factory, "auth.login", 200, id, "a@example.test", At("2026-10-25T23:00:00Z")); // 26th
        SignInsResponse autumn = (await admin.GetFromJsonAsync<SignInsResponse>(Url("?days=2&timeZone=Europe/Berlin"), Ct))!;
        autumn.Days.Select(d => d.Date).Should().Equal("2026-10-25", "2026-10-26");
        autumn.Days.Select(d => d.SignIns).Should().Equal(2, 1);
    }

    [Fact]
    public async Task Days_older_than_the_retention_setting_are_left_out_instead_of_shown_as_zero()
    {
        var clock = new TestClock();
        await using DemoHostFactory factory = CreateHost(clock);
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        HttpResponseMessage save = await admin.PutAsJsonAsync(new Uri("/api/admin/settings/audit.retention.days", UriKind.Relative), new { value = 7, version = 0 }, Ct);
        save.StatusCode.Should().Be(HttpStatusCode.OK);

        clock.Set(At("2026-06-15T12:00:00Z")); // the cut-off is 2026-06-08T12:00Z, so 06-08 is the oldest day that still has entries
        SignInsResponse report = (await admin.GetFromJsonAsync<SignInsResponse>(Url("?days=14"), Ct))!;

        report.Days.Should().HaveCount(8);
        report.Days[0].Date.Should().Be("2026-06-08");
        report.Days[^1].Date.Should().Be("2026-06-15");
    }

    [Fact]
    public async Task Top_failed_groups_emails_case_insensitively_orders_by_count_and_stops_at_five()
    {
        var clock = new TestClock();
        await using DemoHostFactory factory = CreateHost(clock);
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        clock.Set(At("2026-06-15T12:00:00Z"));

        await SeedAsync(factory, "auth.login", 401, null, "A@x.example", At("2026-06-15T08:00:00Z"));
        await SeedAsync(factory, "auth.login", 401, null, "a@x.example", At("2026-06-15T09:00:00Z"));
        await SeedAsync(factory, "auth.login.two-factor", 401, null, "a@X.EXAMPLE", At("2026-06-14T09:00:00Z"));
        await SeedAsync(factory, "auth.login", 401, null, "b@x.example", At("2026-06-15T07:00:00Z"));
        await SeedAsync(factory, "auth.login.passkey", 401, null, "b@x.example", At("2026-06-15T07:30:00Z"));
        foreach (string email in new[] { "c@x.example", "d@x.example", "e@x.example", "f@x.example" })
        {
            await SeedAsync(factory, "auth.login", 401, null, email, At("2026-06-15T06:00:00Z"));
        }

        await SeedAsync(factory, "auth.login", 401, null, null, At("2026-06-15T06:00:00Z"));                // no email
        await SeedAsync(factory, "auth.login", 400, null, "z@x.example", At("2026-06-15T06:00:00Z"));       // empty form
        await SeedAsync(factory, "auth.login", 400, null, "z@x.example", At("2026-06-15T06:01:00Z"));
        await SeedAsync(factory, "auth.logout", 401, null, "z@x.example", At("2026-06-15T06:02:00Z"));      // not a sign-in action
        await SeedAsync(factory, "auth.login", 401, null, "old@x.example", At("2026-05-01T06:00:00Z"));    // before the period

        SignInsResponse report = (await admin.GetFromJsonAsync<SignInsResponse>(Url("?days=14"), Ct))!;

        report.TopFailed.Should().HaveCount(5);
        report.TopFailed.Select(t => t.Email).Should().Equal("a@x.example", "b@x.example", "c@x.example", "d@x.example", "e@x.example");
        report.TopFailed[0].Count.Should().Be(3);
        report.TopFailed[0].LastAt.Should().Be(At("2026-06-15T09:00:00Z"));
        report.TopFailed[1].Count.Should().Be(2);
        report.TopFailed[2].Count.Should().Be(1);
        report.Days.Sum(d => d.Failed).Should().Be(10, "the 401 without an email counts in the day numbers but not in the top list");
    }

    [Fact]
    public async Task Invalid_days_and_time_zones_give_field_errors_and_the_permission_is_audit_read()
    {
        var clock = new TestClock();
        await using DemoHostFactory factory = CreateHost(clock);
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        await CreateUserAsync(factory, "plain@example.test", AdminPermissions.AdminAccess);
        await CreateUserAsync(factory, "reader@example.test", AdminPermissions.AdminAccess, AuditModule.ReadPermission);

        foreach (string days in new[] { "0", "31", "-1" })
        {
            HttpResponseMessage response = await admin.GetAsync(Url("?days=" + days), Ct);
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await ErrorsAsync(response)).Should().ContainKey("days").WhoseValue.Should().Equal("Days must be between 1 and 30.");
        }

        HttpResponseMessage zone = await admin.GetAsync(Url("?timeZone=Mars/Olympus"), Ct);
        zone.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(zone)).Should().ContainKey("timeZone").WhoseValue.Should().Equal("Unknown time zone.");

        Dictionary<string, string[]> both = await ErrorsAsync(await admin.GetAsync(Url("?days=99&timeZone=nope"), Ct));
        both.Keys.Should().BeEquivalentTo("days", "timeZone");

        using HttpClient plain = await SignInAsync(factory, "plain@example.test");
        (await plain.GetAsync(Url(), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using HttpClient reader = await SignInAsync(factory, "reader@example.test");
        HttpResponseMessage ok = await reader.GetAsync(Url(), Ct);
        ok.StatusCode.Should().Be(HttpStatusCode.OK, await ok.Content.ReadAsStringAsync(Ct));
    }

    private static DateTimeOffset At(string utc) => DateTimeOffset.Parse(utc, System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<Dictionary<string, string[]>> ErrorsAsync(HttpResponseMessage response)
    {
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return document.RootElement.GetProperty("errors").EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.EnumerateArray().Select(e => e.GetString()!).ToArray());
    }

    private DemoHostFactory CreateHost(TestClock clock) =>
        new(
            postgres.CreateDatabaseAsync().GetAwaiter().GetResult(),
            new Dictionary<string, string?>
            {
                ["Admin:Bootstrap:Email"] = AdminEmail,
                ["Admin:Bootstrap:Password"] = Password,
            },
            configureServices: services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(clock);
            });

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

    private static async Task CreateUserAsync(WebApplicationFactory<Program> factory, string email, params string[] permissions)
    {
        factory.CreateClient().Dispose();
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        RoleManager<AdminRole> roles = scope.ServiceProvider.GetRequiredService<RoleManager<AdminRole>>();
        var user = new AdminUser { UserName = email, Email = email, EmailConfirmed = true, CreatedAt = DateTimeOffset.UtcNow };
        (await users.CreateAsync(user, Password)).Succeeded.Should().BeTrue();
        if (permissions.Length > 0)
        {
            var role = new AdminRole { Name = "role-" + Guid.NewGuid().ToString("N") };
            (await roles.CreateAsync(role)).Succeeded.Should().BeTrue();
            foreach (string permission in permissions)
            {
                await roles.AddClaimAsync(role, new Claim(AdminPermissions.ClaimType, permission));
            }

            await users.AddToRoleAsync(user, role.Name!);
        }
    }

    private static async Task SeedAsync(WebApplicationFactory<Program> factory, string action, int status, Guid? actorId, string? email, DateTimeOffset at)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        AuditDbContext db = scope.ServiceProvider.GetRequiredService<AuditDbContext>();
        db.Entries.Add(new AuditEntryRow
        {
            OccurredAt = at,
            Action = action,
            Outcome = status is >= 200 and < 300 ? "succeeded" : "failed",
            StatusCode = status,
            ActorId = actorId,
            ActorEmail = email,
        });
        await db.SaveChangesAsync(Ct);
    }

    /// <summary>Real time until a test sets it.</summary>
    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset? fixedNow;

        public void Set(DateTimeOffset now) => fixedNow = now;

        public override DateTimeOffset GetUtcNow() => fixedNow ?? DateTimeOffset.UtcNow;
    }
}
