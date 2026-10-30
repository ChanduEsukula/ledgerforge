using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Banking.Infrastructure.Inbox;

internal sealed class InboxMessageConfiguration : IEntityTypeConfiguration<InboxMessageRecord>
{
    public void Configure(EntityTypeBuilder<InboxMessageRecord> builder)
    {
        builder.ToTable("inbox_messages", table =>
        {
            table.HasCheckConstraint("ck_inbox_status", "status IN ('Processing', 'Completed', 'RetryableFailed', 'Failed')");
            table.HasCheckConstraint("ck_inbox_attempts", "attempt_count BETWEEN 1 AND 5");
            table.HasCheckConstraint("ck_inbox_lease", "(status = 'Processing' AND lease_token IS NOT NULL AND lease_expires_at IS NOT NULL) OR (status <> 'Processing' AND lease_token IS NULL AND lease_expires_at IS NULL)");
            table.HasCheckConstraint("ck_inbox_completed", "(status = 'Completed') = (completed_at IS NOT NULL)");
        });
        builder.HasKey(x => new { x.Consumer, x.MessageId });
        builder.Property(x => x.Consumer).HasColumnName("consumer").HasMaxLength(128);
        builder.Property(x => x.MessageId).HasColumnName("message_id");
        builder.Property(x => x.PayloadSha256).HasColumnName("payload_sha256").HasMaxLength(64).IsRequired();
        builder.Property(x => x.OperationId).HasColumnName("operation_id");
        builder.Property(x => x.CorrelationId).HasColumnName("correlation_id");
        builder.Property(x => x.CausationId).HasColumnName("causation_id");
        builder.Property(x => x.RequestId).HasColumnName("request_id");
        builder.Property(x => x.TraceParent).HasColumnName("trace_parent").HasMaxLength(55);
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(24).IsRequired();
        builder.Property(x => x.AttemptCount).HasColumnName("attempt_count");
        builder.Property(x => x.LeaseToken).HasColumnName("lease_token");
        builder.Property(x => x.LeaseExpiresAt).HasColumnName("lease_expires_at");
        builder.Property(x => x.ReceivedAt).HasColumnName("received_at");
        builder.Property(x => x.LastAttemptAt).HasColumnName("last_attempt_at");
        builder.Property(x => x.CompletedAt).HasColumnName("completed_at");
        builder.Property(x => x.LastErrorCode).HasColumnName("last_error_code").HasMaxLength(64);
        builder.HasIndex(x => new { x.Status, x.LeaseExpiresAt });
    }
}
