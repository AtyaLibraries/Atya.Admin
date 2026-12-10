using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Atya.Admin.Authorization;
using Atya.Admin.Identity;
using Atya.Admin.Modules;
using Atya.Admin.Settings;
using Atya.Admin.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin.Tests;

/// <summary>The Users dashboard numbers (<c>/summary</c>) and the security report (<c>/security-report</c>).</summary>
[Collection(PostgresGroup.Name)]
public sealed class SecurityReportTests(PostgresFixture postgres)
{
    private const string AdminEmail = "admin@example.test";
    private const string Password = "correct-horse-battery";

    private static readonly Uri Login = new("/api/admin/auth/login", UriKind.Relative);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Uri Url(string path) => new("/api/admin/users" + path, UriKind.Relative);

    [Fact]
    public async Task Summary_numbers_add_up_with_every_kind_of_user()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        UserSummaryResponse empty = (await admin.GetFromJsonAsync<UserSummaryResponse>(Url("/summary"), Ct))!;
        empty.Should().Be(new UserSummaryResponse(1, 1, 0, 0));

        await SeedAsync(factory);

        UserSummaryResponse summary = (await admin.GetFromJsonAsync<UserSummaryResponse>(Url("/summary"), Ct))!;
        summary.Total.Should().Be(14);
        summary.Disabled.Should().Be(2, "a disabled invitation counts as disabled, not as pending");
        summary.PendingInvitations.Should().Be(1);
        summary.Enabled.Should().Be(11);
        (summary.Enabled + summary.Disabled + summary.PendingInvitations).Should().Be(summary.Total);
    }

    [Fact]
    public async Task Every_section_lists_exactly_who_belongs_and_the_counts_equal_the_list_totals()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        await SeedAsync(factory);

        SecurityReportResponse report = (await admin.GetFromJsonAsync<SecurityReportResponse>(Url("/security-report"), Ct))!;
        report.Should().Be(new SecurityReportResponse(2, 2, 2, 2, 90));

        // Admins: a super-admin and a role that grants admin.access, both without two-factor. A passkey, two-factor, a disabled or pending admin, and a plain reader are out.
        SecurityPageResponse<SecurityUserRow> admins = await SectionAsync<SecurityUserRow>(admin, "admins-without-two-factor");
        admins.Items.Select(u => u.Email).Should().Equal(AdminEmail, "roleadmin@example.test");
        admins.TotalCount.Should().Be(report.AdminsWithoutTwoFactor);
        admins.Items.All(u => u.LockoutEnd is null).Should().BeTrue();
        admins.Items[0].Roles.Should().Equal(AdminPermissions.SuperAdminRole);
        admins.Items[1].Roles.Should().ContainSingle().Which.Should().Be("r-admin-access");

        // Unused: never signed in for 100 days and last signed in 120 days ago; longest unused first. Recent, disabled and pending users are out.
        SecurityPageResponse<SecurityUserRow> unused = await SectionAsync<SecurityUserRow>(admin, "unused-accounts");
        unused.Items.Select(u => u.Email).Should().Equal("stale@example.test", "neversignedin@example.test");
        unused.Items[1].LastSignInAt.Should().BeNull();
        unused.TotalCount.Should().Be(report.UnusedAccounts);

        // Locked: right now only; the lockout that ended and the disabled account are out. The latest end comes first.
        SecurityPageResponse<SecurityUserRow> locked = await SectionAsync<SecurityUserRow>(admin, "locked-accounts");
        locked.Items.Select(u => u.Email).Should().Equal("locked2@example.test", "locked@example.test");
        locked.Items.All(u => u.LockoutEnd is not null).Should().BeTrue();
        locked.TotalCount.Should().Be(report.LockedAccounts);

        // Roles without members, super-admin excepted; a role whose only member is disabled is in use.
        SecurityPageResponse<SecurityRoleRow> roles = await SectionAsync<SecurityRoleRow>(admin, "unused-roles");
        roles.Items.Select(r => r.Name).Should().Equal("r-empty-a", "r-empty-b");
        roles.Items[0].Description.Should().Be("Nobody has it");
        roles.TotalCount.Should().Be(report.UnusedRoles);

        string raw = await (await admin.GetAsync(Url("/security-report/admins-without-two-factor"), Ct)).Content.ReadAsStringAsync(Ct);
        raw.Should().NotContainAny("passwordHash", "securityStamp", "PasswordHash", "SecurityStamp");
    }

    [Fact]
    public async Task The_unused_days_setting_changes_the_unused_accounts()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        await SeedAsync(factory);
        Uri setting = new("/api/admin/settings/" + UsersModule.UnusedDaysSetting, UriKind.Relative);

        HttpResponseMessage first = await admin.PutAsJsonAsync(setting, new { value = 110, version = 0 }, Ct);
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        SecurityReportResponse report = (await admin.GetFromJsonAsync<SecurityReportResponse>(Url("/security-report"), Ct))!;
        report.UnusedDays.Should().Be(110);
        report.UnusedAccounts.Should().Be(1);
        (await SectionAsync<SecurityUserRow>(admin, "unused-accounts")).Items.Select(u => u.Email).Should().Equal("stale@example.test");

        int version = (await first.Content.ReadFromJsonAsync<SettingResponse>(Ct))!.Version;
        (await admin.PutAsJsonAsync(setting, new { value = 7, version }, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        report = (await admin.GetFromJsonAsync<SecurityReportResponse>(Url("/security-report"), Ct))!;
        report.UnusedDays.Should().Be(7);
        report.UnusedAccounts.Should().Be(3, "recent@example.test last signed in 10 days ago");
        (await SectionAsync<SecurityUserRow>(admin, "unused-accounts")).Items.Select(u => u.Email)
            .Should().Equal("stale@example.test", "neversignedin@example.test", "recent@example.test");
    }

    [Fact]
    public async Task A_super_admin_is_listed_while_two_factor_is_required_even_though_the_permission_service_gives_them_nothing()
    {
        await using DemoHostFactory factory = await CreateHostAsync(requireTwoFactor: true);
        await CreateUserAsync(factory, "viewer@example.test", roles: ["r-viewer"], permissions: [AdminPermissions.AdminAccess, UsersModule.SecurityReadPermission], passkey: true);
        await CreateUserAsync(factory, "securesuper@example.test", roles: [AdminPermissions.SuperAdminRole], passkey: true);
        using HttpClient viewer = await SignInAsync(factory, "viewer@example.test");

        SecurityPageResponse<SecurityUserRow> admins = await SectionAsync<SecurityUserRow>(viewer, "admins-without-two-factor");

        admins.Items.Select(u => u.Email).Should().Equal(AdminEmail);
        (await viewer.GetFromJsonAsync<SecurityReportResponse>(Url("/security-report"), Ct))!.AdminsWithoutTwoFactor.Should().Be(1);
    }

    [Fact]
    public async Task Sections_page_validate_paging_and_reject_unknown_names()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);
        await SeedAsync(factory);

        SecurityPageResponse<SecurityUserRow> first = await SectionAsync<SecurityUserRow>(admin, "admins-without-two-factor", "?page=1&pageSize=1");
        first.Items.Select(u => u.Email).Should().Equal(AdminEmail);
        (first.PageNumber, first.PageSize, first.TotalCount, first.TotalPages).Should().Be((1, 1, 2, 2));
        SecurityPageResponse<SecurityUserRow> second = await SectionAsync<SecurityUserRow>(admin, "admins-without-two-factor", "?page=2&pageSize=1");
        second.Items.Select(u => u.Email).Should().Equal("roleadmin@example.test");
        (await SectionAsync<SecurityUserRow>(admin, "admins-without-two-factor", "?page=3&pageSize=1")).Items.Should().BeEmpty();
        (await SectionAsync<SecurityRoleRow>(admin, "unused-roles", "?pageSize=1&page=2")).Items.Select(r => r.Name).Should().Equal("r-empty-b");
        (await SectionAsync<SecurityUserRow>(admin, "locked-accounts")).PageSize.Should().Be(20);

        HttpResponseMessage tooBig = await admin.GetAsync(Url("/security-report/unused-accounts?pageSize=101"), Ct);
        tooBig.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(tooBig)).Should().ContainKey("pageSize");
        HttpResponseMessage badPage = await admin.GetAsync(Url("/security-report/unused-accounts?page=0"), Ct);
        badPage.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorsAsync(badPage)).Should().ContainKey("page");

        HttpResponseMessage unknown = await admin.GetAsync(Url("/security-report/nope"), Ct);
        unknown.StatusCode.Should().Be(HttpStatusCode.NotFound);
        using JsonDocument problem = JsonDocument.Parse(await unknown.Content.ReadAsStringAsync(Ct));
        problem.RootElement.GetProperty("detail").GetString().Should().Be("Unknown report section.");
    }

    [Fact]
    public async Task The_report_needs_users_security_read_and_the_summary_needs_users_read()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        await CreateUserAsync(factory, "reader@example.test", roles: ["r-reader"], permissions: [AdminPermissions.AdminAccess, UsersModule.ReadPermission]);
        await CreateUserAsync(factory, "auditor@example.test", roles: ["r-auditor"], permissions: [AdminPermissions.AdminAccess, UsersModule.SecurityReadPermission]);
        using HttpClient reader = await SignInAsync(factory, "reader@example.test");
        using HttpClient auditor = await SignInAsync(factory, "auditor@example.test");

        (await reader.GetAsync(Url("/summary"), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await reader.GetAsync(Url("/security-report"), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await reader.GetAsync(Url("/security-report/unused-roles"), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await reader.GetAsync(Url("/security-report/nope"), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await auditor.GetAsync(Url("/security-report"), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await auditor.GetAsync(Url("/security-report/unused-roles"), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await auditor.GetAsync(Url("/summary"), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task The_manifest_lists_the_permission_setting_and_navigation_item()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient admin = await SignInAsync(factory, AdminEmail);

        AdminManifestResponse manifest = (await admin.GetFromJsonAsync<AdminManifestResponse>(new Uri("/api/admin/manifest", UriKind.Relative), Ct))!;

        manifest.Permissions.Should().Contain(p => p.Name == "users.security.read" && p.IsDangerous && p.DisplayName == "View the security report");
        manifest.Navigation.Should().Contain(n => n.Id == "users.security" && n.Label == "Security report" && n.Route == "/security-report" && n.Icon == "shield-alert" && n.Group == "Access" && n.Permission == "users.security.read");
        SettingResponse setting = (await admin.GetFromJsonAsync<SettingResponse>(new Uri("/api/admin/settings/users.security.unused-days", UriKind.Relative), Ct))!;
        (setting.DisplayName, setting.Type, setting.Group, setting.Min, setting.Max).Should().Be(("Unused after (days)", "integer", "Security report", 7L, 3650L));
        setting.DefaultValue!.ToString().Should().Be("90");
    }

    /// <summary>
    /// Users: admin (super-admin), sa2fa, passkeyonly, roleadmin, nonadmin, disabledadmin, pendingadmin, neversignedin, stale, recent,
    /// lockedexpired, locked, locked2 and disabledpending, plus the roles r-admin-access, r-readers, r-disabled-only, r-empty-a and r-empty-b.
    /// </summary>
    private static async Task SeedAsync(DemoHostFactory factory)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        await CreateUserAsync(factory, "sa2fa@example.test", roles: [AdminPermissions.SuperAdminRole], twoFactor: true);
        await CreateUserAsync(factory, "passkeyonly@example.test", roles: ["r-admin-access"], permissions: [AdminPermissions.AdminAccess], passkey: true);
        await CreateUserAsync(factory, "roleadmin@example.test", roles: ["r-admin-access"], permissions: [AdminPermissions.AdminAccess]);
        await CreateUserAsync(factory, "nonadmin@example.test", roles: ["r-readers"], permissions: [UsersModule.ReadPermission]);
        await CreateUserAsync(factory, "disabledadmin@example.test", roles: [AdminPermissions.SuperAdminRole, "r-disabled-only"], createdAt: now.AddDays(-200), lockoutEnd: DateTimeOffset.MaxValue);
        await CreateUserAsync(factory, "pendingadmin@example.test", roles: ["r-admin-access"], createdAt: now.AddDays(-200), invited: true);
        await CreateUserAsync(factory, "neversignedin@example.test", createdAt: now.AddDays(-100));
        await CreateUserAsync(factory, "stale@example.test", createdAt: now.AddDays(-300), lastSignInAt: now.AddDays(-120));
        await CreateUserAsync(factory, "recent@example.test", createdAt: now.AddDays(-300), lastSignInAt: now.AddDays(-10));
        await CreateUserAsync(factory, "lockedexpired@example.test", lockoutEnd: now.AddHours(-1));
        await CreateUserAsync(factory, "locked@example.test", lockoutEnd: now.AddMinutes(30));
        await CreateUserAsync(factory, "locked2@example.test", lockoutEnd: now.AddHours(5));
        await CreateUserAsync(factory, "disabledpending@example.test", createdAt: now.AddDays(-200), lockoutEnd: DateTimeOffset.MaxValue, invited: true);
        await CreateRoleAsync(factory, "r-empty-a", "Nobody has it");
        await CreateRoleAsync(factory, "r-empty-b", null);
    }

    private static async Task<SecurityPageResponse<T>> SectionAsync<T>(HttpClient client, string section, string query = "")
    {
        HttpResponseMessage response = await client.GetAsync(Url("/security-report/" + section + query), Ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<SecurityPageResponse<T>>(Ct))!;
    }

    private static async Task<Dictionary<string, string[]>> ErrorsAsync(HttpResponseMessage response)
    {
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return document.RootElement.GetProperty("errors").EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.EnumerateArray().Select(e => e.GetString()!).ToArray());
    }

    private async Task<DemoHostFactory> CreateHostAsync(bool requireTwoFactor = false)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Admin:Bootstrap:Email"] = AdminEmail,
            ["Admin:Bootstrap:Password"] = Password,
            ["Admin:Bootstrap:DisplayName"] = "Test Admin",
        };
        if (requireTwoFactor)
        {
            settings["Admin:Security:RequireTwoFactorForSuperAdmins"] = "true";
        }

        return new DemoHostFactory(await postgres.CreateDatabaseAsync(), settings);
    }

    private static async Task<HttpClient> SignInAsync(WebApplicationFactory<Program> factory, string email)
    {
        HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        client.DefaultRequestHeaders.Add("X-Atya-Admin", "1");
        (await client.PostAsJsonAsync(Login, new LoginRequest(email, Password), Ct)).EnsureSuccessStatusCode();
        return client;
    }

    private static async Task CreateRoleAsync(WebApplicationFactory<Program> factory, string name, string? description)
    {
        factory.CreateClient().Dispose();
        using IServiceScope scope = factory.Services.CreateScope();
        RoleManager<AdminRole> roles = scope.ServiceProvider.GetRequiredService<RoleManager<AdminRole>>();
        (await roles.CreateAsync(new AdminRole { Name = name, Description = description })).Succeeded.Should().BeTrue();
    }

    /// <summary>
    /// Creates a user. <paramref name="roles"/> are created on first use with <paramref name="permissions"/> as claims
    /// (the built-in super-admin role exists already); the same role name always means the same role.
    /// </summary>
    private static async Task CreateUserAsync(
        WebApplicationFactory<Program> factory,
        string email,
        string[]? roles = null,
        string[]? permissions = null,
        DateTimeOffset? createdAt = null,
        DateTimeOffset? lastSignInAt = null,
        DateTimeOffset? lockoutEnd = null,
        bool invited = false,
        bool twoFactor = false,
        bool passkey = false)
    {
        factory.CreateClient().Dispose(); // ensure the host (and migrations, bootstrap admin) started
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        RoleManager<AdminRole> roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<AdminRole>>();

        var user = new AdminUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            DisplayName = email,
            CreatedAt = createdAt ?? DateTimeOffset.UtcNow,
            LastSignInAt = lastSignInAt,
            InvitedAt = invited ? DateTimeOffset.UtcNow.AddDays(-1) : null,
        };
        IdentityResult created = invited ? await users.CreateAsync(user) : await users.CreateAsync(user, Password);
        created.Succeeded.Should().BeTrue();

        foreach (string roleName in roles ?? [])
        {
            AdminRole? role = await roleManager.FindByNameAsync(roleName);
            if (role is null)
            {
                role = new AdminRole { Name = roleName };
                (await roleManager.CreateAsync(role)).Succeeded.Should().BeTrue();
                foreach (string permission in permissions ?? [])
                {
                    await roleManager.AddClaimAsync(role, new Claim(AdminPermissions.ClaimType, permission));
                }
            }

            (await users.AddToRoleAsync(user, roleName)).Succeeded.Should().BeTrue();
        }

        if (twoFactor)
        {
            (await users.SetTwoFactorEnabledAsync(user, true)).Succeeded.Should().BeTrue();
        }

        if (lockoutEnd is not null)
        {
            user.LockoutEnabled = true;
            user.LockoutEnd = lockoutEnd;
            (await users.UpdateAsync(user)).Succeeded.Should().BeTrue();
        }

        if (passkey)
        {
            var info = new UserPasskeyInfo(
                RandomNumberGenerator.GetBytes(32),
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
                Name = "Phone",
            };
            (await users.AddOrUpdatePasskeyAsync(user, info)).Succeeded.Should().BeTrue();
        }
    }
}
