using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Atya.Admin.Tests;

[Collection(PostgresGroup.Name)]
public sealed class PendingMigrationsTests(PostgresFixture postgres)
{
    private static readonly Dictionary<string, string?> NoMigrations = new()
    {
        ["Admin:Database:ApplyMigrationsOnStartup"] = "false",
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Production_host_with_migrations_off_reports_ready_unhealthy_and_names_the_pending_schemas()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        await using var factory = new DemoHostFactory(connectionString, NoMigrations, environment: "Production");
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage ready = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), Ct);
        HttpResponseMessage live = await client.GetAsync(new Uri("/health/live", UriKind.Relative), Ct);

        ready.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        live.StatusCode.Should().Be(HttpStatusCode.OK);

        HealthCheckService health = factory.Services.GetRequiredService<HealthCheckService>();
        HealthReport report = await health.CheckHealthAsync(r => r.Name == "migrations", Ct);
        report.Entries["migrations"].Status.Should().Be(HealthStatus.Unhealthy);
        report.Entries["migrations"].Description.Should().Be("Pending migrations: identity, profile, settings, audit, email");
    }

    [Fact]
    public async Task Ready_becomes_healthy_after_the_database_is_migrated()
    {
        string connectionString = await postgres.CreateDatabaseAsync();

        // A one-off start that applies the migrations (what running the SQL scripts does in production).
        await using (var migrate = new DemoHostFactory(connectionString, new Dictionary<string, string?> { ["Admin:Database:ApplyMigrationsOnStartup"] = "true" }, environment: "Production"))
        {
            using HttpClient migrateClient = migrate.CreateClient();
        }

        await using var factory = new DemoHostFactory(connectionString, NoMigrations, environment: "Production");
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage ready = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), Ct);

        ready.StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
