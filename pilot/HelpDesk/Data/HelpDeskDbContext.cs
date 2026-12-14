using Atya.Admin;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace HelpDesk.Data;

internal sealed class HelpDeskDbContext(DbContextOptions<HelpDeskDbContext> options) : DbContext(options)
{
    public const string Schema = "helpdesk";

    public DbSet<Ticket> Tickets => Set<Ticket>();

    public DbSet<TicketComment> Comments => Set<TicketComment>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<Ticket>(ticket =>
        {
            ticket.ToTable("tickets");
            ticket.Property(t => t.Id).HasColumnName("id").ValueGeneratedNever();
            ticket.Property(t => t.Number).HasColumnName("number").UseIdentityAlwaysColumn();
            ticket.Property(t => t.Title).HasColumnName("title").HasMaxLength(200);
            ticket.Property(t => t.Description).HasColumnName("description").HasMaxLength(5000);
            ticket.Property(t => t.Status).HasColumnName("status").HasMaxLength(20);
            ticket.Property(t => t.Priority).HasColumnName("priority").HasMaxLength(20);
            ticket.Property(t => t.ReporterId).HasColumnName("reporter_id");
            ticket.Property(t => t.AssigneeId).HasColumnName("assignee_id");
            ticket.Property(t => t.CreatedAt).HasColumnName("created_at");
            ticket.Property(t => t.UpdatedAt).HasColumnName("updated_at");
            ticket.Property(t => t.DueAt).HasColumnName("due_at");
            ticket.Property(t => t.ResolvedAt).HasColumnName("resolved_at");
            // PostgreSQL's xmin: two status changes at once cannot both win.
            ticket.Property<uint>("Version").IsRowVersion();
            ticket.HasIndex(t => t.Number).IsUnique();
            ticket.HasIndex(t => t.UpdatedAt);
            ticket.HasIndex(t => t.AssigneeId);
        });

        modelBuilder.Entity<TicketComment>(comment =>
        {
            comment.ToTable("comments");
            comment.Property(c => c.Id).HasColumnName("id").ValueGeneratedNever();
            comment.Property(c => c.TicketId).HasColumnName("ticket_id");
            comment.Property(c => c.AuthorId).HasColumnName("author_id");
            comment.Property(c => c.Body).HasColumnName("body").HasMaxLength(5000);
            comment.Property(c => c.CreatedAt).HasColumnName("created_at");
            comment.HasOne<Ticket>().WithMany().HasForeignKey(c => c.TicketId);
            comment.HasIndex(c => new { c.TicketId, c.CreatedAt });
        });
    }
}

/// <summary>Lets <c>dotnet ef</c> build the model without a database.</summary>
internal sealed class HelpDeskDbContextFactory : IDesignTimeDbContextFactory<HelpDeskDbContext>
{
    public HelpDeskDbContext CreateDbContext(string[] args)
    {
        DbContextOptionsBuilder<HelpDeskDbContext> options = new();
        AdminDatabase.ConfigureDesignTime(options, HelpDeskDbContext.Schema);
        return new HelpDeskDbContext(options.Options);
    }
}
