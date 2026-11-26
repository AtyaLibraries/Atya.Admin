using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace Atya.Admin.Tests;

/// <summary>
/// Hosts the demo app in memory with an explicit admin connection string.
/// The in-memory source is added last, so it wins over a developer's user secrets.
/// </summary>
internal sealed class DemoHostFactory(string connectionString, string environment = "Development")
    : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        builder.ConfigureAppConfiguration(configuration => configuration.AddInMemoryCollection(
            new Dictionary<string, string?> { ["ConnectionStrings:Admin"] = connectionString }));
    }
}
