namespace Banking.Infrastructure.Risk;

public sealed class PaymentRiskAssessmentRecord
{
    public Guid Id { get; set; }
    public Guid OperationId { get; set; }
    public Guid OwnerUserId { get; set; }
    public Guid SourceAccountId { get; set; }
    public Guid DestinationAccountId { get; set; }
    public decimal Amount { get; set; }
    public string Description { get; set; } = string.Empty;
    public string Status { get; set; } = "evaluated";
    public string ModelName { get; set; } = string.Empty;
    public string ModelVersion { get; set; } = string.Empty;
    public string FeatureSchemaVersion { get; set; } = string.Empty;
    public double? RiskScore { get; set; }
    public double? RawLogOdds { get; set; }
    public string RiskCategory { get; set; } = string.Empty;
    public string AdvisoryDecision { get; set; } = string.Empty;
    public double ElevatedThreshold { get; set; }
    public double ReviewThreshold { get; set; }
    public string FeaturesJson { get; set; } = "{}";
    public string FeatureContributionsJson { get; set; } = "[]";
    public string ExplanationSummary { get; set; } = string.Empty;
    public string LimitationsJson { get; set; } = "[]";
    public DateTimeOffset EvaluatedAt { get; set; }
}
