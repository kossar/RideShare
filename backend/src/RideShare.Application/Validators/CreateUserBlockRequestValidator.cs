using FluentValidation;
using RideShare.Application.DTOs.Identity;

namespace RideShare.Application.Validators;

public class CreateUserBlockRequestValidator : AbstractValidator<CreateUserBlockRequest>
{
    public CreateUserBlockRequestValidator()
    {
        RuleFor(x => x.BlockedUserId)
            .NotEmpty()
            .WithMessage("BlockedUserId is required.");
    }
}