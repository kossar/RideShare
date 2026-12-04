using FluentValidation;
using RideShare.Application.DTOs.TransportOffer;

namespace RideShare.Application.Validators;

public class CreateUpdateTransportOfferModelValidator : AbstractValidator<CreateUpdateTransportOfferModel>
{
    public CreateUpdateTransportOfferModelValidator()
    {
        RuleFor(x => x.StartLocation)
            .NotNull()
            .SetValidator(new CreateUpdateLocationModelValidator());

        RuleFor(x => x.DestinationLocation)
            .NotNull()
            .SetValidator(new CreateUpdateLocationModelValidator());

        RuleFor(x => x.Vehicle)
            .NotNull()
            .SetValidator(new CreateUpdateVehicleModelValidator());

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
    }
}

public class TransportOfferModelValidator : AbstractValidator<TransportOfferModel>
{
    public TransportOfferModelValidator()
    {
        Include(new CreateUpdateTransportOfferModelValidator());
    }
}