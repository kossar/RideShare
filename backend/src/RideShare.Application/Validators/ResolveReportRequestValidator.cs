using FluentValidation;
using RideShare.Application.DTOs.Moderation;

namespace RideShare.Application.Validators;

public class ResolveReportRequestValidator : AbstractValidator<ResolveReportRequest>
{
    public const int MaxResolutionNoteLength = 500;

    public ResolveReportRequestValidator()
    {
        RuleFor(x => x.Status)
            .Must(s => string.Equals(s, "Resolved", StringComparison.OrdinalIgnoreCase)
                       || string.Equals(s, "Dismissed", StringComparison.OrdinalIgnoreCase))
            .WithMessage("Status must be 'Resolved' or 'Dismissed'.");

        RuleFor(x => x.ResolutionNote)
            .MaximumLength(MaxResolutionNoteLength)
            .WithMessage($"Resolution note cannot exceed {MaxResolutionNoteLength} characters.");
    }
}