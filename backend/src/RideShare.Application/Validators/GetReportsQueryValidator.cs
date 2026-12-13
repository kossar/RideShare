using FluentValidation;
using RideShare.Application.DTOs.Moderation;
using RideShare.Application.Helpers;
using RideShare.Domain.Enums;

namespace RideShare.Application.Validators;

public class GetReportsQueryValidator : AbstractValidator<GetReportsQuery>
{
    public GetReportsQueryValidator()
    {
        RuleFor(x => x.Status)
            .Must(v => EnumParsingHelper.TryParseNamed<EReportStatus>(v, out _))
            .OverridePropertyName("status")
            .WithMessage("Status must be one of: Open, Resolved, Dismissed.")
            .When(x => !string.IsNullOrWhiteSpace(x.Status));

        RuleFor(x => x.Category)
            .Must(v => EnumParsingHelper.TryParseNamed<EReportCategory>(v, out _))
            .OverridePropertyName("category")
            .WithMessage("Category must be one of: Harassment, UnsafeBehavior, SpamScam, NoShow, Other.")
            .When(x => !string.IsNullOrWhiteSpace(x.Category));
    }
}