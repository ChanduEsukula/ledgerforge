using Banking.Application.Assistant;
using Banking.Application.Transfers;

namespace Banking.Application.Risk;

public sealed record CardSimTransactionFeatures(
    decimal Amount,
    int CreditCard,
    int Remote,
    int Hour,
    double Distance);

public sealed record RiskFeatureContributionDto(
    string Feature,
    double Value,
    double ReferenceValue,
    double ScoreDelta,
    string Direction);

public sealed record CardSimModelEvaluationResult(
    string ModelName,
    string ModelVersion,
    string FeatureSchemaVersion,
    double RiskScore,
    double RawLogOdds,
    string RiskCategory,
    string AdvisoryDecision,
    double ElevatedThreshold,
    double ReviewThreshold,
    CardSimTransactionFeatures Features,
    IReadOnlyList<RiskFeatureContributionDto> FeatureContributions,
    string ExplanationSummary,
    IReadOnlyList<string> Limitations);

public sealed record PaymentRiskAssessmentDto(
    Guid AssessmentId,
    Guid OperationId,
    Guid OwnerUserId,
    Guid SourceAccountId,
    Guid DestinationAccountId,
    decimal Amount,
    string Description,
    string Status,
    string ModelName,
    string ModelVersion,
    string FeatureSchemaVersion,
    double? RiskScore,
    double? RawLogOdds,
    string RiskCategory,
    string AdvisoryDecision,
    double ElevatedThreshold,
    double ReviewThreshold,
    CardSimTransactionFeatures? Features,
    IReadOnlyList<RiskFeatureContributionDto> FeatureContributions,
    string ExplanationSummary,
    IReadOnlyList<string> Limitations,
    DateTimeOffset? EvaluatedAt);

public sealed record SimulateCardTransactionCommand(
    decimal Amount,
    int CreditCard,
    int Remote,
    int Hour,
    double Distance,
    string? MerchantDescriptor,
    string IdempotencyKey,
    Guid RequesterUserId,
    string RequesterRole);

public sealed record SimulatedCardTransactionResponse(
    TransferResponse Transfer,
    PaymentRiskAssessmentDto RiskAssessment);

public interface ICardSimModelEvaluator
{
    CardSimModelEvaluationResult Evaluate(CardSimTransactionFeatures features);
}

public interface IPaymentRiskAssessmentService
{
    CardSimModelEvaluationResult EvaluateAdvisoryFeatures(CardSimTransactionFeatures features);

    Task<SimulatedCardTransactionResponse> SimulateCardTransactionAsync(
        SimulateCardTransactionCommand command,
        CancellationToken cancellationToken = default);

    Task<SimulatedCardTransactionResponse> ReconcileSimulatedCardTransactionAsync(
        Guid customerUserId,
        string idempotencyKey,
        CancellationToken cancellationToken = default);

    Task<PaymentRiskAssessmentDto> GetAssessmentByOperationIdAsync(
        Guid requesterUserId,
        string requesterRole,
        Guid operationId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PaymentRiskAssessmentDto>> GetCustomerAssessmentsAsync(
        Guid customerUserId,
        CancellationToken cancellationToken = default);

    Task<AssistantMessageResponse> ExplainAssessmentEvidenceAsync(
        Guid customerUserId,
        Guid operationId,
        string? question,
        CancellationToken cancellationToken = default);
}
