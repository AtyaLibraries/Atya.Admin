using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin.Identity;

/// <summary>
/// ASP.NET Core Identity tables, stored in the <c>identity</c> schema.
/// </summary>
internal sealed class AdminIdentityDbContext(DbContextOptions<AdminIdentityDbContext> options)
    : IdentityDbContext<AdminUser, AdminRole, Guid>(options), IDataProtectionKeyContext
{
    public const string Schema = "identity";

    /// <summary>The ASP.NET Core Data Protection key ring, shared by every server of the app.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.HasDefaultSchema(Schema);
        builder.Entity<AdminUser>().Property(user => user.DisplayName).HasMaxLength(256);
        builder.Entity<AdminRole>().Property(role => role.Description).HasMaxLength(256);

        builder.Entity<DataProtectionKey>(entity =>
        {
            entity.ToTable("data_protection_keys");
            entity.Property(k => k.Id).HasColumnName("id");
            entity.Property(k => k.FriendlyName).HasColumnName("friendly_name");
            entity.Property(k => k.Xml).HasColumnName("xml");
        });

        builder.Entity<AdminSessionRecord>(entity =>
        {
            entity.ToTable("sessions");
            entity.HasKey(s => s.Id);
            entity.Property(s => s.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(s => s.UserId).HasColumnName("user_id");
            entity.Property(s => s.CreatedAt).HasColumnName("created_at");
            entity.Property(s => s.LastSeenAt).HasColumnName("last_seen_at");
            entity.Property(s => s.ExpiresAt).HasColumnName("expires_at");
            entity.Property(s => s.SecurityStamp).HasColumnName("security_stamp");
            entity.Property(s => s.Ip).HasColumnName("ip").HasMaxLength(AdminSessionStore.MaxIpLength);
            entity.Property(s => s.UserAgent).HasColumnName("user_agent").HasMaxLength(AdminSessionStore.MaxUserAgentLength);
            entity.Property(s => s.SignInMethod).HasColumnName("sign_in_method").HasMaxLength(32);
            entity.Property(s => s.RememberMe).HasColumnName("remember_me");
            entity.Property(s => s.RevokedAt).HasColumnName("revoked_at");
            entity.Property(s => s.RevokedReason).HasColumnName("revoked_reason").HasMaxLength(32);
            entity.HasIndex(s => s.UserId).HasDatabaseName("ix_sessions_user_id");
            entity.HasOne<AdminUser>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    internal static void Configure(DbContextOptionsBuilder options, Npgsql.NpgsqlDataSource dataSource) =>
        options.UseNpgsql(dataSource, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", Schema));
}

/// <summary>
/// Lets <c>dotnet ef</c> create the context without starting an application. Never connects.
/// </summary>
internal sealed class AdminIdentityDbContextDesignFactory : IDesignTimeDbContextFactory<AdminIdentityDbContext>
{
    public AdminIdentityDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<AdminIdentityDbContext>();
        builder.UseNpgsql("Host=design-time;Database=design-time", npgsql =>
            npgsql.MigrationsHistoryTable("__ef_migrations_history", AdminIdentityDbContext.Schema));

        // The model depends on the store schema version, which the context reads from the application's IdentityOptions.
        // The running app sets version 3 (passkeys); the design-time model must match, or migrations would miss the tables.
        builder.UseApplicationServiceProvider(new ServiceCollection()
            .Configure<IdentityOptions>(options => options.Stores.SchemaVersion = IdentitySchemaVersions.Version3)
            .BuildServiceProvider());
        return new AdminIdentityDbContext(builder.Options);
    }
}
