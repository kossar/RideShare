using FluentValidation;
using RideShare.Application.DTOs.Alert;

namespace RideShare.Application.Validators;

public class CreateSavedAlertRequestValidator : AbstractValidator<CreateSavedAlertRequest>
{
    public CreateSavedAlertRequestValidator()
    {
        RuleFor(x => x.AdType)
            .NotEmpty()
            .WithMessage("AdType is required.")
            .Must(t => string.Equals(t?.Trim(), "Need", StringComparison.OrdinalIgnoreCase)
                       || string.Equals(t?.Trim(), "Offer", StringComparison.OrdinalIgnoreCase)
                       || string.Equals(t?.Trim(), "Any", StringComparison.OrdinalIgnoreCase))
            .WithMessage("AdType must be 'Need', 'Offer', or 'Any'.");

        RuleFor(x => x.OriginCity)
            .MaximumLength(128)
            .When(x => x.OriginCity != null);

        RuleFor(x => x.DestinationCity)
            .MaximumLength(128)
            .When(x => x.DestinationCity != null);

        RuleFor(x => x)
            .Must(x => !string.IsNullOrWhiteSpace(x.OriginCity) || !string.IsNullOrWhiteSpace(x.DestinationCity))
            .WithMessage("At least an origin city or destination city must be specified.");

        RuleFor(x => x.MaxPrice)
            .InclusiveBetween(0m, 9999999m)
            .When(x => x.MaxPrice.HasValue);

        RuleFor(x => x.MinSeats)
            .InclusiveBetween(1, 50)
            .When(x => x.MinSeats.HasValue);

        RuleFor(x => x.FromDate)
            .Must(d => !d!.Value.IsUnspecified)
            .WithMessage("FromDate must specify an explicit UTC offset or be in 'yyyy-MM-dd' format.")
            .When(x => x.FromDate.HasValue);

        RuleFor(x => x.ToDate)
            .Must(d => !d!.Value.IsUnspecified)
            .WithMessage("ToDate must specify an explicit UTC offset or be in 'yyyy-MM-dd' format.")
            .When(x => x.ToDate.HasValue);

        RuleFor(x => x)
            .Must(x => AdFilterParamsValidator.IsValidDateRange(x.FromDate!.Value, x.ToDate!.Value))
            .When(x => x.FromDate.HasValue && x.ToDate.HasValue && !x.FromDate.Value.IsUnspecified && !x.ToDate.Value.IsUnspecified)
            .WithMessage("FromDate must be less than or equal to ToDate.");
    }
}