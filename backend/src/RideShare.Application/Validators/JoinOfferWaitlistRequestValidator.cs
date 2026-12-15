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
    }
}