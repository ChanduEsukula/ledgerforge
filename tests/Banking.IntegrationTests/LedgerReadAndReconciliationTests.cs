using System.Net;
using Banking.Api.Controllers;
using Banking.Application.Auth;
using Banking.Application.Ledger;
using Banking.Domain.Ledger;
using Banking.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;

namespace Banking.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class LedgerReadAndReconciliationTests(BankingApiFactory factory)
{
    [Fact]
    public async Task GetAccountEntries_ReturnsDoubleEntryPostingHistoryAndMatchesOperationalBalance()
    {
        using var httpClient = factory.CreateClient();
        var api = new BankingApiClient(httpClient);

        var alice = await api.RegisterAsync();
        var bob = await api.RegisterAsync();

        var aliceAccount = await api.OpenAccountAsync(alice.AccessToken);
        var bobAccount = await api.OpenAccountAsync(bob.AccessToken);

        var deposit = await api.DepositAsync(
            alice.AccessToken,
            aliceAccount.AccountId,
            250.75m,
            $"ledger-read-dep-{Guid.NewGuid():N}");

        var transfer = await api.TransferAsync(
            alice.AccessToken,
            aliceAccount.AccountId,
            bobAccount.AccountId,
            80.25m,
            $"ledger-read-tr-{Guid.NewGuid():N}");

        var pixKey = $"bob-ledger-{Guid.NewGuid():N}@test.com";

        await api.RegisterPixKeyAsync(
            bob.AccessToken,
            bobAccount.AccountId,
            pixKey);

        var pixPayment = await api.PayPixAsync(
            alice.AccessToken,
            aliceAccount.AccountId,
            pixKey,
            20.50m,
            $"ledger-read-pix-{Guid.NewGuid():N}");

        var aliceEntries = await api.GetLedgerAccountEntriesAsync(
            alice.AccessToken,
            aliceAccount.AccountId);

        var bobEntries = await api.GetLedgerAccountEntriesAsync(
            bob.AccessToken,
            bobAccount.AccountId);

        Assert.Equal(aliceAccount.AccountId, aliceEntries.AccountId);
        Assert.Equal("Liability", aliceEntries.AccountType);
        Assert.Equal("USD", aliceEntries.Currency);
        Assert.Equal(15000L, aliceEntries.NetBalanceMinorUnits);
        Assert.Equal(150.00m, aliceEntries.NetBalance);
        Assert.Equal(3, aliceEntries.TotalEntries);
        Assert.Equal(3, aliceEntries.Entries.Count);

        // PIX payment
        var pixEntry = Assert.Single(
            aliceEntries.Entries,
            entry => entry.OperationId == pixPayment.TransferId);

        Assert.Equal("Transfer", pixEntry.OperationType);
        Assert.Equal("Debit", pixEntry.Direction);
        Assert.Equal(2050L, pixEntry.AmountMinorUnits);
        Assert.Equal(20.50m, pixEntry.Amount);

        // Standard transfer
        var transferEntry = Assert.Single(
            aliceEntries.Entries,
            entry => entry.OperationId == transfer.TransferId);

        Assert.Equal("Transfer", transferEntry.OperationType);
        Assert.Equal("Debit", transferEntry.Direction);
        Assert.Equal(8025L, transferEntry.AmountMinorUnits);
        Assert.Equal(80.25m, transferEntry.Amount);

        Assert.Equal(
            TruncateToPostgresMicroseconds(transfer.OccurredOn),
            transferEntry.OccurredOn);

        // Deposit
        var depositEntry = Assert.Single(
            aliceEntries.Entries,
            entry => entry.OperationType == "Deposit");

        Assert.Equal("Credit", depositEntry.Direction);
        Assert.Equal(25075L, depositEntry.AmountMinorUnits);
        Assert.Equal(250.75m, depositEntry.Amount);

        Assert.Equal(
            TruncateToPostgresMicroseconds(deposit.OccurredOn),
            depositEntry.OccurredOn);

        // Recipient account
        Assert.Equal(bobAccount.AccountId, bobEntries.AccountId);
        Assert.Equal(10075L, bobEntries.NetBalanceMinorUnits);
        Assert.Equal(100.75m, bobEntries.NetBalance);
        Assert.Equal(2, bobEntries.TotalEntries);

        Assert.All(
            bobEntries.Entries,
            entry => Assert.Equal("Credit", entry.Direction));
    }

    [Fact]
    public async Task GetAccountEntries_SupportsPaginationAndDateFiltering()
    {
        using var httpClient = factory.CreateClient();
        var api = new BankingApiClient(httpClient);

        var user = await api.RegisterAsync();
        var account = await api.OpenAccountAsync(user.AccessToken);

        var firstDeposit = await api.DepositAsync(
            user.AccessToken,
            account.AccountId,
            10.00m,
            $"page-dep-1-{Guid.NewGuid():N}");

        var secondDeposit = await api.DepositAsync(
            user.AccessToken,
            account.AccountId,
            20.00m,
            $"page-dep-2-{Guid.NewGuid():N}");

        var thirdDeposit = await api.DepositAsync(
            user.AccessToken,
            account.AccountId,
            30.00m,
            $"page-dep-3-{Guid.NewGuid():N}");

        var page1 = await api.GetLedgerAccountEntriesAsync(
            user.AccessToken,
            account.AccountId,
            page: 1,
            pageSize: 2);

        var page2 = await api.GetLedgerAccountEntriesAsync(
            user.AccessToken,
            account.AccountId,
            page: 2,
            pageSize: 2);

        Assert.Equal(3, page1.TotalEntries);
        Assert.Equal(2, page1.Entries.Count);
        Assert.Equal(3, page2.TotalEntries);
        Assert.Single(page2.Entries);
        Assert.Equal(6000L, page1.NetBalanceMinorUnits);
        Assert.Equal(60.00m, page1.NetBalance);

        var fromFilter = Uri.EscapeDataString(
            TruncateToPostgresMicroseconds(
                secondDeposit.OccurredOn).ToString("O"));

        var toFilter = Uri.EscapeDataString(
            TruncateToPostgresMicroseconds(
                thirdDeposit.OccurredOn)
                .AddMicroseconds(1)
                .ToString("O"));

        using var filteredRequest = BankingApiClient.CreateRequest(
            HttpMethod.Get,
            $"/api/v1/ledger/accounts/{account.AccountId}/entries" +
            $"?from={fromFilter}&to={toFilter}&page=1&pageSize=10",
            user.AccessToken);

        using var filteredResponse =
            await httpClient.SendAsync(filteredRequest);

        Assert.Equal(
            HttpStatusCode.OK,
            filteredResponse.StatusCode);

        var filtered =
            await BankingApiClient.ReadAsync<PagedLedgerAccountEntriesResponse>(
                filteredResponse);

        Assert.True(filtered.TotalEntries >= 2);

        Assert.DoesNotContain(
            filtered.Entries,
            entry => entry.OccurredOn <
                TruncateToPostgresMicroseconds(
                    secondDeposit.OccurredOn));

        _ = firstDeposit;
    }

    [Fact]
    public async Task GetAccountEntries_EnforcesOwnershipAndNotFound()
    {
        using var httpClient = factory.CreateClient();
        var api = new BankingApiClient(httpClient);

        var owner = await api.RegisterAsync();
        var stranger = await api.RegisterAsync();

        var ownerAccount =
            await api.OpenAccountAsync(owner.AccessToken);

        using var forbiddenRequest = BankingApiClient.CreateRequest(
            HttpMethod.Get,
            $"/api/v1/ledger/accounts/{ownerAccount.AccountId}/entries",
            stranger.AccessToken);

        using var forbiddenResponse =
            await httpClient.SendAsync(forbiddenRequest);

        Assert.Equal(
            HttpStatusCode.Forbidden,
            forbiddenResponse.StatusCode);

        using var notFoundRequest = BankingApiClient.CreateRequest(
            HttpMethod.Get,
            $"/api/v1/ledger/accounts/{Guid.NewGuid()}/entries",
            owner.AccessToken);

        using var notFoundResponse =
            await httpClient.SendAsync(notFoundRequest);

        Assert.Equal(
            HttpStatusCode.NotFound,
            notFoundResponse.StatusCode);
    }

    [Fact]
    public async Task GetJournalEntryById_ReturnsBalancedPostingsAndEnforcesCounterpartyAccess()
    {
        using var httpClient = factory.CreateClient();
        var api = new BankingApiClient(httpClient);

        var sender = await api.RegisterAsync();
        var recipient = await api.RegisterAsync();
        var outsider = await api.RegisterAsync();

        var senderAccount =
            await api.OpenAccountAsync(sender.AccessToken);

        var recipientAccount =
            await api.OpenAccountAsync(recipient.AccessToken);

        var deposit = await api.DepositAsync(
            sender.AccessToken,
            senderAccount.AccountId,
            120.00m,
            $"je-dep-{Guid.NewGuid():N}");

        var transfer = await api.TransferAsync(
            sender.AccessToken,
            senderAccount.AccountId,
            recipientAccount.AccountId,
            45.50m,
            $"je-tr-{Guid.NewGuid():N}");

        var senderEntries = await api.GetLedgerAccountEntriesAsync(
            sender.AccessToken,
            senderAccount.AccountId);

        var depositEntryRef = Assert.Single(
            senderEntries.Entries,
            entry => entry.OperationType == "Deposit");

        var transferEntryRef = Assert.Single(
            senderEntries.Entries,
            entry => entry.OperationId == transfer.TransferId);

        var depositJournal = await api.GetJournalEntryAsync(
            sender.AccessToken,
            depositEntryRef.JournalEntryId);

        Assert.Equal(
            depositEntryRef.JournalEntryId,
            depositJournal.JournalEntryId);

        Assert.Equal("Deposit", depositJournal.OperationType);
        Assert.Equal("USD", depositJournal.Currency);
        Assert.True(depositJournal.IsBalanced);
        Assert.Equal(12000L, depositJournal.TotalDebitsMinorUnits);
        Assert.Equal(12000L, depositJournal.TotalCreditsMinorUnits);
        Assert.Equal(120.00m, depositJournal.TotalDebits);
        Assert.Equal(120.00m, depositJournal.TotalCredits);

        Assert.Equal(
            TruncateToPostgresMicroseconds(deposit.OccurredOn),
            depositJournal.OccurredOn);

        Assert.Equal(2, depositJournal.Postings.Count);

        var clearingLeg = Assert.Single(
            depositJournal.Postings,
            posting => posting.Direction == "Debit");

        Assert.Equal(
            LedgerAccount.SimulatedUsdClearingAccountId,
            clearingLeg.LedgerAccountId);

        Assert.Null(clearingLeg.BankingAccountId);
        Assert.Equal("Asset", clearingLeg.AccountType);
        Assert.Equal(12000L, clearingLeg.AmountMinorUnits);

        var customerDepositLeg = Assert.Single(
            depositJournal.Postings,
            posting => posting.Direction == "Credit");

        Assert.Equal(
            senderAccount.AccountId,
            customerDepositLeg.BankingAccountId);

        Assert.Equal("Liability", customerDepositLeg.AccountType);
        Assert.Equal(12000L, customerDepositLeg.AmountMinorUnits);

        // Sender and recipient can inspect the same transfer journal.
        var transferJournalForSender = await api.GetJournalEntryAsync(
            sender.AccessToken,
            transferEntryRef.JournalEntryId);

        var transferJournalForRecipient = await api.GetJournalEntryAsync(
            recipient.AccessToken,
            transferEntryRef.JournalEntryId);

        Assert.Equal(
            transferJournalForSender.JournalEntryId,
            transferJournalForRecipient.JournalEntryId);

        Assert.Equal(
            "Transfer",
            transferJournalForSender.OperationType);

        Assert.Equal(
            transfer.TransferId,
            transferJournalForSender.OperationId);

        Assert.True(transferJournalForSender.IsBalanced);

        Assert.Equal(
            4550L,
            transferJournalForSender.TotalDebitsMinorUnits);

        Assert.Equal(
            4550L,
            transferJournalForSender.TotalCreditsMinorUnits);

        Assert.Equal(
            TruncateToPostgresMicroseconds(transfer.OccurredOn),
            transferJournalForSender.OccurredOn);

        var sourceDebitLeg = Assert.Single(
            transferJournalForSender.Postings,
            posting => posting.Direction == "Debit");

        Assert.Equal(
            senderAccount.AccountId,
            sourceDebitLeg.BankingAccountId);

        Assert.Equal("Liability", sourceDebitLeg.AccountType);

        var destinationCreditLeg = Assert.Single(
            transferJournalForSender.Postings,
            posting => posting.Direction == "Credit");

        Assert.Equal(
            recipientAccount.AccountId,
            destinationCreditLeg.BankingAccountId);

        Assert.Equal("Liability", destinationCreditLeg.AccountType);

        // Unrelated customers must not inspect the journal entry.
        using var outsiderRequest = BankingApiClient.CreateRequest(
            HttpMethod.Get,
            $"/api/v1/ledger/journal-entries/{transferEntryRef.JournalEntryId}",
            outsider.AccessToken);

        using var outsiderResponse =
            await httpClient.SendAsync(outsiderRequest);

        Assert.Equal(
            HttpStatusCode.Forbidden,
            outsiderResponse.StatusCode);

        // Unknown journal entries return 404.
        using var missingRequest = BankingApiClient.CreateRequest(
            HttpMethod.Get,
            $"/api/v1/ledger/journal-entries/{Guid.NewGuid()}",
            sender.AccessToken);

        using var missingResponse =
            await httpClient.SendAsync(missingRequest);

        Assert.Equal(
            HttpStatusCode.NotFound,
            missingResponse.StatusCode);
    }

    [Fact]
    public async Task GetReconciliation_AndTrialBalance_VerifyGlobalDoubleEntryInvariantsAndThreeWayParity()
    {
        using var httpClient = factory.CreateClient();
        var api = new BankingApiClient(httpClient);

        var user1 = await api.RegisterAsync();
        var user2 = await api.RegisterAsync();

        var account1 =
            await api.OpenAccountAsync(user1.AccessToken);

        var account2 =
            await api.OpenAccountAsync(user2.AccessToken);

        await api.DepositAsync(
            user1.AccessToken,
            account1.AccountId,
            500.00m,
            $"rec-dep-{Guid.NewGuid():N}");

        await api.TransferAsync(
            user1.AccessToken,
            account1.AccountId,
            account2.AccountId,
            175.25m,
            $"rec-tr-{Guid.NewGuid():N}");

        // Global reconciliation is restricted to administrators.
        var admin = await RegisterAdminAsync(api);

        var reconciliation =
            await api.GetLedgerReconciliationAsync(admin.AccessToken);

        var trialBalance =
            await api.GetLedgerTrialBalanceAsync(admin.AccessToken);

        Assert.Equal("USD", reconciliation.Currency);
        Assert.True(reconciliation.TotalJournalEntries >= 2);

        Assert.Equal(
            reconciliation.TotalJournalEntries * 2,
            reconciliation.TotalJournalPostings);

        Assert.Equal(0, reconciliation.UnbalancedJournalEntries);
        Assert.True(reconciliation.TotalDebitsMinorUnits > 0);

        Assert.Equal(
            reconciliation.TotalDebitsMinorUnits,
            reconciliation.TotalCreditsMinorUnits);

        Assert.Equal(
            reconciliation.TotalDebits,
            reconciliation.TotalCredits);

        Assert.Equal(
            reconciliation.ClearingAssetNetDebitMinorUnits,
            reconciliation.CustomerLiabilityNetCreditMinorUnits);

        Assert.Equal(
            reconciliation.ClearingAssetNetDebit,
            reconciliation.CustomerLiabilityNetCredit);

        Assert.Equal(
            reconciliation.TotalCustomerAccounts,
            reconciliation.ReconciledCustomerAccounts);

        Assert.True(reconciliation.IsTrialBalanceBalanced);
        Assert.True(reconciliation.IsClearingBalancedWithCustomerLiabilities);
        Assert.True(reconciliation.AllCustomerAccountsReconciled);
        Assert.True(reconciliation.IsFullyReconciled);
        Assert.Empty(reconciliation.Discrepancies);

        Assert.True(trialBalance.IsFullyReconciled);

        Assert.Equal(
            reconciliation.TotalDebitsMinorUnits,
            trialBalance.TotalDebitsMinorUnits);

        Assert.Equal(
            reconciliation.TotalCreditsMinorUnits,
            trialBalance.TotalCreditsMinorUnits);
    }

    [Theory]
    [InlineData("/api/v1/ledger/reconciliation")]
    [InlineData("/api/v1/ledger/trial-balance")]
    public async Task GlobalLedgerReports_RejectCustomersAndUnauthenticatedRequests(
        string endpoint)
    {
        using var httpClient = factory.CreateClient();
        var api = new BankingApiClient(httpClient);

        var customer = await api.RegisterAsync();

        // Customer JWT must not authorize global reports.
        using var customerRequest = BankingApiClient.CreateRequest(
            HttpMethod.Get,
            endpoint,
            customer.AccessToken);

        using var customerResponse =
            await httpClient.SendAsync(customerRequest);

        Assert.Equal(
            HttpStatusCode.Forbidden,
            customerResponse.StatusCode);

        // No JWT must return 401 Unauthorized.
        using var anonymousResponse =
            await httpClient.GetAsync(endpoint);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            anonymousResponse.StatusCode);
    }

    private async Task<AuthResponse> RegisterAdminAsync(
        BankingApiClient api)
    {
        // Register a unique customer through the actual API.
        var registered = await api.RegisterAsync();

        Assert.Equal(UserRoles.Customer, registered.Role);

        // Promote only this user in the integration-test database.
        var updatedRows = await factory.ExecuteDbContextAsync(
            async dbContext =>
                await dbContext.Users
                    .Where(user => user.Id == registered.UserId)
                    .ExecuteUpdateAsync(
                        setters => setters.SetProperty(
                            user => user.Role,
                            UserRoles.Admin)));

        Assert.Equal(1, updatedRows);

        // Re-authenticate to obtain a signed JWT with the Admin role.
        var admin = await api.LoginAsync(registered.Email);

        Assert.Equal(UserRoles.Admin, admin.Role);

        return admin;
    }

    private static DateTimeOffset TruncateToPostgresMicroseconds(
        DateTimeOffset value) =>
        new(
            value.UtcTicks -
            (value.UtcTicks % TimeSpan.TicksPerMicrosecond),
            TimeSpan.Zero);
}
