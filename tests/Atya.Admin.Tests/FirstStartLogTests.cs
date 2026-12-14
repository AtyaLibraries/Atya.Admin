using System.Collections.Concurrent;
using Atya.Admin.Email;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Atya.Admin.Tests;

[Collection(PostgresGroup.Name)]
public sealed class FirstStartLogTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_first_start_on_an_empty_database_logs_no_errors()
    {
        var log = new CapturingLog();
        string connectionString = await postgres.CreateDatabaseAsync();
        await using var factory = new DemoHostFactory(connectionString, configureServices: log.Register);

        using HttpClient client = factory.CreateClient();
        (await client.GetAsync(new Uri("/health/ready", UriKind.Relative), TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        log.Errors.Should().BeEmpty();
    }

    [Fact]
    public async Task A_first_start_creates_a_missing_database_without_errors()
    {
        var log = new CapturingLog();
        var missing = new Npgsql.NpgsqlConnectionStringBuilder(await postgres.CreateDatabaseAsync());
        missing.Database += "_new";
        await using var factory = new DemoHostFactory(missing.ConnectionString, configureServices: log.Register);

        using HttpClient client = factory.CreateClient();

        log.Errors.Should().NotContain(e => e.Contains("__ef_migrations_history", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_production_start_before_the_scripts_logs_no_history_table_or_recovery_errors()
    {
        var log = new CapturingLog();
        string connectionString = await postgres.CreateDatabaseAsync();
        await using var factory = new DemoHostFactory(connectionString, environment: "Production", configureServices: log.Register);

        using HttpClient client = factory.CreateClient();
        await factory.Services.GetRequiredService<EmailRecovery>().RecoverAsync(TestContext.Current.CancellationToken);

        log.Errors.Should().NotContain(e =>
            e.Contains("__ef_migrations_history", StringComparison.Ordinal) || e.Contains("email.deliveries", StringComparison.Ordinal));
    }

    private sealed class CapturingLog : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Errors { get; } = new();

        public void Register(IServiceCollection services) => services.AddSingleton<ILoggerProvider>(this);

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                Errors.Enqueue($"{formatter(state, exception)} {exception?.Message}");
            }
        }

        public void Dispose()
        {
        }
    }
}
