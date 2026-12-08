using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;
using Atya.Admin.Email;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Atya.Admin.E2E;

/// <summary>
/// One PostgreSQL container, one demo host on a real Kestrel port and one headless chromium for the whole run.
/// When Docker or the Playwright browsers are missing, <see cref="UnavailableReason"/> is set and tests skip.
/// A missing UI build is an error, not a skip: it is a setup mistake that would otherwise hide every test.
/// </summary>
public sealed class E2EFixture : IAsyncLifetime
{
    public const string AdminEmail = "e2e-admin@example.com";
    public const string AdminPassword = "violet-harbor-lantern-42"; // must not contain the email local part (password rules)

    private readonly CapturingEmailSender emails = new();
    private PostgreSqlContainer? container;
    private DemoHostServer? host;
    private IPlaywright? playwright;
    private IBrowser? browser;

    /// <summary>Why the tests cannot run here, or null when they can.</summary>
    public string? UnavailableReason { get; private set; }

    /// <summary>The emails the demo host would have sent (the sender is replaced, nothing is delivered).</summary>
    public CapturingEmailSender Emails => emails;

    /// <summary>Base address of the running demo host, without a trailing slash.</summary>
    public string BaseUrl { get; private set; } = string.Empty;

    /// <summary>Folder for traces and screenshots of failed tests.</summary>
    public static string ArtifactsDirectory { get; } = Path.Combine(RepositoryRoot(), "artifacts", "e2e");

    public async ValueTask InitializeAsync()
    {
        string index = Path.Combine(RepositoryRoot(), "src", "Atya.Admin.Ui", "wwwroot", "index.html");
        if (!File.Exists(index))
        {
            throw new InvalidOperationException(
                "The admin UI is not built: src/Atya.Admin.Ui/wwwroot/index.html is missing. " +
                "Run 'npm ci && npm run build' in frontend/admin, then run the browser tests again.");
        }

        try
        {
            container = new PostgreSqlBuilder("postgres:19-alpine").Build();
            await container.StartAsync();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            container = null;
            UnavailableReason = "Docker is not available; browser tests skipped. " + exception.GetType().Name;
            return;
        }

        try
        {
            playwright = await Playwright.CreateAsync();
            browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true });
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            UnavailableReason = "Playwright chromium is not installed; browser tests skipped. " +
                "Run 'pwsh bin/<Configuration>/net10.0/playwright.ps1 install chromium' in tests/Atya.Admin.E2E. " + exception.Message;
            return;
        }

        string database = "e2e_" + Guid.NewGuid().ToString("N");
        await using (var connection = new NpgsqlConnection(container.GetConnectionString()))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand($"CREATE DATABASE \"{database}\"", connection);
            await command.ExecuteNonQueryAsync();
        }

        string connectionString = new NpgsqlConnectionStringBuilder(container.GetConnectionString()) { Database = database }.ConnectionString;
        host = new DemoHostServer(connectionString, emails);
        BaseUrl = host.Start();
    }

    public async ValueTask DisposeAsync()
    {
        if (browser is not null)
        {
            await browser.DisposeAsync();
        }

        playwright?.Dispose();

        if (host is not null)
        {
            await host.DisposeAsync();
        }

        if (container is not null)
        {
            await container.DisposeAsync();
        }
    }

    /// <summary>Opens an isolated browser context with tracing on. Skips the test when the suite cannot run here.</summary>
    public async Task<IBrowserContext> NewContextAsync()
    {
        Assert.SkipUnless(UnavailableReason is null, UnavailableReason ?? string.Empty);

        IBrowserContext context = await browser!.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = BaseUrl,
            ViewportSize = new ViewportSize { Width = 1280, Height = 900 },
            Locale = "en-US",
        });
        context.SetDefaultTimeout(15_000);
        await context.Tracing.StartAsync(new TracingStartOptions { Screenshots = true, Snapshots = true, Sources = false });
        return context;
    }

    private static string RepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Atya.Admin.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Could not find the repository root (Atya.Admin.slnx) above " + AppContext.BaseDirectory);
    }

    /// <summary>The demo host on a real Kestrel port, so a browser can reach it.</summary>
    private sealed class DemoHostServer(string connectionString, CapturingEmailSender emails) : WebApplicationFactory<Program>
    {
        public string Start()
        {
            UseKestrel(0);
            StartServer();

            // Kestrel replaces the port 0 request with the port it actually bound.
            string address = Services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>().Addresses.First();
            return address.Replace("[::]", "localhost", StringComparison.Ordinal).Replace("0.0.0.0", "localhost", StringComparison.Ordinal).TrimEnd('/');
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["ConnectionStrings:Admin"] = connectionString,
                ["Admin:Bootstrap:Email"] = AdminEmail,
                ["Admin:Bootstrap:Password"] = AdminPassword,

                // Every test signs in from the same address.
                ["Admin:Security:LoginRateLimit:PermitLimit"] = "100000",
            };

            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration(configuration => configuration.AddInMemoryCollection(values));
            builder.ConfigureTestServices(services => services.AddSingleton<IAdminEmailSender>(emails));
        }
    }
}

[CollectionDefinition(Name)]
public sealed class E2EGroup : ICollectionFixture<E2EFixture>
{
    public const string Name = "e2e";
}
