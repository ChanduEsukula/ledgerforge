using System.Text.Json;
using Banking.Application.Messaging;
using Banking.Application.Observability;
using Banking.Infrastructure.Persistence;

namespace Banking.Infrastructure.Outbox;

internal sealed class OutboxWriter(BankingDbContext dbContext, OperationContext operationContext) : IOutboxWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public void Add<TMessage>(
        TMessage message,
        Guid correlationId,
        IReadOnlyDictionary<string, string>? headers = null)
        where TMessage : notnull
    {
        using var activity = operationContext.StartActivity("outbox.stage");
        var messageId = Guid.NewGuid();
        // Only server-owned, allowlisted identifiers enter persisted transport headers.
        var approvedHeaders = operationContext.CreateHeaders();
        approvedHeaders["X-Correlation-ID"] = correlationId.ToString();
        approvedHeaders["X-Message-ID"] = messageId.ToString();
        dbContext.OutboxMessages.Add(new OutboxMessageRecord
        {
            Id = messageId,
            Type = typeof(TMessage).AssemblyQualifiedName ?? typeof(TMessage).FullName!,
            Payload = JsonSerializer.Serialize(message, JsonOptions),
            Headers = JsonSerializer.Serialize(approvedHeaders, JsonOptions),
            OccurredOn = DateTimeOffset.UtcNow,
            CorrelationId = correlationId
        });
    }
}

