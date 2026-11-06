using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Banking.Application.Abstractions.Clock;
using Banking.Application.Planning;

namespace Banking.Application.Assistant;

/// <summary>
/// Customer-facing Money Assistant orchestrator for Milestone 1 ("Understand My Money")
/// and Milestone 2A ("Customer Categories and Monthly Budgets").
/// Enforces customer-scoped read-only tool selection, bounded tool parameters (including
/// normalized UTC date windows &lt;= 90 days), citation verification against observed
/// evidence IDs, and strict turn/call budgets.
/// </summary>
public sealed partial class CustomerMoneyAssistant(
    ICustomerMoneyEvidenceReader reader,
    IMoneyAssistantModel model,
    IClock? clock = null) : ICustomerMoneyAssistant
{
    private const int MaxTurns = 6;
    private const int MaxCalls = 8;
    private const int MaxHistoryMessages = 6;
    private const int MaxHistoryMessageLength = 600;
    private const int MaxMessageLength = 1000;
    public const int DefaultTransactionWindowDays = 30;
    public const int MaxTransactionWindowDays = 90;

    [GeneratedRegex("^acct_[1-9][0-9]{0,2}$", RegexOptions.CultureInvariant)]
    private static partial Regex AccountRefPattern();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}(?:[T ]\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|[+-]00:00))?$", RegexOptions.CultureInvariant)]
    private static partial Regex ExplicitUtcTimestampPattern();

    private DateTimeOffset UtcNow => clock?.UtcNow ?? DateTimeOffset.UtcNow;

    public async Task<AssistantMessageResponse> RespondAsync(
        Guid customerUserId,
        string message,
        IReadOnlyList<AssistantConversationMessage>? history,
        CancellationToken cancellationToken)
    {
        if (customerUserId == Guid.Empty)
        {
            throw new ArgumentException("Authenticated customer ID is required.", nameof(customerUserId));
        }

        if (string.IsNullOrWhiteSpace(message) || message.Length > MaxMessageLength)
        {
            throw new ArgumentException("Supply a message of 1–1000 characters.", nameof(message));
        }

        var normalizedHistory = ValidateAndNormalizeHistory(history);

        model.EnsureAvailable();

        var responseId = Guid.NewGuid();
        var nowUtc = UtcNow;
        var observations = new List<CustomerToolObservation>();
        var evidenceBySignature = new Dictionary<string, CustomerToolObservation>(StringComparer.Ordinal);
        var callIds = new HashSet<string>(StringComparer.Ordinal);
        var turns = 0;
        var calls = 0;

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));

        AssistantMessageResponse Inconclusive(string reason) => new(
            responseId,
            "inconclusive",
            "I could not verify a complete answer from your account records right now. Please review the evidence below or try a more specific question.",
            [],
            [reason],
            observations.SelectMany(o => o.Cards).ToArray(),
            turns,
            calls);

        try
        {
            var session = model.CreateSession(message.Trim(), normalizedHistory);
            IReadOnlyList<MoneyAssistantToolOutput> outputs = [];

            while (turns < MaxTurns)
            {
                deadline.Token.ThrowIfCancellationRequested();
                turns++;

                var turn = await session.NextAsync(outputs, deadline.Token);
                if (turn.Calls.Count == 0)
                {
                    var conclusion = turn.Conclusion;
                    if (!ValidConclusion(conclusion, observations))
                    {
                        return Inconclusive("The assistant did not provide a valid evidence-backed response.");
                    }

                    EnforceIncompleteCoverageDisclosure(
                        conclusion!,
                        observations,
                        out var finalReply,
                        out var finalUncertainties);

                    return new AssistantMessageResponse(
                        responseId,
                        conclusion!.Status,
                        finalReply,
                        conclusion.Findings,
                        finalUncertainties,
                        observations.SelectMany(o => o.Cards).ToArray(),
                        turns,
                        calls);
                }

                if (turn.Conclusion is not null
                    || turn.Calls.Count > MaxCalls - calls
                    || turn.Calls.Select(c => c.CallId).Distinct(StringComparer.Ordinal).Count() != turn.Calls.Count
                    || turn.Calls.Any(c => callIds.Contains(c.CallId)))
                {
                    return Inconclusive("The assistant requested an invalid tool sequence or exceeded its tool budget.");
                }

                var parsedCalls = new List<(MoneyAssistantToolCall Call, JsonElement Args, string Signature)>(turn.Calls.Count);
                foreach (var call in turn.Calls)
                {
                    if (!TryValidateToolCall(call, nowUtc, out var args, out var signature))
                    {
                        return Inconclusive("The assistant requested an unauthorized tool or out-of-bounds parameters.");
                    }

                    parsedCalls.Add((call, args, signature));
                }

                var nextOutputs = new List<MoneyAssistantToolOutput>(parsedCalls.Count);
                foreach (var (call, args, signature) in parsedCalls)
                {
                    deadline.Token.ThrowIfCancellationRequested();
                    callIds.Add(call.CallId);
                    calls++;

                    if (!evidenceBySignature.TryGetValue(signature, out var observation))
                    {
                        var evidenceId = $"E{observations.Count + 1}";
                        observation = await reader.ExecuteToolAsync(
                            customerUserId,
                            evidenceId,
                            call.Name,
                            args,
                            deadline.Token);
                        observations.Add(observation);
                        evidenceBySignature.Add(signature, observation);
                    }

                    nextOutputs.Add(new MoneyAssistantToolOutput(
                        call.CallId,
                        observation.EvidenceId,
                        observation.Tool,
                        observation.ObservedAt,
                        observation.Facts));
                }

                outputs = nextOutputs;
            }

            return Inconclusive("The assistant reached its maximum reasoning turn limit.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Inconclusive("The assistant timed out while gathering account evidence.");
        }
        catch (MoneyAssistantProtocolException)
        {
            return Inconclusive("The assistant returned an unsupported or malformed response.");
        }
    }

    private static IReadOnlyList<AssistantConversationMessage> ValidateAndNormalizeHistory(
        IReadOnlyList<AssistantConversationMessage>? history)
    {
        if (history is null || history.Count == 0)
        {
            return [];
        }

        if (history.Count > MaxHistoryMessages)
        {
            throw new ArgumentException($"Conversation history cannot exceed {MaxHistoryMessages} messages.", nameof(history));
        }

        var normalized = new List<AssistantConversationMessage>(history.Count);
        foreach (var item in history)
        {
            if (item is null
                || item.Role is not ("user" or "assistant")
                || string.IsNullOrWhiteSpace(item.Content)
                || item.Content.Length > MaxHistoryMessageLength)
            {
                throw new ArgumentException(
                    "Each history message must have role 'user' or 'assistant' and 1–600 characters.",
                    nameof(history));
            }

            normalized.Add(new AssistantConversationMessage(item.Role, item.Content.Trim()));
        }

        return normalized;
    }

    private static bool TryValidateToolCall(
        MoneyAssistantToolCall call,
        DateTimeOffset nowUtc,
        out JsonElement normalizedArguments,
        out string canonicalSignature)
    {
        normalizedArguments = default;
        canonicalSignature = string.Empty;

        if (!MoneyAssistantTools.IsAllowed(call.Name)
            || string.IsNullOrWhiteSpace(call.CallId)
            || call.CallId.Length > 200
            || string.IsNullOrWhiteSpace(call.Arguments)
            || call.Arguments.Length > 512)
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(call.Arguments);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            switch (call.Name)
            {
                case MoneyAssistantTools.GetMyAccounts:
                    if (root.EnumerateObject().Any())
                    {
                        return false;
                    }

                    normalizedArguments = root.Clone();
                    canonicalSignature = MoneyAssistantTools.GetMyAccounts;
                    return true;

                case MoneyAssistantTools.GetMyTransactions:
                    if (!ValidateAndNormalizeGetMyTransactionsArgs(root, nowUtc, out normalizedArguments, out var txSig))
                    {
                        return false;
                    }

                    canonicalSignature = $"{MoneyAssistantTools.GetMyTransactions}:{txSig}";
                    return true;

                case MoneyAssistantTools.ExplainMyTransaction:
                    if (!ValidateExplainMyTransactionArgs(root, out var opId))
                    {
                        return false;
                    }

                    normalizedArguments = root.Clone();
                    canonicalSignature = $"{MoneyAssistantTools.ExplainMyTransaction}:{opId:D}";
                    return true;

                case MoneyAssistantTools.GetMySpendingSummary:
                    if (!ValidateGetMySpendingSummaryArgs(root, nowUtc, out normalizedArguments, out var monthSig))
                    {
                        return false;
                    }

                    canonicalSignature = $"{MoneyAssistantTools.GetMySpendingSummary}:{monthSig}";
                    return true;

                default:
                    return false;
            }
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool ValidateAndNormalizeGetMyTransactionsArgs(
        JsonElement root,
        DateTimeOffset nowUtc,
        out JsonElement normalizedArgs,
        out string signature)
    {
        normalizedArgs = default;
        signature = string.Empty;
        var accountScope = "all";
        DateTimeOffset? parsedFromUtc = null;
        DateTimeOffset? parsedToUtc = null;
        var page = 1;
        var pageSize = 10;

        foreach (var prop in root.EnumerateObject())
        {
            switch (prop.Name)
            {
                case "accountRef":
                    if (prop.Value.ValueKind == JsonValueKind.Null)
                    {
                        break;
                    }

                    if (prop.Value.ValueKind != JsonValueKind.String)
                    {
                        return false;
                    }

                    var rawScope = prop.Value.GetString()!;
                    if (rawScope != "all" && !AccountRefPattern().IsMatch(rawScope))
                    {
                        return false;
                    }

                    accountScope = rawScope;
                    break;

                case "fromUtc":
                    if (prop.Value.ValueKind == JsonValueKind.Null)
                    {
                        break;
                    }

                    if (!TryParseExplicitUtc(prop.Value, out var fromVal))
                    {
                        return false;
                    }

                    parsedFromUtc = fromVal;
                    break;

                case "toUtc":
                    if (prop.Value.ValueKind == JsonValueKind.Null)
                    {
                        break;
                    }

                    if (!TryParseExplicitUtc(prop.Value, out var toVal))
                    {
                        return false;
                    }

                    parsedToUtc = toVal;
                    break;

                case "page":
                    if (prop.Value.ValueKind == JsonValueKind.Null)
                    {
                        break;
                    }

                    if (prop.Value.ValueKind != JsonValueKind.Number
                        || !prop.Value.TryGetInt32(out page)
                        || page is < 1 or > 20)
                    {
                        return false;
                    }

                    break;

                case "pageSize":
                    if (prop.Value.ValueKind == JsonValueKind.Null)
                    {
                        break;
                    }

                    if (prop.Value.ValueKind != JsonValueKind.Number
                        || !prop.Value.TryGetInt32(out pageSize)
                        || pageSize is < 1 or > 25)
                    {
                        return false;
                    }

                    break;

                default:
                    return false;
            }
        }

        // Reject incomplete half-open date ranges: either omit both (normalized to 30-day default)
        // or supply both explicit UTC boundaries within the 90-day maximum.
        if (parsedFromUtc.HasValue != parsedToUtc.HasValue)
        {
            return false;
        }

        var effectiveToUtc = parsedToUtc ?? nowUtc;
        var effectiveFromUtc = parsedFromUtc ?? effectiveToUtc.AddDays(-DefaultTransactionWindowDays);

        if (effectiveFromUtc > effectiveToUtc
            || (effectiveToUtc - effectiveFromUtc).TotalDays > MaxTransactionWindowDays)
        {
            return false;
        }

        normalizedArgs = JsonSerializer.SerializeToElement(new
        {
            accountRef = accountScope,
            fromUtc = effectiveFromUtc.ToString("O", CultureInfo.InvariantCulture),
            toUtc = effectiveToUtc.ToString("O", CultureInfo.InvariantCulture),
            page,
            pageSize
        });

        signature = $"{accountScope}|{effectiveFromUtc.ToUnixTimeSeconds()}|{effectiveToUtc.ToUnixTimeSeconds()}|{page}|{pageSize}";
        return true;
    }

    private static bool TryParseExplicitUtc(JsonElement element, out DateTimeOffset utcTimestamp)
    {
        utcTimestamp = default;
        if (element.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        var raw = element.GetString();
        if (string.IsNullOrWhiteSpace(raw) || !ExplicitUtcTimestampPattern().IsMatch(raw))
        {
            return false;
        }

        return DateTimeOffset.TryParse(
            raw,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out utcTimestamp);
    }

    private static bool ValidateExplainMyTransactionArgs(JsonElement root, out Guid operationId)
    {
        operationId = Guid.Empty;
        var hasTransactionRef = false;

        foreach (var prop in root.EnumerateObject())
        {
            if (prop.Name != "transactionRef"
                || prop.Value.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            var raw = prop.Value.GetString();
            if (raw is not { Length: 36 }
                || !Guid.TryParseExact(raw, "D", out operationId)
                || operationId == Guid.Empty)
            {
                return false;
            }

            hasTransactionRef = true;
        }

        return hasTransactionRef;
    }

    private static bool ValidateGetMySpendingSummaryArgs(
        JsonElement root,
        DateTimeOffset nowUtc,
        out JsonElement normalizedArgs,
        out string normalizedMonth)
    {
        normalizedArgs = default;
        normalizedMonth = nowUtc.UtcDateTime.ToString("yyyy-MM", CultureInfo.InvariantCulture);

        foreach (var prop in root.EnumerateObject())
        {
            if (prop.Name != "month")
            {
                return false;
            }

            if (prop.Value.ValueKind == JsonValueKind.Null)
            {
                continue;
            }

            if (prop.Value.ValueKind != JsonValueKind.String
                || !SpendingCategories.TryParseYearMonth(prop.Value.GetString(), out normalizedMonth, out _, out _))
            {
                return false;
            }
        }

        normalizedArgs = JsonSerializer.SerializeToElement(new { month = normalizedMonth });
        return true;
    }

    private static bool ValidConclusion(
        MoneyAssistantConclusion? conclusion,
        IReadOnlyList<CustomerToolObservation> observations)
    {
        if (conclusion is null
            || conclusion.Status is not ("completed" or "needs_clarification" or "inconclusive")
            || string.IsNullOrWhiteSpace(conclusion.Reply)
            || conclusion.Reply.Length > 2000
            || conclusion.Findings is null
            || conclusion.AssumptionsAndUncertainties is null
            || conclusion.Findings.Count > 10
            || conclusion.AssumptionsAndUncertainties.Count > 10
            || conclusion.AssumptionsAndUncertainties.Any(u => string.IsNullOrWhiteSpace(u) || u.Length > 1000))
        {
            return false;
        }

        var observedIds = observations.Select(o => o.EvidenceId).ToHashSet(StringComparer.Ordinal);

        if (conclusion.Status == "needs_clarification")
        {
            return conclusion.Findings.All(f =>
                f is not null
                && !string.IsNullOrWhiteSpace(f.Claim)
                && f.Claim.Length <= 1000
                && f.EvidenceIds is { Count: > 0 and <= 4 }
                && f.EvidenceIds.All(observedIds.Contains));
        }

        if (observations.Count == 0 || conclusion.Findings.Count == 0)
        {
            return false;
        }

        var citationsValid = conclusion.Findings.All(f =>
            f is not null
            && !string.IsNullOrWhiteSpace(f.Claim)
            && f.Claim.Length <= 1000
            && f.EvidenceIds is { Count: > 0 and <= 4 }
            && f.EvidenceIds.All(observedIds.Contains));

        if (!citationsValid)
        {
            return false;
        }

        if (HasIncompleteSpendingCoverage(observations, out _))
        {
            // Never permit an unconditional "within budget" claim when monthly coverage is incomplete.
            if (HasUnqualifiedWithinBudgetClaim(conclusion.Reply)
                || conclusion.Findings.Any(f => HasUnqualifiedWithinBudgetClaim(f.Claim)))
            {
                return false;
            }
        }

        return true;
    }

    private static void EnforceIncompleteCoverageDisclosure(
        MoneyAssistantConclusion conclusion,
        IReadOnlyList<CustomerToolObservation> observations,
        out string finalReply,
        out IReadOnlyList<string> finalUncertainties)
    {
        finalReply = conclusion.Reply.Trim();
        var uncertainties = conclusion.AssumptionsAndUncertainties.ToList();

        if (conclusion.Status == "completed"
            && HasIncompleteSpendingCoverage(observations, out var warning)
            && !string.IsNullOrWhiteSpace(warning))
        {
            if (!finalReply.Contains("incomplete", StringComparison.OrdinalIgnoreCase)
                && !finalReply.Contains("evaluated", StringComparison.OrdinalIgnoreCase))
            {
                var combined = $"{finalReply} {warning}";
                if (combined.Length <= 2000)
                {
                    finalReply = combined;
                }
            }

            if (!uncertainties.Any(u =>
                    u.Contains("incomplete", StringComparison.OrdinalIgnoreCase)
                    || u.Contains("evaluated", StringComparison.OrdinalIgnoreCase)))
            {
                uncertainties.Add(warning);
            }
        }

        finalUncertainties = uncertainties;
    }

    private static bool HasIncompleteSpendingCoverage(
        IReadOnlyList<CustomerToolObservation> observations,
        out string? warning)
    {
        warning = null;
        foreach (var obs in observations)
        {
            if (obs.Tool != MoneyAssistantTools.GetMySpendingSummary)
            {
                continue;
            }

            var isIncomplete =
                (obs.Facts.TryGetProperty("coverage", out var coverage)
                 && coverage.TryGetProperty("isCompleteMonthCoverage", out var isCompleteProp)
                 && isCompleteProp.ValueKind == JsonValueKind.False)
                || (obs.Facts.TryGetProperty("isCompleteMonthCoverage", out var rootCompleteProp)
                    && rootCompleteProp.ValueKind == JsonValueKind.False);

            if (isIncomplete)
            {
                warning = obs.Facts.TryGetProperty("incompleteCoverageWarning", out var warnProp)
                    && warnProp.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(warnProp.GetString())
                        ? warnProp.GetString()
                        : "Incomplete month coverage: spending amounts are partial and remaining budget amounts are provisional because not all statement entries in the month were evaluated.";
                return true;
            }
        }

        return false;
    }

    private static bool HasUnqualifiedWithinBudgetClaim(string text)
    {
        if (!text.Contains("within budget", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return !MentionsIncompleteOrProvisionalCoverage(text);
    }

    private static bool MentionsIncompleteOrProvisionalCoverage(string text)
        => text.Contains("incomplete", StringComparison.OrdinalIgnoreCase)
           || text.Contains("partial", StringComparison.OrdinalIgnoreCase)
           || text.Contains("provisional", StringComparison.OrdinalIgnoreCase);
}
