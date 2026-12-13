using System.Net;
using System.Net.Http.Json;
using Atya.Admin.SystemInfo;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using static Atya.Admin.Tests.ProductionTestSupport;

namespace Atya.Admin.Tests;

/// <summary>Configuration warnings (ADMW001–ADMW007), the <c>admin-configuration</c> health check and the System page data.</summary>
[Collection(PostgresGroup.Name)]
public sealed class ConfigurationWarningTests(PostgresFixture postgres)
{
    private const string Https = "https://localhost";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- found at startup (no database needed) ----------------------------------------------------------------

    [Fact]
    public async Task A_bare_production_host_warns_about_keys_links_and_two_factor_once_each()
    {
        var logs = new CollectingLoggerProvider();
        await using DemoHostFactory factory = Host(logs: logs);
        using HttpClient client = NewClient(factory, Https);

        Codes(factory).Should().Equal("ADMW001", "ADMW002", "ADMW004");
        HealthReportEntry health = await HealthAsync(factory);
        health.Status.Should().Be(HealthStatus.Degraded);
        health.Description.Should().Be("Configuration warnings: ADMW001, ADMW002, ADMW004");
        foreach (string code in new[] { "ADMW001", "ADMW002", "ADMW004" })
        {
            logs.Entries.Where(e => e.Message.StartsWith(code, StringComparison.Ordinal)).Should().ContainSingle().Which.Level.Should().Be(LogLevel.Warning);
        }
    }

    [Theory]
    [InlineData("ADMW001", "Admin:DataProtection:PersistKeysToDatabase", "false")]
    [InlineData("ADMW002", "Admin:PublicBaseUrl", "https://admin.example.test")]
    [InlineData("ADMW004", "Admin:Security:RequireTwoFactorForSuperAdmins", "true")]
    public async Task A_warning_is_absent_when_its_condition_is_not_met(string code, string key, string value)
    {
        await using DemoHostFactory factory = Host(Config((key, value)));
        using HttpClient client = NewClient(factory, Https);

        Codes(factory).Should().NotContain(code).And.HaveCount(2);
    }

    [Fact]
    public async Task Development_has_no_warnings_and_a_healthy_check()
    {
        await using DemoHostFactory factory = Host(environment: "Development");
        using HttpClient client = NewClient(factory);
        await GetStatusAsync(client, Api("/auth/me"));

        Codes(factory).Should().BeEmpty();
        (await HealthAsync(factory)).Status.Should().Be(HealthStatus.Healthy);
    }

    // ---- noticed on requests ----------------------------------------------------------------------------------

    [Fact]
    public async Task ADMW006_appears_once_when_a_forwarded_request_arrives_and_forwarded_headers_are_off()
    {
        var logs = new CollectingLoggerProvider();
        await using DemoHostFactory factory = Host(environment: "Development", logs: logs);
        using HttpClient client = NewClient(factory);

        await GetStatusAsync(client, new Uri("/health/live", UriKind.Relative), ("X-Forwarded-For", "203.0.113.7"));
        Codes(factory).Should().BeEmpty("only the admin paths are watched");

        await GetStatusAsync(client, Api("/auth/me"), ("X-Forwarded-For", "203.0.113.7"));
        await GetStatusAsync(client, new Uri("/admin/", UriKind.Relative), ("X-Forwarded-For", "203.0.113.7"));

        Codes(factory).Should().Equal("ADMW006");
        logs.Entries.Where(e => e.Message.StartsWith("ADMW006", StringComparison.Ordinal)).Should().ContainSingle();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADMW006_is_absent_when_something_applies_the_header(bool platform)
    {
        Dictionary<string, string?> settings = platform
            ? Config(("Admin:ForwardedHeaders:Enabled", "true"), ("Admin:ForwardedHeaders:KnownProxies:0", "10.0.0.1"))
            : [];
        await using DemoHostFactory factory = Host(settings, "Development", configure: services =>
        {
            FakeConnection(services);
            if (!platform)
            {
                services.AddSingleton<IStartupFilter, HostForwardedHeaders>(); // the host's own, inside the platform's filter
            }
        });
        using HttpClient client = NewClient(factory);

        await GetStatusAsync(client, Api("/auth/me"), (ConnectionIpHeader, platform ? "10.0.0.1" : "127.0.0.1"), ("X-Forwarded-For", "203.0.113.7"));

        Codes(factory).Should().BeEmpty();
    }

    [Fact]
    public async Task ADMW007_appears_in_production_for_a_plain_http_request_only()
    {
        await using DemoHostFactory factory = Host();
        using HttpClient secure = NewClient(factory, Https);
        await GetStatusAsync(secure, Api("/auth/me"));
        Codes(factory).Should().NotContain("ADMW007");

        using HttpClient plain = NewClient(factory);
        await GetStatusAsync(plain, Api("/auth/me"));

        Codes(factory).Should().StartWith("ADMW007", "warnings noticed on requests come first");
    }

    [Fact]
    public async Task ADMW007_is_absent_when_a_known_proxy_says_the_request_was_https()
    {
        await using DemoHostFactory factory = Host(
            Config(("Admin:ForwardedHeaders:Enabled", "true"), ("Admin:ForwardedHeaders:KnownProxies:0", "10.0.0.1")),
            configure: FakeConnection);
        using HttpClient client = NewClient(factory);

        await GetStatusAsync(client, Api("/auth/me"), (ConnectionIpHeader, "10.0.0.1"), ("X-Forwarded-For", "203.0.113.7"), ("X-Forwarded-Proto", "https"));

        Codes(factory).Should().NotContain(["ADMW006", "ADMW007"]);
    }

    // ---- with a database --------------------------------------------------------------------------------------

    [Fact]
    public async Task System_info_lists_the_warnings_and_ready_stays_200_while_degraded()
    {
        await using var factory = new DemoHostFactory(
            await postgres.CreateDatabaseAsync(),
            Config(
                ("Admin:Bootstrap:Email", BootstrapEmail),
                ("Admin:Bootstrap:Password", BootstrapPassword),
                ("Admin:Database:ApplyMigrationsOnStartup", "true")),
            environment: "Production");
        using HttpClient client = NewClient(factory, Https);
        (await LoginAsync(client)).EnsureSuccessStatusCode();

        SystemInfoResponse info = (await client.GetFromJsonAsync<SystemInfoResponse>(Api("/system/info"), Ct))!;

        info.Warnings!.Select(w => w.Code).Should().Equal("ADMW001", "ADMW002", "ADMW003", "ADMW004", "ADMW005");
        info.Warnings!.Should().OnlyContain(w => w.Message.Length > 0 && w.Action.Length > 0);
        (await GetStatusAsync(client, new Uri("/health/ready", UriKind.Relative))).Should().Be(HttpStatusCode.OK);
        (await HealthAsync(factory)).Status.Should().Be(HealthStatus.Degraded);
    }

    [Fact]
    public async Task ADMW003_is_absent_once_the_bootstrap_password_is_removed()
    {
        string database = await postgres.CreateDatabaseAsync();
        await using (var first = new DemoHostFactory(database, Config(("Admin:Bootstrap:Email", BootstrapEmail), ("Admin:Bootstrap:Password", BootstrapPassword))))
        {
            using HttpClient client = first.CreateClient();
            Codes(first).Should().Equal("ADMW003");
        }

        await using var second = new DemoHostFactory(database);
        using HttpClient other = second.CreateClient();

        Codes(second).Should().BeEmpty();
    }

    // ---- helpers ----------------------------------------------------------------------------------------------

    private static DemoHostFactory Host(
        Dictionary<string, string?>? settings = null,
        string environment = "Production",
        CollectingLoggerProvider? logs = null,
        Action<IServiceCollection>? configure = null)
    {
        settings ??= [];
        settings["Admin:Database:ApplyMigrationsOnStartup"] = "false";
        return new DemoHostFactory(UnreachableDatabase, settings, environment, services =>
        {
            if (logs is not null)
            {
                services.AddSingleton<ILoggerProvider>(logs);
            }

            configure?.Invoke(services);
        });
    }

    private static IEnumerable<string> Codes(DemoHostFactory factory) =>
        factory.Services.GetRequiredService<IAdminConfigurationWarnings>().Current.Select(warning => warning.Code);

    private static async Task<HealthReportEntry> HealthAsync(DemoHostFactory factory)
    {
        HealthReport report = await factory.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync(r => r.Name == "admin-configuration", Ct);
        return report.Entries["admin-configuration"];
    }

    private sealed class HostForwardedHeaders : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) =>
            app =>
            {
                app.UseForwardedHeaders(new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor });
                next(app);
            };
    }
}
