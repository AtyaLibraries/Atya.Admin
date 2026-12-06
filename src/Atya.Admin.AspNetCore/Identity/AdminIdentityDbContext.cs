using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Atya.Admin.Identity;

/// <summary>
/// ASP.NET Core Identity tables, stored in the <c>identity</c> schema.
/// </summary>
internal sealed class AdminIdentityDbContext(DbContextOptions<AdminIdentityDbContext> options)
    : IdentityDbContext<AdminUser, AdminRole, Guid>(options)
{
    public const string Schema = "identity";

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.HasDefaultSchema(Schema);
        builder.Entity<AdminUser>().Property(user => user.DisplayName).HasMaxLength(256);
        builder.Entity<AdminRole>().Property(role => role.Description).HasMaxLength(256);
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
        return new AdminIdentityDbContext(builder.Options);
    }
}
