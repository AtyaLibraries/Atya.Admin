namespace HelpDesk.Tickets;

internal static class TicketLimits
{
    public const int Title = 200;
    public const int Description = 5000;
    public const int Comment = 5000;
}

internal sealed record TicketRow(
    Guid Id, int Number, string Reference, string Title, string Status, string Priority,
    Guid? AssigneeId, string? AssigneeName, bool AssignedToMe,
    DateTimeOffset DueAt, DateTimeOffset UpdatedAt);

internal sealed record TicketDetails(
    Guid Id, int Number, string Title, string Description, string Status, string Priority,
    Guid ReporterId, string? ReporterName, Guid? AssigneeId, string? AssigneeName, string? AssigneeEmail,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, DateTimeOffset DueAt, DateTimeOffset? ResolvedAt)
{
    /// <summary>The text of the link to the comment form.</summary>
    public string AddComment { get; } = "Add a comment";
}

internal sealed record TicketInput(string Title, string Description, string Priority);

internal sealed record TicketEditInput(string Title, string Description, string Priority, string? AssigneeEmail);

internal sealed record TicketCreated(Guid Id, int Number);

internal sealed record CommentRow(Guid Id, Guid AuthorId, string? AuthorName, DateTimeOffset CreatedAt, string Body);

internal sealed record CommentInput(string Body);
