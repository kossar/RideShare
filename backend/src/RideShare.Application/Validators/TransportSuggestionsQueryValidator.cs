using FluentValidation;
using RideShare.Application.DTOs.Transport;

namespace RideShare.Application.Validators;

public class TransportSuggestionsQueryValidator : AbstractValidator<TransportSuggestionsQuery>
{
    public TransportSuggestionsQueryValidator()
    {
        RuleFor(x => x.AdType)
            .Must(v => !string.IsNullOrWhiteSpace(v)
                && (string.Equals(v.Trim(), "Need", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(v.Trim(), "Offer", StringComparison.OrdinalIgnoreCase)))
            .OverridePropertyName("adType")
            .WithMessage("AdType must be 'Need' or 'Offer'.");

        RuleFor(x => x.AdId)
            .NotEmpty()
            .OverridePropertyName("adId")
            .WithMessage("AdId is required.");
    }
}