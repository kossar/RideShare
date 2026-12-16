using FluentValidation;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.Helpers;

namespace RideShare.Application.Validators;

public class AdFilterParamsValidator : AbstractValidator<AdFilterParams>
{
    public AdFilterParamsValidator()
    {
        RuleFor(x => x.OriginCity)
            .MaximumLength(128)
            .OverridePropertyName("originCity")
            .When(x => x.OriginCity != null);

        RuleFor(x => x.DestinationCity)
            .MaximumLength(128)
            .OverridePropertyName("destinationCity")
            .When(x => x.DestinationCity != null);

        RuleFor(x => x.MaxPrice)
            .GreaterThanOrEqualTo(0)
            .OverridePropertyName("maxPrice")
            .When(x => x.MaxPrice.HasValue);

        RuleFor(x => x.MinSeats)
            .InclusiveBetween(1, 50)
            .OverridePropertyName("minSeats")
            .When(x => x.MinSeats.HasValue);

        RuleFor(x => x.FromDate)
            .Must(d => !d!.Value.IsUnspecified)
            .OverridePropertyName("fromDate")
            .WithMessage("FromDate must specify an explicit UTC offset or be in 'yyyy-MM-dd' format.")
            .When(x => x.FromDate.HasValue);

        RuleFor(x => x.ToDate)
            .Must(d => !d!.Value.IsUnspecified)
            .OverridePropertyName("toDate")
            .WithMessage("ToDate must specify an explicit UTC offset or be in 'yyyy-MM-dd' format.")
            .When(x => x.ToDate.HasValue);

        RuleFor(x => x)
            .Must(x => IsValidDateRange(x.FromDate!.Value, x.ToDate!.Value))
            .When(x => x.FromDate.HasValue && x.ToDate.HasValue && !x.FromDate.Value.IsUnspecified && !x.ToDate.Value.IsUnspecified)
            .WithMessage("FromDate must be less than or equal to ToDate.");

        RuleFor(x => x.OriginLat)
            .Must(v => double.IsFinite(v!.Value))
            .InclusiveBetween(-90.0, 90.0)
            .OverridePropertyName("originLat")
            .When(x => x.OriginLat.HasValue);

        RuleFor(x => x.OriginLng)
            .Must(v => double.IsFinite(v!.Value))
            .InclusiveBetween(-180.0, 180.0)
            .OverridePropertyName("originLng")
            .When(x => x.OriginLng.HasValue);

        RuleFor(x => x.DestLat)
            .Must(v => double.IsFinite(v!.Value))
            .InclusiveBetween(-90.0, 90.0)
            .OverridePropertyName("destLat")
            .When(x => x.DestLat.HasValue);

        RuleFor(x => x.DestLng)
            .Must(v => double.IsFinite(v!.Value))
            .InclusiveBetween(-180.0, 180.0)
            .OverridePropertyName("destLng")
            .When(x => x.DestLng.HasValue);

        RuleFor(x => x.MaxDetourKm)
            .Must(v => double.IsFinite(v!.Value))
            .InclusiveBetween(1.0, 100.0)
            .OverridePropertyName("maxDetourKm")
            .When(x => x.MaxDetourKm.HasValue);

        RuleFor(x => x)
            .Must(x => x.OriginLat.HasValue == x.OriginLng.HasValue)
            .WithMessage("OriginLat and OriginLng must both be provided together.");

        RuleFor(x => x)
            .Must(x => x.DestLat.HasValue == x.DestLng.HasValue)
            .WithMessage("DestLat and DestLng must both be provided together.");

        RuleFor(x => x)
            .Must(HaveDistinctSearchEndpoints)
            .WithMessage("Origin and destination cannot be identical.");

        RuleFor(x => x.SortBy)
            .Must(AdFilterParams.IsValidSortBy)
            .OverridePropertyName("sortBy")
            .WithMessage("SortBy must be one of: newest, startAtAsc, priceAsc, priceDesc.")
            .When(x => !string.IsNullOrWhiteSpace(x.SortBy));

        RuleFor(x => x.LuggageSize)
            .Must(RidePreferenceHelper.IsValidLuggageSize)
            .OverridePropertyName("luggageSize")
            .WithMessage("LuggageSize must be one of: None, Small, Medium, Large.")
            .When(x => !string.IsNullOrWhiteSpace(x.LuggageSize));

        RuleFor(x => x.PaymentMethod)
            .Must(PaymentMethodHelper.IsValidPaymentMethod)
            .OverridePropertyName("paymentMethod")
            .WithMessage("PaymentMethod must be one of: Cash, BankTransfer.")
            .When(x => !string.IsNullOrWhiteSpace(x.PaymentMethod));

        RuleFor(x => x.MinRating)
            .Must(v => double.IsFinite(v!.Value))
            .WithMessage("MinRating must be a finite number.")
            .InclusiveBetween(1.0, 5.0)
            .OverridePropertyName("minRating")
            .When(x => x.MinRating.HasValue);

        RuleFor(x => x.UtcOffsetMinutes)
            .InclusiveBetween(
                DepartureTimeWindowHelper.MinUtcOffsetMinutes,
                DepartureTimeWindowHelper.MaxUtcOffsetMinutes)
            .OverridePropertyName("utcOffsetMinutes");

        RuleForEach(x => x.DepartureWindows)
            .Must(DepartureTimeWindowHelper.IsValidWindow)
            .OverridePropertyName("departureWindows")
            .WithMessage("DepartureWindows entries must be one of: Night, Morning, Afternoon, Evening.")
            .When(x => x.DepartureWindows != null);
    }

    internal static bool IsValidDateRange(ApiDateInput fromDate, ApiDateInput toDate)
    {
        var fromUtc = fromDate.UtcDateTime;
        var (toBound, isExclusive) = ApiDateInput.GetToDateBound(toDate.Value, toDate.IsDateOnly);
        return isExclusive ? fromUtc < toBound : fromUtc <= toBound;
    }

    private static bool HaveDistinctSearchEndpoints(AdFilterParams filter)
    {
        if (!string.IsNullOrWhiteSpace(filter.OriginCity)
            && !string.IsNullOrWhiteSpace(filter.DestinationCity)
            && string.Equals(
                filter.OriginCity.Trim(),
                filter.DestinationCity.Trim(),
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (filter.HasFullCorridorSearch()
            && EntityComparisonHelper.AreCoordinatesIdentical(
                filter.OriginLat,
                filter.OriginLng,
                filter.DestLat,
                filter.DestLng))
        {
            return false;
        }

        return true;
    }
}