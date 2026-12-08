namespace RideShare.Application.DTOs.Identity;

public class Register
{
    public string Email { get; set; } = default!;
    public string Password { get; set; } = default!;
    public string PasswordConfirmation { get; set; } = default!;
    public string Firstname { get; set; } = default!;
    public string Lastname { get; set; } = default!;
    public string? PhoneNumber { get; set; }
    public string? DeviceName { get; set; }
}