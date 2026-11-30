using Banking.Api.Controllers;
using FluentValidation;

namespace Banking.Api.Validation;

public sealed class AssistantMessageRequestValidator : AbstractValidator<AssistantMessageRequest>
{
    public AssistantMessageRequestValidator()
    {
        RuleFor(request => request.Message)
            .NotEmpty()
            .MaximumLength(1000);

        RuleFor(request => request.History)
            .Must(history => history is null || history.Count <= 6)
            .WithMessage("Conversation history cannot exceed 6 messages.");

        RuleForEach(request => request.History)
            .Must(item => item is not null
                && item.Role is "user" or "assistant"
                && !string.IsNullOrWhiteSpace(item.Content)
                && item.Content.Length <= 600)
            .WithMessage("Each conversation history item must have role 'user' or 'assistant' and 1–600 characters.");
    }
}
