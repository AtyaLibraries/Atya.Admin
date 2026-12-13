using Atya.Admin.Modules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Atya.Admin.Email;

/// <summary>
/// Deletes delivery rows older than the <c>email.log.retention-days</c> setting, and expired template previews, shortly after startup and then once a day.
/// </summary>
internal sealed partial class EmailRetentionService(
    IServiceScopeFactory scopeFactory,
    IAdminSettings settings,
    TimeProvider time,
    ILogger<EmailRetentionService> logger) : BackgroundService
{
    internal static readonly TimeSpan FirstDelay = TimeSpan.FromSeconds(30);
    internal static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    /// <summary>Deletes expired previews and the delivery rows older than the retention setting, measured from the current time of the <see cref="TimeProvider"/>.</summary>
    /// <param name="cancellationToken">Cancels the delete.</param>
    /// <returns>How many delivery rows were deleted.</returns>
    internal async Task<int> PurgeAsync(CancellationToken cancellationToken)
    {
        long days = await settings.GetAsync<long>(EmailModule.RetentionDaysSetting, cancellationToken).ConfigureAwait(false);
        DateTimeOffset now = time.GetUtcNow();
        DateTimeOffset cutoff = now.AddDays(-days);

        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        EmailDbContext db = scope.ServiceProvider.GetRequiredService<EmailDbContext>();
        await db.Previews.Where(preview => preview.ExpiresAt <= now).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        return await db.Deliveries.Where(row => row.CreatedAt < cutoff).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Email retention deleted {Count} old delivery rows.")]
    private static partial void LogPurged(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Email retention could not delete old delivery rows. It will try again tomorrow.")]
    private static partial void LogPurgeFailed(ILogger logger, Exception exception);
}
