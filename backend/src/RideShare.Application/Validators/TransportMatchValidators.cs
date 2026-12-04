using FluentValidation;
using RideShare.Application.DTOs.Transport;

namespace RideShare.Application.Validators;

public class OfferForNeedRequestValidator : AbstractValidator<OfferForNeedRequest>
{
    public OfferForNeedRequestValidator()
    {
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
    }
}

public class RequestForOfferRequestValidator : AbstractValidator<RequestForOfferRequest>
{
    public RequestForOfferRequestValidator()
    {
        RuleFor(x => x.PersonCount)
            .GreaterThan(0)
            .LessThanOrEqualTo(50);

        RuleFor(x => x.Price)
            .GreaterThanOrEqualTo(0)
            .LessThanOrEqualTo(9_999_999.99m)
            .When(x => x.Price.HasValue);

        RuleFor(x => x.Description)
            .MaximumLength(512)
            .When(x => x.Description != null);
    }
}