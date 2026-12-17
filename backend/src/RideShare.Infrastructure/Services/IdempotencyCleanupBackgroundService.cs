using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RideShare.Application.Interfaces;

namespace RideShare.Infrastructure.Services;

/// <summary>
/// Periodically purges expired idempotency records in bounded batches.
/// </summary>
public sealed class IdempotencyCleanupBackgroundService : BackgroundService
{
    private static readonly TimeSpan MinPollingInterval = TimeSpan.FromMilliseconds(50);
    private const int DefaultBatchSize = 500;
    private const int MaxBatchSize = 5000;
    public const int MaxBatchesPerSweep = 100;

    private readonly IIdempotencyStore _idempotencyStore;
    private readonly IOptions<IdempotencyCleanupOptions> _options;
    private readonly ILogger<IdempotencyCleanupBackgroundService> _logger;

    public IdempotencyCleanupBackgroundService(
        IIdempotencyStore idempotencyStore,
        IOptions<IdempotencyCleanupOptions> options,
        ILogger<IdempotencyCleanupBackgroundService> logger)
    {
        _idempotencyStore = idempotencyStore;
        _options = options;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();

        var opts = _options.Value;
        var interval = opts.PollingInterval < MinPollingInterval
            ? MinPollingInterval
            : opts.PollingInterval;

        using var timer = new PeriodicTimer(interval);

        try
        {
            do
            {
                await RunSweepOnceAsync(stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Expected during graceful host shutdown.
        }
    }

    public async Task<int> RunSweepOnceAsync(CancellationToken cancellationToken = default)
    {
        var totalDeleted = 0;

        try
        {
            var opts = _options.Value;
            var effectiveBatchSize = opts.BatchSize <= 0
                ? DefaultBatchSize
                : Math.Min(opts.BatchSize, MaxBatchSize);

            for (var batchIndex = 0; batchIndex < MaxBatchesPerSweep; batchIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var deleted = await _idempotencyStore.PurgeExpiredAsync(effectiveBatchSize, cancellationToken);
                if (deleted <= 0)
                {
                    break;
                }

                totalDeleted += deleted;

                if (deleted < effectiveBatchSize)
                {
                    break;
                }
            }

            if (totalDeleted > 0)
            {
                _logger.LogInformation("Purged {DeletedCount} expired idempotency record(s).", totalDeleted);
            }

            return totalDeleted;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Idempotency cleanup background sweep failed after purging {DeletedCount} expired record(s).",
                totalDeleted);
            return totalDeleted;
        }
    }
}