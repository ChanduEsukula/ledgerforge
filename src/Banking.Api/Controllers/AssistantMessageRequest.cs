using Banking.Application.Assistant;

namespace Banking.Api.Controllers;

public sealed record AssistantMessageRequest(
    string Message,
    IReadOnlyList<AssistantConversationMessage>? History = null);
