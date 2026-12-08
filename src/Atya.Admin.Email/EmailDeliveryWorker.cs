using Atya.Admin.Modules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Atya.Admin.Email;

/// <summary>How often and how patiently the worker retries a delivery.</summary>
/// <param name="MaxAttempts">Attempts in total (the first one included).</param>
/// <param name="Delays">Wait before attempt 2, 3, ...; the last delay repeats.</param>
internal sealed record EmailRetryPolicy(int MaxAttempts, IReadOnlyList<TimeSpan> Delays)
{
    public static EmailRetryPolicy Default { get; } = new(3, [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30)]);

    public TimeSpan DelayBefore(int nextAttempt) => Delays.Count == 0 ? TimeSpan.Zero : Delays[Math.Min(nextAttempt - 2, Delays.Count - 1)];
}

/// <summary>Fails the rows a restart left <c>queued</c>: their messages lived in memory only and are gone.</summary>
internal sealed partial class EmailRecovery(IServiceScopeFactory scopeFactory, TimeProvider time, ILogger<EmailRecovery> logger)
{
    internal const string InterruptedError = "Interrupted by a restart.";

    // Rows queued by this process are never older than this, so a late recovery cannot touch them.
    private readonly DateTimeOffset startedAt = time.GetUtcNow();

    public async Task<int> RecoverAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        EmailDbContext db = scope.ServiceProvider.GetRequiredService<EmailDbContext>();
        int count = await db.Deliveries
            .Where(row => row.Status == EmailDeliveryStatus.Queued && row.CreatedAt < startedAt)
            .ExecuteUpdateAsync(
                set => set.SetProperty(row => row.Status, EmailDeliveryStatus.Failed).SetProperty(row => row.LastError, InterruptedError),
                cancellationToken)
            .ConfigureAwait(false);
        if (count > 0)
        {
            LogRecovered(logger, count);
        }

        return count;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Count} queued emails were interrupted by a restart and are marked failed.")]
    private static partial void LogRecovered(ILogger logger, int count);
}

/// <summary>Reads the queue, renders each email and sends it over SMTP with retries. Several emails are sent at once; one slow server never blocks the others for long.</summary>
internal sealed partial class EmailDeliveryWorker(
    QueuedAdminEmailSender sender,
    IEmailTransport transport,
    EmailRecovery recovery,
    EmailTemplateStore templates,
    EmailRetryPolicy retry,
    IOptions<EmailOptions> options,
    IAdminSettings settings,
    IServiceScopeFactory scopeFactory,
    TimeProvider time,
    ILogger<EmailDeliveryWorker> logger) : BackgroundService
{
    internal const int MaxConcurrent = 4;
    internal const int MaxErrorLength = 500;

    private readonly SemaphoreSlim gate = new(MaxConcurrent, MaxConcurrent);

    public override void Dispose()
    {
        gate.Dispose();
        base.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        Task recovering = RecoverWithRetryAsync(stoppingToken);
        var inFlight = new List<Task>();
        try
        {
            await foreach (QueuedEmail email in sender.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
            {
                await gate.WaitAsync(stoppingToken).ConfigureAwait(false);
                inFlight.RemoveAll(task => task.IsCompleted);
                inFlight.Add(RunAsync(email, stoppingToken));
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopping: what is not sent stays queued and is marked failed at the next start.
        }

        await Task.WhenAll(inFlight.Append(recovering)).ConfigureAwait(false);
    }

    /// <summary>
    /// The database may not be migrated yet when the host starts workers (migrations run in a later startup step);
    /// <see cref="EmailModuleDatabase"/> recovers right after migrating, this covers hosts whose migrations were applied beforehand.
    /// </summary>
    private async Task RecoverWithRetryAsync(CancellationToken stoppingToken)
    {
        for (int attempt = 1; attempt <= 30 && !stoppingToken.IsCancellationRequested; attempt++)
        {
            try
            {
                await recovery.RecoverAsync(stoppingToken).ConfigureAwait(false);
                return;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                if (attempt == 30)
                {
                    LogRecoveryFailed(logger, exception);
                    return;
                }

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), time, stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    private async Task RunAsync(QueuedEmail email, CancellationToken stoppingToken)
    {
        try
        {
            await DeliverAsync(email, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Left queued on purpose (see ExecuteAsync).
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogUnexpected(logger, email.Template.Key, email.DeliveryId, exception.GetType().Name);
            await TryUpdateAsync(email.DeliveryId, EmailDeliveryStatus.Failed, null, "Unexpected error: " + exception.GetType().Name, stoppingToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task DeliverAsync(QueuedEmail email, CancellationToken stoppingToken)
    {
        SmtpOptions smtp = options.Value.Smtp;
        string productName = await settings.GetAsync<string?>(EmailModule.ProductNameSetting, stoppingToken).ConfigureAwait(false) ?? "Atya Admin";
        string senderAddress = await settings.GetAsync<string?>(EmailModule.SenderAddressSetting, stoppingToken).ConfigureAwait(false) ?? "no-reply@localhost";
        string senderName = await settings.GetAsync<string?>(EmailModule.SenderNameSetting, stoppingToken).ConfigureAwait(false) ?? string.Empty;

        MimeMessage message;
        try
        {
            EmailTemplateDefinition effective = email.Draft ?? await templates.ResolveAsync(email.Template, stoppingToken).ConfigureAwait(false);
            RenderedEmail rendered = EmailRenderer.Render(effective, email.Values, productName, email.ToName ?? email.To);
            message = new MimeMessage();
            message.From.Add(new MailboxAddress(senderName, senderAddress));
            message.To.Add(new MailboxAddress(email.ToName ?? string.Empty, email.To));
            message.Subject = rendered.Subject;
            message.Body = new BodyBuilder { TextBody = rendered.Text, HtmlBody = rendered.Html }.ToMessageBody();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Bad sender or recipient address: retrying cannot help.
            await TryUpdateAsync(email.DeliveryId, EmailDeliveryStatus.Failed, 0, Describe(exception, email, smtp), stoppingToken).ConfigureAwait(false);
            return;
        }

        for (int attempt = 1; attempt <= retry.MaxAttempts; attempt++)
        {
            try
            {
                await transport.SendAsync(message, smtp, stoppingToken).ConfigureAwait(false);
                await TryUpdateAsync(email.DeliveryId, EmailDeliveryStatus.Sent, attempt, null, stoppingToken, sentAt: time.GetUtcNow()).ConfigureAwait(false);
                return;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                string error = Describe(exception, email, smtp);
                bool last = attempt == retry.MaxAttempts;
                await TryUpdateAsync(email.DeliveryId, last ? EmailDeliveryStatus.Failed : EmailDeliveryStatus.Queued, attempt, error, stoppingToken).ConfigureAwait(false);
                LogAttemptFailed(logger, email.Template.Key, email.DeliveryId, attempt, retry.MaxAttempts);
                if (!last)
                {
                    await Task.Delay(retry.DelayBefore(attempt + 1), time, stoppingToken).ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>Error text for the delivery log: the exception type and message, with every placeholder value and the SMTP password removed.</summary>
    internal static string Describe(Exception exception, QueuedEmail email, SmtpOptions smtp)
    {
        string text = exception.GetType().Name + ": " + exception.Message;
        IEnumerable<string> secrets = email.Values.Values.Append(smtp.Password ?? string.Empty).Where(value => value.Length >= 4);
        foreach (string secret in secrets)
        {
            text = text.Replace(secret, "[hidden]", StringComparison.Ordinal);
        }

        text = text.ReplaceLineEndings(" ");
        return text.Length > MaxErrorLength ? text[..MaxErrorLength] : text;
    }

    private async Task TryUpdateAsync(long id, string status, int? attempts, string? error, CancellationToken cancellationToken, DateTimeOffset? sentAt = null)
    {
        try
        {
            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            EmailDbContext db = scope.ServiceProvider.GetRequiredService<EmailDbContext>();
            await db.Deliveries.Where(r => r.Id == id).ExecuteUpdateAsync(
                set =>
                {
                    set.SetProperty(r => r.Status, status);
                    set.SetProperty(r => r.LastError, error);
                    set.SetProperty(r => r.SentAt, sentAt);
                    if (attempts is { } count)
                    {
                        set.SetProperty(r => r.Attempts, count);
                    }
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogLogWriteFailed(logger, id, exception);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sending the '{Template}' email (delivery {DeliveryId}) failed on attempt {Attempt} of {MaxAttempts}.")]
    private static partial void LogAttemptFailed(ILogger logger, string template, long deliveryId, int attempt, int maxAttempts);

    [LoggerMessage(Level = LogLevel.Error, Message = "The '{Template}' email (delivery {DeliveryId}) failed unexpectedly: {ExceptionType}.")]
    private static partial void LogUnexpected(ILogger logger, string template, long deliveryId, string exceptionType);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not update delivery {DeliveryId} in the email delivery log.")]
    private static partial void LogLogWriteFailed(ILogger logger, long deliveryId, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not mark queued emails interrupted by a restart as failed.")]
    private static partial void LogRecoveryFailed(ILogger logger, Exception exception);
}
