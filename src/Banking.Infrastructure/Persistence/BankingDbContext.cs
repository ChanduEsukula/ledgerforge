using Banking.Infrastructure.Accounts;
using Banking.Infrastructure.Auth;
using Banking.Infrastructure.Demo;
using Banking.Infrastructure.Idempotency;
using Banking.Infrastructure.Inbox;
using Banking.Infrastructure.Ledger;
using Banking.Infrastructure.Outbox;
using Banking.Infrastructure.PaySim;
using Banking.Infrastructure.Persistence.EventStore;
using Banking.Infrastructure.Pix;
using Banking.Infrastructure.Planning;
using Banking.Infrastructure.Risk;
using Banking.Infrastructure.Statements;
using Banking.Infrastructure.Transfers;
using Microsoft.EntityFrameworkCore;

namespace Banking.Infrastructure.Persistence;

public sealed class BankingDbContext(DbContextOptions<BankingDbContext> options) : DbContext(options)
{
    public DbSet<TransferReversalRecord> TransferReversals => Set<TransferReversalRecord>();
    public DbSet<ReconciliationRunRecord> ReconciliationRuns => Set<ReconciliationRunRecord>();

    public DbSet<InboxMessageRecord> InboxMessages => Set<InboxMessageRecord>();

    public DbSet<TransferAuditReceiptRecord> TransferAuditReceipts => Set<TransferAuditReceiptRecord>();

    public DbSet<EventStoreRecord> EventStore => Set<EventStoreRecord>();

    public DbSet<UserRecord> Users => Set<UserRecord>();

    public DbSet<DemoSessionRecord> DemoSessions => Set<DemoSessionRecord>();

    public DbSet<RefreshTokenRecord> RefreshTokens => Set<RefreshTokenRecord>();

    public DbSet<AccountReadModel> AccountsReadModel => Set<AccountReadModel>();

    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    public DbSet<TransferReadModel> TransfersReadModel => Set<TransferReadModel>();

    public DbSet<StatementEntryReadModel> StatementEntriesReadModel => Set<StatementEntryReadModel>();

    public DbSet<PixKeyRecord> PixKeys => Set<PixKeyRecord>();

    public DbSet<OutboxMessageRecord> OutboxMessages => Set<OutboxMessageRecord>();

    public DbSet<LedgerAccountRecord> LedgerAccounts => Set<LedgerAccountRecord>();

    public DbSet<JournalEntryRecord> JournalEntries => Set<JournalEntryRecord>();

    public DbSet<JournalPostingRecord> JournalPostings => Set<JournalPostingRecord>();

    public DbSet<PaySimImportBatchRecord> PaySimImportBatches => Set<PaySimImportBatchRecord>();

    public DbSet<PaySimAccountMappingRecord> PaySimAccountMappings => Set<PaySimAccountMappingRecord>();

    public DbSet<PaySimImportRowOutcomeRecord> PaySimImportRowOutcomes => Set<PaySimImportRowOutcomeRecord>();

    public DbSet<TransactionCategoryAssignmentRecord> TransactionCategoryAssignments => Set<TransactionCategoryAssignmentRecord>();

    public DbSet<MonthlyCategoryBudgetRecord> MonthlyCategoryBudgets => Set<MonthlyCategoryBudgetRecord>();

    public DbSet<PaymentRiskAssessmentRecord> PaymentRiskAssessments => Set<PaymentRiskAssessmentRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(BankingDbContext).Assembly);
    }
}
