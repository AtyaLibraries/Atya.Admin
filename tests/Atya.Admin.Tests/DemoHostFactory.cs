using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace Atya.Admin.Tests;

/// <summary>
/// Hosts the demo app in memory with explicit settings.
/// The in-memory source is added last, so it wins over a developer's user secrets.
/// </summary>
internal sealed class DemoHostFactory(
    string connectionString,
    IReadOnlyDictionary<string, string?>? settings = null,
    string environment = "Development")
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
        };

        foreach ((string key, string? value) in settings ?? new Dictionary<string, string?>())
        {
            values[key] = value;
        }

        builder.UseEnvironment(environment);
        builder.ConfigureAppConfiguration(configuration => configuration.AddInMemoryCollection(values));
    }
}
