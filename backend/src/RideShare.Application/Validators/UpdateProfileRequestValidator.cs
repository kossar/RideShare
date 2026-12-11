using FluentValidation;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Identity;

namespace RideShare.Application.Validators;

public class UpdateProfileRequestValidator : AbstractValidator<UpdateProfileRequest>
{
    public UpdateProfileRequestValidator()
    {
        RuleFor(x => x.FirstName)
            .NotEmpty()
            .MaximumLength(128);

        RuleFor(x => x.LastName)
            .NotEmpty()
            .MaximumLength(128);

        RuleFor(x => x.Email)
            .NotEmpty()
            .EmailAddress()
            .MaximumLength(128);

        RuleFor(x => x.PhoneNumber)
            .MaximumLength(64)
            .When(x => !string.IsNullOrWhiteSpace(x.PhoneNumber));

        RuleFor(x => x.PreferredLocale)
            .MaximumLength(16)
            .Must(SupportedLocales.IsValidOrEmpty)
            .WithMessage("PreferredLocale must be a supported locale (e.g. 'et' or 'en-GB').")
            .When(x => x.PreferredLocale != null);

        RuleFor(x => x.DeviceName)
            .MaximumLength(256)
            .When(x => !string.IsNullOrWhiteSpace(x.DeviceName));
    }
}