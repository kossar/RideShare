using FluentValidation;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.Helpers;

namespace RideShare.Application.Validators;

public class AdFilterParamsValidator : AbstractValidator<AdFilterParams>
{
    public AdFilterParamsValidator()
    {
        RuleFor(x => x.OriginCity)
            .MaximumLength(128)
            .When(x => x.OriginCity != null);

        RuleFor(x => x.DestinationCity)
            .MaximumLength(128)
            .When(x => x.DestinationCity != null);

        RuleFor(x => x.MaxPrice)
            .GreaterThanOrEqualTo(0)
            .When(x => x.MaxPrice.HasValue);

        RuleFor(x => x.MinSeats)
            .InclusiveBetween(1, 50)
            .When(x => x.MinSeats.HasValue);

        RuleFor(x => x)
            .Must(x => AdFilterParams.ToUtc(x.FromDate!.Value) <= AdFilterParams.ToUtc(x.ToDate!.Value))
            .When(x => x.FromDate.HasValue && x.ToDate.HasValue)
            .WithMessage("FromDate must be less than or equal to ToDate.");

        RuleFor(x => x.OriginLat)
            .Must(v => double.IsFinite(v!.Value))
            .InclusiveBetween(-90.0, 90.0)
            .When(x => x.OriginLat.HasValue);

        RuleFor(x => x.OriginLng)
            .Must(v => double.IsFinite(v!.Value))
            .InclusiveBetween(-180.0, 180.0)
            .When(x => x.OriginLng.HasValue);

        RuleFor(x => x.DestLat)
            .Must(v => double.IsFinite(v!.Value))
            .InclusiveBetween(-90.0, 90.0)
            .When(x => x.DestLat.HasValue);

        RuleFor(x => x.DestLng)
            .Must(v => double.IsFinite(v!.Value))
            .InclusiveBetween(-180.0, 180.0)
            .When(x => x.DestLng.HasValue);

        RuleFor(x => x.MaxDetourKm)
            .Must(v => double.IsFinite(v!.Value))
            .InclusiveBetween(1.0, 100.0)
            .When(x => x.MaxDetourKm.HasValue);

        RuleFor(x => x)
            .Must(x =>
            {
                var count = (x.OriginLat.HasValue ? 1 : 0)
                    + (x.OriginLng.HasValue ? 1 : 0)
                    + (x.DestLat.HasValue ? 1 : 0)
                    + (x.DestLng.HasValue ? 1 : 0);
                return count is 0 or 4;
            })
            .WithMessage("OriginLat, OriginLng, DestLat, and DestLng must all be provided together.");

        RuleFor(x => x.SortBy)
            .Must(AdFilterParams.IsValidSortBy)
            .WithMessage("SortBy must be one of: newest, startAtAsc, priceAsc, priceDesc.")
            .When(x => !string.IsNullOrWhiteSpace(x.SortBy));

        RuleFor(x => x.LuggageSize)
            .Must(RidePreferenceHelper.IsValidLuggageSize)
            .WithMessage("LuggageSize must be one of: None, Small, Medium, Large.")
            .When(x => !string.IsNullOrWhiteSpace(x.LuggageSize));
    }
}