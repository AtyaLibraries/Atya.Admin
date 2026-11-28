using System.Net;

namespace Atya.Admin.Tests;

public sealed class HealthEndpointTests
{
    // Port 1 is never a PostgreSQL server, so every connection attempt fails fast.
    private const string UnreachableDatabase = "Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=2";

    private static readonly Dictionary<string, string?> NoMigrations = new()
    {
        ["Admin:Database:ApplyMigrationsOnStartup"] = "false",
    };

    [Fact]
    public async Task Live_is_healthy_even_when_the_database_is_down()
    {
        await using var factory = new DemoHostFactory(UnreachableDatabase, NoMigrations);
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await client.GetAsync(new Uri("/health/live", UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Ready_is_unavailable_when_the_database_is_down()
    {
        await using var factory = new DemoHostFactory(UnreachableDatabase, NoMigrations);
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public void Startup_fails_with_instructions_when_the_connection_string_is_missing()
    {
        using var factory = new DemoHostFactory(connectionString: string.Empty, NoMigrations);

        Action start = () => factory.CreateClient();

        start.Should().Throw<Microsoft.Extensions.Options.OptionsValidationException>()
            .WithMessage("*ConnectionStrings:Admin*dotnet user-secrets set*");
    }
}
