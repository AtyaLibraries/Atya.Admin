using Atya.Admin.Modules;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin.Settings;

/// <summary>A stored setting value. A setting without a row uses its default.</summary>
internal sealed class SettingValueRow
{
    public string Key { get; set; } = string.Empty;

    /// <summary>The value as JSON text (jsonb).</summary>
    public string Value { get; set; } = "null";

    public int Version { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public Guid UpdatedById { get; set; }

    public string UpdatedByEmail { get; set; } = string.Empty;
}

/// <summary>One change to a setting: a save or a reset.</summary>
internal sealed class SettingChangeRow
{
    public long Id { get; set; }

    public string Key { get; set; } = string.Empty;

    /// <summary>The previous stored value as JSON; <see langword="null"/> when the setting was at its default.</summary>
    public string? OldValue { get; set; }

    /// <summary>The new stored value as JSON; <see langword="null"/> when the setting was reset to its default.</summary>
    public string? NewValue { get; set; }

    public DateTimeOffset ChangedAt { get; set; }

    public Guid ChangedById { get; set; }

    public string ChangedByEmail { get; set; } = string.Empty;
}

/// <summary>The Settings module's tables, stored in the <c>settings</c> schema.</summary>
internal sealed class SettingsDbContext(DbContextOptions<SettingsDbContext> options) : DbContext(options)
{
    public const string Schema = "settings";

    public DbSet<SettingValueRow> Values => Set<SettingValueRow>();

    public DbSet<SettingChangeRow> Changes => Set<SettingChangeRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<SettingValueRow>(entity =>
        {
            entity.ToTable("setting_values");
            entity.HasKey(row => row.Key);
            entity.Property(row => row.Key).HasColumnName("key");
            entity.Property(row => row.Value).HasColumnName("value").HasColumnType("jsonb");
            entity.Property(row => row.Version).HasColumnName("version").IsConcurrencyToken();
            entity.Property(row => row.UpdatedAt).HasColumnName("updated_at");
            entity.Property(row => row.UpdatedById).HasColumnName("updated_by_id");
            entity.Property(row => row.UpdatedByEmail).HasColumnName("updated_by_email");
        });

        modelBuilder.Entity<SettingChangeRow>(entity =>
        {
            entity.ToTable("setting_changes");
            entity.HasKey(row => row.Id);
            entity.Property(row => row.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(row => row.Key).HasColumnName("key");
            entity.Property(row => row.OldValue).HasColumnName("old_value").HasColumnType("jsonb");
            entity.Property(row => row.NewValue).HasColumnName("new_value").HasColumnType("jsonb");
            entity.Property(row => row.ChangedAt).HasColumnName("changed_at");
            entity.Property(row => row.ChangedById).HasColumnName("changed_by_id");
            entity.Property(row => row.ChangedByEmail).HasColumnName("changed_by_email");
            entity.HasIndex(row => row.Key).HasDatabaseName("ix_setting_changes_key");
        });
    }
}

/// <summary>Lets <c>dotnet ef</c> create the context without starting an application. Never connects.</summary>
internal sealed class SettingsDbContextDesignFactory : IDesignTimeDbContextFactory<SettingsDbContext>
{
    public SettingsDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<SettingsDbContext>();
        AdminDatabase.ConfigureDesignTime(builder, SettingsDbContext.Schema);
        return new SettingsDbContext(builder.Options);
    }
}

/// <summary>Applies the settings migrations at startup (see <see cref="IAdminModuleDatabase"/>).</summary>
internal sealed class SettingsModuleDatabase(IServiceScopeFactory scopeFactory) : IAdminModuleDatabase
{
    public string Schema => SettingsDbContext.Schema;

    public async Task MigrateAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        SettingsDbContext db = scope.ServiceProvider.GetRequiredService<SettingsDbContext>();
        await db.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> HasPendingMigrationsAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        SettingsDbContext db = scope.ServiceProvider.GetRequiredService<SettingsDbContext>();
        return (await db.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false)).Any();
    }
}
