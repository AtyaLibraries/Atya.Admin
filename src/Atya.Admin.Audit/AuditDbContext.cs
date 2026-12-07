using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin.Audit;

/// <summary>One audit log row. Rows are only ever inserted; retention is the only thing that removes them.</summary>
internal sealed class AuditEntryRow
{
    public long Id { get; set; }

    public DateTimeOffset OccurredAt { get; set; }

    public string Action { get; set; } = string.Empty;

    public string? ModuleId { get; set; }

    public string Outcome { get; set; } = string.Empty;

    public int StatusCode { get; set; }

    public Guid? ActorId { get; set; }

    public string? ActorEmail { get; set; }

    public string? TargetType { get; set; }

    public string? TargetId { get; set; }

    public string? TargetLabel { get; set; }

    /// <summary>JSON array of <c>{ field, old, new }</c> (jsonb).</summary>
    public string? Changes { get; set; }

    public string? Note { get; set; }

    public string? Ip { get; set; }

    public string? UserAgent { get; set; }

    public string? TraceId { get; set; }
}

/// <summary>The Audit module's table, stored in the <c>audit</c> schema.</summary>
internal sealed class AuditDbContext(DbContextOptions<AuditDbContext> options) : DbContext(options)
{
    public const string Schema = "audit";

    public DbSet<AuditEntryRow> Entries => Set<AuditEntryRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<AuditEntryRow>(entity =>
        {
            entity.ToTable("audit_entries");
            entity.HasKey(row => row.Id);
            entity.Property(row => row.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(row => row.OccurredAt).HasColumnName("occurred_at");
            entity.Property(row => row.Action).HasColumnName("action");
            entity.Property(row => row.ModuleId).HasColumnName("module_id");
            entity.Property(row => row.Outcome).HasColumnName("outcome");
            entity.Property(row => row.StatusCode).HasColumnName("status_code");
            entity.Property(row => row.ActorId).HasColumnName("actor_id");
            entity.Property(row => row.ActorEmail).HasColumnName("actor_email");
            entity.Property(row => row.TargetType).HasColumnName("target_type");
            entity.Property(row => row.TargetId).HasColumnName("target_id");
            entity.Property(row => row.TargetLabel).HasColumnName("target_label");
            entity.Property(row => row.Changes).HasColumnName("changes").HasColumnType("jsonb");
            entity.Property(row => row.Note).HasColumnName("note");
            entity.Property(row => row.Ip).HasColumnName("ip");
            entity.Property(row => row.UserAgent).HasColumnName("user_agent");
            entity.Property(row => row.TraceId).HasColumnName("trace_id");
            entity.HasIndex(row => row.OccurredAt).HasDatabaseName("ix_audit_entries_occurred_at");
            entity.HasIndex(row => row.ActorId).HasDatabaseName("ix_audit_entries_actor_id");
            entity.HasIndex(row => new { row.TargetType, row.TargetId }).HasDatabaseName("ix_audit_entries_target");
            entity.HasIndex(row => row.Action).HasDatabaseName("ix_audit_entries_action");
        });
    }
}

/// <summary>Lets <c>dotnet ef</c> create the context without starting an application. Never connects.</summary>
internal sealed class AuditDbContextDesignFactory : IDesignTimeDbContextFactory<AuditDbContext>
{
    public AuditDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<AuditDbContext>();
        AdminDatabase.ConfigureDesignTime(builder, AuditDbContext.Schema);
        return new AuditDbContext(builder.Options);
    }
}

/// <summary>Applies the audit migrations at startup (see <see cref="IAdminModuleDatabase"/>).</summary>
internal sealed class AuditModuleDatabase(IServiceScopeFactory scopeFactory) : IAdminModuleDatabase
{
    public string Schema => AuditDbContext.Schema;

    public async Task MigrateAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        AuditDbContext db = scope.ServiceProvider.GetRequiredService<AuditDbContext>();
        await db.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> HasPendingMigrationsAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        AuditDbContext db = scope.ServiceProvider.GetRequiredService<AuditDbContext>();
        return (await db.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false)).Any();
    }
}
