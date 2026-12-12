using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RideShare.Application.Interfaces;

namespace RideShare.Infrastructure.Services;

public interface IEmailTransport
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default);
}

public sealed class QueuedEmailSender : IEmailSender
{
    private const int MaxQueueCapacity = 500;
    private readonly Channel<EmailMessage> _channel;
    private readonly ILogger<QueuedEmailSender> _logger;
    private int _completed;

    public QueuedEmailSender(ILogger<QueuedEmailSender> logger)
    {
        _logger = logger;
        _channel = Channel.CreateBounded<EmailMessage>(new BoundedChannelOptions(MaxQueueCapacity)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.DropWrite
        });
    }

    internal ChannelReader<EmailMessage> Reader => _channel.Reader;

    internal void Complete()
    {
        Interlocked.Exchange(ref _completed, 1);
        _channel.Writer.TryComplete();
    }

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!_channel.Writer.TryWrite(message))
        {
            if (Volatile.Read(ref _completed) != 0)
            {
                _logger.LogWarning(
                    "Outbound email queue is shutting down; dropping email with subject {Subject}.",
                    message.Subject);
            }
            else
            {
                _logger.LogWarning(
                    "Outbound email queue is full (capacity {Capacity}); dropping email with subject {Subject}.",
                    MaxQueueCapacity,
                    message.Subject);
            }
        }

        return Task.CompletedTask;
    }
}

public sealed class EmailBackgroundService : BackgroundService
{
    private static readonly TimeSpan DefaultShutdownDrainTimeout = TimeSpan.FromSeconds(15);

    private readonly QueuedEmailSender _queue;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<EmailBackgroundService> _logger;
    private readonly EmailOptions _options;
    private readonly Func<TimeSpan, CancellationToken, Task> _delayAsync;
    private readonly CancellationTokenSource _shutdownCts = new();
    private readonly CancellationTokenSource _drainAbortCts = new();
    private int _disposed;

    [ActivatorUtilitiesConstructor]
    public EmailBackgroundService(
        QueuedEmailSender queue,
        IServiceScopeFactory scopeFactory,
        ILogger<EmailBackgroundService> logger,
        IOptions<EmailOptions>? options = null)
        : this(queue, scopeFactory, logger, options, delayAsync: null)
    {
    }

    internal EmailBackgroundService(
        QueuedEmailSender queue,
        IServiceScopeFactory scopeFactory,
        ILogger<EmailBackgroundService> logger,
        IOptions<EmailOptions>? options,
        Func<TimeSpan, CancellationToken, Task>? delayAsync)
    {
        _queue = queue;
        _scopeFactory = scopeFactory;
        _logger = logger;
        _options = options?.Value ?? new EmailOptions();
        _delayAsync = delayAsync ?? ((delay, ct) => Task.Delay(delay, ct));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var executionCts = CancellationTokenSource.CreateLinkedTokenSource(
            stoppingToken,
            _drainAbortCts.Token);
        var executionToken = executionCts.Token;

        try
        {
            await foreach (var message in _queue.Reader.ReadAllAsync(executionToken))
            {
                await SendWithRetryAsync(message, executionToken);
            }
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
                    "Timed out after {TimeoutSeconds}s while draining outbound email queue on shutdown.",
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

    private async Task SendWithRetryAsync(EmailMessage message, CancellationToken executionToken)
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

            try
            {
                using var scope = _scopeFactory.CreateScope();
                var transport = scope.ServiceProvider.GetRequiredService<IEmailTransport>();
                await transport.SendAsync(message, executionToken);
                return;
            }
            catch (OperationCanceledException) when (executionToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                if (!IsTransientFailure(ex))
                {
                    _logger.LogWarning(
                        ex,
                        "Permanent email delivery failure for subject {Subject}; dropping message without retrying.",
                        message.Subject);
                    return;
                }

                if (_shutdownCts.IsCancellationRequested)
                {
                    _logger.LogWarning(
                        ex,
                        "Background email delivery failed during shutdown for subject {Subject}; skipping further retries.",
                        message.Subject);
                    return;
                }

                if (attempt >= maxAttempts)
                {
                    _logger.LogWarning(
                        ex,
                        "Background email delivery failed for subject {Subject} after {Attempts} attempts; dropping message.",
                        message.Subject,
                        attempt);
                    return;
                }

                var delay = ComputeBackoffDelay(attempt, initialDelay, maxDelay);
                _logger.LogWarning(
                    ex,
                    "Transient email delivery failure for subject {Subject} on attempt {Attempt}/{MaxAttempts}; retrying in {DelayMs}ms.",
                    message.Subject,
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
                        "Aborting retry backoff for email with subject {Subject} due to host shutdown.",
                        message.Subject);
                    return;
                }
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

    internal static bool IsTransientFailure(Exception exception)
    {
        switch (exception)
        {
            case TaskCanceledException tce when tce.InnerException is TimeoutException:
                return true;

            case OperationCanceledException:
                return false;

            case InvalidOperationException:
            case ArgumentException:
            case FormatException:
            case NotSupportedException:
            case MailKit.Security.AuthenticationException:
            case System.Security.Authentication.AuthenticationException:
                return false;

            case SmtpCommandException smtpEx:
                {
                    var code = (int)smtpEx.StatusCode;
                    if (code is >= 400 and < 500)
                    {
                        return true;
                    }

                    if (code is >= 500 and < 600)
                    {
                        return false;
                    }

                    if (smtpEx.ErrorType is CommandErrorType.TemporaryFailure
                        or CommandErrorType.InUse
                        or CommandErrorType.ServerError)
                    {
                        return true;
                    }

                    return smtpEx.InnerException is not null && IsTransientFailure(smtpEx.InnerException);
                }

            case ProtocolException protocolEx:
                return protocolEx.ErrorType is not ProtocolErrorType.ResponseTooLarge;

            case IOException:
            case SocketException:
            case TimeoutException:
                return true;

            case HttpRequestException httpEx:
                return httpEx.StatusCode is null
                    or HttpStatusCode.RequestTimeout
                    or HttpStatusCode.TooManyRequests
                    || (int)httpEx.StatusCode >= 500;

            case AggregateException aggEx:
                return aggEx.InnerExceptions.Any(IsTransientFailure);

            default:
                return exception.InnerException is not null && IsTransientFailure(exception.InnerException);
        }
    }
}