using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Atya.Admin;

/// <summary>
/// A module's own database part: one PostgreSQL schema with its own migrations.
/// Register an implementation with <c>services.AddSingleton&lt;IAdminModuleDatabase, ...&gt;()</c> in the module's <c>ConfigureServices</c>.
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
}

/// <summary>
/// Helpers for module DbContexts: they share the platform's <see cref="NpgsqlDataSource"/> and keep their migration history in their own schema.
/// </summary>
public static class AdminDatabase
{
    /// <summary>The name of the migrations history table every module schema uses.</summary>
    public const string MigrationsHistoryTable = "__ef_migrations_history";

    /// <summary>
    /// Configures a module DbContext: the platform's data source and the history table <c>{schema}.__ef_migrations_history</c>.
    /// Call it from <c>services.AddDbContext&lt;T&gt;((provider, options) =&gt; ...)</c>.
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

        return options.UseNpgsql(
            services.GetRequiredService<NpgsqlDataSource>(),
            npgsql => npgsql.MigrationsHistoryTable(MigrationsHistoryTable, schema));
    }

    /// <summary>
    /// Configures a module DbContext for <c>dotnet ef</c> (design-time factory). Never connects.
    /// </summary>
    /// <param name="options">The options builder.</param>
    /// <param name="schema">The module's schema.</param>
    /// <returns>The same options builder.</returns>
    public static DbContextOptionsBuilder ConfigureDesignTime(DbContextOptionsBuilder options, string schema)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);

        return options.UseNpgsql(
            "Host=design-time;Database=design-time",
            npgsql => npgsql.MigrationsHistoryTable(MigrationsHistoryTable, schema));
    }
}
