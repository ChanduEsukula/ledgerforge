using System.Data;
using System.Text.Json;
using Banking.Application.Exceptions;
using Banking.Application.Investigations;
using Banking.Application.Messaging.IntegrationEvents;
using Banking.Application.Risk;
using Banking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Banking.Infrastructure.Investigations;

public sealed class TransferInvestigationEvidenceReader(BankingDbContext db) : IInvestigationEvidenceReader
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task EnsureExistsAsync(Guid transferId, CancellationToken cancellationToken)
    {
        if (!await db.TransfersReadModel.AsNoTracking().AnyAsync(t => t.Id == transferId, cancellationToken))
            throw new NotFoundException("Transfer was not found.");
    }

    public async Task<JsonElement> ReadAsync(Guid transferId, string tool, CancellationToken cancellationToken)
    {
        if (!InvestigationTools.IsAllowed(tool))
            throw new InvestigationProtocolException();

        // Each tool has a consistent snapshot; no transaction is held across model calls.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", cancellationToken);
        await EnsureExistsAsync(transferId, cancellationToken);
        var facts = tool switch
        {
            InvestigationTools.Payment => await PaymentAsync(transferId, cancellationToken),
            InvestigationTools.Delivery => await DeliveryAsync(transferId, cancellationToken),
            InvestigationTools.Journal => await JournalAsync(transferId, cancellationToken),
            InvestigationTools.Idempotency => await IdempotencyAsync(transferId, cancellationToken),
            InvestigationTools.RiskAssessment => await RiskAssessmentAsync(transferId, cancellationToken),
            _ => throw new InvestigationProtocolException()
        };
        await transaction.CommitAsync(cancellationToken);
        return facts;
    }

    private async Task<JsonElement> PaymentAsync(Guid id, CancellationToken ct)
    {
        var transfer = await db.TransfersReadModel.AsNoTracking()
            .Where(t => t.Id == id).Select(t => new { t.Id, t.Status, t.Amount, t.OccurredOn }).SingleAsync(ct);
        // Deliberately exclude descriptions, user identities, tokens and account balances.
        return Serialize(new
        {
            transfer.Id,
            Status = SafeStatus(transfer.Status),
            transfer.Amount,
            transfer.OccurredOn,
            Meaning = "Committed transfer projection; not evidence of external settlement."
        });
    }

    private async Task<JsonElement> DeliveryAsync(Guid id, CancellationToken ct)
    {
        var match = JsonSerializer.Serialize(new { transferId = id }, Json);
        var type = typeof(TransferCompletedIntegrationEvent).FullName!;
        var outbox = await db.OutboxMessages.AsNoTracking()
            .Where(m => m.Type.StartsWith(type) && EF.Functions.JsonContains(m.Payload, match))
            .OrderBy(m => m.OccurredOn).ThenBy(m => m.Id).Take(11)
            .Select(m => new
            {
                m.Id,
                m.Status,
                m.RetryCount,
                m.LeaseExpiresAt,
                m.NextAttemptAt,
                m.ProcessedOn,
                HasError = m.Error != null
            }).ToListAsync(ct);
        var inbox = await db.InboxMessages.AsNoTracking().Where(m => m.OperationId == id)
            .OrderBy(m => m.ReceivedAt).ThenBy(m => m.MessageId).Take(11)
            .Select(m => new
            {
                m.MessageId,
                m.Status,
                m.AttemptCount,
                m.CompletedAt,
                m.LeaseExpiresAt,
                HasError = m.LastErrorCode != null
            }).ToListAsync(ct);
        var receipt = await db.TransferAuditReceipts.AsNoTracking().Where(r => r.TransferId == id)
            .Select(r => new { r.TransferId, r.MessageId, r.JournalEntryId, r.VerifiedAt }).SingleOrDefaultAsync(ct);
        return Serialize(new
        {
            Outbox = outbox.Take(10).Select(m => new
            {
                m.Id,
                Status = SafeStatus(m.Status),
                m.RetryCount,
                m.LeaseExpiresAt,
                m.NextAttemptAt,
                m.ProcessedOn,
                m.HasError
            }),
            Inbox = inbox.Take(10).Select(m => new
            {
                m.MessageId,
                Status = SafeStatus(m.Status),
                m.AttemptCount,
                m.CompletedAt,
                m.LeaseExpiresAt,
                m.HasError
            }),
            Receipt = receipt,
            Truncated = outbox.Count > 10 || inbox.Count > 10,
            Meaning = "Processed means publisher completion, not consumer processing. The receipt is non-financial audit verification. No live broker inspection was performed."
        });
    }

    private async Task<JsonElement> JournalAsync(Guid id, CancellationToken ct)
    {
        var entries = await db.JournalEntries.AsNoTracking()
            .Where(j => j.OperationId == id && j.OperationType == "Transfer")
            .OrderBy(j => j.Id).Take(3).Select(j => new { j.Id, j.Currency }).ToListAsync(ct);
        var entryIds = entries.Select(j => j.Id).ToArray();
        var postings = await db.JournalPostings.AsNoTracking().Where(p => entryIds.Contains(p.JournalEntryId))
            .OrderBy(p => p.Id).Take(33)
            .Select(p => new { p.Direction, p.AmountMinorUnits, p.Currency }).ToListAsync(ct);
        var complete = entries.Count == 1 && postings.Count is > 0 and <= 32;
        var debit = postings.Where(p => p.Direction == "Debit").Sum(p => (decimal)p.AmountMinorUnits);
        var credit = postings.Where(p => p.Direction == "Credit").Sum(p => (decimal)p.AmountMinorUnits);
        var transferAmount = await db.TransfersReadModel.Where(t => t.Id == id).Select(t => t.Amount).SingleAsync(ct);
        bool? balanced = complete ? debit == credit
            && postings.All(p => p.AmountMinorUnits > 0 && p.Currency == "USD" && p.Direction is "Debit" or "Credit")
            && entries[0].Currency == "USD" : null;
        return Serialize(new
        {
            EntryIds = entryIds,
            PostingCount = postings.Count,
            DebitMinorUnits = debit,
            CreditMinorUnits = credit,
            Balanced = balanced,
            AmountMatchesTransfer = complete ? debit == transferAmount * 100 : (bool?)null,
            Truncated = entries.Count > 2 || postings.Count > 32,
            Meaning = "Operation-local journal checks only. This does not prove global reconciliation or event/projection parity. Missing journals may require historical-cutover review."
        });
    }

    private async Task<JsonElement> IdempotencyAsync(Guid id, CancellationToken ct)
    {
        var match = JsonSerializer.Serialize(new { transferId = id }, Json);
        var owner = await db.TransfersReadModel.Where(t => t.Id == id).Select(t => t.OwnerUserId).SingleAsync(ct);
        var records = await db.IdempotencyRecords.AsNoTracking()
            .Where(r => r.UserId == owner && (r.OperationType == "Transfer" || r.OperationType == "PixPayment")
                && EF.Functions.JsonContains(r.ResponsePayload, match))
            .OrderBy(r => r.CreatedAt).ThenBy(r => r.Id).Take(11)
            .Select(r => new { r.Id, r.OperationType, r.StatusCode, r.CreatedAt, r.ExpiresAt }).ToListAsync(ct);
        return Serialize(new
        {
            Records = records.Take(10),
            Truncated = records.Count > 10,
            Meaning = "Saved outcomes linked to this transfer. Keys, hashes and response payloads are withheld. Presence alone does not prove all concurrent or restart scenarios."
        });
    }

    private async Task<JsonElement> RiskAssessmentAsync(Guid id, CancellationToken ct)
    {
        var record = await db.PaymentRiskAssessments.AsNoTracking()
            .SingleOrDefaultAsync(r => r.OperationId == id, ct);

        if (record is null)
        {
            return Serialize(new
            {
                Found = false,
                TransferId = id,
                Meaning = "No advisory CardSim fraud-risk assessment record exists for this transfer."
            });
        }

        CardSimTransactionFeatures? features = null;
        IReadOnlyList<RiskFeatureContributionDto> contributions = [];
        IReadOnlyList<string> limitations = [];
        try
        {
            features = JsonSerializer.Deserialize<CardSimTransactionFeatures>(record.FeaturesJson, Json);
            contributions = JsonSerializer.Deserialize<IReadOnlyList<RiskFeatureContributionDto>>(record.FeatureContributionsJson, Json) ?? [];
            limitations = JsonSerializer.Deserialize<IReadOnlyList<string>>(record.LimitationsJson, Json) ?? [];
        }
        catch (JsonException)
        {
        }

        return Serialize(new
        {
            Found = true,
            AssessmentId = record.Id,
            record.OperationId,
            record.Status,
            record.ModelName,
            record.ModelVersion,
            record.FeatureSchemaVersion,
            record.RiskScore,
            record.RawLogOdds,
            record.RiskCategory,
            record.AdvisoryDecision,
            record.ElevatedThreshold,
            record.ReviewThreshold,
            Features = features,
            FeatureContributions = contributions,
            record.ExplanationSummary,
            Limitations = limitations,
            record.EvaluatedAt,
            Meaning = "Advisory CardSim fraud-risk evaluation only. Risk scores are calibrated probabilities from simulated data; high scores do not prove fraud and never block or mutate double-entry ledger postings."
        });
    }

    private static string SafeStatus(string status) => status is
        "Completed" or "Pending" or "Processing" or "Processed" or "Failed" or "RetryableFailed" ? status : "Unknown";

    private static JsonElement Serialize<T>(T value) => JsonSerializer.SerializeToElement(value, Json);
}
