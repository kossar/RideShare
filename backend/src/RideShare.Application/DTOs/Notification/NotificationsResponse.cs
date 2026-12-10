namespace RideShare.Application.DTOs.Notification;

public class NotificationsResponse
{
    public IReadOnlyList<NotificationModel> Items { get; set; } = Array.Empty<NotificationModel>();
    public int UnreadCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalCount { get; set; }
    public int TotalPages => PageSize <= 0 ? 0 : (int)Math.Ceiling((double)TotalCount / PageSize);
    public bool HasMore => Page < TotalPages;
}