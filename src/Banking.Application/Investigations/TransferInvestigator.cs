using System.Text.Json;

namespace Banking.Application.Investigations;

// This orchestrator has no financial command, SQL execution or message replay capability.
public sealed class TransferInvestigator(
    IInvestigationEvidenceReader reader,
    IInvestigationModel model) : ITransferInvestigator
{
    private const int MaxTurns = 6;
    private const int MaxCalls = 8;

    public async Task<InvestigationReport> InvestigateAsync(
        Guid transferId, string question, CancellationToken cancellationToken)
    {
        if (transferId == Guid.Empty || string.IsNullOrWhiteSpace(question) || question.Length > 1000)
            throw new ArgumentException("Supply a transfer ID and a question of 1–1000 characters.");

        model.EnsureAvailable();

        // Do not send a question to a paid provider for a nonexistent operation.
        await reader.EnsureExistsAsync(transferId, cancellationToken);
        var id = Guid.NewGuid();
        var evidence = new Dictionary<string, InvestigationEvidence>(StringComparer.Ordinal);
        var callIds = new HashSet<string>(StringComparer.Ordinal);
        var calls = 0;
        var turns = 0;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));

        InvestigationReport Inconclusive(string reason) => new(
            id, transferId, "inconclusive", [], [reason], ["manual_review"],
            evidence.Values.ToArray(), turns, calls);

        try
        {
            var session = model.CreateSession(question);
            IReadOnlyList<InvestigationToolOutput> outputs = [];
            while (turns < MaxTurns)
            {
                deadline.Token.ThrowIfCancellationRequested();
                turns++;
                var turn = await session.NextAsync(outputs, deadline.Token);
                if (turn.Calls.Count == 0)
                {
                    var conclusion = turn.Conclusion;
                    if (!ValidConclusion(conclusion, evidence.Values))
                        return Inconclusive("The model did not provide a valid evidence-backed conclusion.");
                    return new InvestigationReport(id, transferId, conclusion!.Status,
                        conclusion.Findings, conclusion.Unknowns, conclusion.RecommendedChecks,
                        evidence.Values.ToArray(), turns, calls);
                }

                // Validate the entire turn before executing any of its calls.
                if (turn.Conclusion is not null || turn.Calls.Count > MaxCalls - calls
                    || turn.Calls.Any(call => !ValidCall(call))
                    || turn.Calls.Select(call => call.CallId).Distinct(StringComparer.Ordinal).Count() != turn.Calls.Count
                    || turn.Calls.Any(call => callIds.Contains(call.CallId)))
                    return Inconclusive("The model requested an invalid tool or exceeded its tool budget.");

                var nextOutputs = new List<InvestigationToolOutput>();
                foreach (var call in turn.Calls)
                {
                    deadline.Token.ThrowIfCancellationRequested();
                    callIds.Add(call.CallId);
                    calls++;
                    // A repeated read reuses the original observation; no hidden extra DB reads.
                    if (!evidence.TryGetValue(call.Name, out var observation))
                    {
                        var facts = await reader.ReadAsync(transferId, call.Name, deadline.Token);
                        observation = new InvestigationEvidence($"E{evidence.Count + 1}", call.Name,
                            DateTimeOffset.UtcNow, facts);
                        evidence.Add(call.Name, observation);
                    }
                    nextOutputs.Add(new InvestigationToolOutput(call.CallId, observation));
                }
                outputs = nextOutputs;
            }
            return Inconclusive("The investigation reached its model-turn limit.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Inconclusive("The investigation timed out; its observations may be incomplete.");
        }
        catch (InvestigationProtocolException)
        {
            return Inconclusive("The model returned an unsupported or malformed response.");
        }
    }

    private static bool ValidCall(InvestigationToolCall call)
    {
        if (!InvestigationTools.IsAllowed(call.Name) || string.IsNullOrWhiteSpace(call.CallId)
            || call.CallId.Length > 200 || call.Arguments.Length > 256)
            return false;
        try
        {
            using var document = JsonDocument.Parse(call.Arguments);
            // No IDs, SQL, URLs or other arguments may expand the server-owned scope.
            return document.RootElement.ValueKind == JsonValueKind.Object
                && !document.RootElement.EnumerateObject().Any();
        }
        catch (JsonException) { return false; }
    }

    private static bool ValidConclusion(
        InvestigationConclusion? result, IEnumerable<InvestigationEvidence> observations)
    {
        var available = observations.ToArray();
        var ids = available.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        if (result is null || result.Status is not ("completed" or "inconclusive")
            || !available.Any(item => item.Tool == InvestigationTools.Payment)
            || result.Findings is not { Count: > 0 and <= 12 }
            || result.Unknowns is null || result.RecommendedChecks is null
            || result.Unknowns.Count > 12 || result.RecommendedChecks.Count > 4)
            return false;
        return result.Findings.All(finding => finding is not null
                && !string.IsNullOrWhiteSpace(finding.Claim) && finding.Claim.Length <= 1500
                && finding.EvidenceIds is { Count: > 0 and <= 4 }
                && finding.EvidenceIds.All(ids.Contains))
            && result.Unknowns.All(value => !string.IsNullOrWhiteSpace(value) && value.Length <= 1500)
            && result.RecommendedChecks.All(value => value is
                "inspect_worker" or "inspect_broker" or "manual_review" or "none");
    }
}
