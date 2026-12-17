using FluentValidation;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Device;
using RideShare.Domain.Enums;

namespace RideShare.Application.Validators;

public class RegisterDeviceRequestValidator : AbstractValidator<RegisterDeviceRequest>
{
    public RegisterDeviceRequestValidator()
    {
        RuleFor(x => x.Platform)
            .NotEmpty()
            .WithMessage("Platform is required.")
            .Must(IsValidPlatform)
            .WithMessage("Platform must be 'iOS', 'Android', or 'Web'.");

        RuleFor(x => x.PushToken)
            .NotEmpty()
            .WithMessage("PushToken is required.")
            .Must(t => !string.IsNullOrWhiteSpace(t))
            .WithMessage("PushToken is required.")
            .MaximumLength(512);

        RuleFor(x => x.DeviceName)
            .MaximumLength(256)
            .When(x => x.DeviceName != null);

        RuleFor(x => x.Locale)
            .MaximumLength(16)
            .Must(SupportedLocales.IsValidOrEmpty)
            .WithMessage("Locale must be a supported locale (e.g. 'et', 'en-GB', 'uk', or 'ru').")
            .When(x => x.Locale != null);
    }

    private static bool IsValidPlatform(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim();
        return !int.TryParse(trimmed, out _)
               && Enum.TryParse<EDevicePlatform>(trimmed, ignoreCase: true, out var parsed)
               && Enum.IsDefined(parsed);
    }
}