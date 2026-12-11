using RideShare.Application.Common;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.Device;

public class UserDeviceModel
{
    public Guid Id { get; set; }

    [OpenApiStringEnum(typeof(EDevicePlatform))]
    public string Platform { get; set; } = default!;
    public string? DeviceName { get; set; }
    public string? Locale { get; set; }
    public DateTime LastSeenAt { get; set; }
    public DateTime CreatedAt { get; set; }
}