using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Banking.Infrastructure.Ledger;

internal sealed class LedgerAccountConfiguration
    : IEntityTypeConfiguration<LedgerAccountRecord>
{
    public void Configure(EntityTypeBuilder<LedgerAccountRecord> builder)
    {
        builder.ToTable("ledger_accounts", table =>
        {
            table.HasCheckConstraint("ck_ledger_accounts_type",
                "account_type IN ('Asset', 'Liability')");
            table.HasCheckConstraint("ck_ledger_accounts_currency",
                "currency = 'USD'");
            table.HasCheckConstraint("ck_ledger_accounts_mapping",
                "(account_type = 'Liability' AND banking_account_id IS NOT NULL) OR " +
                "(account_type = 'Asset' AND banking_account_id IS NULL)");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.BankingAccountId).HasColumnName("banking_account_id");
        builder.Property(x => x.AccountType).HasColumnName("account_type")
            .HasMaxLength(16).IsRequired();
        builder.Property(x => x.Currency).HasColumnName("currency")
            .HasMaxLength(3).IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();

        builder.HasIndex(x => x.BankingAccountId).IsUnique();
    }
}
