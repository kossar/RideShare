using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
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

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!_channel.Writer.TryWrite(message))
        {
            _logger.LogWarning(
                "Outbound email queue is full (capacity {Capacity}); dropping email with subject {Subject}.",
                MaxQueueCapacity,
                message.Subject);
        }

        return Task.CompletedTask;
    }
}

public sealed class EmailBackgroundService : BackgroundService
{
    private readonly QueuedEmailSender _queue;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<EmailBackgroundService> _logger;

    public EmailBackgroundService(
        QueuedEmailSender queue,
        IServiceScopeFactory scopeFactory,
        ILogger<EmailBackgroundService> logger)
    {
        _queue = queue;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var message in _queue.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    var transport = scope.ServiceProvider.GetRequiredService<IEmailTransport>();
                    await transport.SendAsync(message, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(
                        ex,
                        "Background email delivery failed for subject {Subject}.",
                        message.Subject);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Expected during graceful host shutdown.
        }
    }
}