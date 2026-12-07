using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin.Tests;

/// <summary>
/// Hosts the demo app in memory with explicit settings.
/// The in-memory source is added last, so it wins over a developer's user secrets.
/// </summary>
internal sealed class DemoHostFactory(
    string connectionString,
    IReadOnlyDictionary<string, string?>? settings = null,
    string environment = "Development",
    Action<IServiceCollection>? configureServices = null)
    : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["ConnectionStrings:Admin"] = connectionString,

            // Never pick up a developer's bootstrap admin from user secrets.
            ["Admin:Bootstrap:Email"] = null,
            ["Admin:Bootstrap:Password"] = null,

            // Many tests sign in from the same (test) address; the rate limit has its own tests with a low limit.
            ["Admin:Security:LoginRateLimit:PermitLimit"] = "100000",
        };

        foreach ((string key, string? value) in settings ?? new Dictionary<string, string?>())
        {
            values[key] = value;
        }

        builder.UseEnvironment(environment);
        if (configureServices is not null)
        {
            builder.ConfigureTestServices(configureServices);
        }

        builder.ConfigureAppConfiguration(configuration => configuration.AddInMemoryCollection(values));
    }
}
