using FluentValidation;
using RideShare.Application.DTOs.Faq;

namespace RideShare.Application.Validators;

public class CreateUpdateFaqRequestValidator : AbstractValidator<CreateUpdateFaqRequest>
{
    public CreateUpdateFaqRequestValidator()
    {
        RuleFor(x => x.Question)
            .NotEmpty()
            .MaximumLength(512);

        RuleFor(x => x.Answer)
            .NotEmpty()
            .MaximumLength(2048);
    }
}