using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Banking.Infrastructure.Transfers;

public sealed class TransferReversalRecord
{
    public Guid OriginalTransferId { get; set; }
    public Guid CompensatingTransferId { get; set; }
    public string Reason { get; set; } = string.Empty;
    public Guid RequestedBy { get; set; }
    public Guid CorrelationId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

internal sealed class TransferReversalConfiguration : IEntityTypeConfiguration<TransferReversalRecord>
{
    public void Configure(EntityTypeBuilder<TransferReversalRecord> builder)
    {
        builder.ToTable("transfer_reversals", table =>
            table.HasCheckConstraint("ck_transfer_reversal_distinct", "original_transfer_id <> compensating_transfer_id"));
        builder.HasKey(x => x.OriginalTransferId);
        builder.Property(x => x.OriginalTransferId).HasColumnName("original_transfer_id");
        builder.Property(x => x.CompensatingTransferId).HasColumnName("compensating_transfer_id");
        builder.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(280).IsRequired();
        builder.Property(x => x.RequestedBy).HasColumnName("requested_by");
        builder.Property(x => x.CorrelationId).HasColumnName("correlation_id");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at");
        builder.HasIndex(x => x.CompensatingTransferId).IsUnique();
        builder.HasOne<TransferReadModel>().WithMany().HasForeignKey(x => x.OriginalTransferId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<TransferReadModel>().WithMany().HasForeignKey(x => x.CompensatingTransferId).OnDelete(DeleteBehavior.Restrict);
    }
}
