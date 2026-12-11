using RideShare.Application.Common;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.Device;

public class RegisterDeviceRequest
{
    [OpenApiStringEnum(typeof(EDevicePlatform))]
    public string Platform { get; set; } = default!;
    public string PushToken { get; set; } = default!;
    public string? DeviceName { get; set; }
    public string? Locale { get; set; }
}