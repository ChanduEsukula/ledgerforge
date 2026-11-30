using System.Text.Json;

namespace Banking.Application.Investigations;

public interface ITransferInvestigator
{
    Task<InvestigationReport> InvestigateAsync(Guid transferId, string question, CancellationToken cancellationToken);
    Task<TransferEvidenceBundle> GetEvidenceBundleAsync(Guid transferId, CancellationToken cancellationToken);
}

public interface IInvestigationEvidenceReader
{
    Task EnsureExistsAsync(Guid transferId, CancellationToken cancellationToken);
    Task<JsonElement> ReadAsync(Guid transferId, string tool, CancellationToken cancellationToken);
}

public interface IInvestigationModel
{
    void EnsureAvailable() { }
    IInvestigationSession CreateSession(string question);
}

public interface IInvestigationSession
{
    Task<InvestigationTurn> NextAsync(IReadOnlyList<InvestigationToolOutput> outputs, CancellationToken cancellationToken);
}

public sealed record InvestigationToolCall(string CallId, string Name, string Arguments);
public sealed record InvestigationToolOutput(string CallId, InvestigationEvidence Evidence);
public sealed record InvestigationTurn(IReadOnlyList<InvestigationToolCall> Calls, InvestigationConclusion? Conclusion);
public sealed record InvestigationFinding(string Claim, IReadOnlyList<string> EvidenceIds);
public sealed record InvestigationConclusion(
    string Status, IReadOnlyList<InvestigationFinding> Findings,
    IReadOnlyList<string> Unknowns, IReadOnlyList<string> RecommendedChecks);
public sealed record InvestigationEvidence(string Id, string Tool, DateTimeOffset ObservedAt, JsonElement Facts);
public sealed record InvestigationReport(
    Guid InvestigationId, Guid TransferId, string Status,
    IReadOnlyList<InvestigationFinding> Findings, IReadOnlyList<string> Unknowns,
    IReadOnlyList<string> RecommendedChecks, IReadOnlyList<InvestigationEvidence> Evidence,
    int ModelTurns, int ToolCalls, bool IsReadOnly = true);

public sealed record TransferEvidenceObservation(
    string Tool,
    DateTimeOffset ObservedAt,
    JsonElement Facts);

public sealed record TransferEvidenceBundle(
    Guid TransferId,
    DateTimeOffset GeneratedAt,
    IReadOnlyList<TransferEvidenceObservation> Observations,
    string DeterministicSummary,
    IReadOnlyList<string> RecommendedOperatorChecks,
    IReadOnlyList<string> InvariantsEnforced,
    bool IsReadOnly = true);

public sealed class InvestigationUnavailableException(string code) : Exception(code);
public sealed class InvestigationProtocolException() : Exception("Invalid investigation model response.");

public static class InvestigationTools
{
    public const string Payment = "inspect_payment";
    public const string Delivery = "inspect_delivery";
    public const string Journal = "inspect_journal";
    public const string Idempotency = "inspect_idempotency";
    public const string RiskAssessment = "inspect_risk_assessment";

    public static bool IsAllowed(string name)
        => name is Payment or Delivery or Journal or Idempotency or RiskAssessment;
}
