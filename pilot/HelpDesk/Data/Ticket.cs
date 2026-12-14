namespace HelpDesk.Data;

internal sealed class Ticket
{
    public Guid Id { get; set; }

    /// <summary>Assigned by PostgreSQL; shown as HD-{number}.</summary>
    public int Number { get; set; }

    public required string Title { get; set; }

    public required string Description { get; set; }

    public required string Status { get; set; }

    public required string Priority { get; set; }

    public Guid ReporterId { get; set; }

    public Guid? AssigneeId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset DueAt { get; set; }

    public DateTimeOffset? ResolvedAt { get; set; }
}

internal sealed class TicketComment
{
    public Guid Id { get; set; }

    public Guid TicketId { get; set; }

    public Guid AuthorId { get; set; }

    public required string Body { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

internal static class TicketStatus
{
    public const string Open = "open";
    public const string InProgress = "in-progress";
    public const string Resolved = "resolved";
    public const string Closed = "closed";

    public static readonly string[] All = [Open, InProgress, Resolved, Closed];
}

internal static class TicketPriority
{
    public const string Low = "low";
    public const string Normal = "normal";
    public const string High = "high";
    public const string Urgent = "urgent";

    public static readonly string[] All = [Low, Normal, High, Urgent];
}
