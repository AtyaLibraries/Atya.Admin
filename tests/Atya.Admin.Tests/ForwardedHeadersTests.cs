using System.Net;
using System.Net.Http.Json;
using Atya.Admin.Email;
using Atya.Admin.Identity;
using Atya.Admin.Modules;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using static Atya.Admin.Tests.ProductionTestSupport;

namespace Atya.Admin.Tests;

/// <summary>Reverse proxies (<c>Admin:ForwardedHeaders</c>, ADM0024).</summary>
[Collection(PostgresGroup.Name)]
public sealed class ForwardedHeadersTests(PostgresFixture postgres)
{
    private const string Proxy = "10.0.0.1";
    private const string Stranger = "192.0.2.9";
    private const string FirstClient = "203.0.113.7";
    private const string SecondClient = "203.0.113.8";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- rate limit (no database: the empty form is refused before any query) ---------------------------------

    [Theory]
    [InlineData("Admin:ForwardedHeaders:KnownProxies:0", Proxy)]
    [InlineData("Admin:ForwardedHeaders:KnownNetworks:0", "10.0.0.0/8")]
    [InlineData("Admin:ForwardedHeaders:TrustAllProxies", "true")]
    public async Task The_sign_in_limit_counts_the_client_behind_a_trusted_proxy(string key, string value)
    {
        await using DemoHostFactory factory = LimitedHost(key, value);
        using HttpClient client = NewClient(factory);

        (await EmptyLoginAsync(client, Proxy, FirstClient)).Should().Be(HttpStatusCode.BadRequest);
        (await EmptyLoginAsync(client, Proxy, FirstClient)).Should().Be(HttpStatusCode.BadRequest);
        (await EmptyLoginAsync(client, Proxy, FirstClient)).Should().Be(HttpStatusCode.TooManyRequests);
        (await EmptyLoginAsync(client, Proxy, SecondClient)).Should().Be(HttpStatusCode.BadRequest, "another client has a limit of its own");
    }

    [Fact]
    public async Task The_header_of_an_unknown_proxy_is_ignored()
    {
        await using DemoHostFactory factory = LimitedHost("Admin:ForwardedHeaders:KnownProxies:0", Proxy);
        using HttpClient client = NewClient(factory);

        (await EmptyLoginAsync(client, Stranger, FirstClient)).Should().Be(HttpStatusCode.BadRequest);
        (await EmptyLoginAsync(client, Stranger, SecondClient)).Should().Be(HttpStatusCode.BadRequest);
        (await EmptyLoginAsync(client, Stranger, "203.0.113.99")).Should().Be(HttpStatusCode.TooManyRequests, "all of them count as the stranger itself");
    }

    // ---- audit, sessions, alert emails, cookie ----------------------------------------------------------------

    [Fact]
    public async Task The_audit_log_sessions_alert_emails_and_cookie_see_the_client_behind_a_known_proxy()
    {
        string database = await postgres.CreateDatabaseAsync();
        var sender = new CapturingEmailSender();
        await using var factory = new DemoHostFactory(
            database,
            Config(
                ("Admin:Bootstrap:Email", BootstrapEmail),
                ("Admin:Bootstrap:Password", BootstrapPassword),
                ("Admin:ForwardedHeaders:Enabled", "true"),
                ("Admin:ForwardedHeaders:KnownProxies:0", Proxy)),
            configureServices: services =>
            {
                FakeConnection(services);
                services.RemoveAll<IAdminEmailSender>();
                services.AddSingleton<IAdminEmailSender>(sender);
            });

        // The second browser is new to the account, which sends the alert.
        using HttpClient laptop = NewClient(factory);
        (await LoginAsync(laptop, (ConnectionIpHeader, Proxy), ("X-Forwarded-For", FirstClient))).EnsureSuccessStatusCode();
        using HttpClient phone = NewClient(factory);
        HttpResponseMessage second = await LoginAsync(phone, (ConnectionIpHeader, Proxy), ("X-Forwarded-For", SecondClient), ("X-Forwarded-Proto", "https"));
        second.EnsureSuccessStatusCode();

        (await ColumnAsync(database, "SELECT ip FROM identity.sessions ORDER BY created_at")).Should().Equal(FirstClient, SecondClient);
        (await ColumnAsync(database, "SELECT ip FROM audit.audit_entries WHERE action = 'auth.login' ORDER BY id")).Should().Equal(FirstClient, SecondClient);
        sender.Of("admin.alert.new-sign-in").Should().ContainSingle().Which.Values["ip"].Should().Be(SecondClient);
        second.Headers.GetValues("Set-Cookie")
            .Single(value => value.StartsWith(AdminServiceCollectionExtensions.SessionCookieName + "=", StringComparison.Ordinal))
            .Should().Contain("secure", "X-Forwarded-Proto said https");
    }

    // ---- ADM0024 ----------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(null, null)]
    [InlineData("Admin:ForwardedHeaders:KnownProxies:0", "proxy.local")]
    [InlineData("Admin:ForwardedHeaders:KnownProxies:0", "10")]
    [InlineData("Admin:ForwardedHeaders:KnownNetworks:0", "10.0.0.0")]
    [InlineData("Admin:ForwardedHeaders:KnownNetworks:0", "10.0.0.0/99")]
    [InlineData("Admin:ForwardedHeaders:KnownNetworks:0", "not-a-network/8")]
    public void ADM0024_stops_the_app_when_no_proxy_is_trusted_or_one_is_malformed(string? key, string? value)
    {
        Dictionary<string, string?> settings = Config(
            ("Admin:Database:ApplyMigrationsOnStartup", "false"),
            ("Admin:ForwardedHeaders:Enabled", "true"));
        if (key is not null)
        {
            settings[key] = value;
        }

        using var factory = new DemoHostFactory(UnreachableDatabase, settings);

        Action start = () => factory.CreateClient();

        start.Should().Throw<AdminConfigurationException>().Which.ErrorId.Should().Be(AdminErrorIds.InvalidForwardedHeaders);
    }

    // ---- helpers ----------------------------------------------------------------------------------------------

    private static DemoHostFactory LimitedHost(string key, string value) =>
        new(
            UnreachableDatabase,
            Config(
                ("Admin:Database:ApplyMigrationsOnStartup", "false"),
                ("Admin:Security:LoginRateLimit:PermitLimit", "2"),
                ("Admin:ForwardedHeaders:Enabled", "true"),
                (key, value)),
            configureServices: FakeConnection);

    private static async Task<HttpStatusCode> EmptyLoginAsync(HttpClient client, string connection, string forwardedFor)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Api("/auth/login")) { Content = JsonContent.Create(new LoginRequest(null, null)) };
        request.Headers.Add(ConnectionIpHeader, connection);
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        using HttpResponseMessage response = await client.SendAsync(request, Ct);
        return response.StatusCode;
    }

    private static async Task<List<string>> ColumnAsync(string database, string sql)
    {
        await using var connection = new NpgsqlConnection(database);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(Ct);
        var values = new List<string>();
        while (await reader.ReadAsync(Ct))
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }
}
