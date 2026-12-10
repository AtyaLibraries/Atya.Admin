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

/// <summary>One calendar day (in the requested time zone) of <c>GET /sign-ins</c>.</summary>
public sealed record SignInDayResponse(string Date, int SignIns, int Failed);

/// <summary>An attempted email with failed sign-ins.</summary>
public sealed record FailedSignInResponse(string Email, int Count, DateTimeOffset LastAt);

/// <summary>Answer of <c>GET /sign-ins</c>.</summary>
public sealed record SignInsResponse(string TimeZone, IReadOnlyList<SignInDayResponse> Days, IReadOnlyList<FailedSignInResponse> TopFailed);
