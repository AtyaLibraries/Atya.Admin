using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Atya.Admin.Authorization;
using Atya.Admin.Identity;
using Atya.Admin.Modules;
using Atya.Admin.SystemInfo;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin.Tests;

[Collection(PostgresGroup.Name)]
public sealed partial class PermissionTests(PostgresFixture postgres)
{
    private const string AdminEmail = "admin@example.test";
    private const string Password = "correct-horse-battery";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task User_without_admin_access_can_read_the_session_but_nothing_else()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        await CreateUserAsync(factory, "nobody@example.test");
        using HttpClient client = await SignInAsync(factory, "nobody@example.test");

        CurrentUserResponse? me = await client.GetFromJsonAsync<CurrentUserResponse>(new Uri("/api/admin/auth/me", UriKind.Relative), Ct);
        HttpResponseMessage manifest = await client.GetAsync(new Uri("/api/admin/manifest", UriKind.Relative), Ct);

        me!.Permissions.Should().BeEmpty();
        manifest.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Every_module_endpoint_returns_403_to_a_user_holding_only_admin_access()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        await CreateUserAsync(factory, "viewer@example.test", AdminPermissions.AdminAccess);
        using HttpClient client = await SignInAsync(factory, "viewer@example.test");

        List<(string Method, string Path)> moduleEndpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<AdminModuleEndpointMetadata>() is not null && e.Metadata.GetMetadata<AdminSelfServiceMetadata>() is null)
            .SelectMany(e => (e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["GET"])
                .Select(m => (m, RouteParameter().Replace(e.RoutePattern.RawText!, SampleValue))))
            .ToList();

        moduleEndpoints.Should().NotBeEmpty();
        foreach ((string method, string path) in moduleEndpoints)
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), path);
            HttpResponseMessage response = await client.SendAsync(request, Ct);
            response.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"{method} {path} must require its own permission");
        }
    }

    [Fact]
    public async Task Manifest_hides_navigation_the_user_may_not_open()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        await CreateUserAsync(factory, "viewer@example.test", AdminPermissions.AdminAccess);
        using HttpClient client = await SignInAsync(factory, "viewer@example.test");

        AdminManifestResponse? manifest = await client.GetFromJsonAsync<AdminManifestResponse>(new Uri("/api/admin/manifest", UriKind.Relative), Ct);

        manifest!.Navigation.Should().NotContain(n => n.Id == "system.overview");
        manifest.Permissions.Should().Contain(p => p.Name == SystemInfoModule.ReadPermission);
    }

    [Fact]
    public async Task Granting_the_permission_to_a_role_opens_the_page_and_its_api()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        await CreateUserAsync(factory, "ops@example.test", AdminPermissions.AdminAccess, SystemInfoModule.ReadPermission);
        using HttpClient client = await SignInAsync(factory, "ops@example.test");

        AdminManifestResponse? manifest = await client.GetFromJsonAsync<AdminManifestResponse>(new Uri("/api/admin/manifest", UriKind.Relative), Ct);
        HttpResponseMessage info = await client.GetAsync(new Uri("/api/admin/system/info", UriKind.Relative), Ct);

        manifest!.Navigation.Should().Contain(n => n.Id == "system.overview");
        info.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Bootstrap_admin_is_super_admin_and_holds_every_declared_permission()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory, AdminEmail);

        CurrentUserResponse? me = await client.GetFromJsonAsync<CurrentUserResponse>(new Uri("/api/admin/auth/me", UriKind.Relative), Ct);
        IAdminManifest declared = factory.Services.GetRequiredService<IAdminManifest>();

        me!.Permissions.Should().BeEquivalentTo(declared.Permissions.Select(p => p.Name));
    }

    [Fact]
    public async Task Existing_install_without_a_super_admin_gives_the_role_to_its_first_user_on_upgrade()
    {
        string connectionString = await postgres.CreateDatabaseAsync();

        // Simulate an install from before Step 3: the first admin exists but holds no role.
        await using (DemoHostFactory before = CreateHost(connectionString))
        {
            before.CreateClient().Dispose();
            using IServiceScope scope = before.Services.CreateScope();
            UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
            AdminUser admin = (await users.FindByEmailAsync(AdminEmail))!;
            await users.RemoveFromRoleAsync(admin, AdminPermissions.SuperAdminRole);
            await users.CreateAsync(new AdminUser { UserName = "later@example.test", Email = "later@example.test", CreatedAt = DateTimeOffset.UtcNow.AddDays(1) }, Password);
        }

        await using DemoHostFactory after = CreateHost(connectionString);
        after.CreateClient().Dispose();

        using IServiceScope check = after.Services.CreateScope();
        UserManager<AdminUser> checkUsers = check.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        IList<AdminUser> superAdmins = await checkUsers.GetUsersInRoleAsync(AdminPermissions.SuperAdminRole);
        superAdmins.Select(u => u.Email).Should().Equal(AdminEmail);
    }

    [GeneratedRegex(@"\{[^}]*\}")]
    private static partial Regex RouteParameter();

    // A value that satisfies the parameter's route constraint, so the request reaches authorization instead of a 404.
    private static string SampleValue(Match parameter) =>
        parameter.Value.Contains(":long", StringComparison.Ordinal) || parameter.Value.Contains(":int", StringComparison.Ordinal)
            ? "1"
            : Guid.Empty.ToString();

    private async Task<DemoHostFactory> CreateHostAsync() => CreateHost(await postgres.CreateDatabaseAsync());

    private static DemoHostFactory CreateHost(string connectionString) =>
        new(connectionString, new Dictionary<string, string?>
        {
            ["Admin:Bootstrap:Email"] = AdminEmail,
            ["Admin:Bootstrap:Password"] = Password,
        });

    /// <summary>Creates a user with one role that holds exactly <paramref name="permissions"/> (no role when none).</summary>
    private static async Task CreateUserAsync(DemoHostFactory factory, string email, params string[] permissions)
    {
        factory.CreateClient().Dispose(); // ensure the host (and migrations) started
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        RoleManager<AdminRole> roles = scope.ServiceProvider.GetRequiredService<RoleManager<AdminRole>>();

        var user = new AdminUser { UserName = email, Email = email, CreatedAt = DateTimeOffset.UtcNow };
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

    private static async Task<HttpClient> SignInAsync(DemoHostFactory factory, string email)
    {
        HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        client.DefaultRequestHeaders.Add("X-Atya-Admin", "1");
        HttpResponseMessage login = await client.PostAsJsonAsync(new Uri("/api/admin/auth/login", UriKind.Relative), new LoginRequest(email, Password), Ct);
        login.EnsureSuccessStatusCode();
        return client;
    }
}
