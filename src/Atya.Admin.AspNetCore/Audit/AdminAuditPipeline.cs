using System.Diagnostics;
using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Atya.Admin.Modules;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Atya.Admin.Audit;

/// <summary>The default <see cref="IAdminAuditLog"/>: discards entries.</summary>
internal sealed class NoOpAdminAuditLog : IAdminAuditLog
{
    public ValueTask RecordAsync(AdminAuditEntry entry, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
}

/// <summary>Scoped collector of what a request tells the audit log.</summary>
internal sealed class AdminAuditContext : IAdminAuditContext
{
    internal const int MaxIdLength = 256;
    internal const int MaxLabelLength = 256;
    internal const int MaxNoteLength = 1000;
    internal const int MaxValueLength = 500;
    internal const int MaxChanges = 50;

    private readonly List<AdminAuditChange> changes = [];

    public string? TargetType { get; private set; }

    public string? TargetId { get; private set; }

    public string? TargetLabel { get; private set; }

    public string? NoteText { get; private set; }

    public bool ActorOverridden { get; private set; }

    public Guid? ActorId { get; private set; }

    public string? ActorEmail { get; private set; }

    public IReadOnlyList<AdminAuditChange> Changes => changes;

    public void Target(string type, string? id, string? label)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        TargetType = Truncate(type, 64);
        TargetId = Truncate(id, MaxIdLength);
        TargetLabel = Truncate(label, MaxLabelLength);
    }

    public void Change(string field, object? oldValue, object? newValue)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(field);
        if (changes.Count < MaxChanges)
        {
            changes.Add(new AdminAuditChange(Truncate(field, 100)!, ToJson(oldValue), ToJson(newValue)));
        }
    }

    public void Note(string text) => NoteText = Truncate(text, MaxNoteLength);

    public void Actor(Guid? id, string? email)
    {
        ActorOverridden = true;
        ActorId = id;
        ActorEmail = Truncate(email, MaxLabelLength);
    }

    internal static string? Truncate(string? value, int max) =>
        value is null || value.Length <= max ? value : value[..max];

    private static JsonElement ToJson(object? value)
    {
        if (value is null)
        {
            return JsonSerializer.SerializeToElement<object?>(null);
        }

        JsonElement element = JsonSerializer.SerializeToElement(value, value.GetType());
        return element.ValueKind == JsonValueKind.String && element.GetString() is { Length: > MaxValueLength } text
            ? JsonSerializer.SerializeToElement(text[..MaxValueLength])
            : element;
    }
}

/// <summary>
/// Records one audit entry after every endpoint that has <see cref="AdminAuditAction"/> metadata ran, whatever the result.
/// It never reads request or response bodies. A failure to record is logged and does not fail the request.
/// </summary>
internal sealed partial class AdminAuditFilter(IAdminAuditLog log, TimeProvider time, ILogger<AdminAuditFilter> logger) : IEndpointFilter
{
    private const int MaxUserAgentLength = 512;

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        HttpContext http = context.HttpContext;
        Endpoint? endpoint = http.GetEndpoint();
        if (endpoint?.Metadata.GetMetadata<AdminAuditAction>() is not { } action)
        {
            return await next(context).ConfigureAwait(false);
        }

        object? result;
        try
        {
            result = await next(context).ConfigureAwait(false);
        }
        catch (Exception)
        {
            await RecordAsync(http, endpoint, action, StatusCodes.Status500InternalServerError).ConfigureAwait(false);
            throw;
        }

        await RecordAsync(http, endpoint, action, StatusOf(result, http)).ConfigureAwait(false);
        return result;
    }

    internal static int StatusOf(object? result, HttpContext http)
    {
        object? inner = result;
        while (inner is INestedHttpResult nested)
        {
            inner = nested.Result;
        }

        return inner switch
        {
            IStatusCodeHttpResult { StatusCode: { } code } => code,
            Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult => StatusCodes.Status403Forbidden,
            Microsoft.AspNetCore.Http.HttpResults.ChallengeHttpResult => StatusCodes.Status401Unauthorized,
            _ => http.Response.StatusCode,
        };
    }

    private async Task RecordAsync(HttpContext http, Endpoint endpoint, AdminAuditAction action, int statusCode)
    {
        try
        {
            var audit = (AdminAuditContext)http.RequestServices.GetRequiredService<IAdminAuditContext>();

            Guid? actorId;
            string? actorEmail;
            if (audit.ActorOverridden)
            {
                actorId = audit.ActorId;
                actorEmail = audit.ActorEmail;
            }
            else
            {
                ClaimsPrincipal user = http.User;
                actorId = Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), CultureInfo.InvariantCulture, out Guid id) ? id : null;
                actorEmail = AdminAuditContext.Truncate(user.FindFirstValue(ClaimTypes.Email) ?? user.FindFirstValue(ClaimTypes.Name), AdminAuditContext.MaxLabelLength);
            }

            string? userAgent = http.Request.Headers.UserAgent.ToString();
            var entry = new AdminAuditEntry(
                time.GetUtcNow(),
                action.Name,
                endpoint.Metadata.GetMetadata<AdminModuleEndpointMetadata>()?.ModuleId,
                statusCode is >= 200 and < 300 ? AdminAuditOutcome.Succeeded : AdminAuditOutcome.Failed,
                statusCode,
                actorId,
                actorEmail,
                audit.TargetType,
                audit.TargetId,
                audit.TargetLabel,
                audit.Changes.Count == 0 ? null : audit.Changes.ToList(),
                audit.NoteText,
                http.Connection.RemoteIpAddress?.ToString(),
                string.IsNullOrEmpty(userAgent) ? null : AdminAuditContext.Truncate(userAgent, MaxUserAgentLength),
                Activity.Current?.TraceId.ToString() ?? http.TraceIdentifier);

            await log.RecordAsync(entry, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogRecordFailed(logger, exception, action.Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not write the audit entry for '{Action}'. The request was not affected.")]
    private static partial void LogRecordFailed(ILogger logger, Exception exception, string action);
}
