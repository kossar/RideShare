using Microsoft.Extensions.Logging;
using RideShare.Application.Interfaces;

namespace RideShare.Infrastructure.Services;

public class LoggingPushNotificationSender : IPushNotificationSender, IPushNotificationTransport
{
    private readonly ILogger<LoggingPushNotificationSender> _logger;

    public LoggingPushNotificationSender(ILogger<LoggingPushNotificationSender> logger)
    {
        _logger = logger;
    }

    public Task SendAsync(PushNotificationMessage message, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation(
            "Push notification dispatched (no-op/log sender): UserId={UserId}, Platform={Platform}, Type={NotificationType}, Title={Title}",
            message.UserId,
            message.Platform,
            message.NotificationType,
            message.Title);
        return Task.CompletedTask;
    }
}