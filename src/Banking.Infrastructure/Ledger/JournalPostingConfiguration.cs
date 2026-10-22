using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Banking.Infrastructure.Ledger;

internal sealed class JournalPostingConfiguration
    : IEntityTypeConfiguration<JournalPostingRecord>
{
    public void Configure(EntityTypeBuilder<JournalPostingRecord> builder)
    {
        builder.ToTable("journal_postings", table =>
        {
            table.HasCheckConstraint("ck_journal_postings_positive", "amount_minor_units > 0");
            table.HasCheckConstraint("ck_journal_postings_direction",
                "direction IN ('Debit', 'Credit')");
            table.HasCheckConstraint("ck_journal_postings_currency", "currency = 'USD'");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.JournalEntryId).HasColumnName("journal_entry_id");
        builder.Property(x => x.LedgerAccountId).HasColumnName("ledger_account_id");
        builder.Property(x => x.Direction).HasColumnName("direction")
            .HasMaxLength(6).IsRequired();
        builder.Property(x => x.AmountMinorUnits)
            .HasColumnName("amount_minor_units")
            .IsRequired();
        builder.Property(x => x.Currency).HasColumnName("currency")
            .HasMaxLength(3).IsRequired();

        builder.HasOne<JournalEntryRecord>()
            .WithMany()
            .HasForeignKey(x => x.JournalEntryId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<LedgerAccountRecord>()
            .WithMany()
            .HasForeignKey(x => x.LedgerAccountId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => x.JournalEntryId);
        builder.HasIndex(x => x.LedgerAccountId);
    }
}
