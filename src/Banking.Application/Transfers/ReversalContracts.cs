namespace Banking.Application.Transfers;

public sealed record ReverseTransferCommand(Guid TransferId, string Reason, string IdempotencyKey,
    Guid RequesterUserId, string RequesterRole);

public sealed record TransferReversalResponse(Guid OriginalTransferId, TransferResponse Compensation,
    Guid OriginalJournalEntryId, Guid CompensatingJournalEntryId, string Reason,
    Guid RequestedBy, Guid CorrelationId, DateTimeOffset CreatedAt);

public interface ITransferReversalService
{
    Task<TransferReversalResponse> ReverseAsync(ReverseTransferCommand command, CancellationToken cancellationToken);
    Task<TransferReversalResponse> GetAsync(Guid originalTransferId, CancellationToken cancellationToken);
}
