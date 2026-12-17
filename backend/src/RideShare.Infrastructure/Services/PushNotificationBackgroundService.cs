using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RideShare.Application.Interfaces;

namespace RideShare.Infrastructure.Services;

public enum PushDeliveryOutcome
{
    Succeeded,
    PermanentFailure,
    TransientFailure
}

public sealed record PushDeliveryResult(
    PushDeliveryOutcome Outcome,
    string? FailureReason = null,
    Exception? Exception = null)
{
    public static PushDeliveryResult Succeeded { get; } = new(PushDeliveryOutcome.Succeeded);

    public static PushDeliveryResult PermanentFailure(string? reason = null, Exception? exception = null) =>
        new(PushDeliveryOutcome.PermanentFailure, reason, exception);

    public static PushDeliveryResult TransientFailure(string? reason = null, Exception? exception = null) =>
        new(PushDeliveryOutcome.TransientFailure, reason, exception);
}

public interface IPushNotificationTransport
{
    Task SendAsync(PushNotificationMessage message, CancellationToken cancellationToken = default);

    async Task<PushDeliveryResult> SendWithResultAsync(
        PushNotificationMessage message,
        CancellationToken cancellationToken = default)
    {
        await SendAsync(message, cancellationToken);
        return PushDeliveryResult.Succeeded;
    }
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
    private readonly Func<TimeSpan, CancellationToken, Task> _delayAsync;
    private readonly CancellationTokenSource _shutdownCts = new();
    private readonly CancellationTokenSource _drainAbortCts = new();
    private int _disposed;

    [ActivatorUtilitiesConstructor]
    public PushNotificationBackgroundService(
        QueuedPushNotificationSender queue,
        IServiceScopeFactory scopeFactory,
        ILogger<PushNotificationBackgroundService> logger,
        IOptions<PushNotificationsOptions>? options = null)
        : this(queue, scopeFactory, logger, options, delayAsync: null)
    {
    }

    internal PushNotificationBackgroundService(
        QueuedPushNotificationSender queue,
        IServiceScopeFactory scopeFactory,
        ILogger<PushNotificationBackgroundService> logger,
        IOptions<PushNotificationsOptions>? options,
        Func<TimeSpan, CancellationToken, Task>? delayAsync)
    {
        ArgumentNullException.ThrowIfNull(queue);
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(logger);

        _queue = queue;
        _scopeFactory = scopeFactory;
        _logger = logger;
        _options = options?.Value ?? new PushNotificationsOptions();
        _delayAsync = delayAsync ?? ((delay, ct) => Task.Delay(delay, ct));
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

        _shutdownCts.Cancel();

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
            _shutdownCts.Dispose();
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
        var maxRetries = _shutdownCts.IsCancellationRequested
            ? 0
            : Math.Max(0, _options.MaxRetryAttempts);
        var maxAttempts = 1 + maxRetries;
        var initialDelay = _options.InitialRetryDelay < TimeSpan.Zero
            ? TimeSpan.Zero
            : _options.InitialRetryDelay;
        var maxDelay = _options.MaxRetryDelay < initialDelay
            ? initialDelay
            : _options.MaxRetryDelay;

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            executionToken.ThrowIfCancellationRequested();

            PushDeliveryResult result;
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var transport = scope.ServiceProvider.GetRequiredService<IPushNotificationTransport>();
                result = await transport.SendWithResultAsync(message, executionToken);
            }
            catch (OperationCanceledException) when (executionToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                result = IsTransientFailure(ex)
                    ? PushDeliveryResult.TransientFailure(ex.Message, ex)
                    : PushDeliveryResult.PermanentFailure(ex.Message, ex);
            }

            if (result.Outcome == PushDeliveryOutcome.Succeeded)
            {
                return;
            }

            if (result.Outcome == PushDeliveryOutcome.PermanentFailure)
            {
                _logger.LogWarning(
                    result.Exception,
                    "Permanent push notification delivery failure for user {UserId} on platform {Platform} (Type={NotificationType}); dropping message without retrying. Reason={Reason}",
                    message.UserId,
                    message.Platform,
                    message.NotificationType,
                    result.FailureReason);
                return;
            }

            if (_shutdownCts.IsCancellationRequested)
            {
                _logger.LogWarning(
                    result.Exception,
                    "Background push notification delivery failed during shutdown for user {UserId} on platform {Platform} (Type={NotificationType}); skipping further retries.",
                    message.UserId,
                    message.Platform,
                    message.NotificationType);
                return;
            }

            if (attempt >= maxAttempts)
            {
                _logger.LogWarning(
                    result.Exception,
                    "Background push notification delivery failed for user {UserId} on platform {Platform} (Type={NotificationType}) after {Attempts} attempts; dropping message.",
                    message.UserId,
                    message.Platform,
                    message.NotificationType,
                    attempt);
                return;
            }

            var delay = ComputeBackoffDelay(attempt, initialDelay, maxDelay);
            _logger.LogWarning(
                result.Exception,
                "Transient push notification delivery failure for user {UserId} on platform {Platform} (Type={NotificationType}) on attempt {Attempt}/{MaxAttempts}; retrying in {DelayMs}ms.",
                message.UserId,
                message.Platform,
                message.NotificationType,
                attempt,
                maxAttempts,
                delay.TotalMilliseconds);

            using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(
                executionToken,
                _shutdownCts.Token);
            try
            {
                await _delayAsync(delay, delayCts.Token);
            }
            catch (OperationCanceledException) when (executionToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException) when (_shutdownCts.IsCancellationRequested)
            {
                _logger.LogWarning(
                    "Aborting retry backoff for push notification for user {UserId} on platform {Platform} (Type={NotificationType}) due to host shutdown.",
                    message.UserId,
                    message.Platform,
                    message.NotificationType);
                return;
            }
        }
    }

    internal static TimeSpan ComputeBackoffDelay(int retryAttempt, TimeSpan initialDelay, TimeSpan maxDelay)
    {
        if (initialDelay <= TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }

        var effectiveMax = maxDelay < initialDelay ? initialDelay : maxDelay;
        var exponent = Math.Min(Math.Max(retryAttempt - 1, 0), 30);
        var multiplier = 1L << exponent;
        var candidateTicks = initialDelay.Ticks > effectiveMax.Ticks / multiplier
            ? effectiveMax.Ticks
            : initialDelay.Ticks * multiplier;

        return TimeSpan.FromTicks(Math.Min(candidateTicks, effectiveMax.Ticks));
    }

    internal static bool IsTransientHttpStatusCode(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests
        || (int)statusCode >= 500;

    internal static bool IsTransientFailure(Exception exception)
    {
        switch (exception)
        {
            case TaskCanceledException tce when tce.InnerException is TimeoutException:
                return true;

            case OperationCanceledException:
                return false;

            case FcmTokenAcquisitionException tokenEx:
                return tokenEx.IsTransient;

            case InvalidOperationException:
            case ArgumentException:
            case FormatException:
            case NotSupportedException:
            case System.Security.Authentication.AuthenticationException:
                return false;

            case IOException:
            case SocketException:
            case TimeoutException:
                return true;

            case HttpRequestException httpEx:
                return httpEx.StatusCode is null
                    || IsTransientHttpStatusCode(httpEx.StatusCode.Value);

            case AggregateException aggEx:
                return aggEx.InnerExceptions.Any(IsTransientFailure);

            default:
                return exception.InnerException is not null && IsTransientFailure(exception.InnerException);
        }
    }
}