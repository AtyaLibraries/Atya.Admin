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

    /// <summary>The instance id of the server that holds the message in memory (see <see cref="EmailInstance"/>).</summary>
    public string? Owner { get; set; }

    /// <summary>When the owner last said it still holds the message.</summary>
    public DateTimeOffset? HeartbeatAt { get; set; }
}

/// <summary>A customised email template (one row per template key). Overrides the declared default.</summary>
internal sealed class TemplateOverrideRow
{
    public string Key { get; set; } = string.Empty;

    public string Subject { get; set; } = string.Empty;

    public string Html { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;

    public int Version { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public Guid UpdatedById { get; set; }

    public string UpdatedByEmail { get; set; } = string.Empty;
}

/// <summary>One saved version of a customised template, or the version a reset removed (<see cref="Action"/> <c>reset</c>).</summary>
internal sealed class TemplateVersionRow
{
    public long Id { get; set; }

    public string Key { get; set; } = string.Empty;

    public int Version { get; set; }

    public string Subject { get; set; } = string.Empty;

    public string Html { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;

    public string Action { get; set; } = string.Empty;

    public DateTimeOffset ChangedAt { get; set; }

    public Guid ChangedById { get; set; }

    public string ChangedByEmail { get; set; } = string.Empty;
}

/// <summary>A rendered preview document, kept until it expires and served only to the user who asked for it.</summary>
internal sealed class TemplatePreviewRow
{
    public string Id { get; set; } = string.Empty;

    public Guid UserId { get; set; }

    public string Html { get; set; } = string.Empty;

    public DateTimeOffset ExpiresAt { get; set; }
}

/// <summary>The Email module's tables, stored in the <c>email</c> schema.</summary>
internal sealed class EmailDbContext(DbContextOptions<EmailDbContext> options) : DbContext(options)
{
    public const string Schema = "email";

    public DbSet<EmailDeliveryRow> Deliveries => Set<EmailDeliveryRow>();

    public DbSet<TemplateOverrideRow> Overrides => Set<TemplateOverrideRow>();

    public DbSet<TemplateVersionRow> Versions => Set<TemplateVersionRow>();

    public DbSet<TemplatePreviewRow> Previews => Set<TemplatePreviewRow>();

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
            entity.Property(row => row.Owner).HasColumnName("owner");
            entity.Property(row => row.HeartbeatAt).HasColumnName("heartbeat_at");
            entity.HasIndex(row => row.CreatedAt).HasDatabaseName("ix_deliveries_created_at");

            // The heartbeat and the sweep only ever look at queued rows, a small part of the log.
            entity.HasIndex(row => row.Owner).HasDatabaseName("ix_deliveries_queued").HasFilter("status = 'queued'");
        });

        modelBuilder.Entity<TemplatePreviewRow>(entity =>
        {
            entity.ToTable("template_previews");
            entity.HasKey(row => row.Id);
            entity.Property(row => row.Id).HasColumnName("id");
            entity.Property(row => row.UserId).HasColumnName("user_id");
            entity.Property(row => row.Html).HasColumnName("html");
            entity.Property(row => row.ExpiresAt).HasColumnName("expires_at");
            entity.HasIndex(row => row.UserId).HasDatabaseName("ix_template_previews_user_id");
        });

        modelBuilder.Entity<TemplateOverrideRow>(entity =>
        {
            entity.ToTable("template_overrides");
            entity.HasKey(row => row.Key);
            entity.Property(row => row.Key).HasColumnName("key");
            entity.Property(row => row.Subject).HasColumnName("subject");
            entity.Property(row => row.Html).HasColumnName("html");
            entity.Property(row => row.Text).HasColumnName("text");
            entity.Property(row => row.Version).HasColumnName("version");
            entity.Property(row => row.UpdatedAt).HasColumnName("updated_at");
            entity.Property(row => row.UpdatedById).HasColumnName("updated_by_id");
            entity.Property(row => row.UpdatedByEmail).HasColumnName("updated_by_email");
        });

        modelBuilder.Entity<TemplateVersionRow>(entity =>
        {
            entity.ToTable("template_versions");
            entity.HasKey(row => row.Id);
            entity.Property(row => row.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(row => row.Key).HasColumnName("key");
            entity.Property(row => row.Version).HasColumnName("version");
            entity.Property(row => row.Subject).HasColumnName("subject");
            entity.Property(row => row.Html).HasColumnName("html");
            entity.Property(row => row.Text).HasColumnName("text");
            entity.Property(row => row.Action).HasColumnName("action");
            entity.Property(row => row.ChangedAt).HasColumnName("changed_at");
            entity.Property(row => row.ChangedById).HasColumnName("changed_by_id");
            entity.Property(row => row.ChangedByEmail).HasColumnName("changed_by_email");
            entity.HasIndex(row => row.Key).HasDatabaseName("ix_template_versions_key");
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

/// <summary>Applies the email migrations at startup (see <see cref="IAdminModuleDatabase"/>) and then fails the rows a stopped server left behind.</summary>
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
