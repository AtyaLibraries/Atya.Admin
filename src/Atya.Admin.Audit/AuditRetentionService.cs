using Atya.Admin.Modules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Atya.Admin.Audit;

/// <summary>Deletes audit entries older than the <c>audit.retention.days</c> setting, shortly after startup and then once a day.</summary>
internal sealed partial class AuditRetentionService(
    IServiceScopeFactory scopeFactory,
    IAdminSettings settings,
    TimeProvider time,
    ILogger<AuditRetentionService> logger) : BackgroundService
{
    internal static readonly TimeSpan FirstDelay = TimeSpan.FromSeconds(30);
    internal static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    /// <summary>Deletes the entries older than the retention setting, measured from the current time of the <see cref="TimeProvider"/>.</summary>
    /// <param name="cancellationToken">Cancels the delete.</param>
    /// <returns>How many entries were deleted.</returns>
    internal async Task<int> PurgeAsync(CancellationToken cancellationToken)
    {
        long days = await settings.GetAsync<long>(AuditModule.RetentionDaysSetting, cancellationToken).ConfigureAwait(false);
        DateTimeOffset cutoff = time.GetUtcNow().AddDays(-days);

        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        AuditDbContext db = scope.ServiceProvider.GetRequiredService<AuditDbContext>();
        return await db.Entries.Where(e => e.OccurredAt < cutoff).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        TimeSpan delay = FirstDelay;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(delay, time, stoppingToken).ConfigureAwait(false);
                int deleted = await PurgeAsync(stoppingToken).ConfigureAwait(false);
                if (deleted > 0)
                {
                    LogPurged(logger, deleted);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogPurgeFailed(logger, exception);
            }

            delay = Interval;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Audit retention deleted {Count} old entries.")]
    private static partial void LogPurged(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Audit retention could not delete old entries. It will try again tomorrow.")]
    private static partial void LogPurgeFailed(ILogger logger, Exception exception);
}
