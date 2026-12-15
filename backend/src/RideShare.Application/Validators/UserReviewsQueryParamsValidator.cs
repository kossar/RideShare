using FluentValidation;
using RideShare.Application.DTOs.Review;
using RideShare.Application.Helpers;

namespace RideShare.Application.Validators;

public class UserReviewsQueryParamsValidator : AbstractValidator<UserReviewsQueryParams>
{
    public UserReviewsQueryParamsValidator()
    {
        RuleFor(x => x.Role)
            .Must(v => EnumParsingHelper.TryParseNamed<ReviewRoleFilter>(v, out _))
            .OverridePropertyName("role")
            .WithMessage("Role must be one of: Driver, Passenger.")
            .When(x => !string.IsNullOrWhiteSpace(x.Role));
    }
}