using Banking.Application.Observability;
using Banking.Domain.Ledger;
using Banking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Banking.Infrastructure.Ledger;

internal sealed class LedgerPoster(BankingDbContext dbContext, OperationContext operationContext)
{
    private const string DepositOperationType = "Deposit";
    private const string TransferOperationType = "Transfer";

    public void AddCustomerAccount(Guid bankingAccountId, DateTimeOffset createdAt)
    {
        var ledgerAccount = LedgerAccount.ForCustomer(Guid.NewGuid(), bankingAccountId);

        dbContext.LedgerAccounts.Add(new LedgerAccountRecord
        {
            Id = ledgerAccount.Id,
            BankingAccountId = ledgerAccount.BankingAccountId,
            AccountType = ledgerAccount.AccountType.ToString(),
            Currency = ledgerAccount.Currency,
            CreatedAt = createdAt
        });
    }

    public async Task StageDepositJournalAsync(
        Guid operationId,
        Guid bankingAccountId,
        decimal amount,
        DateTimeOffset occurredOn,
        CancellationToken cancellationToken)
    {
        using var activity = operationContext.StartActivity("ledger.post");
        if (dbContext.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Ledger journal posting requires a caller-owned transaction.");
        }

        var clearingLedgerAccountId = await EnsureSimulatedClearingAccountAsync(occurredOn, cancellationToken);

        var customerLedgerAccountId = await dbContext.LedgerAccounts
            .AsNoTracking()
            .Where(account => account.BankingAccountId == bankingAccountId)
            .Select(account => (Guid?)account.Id)
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException(
                $"Customer ledger account mapping was not found for banking account '{bankingAccountId}'.");

        var journalEntry = JournalEntry.Create(
            Guid.NewGuid(),
            [
                new JournalPosting(clearingLedgerAccountId, PostingDirection.Debit, amount, "USD"),
                new JournalPosting(customerLedgerAccountId, PostingDirection.Credit, amount, "USD")
            ]);

        dbContext.JournalEntries.Add(new JournalEntryRecord
        {
            Id = journalEntry.Id,
            OperationType = DepositOperationType,
            OperationId = operationId,
            Currency = "USD",
            OccurredOn = occurredOn
        });

        foreach (var posting in journalEntry.Postings)
        {
            dbContext.JournalPostings.Add(new JournalPostingRecord
            {
                Id = Guid.NewGuid(),
                JournalEntryId = journalEntry.Id,
                LedgerAccountId = posting.AccountId,
                Direction = posting.Direction.ToString(),
                AmountMinorUnits = UsdMinorUnits.FromDecimal(posting.Amount),
                Currency = posting.Currency
            });
        }
    }

    public async Task StageTransferJournalAsync(
        Guid transferId,
        Guid sourceBankingAccountId,
        Guid destinationBankingAccountId,
        decimal amount,
        DateTimeOffset occurredOn,
        CancellationToken cancellationToken)
    {
        using var activity = operationContext.StartActivity("ledger.post");
        if (dbContext.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Ledger journal posting requires a caller-owned transaction.");
        }

        var mappedAccounts = await dbContext.LedgerAccounts
            .AsNoTracking()
            .Where(account =>
                account.BankingAccountId == sourceBankingAccountId
                || account.BankingAccountId == destinationBankingAccountId)
            .Select(account => new { account.BankingAccountId, account.Id })
            .ToListAsync(cancellationToken);

        var sourceLedgerAccountId = mappedAccounts
            .SingleOrDefault(account => account.BankingAccountId == sourceBankingAccountId)?.Id
            ?? throw new InvalidOperationException(
                $"Customer ledger account mapping was not found for source banking account '{sourceBankingAccountId}'.");

        var destinationLedgerAccountId = mappedAccounts
            .SingleOrDefault(account => account.BankingAccountId == destinationBankingAccountId)?.Id
            ?? throw new InvalidOperationException(
                $"Customer ledger account mapping was not found for destination banking account '{destinationBankingAccountId}'.");

        var journalEntry = JournalEntry.Create(
            Guid.NewGuid(),
            [
                new JournalPosting(sourceLedgerAccountId, PostingDirection.Debit, amount, "USD"),
                new JournalPosting(destinationLedgerAccountId, PostingDirection.Credit, amount, "USD")
            ]);

        dbContext.JournalEntries.Add(new JournalEntryRecord
        {
            Id = journalEntry.Id,
            OperationType = TransferOperationType,
            OperationId = transferId,
            Currency = "USD",
            OccurredOn = occurredOn
        });

        foreach (var posting in journalEntry.Postings)
        {
            dbContext.JournalPostings.Add(new JournalPostingRecord
            {
                Id = Guid.NewGuid(),
                JournalEntryId = journalEntry.Id,
                LedgerAccountId = posting.AccountId,
                Direction = posting.Direction.ToString(),
                AmountMinorUnits = UsdMinorUnits.FromDecimal(posting.Amount),
                Currency = posting.Currency
            });
        }
    }

    private async Task<Guid> EnsureSimulatedClearingAccountAsync(
        DateTimeOffset createdAt,
        CancellationToken cancellationToken)
    {
        var clearingAccount = LedgerAccount.ForSimulatedClearing(LedgerAccount.SimulatedUsdClearingAccountId);

        var exists = await dbContext.LedgerAccounts
            .AsNoTracking()
            .AnyAsync(account => account.Id == clearingAccount.Id, cancellationToken);

        if (!exists)
        {
            var accountType = clearingAccount.AccountType.ToString();
            await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO ledger_accounts (id, banking_account_id, account_type, currency, created_at)
                VALUES ({clearingAccount.Id}, {null}, {accountType}, {clearingAccount.Currency}, {createdAt})
                ON CONFLICT (id) DO NOTHING;
                """, cancellationToken);
        }

        return clearingAccount.Id;
    }
}
