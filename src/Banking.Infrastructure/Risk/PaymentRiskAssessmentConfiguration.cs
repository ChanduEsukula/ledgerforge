using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Banking.Infrastructure.Risk;

public sealed class PaymentRiskAssessmentConfiguration : IEntityTypeConfiguration<PaymentRiskAssessmentRecord>
{
    public void Configure(EntityTypeBuilder<PaymentRiskAssessmentRecord> builder)
    {
        builder.ToTable("payment_risk_assessments");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .ValueGeneratedNever();

        builder.Property(x => x.OperationId)
            .HasColumnName("operation_id")
            .IsRequired();

        builder.Property(x => x.OwnerUserId)
            .HasColumnName("owner_user_id")
            .IsRequired();

        builder.Property(x => x.SourceAccountId)
            .HasColumnName("source_account_id")
            .IsRequired();

        builder.Property(x => x.DestinationAccountId)
            .HasColumnName("destination_account_id")
            .IsRequired();

        builder.Property(x => x.Amount)
            .HasColumnName("amount")
            .HasPrecision(18, 2)
            .IsRequired();

        builder.Property(x => x.Description)
            .HasColumnName("description")
            .HasMaxLength(280)
            .IsRequired();

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.ModelName)
            .HasColumnName("model_name")
            .HasMaxLength(64)
            .IsRequired();

        builder.Property(x => x.ModelVersion)
            .HasColumnName("model_version")
            .HasMaxLength(64)
            .IsRequired();

        builder.Property(x => x.FeatureSchemaVersion)
            .HasColumnName("feature_schema_version")
            .HasMaxLength(64)
            .IsRequired();

        builder.Property(x => x.RiskScore)
            .HasColumnName("risk_score");

        builder.Property(x => x.RawLogOdds)
            .HasColumnName("raw_log_odds");

        builder.Property(x => x.RiskCategory)
            .HasColumnName("risk_category")
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.AdvisoryDecision)
            .HasColumnName("advisory_decision")
            .HasMaxLength(64)
            .IsRequired();

        builder.Property(x => x.ElevatedThreshold)
            .HasColumnName("elevated_threshold")
            .IsRequired();

        builder.Property(x => x.ReviewThreshold)
            .HasColumnName("review_threshold")
            .IsRequired();

        builder.Property(x => x.FeaturesJson)
            .HasColumnName("features_json")
            .HasMaxLength(2048)
            .IsRequired();

        builder.Property(x => x.FeatureContributionsJson)
            .HasColumnName("feature_contributions_json")
            .HasMaxLength(4096)
            .IsRequired();

        builder.Property(x => x.ExplanationSummary)
            .HasColumnName("explanation_summary")
            .HasMaxLength(1000)
            .IsRequired();

        builder.Property(x => x.LimitationsJson)
            .HasColumnName("limitations_json")
            .HasMaxLength(4096)
            .IsRequired();

        builder.Property(x => x.EvaluatedAt)
            .HasColumnName("evaluated_at")
            .IsRequired();

        builder.HasIndex(x => x.OperationId)
            .IsUnique()
            .HasDatabaseName("ix_payment_risk_assessments_operation_id");

        builder.HasIndex(x => new { x.OwnerUserId, x.EvaluatedAt })
            .HasDatabaseName("ix_payment_risk_assessments_owner_evaluated_at");
    }
}
