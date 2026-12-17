using FluentValidation;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Identity;

namespace RideShare.Application.Validators;

public class RegisterValidator : AbstractValidator<Register>
{
    public RegisterValidator()
    {
        RuleFor(x => x.Email)
            .NotEmpty()
            .EmailAddress()
            .MaximumLength(128);

        RuleFor(x => x.FirstName)
            .NotEmpty()
            .MaximumLength(128);

        RuleFor(x => x.LastName)
            .NotEmpty()
            .MaximumLength(128);

        RuleFor(x => x.PhoneNumber)
            .MaximumLength(64)
            .When(x => !string.IsNullOrWhiteSpace(x.PhoneNumber));

        RuleFor(x => x.Password)
            .NotEmpty()
            .MinimumLength(8)
            .MaximumLength(128);

        RuleFor(x => x.PasswordConfirmation)
            .NotEmpty()
            .MaximumLength(128)
            .Equal(x => x.Password)
            .WithMessage("Passwords do not match.");

        RuleFor(x => x.DeviceName)
            .MaximumLength(256)
            .When(x => !string.IsNullOrWhiteSpace(x.DeviceName));

        RuleFor(x => x.PreferredLocale)
            .MaximumLength(16)
            .Must(SupportedLocales.IsValidOrEmpty)
            .WithMessage("PreferredLocale must be a supported locale (e.g. 'et', 'en-GB', 'uk', or 'ru').")
            .When(x => x.PreferredLocale != null);
    }
}