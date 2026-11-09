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

    private sealed class ThrowingCardSimEvaluator : ICardSimModelEvaluator
    {
        public CardSimModelEvaluationResult Evaluate(CardSimTransactionFeatures features)
            => throw new InvalidOperationException("Simulated ML model runtime failure.");
    }
}
