namespace RideShare.Application.DTOs.Device;

public class RegisterDeviceRequest
{
    public string Platform { get; set; } = default!;
    public string PushToken { get; set; } = default!;
    public string? DeviceName { get; set; }
}