using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Banking.Infrastructure.Ledger;

public sealed class ReconciliationRunRecord
{
    public Guid Id { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public bool IsFullyReconciled { get; set; }
    public int UnresolvedCount { get; set; }
    public int ResolvedCount { get; set; }
    public string ResultJson { get; set; } = "{}";
}
internal sealed class ReconciliationRunConfiguration : IEntityTypeConfiguration<ReconciliationRunRecord>
{
    public void Configure(EntityTypeBuilder<ReconciliationRunRecord> builder)
    {
        builder.ToTable("reconciliation_runs");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at");
        builder.Property(x => x.IsFullyReconciled).HasColumnName("is_fully_reconciled");
        builder.Property(x => x.UnresolvedCount).HasColumnName("unresolved_count");
        builder.Property(x => x.ResolvedCount).HasColumnName("resolved_count");
        builder.Property(x => x.ResultJson).HasColumnName("result_json").HasColumnType("jsonb").IsRequired();
        builder.HasIndex(x => new { x.CreatedAt, x.Id });
    }
}
