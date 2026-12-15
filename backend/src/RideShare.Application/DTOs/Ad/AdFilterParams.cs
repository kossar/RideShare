using System.ComponentModel;
using RideShare.Application.Common;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.Ad;

public class AdFilterParams
{
    public const double DefaultMaxDetourKm = 25.0;

    public static readonly string[] AllowedSortByValues = ["newest", "startAtAsc", "priceAsc", "priceDesc"];
    public static readonly string[] AllowedMyAdStatusValues = ["active", "past", "all"];

    public string? OriginCity { get; set; }
    public string? DestinationCity { get; set; }
    public ApiDateInput? FromDate { get; set; }
    public ApiDateInput? ToDate { get; set; }
    public decimal? MaxPrice { get; set; }
    public int? MinSeats { get; set; }

    [OpenApiStringEnum("newest", "startAtAsc", "priceAsc", "priceDesc")]
    public string? SortBy { get; set; }

    public double? OriginLat { get; set; }
    public double? OriginLng { get; set; }
    public double? DestLat { get; set; }
    public double? DestLng { get; set; }
    public double? MaxDetourKm { get; set; }

    [OpenApiStringEnum(typeof(ELuggageSize))]
    public string? LuggageSize { get; set; }

    [OpenApiStringEnum(typeof(EPaymentMethod))]
    public string? PaymentMethod { get; set; }
    public bool? PetsAllowed { get; set; }
    public bool? SmokingAllowed { get; set; }
    public bool? FlexiblePickup { get; set; }
    public bool? InstantBookOnly { get; set; }
    public bool? IncludeFull { get; set; }
    public double? MinRating { get; set; }
    public bool? VerifiedEmailOnly { get; set; }
    public bool? VerifiedOnly { get; set; }

    [OpenApiStringEnum(typeof(EDepartureTimeWindow))]
    public List<string>? DepartureWindows { get; set; }

    [DefaultValue(0)]
    public int UtcOffsetMinutes { get; set; } = 0;

    public static bool IsValidSortBy(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && AllowedSortByValues.Contains(value.Trim(), StringComparer.OrdinalIgnoreCase);

    public static bool IsValidMyAdStatus(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && AllowedMyAdStatusValues.Contains(value.Trim(), StringComparer.OrdinalIgnoreCase);

    public bool HasOriginCorridor() => OriginLat.HasValue && OriginLng.HasValue;

    public bool HasDestCorridor() => DestLat.HasValue && DestLng.HasValue;

    public bool HasFullCorridorSearch() => HasOriginCorridor() && HasDestCorridor();

    public bool HasCorridorSearch() => HasOriginCorridor() || HasDestCorridor();

    public bool HasSegmentSearch() =>
        !string.IsNullOrWhiteSpace(OriginCity)
        || !string.IsNullOrWhiteSpace(DestinationCity)
        || HasCorridorSearch();

    public double GetEffectiveMaxDetourKm() => MaxDetourKm ?? DefaultMaxDetourKm;

    public static DateTime ToUtc(ApiDateInput value) => value.UtcDateTime;

    public static DateTime ToUtc(DateTimeOffset value) => value.UtcDateTime;

    public static DateTime ToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => throw new ArgumentException("DateTime value must specify Utc or Local kind.", nameof(value))
    };
}