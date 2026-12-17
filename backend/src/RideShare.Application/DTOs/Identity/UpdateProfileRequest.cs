using RideShare.Application.Common;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.Identity;

public class UpdateProfileRequest
{
    public string FirstName { get; set; } = default!;
    public string LastName { get; set; } = default!;
    public string Email { get; set; } = default!;
    public string? CurrentPassword { get; set; }
    public string? PhoneNumber { get; set; }
    public string? PreferredLocale { get; set; }
    public string? DeviceName { get; set; }
    public string? Bio { get; set; }

    [OpenApiStringEnum(typeof(EChattiness))]
    public string? Chattiness { get; set; }

    [OpenApiStringEnum(typeof(EMusicPreference))]
    public string? MusicPreference { get; set; }

    public List<string>? SpokenLanguages { get; set; }
}