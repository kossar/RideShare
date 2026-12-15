namespace RideShare.Application.DTOs.Identity;

public class UpdateProfileRequest
{
    public string FirstName { get; set; } = default!;
    public string LastName { get; set; } = default!;
    public string Email { get; set; } = default!;
    public string? PhoneNumber { get; set; }
    public string? PreferredLocale { get; set; }
    public string? DeviceName { get; set; }
}