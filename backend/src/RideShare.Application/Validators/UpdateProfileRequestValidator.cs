using FluentValidation;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.Helpers;
using RideShare.Domain.Enums;
using RideShare.Domain.Identity;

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

        RuleFor(x => x.CurrentPassword)
            .MaximumLength(128)
            .When(x => !string.IsNullOrEmpty(x.CurrentPassword));

        RuleFor(x => x.PhoneNumber)
            .MaximumLength(64)
            .When(x => !string.IsNullOrWhiteSpace(x.PhoneNumber));

        RuleFor(x => x.PreferredLocale)
            .MaximumLength(16)
            .Must(SupportedLocales.IsValidOrEmpty)
            .WithMessage("PreferredLocale must be a supported locale (e.g. 'et', 'en-GB', 'uk', or 'ru').")
            .When(x => x.PreferredLocale != null);

        RuleFor(x => x.DeviceName)
            .MaximumLength(256)
            .When(x => !string.IsNullOrWhiteSpace(x.DeviceName));

        RuleFor(x => x.Bio)
            .Must(bio =>
            {
                var sanitized = TravelerProfileRules.SanitizeBio(bio);
                return sanitized == null || sanitized.Length <= TravelerProfileRules.MaxBioLength;
            })
            .WithMessage($"Bio cannot exceed {TravelerProfileRules.MaxBioLength} characters.")
            .When(x => x.Bio != null);

        RuleFor(x => x.Chattiness)
            .Must(value => EnumParsingHelper.TryParseOptionalNamed<EChattiness>(value, out _))
            .WithMessage("Chattiness must be one of: Quiet, Moderate, Chatty.")
            .When(x => x.Chattiness != null);

        RuleFor(x => x.MusicPreference)
            .Must(value => EnumParsingHelper.TryParseOptionalNamed<EMusicPreference>(value, out _))
            .WithMessage("MusicPreference must be one of: NoMusic, DriversChoice, OpenToRequests.")
            .When(x => x.MusicPreference != null);

        RuleFor(x => x.SpokenLanguages)
            .Must(langs => langs!.Count <= TravelerProfileRules.MaxSpokenLanguagesCount)
            .WithMessage($"At most {TravelerProfileRules.MaxSpokenLanguagesCount} spoken languages are allowed.")
            .When(x => x.SpokenLanguages != null);

        RuleForEach(x => x.SpokenLanguages)
            .Must(TravelerProfileRules.IsValidLanguageCode)
            .WithMessage("SpokenLanguages entries must be valid ISO 639-1 two-letter language codes (e.g. 'et', 'en').")
            .When(x => x.SpokenLanguages != null);
    }
}