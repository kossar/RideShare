namespace RideShare.Application.DTOs.Identity;

public class RefreshTokenRequest
{
    public string RefreshToken { get; set; } = default!;
    public string? DeviceName { get; set; }
}