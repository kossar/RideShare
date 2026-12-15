using Microsoft.AspNetCore.Identity;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;

namespace RideShare.Domain.Identity;

public class User : IdentityUser<Guid>
{
    public string FirstName { get; set; } = default!;
    public string LastName { get; set; } = default!;
    public string? PreferredLocale { get; set; }
    public string? AvatarUrl { get; set; }
    public string? Bio { get; private set; }
    public EChattiness? Chattiness { get; private set; }
    public EMusicPreference? MusicPreference { get; private set; }
    public string? SpokenLanguages { get; private set; }
    public string? DepartureReminderMinutes { get; set; }
    public DateTime? NoShowCooldownUntilUtc { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ModifiedAt { get; set; }
    public DateTime? DeletedAt { get; set; }

    public string FullName => $"{FirstName} {LastName}";

    public void UpdateTravelerProfile(
        string? bio,
        EChattiness? chattiness,
        EMusicPreference? musicPreference,
        IEnumerable<string>? spokenLanguages)
    {
        var sanitizedBio = TravelerProfileRules.SanitizeBio(bio);
        if (sanitizedBio != null && sanitizedBio.Length > TravelerProfileRules.MaxBioLength)
        {
            throw new ArgumentException(
                $"Bio cannot exceed {TravelerProfileRules.MaxBioLength} characters.",
                nameof(bio));
        }

        if (chattiness.HasValue && !Enum.IsDefined(chattiness.Value))
        {
            throw new ArgumentOutOfRangeException(nameof(chattiness), chattiness, "Unsupported chattiness preference.");
        }

        if (musicPreference.HasValue && !Enum.IsDefined(musicPreference.Value))
        {
            throw new ArgumentOutOfRangeException(nameof(musicPreference), musicPreference, "Unsupported music preference.");
        }

        var serializedLanguages = TravelerProfileRules.SerializeSpokenLanguages(spokenLanguages);

        Bio = sanitizedBio;
        Chattiness = chattiness;
        MusicPreference = musicPreference;
        SpokenLanguages = serializedLanguages;
    }

    public void ClearTravelerProfile()
    {
        Bio = null;
        Chattiness = null;
        MusicPreference = null;
        SpokenLanguages = null;
    }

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