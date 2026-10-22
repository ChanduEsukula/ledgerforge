using Banking.IntegrationTests.Support;
using Npgsql;

namespace Banking.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class LedgerIntegrityTests(BankingApiFactory factory)
{
    private async Task<NpgsqlConnection> OpenConnectionAsync()
    {
        var connection = new NpgsqlConnection(factory.PostgresConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    private static async Task ExecuteAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string sql,
        params object[] values)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);

        for (var i = 0; i < values.Length; i++)
            command.Parameters.AddWithValue($"p{i}", values[i]);

        await command.ExecuteNonQueryAsync();
    }

    private static async Task<(Guid DebitAccount, Guid CreditAccount)>
        CreateAccountsAsync(NpgsqlConnection connection, NpgsqlTransaction tx)
    {
        var debitAccount = Guid.NewGuid();
        var creditAccount = Guid.NewGuid();
        var bankingAccountId = Guid.NewGuid();
        var ownerUserId = Guid.NewGuid();

        const string sql = """
            INSERT INTO accounts_read_model
                (id, owner_user_id, status, balance, version, created_at, updated_at)
            VALUES
                (@p2, @p3, 'Active', 0, 1, NOW(), NOW());

            INSERT INTO event_store
                (id, aggregate_id, aggregate_type, event_type, event_version, aggregate_version, payload, metadata, occurred_on, correlation_id)
            VALUES (
                gen_random_uuid(),
                @p2,
                'Account',
                'Banking.Domain.Accounts.Events.AccountOpened, Banking.Domain',
                1,
                1,
                jsonb_build_object(
                    'accountId', jsonb_build_object('value', @p2),
                    'ownerUserId', jsonb_build_object('value', @p3),
                    'initialBalance', jsonb_build_object('amount', 0),
                    'eventId', gen_random_uuid(),
                    'occurredOn', NOW()),
                '{}'::jsonb,
                NOW(),
                gen_random_uuid());

            INSERT INTO ledger_accounts
                (id, banking_account_id, account_type, currency, created_at)
            VALUES
                (@p0, NULL, 'Asset', 'USD', NOW()),
                (@p1, @p2, 'Liability', 'USD', NOW());
            """;

        await ExecuteAsync(connection, tx, sql, debitAccount, creditAccount, bankingAccountId, ownerUserId);
        return (debitAccount, creditAccount);
    }

    private static async Task<Guid> InsertJournalAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction tx,
        Guid debitAccount,
        Guid creditAccount,
        long debitAmount,
        long creditAmount)
    {
        var journalId = Guid.NewGuid();

        await ExecuteAsync(connection, tx, """
            UPDATE accounts_read_model a
            SET balance = (@p1::numeric) / 100.0,
                version = 2
            FROM ledger_accounts la
            WHERE la.id = @p0
              AND la.banking_account_id = a.id;

            INSERT INTO event_store
                (id, aggregate_id, aggregate_type, event_type, event_version, aggregate_version, payload, metadata, occurred_on, correlation_id)
            SELECT
                gen_random_uuid(),
                la.banking_account_id,
                'Account',
                'Banking.Domain.Accounts.Events.MoneyDeposited, Banking.Domain',
                1,
                2,
                jsonb_build_object(
                    'accountId', jsonb_build_object('value', la.banking_account_id),
                    'amount', jsonb_build_object('amount', (@p1::numeric) / 100.0),
                    'balanceAfter', jsonb_build_object('amount', (@p1::numeric) / 100.0),
                    'description', 'opening balance',
                    'eventId', gen_random_uuid(),
                    'occurredOn', NOW()),
                '{}'::jsonb,
                NOW(),
                gen_random_uuid()
            FROM ledger_accounts la
            WHERE la.id = @p0
              AND la.banking_account_id IS NOT NULL;

            INSERT INTO journal_entries
                (id, operation_type, operation_id, currency, occurred_on)
            VALUES (
                @p2,
                'OpeningBalance',
                COALESCE(
                    (SELECT banking_account_id FROM ledger_accounts WHERE id = @p0),
                    @p3),
                'USD',
                NOW());
            """, creditAccount, creditAmount, journalId, Guid.NewGuid());

        await ExecuteAsync(connection, tx, """
            INSERT INTO journal_postings
                (id, journal_entry_id, ledger_account_id,
                 direction, amount_minor_units, currency)
            VALUES
                (@p0, @p1, @p2, 'Debit', @p3, 'USD'),
                (@p4, @p1, @p5, 'Credit', @p6, 'USD');
            """,
            Guid.NewGuid(), journalId, debitAccount, debitAmount,
            Guid.NewGuid(), creditAccount, creditAmount);

        return journalId;
    }

    [Fact]
    public async Task Balanced_journal_commits()
    {
        await using var connection = await OpenConnectionAsync();
        await using var tx = await connection.BeginTransactionAsync();

        var (debit, credit) = await CreateAccountsAsync(connection, tx);
        await InsertJournalAsync(connection, tx, debit, credit, 10000, 10000);

        await tx.CommitAsync();
    }

    [Fact]
    public async Task Unbalanced_journal_fails_at_commit()
    {
        await using var connection = await OpenConnectionAsync();
        await using var tx = await connection.BeginTransactionAsync();

        var (debit, credit) = await CreateAccountsAsync(connection, tx);
        await InsertJournalAsync(connection, tx, debit, credit, 10000, 9000);

        var error = await Assert.ThrowsAsync<PostgresException>(
            () => tx.CommitAsync());

        Assert.Equal("23514", error.SqlState);
    }

    [Fact]
    public async Task Empty_journal_fails_at_commit()
    {
        await using var connection = await OpenConnectionAsync();
        await using var tx = await connection.BeginTransactionAsync();

        await ExecuteAsync(connection, tx, """
            INSERT INTO journal_entries
                (id, operation_type, operation_id, currency, occurred_on)
            VALUES (@p0, 'LedgerIntegrityTest', @p1, 'USD', NOW());
            """, Guid.NewGuid(), Guid.NewGuid());

        var error = await Assert.ThrowsAsync<PostgresException>(
            () => tx.CommitAsync());

        Assert.Equal("23514", error.SqlState);
    }

    [Fact]
    public async Task Committed_postings_cannot_be_updated_or_deleted()
    {
        await using var connection = await OpenConnectionAsync();

        Guid journalId;
        await using (var setup = await connection.BeginTransactionAsync())
        {
            var (debit, credit) = await CreateAccountsAsync(connection, setup);
            journalId = await InsertJournalAsync(
                connection, setup, debit, credit, 5000, 5000);
            await setup.CommitAsync();
        }

        await using (var update = await connection.BeginTransactionAsync())
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() =>
                ExecuteAsync(connection, update, """
                    UPDATE journal_postings
                    SET amount_minor_units = 4000
                    WHERE journal_entry_id = @p0;
                    """, journalId));

            Assert.Equal("23514", error.SqlState);
        }

        await using (var deletion = await connection.BeginTransactionAsync())
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() =>
                ExecuteAsync(connection, deletion, """
                    DELETE FROM journal_postings
                    WHERE journal_entry_id = @p0;
                    """, journalId));

            Assert.Equal("23514", error.SqlState);
        }
    }

    [Fact]
    public async Task Duplicate_operation_is_rejected()
    {
        await using var connection = await OpenConnectionAsync();
        await using var tx = await connection.BeginTransactionAsync();

        var operationId = Guid.NewGuid();

        await ExecuteAsync(connection, tx, """
            INSERT INTO journal_entries
                (id, operation_type, operation_id, currency, occurred_on)
            VALUES (@p0, 'LedgerIntegrityTest', @p1, 'USD', NOW());
            """, Guid.NewGuid(), operationId);

        var error = await Assert.ThrowsAsync<PostgresException>(() =>
            ExecuteAsync(connection, tx, """
                INSERT INTO journal_entries
                    (id, operation_type, operation_id, currency, occurred_on)
                VALUES (@p0, 'LedgerIntegrityTest', @p1, 'USD', NOW());
                """, Guid.NewGuid(), operationId));

        Assert.Equal("23505", error.SqlState);
    }

    [Fact]
    public async Task Self_balancing_single_account_journal_fails_at_commit()
    {
        await using var connection = await OpenConnectionAsync();
        await using var tx = await connection.BeginTransactionAsync();

        var (account, _) = await CreateAccountsAsync(connection, tx);
        await InsertJournalAsync(connection, tx, account, account, 10000, 10000);

        var error = await Assert.ThrowsAsync<PostgresException>(
            () => tx.CommitAsync());

        Assert.Equal("23514", error.SqlState);
    }

    [Fact]
    public async Task Postings_cannot_be_appended_to_committed_journal()
    {
        await using var connection = await OpenConnectionAsync();

        Guid journalId;
        Guid debitAccount;
        Guid creditAccount;

        await using (var setup = await connection.BeginTransactionAsync())
        {
            (debitAccount, creditAccount) = await CreateAccountsAsync(connection, setup);
            journalId = await InsertJournalAsync(
                connection, setup, debitAccount, creditAccount, 5000, 5000);
            await setup.CommitAsync();
        }

        await using (var append = await connection.BeginTransactionAsync())
        {
            await ExecuteAsync(connection, append, """
                INSERT INTO journal_postings
                    (id, journal_entry_id, ledger_account_id,
                     direction, amount_minor_units, currency)
                VALUES
                    (@p0, @p1, @p2, 'Debit', 1000, 'USD'),
                    (@p3, @p1, @p4, 'Credit', 1000, 'USD');
                """,
                Guid.NewGuid(), journalId, debitAccount,
                Guid.NewGuid(), creditAccount);

            var error = await Assert.ThrowsAsync<PostgresException>(
                () => append.CommitAsync());

            Assert.Equal("23514", error.SqlState);
        }
    }

    [Fact]
    public async Task Unmapped_banking_account_fails_at_commit()
    {
        await using var connection = await OpenConnectionAsync();
        await using var tx = await connection.BeginTransactionAsync();

        await ExecuteAsync(connection, tx, """
            INSERT INTO accounts_read_model
                (id, owner_user_id, status, balance, version, created_at, updated_at)
            VALUES
                (@p0, @p1, 'Active', 0, 1, NOW(), NOW());
            """, Guid.NewGuid(), Guid.NewGuid());

        var error = await Assert.ThrowsAsync<PostgresException>(
            () => tx.CommitAsync());

        Assert.Equal("23514", error.SqlState);
    }

    [Fact]
    public async Task Deposit_statement_without_journal_fails_at_commit()
    {
        await using var connection = await OpenConnectionAsync();
        await using var tx = await connection.BeginTransactionAsync();

        var accountId = Guid.NewGuid();
        var ledgerAccountId = Guid.NewGuid();

        await ExecuteAsync(connection, tx, """
            INSERT INTO accounts_read_model
                (id, owner_user_id, status, balance, version, created_at, updated_at)
            VALUES
                (@p0, @p1, 'Active', 100, 2, NOW(), NOW());

            INSERT INTO ledger_accounts
                (id, banking_account_id, account_type, currency, created_at)
            VALUES
                (@p2, @p0, 'Liability', 'USD', NOW());

            INSERT INTO statement_entries_read_model
                (id, account_id, operation_id, operation_type, direction, amount, balance_after, description, occurred_on)
            VALUES
                (@p3, @p0, @p4, 'Deposit', 'Credit', 100, 100, 'unbacked deposit', NOW());
            """,
            accountId, Guid.NewGuid(), ledgerAccountId, Guid.NewGuid(), Guid.NewGuid());

        var error = await Assert.ThrowsAsync<PostgresException>(
            () => tx.CommitAsync());

        Assert.Equal("23514", error.SqlState);
    }
}
