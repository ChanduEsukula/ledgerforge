using Banking.Api.Controllers;
using FluentValidation;

namespace Banking.Api.Validation;

public sealed class InvestigateTransferRequestValidator : AbstractValidator<InvestigateTransferRequest>
{
    public InvestigateTransferRequestValidator()
    {
        RuleFor(request => request.Question)
            .NotEmpty()
            .MaximumLength(1000);
    }
}
