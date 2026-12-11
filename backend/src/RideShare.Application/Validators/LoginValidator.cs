using FluentValidation;
using RideShare.Application.DTOs.Identity;

namespace RideShare.Application.Validators;

public class LoginValidator : AbstractValidator<Login>
{
    public LoginValidator()
    {
        RuleFor(x => x.Email)
            .NotEmpty()
            .MaximumLength(128);

        RuleFor(x => x.Password)
            .NotEmpty()
            .MaximumLength(128);

        RuleFor(x => x.DeviceName)
            .MaximumLength(256)
            .When(x => !string.IsNullOrWhiteSpace(x.DeviceName));
    }
}