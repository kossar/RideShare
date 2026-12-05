using FluentValidation;
using RideShare.Application.DTOs.Transport;

namespace RideShare.Application.Validators;

public class SendChatMessageRequestValidator : AbstractValidator<SendChatMessageRequest>
{
    public const int MaxMessageLength = 1000;

    public SendChatMessageRequestValidator()
    {
        RuleFor(x => x.Content)
            .NotEmpty()
            .WithMessage("Message cannot be empty.")
            .Must(content => !string.IsNullOrWhiteSpace(content))
            .WithMessage("Message cannot be empty.")
            .MaximumLength(MaxMessageLength)
            .WithMessage($"Message cannot exceed {MaxMessageLength} characters.");
    }
}