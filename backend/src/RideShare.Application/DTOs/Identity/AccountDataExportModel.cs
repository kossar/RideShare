using System.ComponentModel.DataAnnotations;
using RideShare.Application.Common;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.Identity;

public class AccountDataExportModel
{
    public DateTime ExportedAt { get; set; }
    public ExportedProfileModel Profile { get; set; } = new();
    public IReadOnlyList<ExportedVehicleModel> Vehicles { get; set; } = Array.Empty<ExportedVehicleModel>();
    public IReadOnlyList<ExportedLocationModel> Locations { get; set; } = Array.Empty<ExportedLocationModel>();
    public ExportedAdsModel Ads { get; set; } = new();
    public IReadOnlyList<ExportedBookingModel> Bookings { get; set; } = Array.Empty<ExportedBookingModel>();
    public IReadOnlyList<ExportedReviewModel> Reviews { get; set; } = Array.Empty<ExportedReviewModel>();
    public IReadOnlyList<ExportedNotificationModel> Notifications { get; set; } = Array.Empty<ExportedNotificationModel>();
}

public class ExportedProfileModel
{
    public Guid Id { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }

    [DataType(DataType.Url)]
    public string? AvatarUrl { get; set; }
    public string? Bio { get; set; }

    [OpenApiStringEnum(typeof(EChattiness))]
    public string? Chattiness { get; set; }

    [OpenApiStringEnum(typeof(EMusicPreference))]
    public string? MusicPreference { get; set; }

    public IReadOnlyList<string>? SpokenLanguages { get; set; } = Array.Empty<string>();
    public bool EmailConfirmed { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ModifiedAt { get; set; }
}

public class ExportedVehicleModel
{
    public Guid Id { get; set; }
    public string? Make { get; set; }
    public string? Model { get; set; }
    public string? Color { get; set; }
    public int? DefaultSeatCount { get; set; }
    public string Number { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime? ModifiedAt { get; set; }
}

public class ExportedLocationModel
{
    public Guid Id { get; set; }
    public string Country { get; set; } = string.Empty;
    public string? Province { get; set; }
    public string City { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string? Description { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ModifiedAt { get; set; }
}

public class ExportedAdsModel
{
    public IReadOnlyList<ExportedTransportOfferModel> Offers { get; set; } = Array.Empty<ExportedTransportOfferModel>();
    public IReadOnlyList<ExportedTransportNeedModel> Needs { get; set; } = Array.Empty<ExportedTransportNeedModel>();
}

public class ExportedTransportOfferModel
{
    public Guid Id { get; set; }
    public string OriginCity { get; set; } = string.Empty;
    public string OriginAddress { get; set; } = string.Empty;
    public string DestinationCity { get; set; } = string.Empty;
    public string DestinationAddress { get; set; } = string.Empty;
    public Guid VehicleId { get; set; }
    public int AvailableSeatCount { get; set; }
    public decimal Price { get; set; }

    [OpenApiStringEnum(typeof(EPaymentMethod))]
    public IReadOnlyList<string> AcceptedPaymentMethods { get; set; } = Array.Empty<string>();
    public string? PaymentInstructions { get; set; }
    public string? Description { get; set; }
    public DateTime StartAt { get; set; }
    [OpenApiStringEnum(typeof(ELuggageSize))]
    public string? LuggageSize { get; set; }
    public bool? PetsAllowed { get; set; }
    public bool? SmokingAllowed { get; set; }
    public bool? FlexiblePickup { get; set; }
    public bool InstantBookEnabled { get; set; }
    public bool InstantBookVerifiedOnly { get; set; }
    public decimal? InstantBookMinRating { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ModifiedAt { get; set; }
}

public class ExportedTransportNeedModel
{
    public Guid Id { get; set; }
    public string OriginCity { get; set; } = string.Empty;
    public string OriginAddress { get; set; } = string.Empty;
    public string DestinationCity { get; set; } = string.Empty;
    public string DestinationAddress { get; set; } = string.Empty;
    public int PersonCount { get; set; }
    public decimal Price { get; set; }

    [OpenApiStringEnum(typeof(EPaymentMethod))]
    public IReadOnlyList<string> AcceptedPaymentMethods { get; set; } = Array.Empty<string>();
    public string? PaymentInstructions { get; set; }
    public string? Description { get; set; }
    public DateTime StartAt { get; set; }

    [OpenApiStringEnum(typeof(ELuggageSize))]
    public string? LuggageSize { get; set; }
    public bool? PetsAllowed { get; set; }
    public bool? SmokingAllowed { get; set; }
    public bool? FlexiblePickup { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ModifiedAt { get; set; }
}

public class ExportedBookingModel
{
    public Guid Id { get; set; }

    [OpenApiStringEnum("Passenger", "Driver")]
    public string Role { get; set; } = string.Empty;

    [OpenApiStringEnum(typeof(ETransportStatus))]
    public string Status { get; set; } = string.Empty;

    [OpenApiStringEnum("Need", "Offer")]
    public string TargetAdType { get; set; } = string.Empty;
    public Guid TargetAdId { get; set; }
    public bool SubmittedByYou { get; set; }
    public string OriginCity { get; set; } = string.Empty;
    public string DestinationCity { get; set; } = string.Empty;
    public DateTime StartAt { get; set; }
    public decimal Price { get; set; }
    public int SeatCount { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ModifiedAt { get; set; }
}

public class ExportedReviewModel
{
    public Guid Id { get; set; }
    public Guid TransportId { get; set; }
    [OpenApiStringEnum("Given", "Received")]
    public string Direction { get; set; } = string.Empty;
    public int Rating { get; set; }
    public string? Comment { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class ExportedNotificationModel
{
    public Guid Id { get; set; }
    [OpenApiStringEnum(typeof(ENotificationType))]
    public string Type { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string? LinkUrl { get; set; }
    public Guid? RelatedTransportId { get; set; }
    public bool IsRead { get; set; }
    public DateTime? ReadAt { get; set; }
    public DateTime CreatedAt { get; set; }
}