using Microsoft.AspNetCore.Identity;
using RideShare.Domain.Entities;

namespace RideShare.Domain.Identity;

public class User : IdentityUser<Guid>
{
    public string FirstName { get; set; } = default!;
    public string LastName { get; set; } = default!;
    public string? PreferredLocale { get; set; }
    public string? AvatarUrl { get; set; }
    public string? DepartureReminderMinutes { get; set; }
    public DateTime? NoShowCooldownUntilUtc { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ModifiedAt { get; set; }
    public DateTime? DeletedAt { get; set; }

    public string FullName => $"{FirstName} {LastName}";

    public ICollection<UserRole>? UserRoles { get; set; }
    public ICollection<TransportNeed>? TransportNeeds { get; set; }
    public ICollection<TransportOffer>? TransportOffers { get; set; }
    public ICollection<Transport>? Transports { get; set; }
    public ICollection<Vehicle>? Vehicles { get; set; }
    public ICollection<Location>? Locations { get; set; }
    public ICollection<QuestionAnswer>? QuestionAnswers { get; set; }
    public ICollection<Review>? ReviewsReceived { get; set; }
    public ICollection<SavedAlert>? SavedAlerts { get; set; }
    public ICollection<RefreshToken>? RefreshTokens { get; set; }
    public ICollection<UserNotificationPreference>? NotificationPreferences { get; set; }
    public ICollection<UserDevice>? Devices { get; set; }
}