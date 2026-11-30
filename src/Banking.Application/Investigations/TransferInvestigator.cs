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

    public async Task<TransferEvidenceBundle> GetEvidenceBundleAsync(
        Guid transferId, CancellationToken cancellationToken)
    {
        if (transferId == Guid.Empty)
            throw new ArgumentException("Supply a valid transfer ID.", nameof(transferId));

        await reader.EnsureExistsAsync(transferId, cancellationToken);

        var generatedAt = DateTimeOffset.UtcNow;
        var observations = new List<TransferEvidenceObservation>();

        string[] tools =
        [
            InvestigationTools.Payment,
            InvestigationTools.Delivery,
            InvestigationTools.Journal,
            InvestigationTools.Idempotency,
            InvestigationTools.RiskAssessment
        ];

        foreach (var tool in tools)
        {
            var facts = await reader.ReadAsync(transferId, tool, cancellationToken);
            observations.Add(new TransferEvidenceObservation(tool, DateTimeOffset.UtcNow, facts));
        }

        var (summary, checks, invariants) = SynthesizeDeterministicEvidence(transferId, observations);

        return new TransferEvidenceBundle(
            transferId,
            generatedAt,
            observations,
            summary,
            checks,
            invariants,
            IsReadOnly: true);
    }

    private static (string Summary, IReadOnlyList<string> Checks, IReadOnlyList<string> Invariants)
        SynthesizeDeterministicEvidence(Guid transferId, IReadOnlyList<TransferEvidenceObservation> observations)
    {
        var factsByTool = observations.ToDictionary(o => o.Tool, o => o.Facts, StringComparer.Ordinal);

        var summaryParts = new List<string>();
        var checks = new HashSet<string>(StringComparer.Ordinal);
        var invariants = new List<string>
        {
            "At-most-once financial settlement: duplicate requests with the same Idempotency-Key replay the saved outcome without re-posting.",
            "Double-entry balance invariant: debits must equal credits in USD minor units.",
            "Durable audit deduplication: background consumer records at most one transfer audit receipt via transactional inbox.",
            "Model independence: financial and delivery facts are verified from authoritative database records with zero LLM dependency.",
            "Authorization boundary: Admin privilege is required to inspect operator evidence; customer/demo tokens are denied."
        };

        // 1. Payment facts
        string paymentStatus = "Unknown";
        decimal amount = 0m;
        if (factsByTool.TryGetValue(InvestigationTools.Payment, out var paymentFacts))
        {
            if (paymentFacts.TryGetProperty("status", out var s) && s.ValueKind == JsonValueKind.String)
                paymentStatus = s.GetString() ?? "Unknown";
            if (paymentFacts.TryGetProperty("amount", out var a) && a.ValueKind == JsonValueKind.Number)
                amount = a.GetDecimal();

            summaryParts.Add($"Transfer {transferId:D} is recorded {paymentStatus} for {amount:0.00} USD in the committed projection.");
        }

        // 2. Journal facts
        if (factsByTool.TryGetValue(InvestigationTools.Journal, out var journalFacts))
        {
            bool? balanced = null;
            if (journalFacts.TryGetProperty("balanced", out var b) && b.ValueKind is JsonValueKind.True or JsonValueKind.False)
                balanced = b.GetBoolean();

            bool? amountMatches = null;
            if (journalFacts.TryGetProperty("amountMatchesTransfer", out var am) && am.ValueKind is JsonValueKind.True or JsonValueKind.False)
                amountMatches = am.GetBoolean();

            int entryCount = 0;
            if (journalFacts.TryGetProperty("entryIds", out var entries) && entries.ValueKind == JsonValueKind.Array)
                entryCount = entries.GetArrayLength();

            if (balanced == true && amountMatches == true)
            {
                summaryParts.Add($"The operation-local journal check reports equal USD debit and credit totals ({amount:0.00} USD) and matching transfer amount.");
            }
            else if (entryCount > 0)
            {
                summaryParts.Add($"Journal entries recorded ({entryCount}), but operation-local balance verification was not completed.");
                checks.Add("manual_review");
            }
            else
            {
                summaryParts.Add("No journal entries were observed for this operation.");
                checks.Add("manual_review");
            }
        }

        // 3. Delivery facts
        if (factsByTool.TryGetValue(InvestigationTools.Delivery, out var deliveryFacts))
        {
            bool hasReceipt = deliveryFacts.TryGetProperty("receipt", out var r) && r.ValueKind == JsonValueKind.Object;
            string? outboxStatus = null;
            if (deliveryFacts.TryGetProperty("outbox", out var ob) && ob.ValueKind == JsonValueKind.Array && ob.GetArrayLength() > 0)
            {
                var firstOutbox = ob[0];
                if (firstOutbox.TryGetProperty("status", out var os) && os.ValueKind == JsonValueKind.String)
                    outboxStatus = os.GetString();
            }

            if (hasReceipt)
            {
                string? verifiedAt = null;
                if (r.TryGetProperty("verifiedAt", out var va) && va.ValueKind == JsonValueKind.String)
                    verifiedAt = va.GetString();

                summaryParts.Add($"One durable audit receipt was observed (verified {verifiedAt ?? "completed"}).");
            }
            else if (outboxStatus is "Pending" or "Processing")
            {
                var stateDesc = outboxStatus == "Pending"
                    ? "Pending (delivery work queued/recoverable)"
                    : "Processing (in-flight worker claim active/recoverable on lease timeout)";
                summaryParts.Add($"No audit receipt was observed. Outbox state is {stateDesc}. Inspect worker connectivity; this evidence does not show current broker state.");
                checks.Add("inspect_worker");
                checks.Add("inspect_broker");
            }
            else if (outboxStatus == "Processed")
            {
                summaryParts.Add("No audit receipt was observed. Outbox state is Processed (published to broker, awaiting consumer processing). Inspect worker connectivity; this evidence does not show current broker state.");
                checks.Add("inspect_worker");
                checks.Add("inspect_broker");
            }
            else
            {
                summaryParts.Add("No audit receipt was observed. Outbox delivery state is inactive or empty.");
                checks.Add("inspect_worker");
            }
        }

        // 4. Idempotency facts
        if (factsByTool.TryGetValue(InvestigationTools.Idempotency, out var idemFacts))
        {
            int recordsCount = 0;
            if (idemFacts.TryGetProperty("records", out var recs) && recs.ValueKind == JsonValueKind.Array)
                recordsCount = recs.GetArrayLength();

            summaryParts.Add($"Linked idempotency records observed: {recordsCount}. Reconcile or retry only using the retained original request identity (Idempotency-Key); never match by payload similarity.");
        }

        // 5. Risk assessment facts
        if (factsByTool.TryGetValue(InvestigationTools.RiskAssessment, out var riskFacts))
        {
            bool riskFound = riskFacts.TryGetProperty("found", out var rf) && rf.ValueKind == JsonValueKind.True;
            string? riskStatus = null;
            if (riskFacts.TryGetProperty("status", out var rs) && rs.ValueKind == JsonValueKind.String)
                riskStatus = rs.GetString();

            if (riskFound && riskStatus == "evaluated")
            {
                string modelVersion = riskFacts.TryGetProperty("modelVersion", out var mv) ? mv.GetString() ?? "Unknown" : "Unknown";
                string riskCategory = riskFacts.TryGetProperty("riskCategory", out var rc) ? rc.GetString() ?? "Unknown" : "Unknown";
                double score = riskFacts.TryGetProperty("riskScore", out var sc) && sc.ValueKind == JsonValueKind.Number ? sc.GetDouble() : 0.0;
                summaryParts.Add($"Advisory CardSim risk assessment evaluated by model {modelVersion} ({riskCategory} risk, calibrated score {score:0.0000}). Advisory only; never alters ledger postings.");
            }
            else
            {
                summaryParts.Add("Advisory risk assessment is unavailable (fail-open); financial settlement is independent of risk scoring.");
            }
        }

        if (checks.Count == 0)
        {
            checks.Add("none");
        }

        var summary = string.Join(" ", summaryParts);
        return (summary, checks.ToArray(), invariants);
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
