using System.Net;
using System.Net.Http.Json;
using Atya.Admin.Identity;
using Atya.Admin.Modules;
using Atya.Admin.SystemInfo;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Atya.Admin.Tests;

[Collection(PostgresGroup.Name)]
public sealed class ManifestEndpointTests(PostgresFixture postgres)
{
    private const string AdminEmail = "admin@example.test";
    private const string AdminPassword = "correct-horse-battery";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("/api/admin/manifest")]
    [InlineData("/api/admin/system/info")]
    public async Task Anonymous_requests_get_401(string path)
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Signed_in_admin_gets_the_manifest_with_the_system_module_and_its_navigation()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory);

        AdminManifestResponse? manifest = await client.GetFromJsonAsync<AdminManifestResponse>(new Uri("/api/admin/manifest", UriKind.Relative), Ct);

        manifest!.PlatformVersion.Should().NotBeNullOrEmpty();
        manifest.Modules.Should().ContainSingle(m => m.Id == SystemInfoModule.Id && m.DisplayName == "System");
        manifest.Navigation.Should().ContainSingle(n => n.Id == "system.overview" && n.Route == "/system" && n.Group == "Platform");
    }

    [Fact]
    public async Task System_module_endpoint_lives_in_its_own_route_group()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory);

        SystemInfoResponse? info = await client.GetFromJsonAsync<SystemInfoResponse>(new Uri("/api/admin/system/info", UriKind.Relative), Ct);

        info!.Runtime.Should().Contain(".NET");
        info.Modules.Should().Contain(m => m.Id == SystemInfoModule.Id);
    }

    private async Task<DemoHostFactory> CreateHostAsync() =>
        new(await postgres.CreateDatabaseAsync(), new Dictionary<string, string?>
        {
            ["Admin:Bootstrap:Email"] = AdminEmail,
            ["Admin:Bootstrap:Password"] = AdminPassword,
        });

    private static async Task<HttpClient> SignInAsync(DemoHostFactory factory)
    {
        HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        client.DefaultRequestHeaders.Add("X-Atya-Admin", "1");
        HttpResponseMessage login = await client.PostAsJsonAsync(new Uri("/api/admin/auth/login", UriKind.Relative), new LoginRequest(AdminEmail, AdminPassword), Ct);
        login.EnsureSuccessStatusCode();
        return client;
    }
}
