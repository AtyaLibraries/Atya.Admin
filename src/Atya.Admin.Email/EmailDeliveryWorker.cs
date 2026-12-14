using Atya.Admin.Modules;
using Atya.Admin.Data;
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

/// <summary>This server's identity in the delivery log: a random id, new for every process.</summary>
internal sealed class EmailInstance
{
    public string Id { get; } = Guid.NewGuid().ToString("N");
}

/// <summary>
/// Who holds which queued email. The message lives only in its owner's memory, so several servers on one database must not touch each other's rows:
/// each row names its owner, the owner keeps a heartbeat on it, and a sweep fails the rows whose owner stopped doing so.
/// </summary>
internal sealed partial class EmailRecovery(IServiceScopeFactory scopeFactory, EmailInstance instance, TimeProvider time, ILogger<EmailRecovery> logger)
{
    internal const string InterruptedError = "Interrupted by a restart.";

    internal static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(30);
    internal static readonly TimeSpan SweepInterval = TimeSpan.FromMinutes(1);
    internal static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(2);

    /// <summary>Fails the <c>queued</c> rows of other servers (or of no server) whose heartbeat is older than two minutes. Never this server's own rows.</summary>
    /// <param name="cancellationToken">Cancels the update.</param>
    /// <returns>How many rows were failed.</returns>
    public async Task<int> RecoverAsync(CancellationToken cancellationToken)
    {
        string self = instance.Id;
        DateTimeOffset cutoff = time.GetUtcNow() - StaleAfter;
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        EmailDbContext db = scope.ServiceProvider.GetRequiredService<EmailDbContext>();

        // Before the SQL scripts are applied there is nothing to recover, and the query would log an error every minute.
        if (await AdminMigrations.IsNewAsync(db, cancellationToken).ConfigureAwait(false))
        {
            return 0;
        }

        // A row without a heartbeat was written before ownership existed: its age is the time since it was created.
        int count = await db.Deliveries
            .Where(row => row.Status == EmailDeliveryStatus.Queued && (row.Owner == null || row.Owner != self) && (row.HeartbeatAt ?? row.CreatedAt) < cutoff)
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

    /// <summary>Tells the other servers that this one still holds its queued rows.</summary>
    /// <param name="cancellationToken">Cancels the update.</param>
    /// <returns>How many rows were updated.</returns>
    public async Task<int> HeartbeatAsync(CancellationToken cancellationToken)
    {
        string self = instance.Id;
        DateTimeOffset now = time.GetUtcNow();
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        EmailDbContext db = scope.ServiceProvider.GetRequiredService<EmailDbContext>();
        return await db.Deliveries
            .Where(row => row.Status == EmailDeliveryStatus.Queued && row.Owner == self)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.HeartbeatAt, now), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Checks, in one conditional update, that a row is still <c>queued</c> and owned by this server, just before sending it.</summary>
    /// <param name="id">The delivery id.</param>
    /// <param name="cancellationToken">Cancels the update.</param>
    /// <returns><see langword="false"/> when a sweep already failed the row: the email must not be sent.</returns>
    public async Task<bool> ClaimAsync(long id, CancellationToken cancellationToken)
    {
        string self = instance.Id;
        DateTimeOffset now = time.GetUtcNow();
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        EmailDbContext db = scope.ServiceProvider.GetRequiredService<EmailDbContext>();
        int claimed = await db.Deliveries
            .Where(row => row.Id == id && row.Status == EmailDeliveryStatus.Queued && row.Owner == self)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.HeartbeatAt, now), cancellationToken)
            .ConfigureAwait(false);
        return claimed > 0;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Count} queued emails were left behind by a server that stopped and are marked failed.")]
    private static partial void LogRecovered(ILogger logger, int count);
}

/// <summary>Reads the queue, renders each email and sends it over SMTP with retries. Several emails are sent at once; one slow server never blocks the others for long.</summary>
internal sealed partial class EmailDeliveryWorker(
    QueuedAdminEmailSender sender,
    IEmailTransport transport,
    EmailRecovery recovery,
    EmailInstance instance,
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
        Task sweeping = SweepAsync(stoppingToken);
        Task beating = RepeatAsync(EmailRecovery.HeartbeatInterval, recovery.HeartbeatAsync, LogHeartbeatFailed, stoppingToken);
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
            // Stopping: what is not sent stays queued. Its heartbeat ends here, so a sweep marks it failed two minutes from now.
        }

        await Task.WhenAll([.. inFlight, sweeping, beating]).ConfigureAwait(false);
    }

    /// <summary>One sweep at startup, then one every minute.</summary>
    private async Task SweepAsync(CancellationToken stoppingToken)
    {
        await RecoverWithRetryAsync(stoppingToken).ConfigureAwait(false);
        await RepeatAsync(EmailRecovery.SweepInterval, recovery.RecoverAsync, LogRecoveryFailed, stoppingToken).ConfigureAwait(false);
    }

    /// <summary>Runs <paramref name="work"/> every <paramref name="interval"/> until the host stops; a failure is logged and the next turn tries again.</summary>
    private async Task RepeatAsync(TimeSpan interval, Func<CancellationToken, Task<int>> work, Action<ILogger, Exception> failed, CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(interval, time, stoppingToken).ConfigureAwait(false);
                await work(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                failed(logger, exception);
            }
        }
    }

    /// <summary>
    /// The database may not be migrated yet when the host starts workers (migrations run in a later startup step);
    /// the email module also sweeps right after migrating, this covers hosts whose migrations were applied beforehand.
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
                if (!await recovery.ClaimAsync(email.DeliveryId, stoppingToken).ConfigureAwait(false))
                {
                    LogNotClaimed(logger, email.Template.Key, email.DeliveryId);
                    return;
                }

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
            IQueryable<EmailDeliveryRow> row = db.Deliveries.Where(r => r.Id == id);
            if (status != EmailDeliveryStatus.Sent)
            {
                // A row a sweep failed stays failed. Only a message that really left may still be recorded as sent.
                string self = instance.Id;
                row = row.Where(r => r.Status == EmailDeliveryStatus.Queued && r.Owner == self);
            }

            await row.ExecuteUpdateAsync(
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "The '{Template}' email (delivery {DeliveryId}) was not sent: it is no longer queued by this server.")]
    private static partial void LogNotClaimed(ILogger logger, string template, long deliveryId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not mark queued emails left behind by a stopped server as failed.")]
    private static partial void LogRecoveryFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not update the heartbeat of this server's queued emails.")]
    private static partial void LogHeartbeatFailed(ILogger logger, Exception exception);
}
