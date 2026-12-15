using FluentValidation;
using RideShare.Application.DTOs.Device;

namespace RideShare.Application.Validators;

public class UnregisterDeviceByTokenQueryValidator : AbstractValidator<UnregisterDeviceByTokenQuery>
{
    public UnregisterDeviceByTokenQueryValidator()
    {
        RuleFor(x => x.PushToken)
            .NotEmpty()
            .OverridePropertyName("pushToken")
            .WithMessage("pushToken is required.");
    }
}