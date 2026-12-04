using FluentValidation;
using RideShare.Application.DTOs.Ad;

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
    }
}