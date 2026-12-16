using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RideShare.Application.Interfaces;

namespace RideShare.Infrastructure.Services;

public interface IPushNotificationTransport
{
    Task SendAsync(PushNotificationMessage message, CancellationToken cancellationToken = default);
}

public sealed class QueuedPushNotificationSender : IPushNotificationSender
{
    private const int DefaultMaxQueueCapacity = 4096;

    private readonly Channel<PushNotificationMessage> _channel;
    private readonly ILogger<QueuedPushNotificationSender> _logger;
    private readonly int _capacity;
    private int _completed;

    public QueuedPushNotificationSender(
        ILogger<QueuedPushNotificationSender> logger,
        IOptions<PushNotificationsOptions>? options = null)
    {
        ArgumentNullException.ThrowIfNull(logger);

        _logger = logger;
        var configuredCapacity = options?.Value.MaxQueueCapacity ?? 0;
        _capacity = configuredCapacity > 0 ? configuredCapacity : DefaultMaxQueueCapacity;
        _channel = Channel.CreateBounded<PushNotificationMessage>(new BoundedChannelOptions(_capacity)
        {
            SingleReader = false,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.DropWrite
        });
    }

    internal ChannelReader<PushNotificationMessage> Reader => _channel.Reader;

    internal void Complete()
    {
        Interlocked.Exchange(ref _completed, 1);
        _channel.Writer.TryComplete();
    }

    public Task SendAsync(PushNotificationMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();

        if (!_channel.Writer.TryWrite(message))
        {
            if (Volatile.Read(ref _completed) != 0)
            {
                _logger.LogWarning(
                    "Outbound push notification queue is shutting down; dropping notification of type {NotificationType} for user {UserId}.",
                    message.NotificationType,
                    message.UserId);
            }
            else
            {
                _logger.LogWarning(
                    "Outbound push notification queue is full (capacity {Capacity}); dropping notification of type {NotificationType} for user {UserId}.",
                    _capacity,
                    message.NotificationType,
                    message.UserId);
            }
        }

        return Task.CompletedTask;
    }
}

public sealed class PushNotificationBackgroundService : BackgroundService
{
    private const int DefaultMaxConcurrency = 8;
    private static readonly TimeSpan DefaultShutdownDrainTimeout = TimeSpan.FromSeconds(15);

    private readonly QueuedPushNotificationSender _queue;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<PushNotificationBackgroundService> _logger;
    private readonly PushNotificationsOptions _options;
    private readonly CancellationTokenSource _drainAbortCts = new();
    private int _disposed;

    public PushNotificationBackgroundService(
        QueuedPushNotificationSender queue,
        IServiceScopeFactory scopeFactory,
        ILogger<PushNotificationBackgroundService> logger,
        IOptions<PushNotificationsOptions>? options = null)
    {
        ArgumentNullException.ThrowIfNull(queue);
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(logger);

        _queue = queue;
        _scopeFactory = scopeFactory;
        _logger = logger;
        _options = options?.Value ?? new PushNotificationsOptions();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var executionCts = CancellationTokenSource.CreateLinkedTokenSource(
            stoppingToken,
            _drainAbortCts.Token);
        var executionToken = executionCts.Token;

        var maxConcurrency = _options.MaxConcurrency > 0
            ? _options.MaxConcurrency
            : DefaultMaxConcurrency;
        var workers = new Task[maxConcurrency];
        for (var i = 0; i < maxConcurrency; i++)
        {
            workers[i] = ProcessWorkerAsync(executionToken);
        }

        try
        {
            await Task.WhenAll(workers);
        }
        catch (OperationCanceledException) when (executionToken.IsCancellationRequested)
        {
            // Expected when the shutdown drain timeout expires or host forces cancellation.
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        _queue.Complete();

        if (Volatile.Read(ref _disposed) != 0)
        {
            await base.StopAsync(cancellationToken);
            return;
        }

        if (ExecuteTask is { IsCompleted: false } executeTask)
        {
            var drainTimeout = _options.ShutdownDrainTimeout > TimeSpan.Zero
                ? _options.ShutdownDrainTimeout
                : DefaultShutdownDrainTimeout;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(drainTimeout);

            try
            {
                await executeTask.WaitAsync(timeoutCts.Token);
            }
            catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested)
            {
                _logger.LogWarning(
                    "Timed out after {TimeoutSeconds}s while draining outbound push notification queue on shutdown.",
                    drainTimeout.TotalSeconds);
                _drainAbortCts.Cancel();
            }
        }

        await base.StopAsync(cancellationToken);
    }

    public override void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        base.Dispose();
        if (ExecuteTask is null or { IsCompleted: true })
        {
            _drainAbortCts.Dispose();
        }
    }

    private async Task ProcessWorkerAsync(CancellationToken executionToken)
    {
        await foreach (var message in _queue.Reader.ReadAllAsync(executionToken))
        {
            await DispatchSafelyAsync(message, executionToken);
        }
    }

    private async Task DispatchSafelyAsync(PushNotificationMessage message, CancellationToken executionToken)
    {
        executionToken.ThrowIfCancellationRequested();

        try
        {
            using var scope = _scopeFactory.CreateScope();
            var transport = scope.ServiceProvider.GetRequiredService<IPushNotificationTransport>();
            await transport.SendAsync(message, executionToken);
        }
        catch (OperationCanceledException) when (executionToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Background push notification dispatch failed for user {UserId} on platform {Platform} (Type={NotificationType}).",
                message.UserId,
                message.Platform,
                message.NotificationType);
        }
    }
}