using Atya.Admin.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin;

/// <summary>Registers a module's own database.</summary>
public static class AdminModuleDatabaseServiceCollectionExtensions
{
    /// <summary>
    /// Registers a module's DbContext and its <see cref="IAdminModuleDatabase"/>: the platform's data source, the module's
    /// schema as default schema with its own migrations history table, migration at startup, the pending migrations check
    /// and the SQL script of the <c>atya-admin sql</c> command. Call it from the module's <c>ConfigureServices</c>.
    /// </summary>
    /// <typeparam name="TContext">The module's DbContext. Its migrations are in the same assembly.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <param name="schema">The PostgreSQL schema the module owns, for example <c>orders</c>.</param>
    /// <param name="configure">More options for the DbContext.</param>
    /// <param name="afterMigrate">Runs after the migrations were applied at startup, in its own DI scope, for example to add the first rows.</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection AddAdminModuleDatabase<TContext>(
        this IServiceCollection services,
        string schema,
        Action<DbContextOptionsBuilder>? configure = null,
        Func<IServiceProvider, CancellationToken, Task>? afterMigrate = null)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);

        services.AddDbContext<TContext>((provider, options) =>
        {
            AdminDatabase.Configure(options, provider, schema);
            configure?.Invoke(options);
        });
        services.AddSingleton<IAdminModuleDatabase>(provider =>
            new AdminModuleDatabase<TContext>(provider.GetRequiredService<IServiceScopeFactory>(), schema, afterMigrate));
        return services;
    }
}

/// <summary>A module database over one DbContext. Every call uses its own DI scope, because this is a singleton.</summary>
internal sealed class AdminModuleDatabase<TContext>(
    IServiceScopeFactory scopeFactory,
    string schema,
    Func<IServiceProvider, CancellationToken, Task>? afterMigrate) : IAdminModuleDatabase
    where TContext : DbContext
{
    public string Schema => schema;

    public async Task MigrateAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        TContext db = scope.ServiceProvider.GetRequiredService<TContext>();
        await AdminMigrations.MigrateAsync(db, cancellationToken).ConfigureAwait(false);
        if (afterMigrate is not null)
        {
            await afterMigrate(scope.ServiceProvider, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<bool> HasPendingMigrationsAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        TContext db = scope.ServiceProvider.GetRequiredService<TContext>();
        return await AdminMigrations.HasPendingAsync(db, cancellationToken).ConfigureAwait(false);
    }

    public string ScriptMigrations()
    {
        using IServiceScope scope = scopeFactory.CreateScope();
        return AdminDatabase.ScriptMigrations(scope.ServiceProvider.GetRequiredService<TContext>());
    }
}
