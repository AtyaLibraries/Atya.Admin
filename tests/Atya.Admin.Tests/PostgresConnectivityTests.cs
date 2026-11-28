using System.Net;
using Testcontainers.PostgreSql;

namespace Atya.Admin.Tests;

/// <summary>
/// Runs against a real PostgreSQL in Docker. Skipped when Docker is not available.
/// </summary>
public sealed class PostgresConnectivityTests : IAsyncLifetime
{
    private PostgreSqlContainer? container;

    public async ValueTask InitializeAsync()
    {
        try
        {
            container = new PostgreSqlBuilder("postgres:19-alpine").Build();
            await container.StartAsync(TestContext.Current.CancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            container = null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (container is not null)
        {
            await container.DisposeAsync();
        }
    }

    [Fact]
    public async Task Ready_is_healthy_and_status_page_reports_connected()
    {
        Assert.SkipWhen(container is null, "Docker is not available; PostgreSQL integration test skipped.");

        await using var factory = new DemoHostFactory(container!.GetConnectionString());
        using HttpClient client = factory.CreateClient();
        CancellationToken ct = TestContext.Current.CancellationToken;

        HttpResponseMessage ready = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), ct);
        string statusPage = await client.GetStringAsync(new Uri("/", UriKind.Relative), ct);

        ready.StatusCode.Should().Be(HttpStatusCode.OK);
        statusPage.Should().Contain("Postgres: connected (PostgreSQL 19");
    }
}
