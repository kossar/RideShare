using FluentValidation;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Domain.ValueObjects;

namespace RideShare.Application.Validators;

public class UpdateLiveLocationRequestValidator : AbstractValidator<UpdateLiveLocationRequest>
{
    public UpdateLiveLocationRequestValidator()
    {
        RuleFor(x => x.Latitude)
            .Must(v => !double.IsNaN(v) && !double.IsInfinity(v))
            .WithMessage("Latitude must be a finite number.")
            .InclusiveBetween(LiveDriverLocation.MinLatitude, LiveDriverLocation.MaxLatitude);

        RuleFor(x => x.Longitude)
            .Must(v => !double.IsNaN(v) && !double.IsInfinity(v))
            .WithMessage("Longitude must be a finite number.")
            .InclusiveBetween(LiveDriverLocation.MinLongitude, LiveDriverLocation.MaxLongitude);

        RuleFor(x => x.Heading)
            .Must(v => !double.IsNaN(v!.Value) && !double.IsInfinity(v.Value))
            .WithMessage("Heading must be a finite number.")
            .InclusiveBetween(LiveDriverLocation.MinHeading, LiveDriverLocation.MaxHeading)
            .When(x => x.Heading.HasValue);
    }
}