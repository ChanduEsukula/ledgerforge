using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Banking.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class IntegrateTransferDoubleEntryLedger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION ledger_reconcile_cutover_balances()
                RETURNS void
                LANGUAGE plpgsql
                AS $$
                DECLARE
                    acct record;
                    ev record;
                    dep_rec record;
                    tr_rec record;
                    entry_id uuid;
                    source_ledger_id uuid;
                    dest_ledger_id uuid;
                    cust_ledger_id uuid;
                    expected_version integer;
                    stream_balance_minor bigint;
                    stream_status text;
                    stream_deposit_minor bigint;
                    stream_debit_minor bigint;
                    stream_credit_minor bigint;
                    ev_amount numeric;
                    ev_balance_after numeric;
                    init_balance numeric;
                    transfer_debit_minor bigint;
                    transfer_credit_minor bigint;
                    deposit_statement_minor bigint;
                    unrecorded_deposit_minor bigint;
                    current_ledger_minor bigint;
                    delta_minor_units bigint;
                BEGIN
                    IF EXISTS (
                        SELECT 1
                        FROM accounts_read_model a
                        WHERE a.balance < 0
                           OR a.balance * 100 <> TRUNC(a.balance * 100)
                           OR a.version < 1
                           OR a.status NOT IN ('Active', 'Inactive')
                    ) THEN
                        RAISE EXCEPTION
                            'Cutover migration aborted: accounts_read_model contains negative, fractional-cent, or invalid state'
                            USING ERRCODE = '23514';
                    END IF;

                    IF EXISTS (
                        SELECT 1
                        FROM event_store es
                        WHERE es.aggregate_type <> 'Account'
                           OR NOT EXISTS (
                               SELECT 1 FROM accounts_read_model a WHERE a.id = es.aggregate_id
                           )
                    ) THEN
                        RAISE EXCEPTION
                            'Cutover migration aborted: event_store contains unsupported aggregate_type or orphan Account stream'
                            USING ERRCODE = '23514';
                    END IF;

                    IF EXISTS (
                        SELECT 1
                        FROM transfers_read_model tr
                        WHERE tr.status <> 'Completed'
                           OR tr.amount <= 0
                           OR tr.amount * 100 <> TRUNC(tr.amount * 100)
                           OR tr.source_account_id = tr.destination_account_id
                           OR NOT EXISTS (SELECT 1 FROM accounts_read_model a WHERE a.id = tr.source_account_id)
                           OR NOT EXISTS (SELECT 1 FROM accounts_read_model a WHERE a.id = tr.destination_account_id)
                    ) THEN
                        RAISE EXCEPTION
                            'Cutover migration aborted: transfers_read_model contains invalid or orphan transfer record'
                            USING ERRCODE = '23514';
                    END IF;

                    IF EXISTS (
                        SELECT 1
                        FROM statement_entries_read_model se
                        WHERE se.amount <= 0
                           OR se.amount * 100 <> TRUNC(se.amount * 100)
                           OR se.balance_after < 0
                           OR se.balance_after * 100 <> TRUNC(se.balance_after * 100)
                           OR NOT EXISTS (SELECT 1 FROM accounts_read_model a WHERE a.id = se.account_id)
                           OR NOT (
                               (se.operation_type = 'Deposit' AND se.direction = 'Credit')
                               OR (se.operation_type = 'Transfer' AND se.direction IN ('Debit', 'Credit'))
                           )
                    ) THEN
                        RAISE EXCEPTION
                            'Cutover migration aborted: statement_entries_read_model contains invalid or orphan statement entry'
                            USING ERRCODE = '23514';
                    END IF;

                    IF EXISTS (
                        SELECT 1
                        FROM statement_entries_read_model se
                        WHERE se.operation_type = 'Transfer'
                          AND NOT EXISTS (
                              SELECT 1
                              FROM transfers_read_model tr
                              WHERE tr.id = se.operation_id
                                AND ROUND(tr.amount * 100)::bigint = ROUND(se.amount * 100)::bigint
                                AND (
                                    (se.direction = 'Debit' AND tr.source_account_id = se.account_id)
                                    OR (se.direction = 'Credit' AND tr.destination_account_id = se.account_id)
                                )
                          )
                    ) THEN
                        RAISE EXCEPTION
                            'Cutover migration aborted: transfer statement entry does not match transfers_read_model'
                            USING ERRCODE = '23514';
                    END IF;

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

                    FOR dep_rec IN
                        SELECT se.operation_id, se.account_id, se.amount, se.occurred_on
                        FROM statement_entries_read_model se
                        WHERE se.operation_type = 'Deposit'
                          AND NOT EXISTS (
                              SELECT 1
                              FROM journal_entries je
                              WHERE je.operation_type = 'Deposit'
                                AND je.operation_id = se.operation_id
                          )
                    LOOP
                        SELECT la.id INTO cust_ledger_id
                        FROM ledger_accounts la
                        WHERE la.banking_account_id = dep_rec.account_id
                          AND la.account_type = 'Liability';

                        entry_id := gen_random_uuid();
                        INSERT INTO journal_entries (id, operation_type, operation_id, currency, occurred_on)
                        VALUES (entry_id, 'Deposit', dep_rec.operation_id, 'USD', dep_rec.occurred_on);

                        INSERT INTO journal_postings (id, journal_entry_id, ledger_account_id, direction, amount_minor_units, currency)
                        VALUES
                            (gen_random_uuid(), entry_id, '00000000-0000-0000-0000-000000000001', 'Debit', ROUND(dep_rec.amount * 100)::bigint, 'USD'),
                            (gen_random_uuid(), entry_id, cust_ledger_id, 'Credit', ROUND(dep_rec.amount * 100)::bigint, 'USD');
                    END LOOP;

                    FOR tr_rec IN
                        SELECT tr.id, tr.source_account_id, tr.destination_account_id, tr.amount, tr.occurred_on
                        FROM transfers_read_model tr
                        WHERE NOT EXISTS (
                            SELECT 1
                            FROM journal_entries je
                            WHERE je.operation_type = 'Transfer'
                              AND je.operation_id = tr.id
                        )
                    LOOP
                        SELECT la.id INTO source_ledger_id
                        FROM ledger_accounts la
                        WHERE la.banking_account_id = tr_rec.source_account_id
                          AND la.account_type = 'Liability';

                        SELECT la.id INTO dest_ledger_id
                        FROM ledger_accounts la
                        WHERE la.banking_account_id = tr_rec.destination_account_id
                          AND la.account_type = 'Liability';

                        entry_id := gen_random_uuid();
                        INSERT INTO journal_entries (id, operation_type, operation_id, currency, occurred_on)
                        VALUES (entry_id, 'Transfer', tr_rec.id, 'USD', tr_rec.occurred_on);

                        INSERT INTO journal_postings (id, journal_entry_id, ledger_account_id, direction, amount_minor_units, currency)
                        VALUES
                            (gen_random_uuid(), entry_id, source_ledger_id, 'Debit', ROUND(tr_rec.amount * 100)::bigint, 'USD'),
                            (gen_random_uuid(), entry_id, dest_ledger_id, 'Credit', ROUND(tr_rec.amount * 100)::bigint, 'USD');
                    END LOOP;

                    FOR acct IN
                        SELECT a.id, a.owner_user_id, a.status, a.balance, a.version, a.created_at, la.id AS ledger_account_id
                        FROM accounts_read_model a
                        JOIN ledger_accounts la
                          ON la.banking_account_id = a.id
                         AND la.account_type = 'Liability'
                    LOOP
                        expected_version := 0;
                        stream_balance_minor := 0;
                        stream_status := NULL;
                        stream_deposit_minor := 0;
                        stream_debit_minor := 0;
                        stream_credit_minor := 0;

                        FOR ev IN
                            SELECT es.aggregate_version, es.event_type, es.payload
                            FROM event_store es
                            WHERE es.aggregate_id = acct.id
                              AND es.aggregate_type = 'Account'
                            ORDER BY es.aggregate_version ASC
                        LOOP
                            expected_version := expected_version + 1;
                            IF ev.aggregate_version <> expected_version THEN
                                RAISE EXCEPTION
                                    'Cutover migration aborted: account % has non-contiguous event_store version % (expected %)',
                                    acct.id, ev.aggregate_version, expected_version
                                    USING ERRCODE = '23514';
                            END IF;

                            IF ev.aggregate_version = 1 THEN
                                IF ev.event_type NOT LIKE 'Banking.Domain.Accounts.Events.AccountOpened%' THEN
                                    RAISE EXCEPTION
                                        'Cutover migration aborted: account % first event is not AccountOpened',
                                        acct.id
                                        USING ERRCODE = '23514';
                                END IF;

                                init_balance := COALESCE((ev.payload->'initialBalance'->>'amount')::numeric, -1);
                                IF (ev.payload->'accountId'->>'value')::uuid IS DISTINCT FROM acct.id
                                   OR (ev.payload->'ownerUserId'->>'value')::uuid IS DISTINCT FROM acct.owner_user_id
                                   OR init_balance <> 0 THEN
                                    RAISE EXCEPTION
                                        'Cutover migration aborted: account % AccountOpened payload does not match projection',
                                        acct.id
                                        USING ERRCODE = '23514';
                                END IF;

                                stream_balance_minor := 0;
                                stream_status := 'Active';
                            ELSIF ev.event_type LIKE 'Banking.Domain.Accounts.Events.MoneyDeposited%' THEN
                                IF stream_status <> 'Active' THEN
                                    RAISE EXCEPTION
                                        'Cutover migration aborted: account % deposited while inactive in event_store',
                                        acct.id
                                        USING ERRCODE = '23514';
                                END IF;

                                ev_amount := (ev.payload->'amount'->>'amount')::numeric;
                                ev_balance_after := (ev.payload->'balanceAfter'->>'amount')::numeric;
                                IF ev_amount IS NULL OR ev_amount <= 0 OR ev_amount * 100 <> TRUNC(ev_amount * 100)
                                   OR ev_balance_after IS NULL OR ev_balance_after * 100 <> TRUNC(ev_balance_after * 100) THEN
                                    RAISE EXCEPTION
                                        'Cutover migration aborted: account % has invalid MoneyDeposited payload',
                                        acct.id
                                        USING ERRCODE = '23514';
                                END IF;

                                stream_balance_minor := stream_balance_minor + ROUND(ev_amount * 100)::bigint;
                                stream_deposit_minor := stream_deposit_minor + ROUND(ev_amount * 100)::bigint;

                                IF ROUND(ev_balance_after * 100)::bigint <> stream_balance_minor THEN
                                    RAISE EXCEPTION
                                        'Cutover migration aborted: account % MoneyDeposited balanceAfter mismatch in event_store',
                                        acct.id
                                        USING ERRCODE = '23514';
                                END IF;
                            ELSIF ev.event_type LIKE 'Banking.Domain.Accounts.Events.AccountDebited%' THEN
                                IF stream_status <> 'Active' THEN
                                    RAISE EXCEPTION
                                        'Cutover migration aborted: account % debited while inactive in event_store',
                                        acct.id
                                        USING ERRCODE = '23514';
                                END IF;

                                ev_amount := (ev.payload->'amount'->>'amount')::numeric;
                                ev_balance_after := (ev.payload->'balanceAfter'->>'amount')::numeric;
                                IF ev_amount IS NULL OR ev_amount <= 0 OR ev_amount * 100 <> TRUNC(ev_amount * 100)
                                   OR ev_balance_after IS NULL OR ev_balance_after * 100 <> TRUNC(ev_balance_after * 100) THEN
                                    RAISE EXCEPTION
                                        'Cutover migration aborted: account % has invalid AccountDebited payload',
                                        acct.id
                                        USING ERRCODE = '23514';
                                END IF;

                                stream_balance_minor := stream_balance_minor - ROUND(ev_amount * 100)::bigint;
                                stream_debit_minor := stream_debit_minor + ROUND(ev_amount * 100)::bigint;

                                IF stream_balance_minor < 0 OR ROUND(ev_balance_after * 100)::bigint <> stream_balance_minor THEN
                                    RAISE EXCEPTION
                                        'Cutover migration aborted: account % AccountDebited balanceAfter mismatch in event_store',
                                        acct.id
                                        USING ERRCODE = '23514';
                                END IF;
                            ELSIF ev.event_type LIKE 'Banking.Domain.Accounts.Events.AccountCredited%' THEN
                                IF stream_status <> 'Active' THEN
                                    RAISE EXCEPTION
                                        'Cutover migration aborted: account % credited while inactive in event_store',
                                        acct.id
                                        USING ERRCODE = '23514';
                                END IF;

                                ev_amount := (ev.payload->'amount'->>'amount')::numeric;
                                ev_balance_after := (ev.payload->'balanceAfter'->>'amount')::numeric;
                                IF ev_amount IS NULL OR ev_amount <= 0 OR ev_amount * 100 <> TRUNC(ev_amount * 100)
                                   OR ev_balance_after IS NULL OR ev_balance_after * 100 <> TRUNC(ev_balance_after * 100) THEN
                                    RAISE EXCEPTION
                                        'Cutover migration aborted: account % has invalid AccountCredited payload',
                                        acct.id
                                        USING ERRCODE = '23514';
                                END IF;

                                stream_balance_minor := stream_balance_minor + ROUND(ev_amount * 100)::bigint;
                                stream_credit_minor := stream_credit_minor + ROUND(ev_amount * 100)::bigint;

                                IF ROUND(ev_balance_after * 100)::bigint <> stream_balance_minor THEN
                                    RAISE EXCEPTION
                                        'Cutover migration aborted: account % AccountCredited balanceAfter mismatch in event_store',
                                        acct.id
                                        USING ERRCODE = '23514';
                                END IF;
                            ELSIF ev.event_type LIKE 'Banking.Domain.Accounts.Events.TransferCompleted%' THEN
                                ev_balance_after := (ev.payload->'sourceBalanceAfter'->>'amount')::numeric;
                                IF (ev.payload->'sourceAccountId'->>'value')::uuid IS DISTINCT FROM acct.id
                                   OR ev_balance_after IS NULL
                                   OR ROUND(ev_balance_after * 100)::bigint <> stream_balance_minor THEN
                                    RAISE EXCEPTION
                                        'Cutover migration aborted: account % TransferCompleted payload mismatch in event_store',
                                        acct.id
                                        USING ERRCODE = '23514';
                                END IF;
                            ELSIF ev.event_type LIKE 'Banking.Domain.Accounts.Events.AccountActivated%' THEN
                                stream_status := 'Active';
                            ELSIF ev.event_type LIKE 'Banking.Domain.Accounts.Events.AccountDeactivated%' THEN
                                stream_status := 'Inactive';
                            ELSE
                                RAISE EXCEPTION
                                    'Cutover migration aborted: account % has unsupported event_type % in event_store',
                                    acct.id, ev.event_type
                                    USING ERRCODE = '23514';
                            END IF;
                        END LOOP;

                        IF expected_version = 0
                           OR expected_version <> acct.version
                           OR stream_status IS DISTINCT FROM acct.status
                           OR stream_balance_minor <> ROUND(acct.balance * 100)::bigint THEN
                            RAISE EXCEPTION
                                'Cutover migration aborted: account % projection (balance=%, version=%, status=%) does not match authoritative event_store (balance_minor=%, version=%, status=%)',
                                acct.id, acct.balance, acct.version, acct.status, stream_balance_minor, expected_version, stream_status
                                USING ERRCODE = '23514';
                        END IF;

                        SELECT COALESCE(SUM(ROUND(tr.amount * 100)::bigint), 0)
                        INTO transfer_debit_minor
                        FROM transfers_read_model tr
                        WHERE tr.source_account_id = acct.id;

                        SELECT COALESCE(SUM(ROUND(tr.amount * 100)::bigint), 0)
                        INTO transfer_credit_minor
                        FROM transfers_read_model tr
                        WHERE tr.destination_account_id = acct.id;

                        IF transfer_debit_minor <> stream_debit_minor
                           OR transfer_credit_minor <> stream_credit_minor THEN
                            RAISE EXCEPTION
                                'Cutover migration aborted: account % transfers_read_model totals (debit=%, credit=%) do not match event_store (debit=%, credit=%)',
                                acct.id, transfer_debit_minor, transfer_credit_minor, stream_debit_minor, stream_credit_minor
                                USING ERRCODE = '23514';
                        END IF;

                        IF EXISTS (
                            SELECT 1
                            FROM statement_entries_read_model se
                            WHERE se.account_id = acct.id
                              AND se.operation_type = 'Deposit'
                              AND NOT EXISTS (
                                  SELECT 1
                                  FROM event_store es
                                  WHERE es.aggregate_id = acct.id
                                    AND es.aggregate_type = 'Account'
                                    AND es.event_type LIKE 'Banking.Domain.Accounts.Events.MoneyDeposited%'
                                    AND ROUND(((es.payload->'amount'->>'amount')::numeric) * 100)::bigint = ROUND(se.amount * 100)::bigint
                                    AND ROUND(((es.payload->'balanceAfter'->>'amount')::numeric) * 100)::bigint = ROUND(se.balance_after * 100)::bigint
                              )
                        ) THEN
                            RAISE EXCEPTION
                                'Cutover migration aborted: account % has a Deposit statement entry not backed by event_store',
                                acct.id
                                USING ERRCODE = '23514';
                        END IF;

                        SELECT COALESCE(SUM(ROUND(se.amount * 100)::bigint), 0)
                        INTO deposit_statement_minor
                        FROM statement_entries_read_model se
                        WHERE se.account_id = acct.id
                          AND se.operation_type = 'Deposit';

                        IF deposit_statement_minor > stream_deposit_minor THEN
                            RAISE EXCEPTION
                                'Cutover migration aborted: account % Deposit statement entries exceed event_store deposits',
                                acct.id
                                USING ERRCODE = '23514';
                        END IF;

                        unrecorded_deposit_minor := stream_deposit_minor - deposit_statement_minor;

                        SELECT COALESCE(
                            SUM(
                                CASE
                                    WHEN jp.direction = 'Credit' THEN jp.amount_minor_units
                                    ELSE -jp.amount_minor_units
                                END),
                            0)
                        INTO current_ledger_minor
                        FROM journal_postings jp
                        WHERE jp.ledger_account_id = acct.ledger_account_id;

                        delta_minor_units := ROUND(acct.balance * 100)::bigint - current_ledger_minor;

                        IF delta_minor_units > 0 AND delta_minor_units = unrecorded_deposit_minor THEN
                            entry_id := gen_random_uuid();

                            INSERT INTO journal_entries (id, operation_type, operation_id, currency, occurred_on)
                            VALUES (entry_id, 'OpeningBalance', acct.id, 'USD', acct.created_at);

                            INSERT INTO journal_postings (id, journal_entry_id, ledger_account_id, direction, amount_minor_units, currency)
                            VALUES
                                (gen_random_uuid(), entry_id, '00000000-0000-0000-0000-000000000001', 'Debit', delta_minor_units, 'USD'),
                                (gen_random_uuid(), entry_id, acct.ledger_account_id, 'Credit', delta_minor_units, 'USD');
                        ELSIF delta_minor_units <> 0 THEN
                            RAISE EXCEPTION
                                'Cutover migration aborted: account % ledger postings disagree with authoritative history (delta=% minor units, unrecorded_deposit=% minor units)',
                                acct.id, delta_minor_units, unrecorded_deposit_minor
                                USING ERRCODE = '23514';
                        END IF;
                    END LOOP;
                END;
                $$;

                SELECT ledger_reconcile_cutover_balances();

                ALTER TABLE accounts_read_model
                DROP CONSTRAINT IF EXISTS ck_accounts_read_model_non_negative_balance;
                """);

            migrationBuilder.AddCheckConstraint(
                name: "ck_accounts_read_model_non_negative_balance",
                table: "accounts_read_model",
                sql: "balance >= 0");

            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION ledger_assert_customer_account_reconciled(target_banking_account_id uuid)
                RETURNS void
                LANGUAGE plpgsql
                AS $$
                DECLARE
                    current_balance numeric(18,2);
                    customer_ledger_account_id uuid;
                    expected_minor_units bigint;
                    ledger_minor_units bigint;
                BEGIN
                    SELECT a.balance
                    INTO current_balance
                    FROM accounts_read_model a
                    WHERE a.id = target_banking_account_id;

                    IF current_balance IS NULL THEN
                        RAISE EXCEPTION
                            'Banking account % does not exist in accounts_read_model', target_banking_account_id
                            USING ERRCODE = '23514';
                    END IF;

                    IF current_balance < 0 OR current_balance * 100 <> TRUNC(current_balance * 100) THEN
                        RAISE EXCEPTION
                            'Account % has an invalid balance %', target_banking_account_id, current_balance
                            USING ERRCODE = '23514';
                    END IF;

                    SELECT la.id
                    INTO customer_ledger_account_id
                    FROM ledger_accounts la
                    WHERE la.banking_account_id = target_banking_account_id
                      AND la.account_type = 'Liability'
                      AND la.currency = 'USD';

                    IF customer_ledger_account_id IS NULL THEN
                        RAISE EXCEPTION
                            'Banking account % is missing its Liability ledger account mapping', target_banking_account_id
                            USING ERRCODE = '23514';
                    END IF;

                    expected_minor_units := ROUND(current_balance * 100)::bigint;

                    SELECT COALESCE(
                        SUM(
                            CASE
                                WHEN jp.direction = 'Credit' THEN jp.amount_minor_units
                                ELSE -jp.amount_minor_units
                            END),
                        0)
                    INTO ledger_minor_units
                    FROM journal_postings jp
                    WHERE jp.ledger_account_id = customer_ledger_account_id;

                    IF ledger_minor_units <> expected_minor_units THEN
                        RAISE EXCEPTION
                            'Account % balance (% minor units) does not reconcile with ledger postings (% minor units)',
                            target_banking_account_id, expected_minor_units, ledger_minor_units
                            USING ERRCODE = '23514';
                    END IF;
                END;
                $$;

                CREATE OR REPLACE FUNCTION ledger_check_journal_balance()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $$
                DECLARE
                    target_id uuid;
                    entry_xact_status text;
                    entry_operation_type text;
                    entry_operation_id uuid;
                    debit_total numeric;
                    credit_total numeric;
                    posting_count bigint;
                    distinct_account_count bigint;
                    affected_banking_account_id uuid;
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
                            'Journal % is incomplete, has an invalid posting count, or is unbalanced', target_id
                            USING ERRCODE = '23514';
                    END IF;

                    SELECT je.operation_type, je.operation_id
                    INTO entry_operation_type, entry_operation_id
                    FROM journal_entries je
                    WHERE je.id = target_id;

                    IF entry_operation_type = 'Deposit' THEN
                        IF NOT EXISTS (
                            SELECT 1
                            FROM statement_entries_read_model se
                            JOIN journal_postings debit_posting
                              ON debit_posting.journal_entry_id = target_id
                             AND debit_posting.direction = 'Debit'
                             AND debit_posting.amount_minor_units = ROUND(se.amount * 100)::bigint
                            JOIN ledger_accounts clearing_account
                              ON clearing_account.id = debit_posting.ledger_account_id
                             AND clearing_account.account_type = 'Asset'
                            JOIN journal_postings credit_posting
                              ON credit_posting.journal_entry_id = target_id
                             AND credit_posting.direction = 'Credit'
                             AND credit_posting.amount_minor_units = ROUND(se.amount * 100)::bigint
                            JOIN ledger_accounts customer_account
                              ON customer_account.id = credit_posting.ledger_account_id
                             AND customer_account.banking_account_id = se.account_id
                             AND customer_account.account_type = 'Liability'
                            WHERE se.operation_type = 'Deposit'
                              AND se.operation_id = entry_operation_id
                              AND se.direction = 'Credit'
                        ) THEN
                            RAISE EXCEPTION
                                'Deposit journal % (operation %) is missing its backing deposit statement entry or required Asset/Liability posting structure',
                                target_id, entry_operation_id
                                USING ERRCODE = '23514';
                        END IF;
                    ELSIF entry_operation_type = 'Transfer' THEN
                        IF NOT EXISTS (
                            SELECT 1
                            FROM transfers_read_model tr
                            JOIN journal_postings debit_posting
                              ON debit_posting.journal_entry_id = target_id
                             AND debit_posting.direction = 'Debit'
                             AND debit_posting.amount_minor_units = ROUND(tr.amount * 100)::bigint
                            JOIN ledger_accounts source_account
                              ON source_account.id = debit_posting.ledger_account_id
                             AND source_account.banking_account_id = tr.source_account_id
                             AND source_account.account_type = 'Liability'
                            JOIN journal_postings credit_posting
                              ON credit_posting.journal_entry_id = target_id
                             AND credit_posting.direction = 'Credit'
                             AND credit_posting.amount_minor_units = ROUND(tr.amount * 100)::bigint
                            JOIN ledger_accounts destination_account
                              ON destination_account.id = credit_posting.ledger_account_id
                             AND destination_account.banking_account_id = tr.destination_account_id
                             AND destination_account.account_type = 'Liability'
                            WHERE tr.id = entry_operation_id
                        ) THEN
                            RAISE EXCEPTION
                                'Transfer journal % (operation %) is missing its backing transfer record or required source/destination Liability posting structure',
                                target_id, entry_operation_id
                                USING ERRCODE = '23514';
                        END IF;
                    ELSIF entry_operation_type = 'OpeningBalance' THEN
                        IF NOT EXISTS (
                            SELECT 1
                            FROM accounts_read_model a
                            JOIN journal_postings debit_posting
                              ON debit_posting.journal_entry_id = target_id
                             AND debit_posting.direction = 'Debit'
                            JOIN ledger_accounts clearing_account
                              ON clearing_account.id = debit_posting.ledger_account_id
                             AND clearing_account.account_type = 'Asset'
                            JOIN journal_postings credit_posting
                              ON credit_posting.journal_entry_id = target_id
                             AND credit_posting.direction = 'Credit'
                             AND credit_posting.amount_minor_units = debit_posting.amount_minor_units
                            JOIN ledger_accounts customer_account
                              ON customer_account.id = credit_posting.ledger_account_id
                             AND customer_account.banking_account_id = a.id
                             AND customer_account.account_type = 'Liability'
                            WHERE a.id = entry_operation_id
                        ) THEN
                            RAISE EXCEPTION
                                'OpeningBalance journal % (operation %) is missing its backing account or required Asset/Liability posting structure',
                                target_id, entry_operation_id
                                USING ERRCODE = '23514';
                        END IF;
                    ELSE
                        RAISE EXCEPTION
                            'Unsupported journal operation_type % on journal %',
                            entry_operation_type, target_id
                            USING ERRCODE = '23514';
                    END IF;

                    FOR affected_banking_account_id IN
                        SELECT DISTINCT la.banking_account_id
                        FROM journal_postings jp
                        JOIN ledger_accounts la ON la.id = jp.ledger_account_id
                        WHERE jp.journal_entry_id = target_id
                          AND la.banking_account_id IS NOT NULL
                    LOOP
                        PERFORM ledger_assert_customer_account_reconciled(affected_banking_account_id);
                    END LOOP;

                    RETURN NULL;
                END;
                $$;

                CREATE OR REPLACE FUNCTION ledger_check_transfer_journal()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $$
                DECLARE
                    expected_minor_units bigint;
                BEGIN
                    expected_minor_units := ROUND(NEW.amount * 100)::bigint;

                    IF NOT EXISTS (
                        SELECT 1
                        FROM journal_entries je
                        JOIN journal_postings debit_posting
                          ON debit_posting.journal_entry_id = je.id
                         AND debit_posting.direction = 'Debit'
                         AND debit_posting.amount_minor_units = expected_minor_units
                        JOIN ledger_accounts source_account
                          ON source_account.id = debit_posting.ledger_account_id
                         AND source_account.banking_account_id = NEW.source_account_id
                         AND source_account.account_type = 'Liability'
                        JOIN journal_postings credit_posting
                          ON credit_posting.journal_entry_id = je.id
                         AND credit_posting.direction = 'Credit'
                         AND credit_posting.amount_minor_units = expected_minor_units
                        JOIN ledger_accounts destination_account
                          ON destination_account.id = credit_posting.ledger_account_id
                         AND destination_account.banking_account_id = NEW.destination_account_id
                         AND destination_account.account_type = 'Liability'
                        WHERE je.operation_type = 'Transfer'
                          AND je.operation_id = NEW.id
                          AND (SELECT COUNT(*) FROM journal_postings jp WHERE jp.journal_entry_id = je.id) = 2
                    ) THEN
                        RAISE EXCEPTION
                            'Transfer operation % from % to % is missing a balanced double-entry journal',
                            NEW.id, NEW.source_account_id, NEW.destination_account_id
                            USING ERRCODE = '23514';
                    END IF;

                    RETURN NULL;
                END;
                $$;

                DROP TRIGGER IF EXISTS ledger_transfer_reconciliation_guard ON transfers_read_model;
                CREATE CONSTRAINT TRIGGER ledger_transfer_reconciliation_guard
                AFTER INSERT ON transfers_read_model
                DEFERRABLE INITIALLY DEFERRED
                FOR EACH ROW
                EXECUTE FUNCTION ledger_check_transfer_journal();

                CREATE OR REPLACE FUNCTION ledger_check_customer_balance_reconciliation()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $$
                BEGIN
                    PERFORM ledger_assert_customer_account_reconciled(NEW.id);
                    RETURN NULL;
                END;
                $$;

                DROP TRIGGER IF EXISTS ledger_account_balance_reconciliation_guard ON accounts_read_model;
                CREATE CONSTRAINT TRIGGER ledger_account_balance_reconciliation_guard
                AFTER INSERT OR UPDATE ON accounts_read_model
                DEFERRABLE INITIALLY DEFERRED
                FOR EACH ROW
                EXECUTE FUNCTION ledger_check_customer_balance_reconciliation();

                CREATE OR REPLACE FUNCTION ledger_reject_account_projection_delete()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $$
                BEGIN
                    RAISE EXCEPTION
                        'Customer account projection % cannot be deleted once created', OLD.id
                        USING ERRCODE = '23514';
                END;
                $$;

                DROP TRIGGER IF EXISTS ledger_accounts_read_model_no_delete ON accounts_read_model;
                CREATE TRIGGER ledger_accounts_read_model_no_delete
                BEFORE DELETE ON accounts_read_model
                FOR EACH ROW
                EXECUTE FUNCTION ledger_reject_account_projection_delete();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS ledger_accounts_read_model_no_delete ON accounts_read_model;
                DROP FUNCTION IF EXISTS ledger_reject_account_projection_delete();

                DROP TRIGGER IF EXISTS ledger_account_balance_reconciliation_guard ON accounts_read_model;
                DROP FUNCTION IF EXISTS ledger_check_customer_balance_reconciliation();

                DROP TRIGGER IF EXISTS ledger_transfer_reconciliation_guard ON transfers_read_model;
                DROP FUNCTION IF EXISTS ledger_check_transfer_journal();

                DROP FUNCTION IF EXISTS ledger_assert_customer_account_reconciled(uuid);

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
                """);

            migrationBuilder.DropCheckConstraint(
                name: "ck_accounts_read_model_non_negative_balance",
                table: "accounts_read_model");

            migrationBuilder.Sql("""
                DROP FUNCTION IF EXISTS ledger_reconcile_cutover_balances();
                """);
        }
    }
}
