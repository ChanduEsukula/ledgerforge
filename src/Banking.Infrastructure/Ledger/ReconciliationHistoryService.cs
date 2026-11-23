using System.Data;
using System.Text.Json;
using Banking.Application.Exceptions;
using Banking.Application.Ledger;
using Banking.Application.Observability;
using Banking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Banking.Infrastructure.Ledger;

internal sealed class ReconciliationHistoryService(BankingDbContext db, ILedgerQueryService ledger,
    OperationContext operation) : IReconciliationHistoryService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public async Task<ReconciliationRun> RunAsync(Guid requestedBy, CancellationToken ct)
    {
        using var activity = operation.StartOperationActivity("reconciliation.run");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        // Serialize history creation before acquiring the comparison snapshot. Financial writers are unaffected.
        await db.Database.ExecuteSqlRawAsync("LOCK TABLE reconciliation_runs IN EXCLUSIVE MODE", ct);
        var previous = await db.ReconciliationRuns.AsNoTracking().OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        var report = await ledger.VerifyReconciliationAsync(ct);
        var keys = report.Discrepancies.Select(x => $"account:{x.AccountId:D}:{x.Reason}")
            .Concat(report.OperationDiscrepancies.Select(x => $"{x.OperationType}:{x.OperationId:D}:{x.Code}")).ToList();
        if (!report.IsTrialBalanceBalanced) keys.Add("ledger:trial_balance");
        if (!report.IsClearingBalancedWithCustomerLiabilities) keys.Add("ledger:clearing_liabilities");
        var unresolved = keys.Distinct().Order(StringComparer.Ordinal).ToArray();
        var resolved = previous is null ? [] : Deserialize(previous).UnresolvedDiscrepancies.Except(unresolved).Order(StringComparer.Ordinal).ToArray();
        var result = new ReconciliationRun(Guid.NewGuid(), requestedBy, operation.CorrelationId, report.CheckedAt, report, unresolved, resolved);
        operation.SetOperation(result.Id);
        db.ReconciliationRuns.Add(new ReconciliationRunRecord
        {
            Id = result.Id,
            CreatedAt = result.CreatedAt,
            IsFullyReconciled = report.IsFullyReconciled,
            UnresolvedCount = unresolved.Length,
            ResolvedCount = resolved.Length,
            ResultJson = JsonSerializer.Serialize(result, Json)
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        OperationMetrics.RecordReconciliationRun(report.IsFullyReconciled, unresolved.Length);
        return result;
    }
    public async Task<ReconciliationRun> GetAsync(Guid id, CancellationToken ct) => Deserialize(
        await db.ReconciliationRuns.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct)
        ?? throw new NotFoundException("Reconciliation run was not found."));

    public async Task<PagedReconciliationRuns> ListAsync(int page, int pageSize, CancellationToken ct)
    {
        PageRequest.Validate(page, pageSize);
        var total = await db.ReconciliationRuns.CountAsync(ct);
        var items = await db.ReconciliationRuns.AsNoTracking().OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new ReconciliationRunSummary(x.Id, x.CreatedAt, x.IsFullyReconciled, x.UnresolvedCount, x.ResolvedCount)).ToArrayAsync(ct);
        return new(page, pageSize, total, items);
    }
    private static ReconciliationRun Deserialize(ReconciliationRunRecord record) => JsonSerializer.Deserialize<ReconciliationRun>(record.ResultJson, Json)!;
}
