using System.Net;
using Banking.Application.Deposits;
using Banking.IntegrationTests.Support;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace Banking.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class DepositsApiTests(BankingApiFactory factory)
{
    [Fact]
    public async Task should_deposit_money()
    {
        using var httpClient = factory.CreateClient();
        var api = new BankingApiClient(httpClient);
        var user = await api.RegisterAsync();
        var account = await api.OpenAccountAsync(user.AccessToken);

        var deposit = await api.DepositAsync(
            user.AccessToken,
            account.AccountId,
            100m,
            $"deposit-{Guid.NewGuid():N}");

        deposit.AccountId.Should().Be(account.AccountId);
        deposit.Amount.Should().Be(100m);
        deposit.BalanceAfter.Should().Be(100m);
    }

    [Fact]
    public async Task should_reject_transfer_without_idempotency_key()
    {
        using var httpClient = factory.CreateClient();
        var api = new BankingApiClient(httpClient);
        var user = await api.RegisterAsync();
        var source = await api.OpenAccountAsync(user.AccessToken);
        var destination = await api.OpenAccountAsync(user.AccessToken);

        using var request = BankingApiClient.CreateRequest(
            HttpMethod.Post,
            "/api/v1/transfers",
            user.AccessToken,
            body: new
            {
                sourceAccountId = source.AccountId,
                destinationAccountId = destination.AccountId,
                amount = 10m,
                description = "missing idempotency key"
            });

        using var response = await httpClient.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task should_return_same_response_for_same_idempotency_key()
    {
        using var httpClient = factory.CreateClient();
        var api = new BankingApiClient(httpClient);
        var user = await api.RegisterAsync();
        var account = await api.OpenAccountAsync(user.AccessToken);
        var key = $"deposit-{Guid.NewGuid():N}";

        var first = await api.DepositAsync(
            user.AccessToken, account.AccountId, 100m, key);

        var second = await api.DepositAsync(
            user.AccessToken, account.AccountId, 100m, key);

        second.Should().BeEquivalentTo(first);
    }

    [Fact]
    public async Task should_reject_same_idempotency_key_with_different_payload()
    {
        using var httpClient = factory.CreateClient();
        var api = new BankingApiClient(httpClient);
        var user = await api.RegisterAsync();
        var account = await api.OpenAccountAsync(user.AccessToken);
        var key = $"deposit-{Guid.NewGuid():N}";

        _ = await api.DepositAsync(
            user.AccessToken, account.AccountId, 100m, key);

        using var request = BankingApiClient.CreateRequest(
            HttpMethod.Post,
            "/api/v1/deposits",
            user.AccessToken,
            key,
            new
            {
                accountId = account.AccountId,
                amount = 120m,
                description = "changed amount"
            });

        using var response = await httpClient.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task should_replay_concurrent_deposits_without_duplicate_effects()
    {
        using var httpClient = factory.CreateClient();
        var api = new BankingApiClient(httpClient);
        var user = await api.RegisterAsync();
        var account = await api.OpenAccountAsync(user.AccessToken);
        var key = $"deposit-{Guid.NewGuid():N}";

        var start = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var tasks = Enumerable.Range(0, 8).Select(async _ =>
        {
            await start.Task;

            return await api.DepositAsync(
                user.AccessToken,
                account.AccountId,
                100m,
                key);
        }).ToArray();

        start.SetResult();

        var responses = await Task.WhenAll(tasks)
            .WaitAsync(TimeSpan.FromSeconds(20));

        responses.Should().OnlyContain(response =>
            response.AccountId == account.AccountId
            && response.Amount == 100m
            && response.BalanceAfter == 100m);

        foreach (var response in responses)
        {
            response.Should().BeEquivalentTo(responses[0]);
        }

        var depositCount = await factory.ExecuteDbContextAsync(db =>
            db.StatementEntriesReadModel.CountAsync(entry =>
                entry.AccountId == account.AccountId
                && entry.OperationType == "Deposit"));

        depositCount.Should().Be(1);

        var idempotencyCount = await factory.ExecuteDbContextAsync(db =>
            db.IdempotencyRecords.CountAsync(record =>
                record.UserId == user.UserId
                && record.OperationType == "Deposit"
                && record.IdempotencyKey == key));

        idempotencyCount.Should().Be(1);

        var statement = await api.GetStatementAsync(
            user.AccessToken,
            account.AccountId);

        statement.Should().NotBeNull();
    }
}
