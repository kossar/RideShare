using RideShare.Application.Interfaces;

namespace RideShare.Application.Services;

public sealed class NullPushNotificationSender : IPushNotificationSender
{
    public static readonly NullPushNotificationSender Instance = new();

    public Task SendAsync(PushNotificationMessage message, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}