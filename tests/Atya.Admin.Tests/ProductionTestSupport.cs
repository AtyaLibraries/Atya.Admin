using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Atya.Admin.Identity;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Atya.Admin.Tests;

/// <summary>Helpers shared by the production setup tests (keys, proxies, configuration warnings).</summary>
internal static class ProductionTestSupport
{
    /// <summary>Port 1 is never a PostgreSQL server; hosts using it never reach a database.</summary>
    public const string UnreachableDatabase = "Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=2";

    public const string BootstrapEmail = "admin@example.test";
    public const string BootstrapPassword = "correct-horse-battery";

    /// <summary>The request header that says which address the "connection" comes from; the test server has none of its own.</summary>
    public const string ConnectionIpHeader = "X-Test-Connection-Ip";

    public static Uri Api(string path) => new("/api/admin" + path, UriKind.Relative);

    public static Dictionary<string, string?> Config(params (string Key, string? Value)[] values) =>
        values.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);

    /// <summary>Runs before the platform's own startup filter, like the network below it.</summary>
    public static void FakeConnection(IServiceCollection services) =>
        services.Insert(0, ServiceDescriptor.Singleton<IStartupFilter, FakeConnectionStartupFilter>());

    public static HttpClient NewClient(WebApplicationFactory<Program> factory, string baseAddress = "http://localhost", bool cookies = true)
    {
        HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = cookies, BaseAddress = new Uri(baseAddress) });
        client.DefaultRequestHeaders.Add("X-Atya-Admin", "1");
        return client;
    }

    public static async Task<HttpResponseMessage> LoginAsync(HttpClient client, params (string Name, string Value)[] headers)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Api("/auth/login"))
        {
            Content = JsonContent.Create(new LoginRequest(BootstrapEmail, BootstrapPassword)),
        };
        foreach ((string name, string value) in headers)
        {
            request.Headers.Add(name, value);
        }

        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    public static async Task<HttpStatusCode> GetStatusAsync(HttpClient client, Uri url, params (string Name, string Value)[] headers)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        foreach ((string name, string value) in headers)
        {
            request.Headers.Add(name, value);
        }

        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        return response.StatusCode;
    }

    private sealed class FakeConnectionStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) =>
            app =>
            {
                app.Use((context, inner) =>
                {
                    if (context.Request.Headers.TryGetValue(ConnectionIpHeader, out var ip))
                    {
                        context.Connection.RemoteIpAddress = IPAddress.Parse(ip.ToString());
                    }

                    return inner(context);
                });
                next(app);
            };
    }
}

/// <summary>Collects every log message of a host.</summary>
internal sealed class CollectingLoggerProvider : ILoggerProvider
{
    private readonly ConcurrentQueue<(LogLevel Level, string Message)> entries = new();

    public IReadOnlyList<(LogLevel Level, string Message)> Entries => [.. entries];

    public ILogger CreateLogger(string categoryName) => new Collector(entries);

    public void Dispose()
    {
    }

    private sealed class Collector(ConcurrentQueue<(LogLevel, string)> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            entries.Enqueue((logLevel, formatter(state, exception)));
    }
}
