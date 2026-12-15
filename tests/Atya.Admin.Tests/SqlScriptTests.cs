using Atya.Admin.Audit;
using Atya.Admin.Data;
using Atya.Admin.Email;
using Atya.Admin.Settings;
using Atya.Admin.Tests.Orders;
using Atya.Admin.Users;
using Microsoft.AspNetCore.Builder;
using Npgsql;

namespace Atya.Admin.Tests;

[Collection(PostgresGroup.Name)]
public sealed class SqlScriptTests(PostgresFixture postgres) : IDisposable
{
    private static readonly string[] Schemas = ["identity", "profile", "settings", "audit", "email", "orders"];

    private readonly string folder = Path.Combine(Path.GetTempPath(), "atya-sql-" + Guid.NewGuid().ToString("N"));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // No connection string and no server: writing the scripts must need neither.
    private static WebApplication BuildApp()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Services.AddAtyaAdmin(admin => admin
            .AddModule<UsersModule>()
            .AddModule<SettingsModule>()
            .AddModule<AuditModule>()
            .AddModule<EmailModule>()
            .AddModule<OrdersModule>());
        WebApplication app = builder.Build();
        app.MapAtyaAdmin();
        return app;
    }

    [Fact]
    public async Task The_command_writes_one_script_per_schema_without_a_byte_order_mark()
    {
        WebApplication app = BuildApp();

        await app.RunAtyaAdminAsync(["atya-admin", "sql", "--output", folder]);

        Directory.GetFiles(folder).Select(Path.GetFileName).Should().BeEquivalentTo(Schemas.Select(s => s + ".sql"));
        foreach (string schema in Schemas)
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(folder, schema + ".sql"), Ct);
            bytes.Should().NotBeEmpty();
            bytes[0].Should().NotBe(0xEF, "psql on Windows must not need PGCLIENTENCODING");
        }

        (await File.ReadAllTextAsync(Path.Combine(folder, "orders.sql"), Ct)).Should().Contain("CREATE TABLE orders.\"Orders\"");
    }

    [Theory]
    [InlineData("atya-admin")]
    [InlineData("atya-admin", "sqll")]
    [InlineData("atya-admin", "sql")]
    [InlineData("atya-admin", "sql", "--output")]
    [InlineData("atya-admin", "sql", "--outptu", "x")]
    [InlineData("atya-admn", "sql", "--output", "x")]
    public async Task A_wrong_command_prints_the_usage_and_fails(params string[] args)
    {
        await using WebApplication app = BuildApp();
        using var output = new StringWriter();
        using var error = new StringWriter();

        AdminCommandLine.IsCommand(args).Should().BeTrue("the web server must not start");
        AdminCommandLine.Run(app.Services, args, output, error).Should().NotBe(0);

        error.ToString().Should().Contain("Usage: atya-admin sql --output <folder>");
        output.ToString().Should().BeEmpty();
    }

    [Theory]
    [InlineData]
    [InlineData("--environment", "Production")]
    [InlineData("seed")]
    public void Other_command_lines_run_the_app(params string[] args) =>
        AdminCommandLine.IsCommand(args).Should().BeFalse();

    [Fact]
    public async Task Every_script_applies_to_an_empty_database_and_applies_again_with_no_changes()
    {
        string connectionString = await postgres.CreateDatabaseAsync();
        await using WebApplication app = BuildApp();
        IReadOnlyList<string> files = AdminCommandLine.WriteScripts(app.Services, folder);
        files.Select(Path.GetFileNameWithoutExtension).Should().BeEquivalentTo(Schemas);

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await ApplyAsync(connection, files);
        string[] first = await SnapshotAsync(connection);

        await ApplyAsync(connection, files);

        (await SnapshotAsync(connection)).Should().Equal(first);
        first.Should().Contain(["orders.Orders", "identity.AspNetUsers"]);
    }

    private static async Task ApplyAsync(NpgsqlConnection connection, IReadOnlyList<string> files)
    {
        foreach (string file in files)
        {
            await using var command = new NpgsqlCommand(await File.ReadAllTextAsync(file, Ct), connection);
            await command.ExecuteNonQueryAsync(Ct);
        }
    }

    // Every table, and every applied migration.
    private static async Task<string[]> SnapshotAsync(NpgsqlConnection connection)
    {
        var rows = new List<string>();
        await using (var tables = new NpgsqlCommand(
            "SELECT table_schema || '.' || table_name FROM information_schema.tables WHERE table_schema NOT IN ('pg_catalog', 'information_schema') ORDER BY 1",
            connection))
        await using (NpgsqlDataReader reader = await tables.ExecuteReaderAsync(Ct))
        {
            while (await reader.ReadAsync(Ct))
            {
                rows.Add(reader.GetString(0));
            }
        }

        foreach (string schema in Schemas)
        {
            await using var history = new NpgsqlCommand($"SELECT \"MigrationId\" FROM {schema}.__ef_migrations_history ORDER BY 1", connection);
            await using NpgsqlDataReader reader = await history.ExecuteReaderAsync(Ct);
            while (await reader.ReadAsync(Ct))
            {
                rows.Add($"{schema}:{reader.GetString(0)}");
            }
        }

        return [.. rows];
    }
}
