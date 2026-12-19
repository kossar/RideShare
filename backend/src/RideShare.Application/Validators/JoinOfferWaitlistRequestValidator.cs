using FluentValidation;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Domain.Entities;

namespace RideShare.Application.Validators;

public class JoinOfferWaitlistRequestValidator : AbstractValidator<JoinOfferWaitlistRequest>
{
    public JoinOfferWaitlistRequestValidator()
    {
        RuleFor(x => x.RequestedSeats)
            .InclusiveBetween(OfferWaitlistEntry.MinRequestedSeats, OfferWaitlistEntry.MaxRequestedSeats);

        RuleFor(x => x.PickupStopId)
            .NotEqual(Guid.Empty)
            .When(x => x.PickupStopId.HasValue);

        RuleFor(x => x.DropoffStopId)
            .NotEqual(Guid.Empty)
            .When(x => x.DropoffStopId.HasValue);

        RuleFor(x => x)
            .Must(x => x.PickupStopId!.Value != x.DropoffStopId!.Value)
            .WithMessage("PickupStopId and DropoffStopId cannot be the same stop.")
            .When(x => x.PickupStopId.HasValue && x.DropoffStopId.HasValue);
    }
}