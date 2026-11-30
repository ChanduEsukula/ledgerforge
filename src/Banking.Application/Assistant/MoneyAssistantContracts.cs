using System.Text.Json;

namespace Banking.Application.Assistant;

public interface ICustomerMoneyAssistant
{
    Task<AssistantMessageResponse> RespondAsync(
        Guid customerUserId,
        string message,
        IReadOnlyList<AssistantConversationMessage>? history,
        CancellationToken cancellationToken);
}

public interface ICustomerMoneyEvidenceReader
{
    Task<CustomerToolObservation> ExecuteToolAsync(
        Guid customerUserId,
        string evidenceId,
        string toolName,
        JsonElement arguments,
        CancellationToken cancellationToken);
}

public interface IMoneyAssistantModel
{
    void EnsureAvailable() { }

    IMoneyAssistantSession CreateSession(
        string message,
        IReadOnlyList<AssistantConversationMessage> history);
}

public interface IMoneyAssistantSession
{
    Task<MoneyAssistantTurn> NextAsync(
        IReadOnlyList<MoneyAssistantToolOutput> outputs,
        CancellationToken cancellationToken);
}

public sealed record AssistantConversationMessage(string Role, string Content);

public sealed record MoneyAssistantToolCall(string CallId, string Name, string Arguments);

public sealed record MoneyAssistantToolOutput(
    string CallId,
    string EvidenceId,
    string Tool,
    DateTimeOffset ObservedAt,
    JsonElement Facts);

public sealed record MoneyAssistantTurn(
    IReadOnlyList<MoneyAssistantToolCall> Calls,
    MoneyAssistantConclusion? Conclusion);

public sealed record AssistantFinding(string Claim, IReadOnlyList<string> EvidenceIds);

public sealed record MoneyAssistantConclusion(
    string Status,
    string Reply,
    IReadOnlyList<AssistantFinding> Findings,
    IReadOnlyList<string> AssumptionsAndUncertainties);

public sealed record AssistantEvidenceCard(
    string EvidenceId,
    string Tool,
    string Kind,
    string Title,
    string Summary,
    string? TransactionRef,
    string? AccountRef,
    decimal? Amount,
    DateTimeOffset? OccurredOn,
    DateTimeOffset ObservedAt);

public sealed record CustomerToolObservation(
    string EvidenceId,
    string Tool,
    DateTimeOffset ObservedAt,
    JsonElement Facts,
    IReadOnlyList<AssistantEvidenceCard> Cards);

public sealed record AssistantMessageResponse(
    Guid ResponseId,
    string Status,
    string Reply,
    IReadOnlyList<AssistantFinding> Findings,
    IReadOnlyList<string> AssumptionsAndUncertainties,
    IReadOnlyList<AssistantEvidenceCard> EvidenceCards,
    int ModelTurns,
    int ToolCalls,
    bool IsReadOnly = true);

public sealed class MoneyAssistantUnavailableException(string code) : Exception(code);

public sealed class MoneyAssistantProtocolException() : Exception("Invalid money assistant model response.");

public static class MoneyAssistantTools
{
    public const string GetMyAccounts = "get_my_accounts";
    public const string GetMyTransactions = "get_my_transactions";
    public const string ExplainMyTransaction = "explain_my_transaction";
    public const string GetMySpendingSummary = "get_my_spending_summary";

    public static bool IsAllowed(string name)
        => name is GetMyAccounts or GetMyTransactions or ExplainMyTransaction or GetMySpendingSummary;
}
