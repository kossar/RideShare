namespace RideShare.Application.DTOs.Identity;

public class Register
{
    public string Email { get; set; } = default!;
    public string Password { get; set; } = default!;
    public string PasswordConfirmation { get; set; } = default!;
    public string FirstName { get; set; } = default!;
    public string LastName { get; set; } = default!;
    public string? PhoneNumber { get; set; }
    public string? DeviceName { get; set; }
    public string? PreferredLocale { get; set; }
}