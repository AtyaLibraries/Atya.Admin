using Atya.Admin.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Atya.Admin;

/// <summary>
/// A module's own database part: one PostgreSQL schema with its own migrations.
/// Register it with <see cref="AdminModuleDatabaseServiceCollectionExtensions.AddAdminModuleDatabase{TContext}"/>,
/// which needs no class of your own. Implement the interface only when a module stores data some other way.
/// </summary>
public interface IAdminModuleDatabase
{
    /// <summary>Gets the schema the module owns, for example <c>settings</c>.</summary>
    string Schema { get; }

    /// <summary>
    /// Applies the module's pending migrations. Called at startup after the identity migration,
    /// whenever migrations run (Development by default, or <c>Admin:Database:ApplyMigrationsOnStartup</c>).
    /// </summary>
    /// <param name="cancellationToken">Cancels the migration.</param>
    /// <returns>A task that completes when the schema is up to date.</returns>
    Task MigrateAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Checks whether the module's schema has migrations that are not applied yet.
    /// Called at startup when migrations do not run, so the host can warn and report it on the ready health check.
    /// </summary>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns><see langword="true"/> when at least one migration is pending.</returns>
    Task<bool> HasPendingMigrationsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Writes the idempotent SQL of every migration of the schema, for production. Used by the
    /// <c>atya-admin sql</c> command, so it must not connect to the database.
    /// </summary>
    /// <returns>The SQL script.</returns>
    string ScriptMigrations();
}

/// <summary>
/// Helpers for module DbContexts: they share the platform's <see cref="NpgsqlDataSource"/>, use the module's schema
/// as their default schema and keep their migration history in it.
/// </summary>
public static class AdminDatabase
{
    /// <summary>The name of the migrations history table every module schema uses.</summary>
    public const string MigrationsHistoryTable = "__ef_migrations_history";

    /// <summary>
    /// Configures a module DbContext: the platform's data source, the default schema and the history table
    /// <c>{schema}.__ef_migrations_history</c>. Call it from <c>services.AddDbContext&lt;T&gt;((provider, options) =&gt; ...)</c>,
    /// or use <see cref="AdminModuleDatabaseServiceCollectionExtensions.AddAdminModuleDatabase{TContext}"/>, which does.
    /// </summary>
    /// <param name="options">The options builder.</param>
    /// <param name="services">The service provider.</param>
    /// <param name="schema">The module's schema.</param>
    /// <returns>The same options builder.</returns>
    public static DbContextOptionsBuilder Configure(DbContextOptionsBuilder options, IServiceProvider services, string schema)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);

        options.UseNpgsql(
            services.GetRequiredService<NpgsqlDataSource>(),
            npgsql => npgsql.MigrationsHistoryTable(MigrationsHistoryTable, schema));
        return AdminSchemaOptionsExtension.Apply(options, schema);
    }

    /// <summary>
    /// Configures a module DbContext for an <c>IDesignTimeDbContextFactory</c>, for a module in a class library
    /// that has no application <c>dotnet ef</c> could start. Never connects.
    /// </summary>
    /// <param name="options">The options builder.</param>
    /// <param name="schema">The module's schema.</param>
    /// <returns>The same options builder.</returns>
    public static DbContextOptionsBuilder ConfigureDesignTime(DbContextOptionsBuilder options, string schema)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);

        options.UseNpgsql(
            "Host=design-time;Database=design-time",
            npgsql => npgsql.MigrationsHistoryTable(MigrationsHistoryTable, schema));
        return AdminSchemaOptionsExtension.Apply(options, schema);
    }

    /// <summary>
    /// Writes the idempotent SQL of every migration of <paramref name="context"/>, without connecting to the database.
    /// For your own <see cref="IAdminModuleDatabase.ScriptMigrations"/>.
    /// </summary>
    /// <param name="context">The module's DbContext.</param>
    /// <returns>The SQL script.</returns>
    public static string ScriptMigrations(DbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.GetService<IMigrator>().GenerateScript(options: MigrationsSqlGenerationOptions.Idempotent);
    }
}
