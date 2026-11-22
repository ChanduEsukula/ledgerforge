using Banking.Application.Auth;
using Banking.Application.Exceptions;
using Banking.Application.Observability;
using Banking.Application.Transfers;
using Banking.Infrastructure.Outbox;
using Banking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Banking.Infrastructure.Observability;

internal sealed class OperationalReadService(BankingDbContext db) : IOperationalReadService
{
    public async Task<PageResult<TransferHistoryItem>> TransfersAsync(Guid requesterId, string role, Guid? accountId,
        DateTimeOffset? from, DateTimeOffset? to, int page, int pageSize, CancellationToken ct)
    {
        PageRequest.Validate(page, pageSize);
        if (from > to) throw new ArgumentException("from must be before to.");
        var query = db.TransfersReadModel.AsNoTracking().Where(x => role == UserRoles.Admin || x.OwnerUserId == requesterId);
        if (accountId.HasValue) query = query.Where(x => x.SourceAccountId == accountId || x.DestinationAccountId == accountId);
        if (from.HasValue) query = query.Where(x => x.OccurredOn >= from);
        if (to.HasValue) query = query.Where(x => x.OccurredOn <= to);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.OccurredOn).ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var ids = rows.Select(x => x.Id).ToArray();
        var links = await db.TransferReversals.AsNoTracking().Where(x => ids.Contains(x.OriginalTransferId) || ids.Contains(x.CompensatingTransferId)).ToListAsync(ct);
        return new(page, pageSize, total, rows.Select(x => new TransferHistoryItem(
            new TransferResponse(x.Id, x.SourceAccountId, x.DestinationAccountId, x.Amount, x.Status, x.Description, x.OccurredOn),
            links.SingleOrDefault(r => r.OriginalTransferId == x.Id)?.CompensatingTransferId,
            links.SingleOrDefault(r => r.CompensatingTransferId == x.Id)?.OriginalTransferId)).ToArray());
    }
    public async Task<PageResult<DeliveryStatus>> OutboxAsync(string? status, Guid? correlationId, int page, int pageSize, CancellationToken ct)
    {
        PageRequest.Validate(page, pageSize);
        if (status is not (null or OutboxStatus.Pending or OutboxStatus.Processing or OutboxStatus.Processed or OutboxStatus.Failed))
            throw new ArgumentException("Unsupported outbox status.");
        var query = db.OutboxMessages.AsNoTracking();
        if (status is not null) query = query.Where(x => x.Status == status);
        if (correlationId.HasValue) query = query.Where(x => x.CorrelationId == correlationId);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.OccurredOn).ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToArrayAsync(ct);
        return new(page, pageSize, total, rows.Select(x => new DeliveryStatus(x.Id, ShortType(x.Type), x.Status, x.RetryCount,
            x.OccurredOn, x.ProcessedOn, x.NextAttemptAt, x.LeaseExpiresAt, x.Error is not null, x.CorrelationId)).ToArray());
    }
    public async Task<PageResult<AccountAuditEvent>> AuditAsync(Guid accountId, Guid requesterId, string role, int page, int pageSize, CancellationToken ct)
    {
        PageRequest.Validate(page, pageSize);
        var account = await db.AccountsReadModel.AsNoTracking().SingleOrDefaultAsync(x => x.Id == accountId, ct)
            ?? throw new NotFoundException("Account was not found.");
        if (role != UserRoles.Admin && account.OwnerUserId != requesterId)
            throw new ForbiddenException("Customers can inspect only their own account audit history.");
        var query = db.EventStore.AsNoTracking().Where(x => x.AggregateId == accountId);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.AggregateVersion).Skip((page - 1) * pageSize).Take(pageSize).ToArrayAsync(ct);
        return new(page, pageSize, total, rows.Select(x => new AccountAuditEvent(x.Id, x.AggregateVersion,
            ShortType(x.EventType), x.OccurredOn, x.CorrelationId)).ToArray());
    }
    private static string ShortType(string value) => value.Split(',')[0].Split('.').Last();
}
