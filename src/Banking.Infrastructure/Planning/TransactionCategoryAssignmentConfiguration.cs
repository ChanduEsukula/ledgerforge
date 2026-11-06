using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Banking.Infrastructure.Planning;

internal sealed class TransactionCategoryAssignmentConfiguration : IEntityTypeConfiguration<TransactionCategoryAssignmentRecord>
{
    public void Configure(EntityTypeBuilder<TransactionCategoryAssignmentRecord> builder)
    {
        builder.ToTable("transaction_category_assignments");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .IsRequired();

        builder.Property(x => x.OwnerUserId)
            .HasColumnName("owner_user_id")
            .IsRequired();

        builder.Property(x => x.OperationId)
            .HasColumnName("operation_id")
            .IsRequired();

        builder.Property(x => x.Category)
            .HasColumnName("category")
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.UpdatedAt)
            .HasColumnName("updated_at")
            .IsRequired();

        builder.HasIndex(x => new { x.OwnerUserId, x.OperationId })
            .IsUnique()
            .HasDatabaseName("ix_transaction_category_assignments_owner_operation");
    }
}
