using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.Identity;
using Atya.Admin.Modules;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Atya.Admin.Tests;

/// <summary>Two-factor sign-in with an authenticator app (7.3): the login step, the account endpoints and the super-admin requirement.</summary>
[Collection(PostgresGroup.Name)]
public sealed partial class TwoFactorTests(PostgresFixture postgres)
{
    private const string AdminEmail = "admin@example.test";
    private const string Password = "correct-horse-battery";

    private static readonly Uri Login = new("/api/admin/auth/login", UriKind.Relative);
    private static readonly Uri LoginTwoFactor = new("/api/admin/auth/login/two-factor", UriKind.Relative);
    private static readonly Uri Logout = new("/api/admin/auth/logout", UriKind.Relative);
    private static readonly Uri Me = new("/api/admin/auth/me", UriKind.Relative);
    private static readonly Uri Status = new("/api/admin/account/two-factor", UriKind.Relative);
    private static readonly Uri Setup = new("/api/admin/account/two-factor/setup", UriKind.Relative);
    private static readonly Uri Enable = new("/api/admin/account/two-factor/enable", UriKind.Relative);
    private static readonly Uri Disable = new("/api/admin/account/two-factor/disable", UriKind.Relative);
    private static readonly Uri NewCodes = new("/api/admin/account/two-factor/recovery-codes", UriKind.Relative);
    private static readonly Uri ForgetBrowser = new("/api/admin/account/two-factor/forget-browser", UriKind.Relative);
    private static readonly Uri Profile = new("/api/admin/account/profile", UriKind.Relative);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- Setup and enable --------------------------------------------------------------------------------------

    [Fact]
    public async Task Setup_returns_the_key_in_blocks_of_four_and_an_authenticator_uri()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory);

        HttpResponseMessage response = await client.PostAsync(Setup, content: null, Ct);
        TwoFactorSetupResponse? setup = await response.Content.ReadFromJsonAsync<TwoFactorSetupResponse>(Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        setup!.SharedKey.Should().MatchRegex("^[a-z2-7]{4}( [a-z2-7]{4})+( [a-z2-7]{1,3})?$");
        string secret = setup.SharedKey.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        setup.AuthenticatorUri.Should().Be($"otpauth://totp/Atya%20Admin:admin%40example.test?secret={secret}&issuer=Atya%20Admin&digits=6");

        // Still off, and the caller's session survived the key reset.
        (await client.GetFromJsonAsync<TwoFactorStatusResponse>(Status, Ct))!.Enabled.Should().BeFalse();
        (await client.GetFromJsonAsync<CurrentUserResponse>(Me, Ct))!.TwoFactorEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task Setup_creates_a_new_key_each_time_while_two_factor_is_off()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory);

        string first = (await SetupAsync(client)).SharedKey;
        string second = (await SetupAsync(client)).SharedKey;

        second.Should().NotBe(first);
    }

    [Fact]
    public async Task Enable_with_a_wrong_code_is_rejected_on_the_code_field_and_leaves_two_factor_off()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory);
        TwoFactorSetupResponse setup = await SetupAsync(client);

        HttpResponseMessage wrong = await client.PostAsJsonAsync(Enable, new EnableTwoFactorRequest(Totp.Wrong(setup.SharedKey)), Ct);
        HttpResponseMessage empty = await client.PostAsJsonAsync(Enable, new EnableTwoFactorRequest(""), Ct);

        wrong.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(wrong))["code"].Should().Equal("The code is not valid.");
        empty.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(empty)).Should().ContainKey("code");
        (await client.GetFromJsonAsync<TwoFactorStatusResponse>(Status, Ct))!.Enabled.Should().BeFalse();
    }

    [Fact]
    public async Task Enable_without_setup_is_rejected()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory);

        HttpResponseMessage response = await client.PostAsJsonAsync(Enable, new EnableTwoFactorRequest("123456"), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(response))["code"].Should().Equal("The code is not valid.");
    }

    [Fact]
    public async Task Enable_with_a_valid_code_returns_ten_recovery_codes_and_turns_two_factor_on()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory);
        TwoFactorSetupResponse setup = await SetupAsync(client);

        HttpResponseMessage response = await client.PostAsJsonAsync(Enable, new EnableTwoFactorRequest(Totp.Now(setup.SharedKey)), Ct);
        RecoveryCodesResponse? codes = await response.Content.ReadFromJsonAsync<RecoveryCodesResponse>(Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        codes!.RecoveryCodes.Should().HaveCount(10).And.OnlyHaveUniqueItems().And.OnlyContain(c => !string.IsNullOrWhiteSpace(c));
        TwoFactorStatusResponse? status = await client.GetFromJsonAsync<TwoFactorStatusResponse>(Status, Ct);
        status!.Enabled.Should().BeTrue();
        status.RecoveryCodesLeft.Should().Be(10);
        status.BrowserRemembered.Should().BeFalse();
        (await client.GetFromJsonAsync<CurrentUserResponse>(Me, Ct))!.TwoFactorEnabled.Should().BeTrue();

        // Once it is on, the key is neither replaced nor shown again, and it cannot be enabled twice.
        (await client.PostAsync(Setup, content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.PostAsJsonAsync(Enable, new EnableTwoFactorRequest(Totp.Now(setup.SharedKey)), Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Enable_keeps_this_session_and_ends_the_others()
    {
        await using DemoHostFactory baseFactory = await CreateHostAsync();
        await using WebApplicationFactory<Program> factory = WithImmediateSecurityStampCheck(baseFactory);
        using HttpClient current = await SignInAsync(factory);
        using HttpClient other = await SignInAsync(factory);
        (await other.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        TwoFactorSetupResponse setup = await SetupAsync(current);
        (await current.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK, "setting up refreshes the caller's own session");

        (await current.PostAsJsonAsync(Enable, new EnableTwoFactorRequest(Totp.Now(setup.SharedKey)), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await current.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await other.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ---- Sign-in ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_password_step_with_two_factor_on_returns_two_factor_required_and_no_session()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        await EnableTwoFactorAsync(factory);
        using HttpClient client = NewClient(factory);

        HttpResponseMessage response = await client.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, Password), Ct);
        string body = await response.Content.ReadAsStringAsync(Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using (JsonDocument json = JsonDocument.Parse(body))
        {
            json.RootElement.GetProperty("twoFactorRequired").GetBoolean().Should().BeTrue();
            json.RootElement.EnumerateObject().Select(p => p.Name).Should().Equal("twoFactorRequired");
        }

        response.Headers.GetValues("Set-Cookie").Should().NotContain(c => c.StartsWith(AdminServiceCollectionExtensions.SessionCookieName, StringComparison.Ordinal));
        (await client.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_valid_code_completes_the_sign_in_with_a_full_session()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        string key = await EnableTwoFactorAsync(factory);
        using HttpClient client = NewClient(factory);
        await client.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, Password), Ct);

        HttpResponseMessage response = await client.PostAsJsonAsync(LoginTwoFactor, new TwoFactorLoginRequest(Totp.Now(key), null), Ct);
        CurrentUserResponse? user = await response.Content.ReadFromJsonAsync<CurrentUserResponse>(Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        user!.Email.Should().Be(AdminEmail);
        user.TwoFactorEnabled.Should().BeTrue();
        user.TwoFactorSetupRequired.Should().BeFalse();
        user.Permissions.Should().Contain(AdminPermissions.AdminAccess);
        response.Headers.GetValues("Set-Cookie").Should().Contain(c => c.StartsWith(AdminServiceCollectionExtensions.SessionCookieName, StringComparison.Ordinal));

        // The session cookie carries the sign-in time (a session without it is rejected), so the session works.
        (await client.GetFromJsonAsync<CurrentUserResponse>(Me, Ct))!.Email.Should().Be(AdminEmail);
    }

    [Fact]
    public async Task A_code_typed_with_spaces_is_accepted()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        string key = await EnableTwoFactorAsync(factory);
        using HttpClient client = NewClient(factory);
        await client.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, Password), Ct);
        string code = Totp.Now(key);

        HttpResponseMessage response = await client.PostAsJsonAsync(LoginTwoFactor, new TwoFactorLoginRequest(code[..3] + " " + code[3..], null), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_wrong_code_is_refused_and_leaves_the_pending_sign_in_open()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        string key = await EnableTwoFactorAsync(factory);
        using HttpClient client = NewClient(factory);
        await client.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, Password), Ct);

        HttpResponseMessage wrong = await client.PostAsJsonAsync(LoginTwoFactor, new TwoFactorLoginRequest(Totp.Wrong(key), null), Ct);

        wrong.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await DetailAsync(wrong)).Should().Be("The code is not valid.");
        (await client.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.PostAsJsonAsync(LoginTwoFactor, new TwoFactorLoginRequest(Totp.Now(key), null), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_second_step_without_a_password_step_is_refused()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        string key = await EnableTwoFactorAsync(factory);
        using HttpClient client = NewClient(factory);

        HttpResponseMessage response = await client.PostAsJsonAsync(LoginTwoFactor, new TwoFactorLoginRequest(Totp.Now(key), null), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await DetailAsync(response)).Should().Be("Sign in with your password first.");
        (await client.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "  ")]
    [InlineData("123456", "ABCDE-FGHIJ")]
    public async Task The_second_step_needs_exactly_one_of_code_and_recovery_code(string? code, string? recoveryCode)
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = NewClient(factory);

        HttpResponseMessage response = await client.PostAsJsonAsync(LoginTwoFactor, new TwoFactorLoginRequest(code, recoveryCode), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_recovery_code_signs_in_once_and_only_once()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        IReadOnlyList<string> recoveryCodes = (await EnableTwoFactorWithCodesAsync(factory)).RecoveryCodes;
        string recoveryCode = recoveryCodes[0];

        using HttpClient first = NewClient(factory);
        await first.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, Password), Ct);
        HttpResponseMessage used = await first.PostAsJsonAsync(LoginTwoFactor, new TwoFactorLoginRequest(null, recoveryCode), Ct);

        used.StatusCode.Should().Be(HttpStatusCode.OK);
        (await first.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await first.GetFromJsonAsync<TwoFactorStatusResponse>(Status, Ct))!.RecoveryCodesLeft.Should().Be(9);

        using HttpClient second = NewClient(factory);
        await second.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, Password), Ct);
        HttpResponseMessage again = await second.PostAsJsonAsync(LoginTwoFactor, new TwoFactorLoginRequest(null, recoveryCode), Ct);

        again.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await second.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Another one of the ten still works.
        (await second.PostAsJsonAsync(LoginTwoFactor, new TwoFactorLoginRequest(null, recoveryCodes[1]), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Wrong_codes_count_towards_the_lockout()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        string key = await EnableTwoFactorAsync(factory);
        using HttpClient client = NewClient(factory);
        await client.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, Password), Ct);
        string wrong = Totp.Wrong(key);

        for (int attempt = 1; attempt <= 4; attempt++)
        {
            HttpResponseMessage failed = await client.PostAsJsonAsync(LoginTwoFactor, new TwoFactorLoginRequest(wrong, null), Ct);
            (await DetailAsync(failed)).Should().Be("The code is not valid.", $"attempt {attempt}");
        }

        HttpResponseMessage locking = await client.PostAsJsonAsync(LoginTwoFactor, new TwoFactorLoginRequest(wrong, null), Ct);
        HttpResponseMessage afterwards = await client.PostAsJsonAsync(LoginTwoFactor, new TwoFactorLoginRequest(Totp.Now(key), null), Ct);

        locking.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await DetailAsync(locking)).Should().Contain("locked");
        afterwards.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await DetailAsync(afterwards)).Should().Contain("locked");
    }

    [Fact]
    public async Task Remember_this_browser_skips_the_second_step_until_the_browser_is_forgotten()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        string key = await EnableTwoFactorAsync(factory);
        using HttpClient client = NewClient(factory);
        await client.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, Password), Ct);
        (await client.PostAsJsonAsync(LoginTwoFactor, new TwoFactorLoginRequest(Totp.Now(key), null, RememberBrowser: true), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetFromJsonAsync<TwoFactorStatusResponse>(Status, Ct))!.BrowserRemembered.Should().BeTrue();

        (await client.PostAsync(Logout, content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        HttpResponseMessage remembered = await client.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, Password), Ct);
        (await remembered.Content.ReadFromJsonAsync<CurrentUserResponse>(Ct))!.Email.Should().Be(AdminEmail, "a remembered browser gets the session straight away");
        (await client.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await client.PostAsync(ForgetBrowser, content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.GetFromJsonAsync<TwoFactorStatusResponse>(Status, Ct))!.BrowserRemembered.Should().BeFalse();
        (await client.PostAsync(Logout, content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        HttpResponseMessage forgotten = await client.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, Password), Ct);
        (await forgotten.Content.ReadAsStringAsync(Ct)).Should().Contain("twoFactorRequired");
        (await client.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Without_remember_this_browser_the_second_step_is_needed_every_time()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        string key = await EnableTwoFactorAsync(factory);
        using HttpClient client = NewClient(factory);
        await client.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, Password), Ct);
        (await client.PostAsJsonAsync(LoginTwoFactor, new TwoFactorLoginRequest(Totp.Now(key), null), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        await client.PostAsync(Logout, content: null, Ct);

        HttpResponseMessage again = await client.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, Password), Ct);

        (await again.Content.ReadAsStringAsync(Ct)).Should().Contain("twoFactorRequired");
    }

    // ---- Turning it off, new recovery codes -------------------------------------------------------------------

    [Fact]
    public async Task Disable_needs_the_current_password_and_then_sign_in_is_by_password_alone()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory);
        TwoFactorSetupResponse setup = await SetupAsync(client);
        await client.PostAsJsonAsync(Enable, new EnableTwoFactorRequest(Totp.Now(setup.SharedKey)), Ct);

        HttpResponseMessage wrong = await client.PostAsJsonAsync(Disable, new TwoFactorPasswordRequest("not-my-password-1"), Ct);
        HttpResponseMessage empty = await client.PostAsJsonAsync(Disable, new TwoFactorPasswordRequest(""), Ct);

        wrong.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(wrong))["currentPassword"].Should().Equal("The current password is incorrect.");
        empty.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetFromJsonAsync<TwoFactorStatusResponse>(Status, Ct))!.Enabled.Should().BeTrue();

        HttpResponseMessage disabled = await client.PostAsJsonAsync(Disable, new TwoFactorPasswordRequest(Password), Ct);

        disabled.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.GetFromJsonAsync<TwoFactorStatusResponse>(Status, Ct))!.Enabled.Should().BeFalse();
        (await client.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK, "the caller's session survives");
        using HttpClient anonymous = NewClient(factory);
        HttpResponseMessage login = await anonymous.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, Password), Ct);
        (await login.Content.ReadFromJsonAsync<CurrentUserResponse>(Ct))!.TwoFactorEnabled.Should().BeFalse();
        (await anonymous.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        // The old key is gone: setting up again gives a different one.
        (await SetupAsync(client)).SharedKey.Should().NotBe(setup.SharedKey);
    }

    [Fact]
    public async Task Disable_when_two_factor_is_off_is_rejected()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory);

        HttpResponseMessage response = await client.PostAsJsonAsync(Disable, new TwoFactorPasswordRequest(Password), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Disable_ends_the_other_sessions()
    {
        await using DemoHostFactory baseFactory = await CreateHostAsync();
        await using WebApplicationFactory<Program> factory = WithImmediateSecurityStampCheck(baseFactory);
        using HttpClient current = await SignInAsync(factory);
        TwoFactorSetupResponse setup = await SetupAsync(current);
        await current.PostAsJsonAsync(Enable, new EnableTwoFactorRequest(Totp.Now(setup.SharedKey)), Ct);
        using HttpClient other = NewClient(factory);
        await other.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, Password), Ct);
        (await other.PostAsJsonAsync(LoginTwoFactor, new TwoFactorLoginRequest(Totp.Now(setup.SharedKey), null), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await current.PostAsJsonAsync(Disable, new TwoFactorPasswordRequest(Password), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await current.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await other.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task New_recovery_codes_need_the_current_password_replace_the_old_ones_and_end_other_sessions()
    {
        await using DemoHostFactory baseFactory = await CreateHostAsync();
        await using WebApplicationFactory<Program> factory = WithImmediateSecurityStampCheck(baseFactory);
        using HttpClient current = await SignInAsync(factory);
        TwoFactorSetupResponse setup = await SetupAsync(current);
        RecoveryCodesResponse oldCodes = (await (await current.PostAsJsonAsync(Enable, new EnableTwoFactorRequest(Totp.Now(setup.SharedKey)), Ct)).Content.ReadFromJsonAsync<RecoveryCodesResponse>(Ct))!;
        using HttpClient other = NewClient(factory);
        await other.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, Password), Ct);
        await other.PostAsJsonAsync(LoginTwoFactor, new TwoFactorLoginRequest(Totp.Now(setup.SharedKey), null), Ct);

        HttpResponseMessage wrong = await current.PostAsJsonAsync(NewCodes, new TwoFactorPasswordRequest("not-my-password-1"), Ct);
        wrong.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(wrong))["currentPassword"].Should().Equal("The current password is incorrect.");

        HttpResponseMessage response = await current.PostAsJsonAsync(NewCodes, new TwoFactorPasswordRequest(Password), Ct);
        RecoveryCodesResponse? newCodes = await response.Content.ReadFromJsonAsync<RecoveryCodesResponse>(Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        newCodes!.RecoveryCodes.Should().HaveCount(10).And.NotIntersectWith(oldCodes.RecoveryCodes);
        (await current.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await other.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using HttpClient oldCodeClient = NewClient(factory);
        await oldCodeClient.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, Password), Ct);
        (await oldCodeClient.PostAsJsonAsync(LoginTwoFactor, new TwoFactorLoginRequest(null, oldCodes.RecoveryCodes[0]), Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await oldCodeClient.PostAsJsonAsync(LoginTwoFactor, new TwoFactorLoginRequest(null, newCodes.RecoveryCodes[0]), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task New_recovery_codes_while_two_factor_is_off_are_rejected()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory);

        (await client.PostAsJsonAsync(NewCodes, new TwoFactorPasswordRequest(Password), Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task The_account_two_factor_endpoints_reject_anonymous_callers()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient anonymous = NewClient(factory);

        (await anonymous.GetAsync(Status, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.PostAsync(Setup, content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.PostAsJsonAsync(Enable, new EnableTwoFactorRequest("123456"), Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.PostAsJsonAsync(Disable, new TwoFactorPasswordRequest(Password), Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.PostAsJsonAsync(NewCodes, new TwoFactorPasswordRequest(Password), Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.PostAsync(ForgetBrowser, content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ---- Requiring it for super-admins -------------------------------------------------------------------------

    [Fact]
    public async Task Without_the_requirement_a_super_admin_without_two_factor_has_every_permission()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory);

        CurrentUserResponse? me = await client.GetFromJsonAsync<CurrentUserResponse>(Me, Ct);

        me!.TwoFactorSetupRequired.Should().BeFalse();
        me.Permissions.Should().Contain(AdminPermissions.AdminAccess);
        (await client.GetAsync(new Uri("/api/admin/manifest", UriKind.Relative), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task With_the_requirement_a_super_admin_without_two_factor_or_a_passkey_gets_403_everywhere_but_the_account()
    {
        await using DemoHostFactory factory = await CreateHostAsync(requireTwoFactor: true);
        using HttpClient client = await SignInAsync(factory);

        CurrentUserResponse? me = await client.GetFromJsonAsync<CurrentUserResponse>(Me, Ct);
        me!.TwoFactorSetupRequired.Should().BeTrue();
        me.Permissions.Should().BeEmpty();

        List<(string Method, string Path)> endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<AdminEndpointMetadata>() is not null)
            .Where(e => !e.RoutePattern.RawText!.StartsWith("/api/admin/auth", StringComparison.OrdinalIgnoreCase)
                && !e.RoutePattern.RawText.StartsWith("/api/admin/account", StringComparison.OrdinalIgnoreCase))
            .SelectMany(e => (e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["GET"])
                .Select(m => (m, RouteParameter().Replace(e.RoutePattern.RawText!, SampleValue))))
            .ToList();

        endpoints.Should().Contain(e => e.Method == "GET" && e.Path == "/api/admin/manifest");
        endpoints.Should().Contain(e => e.Method == "POST" && e.Path.TrimEnd('/') == "/api/admin/users");
        endpoints.Count.Should().BeGreaterThan(20);
        foreach ((string method, string path) in endpoints)
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), path);
            if (!HttpMethods.IsGet(method) && !HttpMethods.IsDelete(method))
            {
                request.Content = JsonContent.Create(new { });
            }

            HttpResponseMessage response = await client.SendAsync(request, Ct);
            response.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"{method} {path} must be refused until two-factor is set up");
        }

        // The account endpoints and sign-out keep working, so the user can set it up.
        (await client.PutAsJsonAsync(Profile, new UpdateProfileRequest("Still Works"), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetFromJsonAsync<TwoFactorStatusResponse>(Status, Ct))!.Enabled.Should().BeFalse();
        (await client.PostAsync(Setup, content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task With_the_requirement_the_sign_in_response_says_setup_is_required()
    {
        await using DemoHostFactory factory = await CreateHostAsync(requireTwoFactor: true);
        using HttpClient client = NewClient(factory);

        HttpResponseMessage response = await client.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, Password), Ct);
        CurrentUserResponse? user = await response.Content.ReadFromJsonAsync<CurrentUserResponse>(Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        user!.TwoFactorSetupRequired.Should().BeTrue();
        user.Permissions.Should().BeEmpty();
    }

    [Fact]
    public async Task With_the_requirement_turning_two_factor_on_restores_the_permissions_and_turning_it_off_takes_them_away()
    {
        await using DemoHostFactory factory = await CreateHostAsync(requireTwoFactor: true);
        using HttpClient client = await SignInAsync(factory);
        TwoFactorSetupResponse setup = await SetupAsync(client);

        (await client.PostAsJsonAsync(Enable, new EnableTwoFactorRequest(Totp.Now(setup.SharedKey)), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        CurrentUserResponse? me = await client.GetFromJsonAsync<CurrentUserResponse>(Me, Ct);
        me!.TwoFactorSetupRequired.Should().BeFalse();
        me.TwoFactorEnabled.Should().BeTrue();
        me.Permissions.Should().Contain(AdminPermissions.AdminAccess);
        (await client.GetAsync(new Uri("/api/admin/manifest", UriKind.Relative), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await client.PostAsJsonAsync(Disable, new TwoFactorPasswordRequest(Password), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await client.GetFromJsonAsync<CurrentUserResponse>(Me, Ct))!.TwoFactorSetupRequired.Should().BeTrue();
        (await client.GetAsync(new Uri("/api/admin/manifest", UriKind.Relative), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task The_requirement_only_applies_to_super_admins()
    {
        await using DemoHostFactory factory = await CreateHostAsync(requireTwoFactor: true);
        factory.CreateClient().Dispose(); // starts the host
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
            RoleManager<AdminRole> roles = scope.ServiceProvider.GetRequiredService<RoleManager<AdminRole>>();
            var user = new AdminUser { UserName = "editor@example.test", Email = "editor@example.test", EmailConfirmed = true, DisplayName = "Editor", CreatedAt = DateTimeOffset.UtcNow };
            (await users.CreateAsync(user, Password)).Succeeded.Should().BeTrue();
            var role = new AdminRole { Name = "editors" };
            (await roles.CreateAsync(role)).Succeeded.Should().BeTrue();
            await roles.AddClaimAsync(role, new Claim(AdminPermissions.ClaimType, AdminPermissions.AdminAccess));
            await users.AddToRoleAsync(user, role.Name);
        }

        using HttpClient client = await SignInAsync(factory, "editor@example.test");

        CurrentUserResponse? me = await client.GetFromJsonAsync<CurrentUserResponse>(Me, Ct);
        me!.TwoFactorSetupRequired.Should().BeFalse();
        me.Permissions.Should().Contain(AdminPermissions.AdminAccess);
    }

    // ---- Audit --------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Two_factor_actions_are_audited_and_no_code_or_key_is_ever_recorded()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        await using DemoHostFactory factory = CreateHost(connectionString);
        using HttpClient client = await SignInAsync(factory);
        TwoFactorSetupResponse setup = await SetupAsync(client);
        string key = setup.SharedKey.Replace(" ", string.Empty, StringComparison.Ordinal);
        string enableCode = Totp.Now(setup.SharedKey);
        string wrongCode = Totp.Wrong(setup.SharedKey);
        await client.PostAsJsonAsync(Enable, new EnableTwoFactorRequest(wrongCode), Ct);
        RecoveryCodesResponse recovery = (await (await client.PostAsJsonAsync(Enable, new EnableTwoFactorRequest(enableCode), Ct)).Content.ReadFromJsonAsync<RecoveryCodesResponse>(Ct))!;
        RecoveryCodesResponse replaced = (await (await client.PostAsJsonAsync(NewCodes, new TwoFactorPasswordRequest(Password), Ct)).Content.ReadFromJsonAsync<RecoveryCodesResponse>(Ct))!;
        await client.PostAsync(ForgetBrowser, content: null, Ct);
        await client.PostAsync(Logout, content: null, Ct);

        using HttpClient byCode = NewClient(factory);
        (await byCode.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, Password), Ct)).EnsureSuccessStatusCode();
        string loginCode = Totp.Now(setup.SharedKey);
        await byCode.PostAsJsonAsync(LoginTwoFactor, new TwoFactorLoginRequest(wrongCode, null), Ct);
        (await byCode.PostAsJsonAsync(LoginTwoFactor, new TwoFactorLoginRequest(loginCode, null), Ct)).EnsureSuccessStatusCode();
        await byCode.PostAsync(Logout, content: null, Ct);
        using HttpClient byRecovery = NewClient(factory);
        await byRecovery.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, Password), Ct);
        (await byRecovery.PostAsJsonAsync(LoginTwoFactor, new TwoFactorLoginRequest(null, replaced.RecoveryCodes[0]), Ct)).EnsureSuccessStatusCode();

        string[] actions = (await QueryAsync(connectionString, "SELECT DISTINCT action FROM audit.audit_entries")).ToArray();
        actions.Should().Contain(
        [
            "auth.login", "auth.login.two-factor", "account.two-factor.setup", "account.two-factor.enable",
            "account.two-factor.recovery-codes", "account.two-factor.forget-browser",
        ]);

        List<string> passwordStep = await QueryAsync(connectionString, "SELECT coalesce(note, '') FROM audit.audit_entries WHERE action = 'auth.login' ORDER BY id");
        passwordStep.Should().Contain("Two-factor code required");

        List<string> twoFactorNotes = await QueryAsync(connectionString, "SELECT outcome || ':' || coalesce(note, '') FROM audit.audit_entries WHERE action = 'auth.login.two-factor' ORDER BY id");
        twoFactorNotes.Should().Equal("failed:Authenticator code", "succeeded:Authenticator code", "succeeded:Recovery code");

        List<string> enableOutcomes = await QueryAsync(connectionString, "SELECT outcome FROM audit.audit_entries WHERE action = 'account.two-factor.enable' ORDER BY id");
        enableOutcomes.Should().Equal("failed", "succeeded");

        // Long secrets must not appear anywhere in a row. A six-digit code could match a timestamp or an id by chance,
        // so those are looked for only in the free-text columns.
        string[] longSecrets = [key, setup.AuthenticatorUri, .. recovery.RecoveryCodes, .. replaced.RecoveryCodes];
        foreach (string secret in longSecrets)
        {
            (await CountMatchingAsync(connectionString, "e::text", secret)).Should().Be(0, "the audit log must never contain a key or recovery code");
        }

        foreach (string code in new[] { enableCode, wrongCode, loginCode })
        {
            (await CountMatchingAsync(connectionString, "coalesce(note, '') || coalesce(changes::text, '') || coalesce(target_label, '')", code))
                .Should().Be(0, "the audit log must never contain an authenticator code");
        }
    }

    // ---- Helpers ------------------------------------------------------------------------------------------------

    [GeneratedRegex(@"\{[^}]*\}")]
    private static partial Regex RouteParameter();

    private static string SampleValue(Match parameter) =>
        parameter.Value.Contains(":guid", StringComparison.Ordinal) ? Guid.NewGuid().ToString()
        : parameter.Value.Contains(":long", StringComparison.Ordinal) || parameter.Value.Contains(":int", StringComparison.Ordinal) ? "1"
        : "sample-key";

    private async Task<DemoHostFactory> CreateHostAsync(bool requireTwoFactor = false) =>
        CreateHost(await postgres.CreateDatabaseAsync(), requireTwoFactor);

    private static DemoHostFactory CreateHost(string connectionString, bool requireTwoFactor = false) =>
        new(connectionString, new Dictionary<string, string?>
        {
            ["Admin:Bootstrap:Email"] = AdminEmail,
            ["Admin:Bootstrap:Password"] = Password,
            ["Admin:Bootstrap:DisplayName"] = "Test Admin",
            ["Admin:Security:RequireTwoFactorForSuperAdmins"] = requireTwoFactor ? "true" : "false",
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

    private static async Task<HttpClient> SignInAsync(WebApplicationFactory<Program> factory, string email = AdminEmail)
    {
        HttpClient client = NewClient(factory);
        (await client.PostAsJsonAsync(Login, new LoginRequest(email, Password), Ct)).EnsureSuccessStatusCode();
        return client;
    }

    private static async Task<TwoFactorSetupResponse> SetupAsync(HttpClient client)
    {
        HttpResponseMessage response = await client.PostAsync(Setup, content: null, Ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<TwoFactorSetupResponse>(Ct))!;
    }

    /// <summary>Turns two-factor on for the bootstrap admin and returns the shared key.</summary>
    private static async Task<string> EnableTwoFactorAsync(WebApplicationFactory<Program> factory) =>
        (await EnableTwoFactorWithCodesAsync(factory)).Key;

    private static async Task<(string Key, IReadOnlyList<string> RecoveryCodes)> EnableTwoFactorWithCodesAsync(WebApplicationFactory<Program> factory)
    {
        using HttpClient client = await SignInAsync(factory);
        TwoFactorSetupResponse setup = await SetupAsync(client);
        HttpResponseMessage enabled = await client.PostAsJsonAsync(Enable, new EnableTwoFactorRequest(Totp.Now(setup.SharedKey)), Ct);
        enabled.EnsureSuccessStatusCode();
        RecoveryCodesResponse codes = (await enabled.Content.ReadFromJsonAsync<RecoveryCodesResponse>(Ct))!;
        await client.PostAsync(Logout, content: null, Ct);
        return (setup.SharedKey, codes.RecoveryCodes);
    }

    private static async Task<string?> DetailAsync(HttpResponseMessage response)
    {
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return document.RootElement.GetProperty("detail").GetString();
    }

    private static async Task<Dictionary<string, string[]>> ErrorsAsync(HttpResponseMessage response)
    {
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return document.RootElement.GetProperty("errors").EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.EnumerateArray().Select(e => e.GetString()!).ToArray(), StringComparer.Ordinal);
    }

    private static async Task<List<string>> QueryAsync(string connectionString, string sql)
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

    /// <summary>Counts audit rows where the SQL text expression <paramref name="expression"/> (over the row alias <c>e</c>) contains <paramref name="text"/>.</summary>
    private static async Task<long> CountMatchingAsync(string connectionString, string expression, string text)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand($"SELECT count(*) FROM audit.audit_entries e WHERE strpos({expression}, @p) > 0", connection);
        command.Parameters.AddWithValue("p", text);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }
}
