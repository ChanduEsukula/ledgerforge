using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Banking.Application.Assistant;
using Banking.Application.Demo;
using Banking.Application.Risk;
using Banking.Infrastructure.Demo;
using Banking.IntegrationTests.Support;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Banking.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class PaymentRiskPostgresIntegrationTests(BankingApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task should_simulate_card_transaction_record_advisory_risk_preserve_ledger_and_idempotency_and_explain_with_evidence()
    {
        using var demoHost = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
                services.Configure<DemoSessionOptions>(options =>
                {
                    options.Enabled = true;
                    options.MaxSessionsPerDay = 10_000;
                    options.MaxSessionsPerIpPerHour = 10_000;
                })));
        using var client = demoHost.CreateClient();

        using var provisionResp = await client.PostAsync("/api/v1/demo/sessions", null);
        provisionResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var demoSession = (await provisionResp.Content.ReadFromJsonAsync<DemoSessionResponse>(Json))!;
        var checkingId = demoSession.Accounts[0].AccountId;

        // 1. Standalone feature evaluation endpoint
        using var evalReq = BankingApiClient.CreateRequest(
            HttpMethod.Post,
            "/api/v1/risk/evaluate-features",
            demoSession.AccessToken,
            body: new
            {
                amount = 420.00m,
                creditCard = 1,
                remote = 1,
                hour = 3,
                distance = 75.0
            });
        using var evalResp = await client.SendAsync(evalReq);
        evalResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var standaloneEval = (await evalResp.Content.ReadFromJsonAsync<CardSimModelEvaluationResult>(Json))!;
        standaloneEval.RiskScore.Should().BeApproximately(0.593291, 1e-6);
        standaloneEval.RiskCategory.Should().Be("High");
        standaloneEval.AdvisoryDecision.Should().Be("ReviewRecommended");

        // 2. Submit simulated card transaction with Idempotency-Key
        var idempotencyKey = $"sim-card-{Guid.NewGuid():N}";
        using var simReq = BankingApiClient.CreateRequest(
            HttpMethod.Post,
            "/api/v1/risk/simulated-card-transactions",
            demoSession.AccessToken,
            idempotencyKey: idempotencyKey,
            body: new
            {
                amount = 420.00m,
                creditCard = 1,
                remote = 1,
                hour = 3,
                distance = 75.0,
                merchantDescriptor = "Nocturnal Electronics Store"
            });
        using var simResp = await client.SendAsync(simReq);
        simResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var simResult = (await simResp.Content.ReadFromJsonAsync<SimulatedCardTransactionResponse>(Json))!;

        var operationId = simResult.Transfer.TransferId;
        simResult.Transfer.Amount.Should().Be(420.00m);
        simResult.Transfer.Status.Should().Be("Completed");
        simResult.RiskAssessment.OperationId.Should().Be(operationId);
        simResult.RiskAssessment.Status.Should().Be("evaluated");
        simResult.RiskAssessment.ModelVersion.Should().Be("cardsim-hgb-baseline-sigmoid-v1");
        simResult.RiskAssessment.RiskScore.Should().BeApproximately(0.593291, 1e-6);
        simResult.RiskAssessment.RiskCategory.Should().Be("High");
        simResult.RiskAssessment.AdvisoryDecision.Should().Be("ReviewRecommended");
        simResult.RiskAssessment.FeatureContributions.Should().HaveCount(5);

        // 3. Replay with identical Idempotency-Key must not double-debit checking account
        using var replayReq = BankingApiClient.CreateRequest(
            HttpMethod.Post,
            "/api/v1/risk/simulated-card-transactions",
            demoSession.AccessToken,
            idempotencyKey: idempotencyKey,
            body: new
            {
                amount = 420.00m,
                creditCard = 1,
                remote = 1,
                hour = 3,
                distance = 75.0,
                merchantDescriptor = "Nocturnal Electronics Store"
            });
        using var replayResp = await client.SendAsync(replayReq);
        replayResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var replayResult = (await replayResp.Content.ReadFromJsonAsync<SimulatedCardTransactionResponse>(Json))!;
        replayResult.Transfer.TransferId.Should().Be(operationId);
        replayResult.RiskAssessment.AssessmentId.Should().Be(simResult.RiskAssessment.AssessmentId);

        // 4. Verify database state: checking balance (1000 - 420 = 580) and balanced double-entry journal
        var checkingRow = await factory.ExecuteDbContextAsync(db =>
            db.AccountsReadModel.AsNoTracking().SingleAsync(a => a.Id == checkingId));
        checkingRow.Balance.Should().Be(580.00m);

        var journalPostings = await factory.ExecuteDbContextAsync(async db =>
        {
            var entry = await db.JournalEntries.AsNoTracking()
                .SingleAsync(j => j.OperationId == operationId && j.OperationType == "Transfer");
            return await db.JournalPostings.AsNoTracking()
                .Where(p => p.JournalEntryId == entry.Id)
                .ToListAsync();
        });
        journalPostings.Should().HaveCount(2);
        journalPostings.Where(p => p.Direction == "Debit").Sum(p => p.AmountMinorUnits).Should().Be(42_000L);
        journalPostings.Where(p => p.Direction == "Credit").Sum(p => p.AmountMinorUnits).Should().Be(42_000L);

        // 5. List and get assessment endpoints
        using var listReq = BankingApiClient.CreateRequest(
            HttpMethod.Get,
            "/api/v1/risk/assessments",
            demoSession.AccessToken);
        using var listResp = await client.SendAsync(listReq);
        listResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var list = (await listResp.Content.ReadFromJsonAsync<IReadOnlyList<PaymentRiskAssessmentDto>>(Json))!;
        list.Should().ContainSingle(x => x.OperationId == operationId);

        // 6. Evidence-grounded AI explanation endpoint
        using var explainReq = BankingApiClient.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/risk/assessments/{operationId:D}/explain",
            demoSession.AccessToken,
            body: new { question = "Why was this simulated transaction flagged for review?" });
        using var explainResp = await client.SendAsync(explainReq);
        explainResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var explanation = (await explainResp.Content.ReadFromJsonAsync<AssistantMessageResponse>(Json))!;

        explanation.Status.Should().Be("completed");
        explanation.Reply.Should().Contain("cardsim-hgb-baseline-sigmoid-v1");
        explanation.Reply.Should().Contain("ReviewRecommended");
        explanation.Findings.Should().NotBeEmpty();
        explanation.Findings.All(f => f.EvidenceIds.Contains("E1")).Should().BeTrue();
        explanation.AssumptionsAndUncertainties.Should().NotBeEmpty();
        explanation.EvidenceCards.Should().Contain(c => c.Kind == "transaction_explanation");
        explanation.EvidenceCards.Should().Contain(c => c.Kind == "risk_assessment");
    }

    [Fact]
    public async Task should_fail_open_safely_when_ml_inference_throws_preserving_financial_transfer_and_double_entry_journal()
    {
        using var failOpenHost = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                services.Configure<DemoSessionOptions>(options =>
                {
                    options.Enabled = true;
                    options.MaxSessionsPerDay = 10_000;
                    options.MaxSessionsPerIpPerHour = 10_000;
                });
                services.RemoveAll<ICardSimModelEvaluator>();
                services.AddSingleton<ICardSimModelEvaluator>(new ThrowingCardSimEvaluator());
            }));
        using var client = failOpenHost.CreateClient();

        using var provisionResp = await client.PostAsync("/api/v1/demo/sessions", null);
        provisionResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var demoSession = (await provisionResp.Content.ReadFromJsonAsync<DemoSessionResponse>(Json))!;
        var checkingId = demoSession.Accounts[0].AccountId;

        using var simReq = BankingApiClient.CreateRequest(
            HttpMethod.Post,
            "/api/v1/risk/simulated-card-transactions",
            demoSession.AccessToken,
            idempotencyKey: $"fail-open-{Guid.NewGuid():N}",
            body: new
            {
                amount = 65.00m,
                creditCard = 1,
                remote = 1,
                hour = 4,
                distance = 40.0,
                merchantDescriptor = "Fail-Open Test Merchant"
            });
        using var simResp = await client.SendAsync(simReq);
        simResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var simResult = (await simResp.Content.ReadFromJsonAsync<SimulatedCardTransactionResponse>(Json))!;

        // Financial transfer and double-entry ledger must succeed even when ML inference throws
        simResult.Transfer.Status.Should().Be("Completed");
        simResult.Transfer.Amount.Should().Be(65.00m);
        simResult.RiskAssessment.Status.Should().Be("failed_open");
        simResult.RiskAssessment.RiskScore.Should().BeNull();
        simResult.RiskAssessment.RiskCategory.Should().Be("Unavailable");
        simResult.RiskAssessment.AdvisoryDecision.Should().Be("UnavailableFailOpen");

        var checkingRow = await factory.ExecuteDbContextAsync(db =>
            db.AccountsReadModel.AsNoTracking().SingleAsync(a => a.Id == checkingId));
        checkingRow.Balance.Should().Be(935.00m);

        var journalBalanced = await factory.ExecuteDbContextAsync(async db =>
        {
            var entry = await db.JournalEntries.AsNoTracking()
                .SingleAsync(j => j.OperationId == simResult.Transfer.TransferId && j.OperationType == "Transfer");
            var postings = await db.JournalPostings.AsNoTracking()
                .Where(p => p.JournalEntryId == entry.Id)
                .ToListAsync();
            return postings.Count == 2
                && postings.Where(p => p.Direction == "Debit").Sum(p => p.AmountMinorUnits) == 6_500L
                && postings.Where(p => p.Direction == "Credit").Sum(p => p.AmountMinorUnits) == 6_500L;
        });
        journalBalanced.Should().BeTrue();
    }

    [Fact]
    public async Task should_reconcile_by_exact_idempotency_key_never_matching_earlier_identical_payment_and_synthesize_fail_open_when_assessment_row_is_missing()
    {
        using var demoHost = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
                services.Configure<DemoSessionOptions>(options =>
                {
                    options.Enabled = true;
                    options.MaxSessionsPerDay = 10_000;
                    options.MaxSessionsPerIpPerHour = 10_000;
                })));
        using var client = demoHost.CreateClient();

        using var provisionResp = await client.PostAsync("/api/v1/demo/sessions", null);
        provisionResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var demoSession = (await provisionResp.Content.ReadFromJsonAsync<DemoSessionResponse>(Json))!;
        var checkingId = demoSession.Accounts[0].AccountId;

        var identicalBody = new
        {
            amount = 28.50m,
            creditCard = 0,
            remote = 0,
            hour = 14,
            distance = 3.2,
            merchantDescriptor = "Neighborhood Market POS"
        };

        // 1. Payment A succeeds with keyA
        var keyA = $"sim-card-A-{Guid.NewGuid():N}";
        using var reqA = BankingApiClient.CreateRequest(
            HttpMethod.Post,
            "/api/v1/risk/simulated-card-transactions",
            demoSession.AccessToken,
            idempotencyKey: keyA,
            body: identicalBody);
        using var respA = await client.SendAsync(reqA);
        respA.StatusCode.Should().Be(HttpStatusCode.Created);
        var resultA = (await respA.Content.ReadFromJsonAsync<SimulatedCardTransactionResponse>(Json))!;

        // 2. Payment B has identical inputs (amount, features, merchant text) but a different request identity (keyB)
        // Before B commits, reconciling with keyB must return 404 Not Found and NEVER return Payment A!
        var keyB = $"sim-card-B-{Guid.NewGuid():N}";
        using var preCommitReconcileReq = BankingApiClient.CreateRequest(
            HttpMethod.Get,
            "/api/v1/risk/simulated-card-transactions/reconcile",
            demoSession.AccessToken,
            idempotencyKey: keyB);
        using var preCommitReconcileResp = await client.SendAsync(preCommitReconcileReq);
        preCommitReconcileResp.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // 3. Payment B commits with keyB, and replaying B with keyB creates at most one operation for B
        using var reqB1 = BankingApiClient.CreateRequest(
            HttpMethod.Post,
            "/api/v1/risk/simulated-card-transactions",
            demoSession.AccessToken,
            idempotencyKey: keyB,
            body: identicalBody);
        using var respB1 = await client.SendAsync(reqB1);
        respB1.StatusCode.Should().Be(HttpStatusCode.Created);
        var resultB1 = (await respB1.Content.ReadFromJsonAsync<SimulatedCardTransactionResponse>(Json))!;
        resultB1.Transfer.TransferId.Should().NotBe(resultA.Transfer.TransferId);

        using var reqB2 = BankingApiClient.CreateRequest(
            HttpMethod.Post,
            "/api/v1/risk/simulated-card-transactions",
            demoSession.AccessToken,
            idempotencyKey: keyB,
            body: identicalBody);
        using var respB2 = await client.SendAsync(reqB2);
        respB2.StatusCode.Should().Be(HttpStatusCode.Created);
        var resultB2 = (await respB2.Content.ReadFromJsonAsync<SimulatedCardTransactionResponse>(Json))!;
        resultB2.Transfer.TransferId.Should().Be(resultB1.Transfer.TransferId);

        // Reconciling by keyB returns B's exact TransferId (never A's)
        using var reconcileBReq = BankingApiClient.CreateRequest(
            HttpMethod.Get,
            "/api/v1/risk/simulated-card-transactions/reconcile",
            demoSession.AccessToken,
            idempotencyKey: keyB);
        using var reconcileBResp = await client.SendAsync(reconcileBReq);
        reconcileBResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var reconciledB = (await reconcileBResp.Content.ReadFromJsonAsync<SimulatedCardTransactionResponse>(Json))!;
        reconciledB.Transfer.TransferId.Should().Be(resultB1.Transfer.TransferId);
        reconciledB.Transfer.TransferId.Should().NotBe(resultA.Transfer.TransferId);
        reconciledB.RiskAssessment.Status.Should().Be("evaluated");

        // Total checking balance reflects exactly 2 operations: A ($28.50) + B ($28.50) = $57.00 -> 1,000 - 57 = 943.00
        var checkingRow = await factory.ExecuteDbContextAsync(db =>
            db.AccountsReadModel.AsNoTracking().SingleAsync(a => a.Id == checkingId));
        checkingRow.Balance.Should().Be(943.00m);

        // 4. Simulate missing risk assessment row in PaymentRiskAssessments for committed Payment B
        await factory.ExecuteDbContextAsync(async db =>
        {
            var row = await db.PaymentRiskAssessments
                .SingleAsync(r => r.OperationId == resultB1.Transfer.TransferId);
            db.PaymentRiskAssessments.Remove(row);
            return await db.SaveChangesAsync();
        });

        // Reconciling B when its PaymentRiskAssessment row is missing still confirms the committed payment (Completed)
        // and returns a separate fail-open advisory risk status (never interpreting "assessment not found" as "payment failed").
        using var reconcileMissingAssessmentReq = BankingApiClient.CreateRequest(
            HttpMethod.Get,
            "/api/v1/risk/simulated-card-transactions/reconcile",
            demoSession.AccessToken,
            idempotencyKey: keyB);
        using var reconcileMissingAssessmentResp = await client.SendAsync(reconcileMissingAssessmentReq);
        reconcileMissingAssessmentResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var reconciledMissing = (await reconcileMissingAssessmentResp.Content.ReadFromJsonAsync<SimulatedCardTransactionResponse>(Json))!;
        reconciledMissing.Transfer.TransferId.Should().Be(resultB1.Transfer.TransferId);
        reconciledMissing.Transfer.Status.Should().Be("Completed");
        reconciledMissing.RiskAssessment.OperationId.Should().Be(resultB1.Transfer.TransferId);
        reconciledMissing.RiskAssessment.Status.Should().Be("failed_open");
        reconciledMissing.RiskAssessment.RiskScore.Should().BeNull();
        reconciledMissing.RiskAssessment.RiskCategory.Should().Be("Unavailable");
        reconciledMissing.RiskAssessment.AdvisoryDecision.Should().Be("UnavailableFailOpen");
        reconciledMissing.RiskAssessment.Features.Should().BeNull();
        reconciledMissing.RiskAssessment.EvaluatedAt.Should().BeNull();
        reconciledMissing.RiskAssessment.ModelName.Should().Be("Unavailable");
        reconciledMissing.RiskAssessment.ModelVersion.Should().Be("Unavailable");
        reconciledMissing.RiskAssessment.FeatureContributions.Should().BeEmpty();
    }

    [Fact]
    public async Task should_reconcile_non_default_scenario_with_missing_assessment_without_fabricating_defaults_in_response_or_explanation()
    {
        using var demoHost = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
                services.PostConfigure<DemoSessionOptions>(options =>
                {
                    options.Enabled = true;
                    options.MaxSessionsPerDay = 10_000;
                    options.MaxSessionsPerIpPerHour = 10_000;
                })));
        using var client = demoHost.CreateClient();

        using var provisionResp = await client.PostAsync("/api/v1/demo/sessions", null);
        provisionResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var demoSession = (await provisionResp.Content.ReadFromJsonAsync<DemoSessionResponse>(Json))!;

        // Non-default scenario parameters (CreditCard=1, Remote=1, Hour=3, Distance=48.7)
        var nonDefaultBody = new
        {
            amount = 74.25m,
            creditCard = 1,
            remote = 1,
            hour = 3,
            distance = 48.7,
            merchantDescriptor = "Luxury Electronics CNP"
        };
        var idempotencyKey = $"non-default-{Guid.NewGuid():N}";

        using var postReq = BankingApiClient.CreateRequest(
            HttpMethod.Post,
            "/api/v1/risk/simulated-card-transactions",
            demoSession.AccessToken,
            idempotencyKey: idempotencyKey,
            body: nonDefaultBody);
        using var postResp = await client.SendAsync(postReq);
        postResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var postResult = (await postResp.Content.ReadFromJsonAsync<SimulatedCardTransactionResponse>(Json))!;
        postResult.Transfer.Status.Should().Be("Completed");
        postResult.RiskAssessment.Features.Should().NotBeNull();
        postResult.RiskAssessment.Features!.CreditCard.Should().Be(1);

        // Delete the assessment row to simulate missing advisory assessment
        await factory.ExecuteDbContextAsync(async db =>
        {
            var row = await db.PaymentRiskAssessments
                .SingleAsync(r => r.OperationId == postResult.Transfer.TransferId);
            db.PaymentRiskAssessments.Remove(row);
            return await db.SaveChangesAsync();
        });

        // Reconcile using exact idempotency key
        using var reconcileReq = BankingApiClient.CreateRequest(
            HttpMethod.Get,
            "/api/v1/risk/simulated-card-transactions/reconcile",
            demoSession.AccessToken,
            idempotencyKey: idempotencyKey);
        using var reconcileResp = await client.SendAsync(reconcileReq);
        reconcileResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var reconciled = (await reconcileResp.Content.ReadFromJsonAsync<SimulatedCardTransactionResponse>(Json))!;

        // Confirms the completed payment is preserved
        reconciled.Transfer.TransferId.Should().Be(postResult.Transfer.TransferId);
        reconciled.Transfer.Amount.Should().Be(74.25m);
        reconciled.Transfer.Status.Should().Be("Completed");

        // Confirms no fabricated feature values or model execution timestamps appear in response
        reconciled.RiskAssessment.Features.Should().BeNull();
        reconciled.RiskAssessment.EvaluatedAt.Should().BeNull();
        reconciled.RiskAssessment.ModelName.Should().Be("Unavailable");
        reconciled.RiskAssessment.ModelVersion.Should().Be("Unavailable");
        reconciled.RiskAssessment.FeatureSchemaVersion.Should().Be("Unavailable");
        reconciled.RiskAssessment.FeatureContributions.Should().BeEmpty();
        reconciled.RiskAssessment.Status.Should().Be("failed_open");
        reconciled.RiskAssessment.AdvisoryDecision.Should().Be("UnavailableFailOpen");

        // Ask for explanation
        using var explainReq = BankingApiClient.CreateRequest(
            HttpMethod.Post,
            $"/api/v1/risk/assessments/{postResult.Transfer.TransferId}/explain",
            demoSession.AccessToken,
            body: new { question = "Why was this transaction assessed?" });
        using var explainResp = await client.SendAsync(explainReq);
        explainResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var explanation = (await explainResp.Content.ReadFromJsonAsync<AssistantMessageResponse>(Json))!;

        // Confirms explanation distinguishes confirmed payment facts from unavailable assessment information
        explanation.Reply.Should().Contain("completed in the ledger");
        explanation.Reply.Should().Contain("failed_open");
        explanation.Findings.Should().Contain(f => f.Claim.Contains("Pre-authorization card scenario details are unavailable"));
        // Never cite fabricated default values (hour 12, distance 0.0)
        explanation.Findings.Should().NotContain(f => f.Claim.Contains("hour=12"));
        explanation.Findings.Should().NotContain(f => f.Claim.Contains("distance=0.0"));
    }

    private sealed class ThrowingCardSimEvaluator : ICardSimModelEvaluator
    {
        public CardSimModelEvaluationResult Evaluate(CardSimTransactionFeatures features)
            => throw new InvalidOperationException("Simulated ML model runtime failure.");
    }
}
