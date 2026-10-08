using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Rendivo.Infrastructure.Outbox;

/// <summary>
/// Sends outbox messages in the background: those whose first send failed, and those a request saved but didn't
/// send, for example because it stopped (NTF-003). Every API instance runs one, and they take different messages
/// (CON-008). It also deletes messages processed more than <see cref="Retention"/> ago.
/// </summary>
internal sealed partial class OutboxProcessor(
    IServiceScopeFactory scopeFactory,
    IOptions<OutboxOptions> options,
    TimeProvider timeProvider,
    ILogger<OutboxProcessor> logger) : BackgroundService
{
    public const int BatchSize = 20;

    public static readonly TimeSpan Retention = TimeSpan.FromDays(7);

    private static readonly TimeSpan CleanupInterval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var nextCleanupUtc = DateTime.MinValue;
        var failing = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            var taken = 0;
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var sender = scope.ServiceProvider.GetRequiredService<OutboxSender>();
                taken = await sender.SendDueAsync(BatchSize, stoppingToken);

                var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
                if (nowUtc >= nextCleanupUtc)
                {
                    await sender.DeleteProcessedAsync(nowUtc - Retention, stoppingToken);
                    nextCleanupUtc = nowUtc + CleanupInterval;
                }

                if (failing)
                {
                    failing = false;
                    LogRecovered();
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                // For example, the database is unreachable or not migrated yet. Logged once until it works again.
                if (!failing)
                {
                    failing = true;
                    LogFailing(exception);
                }
            }

            // After a full batch, more may be due.
            if (taken < BatchSize)
            {
                try
                {
                    await Task.Delay(options.Value.PollInterval, timeProvider, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The outbox can't be read; trying again until it can")]
    private partial void LogFailing(Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "The outbox can be read again")]
    private partial void LogRecovered();
}
