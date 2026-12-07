using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Atya.Admin.Audit;

internal static class AuditEndpoints
{
    internal const int DefaultPageSize = 50;
    internal const int MaxPageSize = 200;

    internal static async Task<IResult> ListAsync(
        AuditDbContext db,
        CancellationToken cancellationToken,
        int page = 1,
        int pageSize = DefaultPageSize,
        string? search = null,
        string? action = null,
        string? outcome = null,
        string? actorId = null,
        string? targetType = null,
        string? targetId = null,
        string? from = null,
        string? to = null)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (page < 1)
        {
            errors["page"] = ["Page must be at least 1."];
        }

        if (pageSize < 1)
        {
            errors["pageSize"] = ["Page size must be at least 1."];
        }
        else if (pageSize > MaxPageSize)
        {
            errors["pageSize"] = [$"Page size must be at most {MaxPageSize}."];
        }

        string? outcomeFilter = string.IsNullOrWhiteSpace(outcome) ? null : outcome.Trim();
        if (outcomeFilter is not null && outcomeFilter is not (AdminAuditOutcome.Succeeded or AdminAuditOutcome.Failed))
        {
            errors["outcome"] = [$"Use '{AdminAuditOutcome.Succeeded}' or '{AdminAuditOutcome.Failed}'."];
        }

        Guid? actor = null;
        if (!string.IsNullOrWhiteSpace(actorId))
        {
            if (Guid.TryParse(actorId, CultureInfo.InvariantCulture, out Guid parsedActor))
            {
                actor = parsedActor;
            }
            else
            {
                errors["actorId"] = ["Enter a valid user id."];
            }
        }

        DateTimeOffset? fromTime = ParseTime(from, "from", errors);
        DateTimeOffset? toTime = ParseTime(to, "to", errors);
        if (fromTime is { } start && toTime is { } end && start > end && !errors.ContainsKey("from") && !errors.ContainsKey("to"))
        {
            errors["from"] = ["'From' must not be after 'to'."];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        IQueryable<AuditEntryRow> query = db.Entries.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            string pattern = "%" + search.Trim().Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";
            query = query.Where(e =>
                EF.Functions.ILike(e.Action, pattern, "\\")
                || (e.ActorEmail != null && EF.Functions.ILike(e.ActorEmail, pattern, "\\"))
                || (e.TargetLabel != null && EF.Functions.ILike(e.TargetLabel, pattern, "\\")));
        }

        if (!string.IsNullOrWhiteSpace(action))
        {
            string name = action.Trim();
            query = query.Where(e => e.Action == name);
        }

        if (outcomeFilter is not null)
        {
            query = query.Where(e => e.Outcome == outcomeFilter);
        }

        if (actor is { } actorGuid)
        {
            query = query.Where(e => e.ActorId == actorGuid);
        }

        if (!string.IsNullOrWhiteSpace(targetType))
        {
            string type = targetType.Trim();
            query = query.Where(e => e.TargetType == type);
        }

        if (!string.IsNullOrWhiteSpace(targetId))
        {
            string id = targetId.Trim();
            query = query.Where(e => e.TargetId == id);
        }

        if (fromTime is { } fromValue)
        {
            query = query.Where(e => e.OccurredAt >= fromValue);
        }

        if (toTime is { } toValue)
        {
            query = query.Where(e => e.OccurredAt <= toValue);
        }

        int total = await query.CountAsync(cancellationToken).ConfigureAwait(false);
        List<AuditEntryRow> rows = await query
            .OrderByDescending(e => e.OccurredAt)
            .ThenByDescending(e => e.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        int totalPages = (int)Math.Ceiling(total / (double)pageSize);
        return Results.Ok(new AuditPageResponse(rows.Select(ToResponse).ToList(), page, pageSize, total, totalPages));
    }

    internal static async Task<IResult> GetAsync(long id, AuditDbContext db, CancellationToken cancellationToken)
    {
        AuditEntryRow? row = await db.Entries.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id, cancellationToken).ConfigureAwait(false);
        return row is null
            ? Results.Problem(detail: "The audit entry does not exist.", statusCode: StatusCodes.Status404NotFound, title: "Not found")
            : Results.Ok(ToResponse(row));
    }

    internal static IResult Actions(EndpointDataSource endpoints) =>
        Results.Ok(ActionNames(endpoints));

    /// <summary>Every audited action name mapped in the app, sorted.</summary>
    internal static string[] ActionNames(EndpointDataSource endpoints) =>
        endpoints.Endpoints
            .Select(e => e.Metadata.GetMetadata<AdminAuditAction>()?.Name)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

    private static DateTimeOffset? ParseTime(string? value, string field, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        // Without an offset the time is read as UTC.
        if (DateTimeOffset.TryParse(value.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTimeOffset parsed))
        {
            return parsed;
        }

        errors[field] = ["Enter a date and time such as 2026-12-31T10:00:00Z."];
        return null;
    }

    private static AuditEntryResponse ToResponse(AuditEntryRow row) =>
        new(
            row.Id,
            row.OccurredAt,
            row.Action,
            row.ModuleId,
            row.Outcome,
            row.StatusCode,
            row.ActorId,
            row.ActorEmail,
            row.TargetType,
            row.TargetId,
            row.TargetLabel,
            row.Changes is null ? null : JsonDocument.Parse(row.Changes).RootElement.Clone(),
            row.Note,
            row.Ip,
            row.UserAgent,
            row.TraceId);
}
