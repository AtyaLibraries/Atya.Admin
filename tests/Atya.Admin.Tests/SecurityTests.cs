using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Atya.Admin.Authorization;
using Atya.Admin.Modules;
using Atya.Admin.Identity;
using Atya.Admin.Users;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin.Tests;

[Collection(PostgresGroup.Name)]
public sealed partial class SecurityTests(PostgresFixture postgres)
{
    private const string AdminEmail = "admin@example.test";
    private const string Password = "correct-horse-battery";
    private const string NewPassword = "another-long-passphrase";

    private static readonly Uri Login = new("/api/admin/auth/login", UriKind.Relative);
    private static readonly Uri Me = new("/api/admin/auth/me", UriKind.Relative);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- CSRF -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Every_state_changing_endpoint_refuses_a_signed_in_super_admin_without_the_admin_header()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory, AdminEmail);
        client.DefaultRequestHeaders.Remove("X-Atya-Admin"); // what a cross-site form post looks like: the cookie is sent, the header is not

        List<(string Method, string Path)> endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<AdminEndpointMetadata>() is not null)
            .SelectMany(e => (e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["GET"])
                .Where(m => !HttpMethods.IsGet(m) && !HttpMethods.IsHead(m) && !HttpMethods.IsOptions(m))
                .Select(m => (m, RouteParameter().Replace(e.RoutePattern.RawText!, SampleValue))))
            .ToList();

        endpoints.Should().Contain(e => e.Path.TrimEnd('/') == "/api/admin/users" && e.Method == "POST", "the sweep must see the module endpoints");
        endpoints.Count.Should().BeGreaterThan(10);
        foreach ((string method, string path) in endpoints)
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), path) { Content = JsonContent.Create(new { }) };
            HttpResponseMessage response = await client.SendAsync(request, Ct);
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest, $"{method} {path} must require the X-Atya-Admin header");
            (await response.Content.ReadAsStringAsync(Ct)).Should().Contain("Missing admin request header", $"{method} {path} must be refused by the header check");
        }
    }

    // ---- Session timeouts -------------------------------------------------------------------------------------

    [Fact]
    public async Task An_idle_session_ends_after_the_idle_timeout()
    {
        var clock = new TestClock();
        await using DemoHostFactory factory = await CreateHostAsync(clock: clock);
        using HttpClient client = await SignInAsync(factory, AdminEmail);

        clock.Advance(TimeSpan.FromMinutes(29));
        (await client.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        clock.Advance(TimeSpan.FromMinutes(31));
        (await client.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Activity_keeps_a_session_alive_past_the_idle_timeout_but_not_past_the_absolute_lifetime()
    {
        var clock = new TestClock();
        await using DemoHostFactory factory = await CreateHostAsync(clock: clock);
        using HttpClient client = await SignInAsync(factory, AdminEmail);

        await ActAsync(client, clock, TimeSpan.FromHours(11) + TimeSpan.FromMinutes(40), TimeSpan.FromMinutes(20));
        (await client.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        clock.Advance(TimeSpan.FromMinutes(20)); // 12 hours since sign-in, but only 20 idle minutes
        (await client.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Remember_me_is_capped_by_the_absolute_lifetime()
    {
        var clock = new TestClock();
        await using DemoHostFactory factory = await CreateHostAsync(clock: clock);
        using HttpClient client = NewClient(factory);
        (await client.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, Password, RememberMe: true), Ct)).EnsureSuccessStatusCode();

        await ActAsync(client, clock, TimeSpan.FromHours(11) + TimeSpan.FromMinutes(40), TimeSpan.FromMinutes(20));
        (await client.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        clock.Advance(TimeSpan.FromMinutes(25));
        (await client.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task The_absolute_lifetime_counts_from_sign_in_even_after_the_session_was_refreshed()
    {
        var clock = new TestClock();
        await using DemoHostFactory factory = await CreateHostAsync(clock: clock);
        using HttpClient client = await SignInAsync(factory, AdminEmail);

        await ActAsync(client, clock, TimeSpan.FromHours(1), TimeSpan.FromMinutes(20));
        (await client.PostAsync(new Uri("/api/admin/account/sign-out-others", UriKind.Relative), content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.PostAsJsonAsync(new Uri("/api/admin/account/change-password", UriKind.Relative), new ChangePasswordRequest(Password, NewPassword), Ct))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        await ActAsync(client, clock, TimeSpan.FromHours(10) + TimeSpan.FromMinutes(40), TimeSpan.FromMinutes(20));
        (await client.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        clock.Advance(TimeSpan.FromMinutes(20)); // 12 hours after the original sign-in
        (await client.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Timeouts_follow_the_configuration()
    {
        var clock = new TestClock();
        await using DemoHostFactory factory = await CreateHostAsync(new Dictionary<string, string?>
        {
            ["Admin:Security:IdleTimeoutMinutes"] = "5",
            ["Admin:Security:AbsoluteSessionHours"] = "1",
        }, clock);
        using HttpClient client = await SignInAsync(factory, AdminEmail);

        await ActAsync(client, clock, TimeSpan.FromMinutes(50), TimeSpan.FromMinutes(4));
        (await client.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        clock.Advance(TimeSpan.FromMinutes(11));
        (await client.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public void A_principal_without_the_sign_in_claim_has_no_sign_in_time()
    {
        AdminSession.TryGetSignedInAt(new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity()), out _).Should().BeFalse();
    }

    private static async Task ActAsync(HttpClient client, TestClock clock, TimeSpan total, TimeSpan step)
    {
        for (TimeSpan elapsed = TimeSpan.Zero; elapsed < total; elapsed += step)
        {
            clock.Advance(step);
            (await client.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK, $"the session is active {elapsed + step} after sign-in");
        }
    }

    // ---- Password rules ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData("password")]
    [InlineData("PassWord")]
    [InlineData("123456")]
    public async Task Common_passwords_are_rejected_regardless_of_case(string common)
    {
        var validator = new AdminPasswordValidator();

        IdentityResult result = await validator.ValidateAsync(null!, new AdminUser { Email = "zed@example.test", DisplayName = "Zed" }, common);

        result.Errors.Should().ContainSingle(e => e.Code == "CommonPassword" && e.Description == "This password is too common. Choose a less predictable one.");
    }

    [Theory]
    [InlineData("my-alice-secret-phrase", "alice@example.test", "Someone Else", true)]
    [InlineData("MY-ALICE-secret-phrase", "alice@example.test", "Someone Else", true)]
    [InlineData("the-quick-SOMEONE ELSE-brown-x", "q@example.test", "Someone Else", true)]
    [InlineData("a-completely-unrelated-phrase", "alice@example.test", "Someone Else", false)]
    [InlineData("bob-is-too-short-to-count-1", "bob@example.test", "Bob", false)]
    [InlineData("example-test-domain-is-fine", "alice@example.test", "Someone Else", false)]
    public async Task Passwords_containing_the_name_or_email_local_part_are_rejected(string password, string email, string displayName, bool rejected)
    {
        var validator = new AdminPasswordValidator();

        IdentityResult result = await validator.ValidateAsync(null!, new AdminUser { Email = email, DisplayName = displayName }, password);

        result.Succeeded.Should().Be(!rejected);
        if (rejected)
        {
            result.Errors.Should().ContainSingle(e => e.Code == "PasswordContainsPersonalInfo" && e.Description == "The password must not contain your name or email.");
        }
    }

    [Fact]
    public async Task Create_user_applies_the_common_and_personal_info_rules_under_the_password_field()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        HttpResponseMessage common = await admin.PostAsJsonAsync(new Uri("/api/admin/users", UriKind.Relative), new CreateUserRequest("zed@example.test", "Zed Person", "password"), Ct);
        HttpResponseMessage personal = await admin.PostAsJsonAsync(new Uri("/api/admin/users", UriKind.Relative), new CreateUserRequest("carol@example.test", "Carol Person", "carol-has-a-long-password"), Ct);

        (await ErrorsAsync(common))["password"].Should().Contain("This password is too common. Choose a less predictable one.");
        (await ErrorsAsync(personal)).Should().ContainSingle().Which.Value.Should().Equal("The password must not contain your name or email.");
    }

    [Fact]
    public async Task Reset_password_applies_the_rules_under_the_new_password_field()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "dave@example.test", "Dave Person");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        var url = new Uri($"/api/admin/users/{id}/reset-password", UriKind.Relative);

        HttpResponseMessage common = await admin.PostAsJsonAsync(url, new ResetPasswordRequest("qwerty"), Ct);
        HttpResponseMessage personal = await admin.PostAsJsonAsync(url, new ResetPasswordRequest("long-passphrase-for-DAVE-1"), Ct);
        HttpResponseMessage byName = await admin.PostAsJsonAsync(url, new ResetPasswordRequest("long-dave person-passphrase"), Ct);

        (await ErrorsAsync(common))["newPassword"].Should().Contain("This password is too common. Choose a less predictable one.");
        (await ErrorsAsync(personal))["newPassword"].Should().Equal("The password must not contain your name or email.");
        (await ErrorsAsync(byName))["newPassword"].Should().Equal("The password must not contain your name or email.");
    }

    [Fact]
    public async Task Change_password_applies_the_rules_under_the_new_password_field()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory, AdminEmail);
        var url = new Uri("/api/admin/account/change-password", UriKind.Relative);

        HttpResponseMessage common = await client.PostAsJsonAsync(url, new ChangePasswordRequest(Password, "football"), Ct);
        HttpResponseMessage personal = await client.PostAsJsonAsync(url, new ChangePasswordRequest(Password, "my-admin-passphrase-1"), Ct);

        (await ErrorsAsync(common))["newPassword"].Should().Contain("This password is too common. Choose a less predictable one.");
        (await ErrorsAsync(personal))["newPassword"].Should().Equal("The password must not contain your name or email.");
    }

    // ---- Helpers ----------------------------------------------------------------------------------------------

    [GeneratedRegex(@"/admin/assets/[^""']+\.js")]
    private static partial Regex AssetPath();

    [GeneratedRegex(@"<script(?![^>]*\bsrc=)|<style|\sstyle=|\sonclick=", RegexOptions.IgnoreCase)]
    private static partial Regex InlineScriptOrStyle();

    [GeneratedRegex(@"\{[^}]*\}")]
    private static partial Regex RouteParameter();

    private static string SampleValue(Match parameter) =>
        parameter.Value.Contains(":long", StringComparison.Ordinal) || parameter.Value.Contains(":int", StringComparison.Ordinal)
            ? "1"
            : Guid.Empty.ToString();

    private static async Task<Dictionary<string, string[]>> ErrorsAsync(HttpResponseMessage response)
    {
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return document.RootElement.GetProperty("errors").EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.EnumerateArray().Select(e => e.GetString()!).ToArray());
    }

    private async Task<DemoHostFactory> CreateHostAsync(Dictionary<string, string?>? extra = null, TestClock? clock = null)
    {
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

        return new DemoHostFactory(
            await postgres.CreateDatabaseAsync(),
            settings,
            configureServices: clock is null ? null : services => services.AddSingleton<TimeProvider>(clock));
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

    private static async Task<Guid> CreateUserAsync(WebApplicationFactory<Program> factory, string email, string displayName)
    {
        factory.CreateClient().Dispose(); // ensure the host (and migrations) started
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        var user = new AdminUser { UserName = email, Email = email, DisplayName = displayName, CreatedAt = DateTimeOffset.UtcNow };
        (await users.CreateAsync(user, Password)).Succeeded.Should().BeTrue();
        return user.Id;
    }

    /// <summary>A clock that starts at the real time and only moves when a test moves it.</summary>
    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => now;

        public void Advance(TimeSpan by) => now += by;
    }
}
