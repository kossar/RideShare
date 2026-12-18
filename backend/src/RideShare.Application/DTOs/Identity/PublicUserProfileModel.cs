using System.ComponentModel.DataAnnotations;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Review;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.Identity;

public class PublicUserProfileModel
{
    public Guid Id { get; set; }
    public string FirstName { get; set; } = default!;

    [DataType(DataType.Url)]
    public string? AvatarUrl { get; set; }
    public string? Bio { get; set; }

    [OpenApiStringEnum(typeof(EChattiness))]
    public string? Chattiness { get; set; }

    [OpenApiStringEnum(typeof(EMusicPreference))]
    public string? MusicPreference { get; set; }

    public IReadOnlyList<string>? SpokenLanguages { get; set; } = Array.Empty<string>();
    public DateTime MemberSince { get; set; }
    public bool EmailConfirmed { get; set; }
    public int CompletedRidesCount { get; set; }
    public int PriorCompletedRidesWithViewer { get; set; }
    public int DriverCompletedRidesCount { get; set; }
    public int PassengerCompletedRidesCount { get; set; }
    public int AcceptedCancellationCount { get; set; }
    public int LateCancellationCount { get; set; }
    public double? ReliableCompletionRatePercent { get; set; }
    public int? MedianResponseMinutes { get; set; }
    public int NoShowCount { get; set; }
    public double? AverageRating { get; set; }
    public int ReviewCount { get; set; }
    public double? DriverAverageRating { get; set; }
    public int DriverReviewCount { get; set; }
    public double? PassengerAverageRating { get; set; }
    public int PassengerReviewCount { get; set; }
    public PagedResult<ReviewModel> RecentReviews { get; set; } = new();
}