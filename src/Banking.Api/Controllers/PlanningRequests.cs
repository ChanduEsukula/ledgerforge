namespace Banking.Api.Controllers;

public sealed record UpsertMonthlyBudgetRequest(
    string Month,
    string Category,
    decimal MonthlyBudget);

public sealed record AssignTransactionCategoryRequest(
    string Category,
    string? Month = null);

public sealed record LoadFictionalSpendingScenarioRequest(
    string? Month = null);
