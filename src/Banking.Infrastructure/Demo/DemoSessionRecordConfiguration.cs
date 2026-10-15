using Banking.Infrastructure.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Banking.Infrastructure.Demo;

internal sealed class DemoSessionRecordConfiguration : IEntityTypeConfiguration<DemoSessionRecord>
{
    public void Configure(EntityTypeBuilder<DemoSessionRecord> builder)
    {
        builder.ToTable("demo_sessions", table =>
            table.HasCheckConstraint("ck_demo_sessions_write_attempts", "write_attempts BETWEEN 0 AND 20"));
        builder.HasKey(session => session.Id);
        builder.Property(session => session.Id).HasColumnName("id");
        builder.Property(session => session.CheckingAccountId).HasColumnName("checking_account_id");
        builder.Property(session => session.SavingsAccountId).HasColumnName("savings_account_id");
        builder.Property(session => session.CreatedAt).HasColumnName("created_at");
        builder.Property(session => session.ExpiresAt).HasColumnName("expires_at");
        builder.Property(session => session.ClientAddressHash).HasColumnName("client_address_hash").HasMaxLength(64).IsRequired();
        builder.Property(session => session.WriteAttempts).HasColumnName("write_attempts");
        builder.HasOne<UserRecord>().WithOne().HasForeignKey<DemoSessionRecord>(session => session.Id)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(session => session.CreatedAt);
        builder.HasIndex(session => new { session.ClientAddressHash, session.CreatedAt });
    }
}
