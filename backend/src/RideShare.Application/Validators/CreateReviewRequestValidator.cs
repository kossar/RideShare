using FluentValidation;
using RideShare.Application.DTOs.Review;

namespace RideShare.Application.Validators;

public class CreateReviewRequestValidator : AbstractValidator<CreateReviewRequest>
{
    public const int MaxCommentLength = 500;

    public CreateReviewRequestValidator()
    {
        RuleFor(x => x.TransportId)
            .NotEmpty()
            .WithMessage("Ride match ID is required.");

        RuleFor(x => x.Rating)
            .InclusiveBetween(1, 5)
            .WithMessage("Rating must be between 1 and 5.");

        RuleFor(x => x.Comment)
            .MaximumLength(MaxCommentLength)
            .WithMessage($"Comment cannot exceed {MaxCommentLength} characters.");
    }
}