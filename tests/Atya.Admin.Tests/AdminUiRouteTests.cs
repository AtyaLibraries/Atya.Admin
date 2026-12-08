using System.Net;

namespace Atya.Admin.Tests;

/// <summary>The index.html fallback for client routes. Needs no database.</summary>
public sealed class AdminUiRouteTests
{
    private const string UnreachableDatabase = "Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=2";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("", true)]
    [InlineData("users/0f8fad5b-d9cb-469f-a165-70867728950e", true)]
    [InlineData("email/templates/admin.invitation", true)]
    [InlineData("email/templates/admin.alert.new-sign-in", true)]
    [InlineData("assets/index-abc.js", false)]
    [InlineData("assets/whatever", false)]
    [InlineData("favicon.ico", false)]
    [InlineData("missing/app.css", false)]
    public void Client_routes_may_contain_dots_but_asset_paths_are_not_client_routes(string path, bool clientRoute) =>
        AdminUiRouteConstraint.IsClientRoute(path).Should().Be(clientRoute);

    [Fact]
    public async Task A_deep_link_with_a_dot_serves_the_app_and_a_missing_asset_is_404()
    {
        await using var factory = new DemoHostFactory(UnreachableDatabase, new Dictionary<string, string?> { ["Admin:Database:ApplyMigrationsOnStartup"] = "false" });
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage deepLink = await client.GetAsync(new Uri("/admin/email/templates/admin.invitation", UriKind.Relative), Ct);
        HttpResponseMessage missingAsset = await client.GetAsync(new Uri("/admin/assets/does-not-exist.js", UriKind.Relative), Ct);

        deepLink.StatusCode.Should().Be(HttpStatusCode.OK);
        (await deepLink.Content.ReadAsStringAsync(Ct)).Should().Contain("<div id=\"root\"");
        missingAsset.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
