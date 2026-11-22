using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Banking.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CompleteCoreLedgerWorkflows : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "reconciliation_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    is_fully_reconciled = table.Column<bool>(type: "boolean", nullable: false),
                    unresolved_count = table.Column<int>(type: "integer", nullable: false),
                    resolved_count = table.Column<int>(type: "integer", nullable: false),
                    result_json = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reconciliation_runs", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "transfer_reversals",
                columns: table => new
                {
                    original_transfer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    compensating_transfer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reason = table.Column<string>(type: "character varying(280)", maxLength: 280, nullable: false),
                    requested_by = table.Column<Guid>(type: "uuid", nullable: false),
                    correlation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_transfer_reversals", x => x.original_transfer_id);
                    table.CheckConstraint("ck_transfer_reversal_distinct", "original_transfer_id <> compensating_transfer_id");
                    table.ForeignKey(
                        name: "FK_transfer_reversals_transfers_read_model_compensating_transf~",
                        column: x => x.compensating_transfer_id,
                        principalTable: "transfers_read_model",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_transfer_reversals_transfers_read_model_original_transfer_id",
                        column: x => x.original_transfer_id,
                        principalTable: "transfers_read_model",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_reconciliation_runs_created_at_id",
                table: "reconciliation_runs",
                columns: new[] { "created_at", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_transfer_reversals_compensating_transfer_id",
                table: "transfer_reversals",
                column: "compensating_transfer_id",
                unique: true);

            migrationBuilder.Sql("""
                CREATE FUNCTION ledger_validate_transfer_reversal()
                RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF length(trim(NEW.reason)) = 0 OR NOT EXISTS (
                        SELECT 1 FROM transfers_read_model original
                        JOIN transfers_read_model compensation
                          ON compensation.id = NEW.compensating_transfer_id
                         AND compensation.source_account_id = original.destination_account_id
                         AND compensation.destination_account_id = original.source_account_id
                         AND compensation.amount = original.amount
                         AND compensation.status = 'Completed'
                        WHERE original.id = NEW.original_transfer_id AND original.status = 'Completed'
                    ) OR EXISTS (
                        SELECT 1 FROM transfer_reversals r
                        WHERE r.compensating_transfer_id = NEW.original_transfer_id
                           OR r.original_transfer_id = NEW.compensating_transfer_id
                    ) THEN
                        RAISE EXCEPTION 'Invalid compensating transfer or reversal chain' USING ERRCODE = '23514';
                    END IF;
                    RETURN NEW;
                END;
                $$;
                CREATE TRIGGER transfer_reversal_structure_guard BEFORE INSERT ON transfer_reversals
                    FOR EACH ROW EXECUTE FUNCTION ledger_validate_transfer_reversal();
                CREATE TRIGGER transfer_reversals_immutable BEFORE UPDATE OR DELETE ON transfer_reversals
                    FOR EACH ROW EXECUTE FUNCTION ledger_reject_mutation();
                CREATE TRIGGER reconciliation_runs_immutable BEFORE UPDATE OR DELETE ON reconciliation_runs
                    FOR EACH ROW EXECUTE FUNCTION ledger_reject_mutation();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "reconciliation_runs");

            migrationBuilder.DropTable(
                name: "transfer_reversals");
            migrationBuilder.Sql("DROP FUNCTION ledger_validate_transfer_reversal();");
        }
    }
}
