using Npgsql;
using Testcontainers.PostgreSql;

namespace Atya.Admin.Tests;

/// <summary>
/// One PostgreSQL container for the whole test run; each test gets its own empty database.
/// When Docker is not available, <see cref="IsAvailable"/> is false and tests skip.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private PostgreSqlContainer? container;

    public bool IsAvailable => container is not null;

    public async ValueTask InitializeAsync()
    {
        try
        {
            container = new PostgreSqlBuilder("postgres:19-alpine").Build();
            await container.StartAsync();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            container = null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (container is not null)
        {
            await container.DisposeAsync();
        }
    }

    /// <summary>Creates an empty database and returns its connection string.</summary>
    public async Task<string> CreateDatabaseAsync()
    {
        Assert.SkipUnless(IsAvailable, "Docker is not available; PostgreSQL integration test skipped.");

        string name = "t_" + Guid.NewGuid().ToString("N");
        await using (var connection = new NpgsqlConnection(container!.GetConnectionString()))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", connection);
            await command.ExecuteNonQueryAsync();
        }

        return new NpgsqlConnectionStringBuilder(container.GetConnectionString()) { Database = name }.ConnectionString;
    }
}

[CollectionDefinition(Name)]
public sealed class PostgresGroup : ICollectionFixture<PostgresFixture>
{
    public const string Name = "postgres";
}
