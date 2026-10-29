using Banking.Domain.ValueObjects;

namespace Banking.Application.Abstractions.Persistence;

public sealed record EventMetadata(
    Guid CorrelationId,
    Guid? CausationId,
    UserId? UserId,
    Guid? OperationId = null,
    Guid? RequestId = null,
    string? TraceId = null,
    string? SpanId = null,
    string? TraceParent = null);

