using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Atya.Admin.Identity;

/// <summary>Deletes session records that were revoked or expired more than <c>Admin:Security:SessionRetentionDays</c> ago, once an hour.</summary>
internal sealed partial class AdminSessionRetentionService(
    IServiceScopeFactory scopeFactory,
    TimeProvider time,
    ILogger<AdminSessionRetentionService> logger) : BackgroundService
{
    internal static readonly TimeSpan FirstDelay = TimeSpan.FromMinutes(1);
    internal static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        TimeSpan delay = FirstDelay;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(delay, time, stoppingToken).ConfigureAwait(false);
                await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
                int deleted = await scope.ServiceProvider.GetRequiredService<AdminSessionStore>().CleanupAsync(stoppingToken).ConfigureAwait(false);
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Session retention deleted {Count} old session records.")]
    private static partial void LogPurged(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Session retention could not delete old records. It will try again in an hour.")]
    private static partial void LogPurgeFailed(ILogger logger, Exception exception);
}
