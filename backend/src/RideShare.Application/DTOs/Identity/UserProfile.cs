namespace RideShare.Application.DTOs.Identity;

public class UserProfile
{
    public string FirstName { get; set; } = default!;
    public string LastName { get; set; } = default!;
    public string Email { get; set; } = default!;
    public string? PhoneNumber { get; set; }
    public string? PreferredLocale { get; set; }
    public DateTime CreatedAt { get; set; }
    public bool EmailConfirmed { get; set; }
    public double? AverageRating { get; set; }
    public int ReviewCount { get; set; }
    public int UpcomingMatchCount { get; set; }
    public JwtResponse? JwtResponse { get; set; }
}