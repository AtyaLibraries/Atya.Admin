using Microsoft.Extensions.Logging;

namespace Atya.Admin.Email;

/// <summary>
/// An email template a module (or the platform) declares. The Email module renders it; values are HTML-encoded in <see cref="Html"/>.
/// </summary>
/// <param name="Key">Unique key, <c>{moduleId}.{name}</c> (platform templates use <c>admin.</c>), for example <c>admin.invitation</c>.</param>
/// <param name="DisplayName">Name shown on the Email page, for example "Invitation".</param>
/// <param name="Subject">Subject line; may contain placeholders.</param>
/// <param name="Html">HTML body; may contain placeholders such as <c>{{link}}</c>.</param>
/// <param name="Text">Plain-text body; may contain placeholders.</param>
/// <param name="Placeholders">Every placeholder name the template uses, without braces, for example <c>link</c>.</param>
public sealed record EmailTemplateDefinition(
    string Key,
    string DisplayName,
    string Subject,
    string Html,
    string Text,
    IReadOnlyList<string> Placeholders);

/// <summary>A template together with the module that declared it (<see langword="null"/> for the platform).</summary>
/// <param name="ModuleId">Declaring module id, or <see langword="null"/> for the platform.</param>
/// <param name="Definition">The template.</param>
public sealed record AdminEmailTemplateInfo(string? ModuleId, EmailTemplateDefinition Definition);

/// <summary>One email to send.</summary>
/// <param name="Template">Template key.</param>
/// <param name="To">Recipient address.</param>
/// <param name="ToName">Recipient display name.</param>
/// <param name="Values">Placeholder values. May contain one-time links: senders must never log or store them.</param>
public sealed record AdminEmail(string Template, string To, string? ToName, IReadOnlyDictionary<string, string> Values);

/// <summary>
/// Sends admin emails. The core registers a no-op sender; the Email module replaces it.
/// Sending is fire-and-forget for callers: implementations queue the email and never throw for delivery problems.
/// </summary>
public interface IAdminEmailSender
{
    /// <summary>Gets a value indicating whether emails are actually delivered (an email transport is configured and enabled).</summary>
    bool IsEnabled { get; }

    /// <summary>Queues an email for delivery.</summary>
    /// <param name="email">The email.</param>
    /// <param name="cancellationToken">Cancels queueing (not delivery).</param>
    /// <returns>A task that completes when the email is queued.</returns>
    ValueTask SendAsync(AdminEmail email, CancellationToken cancellationToken = default);
}

/// <summary>The default sender: delivers nothing and logs a warning (without values, which may hold one-time links).</summary>
internal sealed partial class NoOpAdminEmailSender(ILogger<NoOpAdminEmailSender> logger) : IAdminEmailSender
{
    public bool IsEnabled => false;

    public ValueTask SendAsync(AdminEmail email, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(email);
        LogNotSent(logger, email.Template);
        return ValueTask.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Email is not configured: the '{Template}' email was not sent. Add the Email module and configure Admin:Email.")]
    private static partial void LogNotSent(ILogger logger, string template);
}

/// <summary>Email templates the platform itself declares (sign-in related emails); filled by the platform features.</summary>
internal static class AdminEmailTemplates
{
    public static IReadOnlyList<EmailTemplateDefinition> Platform { get; } = PlatformEmailTemplates.All;
}
