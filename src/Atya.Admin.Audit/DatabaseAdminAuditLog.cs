using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin.Audit;

/// <summary>Writes audit entries to <c>audit.audit_entries</c> in a scope of its own, so a failed request context cannot affect it.</summary>
internal sealed class DatabaseAdminAuditLog(IServiceScopeFactory scopeFactory) : IAdminAuditLog
{
    public async ValueTask RecordAsync(AdminAuditEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var row = new AuditEntryRow
        {
            OccurredAt = entry.OccurredAt.ToUniversalTime(),
            Action = entry.Action,
            ModuleId = entry.ModuleId,
            Outcome = entry.Outcome,
            StatusCode = entry.StatusCode,
            ActorId = entry.ActorId,
            ActorEmail = entry.ActorEmail,
            TargetType = entry.TargetType,
            TargetId = entry.TargetId,
            TargetLabel = entry.TargetLabel,
            Changes = entry.Changes is { Count: > 0 } changes
                ? JsonSerializer.Serialize(changes.Select(c => new ChangeJson(c.Field, c.Old, c.New)))
                : null,
            Note = entry.Note,
            Ip = entry.Ip,
            UserAgent = entry.UserAgent,
            TraceId = entry.TraceId,
        };

        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        AuditDbContext db = scope.ServiceProvider.GetRequiredService<AuditDbContext>();
        db.Entries.Add(row);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private sealed record ChangeJson(
        [property: JsonPropertyName("field")] string Field,
        [property: JsonPropertyName("old")] JsonElement Old,
        [property: JsonPropertyName("new")] JsonElement New);
}
