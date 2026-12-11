using FluentValidation;
using RideShare.Application.DTOs.Identity;

namespace RideShare.Application.Validators;

public class ChangePasswordRequestValidator : AbstractValidator<ChangePasswordRequest>
{
    public ChangePasswordRequestValidator()
    {
        RuleFor(x => x.CurrentPassword)
            .NotEmpty()
            .MaximumLength(128);

        RuleFor(x => x.NewPassword)
            .NotEmpty()
            .MinimumLength(8)
            .MaximumLength(128)
            .NotEqual(x => x.CurrentPassword)
            .WithMessage("New password must be different from the current password.");

        RuleFor(x => x.ConfirmNewPassword)
            .NotEmpty()
            .MaximumLength(128)
            .Equal(x => x.NewPassword)
            .WithMessage("Passwords do not match.");

        RuleFor(x => x.DeviceName)
            .MaximumLength(256)
            .When(x => !string.IsNullOrWhiteSpace(x.DeviceName));
    }
}