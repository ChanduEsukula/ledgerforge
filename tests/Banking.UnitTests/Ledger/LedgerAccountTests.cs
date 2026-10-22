using Banking.Domain.Ledger;

namespace Banking.UnitTests.Ledger;

public sealed class LedgerAccountTests
{
    [Fact]
    public void Should_create_customer_liability_account()
    {
        var ledgerId = Guid.NewGuid();
        var bankingId = Guid.NewGuid();

        var account = LedgerAccount.ForCustomer(ledgerId, bankingId);

        Assert.Equal(ledgerId, account.Id);
        Assert.Equal(bankingId, account.BankingAccountId);
        Assert.Equal(LedgerAccountType.Liability, account.AccountType);
        Assert.Equal("USD", account.Currency);
    }

    [Fact]
    public void Should_create_simulated_clearing_asset()
    {
        var account = LedgerAccount.ForSimulatedClearing(Guid.NewGuid());

        Assert.Null(account.BankingAccountId);
        Assert.Equal(LedgerAccountType.Asset, account.AccountType);
        Assert.Equal("USD", account.Currency);
    }

    [Fact]
    public void Should_reject_empty_customer_identifiers()
    {
        Assert.Throws<ArgumentException>(() =>
            LedgerAccount.ForCustomer(Guid.Empty, Guid.NewGuid()));

        Assert.Throws<ArgumentException>(() =>
            LedgerAccount.ForCustomer(Guid.NewGuid(), Guid.Empty));
    }

    [Fact]
    public void Should_reject_empty_clearing_identifier()
    {
        Assert.Throws<ArgumentException>(() =>
            LedgerAccount.ForSimulatedClearing(Guid.Empty));
    }
}
