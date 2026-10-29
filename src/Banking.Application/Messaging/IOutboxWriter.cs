namespace Banking.Application.Messaging;

public interface IOutboxWriter
{
    // The legacy headers argument is retained for source compatibility. Arbitrary
    // caller headers are ignored; the implementation persists server-owned tracing fields.
    void Add<TMessage>(
        TMessage message,
        Guid correlationId,
        IReadOnlyDictionary<string, string>? headers = null)
        where TMessage : notnull;
}

