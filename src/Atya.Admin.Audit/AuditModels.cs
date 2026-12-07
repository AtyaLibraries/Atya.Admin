using System.Text.Json;

namespace Atya.Admin.Audit;

/// <summary>An audit entry as returned by the Audit API.</summary>
public sealed record AuditEntryResponse(
    long Id,
    DateTimeOffset OccurredAt,
    string Action,
    string? ModuleId,
    string Outcome,
    int StatusCode,
    Guid? ActorId,
    string? ActorEmail,
    string? TargetType,
    string? TargetId,
    string? TargetLabel,
    JsonElement? Changes,
    string? Note,
    string? Ip,
    string? UserAgent,
    string? TraceId);

/// <summary>A page of audit entries, newest first.</summary>
public sealed record AuditPageResponse(IReadOnlyList<AuditEntryResponse> Items, int PageNumber, int PageSize, int TotalCount, int TotalPages);
