using System.Net;

namespace Atya.Admin.Tests;

[Collection(PostgresGroup.Name)]
public sealed class PostgresConnectivityTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Ready_is_healthy_and_status_page_reports_connected()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        await using var factory = new DemoHostFactory(connectionString);
        using HttpClient client = factory.CreateClient();
        CancellationToken ct = TestContext.Current.CancellationToken;

        HttpResponseMessage ready = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), ct);
        string statusPage = await client.GetStringAsync(new Uri("/", UriKind.Relative), ct);

        ready.StatusCode.Should().Be(HttpStatusCode.OK);
        statusPage.Should().Contain("Postgres: connected (PostgreSQL 19");
    }
}
