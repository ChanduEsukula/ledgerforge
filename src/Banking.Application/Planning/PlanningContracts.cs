using System.Globalization;
using System.Text.RegularExpressions;

namespace Banking.Application.Planning;

public interface ICustomerSpendingPlanningService
{
    Task<MonthlySpendingSummaryResponse> GetMonthlySummaryAsync(
        Guid customerUserId,
        string? yearMonth,
        CancellationToken cancellationToken);

    Task<MonthlySpendingSummaryResponse> UpsertMonthlyBudgetAsync(
        Guid customerUserId,
        string yearMonth,
        string category,
        decimal budgetAmount,
        CancellationToken cancellationToken);

    Task<MonthlySpendingSummaryResponse> AssignTransactionCategoryAsync(
        Guid customerUserId,
        Guid operationId,
        string category,
        string? summaryYearMonth,
        CancellationToken cancellationToken);

    Task<MonthlySpendingSummaryResponse> LoadFictionalSpendingScenarioAsync(
        Guid customerUserId,
        string? yearMonth,
        CancellationToken cancellationToken);
}

public sealed record SpendingPeriodCoverage(
    string Period,
    DateTimeOffset PeriodStartUtc,
    DateTimeOffset PeriodEndExclusiveUtc,
    int TotalStatementEntriesInPeriod,
    int EvaluatedStatementEntryCount,
    int EvaluatedSpendingTransactionCount,
    int ExcludedOwnAccountTransferCount,
    int ExcludedCreditInflowCount,
    bool IsCompletePeriodCoverage);

public sealed record CategorySpendingBreakdown(
    string Category,
    decimal ActualSpending,
    decimal? BudgetAmount,
    decimal? RemainingAmount,
    bool IsOverBudget,
    int TransactionCount,
    string BudgetStatus = "NoBudgetSet",
    bool IsPartialSpending = false,
    bool IsRemainingAmountProvisional = false);

public sealed record CategorizedSpendingTransaction(
    string TransactionRef,
    string AccountRef,
    string AccountLabel,
    string OperationType,
    decimal Amount,
    string Category,
    DateTimeOffset OccurredOn);

public sealed record MonthlySpendingSummaryResponse(
    string Period,
    DateTimeOffset ObservedAt,
    SpendingPeriodCoverage Coverage,
    decimal TotalSpending,
    decimal UncategorizedSpending,
    decimal TotalBudgeted,
    decimal TotalRemainingAcrossBudgetedCategories,
    decimal ExcludedOwnAccountTransfers,
    IReadOnlyList<CategorySpendingBreakdown> Categories,
    IReadOnlyList<CategorizedSpendingTransaction> SpendingTransactions,
    IReadOnlyList<string> SupportedCategories,
    bool IsPartialSpending = false,
    bool AreRemainingBudgetsProvisional = false,
    string? IncompleteCoverageWarning = null);

public static partial class SpendingCategories
{
    public const string Uncategorized = "Uncategorized";
    public const string Housing = "Housing";
    public const string Groceries = "Groceries";
    public const string Dining = "Dining";
    public const string Utilities = "Utilities";
    public const string Transport = "Transport";
    public const string Healthcare = "Healthcare";
    public const string Entertainment = "Entertainment";
    public const string Shopping = "Shopping";
    public const string Education = "Education";
    public const string Other = "Other";

    public static readonly IReadOnlyList<string> All =
    [
        Uncategorized,
        Housing,
        Groceries,
        Dining,
        Utilities,
        Transport,
        Healthcare,
        Entertainment,
        Shopping,
        Education,
        Other
    ];

    private static readonly HashSet<string> AllowedSet = new(All, StringComparer.Ordinal);

    [GeneratedRegex(@"^(20[2-9][0-9])-(0[1-9]|1[0-2])$", RegexOptions.CultureInvariant)]
    private static partial Regex YearMonthRegex();

    public static bool IsAllowed(string? category)
        => !string.IsNullOrWhiteSpace(category) && AllowedSet.Contains(category);

    public static bool IsBudgetable(string? category)
        => IsAllowed(category) && !string.Equals(category, Uncategorized, StringComparison.Ordinal);

    public static bool TryParseYearMonth(
        string? rawYearMonth,
        out string normalizedYearMonth,
        out DateTimeOffset startUtc,
        out DateTimeOffset endExclusiveUtc)
    {
        normalizedYearMonth = string.Empty;
        startUtc = default;
        endExclusiveUtc = default;

        if (string.IsNullOrWhiteSpace(rawYearMonth))
        {
            return false;
        }

        var trimmed = rawYearMonth.Trim();
        var match = YearMonthRegex().Match(trimmed);
        if (!match.Success)
        {
            return false;
        }

        var year = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        var month = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        normalizedYearMonth = $"{year:D4}-{month:D2}";
        startUtc = new DateTimeOffset(year, month, 1, 0, 0, 0, TimeSpan.Zero);
        endExclusiveUtc = startUtc.AddMonths(1);
        return true;
    }
}
