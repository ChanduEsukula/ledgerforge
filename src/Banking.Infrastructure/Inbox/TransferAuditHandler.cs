using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Banking.Application.Messaging.IntegrationEvents;
using Banking.Domain.Ledger;
using Banking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Banking.Infrastructure.Inbox;

public sealed class TransferAuditHandler(BankingDbContext db)
{
    public const string ConsumerName = "transfer-audit-v1";

    public static string Fingerprint(TransferCompletedIntegrationEvent message) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = ConsumerName,
            message.TransferId,
            message.SourceAccountId,
            message.DestinationAccountId,
            Amount = message.Amount.ToString("G29", CultureInfo.InvariantCulture),
            message.Description,
            OccurredOn = message.OccurredOn.ToUniversalTime()
        })));

    public async Task VerifyAsync(TransferCompletedIntegrationEvent message, Guid messageId, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Transfer audit requires the inbox work transaction.");
        if (message.TransferId == Guid.Empty || message.SourceAccountId == Guid.Empty || message.DestinationAccountId == Guid.Empty
            || message.SourceAccountId == message.DestinationAccountId || message.Description is null || message.Description.Length > 512
            || message.OccurredOn == default)
            throw new InboxPermanentException("InvalidTransferNotification");
        long amount;
        try { amount = UsdMinorUnits.FromDecimal(message.Amount); }
        catch (ArgumentException) { throw new InboxPermanentException("InvalidTransferAmount"); }

        var transfer = await db.TransfersReadModel.AsNoTracking().SingleOrDefaultAsync(x => x.Id == message.TransferId, ct);
        var journal = await db.JournalEntries.AsNoTracking()
            .SingleOrDefaultAsync(x => x.OperationType == "Transfer" && x.OperationId == message.TransferId, ct);
        if (transfer is null || journal is null)
            throw new InboxRetryableException("CommittedTransferUnavailable");
        if (transfer.SourceAccountId != message.SourceAccountId || transfer.DestinationAccountId != message.DestinationAccountId
            || transfer.Amount != message.Amount || transfer.Description != message.Description || transfer.Status != "Completed"
            || journal.Currency != "USD" || journal.OccurredOn != transfer.OccurredOn
            || transfer.OccurredOn.UtcTicks / TimeSpan.TicksPerMicrosecond != message.OccurredOn.UtcTicks / TimeSpan.TicksPerMicrosecond)
            throw new InboxPermanentException("TransferOutcomeMismatch");
        var postings = await (from posting in db.JournalPostings.AsNoTracking()
                              join account in db.LedgerAccounts.AsNoTracking() on posting.LedgerAccountId equals account.Id
                              where posting.JournalEntryId == journal.Id
                              select new { posting.Direction, posting.AmountMinorUnits, posting.Currency, account.BankingAccountId })
            .ToArrayAsync(ct);
        if (postings.Length != 2 || !postings.Any(p => p.Direction == "Debit" && p.BankingAccountId == message.SourceAccountId
                && p.AmountMinorUnits == amount && p.Currency == "USD")
            || !postings.Any(p => p.Direction == "Credit" && p.BankingAccountId == message.DestinationAccountId
                && p.AmountMinorUnits == amount && p.Currency == "USD"))
            throw new InboxPermanentException("TransferJournalMismatch");
        var fingerprint = Fingerprint(message);
        // Protect semantic operation identity even when a producer mistakenly assigns a new MessageId.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO transfer_audit_receipts (transfer_id, message_id, journal_entry_id, payload_sha256, verified_at)
            VALUES ({message.TransferId}, {messageId}, {journal.Id}, {fingerprint}, clock_timestamp())
            ON CONFLICT (transfer_id) DO NOTHING
            """, ct);
        var receipt = await db.TransferAuditReceipts.AsNoTracking().SingleAsync(r => r.TransferId == message.TransferId, ct);
        if (receipt.PayloadSha256 != fingerprint || receipt.JournalEntryId != journal.Id)
            throw new InboxPermanentException("OperationIdentityConflict");
    }
}
