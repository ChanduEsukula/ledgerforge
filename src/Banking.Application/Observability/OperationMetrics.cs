using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Banking.Application.Observability;

/// <summary>
/// Production-style application metrics for LedgerForge financial operations,
/// idempotency protection, transactional outbox lag/retries, durable inbox deduplication,
/// and reconciliation discrepancy monitoring.
/// Never records account IDs, user IDs, idempotency keys, or high-cardinality PII in metric tags.
/// </summary>
public static class OperationMetrics
{
    public const string MeterName = "LedgerForge.Operations";

    public static readonly Meter Meter = new(MeterName, "1.0.0");

    private static readonly Counter<long> FinancialOperationsTotal =
        Meter.CreateCounter<long>(
            "ledgerforge.financial.operations.total",
            unit: "{operation}",
            description: "Total financial write operations processed by type and outcome.");

    private static readonly Histogram<double> FinancialOperationDurationMs =
        Meter.CreateHistogram<double>(
            "ledgerforge.financial.operation.duration.ms",
            unit: "ms",
            description: "Execution duration of financial operations in milliseconds.");

    private static readonly Counter<long> IdempotencyEventsTotal =
        Meter.CreateCounter<long>(
            "ledgerforge.idempotency.events.total",
            unit: "{event}",
            description: "Total idempotency replays and payload hash conflicts.");

    private static readonly Counter<long> OutboxMessagesTotal =
        Meter.CreateCounter<long>(
            "ledgerforge.outbox.messages.total",
            unit: "{message}",
            description: "Total transactional outbox message publication outcomes.");

    private static readonly Histogram<double> OutboxDeliveryLagMs =
        Meter.CreateHistogram<double>(
            "ledgerforge.outbox.delivery.lag.ms",
            unit: "ms",
            description: "Elapsed time from outbox message creation in PostgreSQL to broker publication.");

    private static readonly Counter<long> InboxMessagesTotal =
        Meter.CreateCounter<long>(
            "ledgerforge.inbox.messages.total",
            unit: "{message}",
            description: "Total consumer inbox message processing and deduplication outcomes.");

    private static readonly Counter<long> ReconciliationRunsTotal =
        Meter.CreateCounter<long>(
            "ledgerforge.reconciliation.runs.total",
            unit: "{run}",
            description: "Total reconciliation verification runs by status.");

    private static readonly Histogram<long> ReconciliationDiscrepanciesCount =
        Meter.CreateHistogram<long>(
            "ledgerforge.reconciliation.discrepancies.count",
            unit: "{discrepancy}",
            description: "Number of unresolved financial discrepancies detected during a reconciliation run.");

    public static void RecordFinancialOperation(string operationType, string outcome, double durationMs)
    {
        var tags = new TagList
        {
            { "operation.type", operationType },
            { "outcome", outcome }
        };
        FinancialOperationsTotal.Add(1, tags);
        FinancialOperationDurationMs.Record(Math.Max(0, durationMs), tags);
    }

    public static void RecordIdempotencyReplay(string operationType)
    {
        IdempotencyEventsTotal.Add(
            1,
            new TagList
            {
                { "operation.type", operationType },
                { "outcome", "replay" }
            });
    }

    public static void RecordIdempotencyConflict(string operationType)
    {
        IdempotencyEventsTotal.Add(
            1,
            new TagList
            {
                { "operation.type", operationType },
                { "outcome", "conflict" }
            });
    }

    public static void RecordOutboxPublished(int attempt, double lagMs)
    {
        OutboxMessagesTotal.Add(
            1,
            new TagList
            {
                { "outcome", "published" },
                { "retried", attempt > 1 ? "true" : "false" }
            });
        OutboxDeliveryLagMs.Record(Math.Max(0, lagMs));
    }

    public static void RecordOutboxFailure(int attempt)
    {
        OutboxMessagesTotal.Add(
            1,
            new TagList
            {
                { "outcome", "failed_attempt" },
                { "retried", attempt > 1 ? "true" : "false" }
            });
    }

    public static void RecordOutboxReplay()
    {
        OutboxMessagesTotal.Add(
            1,
            new TagList
            {
                { "outcome", "dead_letter_replayed" }
            });
    }

    public static void RecordInboxOutcome(string consumer, string outcome)
    {
        InboxMessagesTotal.Add(
            1,
            new TagList
            {
                { "consumer", consumer },
                { "outcome", outcome }
            });
    }

    public static void RecordReconciliationRun(bool isFullyReconciled, int unresolvedDiscrepancies)
    {
        var status = isFullyReconciled ? "reconciled" : "discrepancy_detected";
        ReconciliationRunsTotal.Add(
            1,
            new TagList
            {
                { "status", status }
            });
        ReconciliationDiscrepanciesCount.Record(
            Math.Max(0, unresolvedDiscrepancies),
            new TagList
            {
                { "status", status }
            });
    }
}
