using RideShare.Domain.Common;
using RideShare.Domain.Enums;
using RideShare.Domain.Identity;

namespace RideShare.Domain.Entities;

public class UserNotificationPreference : DomainEntity
{
    public Guid UserId { get; set; }
    public User? User { get; set; }

    public ENotificationType NotificationType { get; set; }
    public bool EmailEnabled { get; set; } = true;
    public bool PushEnabled { get; set; } = true;
    public bool InAppEnabled { get; set; } = true;
}