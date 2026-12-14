using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;

namespace Atya.Admin.Data;

/// <summary>
/// EF Core reads the migrations history table without checking that it exists, and logs the failed command as an error.
/// That is every first start, so both calls look first. (Npgsql's <c>IHistoryRepository.ExistsAsync</c> answers
/// <see langword="true"/> for a missing table, so the check is our own.)
/// </summary>
internal static class AdminMigrations
{
    public static async Task MigrateAsync(DbContext context, CancellationToken cancellationToken)
    {
        if (await IsNewAsync(context, cancellationToken).ConfigureAwait(false))
        {
            IRelationalDatabaseCreator creator = context.GetService<IRelationalDatabaseCreator>();
            if (!await creator.ExistsAsync(cancellationToken).ConfigureAwait(false))
            {
                await creator.CreateAsync(cancellationToken).ConfigureAwait(false);
            }

            await context.GetService<IHistoryRepository>().CreateIfNotExistsAsync(cancellationToken).ConfigureAwait(false);
        }

        await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Whether the schema has no migrations history at all: nothing has been applied to it yet.</summary>
    public static async Task<bool> IsNewAsync(DbContext context, CancellationToken cancellationToken)
    {
        if (!await context.GetService<IRelationalDatabaseCreator>().ExistsAsync(cancellationToken).ConfigureAwait(false))
        {
            return true;
        }

        RelationalOptionsExtension options = RelationalOptionsExtension.Extract(context.GetService<IDbContextOptions>());
        string schema = options.MigrationsHistoryTableSchema ?? string.Empty;
        string table = options.MigrationsHistoryTableName ?? HistoryRepository.DefaultTableName;
        bool exists = await context.Database
            .SqlQuery<bool>($"SELECT to_regclass(concat_ws('.', quote_ident(NULLIF({schema}, '')), quote_ident({table}))) IS NOT NULL AS \"Value\"")
            .SingleAsync(cancellationToken)
            .ConfigureAwait(false);
        return !exists;
    }

    public static async Task<bool> HasPendingAsync(DbContext context, CancellationToken cancellationToken) =>
        await IsNewAsync(context, cancellationToken).ConfigureAwait(false)
            ? context.Database.GetMigrations().Any()
            : (await context.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false)).Any();
}
