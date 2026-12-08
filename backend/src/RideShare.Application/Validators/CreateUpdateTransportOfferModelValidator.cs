using FluentValidation;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.Helpers;

namespace RideShare.Application.Validators;

public class CreateUpdateTransportOfferModelValidator : AbstractValidator<CreateUpdateTransportOfferModel>
{
    public const int MaxAdditionalRecurrenceDates = 11;

    public CreateUpdateTransportOfferModelValidator()
    {
        RuleFor(x => x.StartLocation)
            .NotNull()
            .When(x => !x.StartLocationId.HasValue);

        RuleFor(x => x.StartLocation!)
            .SetValidator(new CreateUpdateLocationModelValidator())
            .When(x => x.StartLocation != null);

        RuleFor(x => x.DestinationLocation)
            .NotNull()
            .When(x => !x.DestinationLocationId.HasValue);

        RuleFor(x => x.DestinationLocation!)
            .SetValidator(new CreateUpdateLocationModelValidator())
            .When(x => x.DestinationLocation != null);

        RuleFor(x => x.Vehicle)
            .NotNull()
            .When(x => !x.VehicleId.HasValue);

        RuleFor(x => x.Vehicle!)
            .SetValidator(new CreateUpdateVehicleModelValidator())
            .When(x => x.Vehicle != null);

        RuleFor(x => x.AvailableSeatCount)
            .GreaterThan(0)
            .LessThanOrEqualTo(50);

        RuleFor(x => x.Price)
            .GreaterThanOrEqualTo(0)
            .LessThanOrEqualTo(9_999_999.99m);

        RuleFor(x => x.Description)
            .MaximumLength(512)
            .When(x => x.Description != null);

        RuleFor(x => x.StartAt)
            .NotEqual(default(DateTime));

        RuleFor(x => x.RecurrenceDates)
            .Must(dates => dates!.Count <= MaxAdditionalRecurrenceDates)
            .WithMessage($"At most {MaxAdditionalRecurrenceDates + 1} total occurrences are allowed.")
            .ForEach(d => d.NotEqual(default(DateTime)))
            .When(x => x.RecurrenceDates != null);

        RuleFor(x => x.ScheduleName)
            .MaximumLength(128)
            .When(x => x.ScheduleName != null);

        RuleFor(x => x.LuggageSize)
            .Must(RidePreferenceHelper.IsValidLuggageSize)
            .WithMessage("LuggageSize must be one of: None, Small, Medium, Large.")
            .When(x => !string.IsNullOrWhiteSpace(x.LuggageSize));
    }
}

public class TransportOfferModelValidator : AbstractValidator<TransportOfferModel>
{
    public TransportOfferModelValidator()
    {
        Include(new CreateUpdateTransportOfferModelValidator());
    }
}