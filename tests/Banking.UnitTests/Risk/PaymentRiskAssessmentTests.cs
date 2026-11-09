using System.Text.Json;
using Banking.Application.Investigations;
using Banking.Application.Risk;
using Banking.Application.Transfers;
using Banking.Infrastructure.Risk;
using FluentAssertions;

namespace Banking.UnitTests.Risk;

public sealed class PaymentRiskAssessmentTests
{
    [Fact]
    public void CardSimJsonModelEvaluator_produces_exact_cpu_parity_with_python_sklearn_calibrated_model()
    {
        var evaluator = new CardSimJsonModelEvaluator();

        // 1. Routine local daytime POS debit purchase -> Low risk (0.000254)
        var lowResult = evaluator.Evaluate(new CardSimTransactionFeatures(
            Amount: 28.50m,
            CreditCard: 0,
            Remote: 0,
            Hour: 14,
            Distance: 3.2));

        lowResult.ModelName.Should().Be("hist_gradient_boosting");
        lowResult.ModelVersion.Should().Be("cardsim-hgb-baseline-sigmoid-v1");
        lowResult.FeatureSchemaVersion.Should().Be("cardsim-baseline-5f-v1");
        lowResult.RiskScore.Should().BeApproximately(0.000254, 1e-6);
        lowResult.RiskCategory.Should().Be("Low");
        lowResult.AdvisoryDecision.Should().Be("StandardMonitoring");
        lowResult.ElevatedThreshold.Should().Be(0.15);
        lowResult.ReviewThreshold.Should().Be(0.46);
        lowResult.FeatureContributions.Should().HaveCount(5);
        lowResult.Limitations.Should().NotBeEmpty();

        // 2. Late-night remote debit purchase -> Medium risk (0.297004)
        var mediumResult = evaluator.Evaluate(new CardSimTransactionFeatures(
            Amount: 31.95m,
            CreditCard: 0,
            Remote: 1,
            Hour: 3,
            Distance: 80.0));

        mediumResult.RiskScore.Should().BeApproximately(0.297004, 1e-6);
        mediumResult.RiskCategory.Should().Be("Medium");
        mediumResult.AdvisoryDecision.Should().Be("ElevatedMonitoring");
        mediumResult.FeatureContributions[0].Feature.Should().Be("hour");
        mediumResult.FeatureContributions[0].Direction.Should().Be("increases_risk");

        // 3. High-amount nocturnal remote credit card purchase -> High risk (0.593291)
        var highResult = evaluator.Evaluate(new CardSimTransactionFeatures(
            Amount: 420.00m,
            CreditCard: 1,
            Remote: 1,
            Hour: 3,
            Distance: 75.0));

        highResult.RiskScore.Should().BeApproximately(0.593291, 1e-6);
        highResult.RiskCategory.Should().Be("High");
        highResult.AdvisoryDecision.Should().Be("ReviewRecommended");
        highResult.FeatureContributions[0].Feature.Should().Be("amount");
        highResult.FeatureContributions[0].Direction.Should().Be("increases_risk");
        highResult.ExplanationSummary.Should().Contain("ReviewRecommended");
        highResult.ExplanationSummary.Should().Contain("Advisory assessment only");
    }

    [Fact]
    public void CardSimJsonModelEvaluator_validates_pre_auth_feature_bounds()
    {
        var evaluator = new CardSimJsonModelEvaluator();

        var zeroAmount = () => evaluator.Evaluate(new CardSimTransactionFeatures(0m, 1, 0, 12, 5.0));
        zeroAmount.Should().Throw<ArgumentException>().WithMessage("*amount*");

        var invalidCard = () => evaluator.Evaluate(new CardSimTransactionFeatures(25m, 2, 0, 12, 5.0));
        invalidCard.Should().Throw<ArgumentException>().WithMessage("*creditCard*");

        var invalidRemote = () => evaluator.Evaluate(new CardSimTransactionFeatures(25m, 1, -1, 12, 5.0));
        invalidRemote.Should().Throw<ArgumentException>().WithMessage("*remote*");

        var invalidHour = () => evaluator.Evaluate(new CardSimTransactionFeatures(25m, 1, 0, 24, 5.0));
        invalidHour.Should().Throw<ArgumentException>().WithMessage("*hour*");

        var negativeDistance = () => evaluator.Evaluate(new CardSimTransactionFeatures(25m, 1, 0, 12, -1.0));
        negativeDistance.Should().Throw<ArgumentException>().WithMessage("*distance*");
    }

    [Fact]
    public void PaymentRiskAssessmentService_ToDto_preserves_fail_open_status_and_limitations()
    {
        var record = new PaymentRiskAssessmentRecord
        {
            Id = Guid.NewGuid(),
            OperationId = Guid.NewGuid(),
            OwnerUserId = Guid.NewGuid(),
            SourceAccountId = Guid.NewGuid(),
            DestinationAccountId = Guid.NewGuid(),
            Amount = 120.00m,
            Description = "Simulated card purchase",
            Status = "failed_open",
            ModelName = "hist_gradient_boosting",
            ModelVersion = "cardsim-hgb-baseline-sigmoid-v1",
            FeatureSchemaVersion = "cardsim-baseline-5f-v1",
            RiskScore = null,
            RawLogOdds = null,
            RiskCategory = "Unavailable",
            AdvisoryDecision = "UnavailableFailOpen",
            ElevatedThreshold = 0.15,
            ReviewThreshold = 0.46,
            FeaturesJson = "{\"amount\":120.00,\"creditCard\":1,\"remote\":1,\"hour\":3,\"distance\":50.0}",
            FeatureContributionsJson = "[]",
            ExplanationSummary = "Advisory ML risk inference was unavailable (fail-open); the underlying financial transfer and double-entry ledger postings completed normally.",
            LimitationsJson = "[\"Advisory ML risk evaluation failed open.\"]",
            EvaluatedAt = DateTimeOffset.UtcNow
        };

        var dto = PaymentRiskAssessmentService.ToDto(record);
        dto.Status.Should().Be("failed_open");
        dto.RiskScore.Should().BeNull();
        dto.RiskCategory.Should().Be("Unavailable");
        dto.AdvisoryDecision.Should().Be("UnavailableFailOpen");
        dto.Features.Should().NotBeNull();
        dto.Features!.Amount.Should().Be(120.00m);
        dto.Limitations.Should().ContainSingle().Which.Should().Contain("failed open");

        // When FeaturesJson is missing or corrupted, features must explicitly be null (never fabricated defaults)
        record.FeaturesJson = "{}";
        var dtoWithoutFeatures = PaymentRiskAssessmentService.ToDto(record);
        dtoWithoutFeatures.Features.Should().BeNull();

        record.FeaturesJson = "invalid-json";
        var dtoWithCorruptedFeatures = PaymentRiskAssessmentService.ToDto(record);
        dtoWithCorruptedFeatures.Features.Should().BeNull();

        // When synthesizing missing assessment fallback, features and evaluatedAt must explicitly be null
        var fallbackDto = PaymentRiskAssessmentService.BuildUnavailableFailOpenDto(
            record.OwnerUserId,
            new TransferResponse(record.OperationId, record.SourceAccountId, record.DestinationAccountId, 120.00m, "Completed", "Simulated card", DateTimeOffset.UtcNow));
        fallbackDto.Features.Should().BeNull();
        fallbackDto.EvaluatedAt.Should().BeNull();
        fallbackDto.ModelName.Should().Be("Unavailable");
        fallbackDto.ModelVersion.Should().Be("Unavailable");
        fallbackDto.FeatureSchemaVersion.Should().Be("Unavailable");
        fallbackDto.FeatureContributions.Should().BeEmpty();
    }

    [Fact]
    public async Task TransferInvestigator_supports_inspect_risk_assessment_tool_and_verifies_evidence_citations()
    {
        InvestigationTools.IsAllowed(InvestigationTools.RiskAssessment).Should().BeTrue();

        var transferId = Guid.NewGuid();
        var reader = new StubRiskInvestigationEvidenceReader();
        var model = new ScriptedInvestigationModel(
        [
            new InvestigationTurn(
                [
                    new InvestigationToolCall("c1", InvestigationTools.Payment, "{}"),
                    new InvestigationToolCall("c2", InvestigationTools.RiskAssessment, "{}")
                ],
                null),
            new InvestigationTurn(
                [],
                new InvestigationConclusion(
                    "completed",
                    [
                        new InvestigationFinding("Transfer completed for 420.00 USD.", ["E1"]),
                        new InvestigationFinding("CardSim model cardsim-hgb-baseline-sigmoid-v1 assigned High risk score 0.5933 (ReviewRecommended).", ["E2"])
                    ],
                    ["CardSim risk scores are advisory probabilities from simulated data and do not prove fraud."],
                    ["manual_review"]))
        ]);

        var investigator = new TransferInvestigator(reader, model);
        var report = await investigator.InvestigateAsync(
            transferId,
            "Why was this simulated transaction flagged for review?",
            CancellationToken.None);

        report.Status.Should().Be("completed");
        report.Evidence.Should().HaveCount(2);
        report.Evidence[1].Tool.Should().Be(InvestigationTools.RiskAssessment);
        report.Findings.Should().Contain(f => f.Claim.Contains("0.5933") && f.EvidenceIds.Contains("E2"));
    }

    private sealed class StubRiskInvestigationEvidenceReader : IInvestigationEvidenceReader
    {
        public Task EnsureExistsAsync(Guid transferId, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public Task<JsonElement> ReadAsync(Guid transferId, string tool, CancellationToken cancellationToken)
        {
            var payload = tool switch
            {
                InvestigationTools.Payment => JsonSerializer.SerializeToElement(new
                {
                    id = transferId,
                    status = "Completed",
                    amount = 420.00m
                }),
                InvestigationTools.RiskAssessment => JsonSerializer.SerializeToElement(new
                {
                    found = true,
                    operationId = transferId,
                    modelVersion = "cardsim-hgb-baseline-sigmoid-v1",
                    riskScore = 0.593291,
                    riskCategory = "High",
                    advisoryDecision = "ReviewRecommended"
                }),
                _ => JsonSerializer.SerializeToElement(new { })
            };
            return Task.FromResult(payload);
        }
    }

    private sealed class ScriptedInvestigationModel(IReadOnlyList<InvestigationTurn> turns)
        : IInvestigationModel, IInvestigationSession
    {
        private int _index;

        public void EnsureAvailable()
        {
        }

        public IInvestigationSession CreateSession(string question) => this;

        public Task<InvestigationTurn> NextAsync(
            IReadOnlyList<InvestigationToolOutput> outputs,
            CancellationToken cancellationToken)
            => Task.FromResult(turns[_index++]);
    }
}
