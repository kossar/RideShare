using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RideShare.Application.Services;

namespace RideShare.Infrastructure.Services;

/// <summary>
/// Periodically transitions overdue accepted rides to completed and enqueues post-ride review reminders.
/// </summary>
public sealed class RideCompletionBackgroundService : BackgroundService
{
    private static readonly TimeSpan MinPollingInterval = TimeSpan.FromMilliseconds(50);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IOptions<RideCompletionOptions> _options;
    private readonly ILogger<RideCompletionBackgroundService> _logger;

    public RideCompletionBackgroundService(
        IServiceScopeFactory scopeFactory,
        IOptions<RideCompletionOptions> options,
        ILogger<RideCompletionBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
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
        try
        {
            var opts = _options.Value;
            using var scope = _scopeFactory.CreateScope();
            var completionService = scope.ServiceProvider.GetRequiredService<IRideCompletionService>();
            return await completionService.CompleteDueRidesAsync(
                opts.GracePeriod,
                opts.BatchSize,
                cancellationToken: cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Ride completion background sweep failed.");
            return 0;
        }
    }
}