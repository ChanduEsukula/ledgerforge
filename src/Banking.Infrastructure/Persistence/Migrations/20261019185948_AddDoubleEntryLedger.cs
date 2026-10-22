using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Banking.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDoubleEntryLedger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "journal_entries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    operation_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    operation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    occurred_on = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_journal_entries", x => x.id);
                    table.CheckConstraint("ck_journal_entries_currency", "currency = 'USD'");
                    table.CheckConstraint("ck_journal_entries_operation_type", "length(trim(operation_type)) > 0");
                });

            migrationBuilder.CreateTable(
                name: "ledger_accounts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    banking_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    account_type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ledger_accounts", x => x.id);
                    table.CheckConstraint("ck_ledger_accounts_currency", "currency = 'USD'");
                    table.CheckConstraint("ck_ledger_accounts_mapping", "(account_type = 'Liability' AND banking_account_id IS NOT NULL) OR (account_type = 'Asset' AND banking_account_id IS NULL)");
                    table.CheckConstraint("ck_ledger_accounts_type", "account_type IN ('Asset', 'Liability')");
                });

            migrationBuilder.CreateTable(
                name: "journal_postings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    journal_entry_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ledger_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    direction = table.Column<string>(type: "character varying(6)", maxLength: 6, nullable: false),
                    amount_minor_units = table.Column<long>(type: "bigint", nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_journal_postings", x => x.id);
                    table.CheckConstraint("ck_journal_postings_currency", "currency = 'USD'");
                    table.CheckConstraint("ck_journal_postings_direction", "direction IN ('Debit', 'Credit')");
                    table.CheckConstraint("ck_journal_postings_positive", "amount_minor_units > 0");
                    table.ForeignKey(
                        name: "FK_journal_postings_journal_entries_journal_entry_id",
                        column: x => x.journal_entry_id,
                        principalTable: "journal_entries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_journal_postings_ledger_accounts_ledger_account_id",
                        column: x => x.ledger_account_id,
                        principalTable: "ledger_accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_journal_entries_operation_type_operation_id",
                table: "journal_entries",
                columns: new[] { "operation_type", "operation_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_journal_postings_journal_entry_id",
                table: "journal_postings",
                column: "journal_entry_id");

            migrationBuilder.CreateIndex(
                name: "IX_journal_postings_ledger_account_id",
                table: "journal_postings",
                column: "ledger_account_id");

            migrationBuilder.CreateIndex(
                name: "IX_ledger_accounts_banking_account_id",
                table: "ledger_accounts",
                column: "banking_account_id",
                unique: true);

            migrationBuilder.Sql("""
                CREATE FUNCTION ledger_check_journal_balance()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $$
                DECLARE
                    target_id uuid;
                    debit_total numeric;
                    credit_total numeric;
                    posting_count bigint;
                BEGIN
                    IF TG_TABLE_NAME = 'journal_entries' THEN
                        target_id := NEW.id;
                    ELSIF TG_OP = 'DELETE' THEN
                        target_id := OLD.journal_entry_id;
                    ELSE
                        target_id := NEW.journal_entry_id;
                    END IF;

                    SELECT
                        COUNT(*),
                        COALESCE(SUM(amount_minor_units)
                            FILTER (WHERE direction = 'Debit'), 0),
                        COALESCE(SUM(amount_minor_units)
                            FILTER (WHERE direction = 'Credit'), 0)
                    INTO posting_count, debit_total, credit_total
                    FROM journal_postings
                    WHERE journal_entry_id = target_id;

                    IF posting_count < 2
                       OR debit_total = 0
                       OR credit_total = 0
                       OR debit_total <> credit_total THEN
                        RAISE EXCEPTION
                            'Journal % is incomplete or unbalanced', target_id
                            USING ERRCODE = '23514';
                    END IF;

                    RETURN NULL;
                END;
                $$;

                CREATE CONSTRAINT TRIGGER ledger_entry_balance_guard
                AFTER INSERT ON journal_entries
                DEFERRABLE INITIALLY DEFERRED
                FOR EACH ROW
                EXECUTE FUNCTION ledger_check_journal_balance();

                CREATE CONSTRAINT TRIGGER ledger_posting_balance_guard
                AFTER INSERT OR UPDATE OR DELETE ON journal_postings
                DEFERRABLE INITIALLY DEFERRED
                FOR EACH ROW
                EXECUTE FUNCTION ledger_check_journal_balance();

                CREATE FUNCTION ledger_reject_mutation()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $$
                BEGIN
                    RAISE EXCEPTION
                        'Ledger records are immutable; post a reversal instead'
                        USING ERRCODE = '23514';
                END;
                $$;

                CREATE TRIGGER ledger_entries_immutable
                BEFORE UPDATE OR DELETE ON journal_entries
                FOR EACH ROW
                EXECUTE FUNCTION ledger_reject_mutation();

                CREATE TRIGGER ledger_postings_immutable
                BEFORE UPDATE OR DELETE ON journal_postings
                FOR EACH ROW
                EXECUTE FUNCTION ledger_reject_mutation();

                CREATE TRIGGER ledger_accounts_immutable
                BEFORE UPDATE OR DELETE ON ledger_accounts
                FOR EACH ROW
                EXECUTE FUNCTION ledger_reject_mutation();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "journal_postings");

            migrationBuilder.DropTable(
                name: "journal_entries");

            migrationBuilder.DropTable(
                name: "ledger_accounts");

            migrationBuilder.Sql(
                "DROP FUNCTION IF EXISTS ledger_check_journal_balance();");

            migrationBuilder.Sql(
                "DROP FUNCTION IF EXISTS ledger_reject_mutation();");
        }
    }
}
