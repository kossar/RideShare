using System.ComponentModel;
using RideShare.Application.Common;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.Ad;

public class AdFilterParams
{
    public const double DefaultMaxDetourKm = 25.0;

    public static readonly string[] AllowedSortByValues = ["newest", "startAtAsc", "priceAsc", "priceDesc"];
    public static readonly string[] AllowedMyAdStatusValues = ["active", "past", "all"];

    [QueryParamName("originCity")]
    public string? OriginCity { get; set; }

    [QueryParamName("destinationCity")]
    public string? DestinationCity { get; set; }

    [QueryParamName("fromDate")]
    public ApiDateInput? FromDate { get; set; }

    [QueryParamName("toDate")]
    public ApiDateInput? ToDate { get; set; }

    [QueryParamName("maxPrice")]
    public decimal? MaxPrice { get; set; }

    [QueryParamName("minSeats")]
    public int? MinSeats { get; set; }

    [QueryParamName("sortBy")]
    [OpenApiStringEnum("newest", "startAtAsc", "priceAsc", "priceDesc")]
    public string? SortBy { get; set; }

    [QueryParamName("originLat")]
    public double? OriginLat { get; set; }

    [QueryParamName("originLng")]
    public double? OriginLng { get; set; }

    [QueryParamName("destLat")]
    public double? DestLat { get; set; }

    [QueryParamName("destLng")]
    public double? DestLng { get; set; }

    [QueryParamName("maxDetourKm")]
    public double? MaxDetourKm { get; set; }

    [QueryParamName("luggageSize")]
    [OpenApiStringEnum(typeof(ELuggageSize))]
    public string? LuggageSize { get; set; }

    [QueryParamName("paymentMethod")]
    [OpenApiStringEnum(typeof(EPaymentMethod))]
    public string? PaymentMethod { get; set; }

    [QueryParamName("petsAllowed")]
    public bool? PetsAllowed { get; set; }

    [QueryParamName("smokingAllowed")]
    public bool? SmokingAllowed { get; set; }

    [QueryParamName("flexiblePickup")]
    public bool? FlexiblePickup { get; set; }

    [QueryParamName("instantBookOnly")]
    public bool? InstantBookOnly { get; set; }

    [QueryParamName("includeFull")]
    public bool? IncludeFull { get; set; }

    [QueryParamName("minRating")]
    public double? MinRating { get; set; }

    [QueryParamName("verifiedEmailOnly")]
    public bool? VerifiedEmailOnly { get; set; }

    [QueryParamName("verifiedOnly")]
    public bool? VerifiedOnly { get; set; }

    [QueryParamName("departureWindows")]
    [OpenApiStringEnum(typeof(EDepartureTimeWindow))]
    public List<string>? DepartureWindows { get; set; }

    [QueryParamName("utcOffsetMinutes")]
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