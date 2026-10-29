using Banking.Infrastructure.Accounts;
using Banking.Infrastructure.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Banking.Infrastructure.PaySim;

internal sealed class PaySimAccountMappingConfiguration : IEntityTypeConfiguration<PaySimAccountMappingRecord>
{
    public void Configure(EntityTypeBuilder<PaySimAccountMappingRecord> builder)
    {
        builder.ToTable("paysim_account_mappings", table =>
        {
            table.HasCheckConstraint("ck_paysim_account_mappings_non_negative_balances",
                "source_first_observed_balance >= 0 AND bootstrap_funded_amount >= 0");
            table.HasCheckConstraint("ck_paysim_account_mappings_first_observed_row",
                "source_first_observed_row_number >= 1");
            table.HasCheckConstraint("ck_paysim_account_mappings_status",
                "initialization_status IN ('UserProvisioned', 'AccountOpened', 'Ready')");
        });

        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).HasColumnName("id");
        builder.Property(m => m.BatchId).HasColumnName("batch_id").IsRequired();
        builder.Property(m => m.PaySimParticipantId).HasColumnName("paysim_participant_id").HasMaxLength(64).IsRequired();
        builder.Property(m => m.OwnerUserId).HasColumnName("owner_user_id").IsRequired();
        builder.Property(m => m.BankingAccountId).HasColumnName("banking_account_id");
        builder.Property(m => m.InitializationStatus).HasColumnName("initialization_status").HasMaxLength(32).IsRequired();
        builder.Property(m => m.SourceFirstObservedRowNumber).HasColumnName("source_first_observed_row_number").IsRequired();
        builder.Property(m => m.SourceFirstObservedBalance).HasColumnName("source_first_observed_balance").HasPrecision(18, 2).IsRequired();
        builder.Property(m => m.BootstrapFundedAmount).HasColumnName("bootstrap_funded_amount").HasPrecision(18, 2).IsRequired();
        builder.Property(m => m.BootstrapDepositOperationId).HasColumnName("bootstrap_deposit_operation_id");
        builder.Property(m => m.BootstrapJournalEntryId).HasColumnName("bootstrap_journal_entry_id");
        builder.Property(m => m.CreatedAt).HasColumnName("created_at").IsRequired();

        builder.HasOne<PaySimImportBatchRecord>()
            .WithMany()
            .HasForeignKey(m => m.BatchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<UserRecord>()
            .WithMany()
            .HasForeignKey(m => m.OwnerUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<AccountReadModel>()
            .WithMany()
            .HasForeignKey(m => m.BankingAccountId)
            .OnDelete(DeleteBehavior.Restrict)
            .IsRequired(false);

        builder.HasIndex(m => new { m.BatchId, m.PaySimParticipantId })
            .IsUnique()
            .HasDatabaseName("ix_paysim_account_mappings_batch_participant");

        builder.HasIndex(m => m.OwnerUserId)
            .IsUnique()
            .HasDatabaseName("ix_paysim_account_mappings_owner_user_id");

        builder.HasIndex(m => m.BankingAccountId)
            .IsUnique()
            .HasFilter("banking_account_id IS NOT NULL")
            .HasDatabaseName("ix_paysim_account_mappings_banking_account_id");
    }
}
