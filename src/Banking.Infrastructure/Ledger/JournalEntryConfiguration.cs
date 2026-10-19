using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Banking.Infrastructure.Ledger;

internal sealed class JournalEntryConfiguration
    : IEntityTypeConfiguration<JournalEntryRecord>
{
    public void Configure(EntityTypeBuilder<JournalEntryRecord> builder)
    {
        builder.ToTable("journal_entries", table =>
        {
            table.HasCheckConstraint("ck_journal_entries_currency",
                "currency = 'USD'");
            table.HasCheckConstraint("ck_journal_entries_operation_type",
                "length(trim(operation_type)) > 0");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.OperationType).HasColumnName("operation_type")
            .HasMaxLength(64).IsRequired();
        builder.Property(x => x.OperationId).HasColumnName("operation_id").IsRequired();
        builder.Property(x => x.Currency).HasColumnName("currency")
            .HasMaxLength(3).IsRequired();
        builder.Property(x => x.OccurredOn).HasColumnName("occurred_on").IsRequired();

        builder.HasIndex(x => new { x.OperationType, x.OperationId }).IsUnique();
    }
}
