using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Atya.Admin.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin.Tests;

[Collection(PostgresGroup.Name)]
public sealed class AccountEndpointTests(PostgresFixture postgres)
{
    private const string AdminEmail = "admin@example.test";
    private const string Password = "correct-horse-battery";
    private const string NewPassword = "another-long-passphrase";

    private static readonly Uri Login = new("/api/admin/auth/login", UriKind.Relative);
    private static readonly Uri Me = new("/api/admin/auth/me", UriKind.Relative);
    private static readonly Uri Profile = new("/api/admin/account/profile", UriKind.Relative);
    private static readonly Uri ChangePassword = new("/api/admin/account/change-password", UriKind.Relative);
    private static readonly Uri SignOutOthers = new("/api/admin/account/sign-out-others", UriKind.Relative);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Profile_update_trims_the_name_and_returns_the_current_user()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory, AdminEmail);

        HttpResponseMessage response = await client.PutAsJsonAsync(Profile, new UpdateProfileRequest("  New Name  "), Ct);
        CurrentUserResponse? body = await response.Content.ReadFromJsonAsync<CurrentUserResponse>(Ct);
        CurrentUserResponse? me = await client.GetFromJsonAsync<CurrentUserResponse>(Me, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        body!.DisplayName.Should().Be("New Name");
        body.Email.Should().Be(AdminEmail);
        body.Permissions.Should().Equal(me!.Permissions);
        me.DisplayName.Should().Be("New Name");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task Profile_update_requires_a_display_name(string? name)
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory, AdminEmail);

        HttpResponseMessage response = await client.PutAsJsonAsync(Profile, new UpdateProfileRequest(name), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(response)).Should().ContainKey("displayName");
    }

    [Fact]
    public async Task Profile_update_rejects_a_name_over_100_characters()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory, AdminEmail);

        HttpResponseMessage tooLong = await client.PutAsJsonAsync(Profile, new UpdateProfileRequest(new string('x', 101)), Ct);
        HttpResponseMessage maxLength = await client.PutAsJsonAsync(Profile, new UpdateProfileRequest(new string('x', 100)), Ct);

        tooLong.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(tooLong)).Should().ContainKey("displayName");
        maxLength.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Change_password_with_a_wrong_current_password_is_rejected_on_current_password()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory, AdminEmail);

        HttpResponseMessage response = await client.PostAsJsonAsync(ChangePassword, new ChangePasswordRequest("not-my-password-1", NewPassword), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        Dictionary<string, string[]> errors = await ErrorsAsync(response);
        errors.Should().ContainKey("currentPassword");
        errors["currentPassword"].Should().Equal("The current password is incorrect.");
    }

    [Fact]
    public async Task Change_password_rejects_a_weak_or_missing_new_password_on_new_password()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory, AdminEmail);

        HttpResponseMessage weak = await client.PostAsJsonAsync(ChangePassword, new ChangePasswordRequest(Password, "short"), Ct);
        HttpResponseMessage empty = await client.PostAsJsonAsync(ChangePassword, new ChangePasswordRequest(Password, ""), Ct);

        weak.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(weak)).Should().ContainKey("newPassword");
        empty.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(empty)).Should().ContainKey("newPassword");

        using HttpClient anonymous = NewClient(factory);
        (await anonymous.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, Password), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Change_password_replaces_the_password()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory, AdminEmail);

        HttpResponseMessage response = await client.PostAsJsonAsync(ChangePassword, new ChangePasswordRequest(Password, NewPassword), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        using HttpClient anonymous = NewClient(factory);
        (await anonymous.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, Password), Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, NewPassword), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Change_password_keeps_this_session_and_ends_the_others()
    {
        await using DemoHostFactory baseFactory = await CreateHostAsync();
        await using WebApplicationFactory<Program> factory = WithImmediateSecurityStampCheck(baseFactory);
        using HttpClient current = await SignInAsync(factory, AdminEmail);
        using HttpClient other = await SignInAsync(factory, AdminEmail);
        (await other.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await current.PostAsJsonAsync(ChangePassword, new ChangePasswordRequest(Password, NewPassword), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await current.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await other.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Sign_out_others_keeps_this_session_and_ends_the_others()
    {
        await using DemoHostFactory baseFactory = await CreateHostAsync();
        await using WebApplicationFactory<Program> factory = WithImmediateSecurityStampCheck(baseFactory);
        using HttpClient current = await SignInAsync(factory, AdminEmail);
        using HttpClient other = await SignInAsync(factory, AdminEmail);
        (await other.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await current.PostAsync(SignOutOthers, content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await current.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await other.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // The password is unchanged.
        using HttpClient anonymous = NewClient(factory);
        (await anonymous.PostAsJsonAsync(Login, new LoginRequest(AdminEmail, Password), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_user_without_admin_access_can_use_the_account_endpoints()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        await CreateUserWithoutRolesAsync(factory, "plain@example.test");
        using HttpClient client = await SignInAsync(factory, "plain@example.test");

        (await client.GetAsync(new Uri("/api/admin/manifest", UriKind.Relative), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        HttpResponseMessage profile = await client.PutAsJsonAsync(Profile, new UpdateProfileRequest("Plain User"), Ct);
        profile.StatusCode.Should().Be(HttpStatusCode.OK);
        (await profile.Content.ReadFromJsonAsync<CurrentUserResponse>(Ct))!.Permissions.Should().BeEmpty();
        (await client.PostAsJsonAsync(ChangePassword, new ChangePasswordRequest(Password, NewPassword), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.PostAsync(SignOutOthers, content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Account_endpoints_reject_anonymous_callers()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient anonymous = NewClient(factory);

        (await anonymous.PutAsJsonAsync(Profile, new UpdateProfileRequest("X"), Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.PostAsJsonAsync(ChangePassword, new ChangePasswordRequest(Password, NewPassword), Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.PostAsync(SignOutOthers, content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task State_changing_account_requests_without_the_admin_header_are_rejected()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient signedIn = await SignInAsync(factory, AdminEmail);
        signedIn.DefaultRequestHeaders.Remove("X-Atya-Admin");

        (await signedIn.PutAsJsonAsync(Profile, new UpdateProfileRequest("Sneaky"), Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await signedIn.PostAsJsonAsync(ChangePassword, new ChangePasswordRequest(Password, NewPassword), Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await signedIn.PostAsync(SignOutOthers, content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        signedIn.DefaultRequestHeaders.Add("X-Atya-Admin", "1");
        (await signedIn.GetFromJsonAsync<CurrentUserResponse>(Me, Ct))!.DisplayName.Should().Be("Test Admin");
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
        (await client.PostAsJsonAsync(Login, new LoginRequest(email, Password), Ct)).EnsureSuccessStatusCode();
        return client;
    }

    private static async Task CreateUserWithoutRolesAsync(WebApplicationFactory<Program> factory, string email)
    {
        factory.CreateClient().Dispose(); // ensure the host (and migrations, bootstrap admin) started
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        var user = new AdminUser { UserName = email, Email = email, EmailConfirmed = true, DisplayName = "Plain", CreatedAt = DateTimeOffset.UtcNow };
        (await users.CreateAsync(user, Password)).Succeeded.Should().BeTrue();
    }

    private static async Task<Dictionary<string, string[]>> ErrorsAsync(HttpResponseMessage response)
    {
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return document.RootElement.GetProperty("errors").EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.EnumerateArray().Select(e => e.GetString()!).ToArray(), StringComparer.Ordinal);
    }
}
