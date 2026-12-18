using System.ComponentModel.DataAnnotations;
using RideShare.Application.Common;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.Identity;

public class UserProfile
{
    public Guid Id { get; set; }
    public string FirstName { get; set; } = default!;
    public string LastName { get; set; } = default!;
    public string Email { get; set; } = default!;
    public string? PhoneNumber { get; set; }
    public string? PreferredLocale { get; set; }

    [DataType(DataType.Url)]
    public string? AvatarUrl { get; set; }
    public string? Bio { get; set; }

    [OpenApiStringEnum(typeof(EChattiness))]
    public string? Chattiness { get; set; }

    [OpenApiStringEnum(typeof(EMusicPreference))]
    public string? MusicPreference { get; set; }

    public IReadOnlyList<string>? SpokenLanguages { get; set; } = Array.Empty<string>();
    public DateTime CreatedAt { get; set; }
    public bool EmailConfirmed { get; set; }
    public double? AverageRating { get; set; }
    public int ReviewCount { get; set; }
    public int UpcomingMatchCount { get; set; }
    public DateTime? NoShowCooldownUntilUtc { get; set; }
    public IReadOnlyList<string> Roles { get; set; } = Array.Empty<string>();
    public JwtResponse? JwtResponse { get; set; }
}