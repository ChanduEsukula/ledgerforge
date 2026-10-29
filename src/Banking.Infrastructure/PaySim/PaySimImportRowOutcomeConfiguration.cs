using Banking.Infrastructure.Ledger;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Banking.Infrastructure.PaySim;

internal sealed class PaySimImportRowOutcomeConfiguration : IEntityTypeConfiguration<PaySimImportRowOutcomeRecord>
{
    public void Configure(EntityTypeBuilder<PaySimImportRowOutcomeRecord> builder)
    {
        builder.ToTable("paysim_import_row_outcomes", table =>
        {
            table.HasCheckConstraint("ck_paysim_import_row_outcomes_row_number",
                "source_row_number >= 1");
            table.HasCheckConstraint("ck_paysim_import_row_outcomes_status",
                "outcome_status IN ('Committed', 'RejectedInsufficientFunds', 'RejectedBusinessRule', 'SkippedUnsupportedType', 'InvalidRow')");
            table.HasCheckConstraint("ck_paysim_import_row_outcomes_committed_links",
                "(outcome_status = 'Committed' AND transfer_id IS NOT NULL AND journal_entry_id IS NOT NULL AND ledger_source_balance_after IS NOT NULL AND ledger_dest_balance_after IS NOT NULL) OR (outcome_status <> 'Committed' AND transfer_id IS NULL AND journal_entry_id IS NULL)");
        });

        builder.HasKey(o => o.Id);
        builder.Property(o => o.Id).HasColumnName("id");
        builder.Property(o => o.BatchId).HasColumnName("batch_id").IsRequired();
        builder.Property(o => o.SourceRowNumber).HasColumnName("source_row_number").IsRequired();
        builder.Property(o => o.RawRowSha256).HasColumnName("raw_row_sha256").HasMaxLength(64).IsRequired();
        builder.Property(o => o.Step).HasColumnName("step");
        builder.Property(o => o.PaySimType).HasColumnName("paysim_type").HasMaxLength(32);
        builder.Property(o => o.Amount).HasColumnName("amount").HasPrecision(18, 2);
        builder.Property(o => o.NameOrig).HasColumnName("name_orig").HasMaxLength(64);
        builder.Property(o => o.SourceOldBalanceOrig).HasColumnName("source_old_balance_orig").HasPrecision(18, 2);
        builder.Property(o => o.SourceNewBalanceOrig).HasColumnName("source_new_balance_orig").HasPrecision(18, 2);
        builder.Property(o => o.NameDest).HasColumnName("name_dest").HasMaxLength(64);
        builder.Property(o => o.SourceOldBalanceDest).HasColumnName("source_old_balance_dest").HasPrecision(18, 2);
        builder.Property(o => o.SourceNewBalanceDest).HasColumnName("source_new_balance_dest").HasPrecision(18, 2);
        builder.Property(o => o.SourceIsFraud).HasColumnName("source_is_fraud");
        builder.Property(o => o.SourceIsFlaggedFraud).HasColumnName("source_is_flagged_fraud");
        builder.Property(o => o.OutcomeStatus).HasColumnName("outcome_status").HasMaxLength(32).IsRequired();
        builder.Property(o => o.OutcomeReason).HasColumnName("outcome_reason").HasMaxLength(512).IsRequired();
        builder.Property(o => o.TransferId).HasColumnName("transfer_id");
        builder.Property(o => o.JournalEntryId).HasColumnName("journal_entry_id");
        builder.Property(o => o.LedgerSourceBalanceAfter).HasColumnName("ledger_source_balance_after").HasPrecision(18, 2);
        builder.Property(o => o.LedgerDestBalanceAfter).HasColumnName("ledger_dest_balance_after").HasPrecision(18, 2);
        builder.Property(o => o.ProcessedAt).HasColumnName("processed_at").IsRequired();

        builder.HasOne<PaySimImportBatchRecord>()
            .WithMany()
            .HasForeignKey(o => o.BatchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<JournalEntryRecord>()
            .WithMany()
            .HasForeignKey(o => o.JournalEntryId)
            .OnDelete(DeleteBehavior.Restrict)
            .IsRequired(false);

        builder.HasIndex(o => new { o.BatchId, o.SourceRowNumber })
            .IsUnique()
            .HasDatabaseName("ix_paysim_import_row_outcomes_batch_row");
    }
}
