using RideShare.Domain.Common;
using RideShare.Domain.Enums;
using RideShare.Domain.Identity;

namespace RideShare.Domain.Entities;

public class UserDevice : DomainEntity
{
    public Guid UserId { get; set; }
    public User? User { get; set; }

    public Guid? SessionFamilyId { get; set; }
    public EDevicePlatform Platform { get; set; }
    public string PushToken { get; set; } = default!;
    public string? DeviceName { get; set; }
    public string? Locale { get; set; }
    public DateTime LastSeenAt { get; set; }
}