using FluentValidation;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Ad;

namespace RideShare.Application.Validators;

public class CloneTransportAdRequestValidator : AbstractValidator<CloneTransportAdRequest>
{
    public CloneTransportAdRequestValidator()
    {
        RuleFor(x => x.StartAt)
            .Must(ApiDateInput.IsValidUtcInstant)
            .WithMessage("StartAt must be a valid timestamp with an explicit UTC offset (e.g. 'Z' or '+02:00').");
    }
}