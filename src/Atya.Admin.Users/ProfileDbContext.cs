using Atya.Admin.Modules;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin.Users;

/// <summary>A stored profile value. At most one of the value columns is set; clearing a value deletes the row.</summary>
internal sealed class ProfileValueRow
{
    public Guid UserId { get; set; }

    public string Key { get; set; } = string.Empty;

    /// <summary>Text and Choice values.</summary>
    public string? TextValue { get; set; }

    public decimal? NumberValue { get; set; }

    public DateOnly? DateValue { get; set; }

    public bool? BoolValue { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public Guid UpdatedById { get; set; }
}

/// <summary>The Users module's custom profile values, stored in the <c>profile</c> schema.</summary>
internal sealed class ProfileDbContext(DbContextOptions<ProfileDbContext> options) : DbContext(options)
{
    public const string Schema = "profile";

    public DbSet<ProfileValueRow> Values => Set<ProfileValueRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<ProfileValueRow>(entity =>
        {
            entity.ToTable("values");
            entity.HasKey(row => new { row.UserId, row.Key });
            entity.Property(row => row.UserId).HasColumnName("user_id");
            entity.Property(row => row.Key).HasColumnName("key");
            entity.Property(row => row.TextValue).HasColumnName("text_value");
            entity.Property(row => row.NumberValue).HasColumnName("number_value").HasColumnType("numeric");
            entity.Property(row => row.DateValue).HasColumnName("date_value").HasColumnType("date");
            entity.Property(row => row.BoolValue).HasColumnName("bool_value");
            entity.Property(row => row.UpdatedAt).HasColumnName("updated_at");
            entity.Property(row => row.UpdatedById).HasColumnName("updated_by_id");
            entity.HasIndex(row => row.Key).HasDatabaseName("ix_values_key");
        });
    }
}

/// <summary>Lets <c>dotnet ef</c> create the context without starting an application. Never connects.</summary>
internal sealed class ProfileDbContextDesignFactory : IDesignTimeDbContextFactory<ProfileDbContext>
{
    public ProfileDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<ProfileDbContext>();
        AdminDatabase.ConfigureDesignTime(builder, ProfileDbContext.Schema);
        return new ProfileDbContext(builder.Options);
    }
}

/// <summary>Applies the profile migrations at startup (see <see cref="IAdminModuleDatabase"/>).</summary>
internal sealed class ProfileModuleDatabase(IServiceScopeFactory scopeFactory) : IAdminModuleDatabase
{
    public string Schema => ProfileDbContext.Schema;

    public async Task MigrateAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        ProfileDbContext db = scope.ServiceProvider.GetRequiredService<ProfileDbContext>();
        await db.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> HasPendingMigrationsAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        ProfileDbContext db = scope.ServiceProvider.GetRequiredService<ProfileDbContext>();
        return (await db.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false)).Any();
    }
}
