using System.Text.Json;
using Microsoft.AspNetCore.Builder;

namespace Atya.Admin.Audit;

/// <summary>Endpoint metadata naming the audit action an endpoint records. Add it with <see cref="AuditEndpointExtensions.Audited"/>.</summary>
/// <param name="Name">The action name: lowercase and dotted, starting with the module id (or <c>auth.</c> / <c>account.</c> for platform endpoints), for example <c>users.disable</c>.</param>
public sealed record AdminAuditAction(string Name);

/// <summary>
/// Endpoint metadata for a POST that changes nothing (for example a preview), so it needs no audit action. Add it with <see cref="AuditEndpointExtensions.NotAudited"/>.
/// </summary>
/// <param name="Reason">Why the endpoint is not audited.</param>
public sealed record AdminAuditExempt(string Reason);

/// <summary>The result of an audited request.</summary>
public static class AdminAuditOutcome
{
    /// <summary>The endpoint answered with a 2xx status.</summary>
    public const string Succeeded = "succeeded";

    /// <summary>The endpoint answered with anything else.</summary>
    public const string Failed = "failed";
}

/// <summary>One field a request changed. Values are small JSON values.</summary>
/// <param name="Field">The field name, for example <c>isDisabled</c>.</param>
/// <param name="Old">The previous value (JSON null when there was none).</param>
/// <param name="New">The new value (JSON null when removed).</param>
public sealed record AdminAuditChange(string Field, JsonElement Old, JsonElement New);

/// <summary>One audit entry as handed to <see cref="IAdminAuditLog"/>.</summary>
/// <param name="OccurredAt">When the request finished.</param>
/// <param name="Action">The audit action name.</param>
/// <param name="ModuleId">The module id, or <see langword="null"/> for platform endpoints.</param>
/// <param name="Outcome">One of <see cref="AdminAuditOutcome"/>.</param>
/// <param name="StatusCode">The HTTP status code of the response.</param>
/// <param name="ActorId">The signed-in user (for a failed sign-in: none).</param>
/// <param name="ActorEmail">The signed-in user's email (for a failed sign-in: the attempted email).</param>
/// <param name="TargetType">What the request acted on, for example <c>user</c>.</param>
/// <param name="TargetId">The id of the target.</param>
/// <param name="TargetLabel">A readable name of the target, for example an email.</param>
/// <param name="Changes">What changed.</param>
/// <param name="Note">Short free text.</param>
/// <param name="Ip">The connection's remote address.</param>
/// <param name="UserAgent">The user agent (at most 512 characters).</param>
/// <param name="TraceId">The trace id of the request.</param>
public sealed record AdminAuditEntry(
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
    IReadOnlyList<AdminAuditChange>? Changes,
    string? Note,
    string? Ip,
    string? UserAgent,
    string? TraceId);

/// <summary>
/// Where audit entries go. The platform default discards them; the Audit module replaces it with a database table.
/// Entries are written after the endpoint ran; a failure is logged and never fails the request.
/// </summary>
public interface IAdminAuditLog
{
    /// <summary>Records one entry.</summary>
    /// <param name="entry">The entry.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task that completes when the entry is stored.</returns>
    ValueTask RecordAsync(AdminAuditEntry entry, CancellationToken cancellationToken = default);
}

/// <summary>
/// Lets an endpoint say what it acted on. Inject it into a handler and call it; the platform adds who, when, where and the result.
/// Never pass passwords, tokens or other secrets, and keep values small.
/// </summary>
public interface IAdminAuditContext
{
    /// <summary>Sets what the request acts on, for example <c>("user", id, email)</c>, <c>("role", id, name)</c>, <c>("setting", key, displayName)</c>. Replaces an earlier target.</summary>
    /// <param name="type">The target type.</param>
    /// <param name="id">The target id; <see langword="null"/> when there is none (yet).</param>
    /// <param name="label">A readable name.</param>
    void Target(string type, string? id, string? label);

    /// <summary>Adds a changed field. Use small JSON-serialisable values (text, numbers, booleans, short lists).</summary>
    /// <param name="field">The field name.</param>
    /// <param name="oldValue">The previous value.</param>
    /// <param name="newValue">The new value.</param>
    void Change(string field, object? oldValue, object? newValue);

    /// <summary>Sets a short note, for example "Password reset by an administrator".</summary>
    /// <param name="text">The note.</param>
    void Note(string text);

    /// <summary>Overrides who is recorded as the actor (default: the signed-in user). Used by sign-in, where nobody is signed in yet.</summary>
    /// <param name="id">The user id, or <see langword="null"/>.</param>
    /// <param name="email">The user's email, or the attempted email.</param>
    void Actor(Guid? id, string? email);
}

/// <summary>Endpoint extensions for auditing.</summary>
public static class AuditEndpointExtensions
{
    /// <summary>
    /// Records every call of the endpoint in the audit log. Required on every state-changing endpoint under <c>/api/admin</c> (startup error ADM0014 otherwise).
    /// </summary>
    /// <typeparam name="TBuilder">The endpoint or group builder.</typeparam>
    /// <param name="builder">The builder.</param>
    /// <param name="action">The action name, lowercase and dotted, starting with the module id, for example <c>orders.cancel</c>.</param>
    /// <returns>The same builder.</returns>
    public static TBuilder Audited<TBuilder>(this TBuilder builder, string action)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(action);

        builder.WithMetadata(new AdminAuditAction(action));
        return builder;
    }

    /// <summary>
    /// Marks a POST/PUT/PATCH/DELETE endpoint that changes nothing (a preview or a dry run) so ADM0014 does not require an audit action.
    /// Never use it for an endpoint that writes anything.
    /// </summary>
    /// <typeparam name="TBuilder">The endpoint or group builder.</typeparam>
    /// <param name="builder">The builder.</param>
    /// <param name="reason">Why nothing needs recording.</param>
    /// <returns>The same builder.</returns>
    public static TBuilder NotAudited<TBuilder>(this TBuilder builder, string reason)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        builder.WithMetadata(new AdminAuditExempt(reason));
        return builder;
    }
}
