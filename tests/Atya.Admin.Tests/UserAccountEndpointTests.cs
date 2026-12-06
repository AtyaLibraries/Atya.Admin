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

namespace Atya.Admin.Tests;

[Collection(PostgresGroup.Name)]
public sealed class UserAccountEndpointTests(PostgresFixture postgres)
{
    private const string AdminEmail = "admin@example.test";
    private const string Password = "correct-horse-battery";

    private static readonly Uri Login = new("/api/admin/auth/login", UriKind.Relative);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Uri Url(Guid id, string path) => new($"/api/admin/users/{id}/{path}", UriKind.Relative);

    [Fact]
    public async Task Account_returns_every_column_and_never_the_password_hash_or_security_stamp()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "alice@example.test", "Alice");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        string json = await admin.GetStringAsync(Url(id, "account"), Ct);
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        string[] names = root.EnumerateObject().Select(p => p.Name).ToArray();

        names.Should().NotContain(n => n.Contains("passwordHash", StringComparison.OrdinalIgnoreCase) || n.Contains("securityStamp", StringComparison.OrdinalIgnoreCase));
        json.Should().NotContainEquivalentOf("passwordHash").And.NotContainEquivalentOf("securityStamp");
        names.Should().BeEquivalentTo(
            "id", "displayName", "createdAt", "lastSignInAt", "userName", "normalizedUserName", "email", "normalizedEmail",
            "emailConfirmed", "phoneNumber", "phoneNumberConfirmed", "twoFactorEnabled", "lockoutEnabled", "lockoutEnd",
            "accessFailedCount", "hasPassword", "isDisabled", "concurrencyStamp");
        root.GetProperty("id").GetGuid().Should().Be(id);
        root.GetProperty("userName").GetString().Should().Be("alice@example.test");
        root.GetProperty("normalizedUserName").GetString().Should().Be("ALICE@EXAMPLE.TEST");
        root.GetProperty("normalizedEmail").GetString().Should().Be("ALICE@EXAMPLE.TEST");
        root.GetProperty("hasPassword").GetBoolean().Should().BeTrue();
        root.GetProperty("isDisabled").GetBoolean().Should().BeFalse();
        root.GetProperty("phoneNumber").ValueKind.Should().Be(JsonValueKind.Null);
        root.GetProperty("concurrencyStamp").GetString().Should().NotBeNullOrEmpty();

        string putJson = await (await admin.PutAsJsonAsync(Url(id, "account"), await ChangeAsync(admin, id, a => a), Ct)).Content.ReadAsStringAsync(Ct);
        putJson.Should().NotContainEquivalentOf("passwordHash").And.NotContainEquivalentOf("securityStamp");
    }

    [Fact]
    public async Task Account_and_claims_return_404_for_an_unknown_user()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        Guid unknown = Guid.NewGuid();

        (await admin.GetAsync(Url(unknown, "account"), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.PutAsJsonAsync(Url(unknown, "account"), ToRequest(await AccountOfAsync(admin, await IdOfAsync(factory, AdminEmail))), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.GetAsync(Url(unknown, "claims"), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.PostAsJsonAsync(Url(unknown, "claims"), new UserClaimRequest("t", "v"), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.PutAsJsonAsync(Url(unknown, "claims"), new ReplaceUserClaimRequest("a", "b", "t", "v"), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.PostAsJsonAsync(Url(unknown, "claims/remove"), new UserClaimRequest("t", "v"), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Users_without_users_advanced_get_403_everywhere_even_with_read_and_write()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "alice@example.test", "Alice");
        await CreateUserAsync(factory, "manager@example.test", "Manager", permissions: [AdminPermissions.AdminAccess, UsersModule.ReadPermission, UsersModule.WritePermission]);
        using HttpClient manager = await SignInAsync(factory, "manager@example.test");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        UpdateAccountRequest body = ToRequest(await AccountOfAsync(admin, id));

        (await manager.GetAsync(Url(id, "account"), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await manager.PutAsJsonAsync(Url(id, "account"), body, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await manager.GetAsync(Url(id, "claims"), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await manager.PostAsJsonAsync(Url(id, "claims"), new UserClaimRequest("t", "v"), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await manager.PutAsJsonAsync(Url(id, "claims"), new ReplaceUserClaimRequest("a", "b", "t", "v"), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await manager.PostAsJsonAsync(Url(id, "claims/remove"), new UserClaimRequest("t", "v"), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_user_with_users_advanced_can_use_the_endpoints_and_the_manifest_lists_it_as_dangerous()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "alice@example.test", "Alice");
        await CreateUserAsync(factory, "advanced@example.test", "Advanced", permissions: [AdminPermissions.AdminAccess, UsersModule.AdvancedPermission]);
        using HttpClient advanced = await SignInAsync(factory, "advanced@example.test");

        (await advanced.GetAsync(Url(id, "account"), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await advanced.GetAsync(Url(id, "claims"), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        AdminManifestResponse manifest = (await advanced.GetFromJsonAsync<AdminManifestResponse>(new Uri("/api/admin/manifest", UriKind.Relative), Ct))!;
        manifest.Permissions.Should().Contain(p => p.Name == UsersModule.AdvancedPermission && p.IsDangerous);
    }

    [Fact]
    public async Task Update_changes_the_editable_columns_and_trims_or_clears_the_phone()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "alice@example.test", "Alice");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        UserAccount before = await AccountOfAsync(admin, id);

        HttpResponseMessage response = await admin.PutAsJsonAsync(
            Url(id, "account"),
            ToRequest(before) with { EmailConfirmed = false, PhoneNumber = "  +1 (555) 010-2030 ", PhoneNumberConfirmed = true, LockoutEnabled = false, AccessFailedCount = 3 },
            Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        UserAccount updated = (await response.Content.ReadFromJsonAsync<UserAccount>(Ct))!;
        updated.EmailConfirmed.Should().BeFalse();
        updated.PhoneNumber.Should().Be("+1 (555) 010-2030");
        updated.PhoneNumberConfirmed.Should().BeTrue();
        updated.LockoutEnabled.Should().BeFalse();
        updated.AccessFailedCount.Should().Be(3);
        updated.ConcurrencyStamp.Should().NotBe(before.ConcurrencyStamp);
        updated.Email.Should().Be("alice@example.test");
        (await AccountOfAsync(admin, id)).Should().BeEquivalentTo(updated);
        (await SecurityStampAsync(factory, id)).Should().NotBeNullOrEmpty();

        UserAccount cleared = (await (await admin.PutAsJsonAsync(Url(id, "account"), ToRequest(updated) with { PhoneNumber = "   " }, Ct)).Content.ReadFromJsonAsync<UserAccount>(Ct))!;
        cleared.PhoneNumber.Should().BeNull();
    }

    [Fact]
    public async Task A_stale_concurrency_stamp_returns_409_and_changes_nothing()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "alice@example.test", "Alice");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        UserAccount first = await AccountOfAsync(admin, id);
        (await admin.PutAsJsonAsync(Url(id, "account"), ToRequest(first) with { PhoneNumber = "111" }, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        HttpResponseMessage stale = await admin.PutAsJsonAsync(Url(id, "account"), ToRequest(first) with { PhoneNumber = "222", AccessFailedCount = 4 }, Ct);
        HttpResponseMessage missing = await admin.PutAsJsonAsync(Url(id, "account"), ToRequest(first) with { ConcurrencyStamp = null }, Ct);

        stale.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await DetailAsync(stale)).Should().Be("Someone else changed this user. Reload and try again.");
        stale.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
        missing.StatusCode.Should().Be(HttpStatusCode.Conflict);
        UserAccount after = await AccountOfAsync(admin, id);
        after.PhoneNumber.Should().Be("111");
        after.AccessFailedCount.Should().Be(0);
    }

    [Fact]
    public async Task A_change_made_by_anyone_else_makes_the_stamp_stale()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "alice@example.test", "Alice");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        UserAccount loaded = await AccountOfAsync(admin, id);
        (await admin.PutAsJsonAsync(new Uri("/api/admin/users/" + id, UriKind.Relative), new UpdateUserRequest("alice@example.test", "Alice Renamed"), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        HttpResponseMessage response = await admin.PutAsJsonAsync(Url(id, "account"), ToRequest(loaded), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("555-CALL")]
    [InlineData("12345678901234567890123456789012345")]
    public async Task Update_rejects_a_bad_phone_number(string phone)
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "alice@example.test", "Alice");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        HttpResponseMessage response = await admin.PutAsJsonAsync(Url(id, "account"), ToRequest(await AccountOfAsync(admin, id)) with { PhoneNumber = phone }, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(response)).Keys.Should().BeEquivalentTo("phoneNumber");
    }

    [Fact]
    public async Task Update_accepts_a_phone_number_of_exactly_32_characters()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "alice@example.test", "Alice");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        HttpResponseMessage response = await admin.PutAsJsonAsync(Url(id, "account"), ToRequest(await AccountOfAsync(admin, id)) with { PhoneNumber = new string('1', 32) }, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    public async Task Update_rejects_a_failed_count_outside_0_to_the_platform_maximum(int count)
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "alice@example.test", "Alice");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        HttpResponseMessage response = await admin.PutAsJsonAsync(Url(id, "account"), ToRequest(await AccountOfAsync(admin, id)) with { AccessFailedCount = count }, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(response)).Keys.Should().BeEquivalentTo("accessFailedCount");
    }

    [Fact]
    public async Task Update_accepts_failed_counts_of_0_and_5()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "alice@example.test", "Alice");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        UserAccount five = (await (await PutAccountAsync(admin, id, a => a with { AccessFailedCount = 5 })).Content.ReadFromJsonAsync<UserAccount>(Ct))!;
        UserAccount zero = (await (await PutAccountAsync(admin, id, a => a with { AccessFailedCount = 0 })).Content.ReadFromJsonAsync<UserAccount>(Ct))!;

        five.AccessFailedCount.Should().Be(5);
        zero.AccessFailedCount.Should().Be(0);
    }

    [Fact]
    public async Task Turning_two_factor_on_is_refused_with_a_field_error()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "alice@example.test", "Alice");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        HttpResponseMessage response = await admin.PutAsJsonAsync(Url(id, "account"), ToRequest(await AccountOfAsync(admin, id)) with { TwoFactorEnabled = true }, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(response))["twoFactorEnabled"].Should().Equal("Two-factor sign-in can only be turned on by the user.");
        (await AccountOfAsync(admin, id)).TwoFactorEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task Turning_two_factor_off_resets_the_authenticator_key_and_the_security_stamp()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "alice@example.test", "Alice");
        string keyBefore = await EnableTwoFactorAsync(factory, id);
        string stampBefore = await SecurityStampAsync(factory, id);
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        (await AccountOfAsync(admin, id)).TwoFactorEnabled.Should().BeTrue();

        // Sending "true" while it is already on changes nothing and is allowed.
        HttpResponseMessage unchanged = await admin.PutAsJsonAsync(Url(id, "account"), ToRequest(await AccountOfAsync(admin, id)), Ct);
        unchanged.StatusCode.Should().Be(HttpStatusCode.OK);
        (await SecurityStampAsync(factory, id)).Should().Be(stampBefore);

        HttpResponseMessage response = await admin.PutAsJsonAsync(Url(id, "account"), ToRequest(await AccountOfAsync(admin, id)) with { TwoFactorEnabled = false }, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<UserAccount>(Ct))!.TwoFactorEnabled.Should().BeFalse();
        (await SecurityStampAsync(factory, id)).Should().NotBe(stampBefore);
        (await AuthenticatorKeyAsync(factory, id)).Should().NotBe(keyBefore);
    }

    [Fact]
    public async Task Setting_a_future_lockout_locks_the_account_ends_sessions_and_it_can_be_cleared()
    {
        await using DemoHostFactory baseFactory = await CreateHostAsync();
        await using WebApplicationFactory<Program> factory = WithImmediateSecurityStampCheck(baseFactory);
        Guid id = await CreateUserAsync(baseFactory, "alice@example.test", "Alice");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        using HttpClient alice = await SignInAsync(factory, "alice@example.test");
        string stampBefore = await SecurityStampAsync(baseFactory, id);
        DateTimeOffset until = DateTimeOffset.UtcNow.AddHours(2);

        HttpResponseMessage response = await admin.PutAsJsonAsync(Url(id, "account"), ToRequest(await AccountOfAsync(admin, id)) with { LockoutEnd = until }, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        UserAccount locked = (await response.Content.ReadFromJsonAsync<UserAccount>(Ct))!;
        locked.LockoutEnd.Should().BeCloseTo(until, TimeSpan.FromSeconds(1));
        locked.IsDisabled.Should().BeFalse();
        (await SecurityStampAsync(baseFactory, id)).Should().NotBe(stampBefore);
        (await alice.GetAsync(new Uri("/api/admin/auth/me", UriKind.Relative), Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using HttpClient anonymous = NewClient(factory);
        (await anonymous.PostAsJsonAsync(Login, new LoginRequest("alice@example.test", Password), Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Saving again without touching the lockout does not end sessions again; clearing it unlocks.
        string stampLocked = await SecurityStampAsync(baseFactory, id);
        (await PutAccountAsync(admin, id, a => a with { PhoneNumber = "123" })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await SecurityStampAsync(baseFactory, id)).Should().Be(stampLocked);
        HttpResponseMessage cleared = await admin.PutAsJsonAsync(Url(id, "account"), ToRequest(await AccountOfAsync(admin, id)) with { LockoutEnd = null }, Ct);
        cleared.StatusCode.Should().Be(HttpStatusCode.OK);
        (await anonymous.PostAsJsonAsync(Login, new LoginRequest("alice@example.test", Password), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_past_lockout_end_is_accepted_and_does_not_end_sessions()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "alice@example.test", "Alice");
        string stampBefore = await SecurityStampAsync(factory, id);
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        HttpResponseMessage response = await admin.PutAsJsonAsync(Url(id, "account"), ToRequest(await AccountOfAsync(admin, id)) with { LockoutEnd = DateTimeOffset.UtcNow.AddDays(-1) }, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await SecurityStampAsync(factory, id)).Should().Be(stampBefore);
    }

    [Fact]
    public async Task A_lockout_end_in_year_9999_is_refused_for_an_enabled_user()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "alice@example.test", "Alice");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        HttpResponseMessage response = await admin.PutAsJsonAsync(Url(id, "account"), ToRequest(await AccountOfAsync(admin, id)) with { LockoutEnd = DateTimeOffset.MaxValue }, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(response))["lockoutEnd"].Should().Equal("Use Disable to lock an account permanently.");
        (await AccountOfAsync(admin, id)).IsDisabled.Should().BeFalse();
    }

    [Fact]
    public async Task A_disabled_users_lockout_end_must_stay_as_it_is()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "alice@example.test", "Alice");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        (await admin.PostAsync(new Uri($"/api/admin/users/{id}/disable", UriKind.Relative), content: null, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        UserAccount disabled = await AccountOfAsync(admin, id);
        disabled.IsDisabled.Should().BeTrue();

        HttpResponseMessage unchanged = await PutAccountAsync(admin, id, a => a with { PhoneNumber = "123" });
        UserAccount current = await AccountOfAsync(admin, id);
        HttpResponseMessage cleared = await admin.PutAsJsonAsync(Url(id, "account"), ToRequest(current) with { LockoutEnd = null }, Ct);
        HttpResponseMessage shortened = await admin.PutAsJsonAsync(Url(id, "account"), ToRequest(current) with { LockoutEnd = DateTimeOffset.UtcNow.AddHours(1) }, Ct);

        unchanged.StatusCode.Should().Be(HttpStatusCode.OK);
        (await AccountOfAsync(admin, id)).IsDisabled.Should().BeTrue();
        cleared.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(cleared))["lockoutEnd"].Should().Equal("Use Disable to lock an account permanently.");
        shortened.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(shortened)).Keys.Should().BeEquivalentTo("lockoutEnd");
        (await AccountOfAsync(admin, id)).IsDisabled.Should().BeTrue();
    }

    [Fact]
    public async Task You_cannot_lock_your_own_account()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid adminId = await IdOfAsync(factory, AdminEmail);
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        HttpResponseMessage response = await admin.PutAsJsonAsync(Url(adminId, "account"), ToRequest(await AccountOfAsync(admin, adminId)) with { LockoutEnd = DateTimeOffset.UtcNow.AddHours(1) }, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(response)).Should().Be("You cannot lock your own account.");
        (await AccountOfAsync(admin, adminId)).LockoutEnd.Should().BeNull();
    }

    [Fact]
    public async Task The_last_enabled_super_admin_cannot_be_locked_but_one_of_two_can()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        string[] advanced = [AdminPermissions.AdminAccess, UsersModule.AdvancedPermission];
        Guid managerId = await CreateUserAsync(factory, "manager@example.test", "Manager", permissions: advanced);
        Guid otherId = await CreateUserAsync(factory, "other@example.test", "Other", permissions: advanced);
        Guid adminId = await IdOfAsync(factory, AdminEmail);
        await AddToRoleAsync(factory, otherId, AdminPermissions.SuperAdminRole);
        using HttpClient other = await SignInAsync(factory, "other@example.test");
        await DisableWithoutEndingSessionAsync(factory, otherId); // a super-admin who no longer counts as enabled
        UserAccount admin = await AccountOfAsync(other, adminId);

        HttpResponseMessage refused = await other.PutAsJsonAsync(Url(adminId, "account"), ToRequest(admin) with { LockoutEnd = DateTimeOffset.UtcNow.AddHours(1) }, Ct);

        refused.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(refused)).Should().Be("At least one enabled super-admin must remain.");

        await AddToRoleAsync(factory, managerId, AdminPermissions.SuperAdminRole);
        using HttpClient manager = await SignInAsync(factory, "manager@example.test");
        HttpResponseMessage allowed = await manager.PutAsJsonAsync(Url(adminId, "account"), ToRequest(admin) with { LockoutEnd = DateTimeOffset.UtcNow.AddHours(1) }, Ct);

        allowed.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Claims_round_trip_add_list_edit_remove()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "alice@example.test", "Alice");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        (await ClaimsOfAsync(admin, id)).Should().BeEmpty();

        HttpResponseMessage added = await admin.PostAsJsonAsync(Url(id, "claims"), new UserClaimRequest("department", "sales"), Ct);
        await admin.PostAsJsonAsync(Url(id, "claims"), new UserClaimRequest("department", "audit"), Ct);
        await admin.PostAsJsonAsync(Url(id, "claims"), new UserClaimRequest("a-claim", "z"), Ct);

        added.StatusCode.Should().Be(HttpStatusCode.Created);
        (await added.Content.ReadFromJsonAsync<UserClaim>(Ct)).Should().Be(new UserClaim("department", "sales", false));
        (await ClaimsOfAsync(admin, id)).Should().Equal(
            new UserClaim("a-claim", "z", false),
            new UserClaim("department", "audit", false),
            new UserClaim("department", "sales", false));

        HttpResponseMessage edited = await admin.PutAsJsonAsync(Url(id, "claims"), new ReplaceUserClaimRequest("department", "sales", "team", "blue"), Ct);

        edited.StatusCode.Should().Be(HttpStatusCode.OK);
        (await edited.Content.ReadFromJsonAsync<UserClaim>(Ct)).Should().Be(new UserClaim("team", "blue", false));
        (await ClaimsOfAsync(admin, id)).Should().Equal(
            new UserClaim("a-claim", "z", false),
            new UserClaim("department", "audit", false),
            new UserClaim("team", "blue", false));

        HttpResponseMessage unchanged = await admin.PutAsJsonAsync(Url(id, "claims"), new ReplaceUserClaimRequest("team", "blue", "team", "blue"), Ct);
        unchanged.StatusCode.Should().Be(HttpStatusCode.OK);

        HttpResponseMessage removed = await admin.PostAsJsonAsync(Url(id, "claims/remove"), new UserClaimRequest("team", "blue"), Ct);

        removed.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await ClaimsOfAsync(admin, id)).Should().Equal(new UserClaim("a-claim", "z", false), new UserClaim("department", "audit", false));
    }

    [Fact]
    public async Task Claims_of_the_same_type_on_other_users_are_not_touched()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid alice = await CreateUserAsync(factory, "alice@example.test", "Alice");
        Guid bob = await CreateUserAsync(factory, "bob@example.test", "Bob");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        await admin.PostAsJsonAsync(Url(alice, "claims"), new UserClaimRequest("department", "sales"), Ct);
        await admin.PostAsJsonAsync(Url(bob, "claims"), new UserClaimRequest("department", "sales"), Ct);

        (await admin.PostAsJsonAsync(Url(alice, "claims/remove"), new UserClaimRequest("department", "sales"), Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await ClaimsOfAsync(admin, alice)).Should().BeEmpty();
        (await ClaimsOfAsync(admin, bob)).Should().ContainSingle();
    }

    [Fact]
    public async Task A_duplicate_claim_is_refused_on_add_and_edit()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "alice@example.test", "Alice");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        await admin.PostAsJsonAsync(Url(id, "claims"), new UserClaimRequest("department", "sales"), Ct);
        await admin.PostAsJsonAsync(Url(id, "claims"), new UserClaimRequest("department", "audit"), Ct);

        HttpResponseMessage add = await admin.PostAsJsonAsync(Url(id, "claims"), new UserClaimRequest("department", "sales"), Ct);
        HttpResponseMessage edit = await admin.PutAsJsonAsync(Url(id, "claims"), new ReplaceUserClaimRequest("department", "audit", "department", "sales"), Ct);

        add.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(add))["value"].Should().Equal("This claim already exists.");
        edit.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(edit))["value"].Should().Equal("This claim already exists.");
        (await ClaimsOfAsync(admin, id)).Should().HaveCount(2);
    }

    [Fact]
    public async Task An_unknown_claim_returns_404_on_edit_and_remove()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "alice@example.test", "Alice");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        HttpResponseMessage edit = await admin.PutAsJsonAsync(Url(id, "claims"), new ReplaceUserClaimRequest("department", "sales", "team", "blue"), Ct);
        HttpResponseMessage remove = await admin.PostAsJsonAsync(Url(id, "claims/remove"), new UserClaimRequest("department", "sales"), Ct);

        edit.StatusCode.Should().Be(HttpStatusCode.NotFound);
        remove.StatusCode.Should().Be(HttpStatusCode.NotFound);
        remove.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
    }

    [Fact]
    public async Task Claim_type_and_value_are_validated()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "alice@example.test", "Alice");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        HttpResponseMessage empty = await admin.PostAsJsonAsync(Url(id, "claims"), new UserClaimRequest(" ", ""), Ct);
        HttpResponseMessage spaces = await admin.PostAsJsonAsync(Url(id, "claims"), new UserClaimRequest("has space", "v"), Ct);
        HttpResponseMessage longType = await admin.PostAsJsonAsync(Url(id, "claims"), new UserClaimRequest(new string('t', 257), "v"), Ct);
        HttpResponseMessage longValue = await admin.PostAsJsonAsync(Url(id, "claims"), new UserClaimRequest("t", new string('v', 1025)), Ct);
        HttpResponseMessage maxLengths = await admin.PostAsJsonAsync(Url(id, "claims"), new UserClaimRequest(new string('t', 256), new string('v', 1024)), Ct);
        HttpResponseMessage editEmpty = await admin.PutAsJsonAsync(Url(id, "claims"), new ReplaceUserClaimRequest("", "", "", ""), Ct);

        (await ErrorsAsync(empty)).Keys.Should().BeEquivalentTo("type", "value");
        (await ErrorsAsync(spaces)).Keys.Should().BeEquivalentTo("type");
        (await ErrorsAsync(longType)).Keys.Should().BeEquivalentTo("type");
        (await ErrorsAsync(longValue)).Keys.Should().BeEquivalentTo("value");
        maxLengths.StatusCode.Should().Be(HttpStatusCode.Created);
        (await ErrorsAsync(editEmpty)).Keys.Should().BeEquivalentTo("type", "value", "currentType", "currentValue");
    }

    [Theory]
    [InlineData("atya.permission")]
    [InlineData("atya.anything")]
    [InlineData(ClaimTypes.Role)]
    [InlineData(ClaimTypes.NameIdentifier)]
    [InlineData(ClaimTypes.Name)]
    [InlineData(ClaimTypes.Email)]
    [InlineData("AspNet.Identity.SecurityStamp")]
    [InlineData("amr")]
    public async Task Reserved_claim_types_are_refused_on_add_edit_and_remove_and_shown_as_reserved(string type)
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        Guid id = await CreateUserAsync(factory, "alice@example.test", "Alice");
        await AddClaimDirectlyAsync(factory, id, new Claim(type, "managed"));
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        await admin.PostAsJsonAsync(Url(id, "claims"), new UserClaimRequest("custom", "v"), Ct);

        HttpResponseMessage add = await admin.PostAsJsonAsync(Url(id, "claims"), new UserClaimRequest(type, "other"), Ct);
        HttpResponseMessage editTo = await admin.PutAsJsonAsync(Url(id, "claims"), new ReplaceUserClaimRequest("custom", "v", type, "other"), Ct);
        HttpResponseMessage editFrom = await admin.PutAsJsonAsync(Url(id, "claims"), new ReplaceUserClaimRequest(type, "managed", "custom", "w"), Ct);
        HttpResponseMessage remove = await admin.PostAsJsonAsync(Url(id, "claims/remove"), new UserClaimRequest(type, "managed"), Ct);

        foreach (HttpResponseMessage response in new[] { add, editTo, editFrom, remove })
        {
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await ErrorsAsync(response))["type"].Should().Equal("This claim type is managed by the platform.");
        }

        IReadOnlyList<UserClaim> claims = await ClaimsOfAsync(admin, id);
        claims.Should().Contain(new UserClaim(type, "managed", true));
        claims.Should().Contain(new UserClaim("custom", "v", false));
        claims.Should().HaveCount(2);
    }

    [Fact]
    public async Task A_user_claim_that_looks_like_a_permission_grants_nothing()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        await CreateUserAsync(factory, "viewer@example.test", "Viewer", permissions: [AdminPermissions.AdminAccess]);
        Guid viewerId = await IdOfAsync(factory, "viewer@example.test");
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        HttpResponseMessage added = await admin.PostAsJsonAsync(Url(viewerId, "claims"), new UserClaimRequest("custom.permission", UsersModule.ReadPermission), Ct);
        added.StatusCode.Should().Be(HttpStatusCode.Created);
        await AddClaimDirectlyAsync(factory, viewerId, new Claim("permission", UsersModule.ReadPermission));
        using HttpClient viewer = await SignInAsync(factory, "viewer@example.test");

        (await viewer.GetAsync(new Uri("/api/admin/users", UriKind.Relative), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        CurrentUserResponse me = (await viewer.GetFromJsonAsync<CurrentUserResponse>(new Uri("/api/admin/auth/me", UriKind.Relative), Ct))!;
        me.Permissions.Should().ContainSingle().Which.Should().Be(AdminPermissions.AdminAccess);
    }

    private static UpdateAccountRequest ToRequest(UserAccount a) =>
        new(a.ConcurrencyStamp, a.EmailConfirmed, a.PhoneNumber, a.PhoneNumberConfirmed, a.TwoFactorEnabled, a.LockoutEnabled, a.LockoutEnd, a.AccessFailedCount);

    private static async Task<UserAccount> AccountOfAsync(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<UserAccount>(Url(id, "account"), Ct))!;

    private static async Task<IReadOnlyList<UserClaim>> ClaimsOfAsync(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<List<UserClaim>>(Url(id, "claims"), Ct))!;

    private static async Task<UpdateAccountRequest> ChangeAsync(HttpClient client, Guid id, Func<UpdateAccountRequest, UpdateAccountRequest> change) =>
        change(ToRequest(await AccountOfAsync(client, id)));

    private static async Task<HttpResponseMessage> PutAccountAsync(HttpClient client, Guid id, Func<UpdateAccountRequest, UpdateAccountRequest> change) =>
        await client.PutAsJsonAsync(Url(id, "account"), await ChangeAsync(client, id, change), Ct);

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
            CreatedAt = DateTimeOffset.UtcNow,
            LockoutEnabled = true,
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

    private static async Task AddToRoleAsync(WebApplicationFactory<Program> factory, Guid userId, string role)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        AdminUser user = (await users.FindByIdAsync(userId.ToString()))!;
        (await users.AddToRoleAsync(user, role)).Succeeded.Should().BeTrue();
    }

    private static async Task AddClaimDirectlyAsync(WebApplicationFactory<Program> factory, Guid userId, Claim claim)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        AdminUser user = (await users.FindByIdAsync(userId.ToString()))!;
        (await users.AddClaimAsync(user, claim)).Succeeded.Should().BeTrue();
    }

    private static async Task<string> EnableTwoFactorAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        AdminUser user = (await users.FindByIdAsync(userId.ToString()))!;
        (await users.ResetAuthenticatorKeyAsync(user)).Succeeded.Should().BeTrue();
        (await users.SetTwoFactorEnabledAsync(user, true)).Succeeded.Should().BeTrue();
        return (await users.GetAuthenticatorKeyAsync(user))!;
    }

    private static async Task<string?> AuthenticatorKeyAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        return await users.GetAuthenticatorKeyAsync((await users.FindByIdAsync(userId.ToString()))!);
    }

    private static async Task<string> SecurityStampAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        return (await users.FindByIdAsync(userId.ToString()))!.SecurityStamp!;
    }
}
