using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Banking.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPaySimImportAuditTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "paysim_import_batches",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    batch_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    source_file_name = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: false),
                    dataset_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    bootstrap_mode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    max_rows = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    total_participants_initialized = table.Column<int>(type: "integer", nullable: false),
                    total_bootstrap_funded_minor_units = table.Column<long>(type: "bigint", nullable: false),
                    total_rows_processed = table.Column<int>(type: "integer", nullable: false),
                    committed_transfer_count = table.Column<int>(type: "integer", nullable: false),
                    rejected_insufficient_funds_count = table.Column<int>(type: "integer", nullable: false),
                    rejected_business_rule_count = table.Column<int>(type: "integer", nullable: false),
                    skipped_unsupported_count = table.Column<int>(type: "integer", nullable: false),
                    invalid_row_count = table.Column<int>(type: "integer", nullable: false),
                    reconciled_after_import = table.Column<bool>(type: "boolean", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    failure_reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_paysim_import_batches", x => x.id);
                    table.CheckConstraint("ck_paysim_import_batches_bootstrap_mode", "bootstrap_mode IN ('ExplicitSimulationBootstrapFromFirstObservedBalance', 'ZeroInitialBalance')");
                    table.CheckConstraint("ck_paysim_import_batches_non_negative_counts", "max_rows >= 0 AND total_rows_processed >= 0 AND committed_transfer_count >= 0 AND rejected_insufficient_funds_count >= 0 AND rejected_business_rule_count >= 0 AND skipped_unsupported_count >= 0 AND invalid_row_count >= 0 AND total_participants_initialized >= 0 AND total_bootstrap_funded_minor_units >= 0");
                    table.CheckConstraint("ck_paysim_import_batches_status", "status IN ('InitializingAccounts', 'ProcessingRows', 'Completed', 'Failed')");
                });

            migrationBuilder.CreateTable(
                name: "paysim_account_mappings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    batch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    paysim_participant_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    owner_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    banking_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    initialization_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    source_first_observed_row_number = table.Column<int>(type: "integer", nullable: false),
                    source_first_observed_balance = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    bootstrap_funded_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    bootstrap_deposit_operation_id = table.Column<Guid>(type: "uuid", nullable: true),
                    bootstrap_journal_entry_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_paysim_account_mappings", x => x.id);
                    table.CheckConstraint("ck_paysim_account_mappings_first_observed_row", "source_first_observed_row_number >= 1");
                    table.CheckConstraint("ck_paysim_account_mappings_non_negative_balances", "source_first_observed_balance >= 0 AND bootstrap_funded_amount >= 0");
                    table.CheckConstraint("ck_paysim_account_mappings_status", "initialization_status IN ('UserProvisioned', 'AccountOpened', 'Ready')");
                    table.ForeignKey(
                        name: "FK_paysim_account_mappings_accounts_read_model_banking_account~",
                        column: x => x.banking_account_id,
                        principalTable: "accounts_read_model",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_paysim_account_mappings_paysim_import_batches_batch_id",
                        column: x => x.batch_id,
                        principalTable: "paysim_import_batches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_paysim_account_mappings_users_owner_user_id",
                        column: x => x.owner_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "paysim_import_row_outcomes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    batch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_row_number = table.Column<int>(type: "integer", nullable: false),
                    raw_row_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    step = table.Column<int>(type: "integer", nullable: true),
                    paysim_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    name_orig = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    source_old_balance_orig = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    source_new_balance_orig = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    name_dest = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    source_old_balance_dest = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    source_new_balance_dest = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    source_is_fraud = table.Column<bool>(type: "boolean", nullable: true),
                    source_is_flagged_fraud = table.Column<bool>(type: "boolean", nullable: true),
                    outcome_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    outcome_reason = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    transfer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    journal_entry_id = table.Column<Guid>(type: "uuid", nullable: true),
                    ledger_source_balance_after = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    ledger_dest_balance_after = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_paysim_import_row_outcomes", x => x.id);
                    table.CheckConstraint("ck_paysim_import_row_outcomes_committed_links", "(outcome_status = 'Committed' AND transfer_id IS NOT NULL AND journal_entry_id IS NOT NULL AND ledger_source_balance_after IS NOT NULL AND ledger_dest_balance_after IS NOT NULL) OR (outcome_status <> 'Committed' AND transfer_id IS NULL AND journal_entry_id IS NULL)");
                    table.CheckConstraint("ck_paysim_import_row_outcomes_row_number", "source_row_number >= 1");
                    table.CheckConstraint("ck_paysim_import_row_outcomes_status", "outcome_status IN ('Committed', 'RejectedInsufficientFunds', 'RejectedBusinessRule', 'SkippedUnsupportedType', 'InvalidRow')");
                    table.ForeignKey(
                        name: "FK_paysim_import_row_outcomes_journal_entries_journal_entry_id",
                        column: x => x.journal_entry_id,
                        principalTable: "journal_entries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_paysim_import_row_outcomes_paysim_import_batches_batch_id",
                        column: x => x.batch_id,
                        principalTable: "paysim_import_batches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_paysim_account_mappings_banking_account_id",
                table: "paysim_account_mappings",
                column: "banking_account_id",
                unique: true,
                filter: "banking_account_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_paysim_account_mappings_batch_participant",
                table: "paysim_account_mappings",
                columns: new[] { "batch_id", "paysim_participant_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_paysim_account_mappings_owner_user_id",
                table: "paysim_account_mappings",
                column: "owner_user_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_paysim_import_batches_batch_key",
                table: "paysim_import_batches",
                column: "batch_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_paysim_import_row_outcomes_batch_row",
                table: "paysim_import_row_outcomes",
                columns: new[] { "batch_id", "source_row_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_paysim_import_row_outcomes_journal_entry_id",
                table: "paysim_import_row_outcomes",
                column: "journal_entry_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "paysim_account_mappings");

            migrationBuilder.DropTable(
                name: "paysim_import_row_outcomes");

            migrationBuilder.DropTable(
                name: "paysim_import_batches");
        }
    }
}
