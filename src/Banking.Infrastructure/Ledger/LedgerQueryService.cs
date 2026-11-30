using System.Data;
using Banking.Application.Abstractions.Clock;
using Banking.Application.Auth;
using Banking.Application.Exceptions;
using Banking.Application.Ledger;
using Banking.Application.Observability;
using Banking.Domain.Accounts;
using Banking.Domain.Ledger;
using Banking.Infrastructure.Persistence;
using Banking.Infrastructure.Persistence.EventStore;
using Microsoft.EntityFrameworkCore;

namespace Banking.Infrastructure.Ledger;

internal sealed class LedgerQueryService(
    BankingDbContext dbContext,
    IClock clock) : ILedgerQueryService
{
    public async Task<PagedLedgerAccountEntriesResponse> GetAccountEntriesAsync(
        GetLedgerAccountEntriesQuery query,
        CancellationToken cancellationToken = default)
    {
        var page = Math.Max(query.Page, 1);
        var pageSize = Math.Clamp(query.PageSize, 1, 100);
        PageRequest.Validate(page, pageSize);
        if (query.From > query.To) throw new ArgumentException("from must be before to.");

        await using var transaction = dbContext.Database.CurrentTransaction is null
            ? await dbContext.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken)
            : null;

        var account = await dbContext.AccountsReadModel
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == query.AccountId, cancellationToken)
            ?? throw new NotFoundException("Account was not found.");

        if (query.RequesterRole != UserRoles.Admin && account.OwnerUserId != query.RequesterUserId)
        {
            throw new ForbiddenException("Customers can access only their own ledger entries.");
        }

        var ledgerAccount = await dbContext.LedgerAccounts
            .AsNoTracking()
            .SingleOrDefaultAsync(
                candidate => candidate.BankingAccountId == query.AccountId,
                cancellationToken)
            ?? throw new NotFoundException("Ledger account mapping was not found.");

        var netBalanceMinorUnits = await dbContext.JournalPostings
            .AsNoTracking()
            .Where(posting => posting.LedgerAccountId == ledgerAccount.Id)
            .SumAsync(posting => (long?)(posting.Direction == nameof(PostingDirection.Credit)
                ? posting.AmountMinorUnits
                : -posting.AmountMinorUnits), cancellationToken) ?? 0L;

        var filteredQuery =
            from posting in dbContext.JournalPostings.AsNoTracking()
            join entry in dbContext.JournalEntries.AsNoTracking()
                on posting.JournalEntryId equals entry.Id
            where posting.LedgerAccountId == ledgerAccount.Id
                && (query.From == null || entry.OccurredOn >= query.From)
                && (query.To == null || entry.OccurredOn <= query.To)
            orderby entry.OccurredOn descending, entry.Id descending, posting.Id descending
            select new
            {
                PostingId = posting.Id,
                JournalEntryId = entry.Id,
                entry.OperationType,
                entry.OperationId,
                posting.Direction,
                posting.AmountMinorUnits,
                posting.Currency,
                entry.OccurredOn
            };

        var totalEntries = await filteredQuery.CountAsync(cancellationToken);

        var rows = await filteredQuery
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        var entries = rows
            .Select(row => new LedgerAccountEntryResponse(
                row.PostingId,
                row.JournalEntryId,
                row.OperationType,
                row.OperationId,
                row.Direction,
                row.AmountMinorUnits,
                UsdMinorUnits.ToDecimal(row.AmountMinorUnits),
                row.Currency,
                row.OccurredOn))
            .ToArray();

        return new PagedLedgerAccountEntriesResponse(
            query.AccountId,
            ledgerAccount.Id,
            ledgerAccount.AccountType,
            ledgerAccount.Currency,
            netBalanceMinorUnits,
            UsdMinorUnits.ToDecimal(netBalanceMinorUnits),
            page,
            pageSize,
            totalEntries,
            entries);
    }

    public async Task<JournalEntryResponse> GetJournalEntryByIdAsync(
        GetJournalEntryByIdQuery query,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = dbContext.Database.CurrentTransaction is null
            ? await dbContext.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken)
            : null;

        var journalEntry = await dbContext.JournalEntries
            .AsNoTracking()
            .SingleOrDefaultAsync(entry => entry.Id == query.JournalEntryId, cancellationToken)
            ?? throw new NotFoundException("Journal entry was not found.");

        var postings = await (
            from posting in dbContext.JournalPostings.AsNoTracking()
            join ledgerAccount in dbContext.LedgerAccounts.AsNoTracking()
                on posting.LedgerAccountId equals ledgerAccount.Id
            where posting.JournalEntryId == journalEntry.Id
            orderby posting.Direction descending, posting.Id
            select new
            {
                PostingId = posting.Id,
                posting.LedgerAccountId,
                ledgerAccount.BankingAccountId,
                ledgerAccount.AccountType,
                posting.Direction,
                posting.AmountMinorUnits,
                posting.Currency
            })
            .ToListAsync(cancellationToken);

        if (query.RequesterRole != UserRoles.Admin)
        {
            var involvedBankingAccountIds = postings
                .Where(posting => posting.BankingAccountId.HasValue)
                .Select(posting => posting.BankingAccountId!.Value)
                .Distinct()
                .ToArray();

            var ownsInvolvedAccount = involvedBankingAccountIds.Length > 0
                && await dbContext.AccountsReadModel
                    .AsNoTracking()
                    .AnyAsync(
                        account => involvedBankingAccountIds.Contains(account.Id)
                            && account.OwnerUserId == query.RequesterUserId,
                        cancellationToken);

            if (!ownsInvolvedAccount)
            {
                throw new ForbiddenException(
                    "Customers can access only journal entries involving their own accounts.");
            }
        }

        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        var totalDebitsMinorUnits = postings
            .Where(posting => posting.Direction == nameof(PostingDirection.Debit))
            .Sum(posting => posting.AmountMinorUnits);

        var totalCreditsMinorUnits = postings
            .Where(posting => posting.Direction == nameof(PostingDirection.Credit))
            .Sum(posting => posting.AmountMinorUnits);

        var distinctAccounts = postings
            .Select(posting => posting.LedgerAccountId)
            .Distinct()
            .Count();

        var isBalanced = postings.Count >= 2
            && distinctAccounts >= 2
            && totalDebitsMinorUnits > 0
            && totalDebitsMinorUnits == totalCreditsMinorUnits;

        var postingResponses = postings
            .Select(posting => new JournalPostingResponse(
                posting.PostingId,
                posting.LedgerAccountId,
                posting.BankingAccountId,
                posting.AccountType,
                posting.Direction,
                posting.AmountMinorUnits,
                UsdMinorUnits.ToDecimal(posting.AmountMinorUnits),
                posting.Currency))
            .ToArray();

        return new JournalEntryResponse(
            journalEntry.Id,
            journalEntry.OperationType,
            journalEntry.OperationId,
            journalEntry.Currency,
            totalDebitsMinorUnits,
            totalCreditsMinorUnits,
            UsdMinorUnits.ToDecimal(totalDebitsMinorUnits),
            UsdMinorUnits.ToDecimal(totalCreditsMinorUnits),
            isBalanced,
            journalEntry.OccurredOn,
            postingResponses);
    }

    public async Task<LedgerReconciliationReport> VerifyReconciliationAsync(
        CancellationToken cancellationToken = default)
    {
        await using var transaction = dbContext.Database.CurrentTransaction is null
            ? await dbContext.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken)
            : null;

        var accounts = await dbContext.AccountsReadModel
            .AsNoTracking()
            .OrderBy(account => account.Id)
            .ToListAsync(cancellationToken);

        var ledgerAccounts = await dbContext.LedgerAccounts
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var journalEntries = await dbContext.JournalEntries
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var journalPostings = await dbContext.JournalPostings
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var transfers = await dbContext.TransfersReadModel.AsNoTracking().ToListAsync(cancellationToken);
        var statements = await dbContext.StatementEntriesReadModel.AsNoTracking().ToListAsync(cancellationToken);
        var bankingIds = ledgerAccounts.ToDictionary(x => x.Id, x => x.BankingAccountId);
        var operationDiscrepancies = OperationReconciliation.Compare(
            transfers.Select(x => new OperationReconciliation.Transfer(x.Id, x.SourceAccountId, x.DestinationAccountId, x.Amount, x.Status)),
            journalEntries.Select(x => new OperationReconciliation.Entry(x.Id, x.OperationType, x.OperationId)),
            journalPostings.Select(x => new OperationReconciliation.Posting(x.JournalEntryId, bankingIds.GetValueOrDefault(x.LedgerAccountId), x.Direction, x.AmountMinorUnits, x.Currency)),
            statements.Select(x => new OperationReconciliation.Statement(x.OperationId, x.OperationType, x.AccountId, x.Direction, x.Amount)));

        var totalDebitsMinorUnits = journalPostings
            .Where(posting => posting.Direction == nameof(PostingDirection.Debit))
            .Sum(posting => posting.AmountMinorUnits);

        var totalCreditsMinorUnits = journalPostings
            .Where(posting => posting.Direction == nameof(PostingDirection.Credit))
            .Sum(posting => posting.AmountMinorUnits);

        var postingsByJournalId = journalPostings
            .GroupBy(posting => posting.JournalEntryId)
            .ToDictionary(group => group.Key, group => group.ToArray());

        var unbalancedJournalEntries = 0;
        foreach (var entry in journalEntries)
        {
            if (!postingsByJournalId.TryGetValue(entry.Id, out var entryPostings))
            {
                unbalancedJournalEntries++;
                continue;
            }

            var entryDebits = entryPostings
                .Where(posting => posting.Direction == nameof(PostingDirection.Debit))
                .Sum(posting => posting.AmountMinorUnits);
            var entryCredits = entryPostings
                .Where(posting => posting.Direction == nameof(PostingDirection.Credit))
                .Sum(posting => posting.AmountMinorUnits);
            var distinctLedgerAccounts = entryPostings
                .Select(posting => posting.LedgerAccountId)
                .Distinct()
                .Count();

            if (entryPostings.Length < 2
                || distinctLedgerAccounts < 2
                || entryDebits <= 0
                || entryCredits <= 0
                || entryDebits != entryCredits)
            {
                unbalancedJournalEntries++;
            }
        }

        var assetLedgerAccountIds = ledgerAccounts
            .Where(account => account.AccountType == nameof(LedgerAccountType.Asset))
            .Select(account => account.Id)
            .ToHashSet();

        var liabilityLedgerAccountsByBankingId = ledgerAccounts
            .Where(account =>
                account.AccountType == nameof(LedgerAccountType.Liability)
                && account.BankingAccountId.HasValue)
            .ToDictionary(account => account.BankingAccountId!.Value, account => account);

        var liabilityLedgerAccountIds = liabilityLedgerAccountsByBankingId.Values
            .Select(account => account.Id)
            .ToHashSet();

        var clearingAssetNetDebitMinorUnits = journalPostings
            .Where(posting => assetLedgerAccountIds.Contains(posting.LedgerAccountId))
            .Sum(posting =>
                posting.Direction == nameof(PostingDirection.Debit)
                    ? posting.AmountMinorUnits
                    : -posting.AmountMinorUnits);

        var customerLiabilityNetCreditMinorUnits = journalPostings
            .Where(posting => liabilityLedgerAccountIds.Contains(posting.LedgerAccountId))
            .Sum(posting =>
                posting.Direction == nameof(PostingDirection.Credit)
                    ? posting.AmountMinorUnits
                    : -posting.AmountMinorUnits);

        var customerLedgerBalancesByAccountId = journalPostings
            .Where(posting => liabilityLedgerAccountIds.Contains(posting.LedgerAccountId))
            .GroupBy(posting => posting.LedgerAccountId)
            .ToDictionary(
                group => group.Key,
                group => group.Sum(posting =>
                    posting.Direction == nameof(PostingDirection.Credit)
                        ? posting.AmountMinorUnits
                        : -posting.AmountMinorUnits));

        var discrepancies = new List<LedgerAccountBalanceDiscrepancy>();
        var reconciledAccountsCount = 0;
        var streamRecords = await dbContext.EventStore.AsNoTracking().Where(x => x.AggregateType == "Account")
            .OrderBy(x => x.AggregateId).ThenBy(x => x.AggregateVersion).ToListAsync(cancellationToken);
        var streams = streamRecords.ToLookup(x => x.AggregateId);

        foreach (var account in accounts)
        {
            var projectionBalanceMinorUnits = UsdMinorUnits.FromNonNegativeDecimal(account.Balance);
            var envelopes = streams[account.Id].Select(PostgresEventStore.ToEnvelope).ToArray();

            long eventStreamBalanceMinorUnits = -1;
            var eventStreamMatchesProjection = false;

            if (envelopes.Length > 0)
            {
                var rehydrated = Account.Rehydrate(envelopes.Select(envelope => envelope.Event));
                eventStreamBalanceMinorUnits = UsdMinorUnits.FromNonNegativeDecimal(rehydrated.Balance.Amount);
                eventStreamMatchesProjection =
                    eventStreamBalanceMinorUnits == projectionBalanceMinorUnits
                    && rehydrated.Version == account.Version
                    && string.Equals(rehydrated.Status.ToString(), account.Status, StringComparison.Ordinal);
            }

            if (!liabilityLedgerAccountsByBankingId.TryGetValue(account.Id, out var mappedLedgerAccount))
            {
                discrepancies.Add(new LedgerAccountBalanceDiscrepancy(
                    account.Id,
                    null,
                    projectionBalanceMinorUnits,
                    eventStreamBalanceMinorUnits,
                    0L,
                    "Missing Liability ledger account mapping."));
                continue;
            }

            var ledgerBalanceMinorUnits = customerLedgerBalancesByAccountId.GetValueOrDefault(
                mappedLedgerAccount.Id,
                0L);

            if (projectionBalanceMinorUnits != ledgerBalanceMinorUnits || !eventStreamMatchesProjection)
            {
                discrepancies.Add(new LedgerAccountBalanceDiscrepancy(
                    account.Id,
                    mappedLedgerAccount.Id,
                    projectionBalanceMinorUnits,
                    eventStreamBalanceMinorUnits,
                    ledgerBalanceMinorUnits,
                    "Balance or state mismatch across projection, event store, and double-entry postings."));
                continue;
            }

            reconciledAccountsCount++;
        }

        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        var isTrialBalanceBalanced =
            unbalancedJournalEntries == 0
            && totalDebitsMinorUnits == totalCreditsMinorUnits;

        var isClearingBalancedWithCustomerLiabilities =
            clearingAssetNetDebitMinorUnits == customerLiabilityNetCreditMinorUnits;

        var allCustomerAccountsReconciled =
            discrepancies.Count == 0
            && reconciledAccountsCount == accounts.Count;

        var isFullyReconciled =
            isTrialBalanceBalanced
            && isClearingBalancedWithCustomerLiabilities
            && allCustomerAccountsReconciled
            && operationDiscrepancies.Count == 0;

        return new LedgerReconciliationReport(
            "USD",
            journalEntries.Count,
            journalPostings.Count,
            unbalancedJournalEntries,
            totalDebitsMinorUnits,
            totalCreditsMinorUnits,
            UsdMinorUnits.ToDecimal(totalDebitsMinorUnits),
            UsdMinorUnits.ToDecimal(totalCreditsMinorUnits),
            clearingAssetNetDebitMinorUnits,
            UsdMinorUnits.ToDecimal(clearingAssetNetDebitMinorUnits),
            customerLiabilityNetCreditMinorUnits,
            UsdMinorUnits.ToDecimal(customerLiabilityNetCreditMinorUnits),
            accounts.Count,
            reconciledAccountsCount,
            isTrialBalanceBalanced,
            isClearingBalancedWithCustomerLiabilities,
            allCustomerAccountsReconciled,
            isFullyReconciled,
            clock.UtcNow,
            discrepancies)
        { OperationDiscrepancies = operationDiscrepancies };
    }
}
