namespace RideShare.Application.DTOs.Device;

public class UserDeviceModel
{
    public Guid Id { get; set; }
    public string Platform { get; set; } = default!;
    public string? DeviceName { get; set; }
    public DateTime LastSeenAt { get; set; }
    public DateTime CreatedAt { get; set; }
}