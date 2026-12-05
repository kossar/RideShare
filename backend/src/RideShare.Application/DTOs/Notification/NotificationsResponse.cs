namespace RideShare.Application.DTOs.Notification;

public class NotificationsResponse
{
    public IReadOnlyList<NotificationModel> Items { get; set; } = Array.Empty<NotificationModel>();
    public int UnreadCount { get; set; }
}