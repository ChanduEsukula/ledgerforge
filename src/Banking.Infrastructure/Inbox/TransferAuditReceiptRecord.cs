using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Banking.Infrastructure.Inbox;

// A non-financial downstream verification receipt. This is not a ledger posting.
public sealed class TransferAuditReceiptRecord
{
    public Guid TransferId { get; set; }
    public Guid MessageId { get; set; }
    public Guid JournalEntryId { get; set; }
    public string PayloadSha256 { get; set; } = string.Empty;
    public DateTimeOffset VerifiedAt { get; set; }
}

internal sealed class TransferAuditReceiptConfiguration : IEntityTypeConfiguration<TransferAuditReceiptRecord>
{
    public void Configure(EntityTypeBuilder<TransferAuditReceiptRecord> builder)
    {
        builder.ToTable("transfer_audit_receipts");
        builder.HasKey(x => x.TransferId);
        builder.Property(x => x.TransferId).HasColumnName("transfer_id");
        builder.Property(x => x.MessageId).HasColumnName("message_id");
        builder.Property(x => x.JournalEntryId).HasColumnName("journal_entry_id");
        builder.Property(x => x.PayloadSha256).HasColumnName("payload_sha256").HasMaxLength(64).IsRequired();
        builder.Property(x => x.VerifiedAt).HasColumnName("verified_at");
        builder.HasOne<Banking.Infrastructure.Ledger.JournalEntryRecord>().WithMany()
            .HasForeignKey(x => x.JournalEntryId).OnDelete(DeleteBehavior.Restrict);
    }
}
