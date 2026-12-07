using Atya.Admin;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin.Email;

/// <summary>The statuses of a delivery row.</summary>
internal static class EmailDeliveryStatus
{
    public const string Queued = "queued";
    public const string Sent = "sent";
    public const string Failed = "failed";
    public const string Skipped = "skipped";

    public static readonly string[] All = [Queued, Sent, Failed, Skipped];
}

/// <summary>One delivery log row. Holds no placeholder values, links or message text: only what is needed to see what happened.</summary>
internal sealed class EmailDeliveryRow
{
    public long Id { get; set; }

    public string Template { get; set; } = string.Empty;

    public string ToAddress { get; set; } = string.Empty;

    public string Status { get; set; } = EmailDeliveryStatus.Queued;

    public int Attempts { get; set; }

    public string? LastError { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? SentAt { get; set; }

    public string? TraceId { get; set; }
}

/// <summary>The Email module's table, stored in the <c>email</c> schema.</summary>
internal sealed class EmailDbContext(DbContextOptions<EmailDbContext> options) : DbContext(options)
{
    public const string Schema = "email";

    public DbSet<EmailDeliveryRow> Deliveries => Set<EmailDeliveryRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<EmailDeliveryRow>(entity =>
        {
            entity.ToTable("deliveries");
            entity.HasKey(row => row.Id);
            entity.Property(row => row.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(row => row.Template).HasColumnName("template");
            entity.Property(row => row.ToAddress).HasColumnName("to_address");
            entity.Property(row => row.Status).HasColumnName("status");
            entity.Property(row => row.Attempts).HasColumnName("attempts");
            entity.Property(row => row.LastError).HasColumnName("last_error");
            entity.Property(row => row.CreatedAt).HasColumnName("created_at");
            entity.Property(row => row.SentAt).HasColumnName("sent_at");
            entity.Property(row => row.TraceId).HasColumnName("trace_id");
            entity.HasIndex(row => row.CreatedAt).HasDatabaseName("ix_deliveries_created_at");
        });
    }
}

/// <summary>Lets <c>dotnet ef</c> create the context without starting an application. Never connects.</summary>
internal sealed class EmailDbContextDesignFactory : IDesignTimeDbContextFactory<EmailDbContext>
{
    public EmailDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<EmailDbContext>();
        AdminDatabase.ConfigureDesignTime(builder, EmailDbContext.Schema);
        return new EmailDbContext(builder.Options);
    }
}

/// <summary>Applies the email migrations at startup (see <see cref="IAdminModuleDatabase"/>) and then fails the rows a restart interrupted.</summary>
internal sealed class EmailModuleDatabase(IServiceScopeFactory scopeFactory, EmailRecovery recovery) : IAdminModuleDatabase
{
    public string Schema => EmailDbContext.Schema;

    public async Task MigrateAsync(CancellationToken cancellationToken)
    {
        await using (AsyncServiceScope scope = scopeFactory.CreateAsyncScope())
        {
            EmailDbContext db = scope.ServiceProvider.GetRequiredService<EmailDbContext>();
            await db.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
        }

        await recovery.RecoverAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> HasPendingMigrationsAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        EmailDbContext db = scope.ServiceProvider.GetRequiredService<EmailDbContext>();
        return (await db.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false)).Any();
    }
}
