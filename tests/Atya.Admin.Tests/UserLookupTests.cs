using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Atya.Admin.Authorization;
using Atya.Admin.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin.Tests;

[Collection(PostgresGroup.Name)]
public sealed class UserLookupTests(PostgresFixture postgres)
{
    private const string Password = "correct-horse-battery";
    private const string AdminEmail = "admin@example.test";

    private static readonly Dictionary<string, string?> Bootstrap = new()
    {
        ["Admin:Bootstrap:Email"] = AdminEmail,
        ["Admin:Bootstrap:Password"] = Password,
        ["Admin:Bootstrap:DisplayName"] = "Root",
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Uri Lookup(string query = "") => new("/api/admin/users/lookup" + query, UriKind.Relative);

    [Fact]
    public async Task The_lookup_returns_enabled_users_by_text_and_permission_to_any_administrator()
    {
        await using var factory = new DemoHostFactory(await postgres.CreateDatabaseAsync(), Bootstrap);
        factory.CreateClient().Dispose();
        Guid worker = await CreateUserAsync(factory, "walter@example.test", "Walter Worker", ["admin.access", "users.read"]);
        await CreateUserAsync(factory, "plain@example.test", "Paula Plain", ["admin.access"]);
        Guid gone = await CreateUserAsync(factory, "gone@example.test", "Gina Gone", ["users.read"], disabled: true);
        using HttpClient client = await SignInAsync(factory, "plain@example.test");

        Item[] everybody = (await client.GetFromJsonAsync<Item[]>(Lookup(), Ct))!;
        everybody.Select(u => u.DisplayName).Should().Equal("Paula Plain", "Root", "Walter Worker");

        Item[] readers = (await client.GetFromJsonAsync<Item[]>(Lookup("?permission=users.read"), Ct))!;
        readers.Select(u => u.DisplayName).Should().Equal("Root", "Walter Worker"); // the super-admin holds everything

        Item[] found = (await client.GetFromJsonAsync<Item[]>(Lookup("?search=WALT&take=5"), Ct))!;
        found.Should().Equal(new Item(worker, "Walter Worker", "walter@example.test"));

        (await client.GetFromJsonAsync<Item[]>(Lookup("?take=1"), Ct))!.Should().ContainSingle();
        (await client.GetFromJsonAsync<Item[]>(Lookup("?search=%25"), Ct))!.Should().BeEmpty();
        (await client.GetFromJsonAsync<Item[]>(Lookup("?permission=no.such"), Ct))!.Should().BeEmpty();

        // By id: whoever is already chosen, even when disabled since.
        (await client.GetFromJsonAsync<Item[]>(Lookup($"?id={gone}"), Ct))!.Should().Equal(new Item(gone, "Gina Gone", "gone@example.test"));
        (await client.GetFromJsonAsync<Item[]>(Lookup($"?id={Guid.NewGuid()}"), Ct))!.Should().BeEmpty();
    }

    [Fact]
    public async Task The_lookup_needs_admin_access()
    {
        await using var factory = new DemoHostFactory(await postgres.CreateDatabaseAsync(), Bootstrap);
        factory.CreateClient().Dispose();
        await CreateUserAsync(factory, "nobody@example.test", "Nobody", []);
        using HttpClient anonymous = factory.CreateClient();
        using HttpClient noAccess = await SignInAsync(factory, "nobody@example.test");

        (await anonymous.GetAsync(Lookup(), Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await noAccess.GetAsync(Lookup(), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_super_admin_without_a_second_factor_holds_nothing_when_one_is_required()
    {
        var settings = new Dictionary<string, string?>(Bootstrap) { ["Admin:Security:RequireTwoFactorForSuperAdmins"] = "true" };
        await using var factory = new DemoHostFactory(await postgres.CreateDatabaseAsync(), settings);
        factory.CreateClient().Dispose();
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        IAdminUsers users = scope.ServiceProvider.GetRequiredService<IAdminUsers>();
        Guid root = (await users.FindByEmailAsync(AdminEmail, Ct))!.Id;

        (await users.SearchAsync(null, permission: "users.read", cancellationToken: Ct)).Should().BeEmpty();
        (await users.HasPermissionAsync(root, "users.read", Ct)).Should().BeFalse();
    }

    [Fact]
    public async Task A_module_reads_users()
    {
        await using var factory = new DemoHostFactory(await postgres.CreateDatabaseAsync(), Bootstrap);
        factory.CreateClient().Dispose();
        Guid disabled = await CreateUserAsync(factory, "gone@example.test", "Gina Gone", ["users.read"], disabled: true);
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        IAdminUsers users = scope.ServiceProvider.GetRequiredService<IAdminUsers>();

        AdminUserInfo gina = (await users.FindByIdAsync(disabled, Ct))!;
        gina.Should().Be(new AdminUserInfo(disabled, "Gina Gone", "gone@example.test", IsDisabled: true));
        (await users.FindByEmailAsync(" GONE@example.test ", Ct)).Should().Be(gina);
        (await users.FindByIdAsync(Guid.NewGuid(), Ct)).Should().BeNull();
        (await users.HasPermissionAsync(disabled, "users.read", Ct)).Should().BeTrue();
        (await users.HasPermissionAsync(disabled, "users.write", Ct)).Should().BeFalse();
        (await users.GetDisplayNamesAsync([disabled, disabled, Guid.NewGuid()], Ct)).Should().ContainSingle()
            .Which.Should().Be(new KeyValuePair<Guid, string>(disabled, "Gina Gone"));
        (await users.SearchAsync("gina", cancellationToken: Ct)).Should().BeEmpty();
        (await users.SearchAsync("gina", enabledOnly: false, cancellationToken: Ct)).Should().Equal(gina);
        users.CurrentUserId.Should().BeNull();
    }

    private static async Task<HttpClient> SignInAsync(DemoHostFactory factory, string email)
    {
        HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Atya-Admin", "1");
        HttpResponseMessage login = await client.PostAsJsonAsync(
            new Uri("/api/admin/auth/login", UriKind.Relative), new LoginRequest(email, Password), Ct);
        login.EnsureSuccessStatusCode();
        return client;
    }

    private static async Task<Guid> CreateUserAsync(
        DemoHostFactory factory, string email, string displayName, string[] permissions, bool disabled = false)
    {
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        RoleManager<AdminRole> roles = scope.ServiceProvider.GetRequiredService<RoleManager<AdminRole>>();
        var user = new AdminUser { UserName = email, Email = email, DisplayName = displayName, CreatedAt = DateTimeOffset.UtcNow };
        (await users.CreateAsync(user, Password)).Succeeded.Should().BeTrue();

        if (permissions.Length > 0)
        {
            var role = new AdminRole { Name = "role-" + Guid.NewGuid().ToString("N") };
            (await roles.CreateAsync(role)).Succeeded.Should().BeTrue();
            foreach (string permission in permissions)
            {
                (await roles.AddClaimAsync(role, new Claim(AdminPermissions.ClaimType, permission))).Succeeded.Should().BeTrue();
            }

            (await users.AddToRoleAsync(user, role.Name)).Succeeded.Should().BeTrue();
        }

        if (disabled)
        {
            (await users.SetLockoutEndDateAsync(user, DateTimeOffset.MaxValue)).Succeeded.Should().BeTrue();
        }

        return user.Id;
    }

    private sealed record Item(Guid Id, string DisplayName, string? Email);
}
