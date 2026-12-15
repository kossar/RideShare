using FluentValidation;
using RideShare.Application.DTOs.Moderation;
using RideShare.Application.Helpers;
using RideShare.Domain.Enums;

namespace RideShare.Application.Validators;

public class CreateReportRequestValidator : AbstractValidator<CreateReportRequest>
{
    public const int MaxReasonLength = 1000;

    public CreateReportRequestValidator()
    {
        RuleFor(x => x)
            .Must(x => x.TargetUserId.HasValue || x.TargetAdId.HasValue || x.TargetReviewId.HasValue)
            .WithMessage("Either a target user, target listing, or target review must be specified.");

        RuleFor(x => x)
            .Must(x => !(x.TargetAdId.HasValue && x.TargetReviewId.HasValue))
            .WithMessage("Cannot specify both a target listing and a target review.");

        RuleFor(x => x.TargetReviewId)
            .NotEqual(Guid.Empty)
            .When(x => x.TargetReviewId.HasValue);

        RuleFor(x => x.TargetAdType)
            .Must(t => string.Equals(t, "Need", StringComparison.OrdinalIgnoreCase)
                       || string.Equals(t, "Offer", StringComparison.OrdinalIgnoreCase))
            .When(x => x.TargetAdId.HasValue)
            .WithMessage("TargetAdType must be 'Need' or 'Offer' when TargetAdId is provided.");

        RuleFor(x => x.Category)
            .NotEmpty()
            .WithMessage("Report category is required.")
            .Must(c => EnumParsingHelper.TryParseNamed<EReportCategory>(c, out _))
            .WithMessage("Category must be one of: Harassment, UnsafeBehavior, SpamScam, NoShow, Other.");

        RuleFor(x => x.Reason)
            .NotEmpty()
            .WithMessage("Report reason is required.")
            .Must(r => !string.IsNullOrWhiteSpace(r))
            .WithMessage("Report reason is required.")
            .MaximumLength(MaxReasonLength)
            .WithMessage($"Report reason cannot exceed {MaxReasonLength} characters.");
    }
}