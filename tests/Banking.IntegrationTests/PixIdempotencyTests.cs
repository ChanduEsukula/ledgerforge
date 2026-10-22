using System.Net;
using System.Text.Json;
using Banking.Application.Auth;
using Banking.Application.Messaging.IntegrationEvents;
using Banking.Application.Pix;
using Banking.Infrastructure.Outbox;
using Banking.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Banking.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class PixIdempotencyTests(BankingApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task should_replay_identical_payment_and_emit_one_completion()
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var setup = await SetupAsync(api);
        var idempotencyKey = Guid.NewGuid().ToString();

        var first = await api.PayPixAsync(setup.Token, setup.Source, setup.Key, 40m, idempotencyKey);
        var replay = await api.PayPixAsync(setup.Token, setup.Source, setup.Key, 40m, idempotencyKey);

        Assert.Equal(first, replay);
        await AssertSingleEffectAsync(setup, first, idempotencyKey);
    }

    [Fact]
    public async Task should_replay_concurrent_identical_requests_without_duplicate_effects()
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var setup = await SetupAsync(api);
        var idempotencyKey = Guid.NewGuid().ToString();
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = Enumerable.Range(0, 8).Select(async _ =>
        {
            await start.Task;
            return await api.PayPixAsync(setup.Token, setup.Source, setup.Key, 40m, idempotencyKey);
        }).ToArray();

        start.SetResult();
        var responses = await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.All(responses, response => Assert.Equal(responses[0], response));
        await AssertSingleEffectAsync(setup, responses[0], idempotencyKey);
    }

    [Fact]
    public async Task should_reject_changed_destination_alias_on_same_account()
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var setup = await SetupAsync(api);
        var alias = BankingApiClient.UniqueEmail();
        await api.RegisterPixKeyAsync(setup.Token, setup.Destination, alias);
        var idempotencyKey = Guid.NewGuid().ToString();
        var first = await api.PayPixAsync(setup.Token, setup.Source, setup.Key, 40m, idempotencyKey);

        using var request = PaymentRequest(setup, alias, 40m, idempotencyKey);
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        await AssertSingleEffectAsync(setup, first, idempotencyKey);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task should_rollback_money_and_events_when_pix_completion_save_fails(bool afterSave)
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var setup = await SetupAsync(api);
        var idempotencyKey = Guid.NewGuid().ToString();
        await using (var provider = PersistenceTestScope.CreateProvider(factory, new PixCompletionFailureInterceptor(afterSave)))
        await using (var scope = provider.CreateAsyncScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IPixService>();
            await Assert.ThrowsAsync<InjectedPersistenceFailureException>(() => service.PayAsync(
                new PayPixCommand(setup.Source, setup.Key, 40m, "integration pix payment", idempotencyKey, setup.UserId, UserRoles.Customer)));
        }

        var balances = await BalancesAsync(setup);
        Assert.Equal(100m, balances[setup.Source]);
        Assert.Equal(0m, balances[setup.Destination]);
        Assert.Equal(0, await factory.ExecuteDbContextAsync(db => db.TransfersReadModel.CountAsync(t => t.SourceAccountId == setup.Source)));
        Assert.Equal(2, await factory.ExecuteDbContextAsync(db => db.EventStore.CountAsync(e => e.AggregateId == setup.Source)));
        Assert.Equal(1, await factory.ExecuteDbContextAsync(db => db.EventStore.CountAsync(e => e.AggregateId == setup.Destination)));
        Assert.Equal(0, await factory.ExecuteDbContextAsync(db => db.IdempotencyRecords.CountAsync(r => r.UserId == setup.UserId && r.OperationType == "PixPayment")));
        Assert.Empty(await PixEventsAsync(setup.Source));

        var retry = await api.PayPixAsync(setup.Token, setup.Source, setup.Key, 40m, idempotencyKey);
        await AssertSingleEffectAsync(setup, retry, idempotencyKey);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task should_isolate_pix_keys_from_direct_transfer_keys(bool directFirst)
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var setup = await SetupAsync(api);
        var idempotencyKey = Guid.NewGuid().ToString();
        Banking.Application.Transfers.TransferResponse? direct = null;
        if (directFirst)
        {
            direct = await api.TransferAsync(setup.Token, setup.Source, setup.Destination, 10m, $"pix:{idempotencyKey}");
        }

        var first = await api.PayPixAsync(setup.Token, setup.Source, setup.Key, 40m, idempotencyKey);
        direct ??= await api.TransferAsync(setup.Token, setup.Source, setup.Destination, 10m, $"pix:{idempotencyKey}");

        Assert.NotEqual(first.TransferId, direct.TransferId);
        var balances = await BalancesAsync(setup);
        Assert.Equal(50m, balances[setup.Source]);
        Assert.Equal(50m, balances[setup.Destination]);
        Assert.Single(await PixEventsAsync(setup.Source));
    }

    [Fact]
    public async Task should_support_full_length_idempotency_key()
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var setup = await SetupAsync(api);
        var idempotencyKey = new string('k', 256);

        var first = await api.PayPixAsync(setup.Token, setup.Source, setup.Key, 40m, idempotencyKey);
        var replay = await api.PayPixAsync(setup.Token, setup.Source, setup.Key, 40m, idempotencyKey);

        Assert.Equal(first, replay);
        await AssertSingleEffectAsync(setup, first, idempotencyKey);
    }

    [Fact]
    public async Task should_replay_normalized_destination_and_equivalent_decimal_amount()
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var setup = await SetupAsync(api);
        var key = Guid.NewGuid().ToString();
        var first = await api.PayPixAsync(setup.Token, setup.Source, setup.Key, 40m, key);

        var replay = await api.PayPixAsync(setup.Token, setup.Source, $" {setup.Key.ToUpperInvariant()} ", 40.000m, key);

        Assert.Equal(first, replay);
        await AssertSingleEffectAsync(setup, first, key);
    }

    [Fact]
    public async Task should_reject_concurrent_changed_payload_with_no_second_posting()
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var setup = await SetupAsync(api);
        var key = Guid.NewGuid().ToString();
        using var firstRequest = PaymentRequest(setup, setup.Key, 40m, key);
        using var secondRequest = PaymentRequest(setup, setup.Key, 41m, key);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
        {
            await start.Task;
            return await client.SendAsync(request);
        }

        var first = SendAsync(firstRequest);
        var second = SendAsync(secondRequest);
        start.SetResult();
        var responses = await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(20));
        try
        {
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
            var winner = await BankingApiClient.ReadAsync<PixPaymentResponse>(responses.Single(response => response.IsSuccessStatusCode));
            var balances = await BalancesAsync(setup);
            Assert.Equal(100m - winner.Amount, balances[setup.Source]);
            Assert.Equal(winner.Amount, balances[setup.Destination]);
            Assert.Single(await PixEventsAsync(setup.Source));
            Assert.Equal(1, await factory.ExecuteDbContextAsync(db => db.TransfersReadModel.CountAsync(t => t.SourceAccountId == setup.Source)));
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    [Fact]
    public async Task should_refuse_ambiguous_legacy_pix_key_without_moving_more_money()
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var setup = await SetupAsync(api);
        var key = Guid.NewGuid().ToString();
        await api.TransferAsync(setup.Token, setup.Source, setup.Destination, 40m, $"pix:{key}", "integration pix payment");
        // Simulate an existing pre-Phase-1 Transfer-only PIX record in this disposable test DB.
        await factory.ExecuteDbContextAsync(async db =>
        {
            var record = await db.IdempotencyRecords.SingleAsync(r => r.UserId == setup.UserId
                && r.OperationType == "Transfer" && r.IdempotencyKey == $"pix:{key}");
            var payload = System.Text.Json.Nodes.JsonNode.Parse(record.ResponsePayload)!.AsObject();
            payload.Remove("operationOrigin");
            record.ResponsePayload = payload.ToJsonString();
            return await db.SaveChangesAsync();
        });

        using var request = PaymentRequest(setup, setup.Key, 40m, key);
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var balances = await BalancesAsync(setup);
        Assert.Equal(60m, balances[setup.Source]);
        Assert.Equal(40m, balances[setup.Destination]);
        Assert.Empty(await PixEventsAsync(setup.Source));
        Assert.Equal(1, await factory.ExecuteDbContextAsync(db => db.TransfersReadModel.CountAsync(t => t.SourceAccountId == setup.Source)));
        Assert.Equal(0, await factory.ExecuteDbContextAsync(db => db.IdempotencyRecords.CountAsync(r => r.UserId == setup.UserId && r.OperationType == "PixPayment")));
    }

    private async Task<PaymentSetup> SetupAsync(BankingApiClient api)
    {
        var owner = await api.RegisterAsync();
        var source = await api.OpenAccountAsync(owner.AccessToken);
        var destination = await api.OpenAccountAsync(owner.AccessToken);
        var key = BankingApiClient.UniqueEmail();
        await api.RegisterPixKeyAsync(owner.AccessToken, destination.AccountId, key);
        await api.DepositAsync(owner.AccessToken, source.AccountId, 100m, Guid.NewGuid().ToString());
        return new PaymentSetup(owner.AccessToken, owner.UserId, source.AccountId, destination.AccountId, key);
    }

    private async Task AssertSingleEffectAsync(PaymentSetup setup, PixPaymentResponse payment, string key)
    {
        var balances = await BalancesAsync(setup);
        Assert.Equal(60m, balances[setup.Source]);
        Assert.Equal(40m, balances[setup.Destination]);
        Assert.Equal(100m, balances.Values.Sum());
        Assert.Equal(1, await factory.ExecuteDbContextAsync(db => db.TransfersReadModel.CountAsync(t => t.SourceAccountId == setup.Source)));
        Assert.Equal(1, await factory.ExecuteDbContextAsync(db => db.JournalEntries.CountAsync(je =>
            je.OperationType == "Transfer" && je.OperationId == payment.TransferId)));
        Assert.Equal(2, await factory.ExecuteDbContextAsync(db => db.StatementEntriesReadModel.CountAsync(e => e.OperationId == payment.TransferId)));
        Assert.Equal(1, await factory.ExecuteDbContextAsync(db => db.IdempotencyRecords.CountAsync(r =>
            r.UserId == setup.UserId && r.OperationType == "PixPayment" && r.IdempotencyKey == key)));
        Assert.Equal(4, await factory.ExecuteDbContextAsync(db => db.EventStore.CountAsync(e => e.AggregateId == setup.Source)));
        Assert.Equal(2, await factory.ExecuteDbContextAsync(db => db.EventStore.CountAsync(e => e.AggregateId == setup.Destination)));
        var completion = Assert.Single(await PixEventsAsync(setup.Source));
        Assert.Equal(payment.PaymentId, completion.PaymentId);
        Assert.Equal(payment.TransferId, completion.TransferId);
        var transferMessages = await factory.ExecuteDbContextAsync(db => db.OutboxMessages.AsNoTracking()
            .Where(m => m.Type.StartsWith(typeof(TransferCompletedIntegrationEvent).FullName!)).Select(m => m.Payload).ToArrayAsync());
        Assert.Single(transferMessages.Select(payload => JsonSerializer.Deserialize<TransferCompletedIntegrationEvent>(payload, JsonOptions)!)
            .Where(message => message.TransferId == payment.TransferId));
    }

    private Task<Dictionary<Guid, decimal>> BalancesAsync(PaymentSetup setup) => factory.ExecuteDbContextAsync(db =>
        db.AccountsReadModel.AsNoTracking().Where(a => a.Id == setup.Source || a.Id == setup.Destination)
            .ToDictionaryAsync(a => a.Id, a => a.Balance));

    private async Task<PixPaymentCompletedIntegrationEvent[]> PixEventsAsync(Guid source)
    {
        var payloads = await factory.ExecuteDbContextAsync(db => db.OutboxMessages.AsNoTracking()
            .Where(m => m.Type.StartsWith(typeof(PixPaymentCompletedIntegrationEvent).FullName!)).Select(m => m.Payload).ToArrayAsync());
        return payloads.Select(payload => JsonSerializer.Deserialize<PixPaymentCompletedIntegrationEvent>(payload, JsonOptions)!)
            .Where(message => message.SourceAccountId == source).ToArray();
    }

    private static HttpRequestMessage PaymentRequest(PaymentSetup setup, string destination, decimal amount, string key) =>
        BankingApiClient.CreateRequest(HttpMethod.Post, "/api/v1/pix/payments", setup.Token, key, new
        {
            sourceAccountId = setup.Source,
            destinationKey = destination,
            amount,
            description = "integration pix payment"
        });

    private sealed record PaymentSetup(string Token, Guid UserId, Guid Source, Guid Destination, string Key);
}

internal sealed class PixCompletionFailureInterceptor(bool afterSave = false) : SaveChangesInterceptor
{
    private bool _savingCompletion;

    public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        if (afterSave && _savingCompletion)
        {
            throw new InjectedPersistenceFailureException();
        }

        return ValueTask.FromResult(result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context!.ChangeTracker.Entries<OutboxMessageRecord>().Any(entry =>
            entry.State == EntityState.Added && entry.Entity.Type.StartsWith(typeof(PixPaymentCompletedIntegrationEvent).FullName!)))
        {
            _savingCompletion = true;
            if (!afterSave)
            {
                throw new InjectedPersistenceFailureException();
            }
        }

        return ValueTask.FromResult(result);
    }
}
