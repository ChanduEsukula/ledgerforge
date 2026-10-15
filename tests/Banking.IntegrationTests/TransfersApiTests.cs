using Banking.IntegrationTests.Support;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace Banking.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class TransfersApiTests(BankingApiFactory factory)
{
    [Fact]
    public async Task should_transfer_money()
    {
        using var httpClient = factory.CreateClient();
        var api = new BankingApiClient(httpClient);
        var user = await api.RegisterAsync();
        var source = await api.OpenAccountAsync(user.AccessToken);
        var destination = await api.OpenAccountAsync(user.AccessToken);

        _ = await api.DepositAsync(
            user.AccessToken,
            source.AccountId,
            100m,
            $"deposit-{Guid.NewGuid():N}");

        var transfer = await api.TransferAsync(
            user.AccessToken,
            source.AccountId,
            destination.AccountId,
            50m,
            $"transfer-{Guid.NewGuid():N}");

        transfer.TransferId.Should().NotBeEmpty();
        transfer.SourceAccountId.Should().Be(source.AccountId);
        transfer.DestinationAccountId.Should().Be(destination.AccountId);
        transfer.Amount.Should().Be(50m);
        transfer.Status.Should().Be("Completed");
    }

    [Fact]
    public async Task should_get_transfer_by_id()
    {
        using var httpClient = factory.CreateClient();
        var api = new BankingApiClient(httpClient);
        var user = await api.RegisterAsync();
        var source = await api.OpenAccountAsync(user.AccessToken);
        var destination = await api.OpenAccountAsync(user.AccessToken);

        _ = await api.DepositAsync(
            user.AccessToken,
            source.AccountId,
            100m,
            $"deposit-{Guid.NewGuid():N}");

        var transfer = await api.TransferAsync(
            user.AccessToken,
            source.AccountId,
            destination.AccountId,
            25m,
            $"transfer-{Guid.NewGuid():N}");

        using var request = BankingApiClient.CreateRequest(
            HttpMethod.Get,
            $"/api/v1/transfers/{transfer.TransferId}",
            user.AccessToken);

        using var response = await httpClient.SendAsync(request);

        response.EnsureSuccessStatusCode();

        var fetched = await BankingApiClient.ReadAsync<
            Banking.Application.Transfers.TransferResponse>(response);

        fetched.Should().BeEquivalentTo(
            transfer,
            options => options.Excluding(candidate => candidate.OccurredOn));

        fetched.OccurredOn.Should().BeCloseTo(
            transfer.OccurredOn,
            TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task should_replay_concurrent_transfers_without_duplicate_effects()
    {
        using var httpClient = factory.CreateClient();
        var api = new BankingApiClient(httpClient);

        // Create a user and two accounts.
        var user = await api.RegisterAsync();
        var source = await api.OpenAccountAsync(user.AccessToken);
        var destination = await api.OpenAccountAsync(user.AccessToken);

        // Deposit $100 into the source account.
        _ = await api.DepositAsync(
            user.AccessToken,
            source.AccountId,
            100m,
            $"deposit-{Guid.NewGuid():N}");

        // All eight requests share the same idempotency key.
        var key = $"transfer-{Guid.NewGuid():N}";

        var start = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var tasks = Enumerable.Range(0, 8).Select(async _ =>
        {
            await start.Task;

            return await api.TransferAsync(
                user.AccessToken,
                source.AccountId,
                destination.AccountId,
                40m,
                key);
        }).ToArray();

        // Start all eight requests.
        start.SetResult();

        var responses = await Task.WhenAll(tasks)
            .WaitAsync(TimeSpan.FromSeconds(20));

        // Every request must return the same transfer.
        foreach (var response in responses)
        {
            response.Should().BeEquivalentTo(responses[0]);
        }

        responses[0].TransferId.Should().NotBeEmpty();
        responses[0].Amount.Should().Be(40m);
        responses[0].Status.Should().Be("Completed");

        // Exactly one transfer should exist.
        var transferCount = await factory.ExecuteDbContextAsync(db =>
            db.TransfersReadModel.CountAsync(transfer =>
                transfer.SourceAccountId == source.AccountId
                && transfer.DestinationAccountId == destination.AccountId));

        transferCount.Should().Be(1);

        // Exactly one debit entry should exist.
        var sourceEntries = await factory.ExecuteDbContextAsync(db =>
            db.StatementEntriesReadModel.CountAsync(entry =>
                entry.AccountId == source.AccountId
                && entry.OperationType == "Transfer"
                && entry.Direction == "Debit"));

        sourceEntries.Should().Be(1);

        // Exactly one credit entry should exist.
        var destinationEntries = await factory.ExecuteDbContextAsync(db =>
            db.StatementEntriesReadModel.CountAsync(entry =>
                entry.AccountId == destination.AccountId
                && entry.OperationType == "Transfer"
                && entry.Direction == "Credit"));

        destinationEntries.Should().Be(1);

        // Exactly one idempotency record should exist.
        var idempotencyCount = await factory.ExecuteDbContextAsync(db =>
            db.IdempotencyRecords.CountAsync(record =>
                record.UserId == user.UserId
                && record.OperationType == "Transfer"
                && record.IdempotencyKey == key));

        idempotencyCount.Should().Be(1);

        // Check the final source balance.
        var sourceBalance = await factory.ExecuteDbContextAsync(db =>
            db.AccountsReadModel
                .Where(account => account.Id == source.AccountId)
                .Select(account => account.Balance)
                .SingleAsync());

        // Check the final destination balance.
        var destinationBalance = await factory.ExecuteDbContextAsync(db =>
            db.AccountsReadModel
                .Where(account => account.Id == destination.AccountId)
                .Select(account => account.Balance)
                .SingleAsync());

        sourceBalance.Should().Be(60m);
        destinationBalance.Should().Be(40m);
    }
}
