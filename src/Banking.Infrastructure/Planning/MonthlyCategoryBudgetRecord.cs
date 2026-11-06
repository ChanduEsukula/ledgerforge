namespace Banking.Infrastructure.Planning;

public sealed class MonthlyCategoryBudgetRecord
{
    public Guid Id { get; init; }

    public Guid OwnerUserId { get; init; }

    public string YearMonth { get; init; } = string.Empty;

    public string Category { get; init; } = string.Empty;

    public long BudgetAmountMinorUnits { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
