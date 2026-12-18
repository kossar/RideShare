using System.ComponentModel.DataAnnotations;
using RideShare.Application.Common;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.Ad;

public class TransportAdListModel
{
    public Guid Id { get; set; }
    public string StartLocationCity { get; set; } = default!;
    public string DestinationLocationCity { get; set; } = default!;
    public double? StartLatitude { get; set; }
    public double? StartLongitude { get; set; }
    public double? DestinationLatitude { get; set; }
    public double? DestinationLongitude { get; set; }
    public List<StopLocationModel>? StopLocations { get; set; }
    public MatchedStopModel? MatchedPickupStop { get; set; }
    public MatchedStopModel? MatchedDropoffStop { get; set; }
    public DateTime? EstimatedPickupAt { get; set; }
    public decimal? SegmentPrice { get; set; }
    public int? LegRemainingSeatCount { get; set; }
    public int PersonSeatCount { get; set; }
    public int? RemainingSeatCount { get; set; }
    public decimal Price { get; set; }

    [OpenApiStringEnum(typeof(EPaymentMethod))]
    public List<string> AcceptedPaymentMethods { get; set; } = new();
    public bool IsTransportNeed { get; set; }
    public DateTime StartAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid? ScheduleId { get; set; }
    public string? ScheduleName { get; set; }
    public bool UserCanView { get; set; }
    public string? PosterFirstName { get; set; }

    [DataType(DataType.Url)]
    public string? PosterAvatarUrl { get; set; }
    public bool PosterEmailConfirmed { get; set; }
    public double? PosterAverageRating { get; set; }
    public int PosterReviewCount { get; set; }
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
    public string? VehicleMake { get; set; }
    public string? VehicleModel { get; set; }
    public string? VehicleColor { get; set; }

    [OpenApiStringEnum(typeof(ELuggageSize))]
    public string? LuggageSize { get; set; }
    public bool? PetsAllowed { get; set; }
    public bool? SmokingAllowed { get; set; }
    public bool? FlexiblePickup { get; set; }
    public bool InstantBookEnabled { get; set; }
    public bool InstantBookVerifiedOnly { get; set; }
    public decimal? InstantBookMinRating { get; set; }
    public int PendingRequestCount { get; set; }
    public int? ActiveMatchCount { get; set; }
    public int UnreadMessageCount { get; set; }
}