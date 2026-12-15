using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.Identity;
using Atya.Admin.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin.Tests;

/// <summary>
/// Passkeys (7.4). A real attestation or assertion needs an authenticator, which an integration test cannot be,
/// so passkeys are seeded through <see cref="UserManager{TUser}"/>; the WebAuthn verification itself is the framework's.
/// </summary>
[Collection(PostgresGroup.Name)]
public sealed class PasskeyTests(PostgresFixture postgres)
{
    private const string AdminEmail = "admin@example.test";
    private const string Password = "correct-horse-battery";

    private static readonly Uri Login = new("/api/admin/auth/login", UriKind.Relative);
    private static readonly Uri Me = new("/api/admin/auth/me", UriKind.Relative);
    private static readonly Uri RequestOptions = new("/api/admin/auth/passkey/request-options", UriKind.Relative);
    private static readonly Uri PasskeyLogin = new("/api/admin/auth/passkey/login", UriKind.Relative);
    private static readonly Uri CreationOptions = new("/api/admin/account/passkeys/creation-options", UriKind.Relative);
    private static readonly Uri Passkeys = new("/api/admin/account/passkeys", UriKind.Relative);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- Options ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Creation_options_are_webauthn_json_for_this_host_and_this_user()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory, AdminEmail);

        HttpResponseMessage response = await client.PostAsync(CreationOptions, content: null, Ct);
        using JsonDocument options = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
        JsonElement root = options.RootElement;
        root.GetProperty("rp").GetProperty("id").GetString().Should().Be("localhost", "the relying party is the request host");
        root.GetProperty("rp").GetProperty("name").GetString().Should().Be("Atya Admin");
        root.GetProperty("challenge").GetString().Should().NotBeNullOrEmpty();
        JsonElement user = root.GetProperty("user");
        user.GetProperty("name").GetString().Should().Be(AdminEmail);
        user.GetProperty("displayName").GetString().Should().Be("Test Admin");
        user.GetProperty("id").GetString().Should().NotBeNullOrEmpty();
        root.GetProperty("pubKeyCredParams").GetArrayLength().Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Creation_options_lists_the_users_existing_passkeys_as_excluded()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory, AdminEmail);
        byte[] credentialId = await SeedPasskeyAsync(factory, AdminEmail, "Laptop");

        using JsonDocument options = JsonDocument.Parse(await (await client.PostAsync(CreationOptions, content: null, Ct)).Content.ReadAsStringAsync(Ct));

        options.RootElement.GetProperty("excludeCredentials").EnumerateArray()
            .Select(c => c.GetProperty("id").GetString())
            .Should().Equal(Base64Url.EncodeToString(credentialId));
    }

    [Fact]
    public async Task The_relying_party_can_be_overridden_in_configuration()
    {
        await using var factory = new DemoHostFactory(await postgres.CreateDatabaseAsync(), new Dictionary<string, string?>
        {
            ["Admin:Bootstrap:Email"] = AdminEmail,
            ["Admin:Bootstrap:Password"] = Password,
            ["Admin:Security:Passkeys:ServerName"] = "localhost",
        });
        using HttpClient client = await SignInAsync(factory, AdminEmail);

        using JsonDocument options = JsonDocument.Parse(await (await client.PostAsync(CreationOptions, content: null, Ct)).Content.ReadAsStringAsync(Ct));

        options.RootElement.GetProperty("rp").GetProperty("id").GetString().Should().Be("localhost");
    }

    [Fact]
    public async Task Request_options_are_public_json_and_name_the_passkeys_of_a_known_email_only()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        byte[] credentialId = await SeedPasskeyAsync(factory, AdminEmail, "Laptop");
        using HttpClient anonymous = NewClient(factory);

        JsonElement known = await RequestOptionsAsync(anonymous, AdminEmail);
        JsonElement unknown = await RequestOptionsAsync(anonymous, "nobody@example.test");
        JsonElement none = await RequestOptionsAsync(anonymous, null);

        known.GetProperty("rpId").GetString().Should().Be("localhost");
        known.GetProperty("challenge").GetString().Should().NotBeNullOrEmpty();
        known.GetProperty("allowCredentials").EnumerateArray().Select(c => c.GetProperty("id").GetString()).Should().Equal(Base64Url.EncodeToString(credentialId));
        foreach (JsonElement options in new[] { unknown, none })
        {
            options.GetProperty("rpId").GetString().Should().Be("localhost");
            options.GetProperty("challenge").GetString().Should().NotBeNullOrEmpty();
            (options.TryGetProperty("allowCredentials", out JsonElement allowed) ? allowed.GetArrayLength() : 0).Should().Be(0, "an unknown email must not reveal anything");
        }
    }

    // ---- My account ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_user_lists_renames_and_removes_their_own_passkeys()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory, AdminEmail);
        (await client.GetFromJsonAsync<PasskeyResponse[]>(Passkeys, Ct)).Should().BeEmpty();
        byte[] first = await SeedPasskeyAsync(factory, AdminEmail, "Laptop");
        await Task.Delay(20, Ct);
        byte[] second = await SeedPasskeyAsync(factory, AdminEmail, "Phone");
        string firstId = Base64Url.EncodeToString(first);
        string secondId = Base64Url.EncodeToString(second);

        PasskeyResponse[]? list = await client.GetFromJsonAsync<PasskeyResponse[]>(Passkeys, Ct);

        list!.Select(p => (p.Id, p.Name)).Should().Equal((firstId, "Laptop"), (secondId, "Phone"));
        list.Should().OnlyContain(p => p.CreatedAt > DateTimeOffset.UtcNow.AddMinutes(-5));

        HttpResponseMessage renamed = await client.PutAsJsonAsync(PasskeyUrl(firstId), new RenamePasskeyRequest("  Work laptop  "), Ct);
        renamed.StatusCode.Should().Be(HttpStatusCode.OK);
        (await renamed.Content.ReadFromJsonAsync<PasskeyResponse>(Ct))!.Name.Should().Be("Work laptop");
        (await client.GetFromJsonAsync<PasskeyResponse[]>(Passkeys, Ct))!.Select(p => p.Name).Should().Equal("Work laptop", "Phone");

        (await client.DeleteAsync(PasskeyUrl(firstId), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.GetFromJsonAsync<PasskeyResponse[]>(Passkeys, Ct))!.Select(p => p.Id).Should().Equal(secondId);
        (await client.DeleteAsync(PasskeyUrl(firstId), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Renaming_validates_the_name_and_unknown_or_malformed_ids_are_404()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory, AdminEmail);
        string id = Base64Url.EncodeToString(await SeedPasskeyAsync(factory, AdminEmail, "Laptop"));

        HttpResponseMessage empty = await client.PutAsJsonAsync(PasskeyUrl(id), new RenamePasskeyRequest("  "), Ct);
        HttpResponseMessage tooLong = await client.PutAsJsonAsync(PasskeyUrl(id), new RenamePasskeyRequest(new string('x', 65)), Ct);
        HttpResponseMessage maxLength = await client.PutAsJsonAsync(PasskeyUrl(id), new RenamePasskeyRequest(new string('x', 64)), Ct);

        empty.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(empty)).Should().ContainKey("name");
        tooLong.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(tooLong)).Should().ContainKey("name");
        maxLength.StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.PutAsJsonAsync(PasskeyUrl(Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32))), new RenamePasskeyRequest("Name"), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.PutAsJsonAsync(PasskeyUrl("not*base64"), new RenamePasskeyRequest("Name"), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.DeleteAsync(PasskeyUrl("not*base64"), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_user_cannot_see_rename_or_remove_another_users_passkey()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        await CreateUserAsync(factory, "other@example.test");
        string othersId = Base64Url.EncodeToString(await SeedPasskeyAsync(factory, "other@example.test", "Theirs"));
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        (await admin.GetFromJsonAsync<PasskeyResponse[]>(Passkeys, Ct)).Should().BeEmpty();
        (await admin.PutAsJsonAsync(PasskeyUrl(othersId), new RenamePasskeyRequest("Mine now"), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.DeleteAsync(PasskeyUrl(othersId), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        using HttpClient other = await SignInAsync(factory, "other@example.test");
        (await other.GetFromJsonAsync<PasskeyResponse[]>(Passkeys, Ct))!.Select(p => p.Name).Should().Equal("Theirs");
    }

    [Fact]
    public async Task Adding_a_passkey_needs_a_credential_and_a_credential_that_does_not_verify_is_rejected()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory, AdminEmail);
        await client.PostAsync(CreationOptions, content: null, Ct); // the challenge is now pending

        HttpResponseMessage missing = await client.PostAsJsonAsync(Passkeys, new { name = "Laptop" }, Ct);
        HttpResponseMessage tooLong = await client.PostAsJsonAsync(Passkeys, new { credential = new { id = "x" }, name = new string('x', 65) }, Ct);
        HttpResponseMessage forged = await client.PostAsJsonAsync(Passkeys, new { credential = new { id = "AAAA", rawId = "AAAA", type = "public-key", response = new { clientDataJSON = "AAAA", attestationObject = "AAAA" } }, name = "Laptop" }, Ct);

        missing.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(missing)).Should().ContainKey("credential");
        tooLong.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(tooLong)).Should().ContainKey("name");
        forged.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(forged))["credential"].Should().Equal("The passkey could not be verified.");
        (await client.GetFromJsonAsync<PasskeyResponse[]>(Passkeys, Ct)).Should().BeEmpty();
    }

    [Fact]
    public async Task The_account_passkey_endpoints_reject_anonymous_callers()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient anonymous = NewClient(factory);

        (await anonymous.PostAsync(CreationOptions, content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.PostAsJsonAsync(Passkeys, new { name = "x" }, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.GetAsync(Passkeys, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.PutAsJsonAsync(PasskeyUrl("AAAA"), new RenamePasskeyRequest("x"), Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.DeleteAsync(PasskeyUrl("AAAA"), Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ---- Sign-in ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Passkey_sign_in_with_a_missing_or_unverifiable_credential_is_refused()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        await SeedPasskeyAsync(factory, AdminEmail, "Laptop");
        using HttpClient client = NewClient(factory);
        await RequestOptionsAsync(client, AdminEmail); // the challenge is now pending

        HttpResponseMessage missing = await client.PostAsJsonAsync(PasskeyLogin, new { }, Ct);
        HttpResponseMessage forged = await client.PostAsJsonAsync(PasskeyLogin, new { credential = new { id = "AAAA", rawId = "AAAA", type = "public-key", response = new { clientDataJSON = "AAAA", authenticatorData = "AAAA", signature = "AAAA" } } }, Ct);
        HttpResponseMessage garbage = await client.PostAsJsonAsync(PasskeyLogin, new { credential = "not json at all" }, Ct);

        missing.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        foreach (HttpResponseMessage response in new[] { forged, garbage })
        {
            response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await DetailAsync(response)).Should().Be("The passkey could not be verified.");
        }

        (await client.GetAsync(Me, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ---- The super-admin requirement ----------------------------------------------------------------------------

    [Fact]
    public async Task A_passkey_satisfies_the_super_admin_requirement()
    {
        await using DemoHostFactory factory = await CreateHostAsync(requireTwoFactor: true);
        using HttpClient client = await SignInAsync(factory, AdminEmail);
        CurrentUserResponse? before = await client.GetFromJsonAsync<CurrentUserResponse>(Me, Ct);
        before!.TwoFactorSetupRequired.Should().BeTrue();
        before.Permissions.Should().BeEmpty();
        (await client.GetAsync(new Uri("/api/admin/manifest", UriKind.Relative), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        byte[] credentialId = await SeedPasskeyAsync(factory, AdminEmail, "Security key");

        CurrentUserResponse? after = await client.GetFromJsonAsync<CurrentUserResponse>(Me, Ct);
        after!.TwoFactorSetupRequired.Should().BeFalse();
        after.TwoFactorEnabled.Should().BeFalse();
        after.Permissions.Should().Contain(AdminPermissions.AdminAccess);
        (await client.GetAsync(new Uri("/api/admin/manifest", UriKind.Relative), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Removing the last passkey puts the requirement back.
        (await client.DeleteAsync(PasskeyUrl(Base64Url.EncodeToString(credentialId)), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.GetFromJsonAsync<CurrentUserResponse>(Me, Ct))!.TwoFactorSetupRequired.Should().BeTrue();
    }

    // ---- Admin: users.advanced, R10, audit --------------------------------------------------------------------

    [Fact]
    public async Task An_administrator_lists_and_removes_a_users_passkey_and_it_is_audited()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid targetId = await CreateUserAsync(factory, "target@example.test");
        string passkeyId = Base64Url.EncodeToString(await SeedPasskeyAsync(factory, "target@example.test", "Lost phone"));
        string keptId = Base64Url.EncodeToString(await SeedPasskeyAsync(factory, "target@example.test", "Laptop"));
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        PasskeyResponse[]? list = await admin.GetFromJsonAsync<PasskeyResponse[]>(UserPasskeys(targetId), Ct);
        list!.Select(p => p.Name).Should().Equal("Lost phone", "Laptop");

        HttpResponseMessage removed = await admin.DeleteAsync(UserPasskey(targetId, passkeyId), Ct);

        removed.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await admin.GetFromJsonAsync<PasskeyResponse[]>(UserPasskeys(targetId), Ct))!.Select(p => p.Id).Should().Equal(keptId);
        (await admin.DeleteAsync(UserPasskey(targetId, passkeyId), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.GetAsync(UserPasskeys(Guid.NewGuid()), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.DeleteAsync(UserPasskey(Guid.NewGuid(), passkeyId), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        AdminPagedResult<AuditEntryResponse> audit = (await admin.GetFromJsonAsync<AdminPagedResult<AuditEntryResponse>>(new Uri("/api/admin/audit?action=users.passkeys.remove", UriKind.Relative), Ct))!;
        audit.Items.Should().HaveCount(3, "the removal and the two failed attempts are all recorded");
        AuditEntryResponse success = audit.Items.Single(e => e.Outcome == "succeeded");
        success.TargetType.Should().Be("user");
        success.TargetId.Should().Be(targetId.ToString());
        success.TargetLabel.Should().Be("target@example.test");
        success.ActorEmail.Should().Be(AdminEmail);
        success.ModuleId.Should().Be("users");
        success.Changes!.Value.EnumerateArray().Single().GetProperty("field").GetString().Should().Be("passkey");
        success.Changes.Value.EnumerateArray().Single().GetProperty("old").GetString().Should().Be("Lost phone");
    }

    [Fact]
    public async Task The_admin_passkey_endpoints_need_users_advanced()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid targetId = await CreateUserAsync(factory, "target@example.test");
        string passkeyId = Base64Url.EncodeToString(await SeedPasskeyAsync(factory, "target@example.test", "Phone"));
        await CreateUserAsync(factory, "writer@example.test", UsersModule.ReadPermission, UsersModule.WritePermission);
        await CreateUserAsync(factory, "advanced@example.test", UsersModule.AdvancedPermission);
        using HttpClient writer = await SignInAsync(factory, "writer@example.test");
        using HttpClient advanced = await SignInAsync(factory, "advanced@example.test");

        (await writer.GetAsync(UserPasskeys(targetId), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await writer.DeleteAsync(UserPasskey(targetId, passkeyId), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await advanced.GetAsync(UserPasskeys(targetId), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await advanced.DeleteAsync(UserPasskey(targetId, passkeyId), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Removing_a_passkey_follows_the_rule_that_you_only_manage_users_whose_permissions_you_hold()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid higherId = await CreateUserAsync(factory, "higher@example.test", UsersModule.ReadPermission, UsersModule.WritePermission);
        string higherPasskey = Base64Url.EncodeToString(await SeedPasskeyAsync(factory, "higher@example.test", "Phone"));
        string adminPasskey = Base64Url.EncodeToString(await SeedPasskeyAsync(factory, AdminEmail, "Admin phone"));
        Guid adminId = await IdOfAsync(factory, AdminEmail);
        await CreateUserAsync(factory, "lower@example.test", UsersModule.AdvancedPermission);
        using HttpClient lower = await SignInAsync(factory, "lower@example.test");

        HttpResponseMessage overHigher = await lower.DeleteAsync(UserPasskey(higherId, higherPasskey), Ct);
        HttpResponseMessage overSuperAdmin = await lower.DeleteAsync(UserPasskey(adminId, adminPasskey), Ct);

        foreach (HttpResponseMessage response in new[] { overHigher, overSuperAdmin })
        {
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await DetailAsync(response)).Should().Be("You can only manage users whose permissions you all hold.");
        }

        // Nothing was removed.
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        (await admin.GetFromJsonAsync<PasskeyResponse[]>(UserPasskeys(higherId), Ct)).Should().HaveCount(1);
        (await admin.GetFromJsonAsync<PasskeyResponse[]>(UserPasskeys(adminId), Ct)).Should().HaveCount(1);
    }

    // ---- Helpers ------------------------------------------------------------------------------------------------

    private static Uri PasskeyUrl(string id) => new($"/api/admin/account/passkeys/{id}", UriKind.Relative);

    private static Uri UserPasskeys(Guid userId) => new($"/api/admin/users/{userId}/passkeys", UriKind.Relative);

    private static Uri UserPasskey(Guid userId, string passkeyId) => new($"/api/admin/users/{userId}/passkeys/{passkeyId}", UriKind.Relative);

    private static async Task<JsonElement> RequestOptionsAsync(HttpClient client, string? email)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(RequestOptions, new PasskeyRequestOptionsRequest(email), Ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return document.RootElement.Clone();
    }

    private async Task<DemoHostFactory> CreateHostAsync(bool requireTwoFactor = false) =>
        new(await postgres.CreateDatabaseAsync(), new Dictionary<string, string?>
        {
            ["Admin:Bootstrap:Email"] = AdminEmail,
            ["Admin:Bootstrap:Password"] = Password,
            ["Admin:Bootstrap:DisplayName"] = "Test Admin",
            ["Admin:Security:RequireTwoFactorForSuperAdmins"] = requireTwoFactor ? "true" : "false",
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

    /// <summary>Stores a passkey for the user (the key material is random: it is never used to sign anything) and returns its credential id.</summary>
    private static async Task<byte[]> SeedPasskeyAsync(WebApplicationFactory<Program> factory, string email, string name)
    {
        factory.CreateClient().Dispose(); // ensure the host (and migrations, bootstrap admin) started
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        AdminUser user = (await users.FindByEmailAsync(email))!;
        byte[] credentialId = RandomNumberGenerator.GetBytes(32);
        var passkey = new UserPasskeyInfo(
            credentialId,
            RandomNumberGenerator.GetBytes(77),
            DateTimeOffset.UtcNow,
            0,
            ["internal"],
            isUserVerified: true,
            isBackupEligible: false,
            isBackedUp: false,
            RandomNumberGenerator.GetBytes(32),
            RandomNumberGenerator.GetBytes(32))
        {
            Name = name,
        };
        (await users.AddOrUpdatePasskeyAsync(user, passkey)).Succeeded.Should().BeTrue();
        return credentialId;
    }

    private static async Task<Guid> IdOfAsync(WebApplicationFactory<Program> factory, string email)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>().FindByEmailAsync(email))!.Id;
    }

    /// <summary>Creates a user; with permissions, in a role that holds exactly those (plus admin.access).</summary>
    private static async Task<Guid> CreateUserAsync(WebApplicationFactory<Program> factory, string email, params string[] permissions)
    {
        factory.CreateClient().Dispose(); // ensure the host (and migrations) started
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

    private static async Task<Dictionary<string, string[]>> ErrorsAsync(HttpResponseMessage response)
    {
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return document.RootElement.GetProperty("errors").EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.EnumerateArray().Select(e => e.GetString()!).ToArray(), StringComparer.Ordinal);
    }
}
