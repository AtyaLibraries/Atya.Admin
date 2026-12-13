using System.Diagnostics;
using System.Threading.Channels;
using Atya.Admin.Modules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Atya.Admin.Email;

/// <summary>An email waiting for the worker. Lives in memory only; the values are never written anywhere.</summary>
internal sealed record QueuedEmail(long DeliveryId, EmailTemplateDefinition Template, string To, string? ToName, IReadOnlyDictionary<string, string> Values, EmailTemplateDefinition? Draft = null);

/// <summary>
/// The Email module's <see cref="IAdminEmailSender"/>: validates the email, writes a delivery row and queues the message for the background worker.
/// It never waits for SMTP and never logs, stores or returns placeholder values.
/// </summary>
internal sealed partial class QueuedAdminEmailSender(
    IAdminManifest manifest,
    IOptions<EmailOptions> options,
    IAdminSettings settings,
    IServiceScopeFactory scopeFactory,
    EmailInstance instance,
    TimeProvider time,
    ILogger<QueuedAdminEmailSender> logger) : IAdminEmailSender
{
    private readonly Channel<QueuedEmail> queue = Channel.CreateUnbounded<QueuedEmail>(new UnboundedChannelOptions { SingleReader = true });

    /// <summary>Gets the reading side of the queue, for the worker.</summary>
    public ChannelReader<QueuedEmail> Reader => queue.Reader;

    /// <inheritdoc />
    public bool IsEnabled => options.Value.Smtp.IsConfigured;

    /// <inheritdoc />
    public async ValueTask SendAsync(AdminEmail email, CancellationToken cancellationToken = default)
    {
        EmailTemplateDefinition template = Validate(email);
        try
        {
            await EnqueueAsync(email, template, null, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Sending is fire-and-forget for callers: a log write problem never fails the request that asked for the email.
            LogNotQueued(logger, email.Template, exception);
        }
    }

    /// <summary>Validates and queues an email, and returns the id of its delivery row. Throws when the log cannot be written.</summary>
    /// <param name="email">The email.</param>
    /// <param name="cancellationToken">Cancels queueing.</param>
    /// <returns>The delivery id.</returns>
    public Task<long> EnqueueAsync(AdminEmail email, CancellationToken cancellationToken) =>
        EnqueueAsync(email, Validate(email), null, cancellationToken);

    /// <summary>Queues an email rendered from an unsaved draft of its template (the template editor's test send).</summary>
    /// <param name="email">The email; its template key must be declared.</param>
    /// <param name="draft">The draft subject, HTML and text.</param>
    /// <param name="cancellationToken">Cancels queueing.</param>
    /// <returns>The delivery id.</returns>
    public Task<long> EnqueueDraftAsync(AdminEmail email, EmailTemplateDefinition draft, CancellationToken cancellationToken) =>
        EnqueueAsync(email, Validate(email), draft, cancellationToken);

    private EmailTemplateDefinition Validate(AdminEmail email)
    {
        ArgumentNullException.ThrowIfNull(email);
        ArgumentException.ThrowIfNullOrWhiteSpace(email.To);

        EmailTemplateDefinition template = manifest.EmailTemplates
            .Select(info => info.Definition)
            .FirstOrDefault(definition => string.Equals(definition.Key, email.Template, StringComparison.Ordinal))
            ?? throw new ArgumentException($"No module declares the email template '{email.Template}'.", nameof(email));

        IReadOnlyList<string> missing = EmailRenderer.Missing(template, email.Values ?? new Dictionary<string, string>());
        if (missing.Count > 0)
        {
            throw new ArgumentException($"The email template '{template.Key}' needs a value for: {string.Join(", ", missing)}.", nameof(email));
        }

        return template;
    }

    private async Task<long> EnqueueAsync(AdminEmail email, EmailTemplateDefinition template, EmailTemplateDefinition? draft, CancellationToken cancellationToken)
    {
        bool configured = IsEnabled;
        bool switchedOn = await settings.GetAsync<bool>(EmailModule.DeliveryEnabledSetting, cancellationToken).ConfigureAwait(false);
        string? skipReason = !configured
            ? "Email is not configured (no SMTP host)."
            : !switchedOn ? "Email delivery is switched off in settings." : null;

        DateTimeOffset now = time.GetUtcNow();
        var row = new EmailDeliveryRow
        {
            Template = template.Key,
            ToAddress = email.To.Trim(),
            Status = skipReason is null ? EmailDeliveryStatus.Queued : EmailDeliveryStatus.Skipped,
            Attempts = 0,
            LastError = skipReason,
            CreatedAt = now,
            TraceId = Activity.Current?.TraceId.ToString(),
            Owner = instance.Id,
            HeartbeatAt = now,
        };

        await using (AsyncServiceScope scope = scopeFactory.CreateAsyncScope())
        {
            EmailDbContext db = scope.ServiceProvider.GetRequiredService<EmailDbContext>();
            db.Deliveries.Add(row);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        if (skipReason is not null)
        {
            LogSkipped(logger, template.Key, row.Id, skipReason);
            return row.Id;
        }

        var values = new Dictionary<string, string>(email.Values ?? new Dictionary<string, string>(), StringComparer.Ordinal);
        queue.Writer.TryWrite(new QueuedEmail(row.Id, template, row.ToAddress, email.ToName, values, draft));
        return row.Id;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "The '{Template}' email (delivery {DeliveryId}) was not sent: {Reason}")]
    private static partial void LogSkipped(ILogger logger, string template, long deliveryId, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "The '{Template}' email could not be queued because the delivery log could not be written.")]
    private static partial void LogNotQueued(ILogger logger, string template, Exception exception);
}
