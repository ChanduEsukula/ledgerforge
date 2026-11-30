using Banking.Application.Ledger;
using Banking.Domain.Exceptions;
using Banking.Domain.ValueObjects;
using static Banking.Application.Ledger.OperationReconciliation;

namespace Banking.UnitTests.Ledger;

public sealed class OperationReconciliationTests
{
    private static readonly Guid Id = Guid.NewGuid(), Source = Guid.NewGuid(), Destination = Guid.NewGuid(), Journal = Guid.NewGuid();
    private static readonly Transfer Transfer = new(Id, Source, Destination, 20m, "Completed");
    private static readonly Entry Entry = new(Journal, "Transfer", Id);
    private static readonly Posting[] Postings = [new(Journal, Source, "Debit", 2000, "USD"), new(Journal, Destination, "Credit", 2000, "USD")];
    private static readonly Statement[] Statements = [new(Id, "Transfer", Source, "Debit", 20m), new(Id, "Transfer", Destination, "Credit", 20m)];

    [Fact]
    public void Matching_operation_reconciles() => Assert.Empty(Compare([Transfer], [Entry], Postings, Statements));

    [Theory]
    [InlineData("missing_journal")]
    [InlineData("duplicate_journal")]
    [InlineData("duplicate_transfer")]
    [InlineData("missing_transfer")]
    [InlineData("journal_amount_or_account_mismatch")]
    [InlineData("statement_missing_duplicate_or_mismatched")]
    public void Detects_operation_discrepancies_even_when_global_totals_can_balance(string code)
    {
        var findings = Compare(code == "missing_transfer" ? [] : code == "duplicate_transfer" ? [Transfer, Transfer] : [Transfer],
            code == "missing_journal" ? [] : code == "duplicate_journal" ? [Entry, Entry with { Id = Guid.NewGuid() }] : [Entry],
            code == "journal_amount_or_account_mismatch" ? Postings.Select(x => x with { Amount = 1900 }) : Postings,
            code == "statement_missing_duplicate_or_mismatched" ? Statements.Concat([Statements[0]]) : Statements);
        Assert.Contains(findings, x => x.Code == code && x.OperationId == Id);
    }
    [Fact]
    public void Detects_deposit_missing_and_duplicate_comparison_records()
    {
        var deposit = new Statement(Id, "Deposit", Source, "Credit", 20m);
        Assert.Contains(Compare([], [], [], [deposit]), x => x.Code == "missing_journal");
        Assert.Contains(Compare([], [new(Journal, "Deposit", Id)], [], []), x => x.Code == "missing_statement");
        Assert.Contains(Compare([], [], [], [deposit, deposit]), x => x.Code == "duplicate_statement");
    }
    [Theory]
    [InlineData("0.001")]
    [InlineData("10.125")]
    [InlineData("10000000000000000")]
    public void Financial_operations_reject_fractional_cents_and_database_overflow(string value) =>
        Assert.Throws<InvalidMoneyAmountException>(() => Money.FromOperationAmount(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void Balance_addition_cannot_overflow_database_capacity() =>
        Assert.Throws<InvalidMoneyAmountException>(() => new Money(9_999_999_999_999_999.99m) + new Money(0.01m));
}
