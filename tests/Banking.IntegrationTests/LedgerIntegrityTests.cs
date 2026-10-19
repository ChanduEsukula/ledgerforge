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

        const string sql = """
            INSERT INTO ledger_accounts
                (id, banking_account_id, account_type, currency, created_at)
            VALUES
                (@p0, NULL, 'Asset', 'USD', NOW()),
                (@p1, NULL, 'Asset', 'USD', NOW());
            """;

        await ExecuteAsync(connection, tx, sql, debitAccount, creditAccount);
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
            INSERT INTO journal_entries
                (id, operation_type, operation_id, currency, occurred_on)
            VALUES (@p0, 'LedgerIntegrityTest', @p1, 'USD', NOW());
            """, journalId, Guid.NewGuid());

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
}
