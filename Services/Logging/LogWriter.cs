using BOT_Greg_v2_API.Data;
using BOT_Greg_v2_API.Models.Entities;
using BOT_Greg_v2_API.Utils;
using Microsoft.EntityFrameworkCore;

namespace BOT_Greg_v2_API.Services.Logging;

// saves the queued logs and deletes the ones that are too old
public class LogWriter : BackgroundService
{
    private const int BatchSize = 200;
    private const int MaxAttempts = 3;

    private readonly IServiceProvider _services;
    private readonly LogQueue _queue;
    private readonly ILogger<LogWriter> _logger;

    private DateTime _nextCleanup = DateTime.MinValue;

    public LogWriter(IServiceProvider services, LogQueue queue, ILogger<LogWriter> logger)
    {
        _services = services;
        _queue = queue;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Constants.LogSaveIntervalSeconds));

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await SaveQueuedLogsAsync(stoppingToken);
                await DeleteOldLogsAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // the app stops
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);

        // the logs since the last interval, only one try as the app should not hang
        while (TryReadBatch(out var logs))
        {
            if (!await TrySaveAsync(logs))
                return;
        }
    }

    private async Task SaveQueuedLogsAsync(CancellationToken stoppingToken)
    {
        while (TryReadBatch(out var logs))
        {
            int attempt = 1;

            while (!await TrySaveAsync(logs))
            {
                // an unreachable database comes back at some point, but logs that it does not accept must not block the others forever
                if (attempt >= MaxAttempts && await IsDatabaseReachableAsync(stoppingToken))
                {
                    _logger.LogError($"Dropped {logs.Count} logs, the database does not accept them", toDatabase: false);
                    break;
                }

                attempt++;
                await Task.Delay(TimeSpan.FromSeconds(Constants.LogRetrySeconds), stoppingToken);
            }
        }
    }

    private bool TryReadBatch(out List<Log> logs)
    {
        logs = new();

        while (logs.Count < BatchSize && _queue.Reader.TryRead(out var log))
            logs.Add(log);

        return logs.Count > 0;
    }

    // can not be cancelled, the logs would be lost if the app stops while they are saved
    private async Task<bool> TrySaveAsync(List<Log> logs)
    {
        try
        {
            using var scope = _services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<BotGregDbContext>();

            db.Logs.AddRange(logs);
            await db.SaveChangesAsync();
            return true;
        }
        catch (Exception ex)
        {
            // only for the console, otherwise every failed try would add another log to save
            _logger.LogError(ex, $"Saving {logs.Count} logs failed", toDatabase: false);
            return false;
        }
    }

    private async Task<bool> IsDatabaseReachableAsync(CancellationToken cancellationToken)
    {
        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BotGregDbContext>();

        return await db.Database.CanConnectAsync(cancellationToken);
    }

    private async Task DeleteOldLogsAsync(CancellationToken cancellationToken)
    {
        if (DateTime.UtcNow < _nextCleanup)
            return;

        _nextCleanup = DateTime.UtcNow.AddDays(1);

        try
        {
            using var scope = _services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<BotGregDbContext>();

            DateTime oldestToKeep = DateTime.UtcNow.AddDays(-Constants.LogRetentionDays);
            await db.Logs.Where(x => x.CreatedAt < oldestToKeep).ExecuteDeleteAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Deleting old logs failed");
        }
    }
}
