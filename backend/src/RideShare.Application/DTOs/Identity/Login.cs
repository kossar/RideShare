namespace RideShare.Application.DTOs.Identity;

public class Login
{
    public string Email { get; set; } = default!;
    public string Password { get; set; } = default!;
    public string? DeviceName { get; set; }
}