using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Banking.Api.Controllers;
using Banking.Application.Auth;
using Banking.Application.Demo;
using Banking.Application.Investigations;
using Banking.Application.Messaging.IntegrationEvents;
using Banking.Application.Observability;
using Banking.Application.Risk;
using Banking.Domain;
using Banking.Infrastructure;
using Banking.Infrastructure.Demo;
using Banking.Infrastructure.Inbox;
using Banking.Infrastructure.Outbox;
using Banking.Infrastructure.Persistence;
using Banking.IntegrationTests.Support;
using Banking.Worker;
using FluentAssertions;
using MassTransit;
using MassTransit.Logging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Trace;
using Xunit;

namespace Banking.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class PaymentReliabilityDemonstrationTests(BankingApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task should_demonstrate_payment_reliability_with_exact_key_recovery_worker_backlog_recovery_and_deterministic_investigation_evidence()
    {
        // =========================================================================
        // Step 1: Initialize topology, consume observer probe, and baseline demo session
        // =========================================================================
        var queueName = $"ledgerforge-reliability-demo-{Guid.NewGuid():N}";
        var deliveryProbe = new ConsumerDeliveryProbe();
        using var workerHost = BuildWorkerHost(queueName, deliveryProbe);
        await workerHost.StartAsync();

        using var demoHost = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
                services.PostConfigure<DemoSessionOptions>(options =>
                {
                    options.Enabled = true;
                    options.MaxSessionsPerDay = 10_000;
                    options.MaxSessionsPerIpPerHour = 10_000;
                })));

        var networkFilter = new DroppedResponseDelegatingHandler();
        using var client = demoHost.CreateDefaultClient(networkFilter);

        // Provision demo session with $1,000.00 in checking
        using var provisionResp = await client.PostAsync("/api/v1/demo/sessions", null);
        provisionResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var demoSession = (await provisionResp.Content.ReadFromJsonAsync<DemoSessionResponse>(Json))!;
        var checkingId = demoSession.Accounts[0].AccountId;

        // Register and promote Admin operator for model-independent evidence verification
        var adminAuth = await RegisterAdminOperatorAsync();

        var identicalPayload = new
        {
            amount = 28.50m,
            creditCard = 0,
            remote = 0,
            hour = 14,
            distance = 3.2,
            merchantDescriptor = "Neighborhood Market POS"
        };

        // =========================================================================
        // Step 2: Payment A succeeds and its delivery work is drained
        // =========================================================================
        var keyA = $"rel-demo-A-{Guid.NewGuid():N}";
        using var reqA = BankingApiClient.CreateRequest(
            HttpMethod.Post,
            "/api/v1/risk/simulated-card-transactions",
            demoSession.AccessToken,
            idempotencyKey: keyA,
            body: identicalPayload);
        using var respA = await client.SendAsync(reqA);
        respA.StatusCode.Should().Be(HttpStatusCode.Created);
        var resultA = (await respA.Content.ReadFromJsonAsync<SimulatedCardTransactionResponse>(Json))!;
        resultA.Transfer.Status.Should().Be("Completed");

        // Checking balance after Payment A: $1,000.00 - $28.50 = $971.50
        var balanceAfterA = await factory.ExecuteDbContextAsync(db =>
            db.AccountsReadModel.AsNoTracking().Where(a => a.Id == checkingId).Select(a => a.Balance).SingleAsync());
        balanceAfterA.Should().Be(971.50m);

        // Drain Payment A's outbox message so Payment B is the sole pending candidate in subsequent steps
        var outboxMessageA = await factory.ExecuteDbContextAsync(async db =>
        {
            var matchA = JsonSerializer.Serialize(new { transferId = resultA.Transfer.TransferId }, Json);
            return await db.OutboxMessages.AsNoTracking()
                .SingleAsync(m => EF.Functions.JsonContains(m.Payload, matchA));
        });
        using (var drainPublisher = ActivatorUtilities.CreateInstance<OutboxPublisherWorker>(workerHost.Services))
        {
            await drainPublisher.StartAsync(default);
            await WaitUntilAsync(async () =>
            {
                var aStatus = await factory.ExecuteDbContextAsync(db =>
                    db.OutboxMessages.AsNoTracking().Where(m => m.Id == outboxMessageA.Id).Select(m => m.Status).SingleOrDefaultAsync());
                return aStatus == OutboxStatus.Processed;
            }, TimeSpan.FromSeconds(15));
            await drainPublisher.StopAsync(default);
        }

        // =========================================================================
        // Step 3: Payment B pre-server interruption (request dropped before reaching server)
        // =========================================================================
        var keyB = $"rel-demo-B-{Guid.NewGuid():N}";

        // Reconciling with keyB before B commits must return 404 and NEVER match Payment A
        using var preCommitReconcileReq = BankingApiClient.CreateRequest(
            HttpMethod.Get,
            "/api/v1/risk/simulated-card-transactions/reconcile",
            demoSession.AccessToken,
            idempotencyKey: keyB);
        using var preCommitReconcileResp = await client.SendAsync(preCommitReconcileReq);
        preCommitReconcileResp.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // =========================================================================
        // Step 4: Controlled response interruption after confirmed server commit & exact recovery
        // =========================================================================
        // Simulate transport connection drop after server database commit:
        // The server commits the transfer, journal postings, idempotency record, and outbox event,
        // but the network connection is dropped before the client receives the HTTP response.
        networkFilter.DropNextResponse = true;

        var postAct = async () =>
        {
            using var dropReq = BankingApiClient.CreateRequest(
                HttpMethod.Post,
                "/api/v1/risk/simulated-card-transactions",
                demoSession.AccessToken,
                idempotencyKey: keyB,
                body: identicalPayload);
            using var dropResp = await client.SendAsync(dropReq);
        };
        await postAct.Should().ThrowAsync<HttpRequestException>("transport connection must drop after server commit");

        // The client received no response body, no transfer identifier, and no receipt.
        // It reconciles using the retained original request identity (keyB).
        using var reconcileBReq = BankingApiClient.CreateRequest(
            HttpMethod.Get,
            "/api/v1/risk/simulated-card-transactions/reconcile",
            demoSession.AccessToken,
            idempotencyKey: keyB);
        using var reconcileBResp = await client.SendAsync(reconcileBReq);
        reconcileBResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var reconciledB = (await reconcileBResp.Content.ReadFromJsonAsync<SimulatedCardTransactionResponse>(Json))!;

        // Exact original transfer identity is recovered solely from the authoritative idempotency record
        var transferIdB = reconciledB.Transfer.TransferId;
        transferIdB.Should().NotBe(resultA.Transfer.TransferId);
        reconciledB.Transfer.Status.Should().Be("Completed");
        reconciledB.Transfer.Amount.Should().Be(28.50m);

        // Checking balance reflects exactly two payments ($28.50 + $28.50 = $57.00 -> $943.00)
        var balanceAfterB = await factory.ExecuteDbContextAsync(db =>
            db.AccountsReadModel.AsNoTracking().Where(a => a.Id == checkingId).Select(a => a.Balance).SingleAsync());
        balanceAfterB.Should().Be(943.00m);

        // Replaying B with identical key returns saved outcome without double-posting
        using var replayBReq = BankingApiClient.CreateRequest(
            HttpMethod.Post,
            "/api/v1/risk/simulated-card-transactions",
            demoSession.AccessToken,
            idempotencyKey: keyB,
            body: identicalPayload);
        using var replayBResp = await client.SendAsync(replayBReq);
        replayBResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var replayedB = (await replayBResp.Content.ReadFromJsonAsync<SimulatedCardTransactionResponse>(Json))!;
        replayedB.Transfer.TransferId.Should().Be(transferIdB);

        // Changed payload with same key returns 409 Conflict without extra financial effect
        using var conflictBReq = BankingApiClient.CreateRequest(
            HttpMethod.Post,
            "/api/v1/risk/simulated-card-transactions",
            demoSession.AccessToken,
            idempotencyKey: keyB,
            body: new
            {
                amount = 50.00m,
                creditCard = 0,
                remote = 0,
                hour = 14,
                distance = 3.2,
                merchantDescriptor = "Neighborhood Market POS"
            });
        using var conflictBResp = await client.SendAsync(conflictBReq);
        conflictBResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Verify balance remains exactly $943.00
        var balanceAfterConflict = await factory.ExecuteDbContextAsync(db =>
            db.AccountsReadModel.AsNoTracking().Where(a => a.Id == checkingId).Select(a => a.Balance).SingleAsync());
        balanceAfterConflict.Should().Be(943.00m);

        // =========================================================================
        // Step 5: Persisted outbox claim, worker interruption, lease reclamation & fencing
        // =========================================================================
        var outboxMessageB = await factory.ExecuteDbContextAsync(async db =>
        {
            var match = JsonSerializer.Serialize(new { transferId = transferIdB }, Json);
            return await db.OutboxMessages.AsNoTracking()
                .SingleAsync(m => EF.Functions.JsonContains(m.Payload, match));
        });
        outboxMessageB.Status.Should().Be(OutboxStatus.Pending);

        // Register probe target message for observable consumer delivery
        deliveryProbe.TargetMessageId = outboxMessageB.Id;

        // Model-independent Admin investigation evidence route (while delivery is pending)
        // 1. Anonymous request is denied (401)
        using var anonymousEvidenceReq = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/v1/investigations/transfers/{transferIdB}/evidence");
        using var anonymousEvidenceResp = await client.SendAsync(anonymousEvidenceReq);
        anonymousEvidenceResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 2. Customer / demo session token is denied (403)
        using var customerEvidenceReq = BankingApiClient.CreateRequest(
            HttpMethod.Get,
            $"/api/v1/investigations/transfers/{transferIdB}/evidence",
            demoSession.AccessToken);
        using var customerEvidenceResp = await client.SendAsync(customerEvidenceReq);
        customerEvidenceResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 3. Admin operator acquires deterministic evidence bundle with zero LLM dependency
        using var adminEvidenceReq = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/v1/investigations/transfers/{transferIdB}/evidence");
        adminEvidenceReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);
        using var adminEvidenceResp = await client.SendAsync(adminEvidenceReq);
        adminEvidenceResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var evidenceBundleBefore = (await adminEvidenceResp.Content.ReadFromJsonAsync<TransferEvidenceBundle>(Json))!;
        evidenceBundleBefore.TransferId.Should().Be(transferIdB);
        evidenceBundleBefore.IsReadOnly.Should().BeTrue();
        evidenceBundleBefore.Observations.Should().HaveCount(5);

        // Verify deterministic summary distinguishes completed payment from pending outbox delivery
        evidenceBundleBefore.DeterministicSummary.Should().Contain("recorded Completed for 28.50 USD");
        evidenceBundleBefore.DeterministicSummary.Should().Contain("equal USD debit and credit totals (28.50 USD)");
        evidenceBundleBefore.DeterministicSummary.Should().Contain("Outbox state is Pending (delivery work queued/recoverable)");
        evidenceBundleBefore.DeterministicSummary.Should().Contain("Reconcile or retry only using the retained original request identity");

        // Operator checks recommend worker & broker inspection
        evidenceBundleBefore.RecommendedOperatorChecks.Should().Contain("inspect_worker");
        evidenceBundleBefore.RecommendedOperatorChecks.Should().Contain("inspect_broker");

        // Invariants enforced are reported
        evidenceBundleBefore.InvariantsEnforced.Should().HaveCount(5);
        evidenceBundleBefore.InvariantsEnforced.Should().Contain(i => i.Contains("At-most-once financial settlement"));
        evidenceBundleBefore.InvariantsEnforced.Should().Contain(i => i.Contains("Double-entry balance invariant"));

        // 4. Worker 1 claims the outbox message -> Claim is durably persisted in PostgreSQL
        using var scope1 = factory.Services.CreateScope();
        var db1 = scope1.ServiceProvider.GetRequiredService<BankingDbContext>();
        var claimer1 = new OutboxMessageClaimer(db1);
        var completion1 = new OutboxMessageCompletion(db1);

        var claimed1 = await claimer1.ClaimNextAsync(CancellationToken.None);
        claimed1.Should().NotBeNull();
        claimed1!.Id.Should().Be(outboxMessageB.Id);
        claimed1.Status.Should().Be(OutboxStatus.Processing);
        claimed1.LeaseToken.Should().NotBeNull();
        var leaseToken1 = claimed1.LeaseToken!.Value;

        var persistedClaim1 = await factory.ExecuteDbContextAsync(db =>
            db.OutboxMessages.AsNoTracking().SingleAsync(m => m.Id == outboxMessageB.Id));
        persistedClaim1.Status.Should().Be(OutboxStatus.Processing);
        persistedClaim1.LeaseToken.Should().Be(leaseToken1);
        persistedClaim1.RetryCount.Should().Be(1);

        // 5. Worker 1 is interrupted before publishing (simulated crash / lease expiration)
        await factory.ExecuteDbContextAsync(async db =>
        {
            await db.OutboxMessages
                .Where(m => m.Id == outboxMessageB.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.LeaseExpiresAt, DateTimeOffset.UtcNow.AddSeconds(-5)));
            return true;
        });

        // 6. Worker 2 comes online and reclaims the expired lease
        using var scope2 = factory.Services.CreateScope();
        var db2 = scope2.ServiceProvider.GetRequiredService<BankingDbContext>();
        var claimer2 = new OutboxMessageClaimer(db2);
        var completion2 = new OutboxMessageCompletion(db2);

        var claimed2 = await claimer2.ClaimNextAsync(CancellationToken.None);
        claimed2.Should().NotBeNull();
        claimed2!.Id.Should().Be(outboxMessageB.Id);
        claimed2.Status.Should().Be(OutboxStatus.Processing);
        var leaseToken2 = claimed2.LeaseToken!.Value;
        leaseToken2.Should().NotBe(leaseToken1, "reclaimed lease must have a distinct lease token");

        var persistedClaim2 = await factory.ExecuteDbContextAsync(db =>
            db.OutboxMessages.AsNoTracking().SingleAsync(m => m.Id == outboxMessageB.Id));
        persistedClaim2.RetryCount.Should().Be(2);

        // 7. Stale Worker 1 attempts to finalize its work -> Fenced and rejected by PostgreSQL predicate
        var staleCompletion = await completion1.MarkProcessedAsync(outboxMessageB.Id, leaseToken1, CancellationToken.None);
        staleCompletion.Should().BeFalse("fencing predicate must reject completion from stale lease owner");

        // 8. Active Worker 2 publishes the event payload and successfully finalizes the outbox record
        var outboxPayloadB = JsonSerializer.Deserialize<TransferCompletedIntegrationEvent>(outboxMessageB.Payload, Json)!;
        await workerHost.Services.GetRequiredService<IBus>().Publish(outboxPayloadB, ctx =>
        {
            ctx.MessageId = outboxMessageB.Id;
            ctx.CorrelationId = outboxMessageB.CorrelationId;
        });
        var activeCompletion = await completion2.MarkProcessedAsync(outboxMessageB.Id, leaseToken2, CancellationToken.None);
        activeCompletion.Should().BeTrue("active lease owner must successfully complete outbox message");

        var finalizedMessage = await factory.ExecuteDbContextAsync(db =>
            db.OutboxMessages.AsNoTracking().SingleAsync(m => m.Id == outboxMessageB.Id));
        finalizedMessage.Status.Should().Be(OutboxStatus.Processed);
        finalizedMessage.LeaseToken.Should().BeNull();

        // =========================================================================
        // Step 6: Observable consumer delivery & durable inbox duplicate absorption
        // =========================================================================
        // Await bounded observable confirmation that the consumer processed the first delivery
        await WaitUntilAsync(() => deliveryProbe.ConsumeCount >= 1, TimeSpan.FromSeconds(30));

        // Verify exactly one audit receipt exists
        var auditReceipt = await factory.ExecuteDbContextAsync(db =>
            db.TransferAuditReceipts.AsNoTracking().SingleOrDefaultAsync(r => r.TransferId == transferIdB));
        auditReceipt.Should().NotBeNull("consumer must persist audit receipt on delivery");

        // Simulate transport duplicate delivery: publish the exact same message to RabbitMQ with identical MessageId
        await workerHost.Services.GetRequiredService<IBus>().Publish(outboxPayloadB, ctx =>
        {
            ctx.MessageId = outboxMessageB.Id;
            ctx.CorrelationId = outboxMessageB.CorrelationId;
        });

        // Bounded, observable confirmation: await until consumer finishes processing the duplicate message
        await WaitUntilAsync(() => deliveryProbe.ConsumeCount >= 2, TimeSpan.FromSeconds(15));

        // Exactly ONE audit receipt exists despite duplicate delivery (durable inbox deduplication)
        var receiptCount = await factory.ExecuteDbContextAsync(db =>
            db.TransferAuditReceipts.CountAsync(r => r.TransferId == transferIdB));
        receiptCount.Should().Be(1, "durable inbox must prevent duplicate audit receipt on redelivery");

        // Verify inbox record state
        var inboxRecord = await factory.ExecuteDbContextAsync(db =>
            db.InboxMessages.AsNoTracking().SingleAsync(i =>
                i.Consumer == TransferAuditHandler.ConsumerName && i.MessageId == outboxMessageB.Id));
        inboxRecord.Status.Should().Be(InboxStatus.Completed);
        inboxRecord.AttemptCount.Should().Be(1, "duplicate delivery must be acknowledged without increasing attempt count");

        // Financial balances remain unchanged
        var finalCheckingBalance = await factory.ExecuteDbContextAsync(db =>
            db.AccountsReadModel.AsNoTracking().Where(a => a.Id == checkingId).Select(a => a.Balance).SingleAsync());
        finalCheckingBalance.Should().Be(943.00m);

        // =========================================================================
        // Step 7: Post-recovery deterministic evidence inspection
        // =========================================================================
        using var adminEvidenceReqAfter = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/v1/investigations/transfers/{transferIdB}/evidence");
        adminEvidenceReqAfter.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);
        using var adminEvidenceRespAfter = await client.SendAsync(adminEvidenceReqAfter);
        adminEvidenceRespAfter.StatusCode.Should().Be(HttpStatusCode.OK);

        var evidenceBundleAfter = (await adminEvidenceRespAfter.Content.ReadFromJsonAsync<TransferEvidenceBundle>(Json))!;
        evidenceBundleAfter.DeterministicSummary.Should().Contain("One durable audit receipt was observed");

        // =========================================================================
        // Step 8: Global bounded ledger reconciliation passes
        // =========================================================================
        using var reconReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/ledger/reconciliation");
        reconReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);
        using var reconResp = await client.SendAsync(reconReq);
        reconResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var reconJson = await reconResp.Content.ReadFromJsonAsync<JsonElement>(Json);
        reconJson.GetProperty("isTrialBalanceBalanced").GetBoolean().Should().BeTrue();
        reconJson.GetProperty("isFullyReconciled").GetBoolean().Should().BeTrue();

        await workerHost.StopAsync();
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            if (condition()) return;
            await Task.Delay(50);
        }
        condition().Should().BeTrue($"condition must be met within {timeout.TotalSeconds} seconds");
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            if (await condition()) return;
            await Task.Delay(50);
        }
        (await condition()).Should().BeTrue($"async condition must be met within {timeout.TotalSeconds} seconds");
    }

    private IHost BuildWorkerHost(string queue, ConsumerDeliveryProbe probe)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddOpenTelemetry().WithTracing(tracing => tracing
            .AddSource(OperationTelemetry.SourceName, DiagnosticHeaders.DefaultListenerName));
        builder.Configuration["ConnectionStrings:Postgres"] = factory.PostgresConnectionString;
        builder.Services.AddInfrastructure(builder.Configuration);
        builder.Services.Configure<MassTransitHostOptions>(options => options.WaitUntilStarted = true);
        builder.Services.AddMassTransit(bus =>
        {
            bus.AddConsumer<TransferAuditConsumer>();
            bus.UsingRabbitMq((context, rabbit) =>
            {
                rabbit.Host(factory.RabbitMqHost, (ushort)factory.RabbitMqPort, "/", credentials =>
                {
                    credentials.Username(factory.RabbitMqUsername);
                    credentials.Password(factory.RabbitMqPassword);
                });
                rabbit.ConnectConsumeObserver(probe);
                rabbit.ReceiveEndpoint(queue, endpoint => TransferAuditConsumer.Configure(endpoint, context));
            });
        });
        return builder.Build();
    }

    private async Task<AuthResponse> RegisterAdminOperatorAsync()
    {
        using var normalClient = factory.CreateClient();
        var baseApi = new BankingApiClient(normalClient);
        var registered = await baseApi.RegisterAsync();
        await factory.ExecuteDbContextAsync(async db =>
        {
            await db.Users
                .Where(u => u.Id == registered.UserId)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.Role, UserRoles.Admin));
            return true;
        });
        return await baseApi.LoginAsync(registered.Email);
    }

    private sealed class DroppedResponseDelegatingHandler : DelegatingHandler
    {
        public bool DropNextResponse { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken);
            if (DropNextResponse)
            {
                DropNextResponse = false;
                // Dispose server response and throw to simulate client socket disconnect / response drop
                // after the server successfully processed and committed the transaction.
                response.Dispose();
                throw new HttpRequestException(
                    "Simulated transport connection reset: response was lost in transit after server database commit.",
                    null,
                    HttpStatusCode.ServiceUnavailable);
            }
            return response;
        }
    }

    private sealed class ConsumerDeliveryProbe : IConsumeObserver
    {
        private int consumeCount;
        public Guid TargetMessageId { get; set; }

        public int ConsumeCount => Volatile.Read(ref consumeCount);

        public Task PreConsume<T>(ConsumeContext<T> context) where T : class => Task.CompletedTask;

        public Task PostConsume<T>(ConsumeContext<T> context) where T : class
        {
            if (TargetMessageId != Guid.Empty && context.MessageId == TargetMessageId)
            {
                Interlocked.Increment(ref consumeCount);
            }
            return Task.CompletedTask;
        }

        public Task ConsumeFault<T>(ConsumeContext<T> context, Exception exception) where T : class => Task.CompletedTask;
    }
}
