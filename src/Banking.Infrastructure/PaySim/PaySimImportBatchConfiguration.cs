using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Banking.Infrastructure.PaySim;

internal sealed class PaySimImportBatchConfiguration : IEntityTypeConfiguration<PaySimImportBatchRecord>
{
    public void Configure(EntityTypeBuilder<PaySimImportBatchRecord> builder)
    {
        builder.ToTable("paysim_import_batches", table =>
        {
            table.HasCheckConstraint("ck_paysim_import_batches_status",
                "status IN ('InitializingAccounts', 'ProcessingRows', 'Completed', 'Failed')");
            table.HasCheckConstraint("ck_paysim_import_batches_bootstrap_mode",
                "bootstrap_mode IN ('ExplicitSimulationBootstrapFromFirstObservedBalance', 'ZeroInitialBalance')");
            table.HasCheckConstraint("ck_paysim_import_batches_non_negative_counts",
                "max_rows >= 0 AND total_rows_processed >= 0 AND committed_transfer_count >= 0 AND rejected_insufficient_funds_count >= 0 AND rejected_business_rule_count >= 0 AND skipped_unsupported_count >= 0 AND invalid_row_count >= 0 AND total_participants_initialized >= 0 AND total_bootstrap_funded_minor_units >= 0");
        });

        builder.HasKey(b => b.Id);
        builder.Property(b => b.Id).HasColumnName("id");
        builder.Property(b => b.BatchKey).HasColumnName("batch_key").HasMaxLength(128).IsRequired();
        builder.Property(b => b.SourceFileName).HasColumnName("source_file_name").HasMaxLength(260).IsRequired();
        builder.Property(b => b.DatasetSha256).HasColumnName("dataset_sha256").HasMaxLength(64).IsRequired();
        builder.Property(b => b.BootstrapMode).HasColumnName("bootstrap_mode").HasMaxLength(64).IsRequired();
        builder.Property(b => b.MaxRows).HasColumnName("max_rows").IsRequired();
        builder.Property(b => b.Status).HasColumnName("status").HasMaxLength(32).IsRequired();
        builder.Property(b => b.TotalParticipantsInitialized).HasColumnName("total_participants_initialized").IsRequired();
        builder.Property(b => b.TotalBootstrapFundedMinorUnits).HasColumnName("total_bootstrap_funded_minor_units").IsRequired();
        builder.Property(b => b.TotalRowsProcessed).HasColumnName("total_rows_processed").IsRequired();
        builder.Property(b => b.CommittedTransferCount).HasColumnName("committed_transfer_count").IsRequired();
        builder.Property(b => b.RejectedInsufficientFundsCount).HasColumnName("rejected_insufficient_funds_count").IsRequired();
        builder.Property(b => b.RejectedBusinessRuleCount).HasColumnName("rejected_business_rule_count").IsRequired();
        builder.Property(b => b.SkippedUnsupportedCount).HasColumnName("skipped_unsupported_count").IsRequired();
        builder.Property(b => b.InvalidRowCount).HasColumnName("invalid_row_count").IsRequired();
        builder.Property(b => b.ReconciledAfterImport).HasColumnName("reconciled_after_import").IsRequired();
        builder.Property(b => b.StartedAt).HasColumnName("started_at").IsRequired();
        builder.Property(b => b.CompletedAt).HasColumnName("completed_at");
        builder.Property(b => b.FailureReason).HasColumnName("failure_reason").HasMaxLength(2000);

        builder.HasIndex(b => b.BatchKey)
            .IsUnique()
            .HasDatabaseName("ix_paysim_import_batches_batch_key");
    }
}
