using System.ComponentModel.DataAnnotations;
using RideShare.Application.Common;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.Ad;

public class PosterContactModel
{
    public string FirstName { get; set; } = default!;
    public string? LastName { get; set; }

    [DataType(DataType.Url)]
    public string? AvatarUrl { get; set; }
    public string? Bio { get; set; }

    [OpenApiStringEnum(typeof(EChattiness))]
    public string? Chattiness { get; set; }

    [OpenApiStringEnum(typeof(EMusicPreference))]
    public string? MusicPreference { get; set; }

    public IReadOnlyList<string>? SpokenLanguages { get; set; } = Array.Empty<string>();
    public string? Email { get; set; }
    public string? PhoneNumber { get; set; }
    public bool ContactUnlocked { get; set; }
    public bool EmailConfirmed { get; set; }
    public double? AverageRating { get; set; }
    public int ReviewCount { get; set; }
    public double? DriverAverageRating { get; set; }
    public int DriverReviewCount { get; set; }
    public double? PassengerAverageRating { get; set; }
    public int PassengerReviewCount { get; set; }
    public int DriverCompletedRidesCount { get; set; }
    public int PassengerCompletedRidesCount { get; set; }
    public int AcceptedCancellationCount { get; set; }
    public int LateCancellationCount { get; set; }
    public double? ReliableCompletionRatePercent { get; set; }
    public int? MedianResponseMinutes { get; set; }
}