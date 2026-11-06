using Banking.Api.Controllers;
using Banking.Application.Planning;
using FluentValidation;

namespace Banking.Api.Validation;

public sealed class UpsertMonthlyBudgetRequestValidator : AbstractValidator<UpsertMonthlyBudgetRequest>
{
    public UpsertMonthlyBudgetRequestValidator()
    {
        RuleFor(x => x.Month)
            .NotEmpty()
            .Must(m => SpendingCategories.TryParseYearMonth(m, out _, out _, out _))
            .WithMessage("Month must be in YYYY-MM format.");

        RuleFor(x => x.Category)
            .NotEmpty()
            .Must(SpendingCategories.IsBudgetable)
            .WithMessage($"Category must be a budgetable spending category ({string.Join(", ", SpendingCategories.All.Where(SpendingCategories.IsBudgetable))}).");

        RuleFor(x => x.MonthlyBudget)
            .GreaterThan(0m)
            .LessThanOrEqualTo(1_000_000.00m)
            .PrecisionScale(11, 2, true);
    }
}

public sealed class AssignTransactionCategoryRequestValidator : AbstractValidator<AssignTransactionCategoryRequest>
{
    public AssignTransactionCategoryRequestValidator()
    {
        RuleFor(x => x.Category)
            .NotEmpty()
            .Must(SpendingCategories.IsAllowed)
            .WithMessage($"Category must be one of: {string.Join(", ", SpendingCategories.All)}.");

        RuleFor(x => x.Month)
            .Must(m => string.IsNullOrWhiteSpace(m) || SpendingCategories.TryParseYearMonth(m, out _, out _, out _))
            .WithMessage("Month must be in YYYY-MM format when provided.");
    }
}

public sealed class LoadFictionalSpendingScenarioRequestValidator : AbstractValidator<LoadFictionalSpendingScenarioRequest>
{
    public LoadFictionalSpendingScenarioRequestValidator()
    {
        RuleFor(x => x.Month)
            .Must(m => string.IsNullOrWhiteSpace(m) || SpendingCategories.TryParseYearMonth(m, out _, out _, out _))
            .WithMessage("Month must be in YYYY-MM format when provided.");
    }
}
