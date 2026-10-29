using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Banking.Application.Auth;
using Banking.Application.Deposits;
using Banking.Application.Observability;
using Banking.Infrastructure.Persistence;
using Banking.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Banking.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class OperationTracingTests(BankingApiFactory factory)
{
    [Theory]
    [InlineData("deposit")]
    [InlineData("transfer")]
    [InlineData("pix")]
    public async Task Should_join_http_events_journal_and_outbox_and_keep_identity_on_replay(string kind)
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var user = await api.RegisterAsync();
        var source = await api.OpenAccountAsync(user.AccessToken);
        var destination = await api.OpenAccountAsync(user.AccessToken);
        if (kind != "deposit")
            await api.DepositAsync(user.AccessToken, source.AccountId, 100m, Guid.NewGuid().ToString());
        var pixKey = BankingApiClient.UniqueEmail();
        if (kind == "pix")
            await api.RegisterPixKeyAsync(user.AccessToken, destination.AccountId, pixKey);
        var key = Guid.NewGuid().ToString();
        var correlation = Guid.NewGuid();
        var spoofedOperation = Guid.NewGuid();
        var traceId = ActivityTraceId.CreateRandom().ToHexString();
        var url = kind == "deposit" ? "/api/v1/deposits" : kind == "transfer" ? "/api/v1/transfers" : "/api/v1/pix/payments";
        object body = kind == "deposit" ? new { accountId = source.AccountId, amount = 25m, description = "tracing test" }
            : kind == "transfer" ? new { sourceAccountId = source.AccountId, destinationAccountId = destination.AccountId, amount = 25m, description = "tracing test" }
            : new { sourceAccountId = source.AccountId, destinationKey = pixKey, amount = 25m, description = "tracing test" };

        using var firstRequest = Request(user.AccessToken, url, body, key, correlation.ToString(), traceId, spoofedOperation);
        using var first = await client.SendAsync(firstRequest);
        first.EnsureSuccessStatusCode();
        var firstBody = await first.Content.ReadAsStringAsync();
        var operation = Guid.Parse(Header(first, "X-Operation-ID"));
        var requestId = Guid.Parse(Header(first, "X-Request-ID"));
        Assert.NotEqual(spoofedOperation, operation);
        Assert.Equal(correlation.ToString(), Header(first, "X-Correlation-ID"));
        Assert.Equal(traceId, Header(first, "X-Trace-ID"));
        var before = await SnapshotAsync(source.AccountId, destination.AccountId);

        using var retryRequest = Request(user.AccessToken, url, body, key, Guid.NewGuid().ToString(), ActivityTraceId.CreateRandom().ToHexString(), Guid.NewGuid());
        using var retry = await client.SendAsync(retryRequest);
        retry.EnsureSuccessStatusCode();
        Assert.Equal(firstBody, await retry.Content.ReadAsStringAsync());
        Assert.Equal(operation.ToString(), Header(retry, "X-Operation-ID"));
        Assert.Equal(correlation.ToString(), Header(retry, "X-Correlation-ID"));
        Assert.NotEqual(requestId.ToString(), Header(retry, "X-Request-ID"));
        Assert.NotEqual(traceId, Header(retry, "X-Trace-ID"));
        Assert.Equal(before, await SnapshotAsync(source.AccountId, destination.AccountId));

        await factory.ExecuteDbContextAsync(async db =>
        {
            var events = await db.EventStore.AsNoTracking().Where(e => e.CorrelationId == correlation).ToArrayAsync();
            Assert.Equal(kind == "deposit" ? 1 : 3, events.Length);
            foreach (var entry in events)
            {
                using var metadata = JsonDocument.Parse(entry.Metadata);
                Assert.Equal(operation, metadata.RootElement.GetProperty("operationId").GetGuid());
                Assert.Equal(operation, entry.CausationId);
                Assert.Equal(requestId, metadata.RootElement.GetProperty("requestId").GetGuid());
                Assert.Equal(traceId, metadata.RootElement.GetProperty("traceId").GetString());
                Assert.Equal(16, metadata.RootElement.GetProperty("spanId").GetString()!.Length);
            }
            var messages = await db.OutboxMessages.AsNoTracking().Where(m => m.CorrelationId == correlation).ToArrayAsync();
            Assert.Equal(kind == "pix" ? 2 : 1, messages.Length);
            foreach (var message in messages)
            {
                var headers = OperationHeaders.Read(message.Headers);
                Assert.Equal(operation.ToString(), headers["X-Operation-ID"]);
                Assert.Equal(operation.ToString(), headers["X-Causation-ID"]);
                Assert.Equal(requestId.ToString(), headers["X-Request-ID"]);
                Assert.Equal(message.Id.ToString(), headers["X-Message-ID"]);
                Assert.True(OperationHeaders.TryParseParent(headers["traceparent"], out var parent));
                Assert.Equal(traceId, parent.TraceId.ToHexString());
            }
            var journal = await db.JournalEntries.SingleAsync(j => j.OperationId == operation);
            var postings = await db.JournalPostings.Where(p => p.JournalEntryId == journal.Id).ToArrayAsync();
            Assert.Equal(postings.Where(p => p.Direction == "Debit").Sum(p => p.AmountMinorUnits),
                postings.Where(p => p.Direction == "Credit").Sum(p => p.AmountMinorUnits));
            Assert.Equal(kind == "deposit" ? 25m : 75m, await db.AccountsReadModel.Where(a => a.Id == source.AccountId).Select(a => a.Balance).SingleAsync());
            return 0;
        });
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-a-guid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("multi")]
    [InlineData("oversized")]
    public async Task Should_replace_missing_or_malformed_headers(string? correlation)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        if (correlation == "multi")
            request.Headers.TryAddWithoutValidation("X-Correlation-ID", new[] { Guid.NewGuid().ToString(), Guid.NewGuid().ToString() });
        else if (correlation is not null)
            request.Headers.TryAddWithoutValidation("X-Correlation-ID", correlation == "oversized" ? new string('x', 512) : correlation);
        request.Headers.TryAddWithoutValidation("traceparent", "invalid");
        request.Headers.TryAddWithoutValidation("X-Operation-ID", Guid.NewGuid().ToString());
        request.Headers.TryAddWithoutValidation("X-Request-ID", "client-request");
        using var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        Assert.NotNull(OperationContext.ParseIdentifier(Header(response, "X-Correlation-ID")));
        Assert.NotNull(OperationContext.ParseIdentifier(Header(response, "X-Request-ID")));
        Assert.Equal(32, Header(response, "X-Trace-ID").Length);
        Assert.False(response.Headers.Contains("X-Operation-ID"));
    }

    [Fact]
    public async Task Should_trace_background_deposit_and_read_legacy_event_and_replay_metadata()
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var user = await api.RegisterAsync();
        var account = await api.OpenAccountAsync(user.AccessToken);
        var key = Guid.NewGuid().ToString();
        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<OperationContext>();
            var service = scope.ServiceProvider.GetRequiredService<IDepositService>();
            await service.DepositAsync(new DepositMoneyCommand(account.AccountId, 10m, "background", key, user.UserId, UserRoles.Customer));
            Assert.NotNull(context.OperationId);
            var db = scope.ServiceProvider.GetRequiredService<BankingDbContext>();
            var message = await db.OutboxMessages.SingleAsync(m => m.CorrelationId == context.CorrelationId);
            Assert.Equal(context.OperationId.ToString(), OperationHeaders.Read(message.Headers)["X-Operation-ID"]);
            Assert.True(OperationHeaders.TryParseParent(OperationHeaders.Read(message.Headers)["traceparent"], out _));
        }
        // Emulate pre-PR-02 JSON only in this disposable test database.
        await factory.ExecuteDbContextAsync(async db =>
        {
            var entries = await db.EventStore.Where(e => e.AggregateId == account.AccountId).ToArrayAsync();
            foreach (var entry in entries)
            {
                using var old = JsonDocument.Parse(entry.Metadata);
                var legacy = JsonSerializer.Serialize(new { correlationId = entry.CorrelationId, causationId = entry.CausationId, userId = old.RootElement.GetProperty("userId") });
                await db.EventStore.Where(e => e.Id == entry.Id).ExecuteUpdateAsync(s => s.SetProperty(e => e.Metadata, legacy));
            }
            var replay = await db.IdempotencyRecords.SingleAsync(r => r.UserId == user.UserId && r.IdempotencyKey == key);
            var node = System.Text.Json.Nodes.JsonNode.Parse(replay.ResponsePayload)!.AsObject();
            node.Remove("operationTrace");
            var legacyPayload = node.ToJsonString();
            await db.IdempotencyRecords.Where(r => r.Id == replay.Id).ExecuteUpdateAsync(s => s.SetProperty(r => r.ResponsePayload, legacyPayload));
            return 0;
        });
        var before = await SnapshotAsync(account.AccountId, Guid.Empty);
        await api.DepositAsync(user.AccessToken, account.AccountId, 10m, key, "background");
        Assert.Equal(before, await SnapshotAsync(account.AccountId, Guid.Empty));
        // Appending another deposit rehydrates both legacy events through the real event store.
        await api.DepositAsync(user.AccessToken, account.AccountId, 1m, Guid.NewGuid().ToString());
    }

    [Fact]
    public async Task Should_not_attribute_a_rejected_background_command_to_previous_operation()
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<OperationContext>();
        context.SetOperation(Guid.NewGuid());
        var service = scope.ServiceProvider.GetRequiredService<IDepositService>();
        await Assert.ThrowsAsync<ArgumentException>(() => service.DepositAsync(
            new DepositMoneyCommand(Guid.NewGuid(), 1m, "rejected attempt", "", Guid.NewGuid(), UserRoles.Customer)));
        Assert.Null(context.OperationId);
    }

    [Theory]
    [InlineData("/health/live", 200)]
    [InlineData("/unknown/review-sensitive-marker", 404)]
    public async Task Should_not_export_private_incoming_header_values_on_server_or_operation_spans(string path, int status)
    {
        const string marker = "review-sensitive-marker";
        var traceId = ActivityTraceId.CreateRandom();
        var captured = new ConcurrentQueue<(string Source, string Name, string DisplayName, string? State, string[] Tags, string[] Baggage)>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name is "Microsoft.AspNetCore" or OperationTelemetry.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                if (activity.TraceId == traceId)
                    captured.Enqueue((activity.Source.Name, activity.OperationName, activity.DisplayName, activity.TraceStateString,
                        activity.TagObjects.Select(t => t.Value?.ToString() ?? "").ToArray(),
                        activity.Baggage.Select(b => b.Value ?? "").ToArray()));
            }
        };
        ActivitySource.AddActivityListener(listener);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path + "?access_token=" + marker);
        request.Headers.Add("traceparent", $"00-{traceId}-{ActivitySpanId.CreateRandom()}-01");
        request.Headers.Add("tracestate", "tenant=" + marker);
        request.Headers.Add("baggage", "customer=" + marker);
        request.Headers.Add("Cookie", "session=" + marker);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", marker);
        request.Headers.UserAgent.ParseAdd(marker);
        using var response = await client.SendAsync(request);
        Assert.Equal(status, (int)response.StatusCode);
        Assert.Contains(captured, span => span.Name == "http.attempt");
        Assert.Contains(captured, span => span.Source == "Microsoft.AspNetCore");
        foreach (var span in captured)
        {
            Assert.True(string.IsNullOrEmpty(span.State));
            Assert.DoesNotContain(marker, span.DisplayName, StringComparison.Ordinal);
            Assert.DoesNotContain(span.Tags, value => value.Contains(marker, StringComparison.Ordinal));
            Assert.DoesNotContain(span.Baggage, value => value.Contains(marker, StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Should_preserve_one_operation_across_concurrent_replays_in_one_caller_trace()
    {
        using var client = factory.CreateClient();
        var api = new BankingApiClient(client);
        var user = await api.RegisterAsync();
        var account = await api.OpenAccountAsync(user.AccessToken);
        var traceId = ActivityTraceId.CreateRandom();
        var attemptSpans = new ConcurrentBag<ActivitySpanId>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == OperationTelemetry.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                if (activity.TraceId == traceId && activity.OperationName == "http.attempt")
                    attemptSpans.Add(activity.SpanId);
            }
        };
        ActivitySource.AddActivityListener(listener);
        var key = Guid.NewGuid().ToString();
        object body = new { accountId = account.AccountId, amount = 5m, description = "concurrent tracing" };
        var attempts = await Task.WhenAll(Enumerable.Range(0, 6).Select(async _ =>
        {
            using var request = Request(user.AccessToken, "/api/v1/deposits", body, key,
                Guid.NewGuid().ToString(), traceId.ToHexString(), Guid.NewGuid());
            using var response = await client.SendAsync(request);
            response.EnsureSuccessStatusCode();
            return (Operation: Header(response, "X-Operation-ID"), Request: Header(response, "X-Request-ID"),
                Correlation: Header(response, "X-Correlation-ID"), Trace: Header(response, "X-Trace-ID"));
        }));
        var operation = Assert.Single(attempts.Select(a => a.Operation).Distinct());
        Assert.Single(attempts.Select(a => a.Correlation).Distinct());
        Assert.Equal(6, attempts.Select(a => a.Request).Distinct().Count());
        Assert.All(attempts, attempt => Assert.Equal(traceId.ToHexString(), attempt.Trace));
        Assert.Equal(6, attemptSpans.Distinct().Count());
        await factory.ExecuteDbContextAsync(async db =>
        {
            var operationId = Guid.Parse(operation);
            Assert.Equal(1, await db.JournalEntries.CountAsync(j => j.OperationId == operationId));
            Assert.Equal(5m, await db.AccountsReadModel.Where(a => a.Id == account.AccountId).Select(a => a.Balance).SingleAsync());
            Assert.Equal(2, await db.EventStore.CountAsync(e => e.AggregateId == account.AccountId));
            Assert.Equal(1, await db.IdempotencyRecords.CountAsync(r => r.UserId == user.UserId && r.IdempotencyKey == key));
            return 0;
        });
    }

    private Task<string> SnapshotAsync(Guid source, Guid destination) => factory.ExecuteDbContextAsync(async db =>
    {
        var balances = await db.AccountsReadModel.Where(a => a.Id == source || a.Id == destination).OrderBy(a => a.Id).Select(a => a.Balance).ToArrayAsync();
        var events = await db.EventStore.CountAsync(e => e.AggregateId == source || e.AggregateId == destination);
        var journals = await db.JournalEntries.CountAsync(j => db.JournalPostings.Any(p => p.JournalEntryId == j.Id && db.LedgerAccounts.Any(a => a.Id == p.LedgerAccountId && (a.BankingAccountId == source || a.BankingAccountId == destination))));
        return JsonSerializer.Serialize(new { balances, events, journals });
    });

    private static string Header(HttpResponseMessage response, string name) => Assert.Single(response.Headers.GetValues(name));

    private static HttpRequestMessage Request(string token, string url, object body, string key, string correlation, string traceId, Guid spoofedOperation)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Add("Idempotency-Key", key);
        request.Headers.Add("X-Correlation-ID", correlation);
        request.Headers.Add("X-Operation-ID", spoofedOperation.ToString());
        request.Headers.Add("X-Causation-ID", Guid.NewGuid().ToString());
        request.Headers.Add("X-Request-ID", Guid.NewGuid().ToString());
        request.Headers.Add("traceparent", $"00-{traceId}-{ActivitySpanId.CreateRandom()}-01");
        request.Headers.Add("baggage", "customer=should-not-persist");
        request.Headers.Add("tracestate", "tenant=should-not-persist");
        return request;
    }
}
