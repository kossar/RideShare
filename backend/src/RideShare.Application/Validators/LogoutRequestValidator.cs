using FluentValidation;
using RideShare.Application.DTOs.Identity;

namespace RideShare.Application.Validators;

public class LogoutRequestValidator : AbstractValidator<LogoutRequest>
{
    public LogoutRequestValidator()
    {
        RuleFor(x => x.RefreshToken)
            .MaximumLength(512)
            .When(x => !string.IsNullOrWhiteSpace(x.RefreshToken));
    }
}