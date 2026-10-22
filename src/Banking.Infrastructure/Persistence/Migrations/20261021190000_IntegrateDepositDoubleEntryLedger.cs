using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Banking.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class IntegrateDepositDoubleEntryLedger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                INSERT INTO ledger_accounts (id, banking_account_id, account_type, currency, created_at)
                VALUES ('00000000-0000-0000-0000-000000000001', NULL, 'Asset', 'USD', TIMESTAMPTZ '2026-01-01 00:00:00+00')
                ON CONFLICT (id) DO NOTHING;

                INSERT INTO ledger_accounts (id, banking_account_id, account_type, currency, created_at)
                SELECT gen_random_uuid(), a.id, 'Liability', 'USD', a.created_at
                FROM accounts_read_model a
                WHERE NOT EXISTS (
                    SELECT 1 FROM ledger_accounts la WHERE la.banking_account_id = a.id
                )
                ON CONFLICT (banking_account_id) DO NOTHING;

                DROP TRIGGER IF EXISTS ledger_entries_mark_open_in_tx ON journal_entries;
                DROP FUNCTION IF EXISTS ledger_mark_journal_open_in_tx();

                CREATE OR REPLACE FUNCTION ledger_check_journal_balance()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $$
                DECLARE
                    target_id uuid;
                    entry_xact_status text;
                    debit_total numeric;
                    credit_total numeric;
                    posting_count bigint;
                    distinct_account_count bigint;
                BEGIN
                    IF TG_TABLE_NAME = 'journal_entries' THEN
                        target_id := NEW.id;
                    ELSIF TG_OP = 'DELETE' THEN
                        target_id := OLD.journal_entry_id;
                    ELSE
                        target_id := NEW.journal_entry_id;

                        IF TG_OP = 'INSERT' THEN
                            SELECT pg_xact_status(je.xmin::text::xid8)
                            INTO entry_xact_status
                            FROM journal_entries je
                            WHERE je.id = target_id;

                            IF entry_xact_status IS DISTINCT FROM 'in progress' THEN
                                RAISE EXCEPTION
                                    'Cannot append postings to an already-committed journal entry %', target_id
                                    USING ERRCODE = '23514';
                            END IF;
                        END IF;
                    END IF;

                    SELECT
                        COUNT(*),
                        COUNT(DISTINCT ledger_account_id),
                        COALESCE(SUM(amount_minor_units)
                            FILTER (WHERE direction = 'Debit'), 0),
                        COALESCE(SUM(amount_minor_units)
                            FILTER (WHERE direction = 'Credit'), 0)
                    INTO posting_count, distinct_account_count, debit_total, credit_total
                    FROM journal_postings
                    WHERE journal_entry_id = target_id;

                    IF posting_count <> 2
                       OR distinct_account_count <> 2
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

                CREATE OR REPLACE FUNCTION ledger_check_account_mapping()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1
                        FROM ledger_accounts la
                        WHERE la.banking_account_id = NEW.id
                          AND la.account_type = 'Liability'
                          AND la.currency = 'USD'
                    ) THEN
                        RAISE EXCEPTION
                            'Banking account % is missing its Liability ledger account mapping', NEW.id
                            USING ERRCODE = '23514';
                    END IF;

                    RETURN NULL;
                END;
                $$;

                CREATE CONSTRAINT TRIGGER ledger_account_mapping_guard
                AFTER INSERT ON accounts_read_model
                DEFERRABLE INITIALLY DEFERRED
                FOR EACH ROW
                EXECUTE FUNCTION ledger_check_account_mapping();

                CREATE OR REPLACE FUNCTION ledger_check_deposit_journal()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $$
                DECLARE
                    expected_minor_units bigint;
                BEGIN
                    IF NEW.operation_type <> 'Deposit' THEN
                        RETURN NULL;
                    END IF;

                    expected_minor_units := ROUND(NEW.amount * 100)::bigint;

                    IF NOT EXISTS (
                        SELECT 1
                        FROM journal_entries je
                        JOIN journal_postings credit_posting
                          ON credit_posting.journal_entry_id = je.id
                         AND credit_posting.direction = 'Credit'
                         AND credit_posting.amount_minor_units = expected_minor_units
                        JOIN ledger_accounts customer_account
                          ON customer_account.id = credit_posting.ledger_account_id
                         AND customer_account.banking_account_id = NEW.account_id
                         AND customer_account.account_type = 'Liability'
                        JOIN journal_postings debit_posting
                          ON debit_posting.journal_entry_id = je.id
                         AND debit_posting.direction = 'Debit'
                         AND debit_posting.amount_minor_units = expected_minor_units
                        JOIN ledger_accounts clearing_account
                          ON clearing_account.id = debit_posting.ledger_account_id
                         AND clearing_account.account_type = 'Asset'
                        WHERE je.operation_type = 'Deposit'
                          AND je.operation_id = NEW.operation_id
                          AND (SELECT COUNT(*) FROM journal_postings jp WHERE jp.journal_entry_id = je.id) = 2
                    ) THEN
                        RAISE EXCEPTION
                            'Deposit operation % for account % is missing a balanced double-entry journal', NEW.operation_id, NEW.account_id
                            USING ERRCODE = '23514';
                    END IF;

                    RETURN NULL;
                END;
                $$;

                CREATE CONSTRAINT TRIGGER ledger_deposit_reconciliation_guard
                AFTER INSERT ON statement_entries_read_model
                DEFERRABLE INITIALLY DEFERRED
                FOR EACH ROW
                EXECUTE FUNCTION ledger_check_deposit_journal();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS ledger_deposit_reconciliation_guard ON statement_entries_read_model;
                DROP FUNCTION IF EXISTS ledger_check_deposit_journal();

                DROP TRIGGER IF EXISTS ledger_account_mapping_guard ON accounts_read_model;
                DROP FUNCTION IF EXISTS ledger_check_account_mapping();

                DROP TRIGGER IF EXISTS ledger_entries_mark_open_in_tx ON journal_entries;
                DROP FUNCTION IF EXISTS ledger_mark_journal_open_in_tx();

                CREATE OR REPLACE FUNCTION ledger_check_journal_balance()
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
                """);
        }
    }
}
