using System.Net;
using Banking.Application.Abstractions.Persistence;
using Banking.Application.Accounts;
using Banking.Application.Auth;
using Banking.Application.Pix;
using Banking.Application.Transfers;
using Banking.Domain.Accounts;
using Banking.Domain.Accounts.Events;
using Banking.Domain.Ledger;
using Banking.Domain.ValueObjects;
using Banking.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Banking.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class TransferAndPixLedgerIntegrationTests(BankingApiFactory factory)
{
    [Fact]
    public async Task should_post_balanced_journal_and_reconcile_on_successful_transfer()
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var user = await api.RegisterAsync();
        var source = await api.OpenAccountAsync(user.AccessToken);
        var destination = await api.OpenAccountAsync(user.AccessToken);

        await api.DepositAsync(user.AccessToken, source.AccountId, 200.00m, $"dep-{Guid.NewGuid():N}");

        var clearingDebitBeforeTransfer = await GetNetAssetDebitMinorUnitsAsync(
            LedgerAccount.SimulatedUsdClearingAccountId);

        var transfer = await api.TransferAsync(
            user.AccessToken,
            source.AccountId,
            destination.AccountId,
            75.40m,
            $"tx-{Guid.NewGuid():N}",
            "rent split");

        Assert.Equal(75.40m, transfer.Amount);
        Assert.Equal("Completed", transfer.Status);

        var sourceLedger = await factory.ExecuteDbContextAsync(db =>
            db.LedgerAccounts.AsNoTracking().SingleAsync(la => la.BankingAccountId == source.AccountId));
        var destinationLedger = await factory.ExecuteDbContextAsync(db =>
            db.LedgerAccounts.AsNoTracking().SingleAsync(la => la.BankingAccountId == destination.AccountId));

        var journalEntry = await factory.ExecuteDbContextAsync(db =>
            db.JournalEntries.AsNoTracking().SingleOrDefaultAsync(je =>
                je.OperationType == "Transfer" && je.OperationId == transfer.TransferId));

        Assert.NotNull(journalEntry);
        Assert.Equal("USD", journalEntry.Currency);
        Assert.Equal(TruncateToPostgresMicroseconds(transfer.OccurredOn), journalEntry.OccurredOn);

        var postings = await factory.ExecuteDbContextAsync(db =>
            db.JournalPostings.AsNoTracking()
                .Where(jp => jp.JournalEntryId == journalEntry.Id)
                .ToArrayAsync());

        Assert.Equal(2, postings.Length);
        var debitPosting = Assert.Single(postings, p => p.Direction == "Debit");
        var creditPosting = Assert.Single(postings, p => p.Direction == "Credit");

        Assert.Equal(sourceLedger.Id, debitPosting.LedgerAccountId);
        Assert.Equal(7540L, debitPosting.AmountMinorUnits);
        Assert.Equal(destinationLedger.Id, creditPosting.LedgerAccountId);
        Assert.Equal(7540L, creditPosting.AmountMinorUnits);

        var clearingDebitAfterTransfer = await GetNetAssetDebitMinorUnitsAsync(
            LedgerAccount.SimulatedUsdClearingAccountId);
        Assert.Equal(clearingDebitBeforeTransfer, clearingDebitAfterTransfer);

        await AssertAccountReconcilesAsync(source.AccountId, expectedBalance: 124.60m);
        await AssertAccountReconcilesAsync(destination.AccountId, expectedBalance: 75.40m);
        await AssertGlobalLedgerEquationHoldsAsync();
    }

    [Fact]
    public async Task should_post_single_transfer_journal_and_reconcile_on_successful_pix_payment()
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var sender = await api.RegisterAsync();
        var recipient = await api.RegisterAsync();

        var source = await api.OpenAccountAsync(sender.AccessToken);
        var destination = await api.OpenAccountAsync(recipient.AccessToken);

        var pixKey = $"pix-{Guid.NewGuid():N}@ledgerforge.test";
        await api.RegisterPixKeyAsync(recipient.AccessToken, destination.AccountId, pixKey);
        await api.DepositAsync(sender.AccessToken, source.AccountId, 150.00m, $"dep-{Guid.NewGuid():N}");

        var payment = await api.PayPixAsync(
            sender.AccessToken,
            source.AccountId,
            pixKey,
            64.25m,
            $"pix-pay-{Guid.NewGuid():N}");

        Assert.Equal(64.25m, payment.Amount);
        Assert.Equal(source.AccountId, payment.SourceAccountId);
        Assert.Equal(destination.AccountId, payment.DestinationAccountId);

        var journalEntries = await factory.ExecuteDbContextAsync(db =>
            db.JournalEntries.AsNoTracking()
                .Where(je => je.OperationId == payment.TransferId || je.OperationId == payment.PaymentId)
                .ToArrayAsync());

        var singleJournal = Assert.Single(journalEntries);
        Assert.Equal("Transfer", singleJournal.OperationType);
        Assert.Equal(payment.TransferId, singleJournal.OperationId);

        var sourceLedger = await factory.ExecuteDbContextAsync(db =>
            db.LedgerAccounts.AsNoTracking().SingleAsync(la => la.BankingAccountId == source.AccountId));
        var destinationLedger = await factory.ExecuteDbContextAsync(db =>
            db.LedgerAccounts.AsNoTracking().SingleAsync(la => la.BankingAccountId == destination.AccountId));

        var postings = await factory.ExecuteDbContextAsync(db =>
            db.JournalPostings.AsNoTracking()
                .Where(jp => jp.JournalEntryId == singleJournal.Id)
                .ToArrayAsync());

        Assert.Equal(2, postings.Length);
        Assert.Equal(sourceLedger.Id, Assert.Single(postings, p => p.Direction == "Debit").LedgerAccountId);
        Assert.Equal(6425L, Assert.Single(postings, p => p.Direction == "Debit").AmountMinorUnits);
        Assert.Equal(destinationLedger.Id, Assert.Single(postings, p => p.Direction == "Credit").LedgerAccountId);
        Assert.Equal(6425L, Assert.Single(postings, p => p.Direction == "Credit").AmountMinorUnits);

        await AssertAccountReconcilesAsync(source.AccountId, expectedBalance: 85.75m);
        await AssertAccountReconcilesAsync(destination.AccountId, expectedBalance: 64.25m);
        await AssertGlobalLedgerEquationHoldsAsync();
    }

    [Fact]
    public async Task should_not_duplicate_journal_on_sequential_or_concurrent_duplicate_transfer_and_pix_requests()
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var user = await api.RegisterAsync();
        var source = await api.OpenAccountAsync(user.AccessToken);
        var destination = await api.OpenAccountAsync(user.AccessToken);

        var pixKey = $"dup-{Guid.NewGuid():N}@ledgerforge.test";
        await api.RegisterPixKeyAsync(user.AccessToken, destination.AccountId, pixKey);
        await api.DepositAsync(user.AccessToken, source.AccountId, 200.00m, $"dep-{Guid.NewGuid():N}");

        var transferKey = $"tx-dup-{Guid.NewGuid():N}";
        var transferGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var transferTasks = Enumerable.Range(0, 8).Select(async _ =>
        {
            await transferGate.Task;
            return await api.TransferAsync(user.AccessToken, source.AccountId, destination.AccountId, 40.00m, transferKey);
        }).ToArray();

        transferGate.SetResult();
        var transferResponses = await Task.WhenAll(transferTasks).WaitAsync(TimeSpan.FromSeconds(20));
        var transferSequential = await api.TransferAsync(user.AccessToken, source.AccountId, destination.AccountId, 40.00m, transferKey);
        Assert.All(transferResponses, r => Assert.Equal(transferSequential, r));

        var pixIdempotencyKey = $"pix-dup-{Guid.NewGuid():N}";
        var pixGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pixTasks = Enumerable.Range(0, 8).Select(async _ =>
        {
            await pixGate.Task;
            return await api.PayPixAsync(user.AccessToken, source.AccountId, pixKey, 35.00m, pixIdempotencyKey);
        }).ToArray();

        pixGate.SetResult();
        var pixResponses = await Task.WhenAll(pixTasks).WaitAsync(TimeSpan.FromSeconds(20));
        var pixSequential = await api.PayPixAsync(user.AccessToken, source.AccountId, pixKey, 35.00m, pixIdempotencyKey);
        Assert.All(pixResponses, r => Assert.Equal(pixSequential, r));

        var destinationLedger = await factory.ExecuteDbContextAsync(db =>
            db.LedgerAccounts.AsNoTracking().SingleAsync(la => la.BankingAccountId == destination.AccountId));

        var destinationPostings = await factory.ExecuteDbContextAsync(db =>
            db.JournalPostings.AsNoTracking()
                .Where(jp => jp.LedgerAccountId == destinationLedger.Id)
                .ToArrayAsync());

        Assert.Equal(2, destinationPostings.Length);
        Assert.Equal(7500L, destinationPostings.Sum(p => p.AmountMinorUnits));

        await AssertAccountReconcilesAsync(source.AccountId, expectedBalance: 125.00m);
        await AssertAccountReconcilesAsync(destination.AccountId, expectedBalance: 75.00m);
        await AssertGlobalLedgerEquationHoldsAsync();
    }

    [Fact]
    public async Task should_preserve_conservation_of_funds_and_journal_reconciliation_under_concurrent_transfers()
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var user = await api.RegisterAsync();
        var source = await api.OpenAccountAsync(user.AccessToken);
        var firstDest = await api.OpenAccountAsync(user.AccessToken);
        var secondDest = await api.OpenAccountAsync(user.AccessToken);

        await api.DepositAsync(user.AccessToken, source.AccountId, 500.00m, $"dep-{Guid.NewGuid():N}");

        decimal[] amounts = [12.50m, 18.25m, 9.75m, 30.00m, 15.10m, 24.90m, 40.00m, 5.50m, 14.50m, 29.50m];
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tasks = amounts.Select(async (amount, index) =>
        {
            await start.Task;
            var targetId = index % 2 == 0 ? firstDest.AccountId : secondDest.AccountId;
            return await api.TransferAsync(
                user.AccessToken,
                source.AccountId,
                targetId,
                amount,
                $"conc-tx-{index}-{Guid.NewGuid():N}");
        }).ToArray();

        start.SetResult();
        var results = await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(25));

        Assert.Equal(amounts.Length, results.Length);

        var expectedFirst = amounts.Where((_, i) => i % 2 == 0).Sum();
        var expectedSecond = amounts.Where((_, i) => i % 2 == 1).Sum();
        var expectedSource = 500.00m - amounts.Sum();

        await AssertAccountReconcilesAsync(source.AccountId, expectedSource);
        await AssertAccountReconcilesAsync(firstDest.AccountId, expectedFirst);
        await AssertAccountReconcilesAsync(secondDest.AccountId, expectedSecond);
        await AssertGlobalLedgerEquationHoldsAsync();
    }

    [Fact]
    public async Task should_reconcile_journals_during_opposing_concurrent_transfers_without_deadlock()
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var user = await api.RegisterAsync();
        var first = await api.OpenAccountAsync(user.AccessToken);
        var second = await api.OpenAccountAsync(user.AccessToken);

        await api.DepositAsync(user.AccessToken, first.AccountId, 200.00m, $"dep-1-{Guid.NewGuid():N}");
        await api.DepositAsync(user.AccessToken, second.AccountId, 200.00m, $"dep-2-{Guid.NewGuid():N}");

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = Enumerable.Range(0, 10).Select(async index =>
        {
            await start.Task;
            var from = index % 2 == 0 ? first.AccountId : second.AccountId;
            var to = index % 2 == 0 ? second.AccountId : first.AccountId;
            var amount = index % 2 == 0 ? 7.25m : 3.50m;
            return await api.TransferAsync(
                user.AccessToken,
                from,
                to,
                amount,
                $"opposing-{index}-{Guid.NewGuid():N}");
        }).ToArray();

        start.SetResult();
        var transfers = await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(25));

        var expectedFirst = 200.00m - (5 * 7.25m) + (5 * 3.50m);
        var expectedSecond = 200.00m + (5 * 7.25m) - (5 * 3.50m);

        foreach (var transfer in transfers)
        {
            var exists = await factory.ExecuteDbContextAsync(db =>
                db.JournalEntries.AnyAsync(je =>
                    je.OperationType == "Transfer" && je.OperationId == transfer.TransferId));
            Assert.True(exists);
        }

        await AssertAccountReconcilesAsync(first.AccountId, expectedFirst);
        await AssertAccountReconcilesAsync(second.AccountId, expectedSecond);
        await AssertGlobalLedgerEquationHoldsAsync();
    }

    [Fact]
    public async Task should_not_create_journal_when_transfer_or_pix_fails_with_insufficient_funds()
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var user = await api.RegisterAsync();
        var source = await api.OpenAccountAsync(user.AccessToken);
        var destination = await api.OpenAccountAsync(user.AccessToken);

        var pixKey = $"insuff-{Guid.NewGuid():N}@ledgerforge.test";
        await api.RegisterPixKeyAsync(user.AccessToken, destination.AccountId, pixKey);
        await api.DepositAsync(user.AccessToken, source.AccountId, 25.00m, $"dep-{Guid.NewGuid():N}");

        var sourceLedger = await factory.ExecuteDbContextAsync(db =>
            db.LedgerAccounts.AsNoTracking().SingleAsync(la => la.BankingAccountId == source.AccountId));
        var destinationLedger = await factory.ExecuteDbContextAsync(db =>
            db.LedgerAccounts.AsNoTracking().SingleAsync(la => la.BankingAccountId == destination.AccountId));

        using (var transferRequest = BankingApiClient.CreateRequest(
            HttpMethod.Post,
            "/api/v1/transfers",
            user.AccessToken,
            $"fail-tx-{Guid.NewGuid():N}",
            new
            {
                sourceAccountId = source.AccountId,
                destinationAccountId = destination.AccountId,
                amount = 50.00m,
                description = "overdraft transfer"
            }))
        {
            using var transferResponse = await client.SendAsync(transferRequest);
            Assert.Equal(HttpStatusCode.Conflict, transferResponse.StatusCode);
        }

        using (var pixRequest = BankingApiClient.CreateRequest(
            HttpMethod.Post,
            "/api/v1/pix/payments",
            user.AccessToken,
            $"fail-pix-{Guid.NewGuid():N}",
            new
            {
                sourceAccountId = source.AccountId,
                destinationKey = pixKey,
                amount = 50.00m,
                description = "overdraft pix"
            }))
        {
            using var pixResponse = await client.SendAsync(pixRequest);
            Assert.Equal(HttpStatusCode.Conflict, pixResponse.StatusCode);
        }

        var sourcePostingsCount = await factory.ExecuteDbContextAsync(db =>
            db.JournalPostings.CountAsync(jp => jp.LedgerAccountId == sourceLedger.Id));
        var destinationPostingsCount = await factory.ExecuteDbContextAsync(db =>
            db.JournalPostings.CountAsync(jp => jp.LedgerAccountId == destinationLedger.Id));

        Assert.Equal(1, sourcePostingsCount); // Only the initial $25.00 deposit posting
        Assert.Equal(0, destinationPostingsCount);

        await AssertAccountReconcilesAsync(source.AccountId, expectedBalance: 25.00m);
        await AssertAccountReconcilesAsync(destination.AccountId, expectedBalance: 0.00m);
    }

    [Fact]
    public async Task should_rollback_transfer_and_pix_journals_when_projection_save_fails()
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var user = await api.RegisterAsync();
        var source = await api.OpenAccountAsync(user.AccessToken);
        var destination = await api.OpenAccountAsync(user.AccessToken);

        var pixKey = $"rollback-{Guid.NewGuid():N}@ledgerforge.test";
        await api.RegisterPixKeyAsync(user.AccessToken, destination.AccountId, pixKey);
        await api.DepositAsync(user.AccessToken, source.AccountId, 100.00m, $"dep-{Guid.NewGuid():N}");

        var destinationLedger = await factory.ExecuteDbContextAsync(db =>
            db.LedgerAccounts.AsNoTracking().SingleAsync(la => la.BankingAccountId == destination.AccountId));

        await using (var failingProvider = PersistenceTestScope.CreateProvider(
            factory,
            new ProjectionSaveInterceptor(fail: true)))
        {
            await using var scope = failingProvider.CreateAsyncScope();
            var transferService = scope.ServiceProvider.GetRequiredService<ITransferService>();

            await Assert.ThrowsAsync<InjectedPersistenceFailureException>(() =>
                transferService.TransferAsync(new TransferMoneyCommand(
                    source.AccountId,
                    destination.AccountId,
                    30.00m,
                    "failing transfer",
                    Guid.NewGuid().ToString(),
                    user.UserId,
                    UserRoles.Customer)));
        }

        await using (var failingPixProvider = PersistenceTestScope.CreateProvider(
            factory,
            new ProjectionSaveInterceptor(fail: true)))
        {
            await using var scope = failingPixProvider.CreateAsyncScope();
            var pixService = scope.ServiceProvider.GetRequiredService<IPixService>();

            await Assert.ThrowsAsync<InjectedPersistenceFailureException>(() =>
                pixService.PayAsync(new PayPixCommand(
                    source.AccountId,
                    pixKey,
                    30.00m,
                    "failing pix",
                    Guid.NewGuid().ToString(),
                    user.UserId,
                    UserRoles.Customer)));
        }

        var destinationPostingsCount = await factory.ExecuteDbContextAsync(db =>
            db.JournalPostings.CountAsync(jp => jp.LedgerAccountId == destinationLedger.Id));
        var transferReadModelCount = await factory.ExecuteDbContextAsync(db =>
            db.TransfersReadModel.CountAsync(t => t.SourceAccountId == source.AccountId));

        Assert.Equal(0, destinationPostingsCount);
        Assert.Equal(0, transferReadModelCount);

        await AssertAccountReconcilesAsync(source.AccountId, expectedBalance: 100.00m);
        await AssertAccountReconcilesAsync(destination.AccountId, expectedBalance: 0.00m);
        await AssertGlobalLedgerEquationHoldsAsync();
    }

    [Fact]
    public async Task should_enforce_database_level_customer_balance_and_transfer_journal_reconciliation_at_commit()
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var user = await api.RegisterAsync();
        var first = await api.OpenAccountAsync(user.AccessToken);
        var second = await api.OpenAccountAsync(user.AccessToken);

        await api.DepositAsync(user.AccessToken, first.AccountId, 100.00m, $"dep-{Guid.NewGuid():N}");

        await using var connection = new NpgsqlConnection(factory.PostgresConnectionString);
        await connection.OpenAsync();

        // 1. Direct balance mutation on accounts_read_model without journal postings must fail at commit.
        await using (var tx = await connection.BeginTransactionAsync())
        {
            await using var cmd = new NpgsqlCommand("""
                UPDATE accounts_read_model
                SET balance = balance + 50.00
                WHERE id = @p0;
                """, connection, tx);
            cmd.Parameters.AddWithValue("p0", first.AccountId);
            await cmd.ExecuteNonQueryAsync();

            var error = await Assert.ThrowsAsync<PostgresException>(() => tx.CommitAsync());
            Assert.Equal("23514", error.SqlState);
        }

        // 2. Inserting a transfers_read_model row without a matching Transfer journal must fail at commit.
        await using (var tx = await connection.BeginTransactionAsync())
        {
            await using var cmd = new NpgsqlCommand("""
                INSERT INTO transfers_read_model
                    (id, source_account_id, destination_account_id, owner_user_id, amount, status, description, occurred_on)
                VALUES
                    (@p0, @p1, @p2, @p3, 25.00, 'Completed', 'unbacked transfer', NOW());
                """, connection, tx);
            cmd.Parameters.AddWithValue("p0", Guid.NewGuid());
            cmd.Parameters.AddWithValue("p1", first.AccountId);
            cmd.Parameters.AddWithValue("p2", second.AccountId);
            cmd.Parameters.AddWithValue("p3", user.UserId);
            await cmd.ExecuteNonQueryAsync();

            var error = await Assert.ThrowsAsync<PostgresException>(() => tx.CommitAsync());
            Assert.Equal("23514", error.SqlState);
        }

        // 3. Setting a negative balance on accounts_read_model must fail immediately via CHECK constraint.
        await using (var tx = await connection.BeginTransactionAsync())
        {
            await using var cmd = new NpgsqlCommand("""
                UPDATE accounts_read_model
                SET balance = -10.00
                WHERE id = @p0;
                """, connection, tx);
            cmd.Parameters.AddWithValue("p0", second.AccountId);

            var error = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
            Assert.Equal("23514", error.SqlState);
        }

        await AssertAccountReconcilesAsync(first.AccountId, expectedBalance: 100.00m);
        await AssertAccountReconcilesAsync(second.AccountId, expectedBalance: 0.00m);
        await AssertGlobalLedgerEquationHoldsAsync();
    }

    [Fact]
    public async Task should_reconcile_pre_existing_nonzero_customer_balances_via_cutover_and_support_subsequent_operations()
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var user = await api.RegisterAsync();

        var legacyFirstId = Guid.NewGuid();
        var legacySecondId = Guid.NewGuid();
        var createdAt = DateTimeOffset.UtcNow.AddDays(-5);

        // Simulate two pre-cutover accounts with nonzero balances ($325.75 and $80.00)
        // in event_store and accounts_read_model that have no journal entries prior to cutover,
        // then run the migration's ledger_reconcile_cutover_balances() function before commit.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var eventStore = scope.ServiceProvider.GetRequiredService<IEventStore>();
            var db = scope.ServiceProvider.GetRequiredService<Banking.Infrastructure.Persistence.BankingDbContext>();

            await using var tx = await db.Database.BeginTransactionAsync();

            var firstAccount = Account.Open(new AccountId(legacyFirstId), new UserId(user.UserId));
            firstAccount.Deposit(Money.FromOperationAmount(325.75m), "legacy pre-cutover deposit");
            await eventStore.AppendAsync(
                firstAccount.Id,
                "Account",
                expectedVersion: 0,
                firstAccount.UncommittedEvents,
                new EventMetadata(Guid.NewGuid(), null, new UserId(user.UserId)));

            var secondAccount = Account.Open(new AccountId(legacySecondId), new UserId(user.UserId));
            secondAccount.Deposit(Money.FromOperationAmount(80.00m), "legacy pre-cutover deposit");
            await eventStore.AppendAsync(
                secondAccount.Id,
                "Account",
                expectedVersion: 0,
                secondAccount.UncommittedEvents,
                new EventMetadata(Guid.NewGuid(), null, new UserId(user.UserId)));

            db.AccountsReadModel.AddRange(
                new Banking.Infrastructure.Accounts.AccountReadModel
                {
                    Id = legacyFirstId,
                    OwnerUserId = user.UserId,
                    Status = "Active",
                    Balance = 325.75m,
                    Version = firstAccount.Version,
                    CreatedAt = createdAt,
                    UpdatedAt = createdAt
                },
                new Banking.Infrastructure.Accounts.AccountReadModel
                {
                    Id = legacySecondId,
                    OwnerUserId = user.UserId,
                    Status = "Active",
                    Balance = 80.00m,
                    Version = secondAccount.Version,
                    CreatedAt = createdAt,
                    UpdatedAt = createdAt
                });

            await db.SaveChangesAsync();

            // Execute the cutover reconciliation function from the migration.
            await db.Database.ExecuteSqlRawAsync("SELECT ledger_reconcile_cutover_balances();");
            await tx.CommitAsync();
        }

        // Verify OpeningBalance journals were created for both pre-existing nonzero accounts.
        var openingEntries = await factory.ExecuteDbContextAsync(db =>
            db.JournalEntries.AsNoTracking()
                .Where(je =>
                    je.OperationType == "OpeningBalance"
                    && (je.OperationId == legacyFirstId || je.OperationId == legacySecondId))
                .ToArrayAsync());

        Assert.Equal(2, openingEntries.Length);

        await AssertAccountReconcilesAsync(legacyFirstId, expectedBalance: 325.75m);
        await AssertAccountReconcilesAsync(legacySecondId, expectedBalance: 80.00m);

        // Now verify that all live operations (Deposit, Transfer, PIX, Deactivate/Activate)
        // succeed on these migrated nonzero accounts under the active reconciliation triggers!
        await api.DepositAsync(user.AccessToken, legacyFirstId, 24.25m, $"post-cutover-dep-{Guid.NewGuid():N}");
        await api.TransferAsync(user.AccessToken, legacyFirstId, legacySecondId, 50.00m, $"post-cutover-tx-{Guid.NewGuid():N}");

        var pixKey = $"legacy-pix-{Guid.NewGuid():N}@ledgerforge.test";
        await api.RegisterPixKeyAsync(user.AccessToken, legacyFirstId, pixKey);
        await api.PayPixAsync(user.AccessToken, legacySecondId, pixKey, 30.00m, $"post-cutover-pix-{Guid.NewGuid():N}");

        await using (var adminScope = factory.Services.CreateAsyncScope())
        {
            var accountService = adminScope.ServiceProvider.GetRequiredService<IAccountService>();
            await accountService.DeactivateAsync(new DeactivateAccountCommand(legacyFirstId, Guid.NewGuid(), UserRoles.Admin));
            await accountService.ActivateAsync(new ActivateAccountCommand(legacyFirstId, Guid.NewGuid(), UserRoles.Admin));
        }

        await AssertAccountReconcilesAsync(legacyFirstId, expectedBalance: 330.00m);
        await AssertAccountReconcilesAsync(legacySecondId, expectedBalance: 100.00m);
        await AssertGlobalLedgerEquationHoldsAsync();
    }

    [Fact]
    public async Task should_abort_cutover_migration_on_invalid_historical_balance_without_rewriting_data_and_recover_cleanly()
    {
        await using var connection = new NpgsqlConnection(factory.PostgresConnectionString);
        await connection.OpenAsync();

        var validAccountId = Guid.NewGuid();
        var corruptAccountId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();

        // 1. In a transaction where we temporarily drop the non-negative check constraint
        // to simulate a pre-migration database with a corrupt negative historical balance (-25.00)
        // alongside a valid nonzero account (150.00), verify that ledger_reconcile_cutover_balances()
        // aborts with SQLSTATE 23514 and does not silently rewrite historical balances.
        await using (var failedMigrationTx = await connection.BeginTransactionAsync())
        {
            await using (var prepCmd = new NpgsqlCommand("""
                ALTER TABLE accounts_read_model
                DROP CONSTRAINT ck_accounts_read_model_non_negative_balance;

                INSERT INTO accounts_read_model
                    (id, owner_user_id, status, balance, version, created_at, updated_at)
                VALUES
                    (@p0, @p2, 'Active', 150.00, 1, NOW(), NOW()),
                    (@p1, @p2, 'Active', -25.00, 1, NOW(), NOW());
                """, connection, failedMigrationTx))
            {
                prepCmd.Parameters.AddWithValue("p0", validAccountId);
                prepCmd.Parameters.AddWithValue("p1", corruptAccountId);
                prepCmd.Parameters.AddWithValue("p2", ownerId);
                await prepCmd.ExecuteNonQueryAsync();
            }

            await using var reconcileCmd = new NpgsqlCommand(
                "SELECT ledger_reconcile_cutover_balances();",
                connection,
                failedMigrationTx);

            var error = await Assert.ThrowsAsync<PostgresException>(
                () => reconcileCmd.ExecuteNonQueryAsync());

            Assert.Equal("23514", error.SqlState);

            await failedMigrationTx.RollbackAsync();
        }

        // Verify the failed migration rolled back cleanly without leaving partial ledger accounts or journals.
        var leakedAccounts = await factory.ExecuteDbContextAsync(db =>
            db.AccountsReadModel.CountAsync(a => a.Id == validAccountId || a.Id == corruptAccountId));
        var leakedJournals = await factory.ExecuteDbContextAsync(db =>
            db.JournalEntries.CountAsync(je => je.OperationId == validAccountId || je.OperationId == corruptAccountId));

        Assert.Equal(0, leakedAccounts);
        Assert.Equal(0, leakedJournals);

        // 2. Safe recovery: once only valid non-negative balances exist (150.00),
        // running ledger_reconcile_cutover_balances() succeeds and commits cleanly.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var eventStore = scope.ServiceProvider.GetRequiredService<IEventStore>();
            var db = scope.ServiceProvider.GetRequiredService<Banking.Infrastructure.Persistence.BankingDbContext>();

            await using var recoveryTx = await db.Database.BeginTransactionAsync();

            var recoveredAccount = Account.Open(new AccountId(validAccountId), new UserId(ownerId));
            recoveredAccount.Deposit(Money.FromOperationAmount(150.00m), "recovered opening balance");
            await eventStore.AppendAsync(
                recoveredAccount.Id,
                "Account",
                expectedVersion: 0,
                recoveredAccount.UncommittedEvents,
                new EventMetadata(Guid.NewGuid(), null, new UserId(ownerId)));

            db.AccountsReadModel.Add(new Banking.Infrastructure.Accounts.AccountReadModel
            {
                Id = validAccountId,
                OwnerUserId = ownerId,
                Status = "Active",
                Balance = 150.00m,
                Version = recoveredAccount.Version,
                CreatedAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow
            });

            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("SELECT ledger_reconcile_cutover_balances();");
            await recoveryTx.CommitAsync();
        }

        await AssertAccountReconcilesAsync(validAccountId, expectedBalance: 150.00m);
        await AssertGlobalLedgerEquationHoldsAsync();
    }

    [Fact]
    public async Task should_reject_direct_journal_only_writes_unsupported_operations_extra_postings_and_account_projection_deletion()
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var user = await api.RegisterAsync();
        var first = await api.OpenAccountAsync(user.AccessToken);
        var second = await api.OpenAccountAsync(user.AccessToken);

        await api.DepositAsync(user.AccessToken, first.AccountId, 100.00m, $"dep-{Guid.NewGuid():N}");

        var firstLedger = await factory.ExecuteDbContextAsync(db =>
            db.LedgerAccounts.AsNoTracking().SingleAsync(la => la.BankingAccountId == first.AccountId));
        var secondLedger = await factory.ExecuteDbContextAsync(db =>
            db.LedgerAccounts.AsNoTracking().SingleAsync(la => la.BankingAccountId == second.AccountId));

        await using var connection = new NpgsqlConnection(factory.PostgresConnectionString);
        await connection.OpenAsync();

        // 1. Direct journal-only write using a valid operation_type ('OpeningBalance') that credits a customer
        // Liability account without updating accounts_read_model.balance must fail at COMMIT.
        await using (var tx = await connection.BeginTransactionAsync())
        {
            var journalId = Guid.NewGuid();
            await using var cmd = new NpgsqlCommand("""
                INSERT INTO journal_entries (id, operation_type, operation_id, currency, occurred_on)
                VALUES (@p0, 'OpeningBalance', @p1, 'USD', NOW());

                INSERT INTO journal_postings (id, journal_entry_id, ledger_account_id, direction, amount_minor_units, currency)
                VALUES
                    (@p2, @p0, '00000000-0000-0000-0000-000000000001', 'Debit', 5000, 'USD'),
                    (@p3, @p0, @p4, 'Credit', 5000, 'USD');
                """, connection, tx);
            cmd.Parameters.AddWithValue("p0", journalId);
            cmd.Parameters.AddWithValue("p1", first.AccountId);
            cmd.Parameters.AddWithValue("p2", Guid.NewGuid());
            cmd.Parameters.AddWithValue("p3", Guid.NewGuid());
            cmd.Parameters.AddWithValue("p4", firstLedger.Id);
            await cmd.ExecuteNonQueryAsync();

            var error = await Assert.ThrowsAsync<PostgresException>(() => tx.CommitAsync());
            Assert.Equal("23514", error.SqlState);
        }

        // 2. Journal entry with an unsupported operation_type ('ManualAdjustment') must fail at COMMIT.
        await using (var tx = await connection.BeginTransactionAsync())
        {
            var journalId = Guid.NewGuid();
            await using var cmd = new NpgsqlCommand("""
                INSERT INTO journal_entries (id, operation_type, operation_id, currency, occurred_on)
                VALUES (@p0, 'ManualAdjustment', @p1, 'USD', NOW());

                INSERT INTO journal_postings (id, journal_entry_id, ledger_account_id, direction, amount_minor_units, currency)
                VALUES
                    (@p2, @p0, '00000000-0000-0000-0000-000000000001', 'Debit', 5000, 'USD'),
                    (@p3, @p0, @p4, 'Credit', 5000, 'USD');
                """, connection, tx);
            cmd.Parameters.AddWithValue("p0", journalId);
            cmd.Parameters.AddWithValue("p1", Guid.NewGuid());
            cmd.Parameters.AddWithValue("p2", Guid.NewGuid());
            cmd.Parameters.AddWithValue("p3", Guid.NewGuid());
            cmd.Parameters.AddWithValue("p4", firstLedger.Id);
            await cmd.ExecuteNonQueryAsync();

            var error = await Assert.ThrowsAsync<PostgresException>(() => tx.CommitAsync());
            Assert.Equal("23514", error.SqlState);
        }

        // 3. Deposit or Transfer journal with extra piggybacked postings (4 postings instead of 2) must fail at COMMIT.
        await using (var tx = await connection.BeginTransactionAsync())
        {
            var transferId = Guid.NewGuid();
            var journalId = Guid.NewGuid();
            var extraAssetId = Guid.NewGuid();
            await using var cmd = new NpgsqlCommand("""
                INSERT INTO ledger_accounts (id, banking_account_id, account_type, currency, created_at)
                VALUES (@p0, NULL, 'Asset', 'USD', NOW());

                UPDATE accounts_read_model SET balance = balance - 10.00 WHERE id = @p1;
                UPDATE accounts_read_model SET balance = balance + 10.00 WHERE id = @p2;

                INSERT INTO transfers_read_model
                    (id, source_account_id, destination_account_id, owner_user_id, amount, status, description, occurred_on)
                VALUES
                    (@p3, @p1, @p2, @p4, 10.00, 'Completed', '4-legged transfer', NOW());

                INSERT INTO journal_entries (id, operation_type, operation_id, currency, occurred_on)
                VALUES (@p5, 'Transfer', @p3, 'USD', NOW());

                INSERT INTO journal_postings (id, journal_entry_id, ledger_account_id, direction, amount_minor_units, currency)
                VALUES
                    (gen_random_uuid(), @p5, @p6, 'Debit', 1000, 'USD'),
                    (gen_random_uuid(), @p5, @p7, 'Credit', 1000, 'USD'),
                    (gen_random_uuid(), @p5, '00000000-0000-0000-0000-000000000001', 'Debit', 500, 'USD'),
                    (gen_random_uuid(), @p5, @p0, 'Credit', 500, 'USD');
                """, connection, tx);
            cmd.Parameters.AddWithValue("p0", extraAssetId);
            cmd.Parameters.AddWithValue("p1", first.AccountId);
            cmd.Parameters.AddWithValue("p2", second.AccountId);
            cmd.Parameters.AddWithValue("p3", transferId);
            cmd.Parameters.AddWithValue("p4", user.UserId);
            cmd.Parameters.AddWithValue("p5", journalId);
            cmd.Parameters.AddWithValue("p6", firstLedger.Id);
            cmd.Parameters.AddWithValue("p7", secondLedger.Id);
            await cmd.ExecuteNonQueryAsync();

            var error = await Assert.ThrowsAsync<PostgresException>(() => tx.CommitAsync());
            Assert.Equal("23514", error.SqlState);
        }

        // 4. Deleting a customer account projection row from accounts_read_model must be rejected with 23514.
        await using (var tx = await connection.BeginTransactionAsync())
        {
            await using var cmd = new NpgsqlCommand(
                "DELETE FROM accounts_read_model WHERE id = @p0;",
                connection,
                tx);
            cmd.Parameters.AddWithValue("p0", second.AccountId);

            var error = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
            Assert.Equal("23514", error.SqlState);
        }

        await AssertAccountReconcilesAsync(first.AccountId, expectedBalance: 100.00m);
        await AssertAccountReconcilesAsync(second.AccountId, expectedBalance: 0.00m);
        await AssertGlobalLedgerEquationHoldsAsync();
    }

    [Fact]
    public async Task should_reject_appending_postings_to_committed_journal_even_when_spoofing_session_guc_and_support_savepoints()
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var user = await api.RegisterAsync();
        var first = await api.OpenAccountAsync(user.AccessToken);
        var second = await api.OpenAccountAsync(user.AccessToken);

        await api.DepositAsync(user.AccessToken, first.AccountId, 100.00m, $"dep-{Guid.NewGuid():N}");
        var transfer = await api.TransferAsync(
            user.AccessToken,
            first.AccountId,
            second.AccountId,
            25.00m,
            $"tx-{Guid.NewGuid():N}");

        var committedJournal = await factory.ExecuteDbContextAsync(db =>
            db.JournalEntries.AsNoTracking().SingleAsync(je =>
                je.OperationType == "Transfer" && je.OperationId == transfer.TransferId));
        var firstLedger = await factory.ExecuteDbContextAsync(db =>
            db.LedgerAccounts.AsNoTracking().SingleAsync(la => la.BankingAccountId == first.AccountId));

        await using var connection = new NpgsqlConnection(factory.PostgresConnectionString);
        await connection.OpenAsync();

        // 1. Spoofing the legacy session GUC ledgerforge.open_journal_<id> must NOT allow appending postings to a committed journal.
        await using (var spoofTx = await connection.BeginTransactionAsync())
        {
            var gucName = $"ledgerforge.open_journal_{committedJournal.Id.ToString().Replace('-', '_')}";
            var extraAssetId = Guid.NewGuid();
            await using var cmd = new NpgsqlCommand("""
                SELECT set_config(@p0, 'true', true);

                INSERT INTO ledger_accounts (id, banking_account_id, account_type, currency, created_at)
                VALUES (@p1, NULL, 'Asset', 'USD', NOW());

                INSERT INTO journal_postings (id, journal_entry_id, ledger_account_id, direction, amount_minor_units, currency)
                VALUES
                    (gen_random_uuid(), @p2, '00000000-0000-0000-0000-000000000001', 'Debit', 1000, 'USD'),
                    (gen_random_uuid(), @p2, @p1, 'Credit', 1000, 'USD');
                """, connection, spoofTx);
            cmd.Parameters.AddWithValue("p0", gucName);
            cmd.Parameters.AddWithValue("p1", extraAssetId);
            cmd.Parameters.AddWithValue("p2", committedJournal.Id);
            await cmd.ExecuteNonQueryAsync();

            var error = await Assert.ThrowsAsync<PostgresException>(() => spoofTx.CommitAsync());
            Assert.Equal("23514", error.SqlState);
        }

        // 2. Legitimate multi-savepoint transaction creating a journal entry before SAVEPOINT and postings inside SAVEPOINT must succeed.
        await using (var savepointTx = await connection.BeginTransactionAsync())
        {
            var depOperationId = Guid.NewGuid();
            var journalId = Guid.NewGuid();
            await using var cmd = new NpgsqlCommand("""
                UPDATE accounts_read_model
                SET balance = balance + 15.00,
                    version = version + 1
                WHERE id = @p0;

                INSERT INTO event_store
                    (id, aggregate_id, aggregate_type, event_type, event_version, aggregate_version, payload, metadata, occurred_on, correlation_id)
                SELECT
                    gen_random_uuid(),
                    @p0,
                    'Account',
                    'Banking.Domain.Accounts.Events.MoneyDeposited, Banking.Domain',
                    1,
                    a.version,
                    jsonb_build_object(
                        'accountId', jsonb_build_object('value', @p0),
                        'amount', jsonb_build_object('amount', 15.00),
                        'balanceAfter', jsonb_build_object('amount', a.balance),
                        'description', 'savepoint deposit',
                        'eventId', gen_random_uuid(),
                        'occurredOn', NOW()),
                    '{}'::jsonb,
                    NOW(),
                    gen_random_uuid()
                FROM accounts_read_model a
                WHERE a.id = @p0;

                INSERT INTO statement_entries_read_model
                    (id, account_id, operation_id, operation_type, direction, amount, balance_after, description, occurred_on)
                VALUES
                    (gen_random_uuid(), @p0, @p1, 'Deposit', 'Credit', 15.00, 90.00, 'savepoint deposit', NOW());

                SAVEPOINT sp_journal_entry;

                INSERT INTO journal_entries (id, operation_type, operation_id, currency, occurred_on)
                VALUES (@p2, 'Deposit', @p1, 'USD', NOW());

                RELEASE SAVEPOINT sp_journal_entry;

                SAVEPOINT sp_aborted_attempt;
                INSERT INTO journal_postings (id, journal_entry_id, ledger_account_id, direction, amount_minor_units, currency)
                VALUES (gen_random_uuid(), @p2, '00000000-0000-0000-0000-000000000001', 'Debit', 99999, 'USD');
                ROLLBACK TO SAVEPOINT sp_aborted_attempt;

                SAVEPOINT sp_journal_postings;

                INSERT INTO journal_postings (id, journal_entry_id, ledger_account_id, direction, amount_minor_units, currency)
                VALUES
                    (gen_random_uuid(), @p2, '00000000-0000-0000-0000-000000000001', 'Debit', 1500, 'USD'),
                    (gen_random_uuid(), @p2, @p3, 'Credit', 1500, 'USD');

                RELEASE SAVEPOINT sp_journal_postings;
                """, connection, savepointTx);
            cmd.Parameters.AddWithValue("p0", first.AccountId);
            cmd.Parameters.AddWithValue("p1", depOperationId);
            cmd.Parameters.AddWithValue("p2", journalId);
            cmd.Parameters.AddWithValue("p3", firstLedger.Id);
            await cmd.ExecuteNonQueryAsync();

            await savepointTx.CommitAsync();
        }

        await AssertAccountReconcilesAsync(first.AccountId, expectedBalance: 90.00m);
        await AssertAccountReconcilesAsync(second.AccountId, expectedBalance: 25.00m);
        await AssertGlobalLedgerEquationHoldsAsync();
    }

    [Fact]
    public async Task should_reject_cutover_when_historical_balance_or_statements_or_transfers_contradict_event_store()
    {
        await using var connection = new NpgsqlConnection(factory.PostgresConnectionString);
        await connection.OpenAsync();

        // 1. Account in accounts_read_model with positive balance ($500.00) but NO event_store history must abort cutover.
        await using (var unbackedAccountTx = await connection.BeginTransactionAsync())
        {
            await using var cmd = new NpgsqlCommand("""
                INSERT INTO accounts_read_model
                    (id, owner_user_id, status, balance, version, created_at, updated_at)
                VALUES
                    (@p0, @p1, 'Active', 500.00, 1, NOW(), NOW());

                SELECT ledger_reconcile_cutover_balances();
                """, connection, unbackedAccountTx);
            cmd.Parameters.AddWithValue("p0", Guid.NewGuid());
            cmd.Parameters.AddWithValue("p1", Guid.NewGuid());

            var error = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
            Assert.Equal("23514", error.SqlState);
            await unbackedAccountTx.RollbackAsync();
        }

        // 2. Account where existing journal postings ($200.00) exceed accounts_read_model.balance ($50.00) (delta < 0)
        // must abort cutover rather than manufacturing a negative compensating OpeningBalance journal.
        await using (var negativeDeltaTx = await connection.BeginTransactionAsync())
        {
            var accountId = Guid.NewGuid();
            var ownerId = Guid.NewGuid();
            var ledgerAccountId = Guid.NewGuid();
            var depOpId = Guid.NewGuid();
            var journalId = Guid.NewGuid();

            await using var cmd = new NpgsqlCommand("""
                INSERT INTO accounts_read_model
                    (id, owner_user_id, status, balance, version, created_at, updated_at)
                VALUES
                    (@p0, @p1, 'Active', 50.00, 2, NOW(), NOW());

                INSERT INTO event_store
                    (id, aggregate_id, aggregate_type, event_type, event_version, aggregate_version, payload, metadata, occurred_on, correlation_id)
                VALUES
                    (gen_random_uuid(), @p0, 'Account', 'Banking.Domain.Accounts.Events.AccountOpened, Banking.Domain', 1, 1,
                     jsonb_build_object('accountId', jsonb_build_object('value', @p0), 'ownerUserId', jsonb_build_object('value', @p1), 'initialBalance', jsonb_build_object('amount', 0), 'eventId', gen_random_uuid(), 'occurredOn', NOW()),
                     '{}'::jsonb, NOW(), gen_random_uuid()),
                    (gen_random_uuid(), @p0, 'Account', 'Banking.Domain.Accounts.Events.MoneyDeposited, Banking.Domain', 1, 2,
                     jsonb_build_object('accountId', jsonb_build_object('value', @p0), 'amount', jsonb_build_object('amount', 50.00), 'balanceAfter', jsonb_build_object('amount', 50.00), 'description', 'dep', 'eventId', gen_random_uuid(), 'occurredOn', NOW()),
                     '{}'::jsonb, NOW(), gen_random_uuid());

                INSERT INTO ledger_accounts (id, banking_account_id, account_type, currency, created_at)
                VALUES (@p2, @p0, 'Liability', 'USD', NOW());

                INSERT INTO statement_entries_read_model
                    (id, account_id, operation_id, operation_type, direction, amount, balance_after, description, occurred_on)
                VALUES
                    (gen_random_uuid(), @p0, @p3, 'Deposit', 'Credit', 50.00, 50.00, 'deposit', NOW());

                INSERT INTO journal_entries (id, operation_type, operation_id, currency, occurred_on)
                VALUES (@p4, 'Deposit', @p3, 'USD', NOW());

                INSERT INTO journal_postings (id, journal_entry_id, ledger_account_id, direction, amount_minor_units, currency)
                VALUES
                    (gen_random_uuid(), @p4, '00000000-0000-0000-0000-000000000001', 'Debit', 20000, 'USD'),
                    (gen_random_uuid(), @p4, @p2, 'Credit', 20000, 'USD');

                SELECT ledger_reconcile_cutover_balances();
                """, connection, negativeDeltaTx);
            cmd.Parameters.AddWithValue("p0", accountId);
            cmd.Parameters.AddWithValue("p1", ownerId);
            cmd.Parameters.AddWithValue("p2", ledgerAccountId);
            cmd.Parameters.AddWithValue("p3", depOpId);
            cmd.Parameters.AddWithValue("p4", journalId);

            var error = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
            Assert.Equal("23514", error.SqlState);
            await negativeDeltaTx.RollbackAsync();
        }

        // 3. Account where accounts_read_model.balance ($400.00) contradicts event_store ($250.00) must abort cutover.
        await using (var driftedProjectionTx = await connection.BeginTransactionAsync())
        {
            var accountId = Guid.NewGuid();
            var ownerId = Guid.NewGuid();
            await using var cmd = new NpgsqlCommand("""
                INSERT INTO accounts_read_model
                    (id, owner_user_id, status, balance, version, created_at, updated_at)
                VALUES
                    (@p0, @p1, 'Active', 400.00, 2, NOW(), NOW());

                INSERT INTO event_store
                    (id, aggregate_id, aggregate_type, event_type, event_version, aggregate_version, payload, metadata, occurred_on, correlation_id)
                VALUES
                    (gen_random_uuid(), @p0, 'Account', 'Banking.Domain.Accounts.Events.AccountOpened, Banking.Domain', 1, 1,
                     jsonb_build_object('accountId', jsonb_build_object('value', @p0), 'ownerUserId', jsonb_build_object('value', @p1), 'initialBalance', jsonb_build_object('amount', 0), 'eventId', gen_random_uuid(), 'occurredOn', NOW()),
                     '{}'::jsonb, NOW(), gen_random_uuid()),
                    (gen_random_uuid(), @p0, 'Account', 'Banking.Domain.Accounts.Events.MoneyDeposited, Banking.Domain', 1, 2,
                     jsonb_build_object('accountId', jsonb_build_object('value', @p0), 'amount', jsonb_build_object('amount', 250.00), 'balanceAfter', jsonb_build_object('amount', 250.00), 'description', 'dep', 'eventId', gen_random_uuid(), 'occurredOn', NOW()),
                     '{}'::jsonb, NOW(), gen_random_uuid());

                SELECT ledger_reconcile_cutover_balances();
                """, connection, driftedProjectionTx);
            cmd.Parameters.AddWithValue("p0", accountId);
            cmd.Parameters.AddWithValue("p1", ownerId);

            var error = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
            Assert.Equal("23514", error.SqlState);
            await driftedProjectionTx.RollbackAsync();
        }

        // 4. Full representative legacy history (pre-existing accounts, deposits, internal transfers, and PIX transfers
        // without pre-existing journal entries) reconciles cleanly via cutover!
        var legacySourceId = Guid.NewGuid();
        var legacyDestId = Guid.NewGuid();
        var legacyOwnerId = Guid.NewGuid();
        var legacyDepositOpId = Guid.NewGuid();
        var legacyTransferId = Guid.NewGuid();
        var legacyPixTransferId = Guid.NewGuid();

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var eventStore = scope.ServiceProvider.GetRequiredService<IEventStore>();
            var db = scope.ServiceProvider.GetRequiredService<Banking.Infrastructure.Persistence.BankingDbContext>();
            await using var cutoverTx = await db.Database.BeginTransactionAsync();

            var source = Account.Open(new AccountId(legacySourceId), new UserId(legacyOwnerId));
            var dest = Account.Open(new AccountId(legacyDestId), new UserId(legacyOwnerId));

            source.Deposit(Money.FromOperationAmount(300.00m), "legacy deposit");
            source.TransferTo(dest, Money.FromOperationAmount(70.00m), "legacy internal transfer");
            source.TransferTo(dest, Money.FromOperationAmount(30.00m), "legacy pix transfer");

            await eventStore.AppendAsync(
                source.Id,
                "Account",
                expectedVersion: 0,
                source.UncommittedEvents,
                new EventMetadata(Guid.NewGuid(), null, new UserId(legacyOwnerId)));

            await eventStore.AppendAsync(
                dest.Id,
                "Account",
                expectedVersion: 0,
                dest.UncommittedEvents,
                new EventMetadata(Guid.NewGuid(), null, new UserId(legacyOwnerId)));

            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO accounts_read_model (id, owner_user_id, status, balance, version, created_at, updated_at)
                VALUES
                    ({legacySourceId}, {legacyOwnerId}, 'Active', 200.00, {source.Version}, NOW(), NOW()),
                    ({legacyDestId}, {legacyOwnerId}, 'Active', 100.00, {dest.Version}, NOW(), NOW());

                INSERT INTO statement_entries_read_model
                    (id, account_id, operation_id, operation_type, direction, amount, balance_after, description, occurred_on)
                VALUES
                    (gen_random_uuid(), {legacySourceId}, {legacyDepositOpId}, 'Deposit', 'Credit', 300.00, 300.00, 'legacy deposit', NOW()),
                    (gen_random_uuid(), {legacySourceId}, {legacyTransferId}, 'Transfer', 'Debit', 70.00, 230.00, 'legacy internal transfer', NOW()),
                    (gen_random_uuid(), {legacyDestId}, {legacyTransferId}, 'Transfer', 'Credit', 70.00, 70.00, 'legacy internal transfer', NOW()),
                    (gen_random_uuid(), {legacySourceId}, {legacyPixTransferId}, 'Transfer', 'Debit', 30.00, 200.00, 'legacy pix transfer', NOW()),
                    (gen_random_uuid(), {legacyDestId}, {legacyPixTransferId}, 'Transfer', 'Credit', 30.00, 100.00, 'legacy pix transfer', NOW());

                INSERT INTO transfers_read_model
                    (id, source_account_id, destination_account_id, owner_user_id, amount, status, description, occurred_on)
                VALUES
                    ({legacyTransferId}, {legacySourceId}, {legacyDestId}, {legacyOwnerId}, 70.00, 'Completed', 'legacy internal transfer', NOW()),
                    ({legacyPixTransferId}, {legacySourceId}, {legacyDestId}, {legacyOwnerId}, 30.00, 'Completed', 'legacy pix transfer', NOW());

                SELECT ledger_reconcile_cutover_balances();
                """);

            await cutoverTx.CommitAsync();
        }

        await AssertAccountReconcilesAsync(legacySourceId, expectedBalance: 200.00m);
        await AssertAccountReconcilesAsync(legacyDestId, expectedBalance: 100.00m);
        await AssertGlobalLedgerEquationHoldsAsync();
    }

    [Fact]
    public async Task should_support_demo_session_provisioning_and_subsequent_deposits_and_transfers_with_full_ledger_reconciliation()
    {
        using var demoHost = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.PostConfigure<Banking.Infrastructure.Demo.DemoSessionOptions>(options =>
            {
                options.Enabled = true;
                options.MaxSessionsPerDay = 10_000;
                options.MaxSessionsPerIpPerHour = 10_000;
            });
        }));
        using var client = demoHost.CreateClient();
        var api = new BankingApiClient(client);

        using var provisionResponse = await client.PostAsync("/api/v1/demo/sessions", null);
        Assert.Equal(HttpStatusCode.Created, provisionResponse.StatusCode);
        var demoSession = await System.Net.Http.Json.HttpContentJsonExtensions
            .ReadFromJsonAsync<Banking.Application.Demo.DemoSessionResponse>(provisionResponse.Content);

        Assert.NotNull(demoSession);
        Assert.Equal(2, demoSession.Accounts.Count);

        var checking = demoSession.Accounts.Single(a => a.Name == "Demo Checking");
        var savings = demoSession.Accounts.Single(a => a.Name == "Demo Savings");

        Assert.Equal(1000.00m, checking.Balance);
        Assert.Equal(0.00m, savings.Balance);

        await api.DepositAsync(
            demoSession.AccessToken,
            savings.AccountId,
            50.00m,
            $"demo-dep-{Guid.NewGuid():N}",
            "demo savings deposit");

        await api.TransferAsync(
            demoSession.AccessToken,
            checking.AccountId,
            savings.AccountId,
            75.50m,
            $"demo-tx-{Guid.NewGuid():N}",
            "demo savings transfer");

        await AssertAccountReconcilesAsync(checking.AccountId, expectedBalance: 924.50m);
        await AssertAccountReconcilesAsync(savings.AccountId, expectedBalance: 125.50m);
        await AssertGlobalLedgerEquationHoldsAsync();
    }

    [Fact]
    public async Task should_have_consistent_ef_core_model_snapshot_with_no_pending_model_changes()
    {
        var hasPendingChanges = await factory.ExecuteDbContextAsync(db =>
        {
            var designTimeModel = Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions
                .GetService<Microsoft.EntityFrameworkCore.Metadata.IDesignTimeModel>(db)
                .Model;
            var entityType = designTimeModel.FindEntityType(typeof(Banking.Infrastructure.Accounts.AccountReadModel))!;
            var checkConstraints = entityType.GetCheckConstraints().ToArray();
            Assert.Contains(
                checkConstraints,
                c => c.Name == "ck_accounts_read_model_non_negative_balance" && c.Sql == "balance >= 0");

            return Task.FromResult(db.Database.HasPendingModelChanges());
        });

        Assert.False(hasPendingChanges);
    }

    private async Task AssertAccountReconcilesAsync(Guid bankingAccountId, decimal expectedBalance)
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

        var expectedMinorUnits = expectedBalance == 0m
            ? 0L
            : UsdMinorUnits.FromDecimal(expectedBalance);

        Assert.Equal(expectedBalance, projection.Balance);
        Assert.Equal(expectedBalance, rehydrated.Balance.Amount);
        Assert.Equal(rehydrated.Version, projection.Version);
        Assert.Equal(expectedMinorUnits, netLiabilityMinorUnits);
        Assert.Equal(projection.Balance, netLiabilityMinorUnits / 100m);
    }

    private async Task AssertGlobalLedgerEquationHoldsAsync()
    {
        await factory.ExecuteDbContextAsync(async db =>
        {
            var totalProjectionMinorUnits = await db.AccountsReadModel
                .AsNoTracking()
                .SumAsync(a => (long)Math.Round(a.Balance * 100m));

            var assetPostings = await (
                from jp in db.JournalPostings.AsNoTracking()
                join la in db.LedgerAccounts.AsNoTracking() on jp.LedgerAccountId equals la.Id
                where la.AccountType == "Asset"
                select new { jp.Direction, jp.AmountMinorUnits })
                .ToListAsync();

            var liabilityPostings = await (
                from jp in db.JournalPostings.AsNoTracking()
                join la in db.LedgerAccounts.AsNoTracking() on jp.LedgerAccountId equals la.Id
                where la.AccountType == "Liability"
                select new { jp.Direction, jp.AmountMinorUnits })
                .ToListAsync();

            var netAssetDebits = assetPostings
                .Sum(p => p.Direction == "Debit" ? p.AmountMinorUnits : -p.AmountMinorUnits);

            var netLiabilityCredits = liabilityPostings
                .Sum(p => p.Direction == "Credit" ? p.AmountMinorUnits : -p.AmountMinorUnits);

            Assert.Equal(netAssetDebits, netLiabilityCredits);
            Assert.Equal(totalProjectionMinorUnits, netLiabilityCredits);
            return true;
        });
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
