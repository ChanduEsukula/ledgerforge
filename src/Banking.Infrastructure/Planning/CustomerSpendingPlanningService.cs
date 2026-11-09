using System.Globalization;
using System.Security.Cryptography;
using Banking.Application.Abstractions.Clock;
using Banking.Application.Accounts;
using Banking.Application.Auth;
using Banking.Application.Exceptions;
using Banking.Application.Observability;
using Banking.Application.Planning;
using Banking.Application.Transfers;
using Banking.Domain.Ledger;
using Banking.Infrastructure.Accounts;
using Banking.Infrastructure.Auth;
using Banking.Infrastructure.Demo;
using Banking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Banking.Infrastructure.Planning;

public sealed class CustomerSpendingPlanningService(
    BankingDbContext db,
    IClock clock,
    IAccountService? accounts = null,
    ITransferService? transfers = null,
    OperationContext? operationContext = null) : ICustomerSpendingPlanningService
{
    public const int MaxEvaluatedEntriesPerMonth = 1000;
    private const decimal MaxBudgetAmountUsd = 1_000_000.00m;

    public async Task<MonthlySpendingSummaryResponse> GetMonthlySummaryAsync(
        Guid customerUserId,
        string? yearMonth,
        CancellationToken cancellationToken)
    {
        if (customerUserId == Guid.Empty)
        {
            throw new ArgumentException("Authenticated customer ID is required.", nameof(customerUserId));
        }

        var effectiveMonth = string.IsNullOrWhiteSpace(yearMonth)
            ? clock.UtcNow.UtcDateTime.ToString("yyyy-MM", CultureInfo.InvariantCulture)
            : yearMonth;

        if (!SpendingCategories.TryParseYearMonth(
                effectiveMonth,
                out var normalizedMonth,
                out var startUtc,
                out var endExclusiveUtc))
        {
            throw new ArgumentException("Month must be in YYYY-MM format (for example, 2026-11).", nameof(yearMonth));
        }

        var observedAt = clock.UtcNow;
        var ownedAccounts = await LoadOwnedAccountsAsync(customerUserId, cancellationToken);
        var ownedIds = ownedAccounts.Select(a => a.AccountId).ToArray();
        var ownedById = ownedAccounts.ToDictionary(a => a.AccountId);

        var totalStatementEntriesInPeriod = 0;
        List<Statements.StatementEntryReadModel> evaluatedRows = [];

        if (ownedIds.Length > 0)
        {
            var baseQuery = db.StatementEntriesReadModel.AsNoTracking()
                .Where(e => ownedIds.Contains(e.AccountId)
                    && e.OccurredOn >= startUtc
                    && e.OccurredOn < endExclusiveUtc);

            totalStatementEntriesInPeriod = await baseQuery.CountAsync(cancellationToken);

            evaluatedRows = await baseQuery
                .OrderByDescending(e => e.OccurredOn)
                .ThenByDescending(e => e.Id)
                .Take(MaxEvaluatedEntriesPerMonth)
                .ToListAsync(cancellationToken);
        }

        var isCompleteCoverage = totalStatementEntriesInPeriod <= MaxEvaluatedEntriesPerMonth;

        var evaluatedOpIds = evaluatedRows.Select(r => r.OperationId).Distinct().ToArray();
        var allOwnedLegs = evaluatedOpIds.Length == 0
            ? []
            : await db.StatementEntriesReadModel.AsNoTracking()
                .Where(e => evaluatedOpIds.Contains(e.OperationId) && ownedIds.Contains(e.AccountId))
                .Select(e => new { e.OperationId, e.Direction })
                .ToListAsync(cancellationToken);

        var internalTransferOpIds = allOwnedLegs
            .GroupBy(e => e.OperationId)
            .Where(g => g.Any(e => e.Direction == "Debit") && g.Any(e => e.Direction == "Credit"))
            .Select(g => g.Key)
            .ToHashSet();

        var spendingOpIds = evaluatedRows
            .Where(r => r.Direction == "Debit" && !internalTransferOpIds.Contains(r.OperationId))
            .Select(e => e.OperationId)
            .Distinct()
            .ToArray();

        var categoryMap = spendingOpIds.Length == 0
            ? new Dictionary<Guid, string>()
            : await db.TransactionCategoryAssignments.AsNoTracking()
                .Where(a => a.OwnerUserId == customerUserId && spendingOpIds.Contains(a.OperationId))
                .ToDictionaryAsync(a => a.OperationId, a => a.Category, cancellationToken);

        var budgets = await db.MonthlyCategoryBudgets.AsNoTracking()
            .Where(b => b.OwnerUserId == customerUserId && b.YearMonth == normalizedMonth)
            .ToDictionaryAsync(b => b.Category, b => b.BudgetAmountMinorUnits, StringComparer.Ordinal, cancellationToken);

        return ComputeMonthlySummary(
            normalizedMonth,
            startUtc,
            endExclusiveUtc,
            observedAt,
            ownedById,
            evaluatedRows,
            internalTransferOpIds,
            categoryMap,
            budgets,
            isCompleteCoverage,
            totalStatementEntriesInPeriod);
    }

    public static MonthlySpendingSummaryResponse ComputeMonthlySummary(
        string normalizedMonth,
        DateTimeOffset startUtc,
        DateTimeOffset endExclusiveUtc,
        DateTimeOffset observedAt,
        IReadOnlyDictionary<Guid, (Guid AccountId, string AccountRef, string Label)> ownedById,
        IReadOnlyList<Statements.StatementEntryReadModel> evaluatedRows,
        IReadOnlySet<Guid> internalTransferOpIds,
        IReadOnlyDictionary<Guid, string> categoryMap,
        IReadOnlyDictionary<string, long> budgets,
        bool isCompleteCoverage,
        int? totalStatementEntriesInPeriod = null)
    {
        var exceedsLimit = evaluatedRows.Count > MaxEvaluatedEntriesPerMonth;
        var boundedRows = exceedsLimit
            ? evaluatedRows.Take(MaxEvaluatedEntriesPerMonth).ToList()
            : evaluatedRows;

        var effectiveTotalEntries = totalStatementEntriesInPeriod
            ?? (isCompleteCoverage ? evaluatedRows.Count : Math.Max(evaluatedRows.Count, MaxEvaluatedEntriesPerMonth + 1));

        var effectiveCompleteCoverage = isCompleteCoverage
            && !exceedsLimit
            && effectiveTotalEntries <= MaxEvaluatedEntriesPerMonth;

        var isPartialSpending = !effectiveCompleteCoverage;
        var areRemainingBudgetsProvisional = !effectiveCompleteCoverage;

        long excludedOwnTransferMinorUnits = 0;
        var excludedOwnTransferCount = 0;
        var excludedCreditInflowCount = 0;

        var spendingEntries = new List<Statements.StatementEntryReadModel>();
        foreach (var row in boundedRows)
        {
            if (internalTransferOpIds.Contains(row.OperationId))
            {
                if (row.Direction == "Debit")
                {
                    excludedOwnTransferCount++;
                    excludedOwnTransferMinorUnits += UsdMinorUnits.FromNonNegativeDecimal(row.Amount);
                }

                continue;
            }

            if (row.Direction == "Credit")
            {
                excludedCreditInflowCount++;
                continue;
            }

            if (row.Direction == "Debit")
            {
                spendingEntries.Add(row);
            }
        }

        var spendingByCategoryMinor = new Dictionary<string, long>(StringComparer.Ordinal);
        var countByCategory = new Dictionary<string, int>(StringComparer.Ordinal);
        var categorizedTransactions = new List<CategorizedSpendingTransaction>(spendingEntries.Count);

        long totalSpendingMinor = 0;
        foreach (var entry in spendingEntries)
        {
            // Never infer categories or merchants from free-text descriptions.
            var category = categoryMap.TryGetValue(entry.OperationId, out var assigned)
                && SpendingCategories.IsAllowed(assigned)
                    ? assigned
                    : SpendingCategories.Uncategorized;

            var minor = UsdMinorUnits.FromNonNegativeDecimal(entry.Amount);
            totalSpendingMinor += minor;
            spendingByCategoryMinor[category] = spendingByCategoryMinor.GetValueOrDefault(category) + minor;
            countByCategory[category] = countByCategory.GetValueOrDefault(category) + 1;

            var slot = ownedById[entry.AccountId];
            categorizedTransactions.Add(new CategorizedSpendingTransaction(
                entry.OperationId.ToString("D"),
                slot.AccountRef,
                slot.Label,
                entry.OperationType,
                entry.Amount,
                category,
                entry.OccurredOn));
        }

        var breakdowns = new List<CategorySpendingBreakdown>();
        long totalBudgetedMinor = 0;
        long totalRemainingBudgetedMinor = 0;

        foreach (var category in SpendingCategories.All)
        {
            var actualMinor = spendingByCategoryMinor.GetValueOrDefault(category);
            var txCount = countByCategory.GetValueOrDefault(category);
            var hasBudget = budgets.TryGetValue(category, out var budgetMinor);

            if (category != SpendingCategories.Uncategorized && actualMinor == 0 && !hasBudget)
            {
                continue;
            }

            long? remainingMinor = null;
            var isOverBudget = false;
            if (hasBudget)
            {
                remainingMinor = budgetMinor - actualMinor;
                isOverBudget = remainingMinor.Value < 0;
                totalBudgetedMinor += budgetMinor;
                totalRemainingBudgetedMinor += remainingMinor.Value;
            }

            var budgetStatus = category == SpendingCategories.Uncategorized
                ? "ExplicitUncategorizedBucket"
                : !hasBudget
                    ? "NoBudgetSet"
                    : isOverBudget
                        ? "OverBudget"
                        : !effectiveCompleteCoverage
                            ? "ProvisionalWithinBudget"
                            : "WithinBudget";

            breakdowns.Add(new CategorySpendingBreakdown(
                category,
                UsdMinorUnits.ToDecimal(actualMinor),
                hasBudget ? UsdMinorUnits.ToDecimal(budgetMinor) : null,
                remainingMinor.HasValue ? UsdMinorUnits.ToDecimal(remainingMinor.Value) : null,
                isOverBudget,
                txCount,
                budgetStatus,
                IsPartialSpending: isPartialSpending,
                IsRemainingAmountProvisional: hasBudget && areRemainingBudgetsProvisional));
        }

        var uncategorizedMinor = spendingByCategoryMinor.GetValueOrDefault(SpendingCategories.Uncategorized);
        var coverage = new SpendingPeriodCoverage(
            normalizedMonth,
            startUtc,
            endExclusiveUtc,
            effectiveTotalEntries,
            boundedRows.Count,
            spendingEntries.Count,
            excludedOwnTransferCount,
            excludedCreditInflowCount,
            effectiveCompleteCoverage);

        var incompleteWarning = effectiveCompleteCoverage
            ? null
            : $"Incomplete month coverage: evaluated the {boundedRows.Count} most recent statement entries out of {effectiveTotalEntries} in {normalizedMonth}. Spending totals are partial and remaining budget amounts are provisional.";

        return new MonthlySpendingSummaryResponse(
            normalizedMonth,
            observedAt,
            coverage,
            UsdMinorUnits.ToDecimal(totalSpendingMinor),
            UsdMinorUnits.ToDecimal(uncategorizedMinor),
            UsdMinorUnits.ToDecimal(totalBudgetedMinor),
            UsdMinorUnits.ToDecimal(totalRemainingBudgetedMinor),
            UsdMinorUnits.ToDecimal(excludedOwnTransferMinorUnits),
            breakdowns,
            categorizedTransactions,
            SpendingCategories.All,
            IsPartialSpending: isPartialSpending,
            AreRemainingBudgetsProvisional: areRemainingBudgetsProvisional,
            IncompleteCoverageWarning: incompleteWarning);
    }

    public async Task<MonthlySpendingSummaryResponse> UpsertMonthlyBudgetAsync(
        Guid customerUserId,
        string yearMonth,
        string category,
        decimal budgetAmount,
        CancellationToken cancellationToken)
    {
        if (customerUserId == Guid.Empty)
        {
            throw new ArgumentException("Authenticated customer ID is required.", nameof(customerUserId));
        }

        if (!SpendingCategories.TryParseYearMonth(yearMonth, out var normalizedMonth, out _, out _))
        {
            throw new ArgumentException("Month must be in YYYY-MM format (for example, 2026-11).", nameof(yearMonth));
        }

        if (!SpendingCategories.IsBudgetable(category))
        {
            throw new ArgumentException("Category must be a budgetable spending category (excluding Uncategorized).", nameof(category));
        }

        if (budgetAmount < 0m || budgetAmount > MaxBudgetAmountUsd)
        {
            throw new ArgumentException("Budget amount must be between 0.00 and 1,000,000.00 USD.", nameof(budgetAmount));
        }

        long budgetMinorUnits;
        try
        {
            budgetMinorUnits = UsdMinorUnits.FromNonNegativeDecimal(budgetAmount);
        }
        catch (InvalidOperationException ex)
        {
            throw new ArgumentException(ex.Message, nameof(budgetAmount));
        }

        var existing = await db.MonthlyCategoryBudgets
            .SingleOrDefaultAsync(
                b => b.OwnerUserId == customerUserId
                    && b.YearMonth == normalizedMonth
                    && b.Category == category,
                cancellationToken);

        if (budgetMinorUnits == 0)
        {
            if (existing is not null)
            {
                db.MonthlyCategoryBudgets.Remove(existing);
                await db.SaveChangesAsync(cancellationToken);
            }
        }
        else if (existing is null)
        {
            db.MonthlyCategoryBudgets.Add(new MonthlyCategoryBudgetRecord
            {
                Id = Guid.NewGuid(),
                OwnerUserId = customerUserId,
                YearMonth = normalizedMonth,
                Category = category,
                BudgetAmountMinorUnits = budgetMinorUnits,
                UpdatedAt = clock.UtcNow
            });
            await db.SaveChangesAsync(cancellationToken);
        }
        else
        {
            existing.BudgetAmountMinorUnits = budgetMinorUnits;
            existing.UpdatedAt = clock.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
        }

        return await GetMonthlySummaryAsync(customerUserId, normalizedMonth, cancellationToken);
    }

    public async Task<MonthlySpendingSummaryResponse> AssignTransactionCategoryAsync(
        Guid customerUserId,
        Guid operationId,
        string category,
        string? summaryYearMonth,
        CancellationToken cancellationToken)
    {
        if (customerUserId == Guid.Empty)
        {
            throw new ArgumentException("Authenticated customer ID is required.", nameof(customerUserId));
        }

        if (operationId == Guid.Empty)
        {
            throw new ArgumentException("A valid transaction operation ID is required.", nameof(operationId));
        }

        if (!SpendingCategories.IsAllowed(category))
        {
            throw new ArgumentException("Unsupported spending category.", nameof(category));
        }

        var ownedIds = await db.AccountsReadModel.AsNoTracking()
            .Where(a => a.OwnerUserId == customerUserId)
            .Select(a => a.Id)
            .ToArrayAsync(cancellationToken);

        var legs = ownedIds.Length == 0
            ? []
            : await db.StatementEntriesReadModel.AsNoTracking()
                .Where(e => e.OperationId == operationId && ownedIds.Contains(e.AccountId))
                .ToListAsync(cancellationToken);

        if (legs.Count == 0)
        {
            throw new NotFoundException("Transaction was not found in your owned accounts.");
        }

        var hasDebit = legs.Any(l => l.Direction == "Debit");
        var hasCredit = legs.Any(l => l.Direction == "Credit");
        if (hasDebit && hasCredit)
        {
            throw new ArgumentException(
                "Transfers between your own accounts are not spending and cannot be assigned a spending category.",
                nameof(operationId));
        }

        if (!hasDebit)
        {
            throw new ArgumentException(
                "Deposits and incoming credits are not spending and cannot be assigned a spending category.",
                nameof(operationId));
        }

        var debitLeg = legs.First(l => l.Direction == "Debit");
        var existing = await db.TransactionCategoryAssignments
            .SingleOrDefaultAsync(
                a => a.OwnerUserId == customerUserId && a.OperationId == operationId,
                cancellationToken);

        // Persist explicit customer choices—including "Uncategorized"—as a record so that
        // scenario reloads (SeedDefaultTransactionCategoryIfUnsetAsync) distinguish
        // never-initialized transactions from an explicit customer Uncategorized selection.
        if (existing is null)
        {
            db.TransactionCategoryAssignments.Add(new TransactionCategoryAssignmentRecord
            {
                Id = Guid.NewGuid(),
                OwnerUserId = customerUserId,
                OperationId = operationId,
                Category = category,
                UpdatedAt = clock.UtcNow
            });
            await db.SaveChangesAsync(cancellationToken);
        }
        else
        {
            existing.Category = category;
            existing.UpdatedAt = clock.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
        }

        var targetMonth = string.IsNullOrWhiteSpace(summaryYearMonth)
            ? debitLeg.OccurredOn.UtcDateTime.ToString("yyyy-MM", CultureInfo.InvariantCulture)
            : summaryYearMonth;

        return await GetMonthlySummaryAsync(customerUserId, targetMonth, cancellationToken);
    }

    public async Task<MonthlySpendingSummaryResponse> LoadFictionalSpendingScenarioAsync(
        Guid customerUserId,
        string? yearMonth,
        CancellationToken cancellationToken)
    {
        if (customerUserId == Guid.Empty)
        {
            throw new ArgumentException("Authenticated customer ID is required.", nameof(customerUserId));
        }

        if (accounts is null || transfers is null)
        {
            throw new InvalidOperationException("Financial services are required to provision the fictional spending scenario.");
        }

        var normalizedMonth = NormalizeAndValidateCurrentUtcScenarioMonth(yearMonth, clock.UtcNow);

        var demoSession = await db.DemoSessions.AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == customerUserId, cancellationToken);
        var checkingAccount = demoSession is null
            ? null
            : await db.AccountsReadModel.AsNoTracking()
                .SingleOrDefaultAsync(
                    a => a.Id == demoSession.CheckingAccountId && a.OwnerUserId == customerUserId,
                    cancellationToken);
        var savingsAccount = demoSession is null
            ? null
            : await db.AccountsReadModel.AsNoTracking()
                .SingleOrDefaultAsync(
                    a => a.Id == demoSession.SavingsAccountId && a.OwnerUserId == customerUserId,
                    cancellationToken);

        ValidateScenarioDemoSessionAndAccounts(
            demoSession,
            clock.UtcNow,
            customerUserId,
            checkingAccount,
            savingsAccount);

        var capturedCorrelationId = operationContext?.CorrelationId;
        var capturedOperationId = operationContext?.OperationId;

        try
        {
            var counterpartyAccountId = await EnsurePrivateFictionalCounterpartyAccountAsync(customerUserId, cancellationToken);

            // 1. Own-account transfer (Checking -> Savings): 50.00 USD (excluded from spending)
            await transfers.TransferAsync(
                new TransferMoneyCommand(
                    checkingAccount!.Id,
                    savingsAccount!.Id,
                    50.00m,
                    "Fictional demo own-account transfer to savings",
                    $"fictional-scenario-own-transfer-{customerUserId:N}-{normalizedMonth}",
                    customerUserId,
                    UserRoles.Customer),
                cancellationToken);

            // 2. Outgoing fictional Groceries purchases: 60.00 USD + 35.00 USD = 95.00 USD
            var groc1 = await transfers.TransferAsync(
                new TransferMoneyCommand(
                    checkingAccount.Id,
                    counterpartyAccountId,
                    60.00m,
                    "Fictional demo market purchase #1 (unverified memo)",
                    $"fictional-scenario-groceries-1-{customerUserId:N}-{normalizedMonth}",
                    customerUserId,
                    UserRoles.Customer),
                cancellationToken);

            var groc2 = await transfers.TransferAsync(
                new TransferMoneyCommand(
                    checkingAccount.Id,
                    counterpartyAccountId,
                    35.00m,
                    "Fictional demo market purchase #2 (unverified memo)",
                    $"fictional-scenario-groceries-2-{customerUserId:N}-{normalizedMonth}",
                    customerUserId,
                    UserRoles.Customer),
                cancellationToken);

            // 3. Outgoing fictional Dining purchase: 42.00 USD
            var dining1 = await transfers.TransferAsync(
                new TransferMoneyCommand(
                    checkingAccount.Id,
                    counterpartyAccountId,
                    42.00m,
                    "Fictional demo bistro dinner (unverified memo)",
                    $"fictional-scenario-dining-1-{customerUserId:N}-{normalizedMonth}",
                    customerUserId,
                    UserRoles.Customer),
                cancellationToken);

            // 4. Outgoing fictional Uncategorized purchase: 18.00 USD
            var uncat1 = await transfers.TransferAsync(
                new TransferMoneyCommand(
                    checkingAccount.Id,
                    counterpartyAccountId,
                    18.00m,
                    "Fictional demo corner cafe memo (left uncategorized)",
                    $"fictional-scenario-uncat-1-{customerUserId:N}-{normalizedMonth}",
                    customerUserId,
                    UserRoles.Customer),
                cancellationToken);

            await SeedDefaultTransactionCategoryIfUnsetAsync(customerUserId, groc1.TransferId, SpendingCategories.Groceries, cancellationToken);
            await SeedDefaultTransactionCategoryIfUnsetAsync(customerUserId, groc2.TransferId, SpendingCategories.Groceries, cancellationToken);
            await SeedDefaultTransactionCategoryIfUnsetAsync(customerUserId, dining1.TransferId, SpendingCategories.Dining, cancellationToken);

            await SeedDefaultMonthlyBudgetIfUnsetAsync(customerUserId, normalizedMonth, SpendingCategories.Groceries, 150.00m, cancellationToken);
            await SeedDefaultMonthlyBudgetIfUnsetAsync(customerUserId, normalizedMonth, SpendingCategories.Dining, 80.00m, cancellationToken);

            return await GetMonthlySummaryAsync(customerUserId, normalizedMonth, cancellationToken);
        }
        finally
        {
            if (operationContext is not null && capturedCorrelationId.HasValue)
            {
                operationContext.SetOperation(capturedOperationId, capturedCorrelationId.Value);
            }
        }
    }

    public static string NormalizeAndValidateCurrentUtcScenarioMonth(string? yearMonth, DateTimeOffset nowUtc)
    {
        var currentUtcMonth = nowUtc.UtcDateTime.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        if (string.IsNullOrWhiteSpace(yearMonth))
        {
            return currentUtcMonth;
        }

        if (!SpendingCategories.TryParseYearMonth(yearMonth, out var normalizedMonth, out _, out _))
        {
            throw new ArgumentException("Month must be in YYYY-MM format (for example, 2026-11).", nameof(yearMonth));
        }

        if (!string.Equals(normalizedMonth, currentUtcMonth, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"Fictional spending scenario can only be loaded for the current UTC month ({currentUtcMonth}).",
                nameof(yearMonth));
        }

        return normalizedMonth;
    }

    public static void ValidateScenarioDemoSessionAndAccounts(
        DemoSessionRecord? demoSession,
        DateTimeOffset nowUtc,
        Guid customerUserId,
        AccountReadModel? checkingAccount,
        AccountReadModel? savingsAccount)
    {
        if (demoSession is null || demoSession.Id != customerUserId || demoSession.ExpiresAt <= nowUtc)
        {
            throw new ForbiddenException("Fictional spending scenario provisioning requires an active, unexpired demo session.");
        }

        if (checkingAccount is null
            || savingsAccount is null
            || checkingAccount.Id != demoSession.CheckingAccountId
            || savingsAccount.Id != demoSession.SavingsAccountId
            || checkingAccount.OwnerUserId != customerUserId
            || savingsAccount.OwnerUserId != customerUserId)
        {
            throw new ForbiddenException("Demo session provisioned checking and savings accounts are required.");
        }
    }

    private async Task<Guid> EnsurePrivateFictionalCounterpartyAccountAsync(
        Guid customerUserId,
        CancellationToken cancellationToken)
    {
        var email = $"fictional-counterparty-{customerUserId:N}@ledgerforge.invalid";
        var existingUser = await db.Users.AsNoTracking()
            .SingleOrDefaultAsync(u => u.NormalizedEmail == email, cancellationToken);

        Guid counterpartyUserId;
        if (existingUser is null)
        {
            counterpartyUserId = Guid.NewGuid();
            db.Users.Add(new UserRecord
            {
                Id = counterpartyUserId,
                Email = email,
                NormalizedEmail = email,
                PasswordHash = $"disabled-fictional-counterparty:{Convert.ToHexString(RandomNumberGenerator.GetBytes(32))}",
                Role = UserRoles.Customer,
                CreatedAt = clock.UtcNow
            });

            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                // In case of concurrent creation, detach failed entity and re-query
                db.ChangeTracker.Clear();
                var racedUser = await db.Users.AsNoTracking()
                    .SingleAsync(u => u.NormalizedEmail == email, cancellationToken);
                counterpartyUserId = racedUser.Id;
            }
        }
        else
        {
            counterpartyUserId = existingUser.Id;
        }

        var existingAccount = await db.AccountsReadModel.AsNoTracking()
            .Where(a => a.OwnerUserId == counterpartyUserId)
            .OrderBy(a => a.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (existingAccount is not null)
        {
            return existingAccount.Id;
        }

        try
        {
            var opened = await accounts!.OpenAsync(
                new OpenAccountCommand(counterpartyUserId, UserRoles.Customer),
                cancellationToken);
            return opened.AccountId;
        }
        catch (Exception)
        {
            // If concurrent request opened the account, re-query
            var racedAccount = await db.AccountsReadModel.AsNoTracking()
                .Where(a => a.OwnerUserId == counterpartyUserId)
                .OrderBy(a => a.CreatedAt)
                .FirstOrDefaultAsync(cancellationToken);

            if (racedAccount is not null)
            {
                return racedAccount.Id;
            }

            throw;
        }
    }

    private async Task SeedDefaultTransactionCategoryIfUnsetAsync(
        Guid customerUserId,
        Guid operationId,
        string category,
        CancellationToken cancellationToken)
    {
        var existing = await db.TransactionCategoryAssignments
            .SingleOrDefaultAsync(
                a => a.OwnerUserId == customerUserId && a.OperationId == operationId,
                cancellationToken);

        if (existing is not null)
        {
            return;
        }

        db.TransactionCategoryAssignments.Add(new TransactionCategoryAssignmentRecord
        {
            Id = Guid.NewGuid(),
            OwnerUserId = customerUserId,
            OperationId = operationId,
            Category = category,
            UpdatedAt = clock.UtcNow
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Concurrent seed lost race; keep winner
            db.ChangeTracker.Clear();
        }
    }

    private async Task SeedDefaultMonthlyBudgetIfUnsetAsync(
        Guid customerUserId,
        string normalizedMonth,
        string category,
        decimal defaultBudgetAmount,
        CancellationToken cancellationToken)
    {
        var existing = await db.MonthlyCategoryBudgets
            .SingleOrDefaultAsync(
                b => b.OwnerUserId == customerUserId
                    && b.YearMonth == normalizedMonth
                    && b.Category == category,
                cancellationToken);

        if (existing is not null)
        {
            return;
        }

        var budgetMinorUnits = UsdMinorUnits.FromNonNegativeDecimal(defaultBudgetAmount);
        db.MonthlyCategoryBudgets.Add(new MonthlyCategoryBudgetRecord
        {
            Id = Guid.NewGuid(),
            OwnerUserId = customerUserId,
            YearMonth = normalizedMonth,
            Category = category,
            BudgetAmountMinorUnits = budgetMinorUnits,
            UpdatedAt = clock.UtcNow
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Concurrent seed lost race; keep winner
            db.ChangeTracker.Clear();
        }
    }

    private async Task<IReadOnlyList<(Guid AccountId, string AccountRef, string Label)>> LoadOwnedAccountsAsync(
        Guid customerUserId,
        CancellationToken cancellationToken)
    {
        var ownedAccounts = await db.AccountsReadModel.AsNoTracking()
            .Where(a => a.OwnerUserId == customerUserId)
            .OrderBy(a => a.CreatedAt)
            .ThenBy(a => a.Id)
            .Select(a => new { a.Id })
            .ToListAsync(cancellationToken);

        var demoSession = await db.DemoSessions.AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == customerUserId, cancellationToken);

        var result = new List<(Guid, string, string)>(ownedAccounts.Count);
        for (var i = 0; i < ownedAccounts.Count; i++)
        {
            var id = ownedAccounts[i].Id;
            var accountRef = $"acct_{i + 1}";
            var label = demoSession is not null
                ? id == demoSession.CheckingAccountId
                    ? "Demo Checking"
                    : id == demoSession.SavingsAccountId
                        ? "Demo Savings"
                        : $"Account {i + 1}"
                : $"Account {i + 1}";
            result.Add((id, accountRef, label));
        }

        return result;
    }
}
