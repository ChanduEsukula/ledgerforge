using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Banking.Infrastructure.Planning;

internal sealed class MonthlyCategoryBudgetConfiguration : IEntityTypeConfiguration<MonthlyCategoryBudgetRecord>
{
    public void Configure(EntityTypeBuilder<MonthlyCategoryBudgetRecord> builder)
    {
        builder.ToTable("monthly_category_budgets", table =>
        {
            table.HasCheckConstraint(
                "ck_monthly_category_budgets_positive_amount",
                "budget_amount_minor_units > 0");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .IsRequired();

        builder.Property(x => x.OwnerUserId)
            .HasColumnName("owner_user_id")
            .IsRequired();

        builder.Property(x => x.YearMonth)
            .HasColumnName("year_month")
            .HasMaxLength(7)
            .IsRequired();

        builder.Property(x => x.Category)
            .HasColumnName("category")
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.BudgetAmountMinorUnits)
            .HasColumnName("budget_amount_minor_units")
            .IsRequired();

        builder.Property(x => x.UpdatedAt)
            .HasColumnName("updated_at")
            .IsRequired();

        builder.HasIndex(x => new { x.OwnerUserId, x.YearMonth, x.Category })
            .IsUnique()
            .HasDatabaseName("ix_monthly_category_budgets_owner_month_category");
    }
}
