using Banking.Application.Abstractions.Persistence;
using Banking.Application.Accounts;
using Banking.Application.Auth;
using Banking.Application.Deposits;
using Banking.Domain.Accounts;
using Banking.Domain.Exceptions;
using Banking.Domain.Ledger;
using Banking.Domain.ValueObjects;
using Banking.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Banking.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class DepositLedgerIntegrationTests(BankingApiFactory factory)
{
    [Fact]
    public async Task should_create_liability_ledger_account_when_opening_banking_account()
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var user = await api.RegisterAsync();
        var account = await api.OpenAccountAsync(user.AccessToken);

        var ledgerAccount = await factory.ExecuteDbContextAsync(db =>
            db.LedgerAccounts
                .AsNoTracking()
                .SingleOrDefaultAsync(la => la.BankingAccountId == account.AccountId));

        Assert.NotNull(ledgerAccount);
        Assert.Equal("Liability", ledgerAccount.AccountType);
        Assert.Equal("USD", ledgerAccount.Currency);
        Assert.Equal(TruncateToPostgresMicroseconds(account.CreatedAt), ledgerAccount.CreatedAt);
    }

    [Fact]
    public async Task should_post_balanced_journal_and_reconcile_deposit()
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var user = await api.RegisterAsync();
        var account = await api.OpenAccountAsync(user.AccessToken);

        var clearingDebitBefore = await GetNetAssetDebitMinorUnitsAsync(
            LedgerAccount.SimulatedUsdClearingAccountId);

        var deposit = await api.DepositAsync(
            user.AccessToken,
            account.AccountId,
            125.50m,
            $"deposit-{Guid.NewGuid():N}");

        Assert.Equal(125.50m, deposit.Amount);
        Assert.Equal(125.50m, deposit.BalanceAfter);

        var statementEntry = await factory.ExecuteDbContextAsync(db =>
            db.StatementEntriesReadModel
                .AsNoTracking()
                .SingleAsync(entry =>
                    entry.AccountId == account.AccountId
                    && entry.OperationType == "Deposit"));

        var customerLedgerAccount = await factory.ExecuteDbContextAsync(db =>
            db.LedgerAccounts
                .AsNoTracking()
                .SingleAsync(la => la.BankingAccountId == account.AccountId));

        var journalEntry = await factory.ExecuteDbContextAsync(db =>
            db.JournalEntries
                .AsNoTracking()
                .SingleOrDefaultAsync(je =>
                    je.OperationType == "Deposit"
                    && je.OperationId == statementEntry.OperationId));

        Assert.NotNull(journalEntry);
        Assert.Equal("USD", journalEntry.Currency);
        Assert.Equal(TruncateToPostgresMicroseconds(deposit.OccurredOn), journalEntry.OccurredOn);

        var postings = await factory.ExecuteDbContextAsync(db =>
            db.JournalPostings
                .AsNoTracking()
                .Where(jp => jp.JournalEntryId == journalEntry.Id)
                .ToArrayAsync());

        Assert.Equal(2, postings.Length);

        var debitPosting = Assert.Single(postings, p => p.Direction == "Debit");
        var creditPosting = Assert.Single(postings, p => p.Direction == "Credit");

        Assert.Equal(LedgerAccount.SimulatedUsdClearingAccountId, debitPosting.LedgerAccountId);
        Assert.Equal(12550L, debitPosting.AmountMinorUnits);
        Assert.Equal("USD", debitPosting.Currency);

        Assert.Equal(customerLedgerAccount.Id, creditPosting.LedgerAccountId);
        Assert.Equal(12550L, creditPosting.AmountMinorUnits);
        Assert.Equal("USD", creditPosting.Currency);

        await AssertAccountReconcilesWithLedgerAndEventStoreAsync(account.AccountId);

        var clearingDebitAfter = await GetNetAssetDebitMinorUnitsAsync(
            LedgerAccount.SimulatedUsdClearingAccountId);
        Assert.Equal(12550L, clearingDebitAfter - clearingDebitBefore);
    }

    [Fact]
    public async Task should_not_duplicate_journal_on_sequential_or_concurrent_idempotent_deposit_replays()
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var user = await api.RegisterAsync();
        var account = await api.OpenAccountAsync(user.AccessToken);
        var key = $"idempotent-deposit-{Guid.NewGuid():N}";

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = Enumerable.Range(0, 8).Select(async _ =>
        {
            await start.Task;
            return await api.DepositAsync(user.AccessToken, account.AccountId, 75.25m, key);
        }).ToArray();

        start.SetResult();
        var concurrentResponses = await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(20));
        var sequentialReplay = await api.DepositAsync(user.AccessToken, account.AccountId, 75.25m, key);

        Assert.All(concurrentResponses, r => Assert.Equal(sequentialReplay, r));

        var customerLedgerAccount = await factory.ExecuteDbContextAsync(db =>
            db.LedgerAccounts
                .AsNoTracking()
                .SingleAsync(la => la.BankingAccountId == account.AccountId));

        var customerPostings = await factory.ExecuteDbContextAsync(db =>
            db.JournalPostings
                .AsNoTracking()
                .Where(jp => jp.LedgerAccountId == customerLedgerAccount.Id)
                .ToArrayAsync());

        var singlePosting = Assert.Single(customerPostings);
        Assert.Equal("Credit", singlePosting.Direction);
        Assert.Equal(7525L, singlePosting.AmountMinorUnits);

        var journalCount = await factory.ExecuteDbContextAsync(db =>
            db.JournalEntries.CountAsync(je => je.Id == singlePosting.JournalEntryId));
        Assert.Equal(1, journalCount);

        await AssertAccountReconcilesWithLedgerAndEventStoreAsync(account.AccountId);
    }

    [Fact]
    public async Task should_rollback_account_opening_and_ledger_account_when_save_fails()
    {
        var owner = Guid.NewGuid();
        await using var provider = PersistenceTestScope.CreateProvider(
            factory,
            new ProjectionSaveInterceptor(fail: true));
        await using var scope = provider.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IAccountService>();

        var ledgerCountBefore = await factory.ExecuteDbContextAsync(db => db.LedgerAccounts.CountAsync());

        await Assert.ThrowsAsync<InjectedPersistenceFailureException>(() =>
            service.OpenAsync(new OpenAccountCommand(owner, UserRoles.Customer)));

        var events = await factory.ExecuteDbContextAsync(db => db.EventStore.CountAsync(e => e.UserId == owner));
        var projections = await factory.ExecuteDbContextAsync(db => db.AccountsReadModel.CountAsync(a => a.OwnerUserId == owner));
        var ledgerCountAfter = await factory.ExecuteDbContextAsync(db => db.LedgerAccounts.CountAsync());

        Assert.Equal(0, events);
        Assert.Equal(0, projections);
        Assert.Equal(ledgerCountBefore, ledgerCountAfter);
    }

    [Fact]
    public async Task should_rollback_deposit_journal_and_state_when_save_fails_or_account_inactive()
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var owner = await api.RegisterAsync();
        var account = await api.OpenAccountAsync(owner.AccessToken);

        var customerLedgerAccount = await factory.ExecuteDbContextAsync(db =>
            db.LedgerAccounts
                .AsNoTracking()
                .SingleAsync(la => la.BankingAccountId == account.AccountId));

        await using (var failingProvider = PersistenceTestScope.CreateProvider(
            factory,
            new ProjectionSaveInterceptor(fail: true)))
        {
            await using var scope = failingProvider.CreateAsyncScope();
            var depositService = scope.ServiceProvider.GetRequiredService<IDepositService>();

            await Assert.ThrowsAsync<InjectedPersistenceFailureException>(() =>
                depositService.DepositAsync(new DepositMoneyCommand(
                    account.AccountId,
                    50m,
                    "failing deposit",
                    Guid.NewGuid().ToString(),
                    owner.UserId,
                    UserRoles.Customer)));
        }

        await using (var adminScope = factory.Services.CreateAsyncScope())
        {
            await adminScope.ServiceProvider.GetRequiredService<IAccountService>()
                .DeactivateAsync(new DeactivateAccountCommand(account.AccountId, Guid.NewGuid(), UserRoles.Admin));
        }

        await using (var normalScope = factory.Services.CreateAsyncScope())
        {
            var depositService = normalScope.ServiceProvider.GetRequiredService<IDepositService>();

            await Assert.ThrowsAsync<InactiveAccountException>(() =>
                depositService.DepositAsync(new DepositMoneyCommand(
                    account.AccountId,
                    50m,
                    "inactive deposit",
                    Guid.NewGuid().ToString(),
                    owner.UserId,
                    UserRoles.Customer)));
        }

        var customerPostingsCount = await factory.ExecuteDbContextAsync(db =>
            db.JournalPostings.CountAsync(jp => jp.LedgerAccountId == customerLedgerAccount.Id));
        var statementCount = await factory.ExecuteDbContextAsync(db =>
            db.StatementEntriesReadModel.CountAsync(se => se.AccountId == account.AccountId));

        Assert.Equal(0, customerPostingsCount);
        Assert.Equal(0, statementCount);
        await AssertAccountReconcilesWithLedgerAndEventStoreAsync(account.AccountId);
    }

    [Fact]
    public async Task should_conserve_and_reconcile_balances_across_concurrent_deposits()
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var owner = await api.RegisterAsync();
        var first = await api.OpenAccountAsync(owner.AccessToken);
        var second = await api.OpenAccountAsync(owner.AccessToken);

        var clearingDebitBefore = await GetNetAssetDebitMinorUnitsAsync(
            LedgerAccount.SimulatedUsdClearingAccountId);

        decimal[] amounts = [10.10m, 20.20m, 5.05m, 15.15m, 30.30m, 9.20m, 12.34m, 87.66m, 50.00m, 25.00m, 14.75m, 10.25m];
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tasks = amounts.Select(async (amount, index) =>
        {
            await start.Task;
            var targetAccountId = index % 2 == 0 ? first.AccountId : second.AccountId;
            return await api.DepositAsync(
                owner.AccessToken,
                targetAccountId,
                amount,
                $"concurrent-deposit-{index}-{Guid.NewGuid():N}");
        }).ToArray();

        start.SetResult();
        await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(25));

        var expectedFirstBalance = amounts.Where((_, index) => index % 2 == 0).Sum();
        var expectedSecondBalance = amounts.Where((_, index) => index % 2 == 1).Sum();
        var expectedTotalMinorUnits = UsdMinorUnits.FromDecimal(amounts.Sum());

        var firstProjection = await factory.ExecuteDbContextAsync(db =>
            db.AccountsReadModel.AsNoTracking().SingleAsync(a => a.Id == first.AccountId));
        var secondProjection = await factory.ExecuteDbContextAsync(db =>
            db.AccountsReadModel.AsNoTracking().SingleAsync(a => a.Id == second.AccountId));

        Assert.Equal(expectedFirstBalance, firstProjection.Balance);
        Assert.Equal(expectedSecondBalance, secondProjection.Balance);

        await AssertAccountReconcilesWithLedgerAndEventStoreAsync(first.AccountId);
        await AssertAccountReconcilesWithLedgerAndEventStoreAsync(second.AccountId);

        var clearingDebitAfter = await GetNetAssetDebitMinorUnitsAsync(
            LedgerAccount.SimulatedUsdClearingAccountId);
        Assert.Equal(expectedTotalMinorUnits, clearingDebitAfter - clearingDebitBefore);
    }

    private async Task AssertAccountReconcilesWithLedgerAndEventStoreAsync(Guid bankingAccountId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var stream = await scope.ServiceProvider.GetRequiredService<IEventStore>()
            .LoadAsync(new AccountId(bankingAccountId));
        var rehydrated = Account.Rehydrate(stream.Select(envelope => envelope.Event));

        var projection = await factory.ExecuteDbContextAsync(db =>
            db.AccountsReadModel.AsNoTracking().SingleAsync(a => a.Id == bankingAccountId));

        var ledgerAccount = await factory.ExecuteDbContextAsync(db =>
            db.LedgerAccounts.AsNoTracking().SingleAsync(la => la.BankingAccountId == bankingAccountId));

        var postings = await factory.ExecuteDbContextAsync(db =>
            db.JournalPostings
                .AsNoTracking()
                .Where(jp => jp.LedgerAccountId == ledgerAccount.Id)
                .ToArrayAsync());

        var netLiabilityMinorUnits = postings
            .Where(p => p.Direction == "Credit")
            .Sum(p => p.AmountMinorUnits)
            - postings
                .Where(p => p.Direction == "Debit")
                .Sum(p => p.AmountMinorUnits);

        var expectedMinorUnits = projection.Balance == 0m
            ? 0L
            : UsdMinorUnits.FromDecimal(projection.Balance);

        Assert.Equal(rehydrated.Balance.Amount, projection.Balance);
        Assert.Equal(rehydrated.Version, projection.Version);
        Assert.Equal(expectedMinorUnits, netLiabilityMinorUnits);
        Assert.Equal(projection.Balance, netLiabilityMinorUnits / 100m);
    }

    private async Task<long> GetNetAssetDebitMinorUnitsAsync(Guid assetLedgerAccountId)
    {
        var postings = await factory.ExecuteDbContextAsync(db =>
            db.JournalPostings
                .AsNoTracking()
                .Where(jp => jp.LedgerAccountId == assetLedgerAccountId)
                .ToArrayAsync());

        return postings
            .Where(p => p.Direction == "Debit")
            .Sum(p => p.AmountMinorUnits)
            - postings
                .Where(p => p.Direction == "Credit")
                .Sum(p => p.AmountMinorUnits);
    }

    private static DateTimeOffset TruncateToPostgresMicroseconds(DateTimeOffset value) =>
        new(value.UtcTicks - (value.UtcTicks % TimeSpan.TicksPerMicrosecond), TimeSpan.Zero);
}
