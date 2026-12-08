namespace RideShare.Application.DTOs.Notification;

public class NotificationPreferenceModel
{
    public string Type { get; set; } = default!;
    public bool EmailEnabled { get; set; }
    public bool PushEnabled { get; set; }
    public bool InAppEnabled { get; set; }
}