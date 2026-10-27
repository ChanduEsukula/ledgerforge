# LedgerForge Double-Entry Ledger Integration Plan

**Date:** October 21, 2026
**Prerequisite Audit:** [ledgerforge-current-state-audit.md](../../docs/research/ledgerforge-current-state-audit.md)
**Prerequisite Design Doc:** [double-entry-ledger-design.md](../../docs/engineering/double-entry-ledger-design.md)
**Target Branch Baseline:** `feat/double-entry-ledger` (`f09f370`)
**Scope Constraints:** Modular monolith only; no microservices; no AI; preserve all existing public HTTP API request/response contracts; no application source code modified by this plan.

---

## Executive Context & Architectural Problem Statement

As established in [ledgerforge-current-state-audit.md](../../docs/research/ledgerforge-current-state-audit.md), commits `67cc062`, `b3e1bd1`, and `f09f370` added a well-structured double-entry foundation:

- **Domain types** in [Banking.Domain/Ledger](../../src/Banking.Domain/Ledger): [`LedgerAccount`](../../src/Banking.Domain/Ledger/LedgerAccount.cs), [`LedgerAccountType`](../../src/Banking.Domain/Ledger/LedgerAccountType.cs), [`JournalEntry`](../../src/Banking.Domain/Ledger/JournalEntry.cs), [`JournalPosting`](../../src/Banking.Domain/Ledger/JournalPosting.cs), [`PostingDirection`](../../src/Banking.Domain/Ledger/PostingDirection.cs), and [`UsdMinorUnits`](../../src/Banking.Domain/Ledger/UsdMinorUnits.cs).
- **EF Core persistence types** in [Banking.Infrastructure/Ledger](../../src/Banking.Infrastructure/Ledger): [`LedgerAccountRecord`](../../src/Banking.Infrastructure/Ledger/LedgerAccountRecord.cs), [`JournalEntryRecord`](../../src/Banking.Infrastructure/Ledger/JournalEntryRecord.cs), and [`JournalPostingRecord`](../../src/Banking.Infrastructure/Ledger/JournalPostingRecord.cs), exposed on [`BankingDbContext`](../../src/Banking.Infrastructure/Persistence/BankingDbContext.cs#L37-L41).
- **PostgreSQL schema & triggers** in [`20261019185948_AddDoubleEntryLedger.cs`](../../src/Banking.Infrastructure/Persistence/Migrations/20261019185948_AddDoubleEntryLedger.cs): `ledger_accounts`, `journal_entries`, and `journal_postings` tables with `CHECK` constraints, unique indexes, `DEFERRABLE INITIALLY DEFERRED` balance triggers (`ledger_entry_balance_guard`, `ledger_posting_balance_guard`), and `BEFORE UPDATE OR DELETE` immutability triggers (`ledger_entries_immutable`, `ledger_postings_immutable`, `ledger_accounts_immutable`).

However, **none of the live application services (`AccountService`, `DepositService`, `TransferService`, `PixService`, `DemoSessionService`) read or write these tables**. Furthermore, integrating them safely requires resolving specific interactions with existing EF Core `SaveChangesAsync` calls, `ProjectionSaveInterceptor` test harnesses, fractional-cent handling in `Money`, and clearing account provisioning.

---

## 1. Account Opening and Ledger-Account Mapping

### 1.1 Current State (VERIFIED FACT)
In [`AccountService.OpenAsync`](../../src/Banking.Infrastructure/Accounts/AccountService.cs#L19-L54):
1. `Account.Open(AccountId.New(), new UserId(command.OwnerUserId))` raises `AccountOpened`.
2. If `dbContext.Database.CurrentTransaction is null`, `OpenAsync` begins an explicit `IsolationLevel.ReadCommitted` transaction (if called from [`DemoSessionService.ProvisionAsync`](../../src/Banking.Infrastructure/Demo/DemoSessionService.cs#L60-L61), it joins the caller-owned transaction).
3. `eventStore.AppendAsync(...)` inserts the `AccountOpened` row into `event_store` and calls `dbContext.SaveChangesAsync()` ([`PostgresEventStore.cs:79`](../../src/Banking.Infrastructure/Persistence/EventStore/PostgresEventStore.cs#L79)).
4. `dbContext.AccountsReadModel.Add(readModel)` stages the projection row and calls `dbContext.SaveChangesAsync()` ([`AccountService.cs:44-45`](../../src/Banking.Infrastructure/Accounts/AccountService.cs#L44-L45)).

### 1.2 Target Design for Account Mapping
Every customer banking account represents an obligation of the bank/platform to the customer and is therefore modeled as a **`Liability`** account in the general ledger ([`double-entry-ledger-design.md:10-13`](../../docs/engineering/double-entry-ledger-design.md#L10-L13)):
- **Domain construction:** Call `LedgerAccount.ForCustomer(Guid.NewGuid(), account.Id.Value)` ([`LedgerAccount.cs:25-35`](../../src/Banking.Domain/Ledger/LedgerAccount.cs#L25-L35)), which enforces `AccountType = LedgerAccountType.Liability`, `Currency = "USD"`, and non-empty GUIDs.
- **Persistence staging:** Stage a `LedgerAccountRecord` in `dbContext.LedgerAccounts` in the **same `SaveChangesAsync` call** as `dbContext.AccountsReadModel.Add(readModel)` inside `AccountService.OpenAsync`:
  ```csharp
  var ledgerAccount = LedgerAccount.ForCustomer(Guid.NewGuid(), account.Id.Value);
  dbContext.LedgerAccounts.Add(new LedgerAccountRecord
  {
      Id = ledgerAccount.Id,
      BankingAccountId = ledgerAccount.BankingAccountId,
      AccountType = ledgerAccount.AccountType.ToString(),
      Currency = ledgerAccount.Currency,
      CreatedAt = account.CreatedAt
  });
  ```
- **Why staging with `AccountsReadModel` matters for existing tests:** [`AccountAtomicityTests.should_rollback_open_event_when_projection_save_fails`](../../tests/Banking.IntegrationTests/AccountAtomicityTests.cs#L17-L31) uses [`ProjectionSaveInterceptor`](../../tests/Banking.IntegrationTests/Support/PersistenceTestScope.cs#L27-L52), which intercepts `SavingChangesAsync` when `ChangeTracker.Entries<AccountReadModel>()` is `Added` or `Modified`. Staging `LedgerAccountRecord` alongside `AccountReadModel` ensures that if the projection save fails and rolls back the transaction, `event_store`, `accounts_read_model`, and `ledger_accounts` all roll back together to 0 rows.
- **Database constraints satisfied:**
  - `ck_ledger_accounts_type`: `account_type IN ('Asset', 'Liability')` $\rightarrow$ `'Liability'`.
  - `ck_ledger_accounts_currency`: `currency = 'USD'`.
  - `ck_ledger_accounts_mapping`: `(account_type = 'Liability' AND banking_account_id IS NOT NULL)` $\rightarrow$ satisfied.
  - `IX_ledger_accounts_banking_account_id` (`UNIQUE`): guarantees a strict 1:1 mapping between `accounts_read_model.id` and `ledger_accounts.banking_account_id`.
- **No initial journal entry on account open:** Because new accounts open with `Money.Zero` (`$0.00`), and `ck_journal_postings_positive` requires `amount_minor_units > 0`, opening an account creates the `ledger_accounts` row only, with zero `journal_entries`.

---

## 2. Deposits and Balancing Counterparty Accounts

### 2.1 Accounting Treatment of a Deposit
Under double-entry accounting, a customer deposit increases the bank's cash/settlement assets (Debit Asset) and increases the bank's deposit liability to the customer (Credit Liability) ([`double-entry-ledger-design.md:33-37`](../../docs/engineering/double-entry-ledger-design.md#L33-L37)):

| Leg | Ledger Account | Account Classification | Direction | Normal Balance Effect | Amount (`bigint` minor units) |
|---|---|---|---|---|---|
| 1 | Simulated USD Cash-Clearing Account (`banking_account_id = NULL`) | `Asset` | `Debit` | Increases Asset ($+$) | `UsdMinorUnits.FromDecimal(amount.Amount)` |
| 2 | Customer Ledger Account (`banking_account_id = command.AccountId`) | `Liability` | `Credit` | Increases Liability ($+$) | `UsdMinorUnits.FromDecimal(amount.Amount)` |

### 2.2 Simulated Cash-Clearing Asset Account Provisioning
- **Schema rule:** [`20261019185948_AddDoubleEntryLedger.cs:45`](../../src/Banking.Infrastructure/Persistence/Migrations/20261019185948_AddDoubleEntryLedger.cs#L45) enforces `(account_type = 'Asset' AND banking_account_id IS NULL)`. Note that in PostgreSQL, `UNIQUE (banking_account_id)` (`NULLS DISTINCT` by default) permits multiple `Asset` rows with `banking_account_id IS NULL` unless constrained otherwise.
- **Deterministic well-known ID:** Define a single well-known constant `Guid` in `Banking.Domain.Ledger.LedgerAccount` (or `LedgerConstants`), e.g., `SimulatedUsdClearingAccountId = Guid.Parse("00000000-0000-0000-0000-000000000001")`.
- **Idempotent provisioning:** Both via an additive EF Core migration (`INSERT INTO ledger_accounts (id, banking_account_id, account_type, currency, created_at) VALUES ('00000000-0000-0000-0000-000000000001', NULL, 'Asset', 'USD', NOW()) ON CONFLICT (id) DO NOTHING`) **and** as a defensive `INSERT ... ON CONFLICT (id) DO NOTHING` (or lookup) inside the ledger posting service so that even if a test truncates tables, the clearing account is guaranteed to exist without race conditions.

### 2.3 Preserving `DepositResponse` While Establishing a Durable `OperationId`
- **Current gap ([`DepositService.cs:120-149`](../../src/Banking.Infrastructure/Deposits/DepositService.cs#L120-L149)):** `DepositResponse` does not include an `OperationId` (`record DepositResponse(Guid AccountId, decimal Amount, decimal BalanceAfter, string Description, DateTimeOffset OccurredOn)`). Currently, `DepositService` generates an inline `OperationId = Guid.NewGuid()` when constructing `StatementEntryReadModel` (line 142) and discards it.
- **Integration rule:** Generate `var depositOperationId = Guid.NewGuid();` once inside `DepositService.DepositAsync` and use that **exact same `depositOperationId`** for:
  1. `StatementEntryReadModel.OperationId = depositOperationId`
  2. `JournalEntryRecord.OperationType = "Deposit"` and `JournalEntryRecord.OperationId = depositOperationId`
- This preserves the public `DepositResponse` JSON contract 100% unchanged while linking `statement_entries_read_model.operation_id` and `journal_entries.operation_id` 1:1 for deterministic reconciliation.

---

## 3. Internal Transfers and Balanced Journal Postings

### 3.1 Accounting Treatment of an Internal Transfer
When Customer A (`SourceAccountId`) transfers funds to Customer B (`DestinationAccountId`), total bank assets do not change; instead, the bank's liability to Customer A decreases (Debit Liability) and its liability to Customer B increases (Credit Liability) ([`double-entry-ledger-design.md:28-31`](../../docs/engineering/double-entry-ledger-design.md#L28-L31)):

| Leg | Ledger Account | Account Classification | Direction | Normal Balance Effect | Amount (`bigint` minor units) |
|---|---|---|---|---|---|
| 1 | Source Customer Ledger Account (`banking_account_id = SourceAccountId`) | `Liability` | `Debit` | Decreases Liability ($-$) | `UsdMinorUnits.FromDecimal(amount.Amount)` |
| 2 | Destination Customer Ledger Account (`banking_account_id = DestinationAccountId`) | `Liability` | `Credit` | Increases Liability ($+$) | `UsdMinorUnits.FromDecimal(amount.Amount)` |

### 3.2 Journal Identity for Transfers
In [`TransferService.PostAsync`](../../src/Banking.Infrastructure/Transfers/TransferService.cs#L166-L225):
- `response.TransferId` (`Guid.NewGuid()`) is already used as:
  - `TransferReadModel.Id`
  - `StatementEntryReadModel.OperationId` (on both the Debit and Credit statement rows)
  - `TransferCompletedIntegrationEvent.TransferId`
- Reuse `OperationType = "Transfer"` and `OperationId = response.TransferId` in `journal_entries`. Because `IX_journal_entries_operation_type_operation_id` is `UNIQUE`, PostgreSQL guarantees at most one journal entry per transfer.

---

## 4. PIX Transactions and Accounting Treatment

### 4.1 Current Execution Flow (VERIFIED FACT)
In [`PixService.PayAsync`](../../src/Banking.Infrastructure/Pix/PixService.cs#L87-L193):
1. `PixService` begins a `ReadCommitted` transaction and acquires an idempotency lock under `OperationType = "PixPayment"`.
2. It resolves `destinationKey` from `pix_keys` to `pixKey.AccountId`.
3. It calls `await transferService.PostAsync(...)` ([`PixService.cs:143-152`](../../src/Banking.Infrastructure/Pix/PixService.cs#L143-L152)), which requires `dbContext.Database.CurrentTransaction is not null` and stages the event appends, account read-model updates, statement entries, `TransferReadModel`, and `TransferCompletedIntegrationEvent` without calling `SaveChangesAsync` on the outer entities.
4. `PixService` adds `PixPaymentCompletedIntegrationEvent` and the `PixPayment` `IdempotencyRecord`, then calls `await dbContext.SaveChangesAsync(cancellationToken)` and `await transaction.CommitAsync(cancellationToken)` ([`PixService.cs:189-190`](../../src/Banking.Infrastructure/Pix/PixService.cs#L189-L190)).

### 4.2 Avoiding Double-Posting in PIX
As required by [`double-entry-ledger-design.md:39-41`](../../docs/engineering/double-entry-ledger-design.md#L39-L41):
- **Rule:** PIX is an alias-resolution wrapper over an internal transfer (`TransferService.PostAsync`). Therefore, journal creation must happen **inside `TransferService.PostAsync`** (under `OperationType = "Transfer"`, `OperationId = response.TransferId`), and `PixService.PayAsync` must **not** create a second journal entry.
- **Result:** A PIX payment produces exactly **one** `journal_entries` row (`OperationType = "Transfer"`, `OperationId = response.TransferId` — which matches `PixPaymentResponse.TransferId`) and **two** `journal_postings` rows (debiting the sender's liability account and crediting the PIX recipient's liability account), committed atomically in the outer `PixService` transaction.

---

## 5. Atomic Commits Across Event Store, Read Models, Journal, Idempotency, and Outbox

### 5.1 How PostgreSQL Deferred Constraint Triggers Interact with EF Core `SaveChangesAsync`
In [`20261019185948_AddDoubleEntryLedger.cs:144-154`](../../src/Banking.Infrastructure/Persistence/Migrations/20261019185948_AddDoubleEntryLedger.cs#L144-L154):
- `ledger_entry_balance_guard` and `ledger_posting_balance_guard` are defined as `CREATE CONSTRAINT TRIGGER ... AFTER INSERT ... DEFERRABLE INITIALLY DEFERRED`.
- In PostgreSQL, an `INITIALLY DEFERRED` constraint trigger does **not** fire at the end of an individual `INSERT` statement (`SaveChangesAsync`); it fires when the enclosing SQL transaction executes **`COMMIT`** (`transaction.CommitAsync()`), unless `SET CONSTRAINTS ... IMMEDIATE` is explicitly called.
- **Critical implication:** Every write path that inserts `journal_entries` and `journal_postings` **must** execute inside an explicit database transaction (`BeginTransactionAsync`), because without an explicit transaction each statement auto-commits immediately and `INSERT INTO journal_entries` would fail `ledger_entry_balance_guard` before `INSERT INTO journal_postings` could execute!
- **Verification:** `AccountService.OpenAsync`, `DepositService.DepositAsync`, `TransferService.TransferAsync`, `PixService.PayAsync`, and `DemoSessionService.ProvisionAsync` all already open an explicit transaction before performing writes.

### 5.2 Complete Single-Transaction Write Sequence

```mermaid
sequenceDiagram
    participant Caller as API Controller
    participant Svc as DepositService / TransferService / PixService
    participant Ledger as LedgerJournalPoster (Infrastructure)
    participant DB as PostgreSQL (Single ReadCommitted Tx)

    Caller->>Svc: Execute Command (with Idempotency-Key)
    Svc->>DB: BeginTransactionAsync(ReadCommitted)
    Svc->>DB: SELECT pg_advisory_xact_lock(idempotencyLockId)
    Svc->>DB: SELECT * FROM idempotency_records
    alt Existing Idempotency Record Found
        Svc->>DB: CommitAsync() (no events, no journal rows written)
        Svc-->>Caller: Replay Stored 201 Response
    else New Execution
        Svc->>DB: SELECT * FROM accounts_read_model WHERE id IN (...) FOR UPDATE (ordered by Guid)
        Svc->>DB: Load & Append event_store (SaveChangesAsync #1 inside Tx)
        Svc->>Ledger: StageJournalAsync(operationType, operationId, postings)
        Ledger->>DB: Resolve ledger_accounts IDs & stage JournalEntryRecord + JournalPostingRecords
        Svc->>DB: Stage AccountsReadModel, StatementEntriesReadModel, TransfersReadModel, OutboxMessages, IdempotencyRecords
        Svc->>DB: SaveChangesAsync() #2 (flushes projections + journal_entries + journal_postings + outbox + idempotency)
        Svc->>DB: CommitAsync() -> Fires DEFERRABLE trigger ledger_check_journal_balance()
        DB-->>Svc: Commit Succeeded (all 6 stores committed atomically)
        Svc-->>Caller: 201 Created
    end
```

---

## 6. Concurrent Requests, Deadlock Avoidance, and Rollback Behavior

### 6.1 Lock Ordering & Contention Avoidance
1. **Customer Account Contention:**
   - `AccountLocks.AcquireAsync` already locks `accounts_read_model` rows in ascending `Guid` order (`accountIds.Distinct().Order()`) via `SELECT * FROM accounts_read_model WHERE id = {id} FOR UPDATE` ([`AccountLocks.cs:21-35`](../../src/Banking.Infrastructure/Accounts/AccountLocks.cs#L21-L35)).
2. **Foreign-Key Share Locks on `ledger_accounts` During `INSERT INTO journal_postings`:**
   - In PostgreSQL, inserting a child row into `journal_postings` acquires a lightweight `FOR KEY SHARE` lock on the referenced parent row in `ledger_accounts` (`FK_journal_postings_ledger_accounts_ledger_account_id`).
   - Because `ledger_accounts` is immutable (`ledger_accounts_immutable` trigger rejects `UPDATE` and `DELETE`), **no transaction ever acquires `FOR UPDATE` or `FOR NO KEY UPDATE` on `ledger_accounts`**.
   - `FOR KEY SHARE` locks are mutually compatible across concurrent transactions! That means **concurrent deposits do not block each other on the shared Simulated Cash-Clearing Asset row in `ledger_accounts`**, and concurrent transfers cannot deadlock on `ledger_accounts` foreign-key checks.
3. **Deterministic Posting Insertion Order:**
   - Even though `FOR KEY SHARE` locks do not conflict with each other, staging `JournalPostingRecord` rows ordered by `(LedgerAccountId, Direction)` is good hygiene and guarantees deterministic row ordering in `journal_postings`.

### 6.2 Rollback Behavior Across Failure Points
Because `eventStore.AppendAsync` (`SaveChangesAsync` #1) and the projection/journal/outbox/idempotency flush (`SaveChangesAsync` #2) share one explicit `IDbContextTransaction`:
- If domain validation fails (`InsufficientFundsException`, `InactiveAccountException`, `SameAccountTransferException`, `InvalidMoneyAmountException`) $\rightarrow$ throws before `SaveChangesAsync`; transaction disposes and rolls back.
- If `SaveChangesAsync` #2 fails (e.g., `ProjectionSaveInterceptor` test failure, duplicate `(operation_type, operation_id)`, or FK violation) $\rightarrow$ uncommitted `event_store` rows from `SaveChangesAsync` #1 and all staged journal/projection rows roll back together.
- If `transaction.CommitAsync()` fails in `ledger_check_journal_balance()` (SQLSTATE `23514`) $\rightarrow$ PostgreSQL aborts the transaction and rolls back `event_store`, `accounts_read_model`, `statement_entries_read_model`, `transfers_read_model`, `outbox_messages`, `idempotency_records`, `journal_entries`, and `journal_postings`.

---

## 7. Replay and Idempotency Correctness

1. **Idempotent Replay Path:**
   - In `DepositService.DepositAsync`, `TransferService.TransferAsync`, and `PixService.PayAsync`, the idempotency lookup occurs immediately after `IdempotencyLocks.AcquireAsync` and **before** `AccountLocks.AcquireAsync`, `eventStore.LoadAsync`, or any journal staging.
   - When a duplicate request with the same `(user_id, operation_type, idempotency_key)` and matching `RequestHash` arrives (either sequentially or concurrently after waiting on `pg_advisory_xact_lock`), the service deserializes `existingRecord.ResponsePayload`, commits the read-only transaction, and returns the stored response without invoking `PostAsync` or touching `journal_entries`.
2. **Database-Level Defense-in-Depth (`IX_journal_entries_operation_type_operation_id`):**
   - Even if a bug in application code attempted to post the same `OperationId` twice, the unique index `IX_journal_entries_operation_type_operation_id` on `journal_entries(operation_type, operation_id)` rejects the duplicate insert with SQLSTATE `23505`.
3. **Fixing the Decimal Normalization Gap Identified in the Audit:**
   - As found in [ledgerforge-current-state-audit.md](../../docs/research/ledgerforge-current-state-audit.md) Section 4.2, `DepositService` and `TransferService` currently hash the raw command (`RequestHasher.Hash(command)`), whereas `PixService` normalizes `Amount.ToString("G29", CultureInfo.InvariantCulture)`.
   - Also, `Money` currently silently rounds `10.005m` to `10.00m` via `decimal.Round(amount, 2, MidpointRounding.ToEven)` ([`Money.cs:16`](../../src/Banking.Domain/ValueObjects/Money.cs#L16)), whereas `JournalPosting` ([`JournalPosting.cs:17`](../../src/Banking.Domain/Ledger/JournalPosting.cs#L17)) and `UsdMinorUnits.FromDecimal` ([`UsdMinorUnits.cs:21`](../../src/Banking.Domain/Ledger/UsdMinorUnits.cs#L21)) throw `ArgumentException` when given fractional cents (`amount != decimal.Round(amount, 2)`).
   - **Required alignment:** Reject fractional cents (`decimal.Round(amount, 2) != amount`) in `FinancialRequestValidators.cs` (or `Money.FromOperationAmount`) so API validation and `JournalPosting`/`UsdMinorUnits` agree on exact 2-decimal USD inputs.

---

## 8. Journal Immutability and Financial Reversals

### 8.1 Current Database Immutability Guarantees (VERIFIED FACT)
Migration [`20261019185948_AddDoubleEntryLedger.cs:156-180`](../../src/Banking.Infrastructure/Persistence/Migrations/20261019185948_AddDoubleEntryLedger.cs#L156-L180) installs `BEFORE UPDATE OR DELETE` triggers on `journal_entries`, `journal_postings`, and `ledger_accounts` that unconditionally raise:
> `ERROR: 23514: Ledger records are immutable; post a reversal instead`

### 8.2 Compensating Reversal Design (Phase 2 Follow-Up Slice vs. PR 1 Scope)
In accordance with [`double-entry-ledger-design.md:26,81-82`](../../docs/engineering/double-entry-ledger-design.md#L81-L82), committed journals are never edited or deleted; corrections must post a new compensating `JournalEntry` that links to the original operation and inverts every posting direction (`Debit` $\leftrightarrow$ `Credit`):
- **PR 1 Scope (Live Workflow Integration):** Wire `AccountService`, `DepositService`, `TransferService`, `PixService`, and `DemoSessionService` to post immutable journals for all forward operations, plus add a domain factory method `JournalEntry.CreateReversal(Guid reversalJournalId, JournalEntry original)` (or test-verified compensating entry pattern) that inverts each `JournalPosting` (`Debit` $\rightarrow$ `Credit`, `Credit` $\rightarrow$ `Debit`).
- **PR 2 Scope (Reversal Workflow & Schema Link):** If user-facing or admin-facing transfer/deposit reversals are added later, add an optional nullable column `reverses_journal_entry_id uuid NULL REFERENCES journal_entries(id)` (with a `UNIQUE` partial index where `reverses_journal_entry_id IS NOT NULL` so a journal can be reversed at most once) and corresponding domain events (`TransferReversed`). Keeping PR 1 strictly focused on wiring existing forward operations avoids schema churn on `20261019185948_AddDoubleEntryLedger`.

---

## 9. Existing Data Migration and Reconciliation Strategy

### 9.1 Historical Data Compatibility ([`double-entry-ledger-design.md:57-59`](../../docs/engineering/double-entry-ledger-design.md#L57-L59))
- **Why blind SQL backfill of historical deposits is unsafe:** As noted in [`docs/audits/prioritized-roadmap.md:34`](../../docs/audits/prioritized-roadmap.md#L34) and [`double-entry-ledger-design.md:58`](../../docs/engineering/double-entry-ledger-design.md#L58), historical `MoneyDeposited` events in `event_store` did not store an `operation_id`, while `statement_entries_read_model` generated a separate `Guid.NewGuid()`.
- **Safe Cutover & Backfill Strategy:**
  1. **Ledger Accounts Backfill (Deterministic & Safe):** Any existing `accounts_read_model` row in a persistent local database that lacks a corresponding `ledger_accounts` row can be safely backfilled idempotently:
     ```sql
     INSERT INTO ledger_accounts (id, banking_account_id, account_type, currency, created_at)
     SELECT gen_random_uuid(), a.id, 'Liability', 'USD', a.created_at
     FROM accounts_read_model a
     LEFT JOIN ledger_accounts la ON la.banking_account_id = a.id
     WHERE la.id IS NULL;
     ```
  2. **Simulated Cash-Clearing Account Seed:** Seed the singleton `Asset` clearing account (`00000000-0000-0000-0000-000000000001`) via `INSERT ... ON CONFLICT (id) DO NOTHING`.
  3. **Journal Entries Cutover:** For newly provisioned databases (all CI runs, Testcontainers integration tests, and fresh Docker volumes), 100% of operations from account creation onward have complete double-entry journals. For pre-existing local developer volumes containing pre-ledger movements, do **not** fabricate historical events; either reset the local demo volume or record a single explicit opening-balance migration journal per pre-existing account if historical continuity is required (see Section 11, Unresolved Accounting Decisions).

### 9.2 Three-Way Reconciliation Invariants
Once integrated, every post-cutover account and operation satisfies four deterministic invariants that can be queried in SQL or verified in tests:

1. **Global Double-Entry Zero-Sum Invariant:**
   $$\sum_{\text{direction}=\text{Debit}} \text{amount\_minor\_units} - \sum_{\text{direction}=\text{Credit}} \text{amount\_minor\_units} = 0$$
2. **Customer Liability Balance vs. `accounts_read_model.balance` Invariant:**
   For every customer account $A$ with mapped `ledger_account_id` $L_A$:
   $$\underbrace{\sum_{\substack{p \in \text{postings}(L_A) \\ p.\text{direction}=\text{Credit}}} p.\text{amount\_minor\_units} - \sum_{\substack{p \in \text{postings}(L_A) \\ p.\text{direction}=\text{Debit}}} p.\text{amount\_minor\_units}}_{\text{Normal Liability Balance in Minor Units}} = \text{UsdMinorUnits}(\text{accounts\_read\_model}.\text{balance})$$
3. **Customer Liability Balance vs. Event Store Replay Invariant:**
   $$\text{Normal Liability Balance}(L_A) = \text{UsdMinorUnits}(\text{Account.Rehydrate}(\text{event\_store}(A)).\text{Balance})$$
4. **Conservation of Funds Against Clearing Asset Invariant:**
   The net debit balance of the Simulated Cash-Clearing Asset account equals the sum of all customer liability balances across all accounts:
   $$\left(\sum_{\text{Clearing Debit}} - \sum_{\text{Clearing Credit}}\right) = \sum_{A \in \text{Customers}} \text{Normal Liability Balance}(L_A)$$

---

## 10. Integration Tests Proving Accounting Invariants

To prove that the double-entry integration works end-to-end (and not merely via raw SQL in `LedgerIntegrityTests`), add a new integration test suite `tests/Banking.IntegrationTests/DoubleEntryWorkflowTests.cs` (and extend existing test suites) covering:

1. **`OpenAccount_creates_customer_liability_ledger_account`:**
   - Calls `POST /api/v1/accounts` $\rightarrow$ verifies exactly one `ledger_accounts` row exists with `banking_account_id == accountId`, `account_type == "Liability"`, `currency == "USD"`, and 0 `journal_entries`.
2. **`Deposit_posts_balanced_journal_between_clearing_asset_and_customer_liability`:**
   - Calls `POST /api/v1/deposits` for `$100.00` $\rightarrow$ verifies one `journal_entries` row (`operation_type == "Deposit"`, `operation_id == statementEntry.OperationId`) and two `journal_postings` rows: `Debit 10000` on the clearing `Asset` account and `Credit 10000` on the customer `Liability` account.
3. **`Transfer_posts_balanced_journal_between_source_and_destination_liability_accounts`:**
   - Calls `POST /api/v1/transfers` for `$30.00` $\rightarrow$ verifies one `journal_entries` row (`operation_type == "Transfer"`, `operation_id == transferResponse.TransferId`) and two `journal_postings` rows: `Debit 3000` on source customer `Liability` and `Credit 3000` on destination customer `Liability`.
4. **`Pix_payment_posts_exactly_one_transfer_journal_and_does_not_double_post`:**
   - Calls `POST /api/v1/pix/payments` for `$25.00` $\rightarrow$ verifies `journal_entries` count for that transfer is 1 (`operation_id == pixResponse.TransferId`), and customer liability ledger balances equal `$75.00` (`7500` minor units) and `$25.00` (`2500` minor units).
5. **`Idempotent_replay_of_deposit_transfer_and_pix_does_not_create_duplicate_journals`:**
   - Repeats identical `Deposit`, `Transfer`, and `PixPayment` requests (both sequentially and concurrently) $\rightarrow$ verifies `journal_entries` count and `journal_postings` count remain unchanged on replay.
6. **`Rollback_on_insufficient_funds_or_injected_projection_failure_leaves_zero_journals`:**
   - Attempts a transfer exceeding balance and a deposit/transfer with `ProjectionSaveInterceptor(fail: true)` $\rightarrow$ verifies 0 uncommitted or orphaned rows in `journal_entries`, `journal_postings`, `event_store`, and `accounts_read_model`.
7. **`Concurrent_transfers_preserve_three_way_reconciliation_across_events_projections_and_ledger`:**
   - Runs the 10-concurrent-transfers and opposing-transfers workloads $\rightarrow$ asserts all four reconciliation invariants in Section 9.2 hold across `event_store`, `accounts_read_model`, and `journal_postings`.
8. **`Same_account_self_balancing_journal_is_rejected`:**
   - Unit test in `JournalEntryTests` + DB trigger test in `LedgerIntegrityTests` verifying that a journal attempting to debit and credit the *same* `ledger_account_id` is rejected.

---

## 11. Unresolved Accounting & Engineering Decisions (Explicitly Surfaced)

Rather than inventing hidden assumptions, the following five decisions must be explicitly noted and resolved as specified:

| # | Decision Topic | Options | Recommended Default for PR 1 | Why It Matters |
|---|---|---|---|---|
| **D1** | **Sub-cent decimal inputs (`10.005m`) on API endpoints** | **(A)** Reject inputs with $>2$ decimal places (`400 Bad Request`) in `FinancialRequestValidators` and `Money.FromOperationAmount`.<br>**(B)** Let `Money` round `10.005m` $\rightarrow$ `10.00m` before converting to `UsdMinorUnits`. | **Option (B) in `Money` constructor only if existing unit test `MoneyTests.Should_create_money_with_positive_amount` (`10.123m` $\rightarrow$ `10.12m`) must stay unchanged, OR Option (A) at the API validator boundary (`ScalePrecision(2, 18)`)** while passing `money.Amount` (already rounded to 2 decimal places) to `UsdMinorUnits.FromDecimal(money.Amount)`. | [`MoneyTests.cs:10-15`](../../tests/Banking.UnitTests/ValueObjects/MoneyTests.cs#L10-L15) explicitly asserts `new Money(10.123m).Amount == 10.12m`. Passing `money.Amount` (`decimal` already rounded to 2 places) into `JournalPosting` / `UsdMinorUnits.FromDecimal` preserves that existing unit test while adding `ScalePrecision(2, 18)` in `FinancialRequestValidators` rejects sub-cent HTTP requests cleanly with `400 Bad Request`. |
| **D2** | **Distinct Ledger Accounts within a Single `JournalEntry`** | **(A)** Require `entries.Select(p => p.AccountId).Distinct().Count() >= 2` in `JournalEntry.Create` and `COUNT(DISTINCT ledger_account_id) >= 2` in `ledger_check_journal_balance()`.<br>**(B)** Allow self-debit/credit on the same ledger account. | **Option (A): Disallow self-balancing on a single `ledger_account_id` in `JournalEntry.Create`.** | Prevents degenerate journals (`Debit Account A $100 / Credit Account A $100`) that satisfy `debit_total = credit_total` without moving value between distinct accounts. |
| **D3** | **Cash-Clearing Asset Granularity** | **(A)** Single system-wide USD Cash-Clearing Asset (`00000000-0000-0000-0000-000000000001`) for all deposits.<br>**(B)** Separate clearing accounts for regular deposits vs. demo session funding. | **Option (A): Single Simulated USD Cash-Clearing Asset account**, matching [`double-entry-ledger-design.md:11`](../../docs/engineering/double-entry-ledger-design.md#L11) (*"One simulated cash-clearing asset account for deposits"*). | Keeps v1 chart of accounts minimal while satisfying all double-entry invariants. |
| **D4** | **PIX Journal `OperationType` Label** | **(A)** Reuse the underlying transfer journal (`OperationType = "Transfer"`, `OperationId = transfer.TransferId`).<br>**(B)** Parameterize `TransferService.PostAsync` so PIX writes `OperationType = "PixPayment"`. | **Option (A): Reuse `OperationType = "Transfer"` and `OperationId = transfer.TransferId`**, as explicitly specified in [`double-entry-ledger-design.md:29-31,39-40`](../../docs/engineering/double-entry-ledger-design.md#L39-L40). | `PixPaymentResponse` exposes `TransferId`, `statement_entries_read_model` records `OperationType = "Transfer"` and `OperationId = TransferId`, and `transfers_read_model` keys by `TransferId`. |
| **D5** | **Pre-Cutover Local Dev Database Volumes** | **(A)** Auto-backfill missing `ledger_accounts` for existing `accounts_read_model` rows, but do not synthesize fake historical `journal_entries` for pre-ledger balances.<br>**(B)** Synthesize an `OpeningBalance` migration journal for non-zero pre-cutover accounts. | **Option (A) in migration + runtime `LedgerJournalPoster`**, documented clearly in `known-limitations.md`. | Synthesizing historical journals without original funding metadata violates [`double-entry-ledger-design.md:58`](../../docs/engineering/double-entry-ledger-design.md#L58) (*"Do not rewrite account events or invent historical operation IDs"*). |

---

## 12. Proposed First Pull Request Specification

### 12.1 PR Title & Summary
- **PR Title:** `feat(ledger): wire double-entry journal postings into account, deposit, transfer, and PIX workflows`
- **Goal:** Connect the existing `Banking.Domain.Ledger` and `Banking.Infrastructure.Ledger` double-entry foundation to all live financial write paths (`AccountService.OpenAsync`, `DepositService.DepositAsync`, `TransferService.PostAsync`, `PixService.PayAsync`, and `DemoSessionService.ProvisionAsync`) within their existing atomic PostgreSQL transactions, without changing any public HTTP request/response contract.

### 12.2 Affected Files List

| File Path | Action | Exact Responsibility |
|---|---|---|
| `src/Banking.Domain/Ledger/LedgerAccount.cs` | Modify | Define well-known constant `public static readonly Guid SimulatedUsdClearingAccountId = new("00000000-0000-0000-0000-000000000001");`. |
| `src/Banking.Domain/Ledger/JournalEntry.cs` | Modify | Enforce `entries.Select(p => p.AccountId).Distinct().Count() >= 2` in `JournalEntry.Create` so a journal cannot balance by debiting and crediting the same `LedgerAccount`. |
| `src/Banking.Infrastructure/Ledger/ILedgerPoster.cs` *(or internal `LedgerPoster.cs`)* | Create | Internal infrastructure service responsible for: (1) staging a `LedgerAccountRecord` (`Liability`) when a customer banking account is opened; (2) resolving the clearing `Asset` account and customer `Liability` `ledger_accounts` IDs; (3) validating via `JournalEntry.Create` and `UsdMinorUnits.FromDecimal`; and (4) staging `JournalEntryRecord` + `JournalPostingRecord` entities on `BankingDbContext`. |
| `src/Banking.Infrastructure/DependencyInjection.cs` | Modify | Register `LedgerPoster` as scoped in DI. |
| `src/Banking.Infrastructure/Accounts/AccountService.cs` | Modify | In `OpenAsync`, invoke `ledgerPoster.AddCustomerAccount(account.Id.Value, account.CreatedAt)` before `dbContext.SaveChangesAsync(cancellationToken)` so `accounts_read_model` and `ledger_accounts` are inserted in the same `SaveChangesAsync` call and transaction. |
| `src/Banking.Infrastructure/Deposits/DepositService.cs` | Modify | Generate `var operationId = Guid.NewGuid();`, use it for `StatementEntryReadModel.OperationId`, and invoke `await ledgerPoster.PostDepositAsync(operationId, account.Id.Value, amount.Amount, response.OccurredOn, cancellationToken)` before `dbContext.SaveChangesAsync(cancellationToken)`. Also normalize `command.Amount.ToString("G29", CultureInfo.InvariantCulture)` in `RequestHasher` input for idempotency consistency with `PixService`. |
| `src/Banking.Infrastructure/Transfers/TransferService.cs` | Modify | In `PostAsync`, invoke `await ledgerPoster.PostTransferAsync(response.TransferId, source.Id.Value, destination.Id.Value, amount.Amount, response.OccurredOn, cancellationToken)` so both direct transfers (`TransferAsync`) and PIX transfers (`PixService.PayAsync`) stage a balanced journal entry in the caller-owned transaction. Also normalize `command.Amount.ToString("G29", CultureInfo.InvariantCulture)` in `RequestHasher`. |
| `src/Banking.Infrastructure/Persistence/Migrations/<Timestamp>_SeedClearingLedgerAccount.cs` | Create (Additive Migration) | Seed the singleton USD clearing `Asset` row (`00000000-0000-0000-0000-000000000001`) into `ledger_accounts` and backfill `ledger_accounts` (`Liability`) for any pre-existing `accounts_read_model` rows (`ON CONFLICT DO NOTHING`). |
| `tests/Banking.UnitTests/Ledger/JournalEntryTests.cs` | Modify | Add unit test verifying that `JournalEntry.Create` rejects postings that debit and credit the same `AccountId`. |
| `tests/Banking.IntegrationTests/DoubleEntryWorkflowTests.cs` | Create | End-to-end integration tests verifying account opening, deposits, transfers, PIX payments, demo session provisioning, idempotent replays, rollbacks on failure, and three-way balance reconciliation across `event_store`, `accounts_read_model`, and `journal_postings`. |
| `docs/engineering/double-entry-ledger-design.md` & `docs/engineering/known-limitations.md` | Modify | Update status from `Proposed` to `Implemented (v1 — USD Deposits, Transfers, PIX)` and document historical reconciliation rules. |

### 12.3 Database Implications
- **Zero destructive schema changes:** Existing tables (`ledger_accounts`, `journal_entries`, `journal_postings`) and triggers created in `20261019185948_AddDoubleEntryLedger` remain intact.
- **Additive data migration only:** Seeds the deterministic clearing `Asset` row (`id = '00000000-0000-0000-0000-000000000001'`, `banking_account_id = NULL`, `account_type = 'Asset'`, `currency = 'USD'`) and ensures any existing `accounts_read_model` row has a corresponding `Liability` row in `ledger_accounts`.
- **Write amplification per transaction:**
  - `POST /api/v1/accounts`: $+1$ row in `ledger_accounts` (same `SaveChangesAsync` batch as `accounts_read_model`).
  - `POST /api/v1/deposits`: $+1$ row in `journal_entries`, $+2$ rows in `journal_postings`, $+1$ indexed lookup on `ledger_accounts(banking_account_id)`.
  - `POST /api/v1/transfers` and `POST /api/v1/pix/payments`: $+1$ row in `journal_entries`, $+2$ rows in `journal_postings`, $+1$ indexed lookup (`WHERE banking_account_id IN (@source, @dest)`).
  - At `COMMIT`: PostgreSQL executes `ledger_check_journal_balance()` once for the new journal entry (indexed scan on `IX_journal_postings_journal_entry_id` reading 2 rows).

### 12.4 Acceptance Criteria
1. Every successful `POST /api/v1/accounts` (and demo session account provisioning) creates a `Liability` row in `ledger_accounts` mapped 1:1 to `banking_account_id`.
2. Every successful `POST /api/v1/deposits` (and demo session initial funding deposit) creates 1 `journal_entries` row (`OperationType = "Deposit"`) and 2 `journal_postings` rows (`Debit` clearing `Asset`, `Credit` customer `Liability`) with `amount_minor_units == UsdMinorUnits.FromDecimal(amount)`.
3. Every successful `POST /api/v1/transfers` and `POST /api/v1/pix/payments` creates 1 `journal_entries` row (`OperationType = "Transfer"`, `OperationId = TransferId`) and 2 `journal_postings` rows (`Debit` source customer `Liability`, `Credit` destination customer `Liability`).
4. Idempotent replays (`Deposit`, `Transfer`, `PixPayment`) return the stored `201 Created` payload and add **zero** rows to `journal_entries` or `journal_postings`.
5. Failed or rolled-back operations (insufficient funds, inactive account, injected projection failure) leave **zero** rows in `journal_entries` and `journal_postings`.
6. For all accounts created in integration tests, `SUM(Credit minor units) - SUM(Debit minor units)` in `journal_postings` equals `UsdMinorUnits.FromDecimal(accounts_read_model.balance)` and equals the rehydrated `event_store` balance, and total debits equal total credits across the entire database.
7. All 167 existing tests (`Banking.UnitTests`, `Banking.ArchitectureTests`, `Banking.IntegrationTests`) plus the new `DoubleEntryWorkflowTests` pass with 0 failures.

### 12.5 Rollback Strategy
1. **Transaction-Level Runtime Rollback:** Handled automatically by PostgreSQL `ReadCommitted` transaction rollback and `DEFERRABLE INITIALLY DEFERRED` constraint triggers (`ledger_entry_balance_guard`, `ledger_posting_balance_guard`) before commit completes.
2. **Code / Deployment Rollback:**
   - Because `ledger_accounts`, `journal_entries`, and `journal_postings` have `BEFORE UPDATE OR DELETE` immutability triggers (`ledger_reject_mutation()`), rows written to the ledger tables are append-only and are not read by legacy endpoints (`GET /accounts`, `GET /transfers`, `GET /statement`).
   - If the PR 1 application code must be reverted to the previous binary (`f09f370`), legacy code continues reading `event_store`, `accounts_read_model`, `transfers_read_model`, and `statement_entries_read_model` without error, as none of those existing schemas or public response payloads are altered by PR 1.
   - If a full schema rollback prior to `20261019185948_AddDoubleEntryLedger` is ever required in a non-production environment, EF Core's `Down` migration in `20261019185948_AddDoubleEntryLedger.cs` drops `journal_postings`, `journal_entries`, `ledger_accounts`, and both trigger functions (`ledger_check_journal_balance()`, `ledger_reject_mutation()`).

---

## 13. Final Adversarial Design Review (Pre-Implementation Verification)

**Review Date:** October 21, 2026
**Methodology:** Line-by-line verification of all eight review criteria against the actual C# and SQL source files in `/Users/chanduesukula/Developer/GitHub-Projects/ledgerforge`.

### 13.1 Eight-Point Verification Matrix

| # | Adversarial Check | Classification | Exact Source Evidence | Technical Finding & Subtle Trap Analysis |
|---|---|---|---|---|
| **1** | **Do `PixService` and `TransferService` genuinely share one PostgreSQL transaction, `DbContext` instance, `SaveChangesAsync`, and `CommitAsync` boundary?** | **VERIFIED (With 1 Subtle EF Core ChangeTracker Trap Identified)** | - [`DependencyInjection.cs:38-39,62-65,69`](../../src/Banking.Infrastructure/DependencyInjection.cs#L38-L70)<br>- [`PixService.cs:18-21,105-191`](../../src/Banking.Infrastructure/Pix/PixService.cs#L105-L191)<br>- [`TransferService.cs:20-23,98-226`](../../src/Banking.Infrastructure/Transfers/TransferService.cs#L98-L226)<br>- [`PostgresEventStore.cs:11,75-79`](../../src/Banking.Infrastructure/Persistence/EventStore/PostgresEventStore.cs#L75-L79)<br>- [`PixIdempotencyTests.cs:76-101`](../../tests/Banking.IntegrationTests/PixIdempotencyTests.cs#L76-L101) | **Shared `DbContext` & Transaction:** `AddDbContext<BankingDbContext>` (`DependencyInjection.cs:38`), `TransferService` (`:62`), `IPixService` (`:69`), `IEventStore` (`:41`), and `IOutboxWriter` (`:71`) are all registered as **`Scoped`**. Within one HTTP request, `PixService`, `TransferService`, `PostgresEventStore`, and `OutboxWriter` share the **exact same `BankingDbContext` instance**.<br>**`SaveChangesAsync` & `CommitAsync` Calls during `PixService.PayAsync`:**<br>1. `PixService.PayAsync` opens `BeginTransactionAsync(IsolationLevel.ReadCommitted)` at `PixService.cs:105`.<br>2. `PixService.PayAsync` calls `transferService.PostAsync(...)` (`PixService.cs:143`), which verifies `dbContext.Database.CurrentTransaction is not null` (`TransferService.cs:102`).<br>3. Inside `TransferService.PostAsync`, `eventStore.AppendAsync` is called **twice**: once for `source` (`TransferService.cs:147`) and once for `destination` (`TransferService.cs:155`). **Crucial detail:** `PostgresEventStore.AppendAsync` calls `await dbContext.SaveChangesAsync(cancellationToken)` at `PostgresEventStore.cs:79`! Thus, `SaveChangesAsync` is called at line 147 (flushing source `event_store` rows) and at line 155 (flushing destination `event_store` rows).<br>4. Next, `TransferService.PostAsync` mutates `sourceReadModel` & `destinationReadModel` (`:163-164`) and calls `outboxWriter.Add(...)` (`:177`), `dbContext.StatementEntriesReadModel.AddRange(...)` (`:187`), and `dbContext.TransfersReadModel.Add(...)` (`:213`) **without** calling `SaveChangesAsync`.<br>5. Control returns to `PixService.PayAsync`, which calls `outboxWriter.Add(new PixPaymentCompletedIntegrationEvent(...))` (`:165`), `dbContext.IdempotencyRecords.Add(...)` (`:176`), `await dbContext.SaveChangesAsync(cancellationToken)` (`:189` — **the 3rd `SaveChangesAsync` in the transaction**), and `await transaction.CommitAsync(cancellationToken)` (`:190` — **the single commit boundary**).<br>**Subtle Trap Identified (Blocker B1):** Because `PostgresEventStore.AppendAsync` calls `dbContext.SaveChangesAsync()` at `PostgresEventStore.cs:79`, **any entity staged on `dbContext` BEFORE `eventStore.AppendAsync` is flushed early during `AppendAsync`!** Even more importantly, in `DemoSessionService.ProvisionAsync` (`DemoSessionService.cs:60-64`), a single `BankingDbContext` and transaction spans `accounts.OpenAsync(checking)`, `accounts.OpenAsync(savings)`, and `deposits.DepositAsync(checking, 1000m)`. Therefore, `LedgerPoster` **must** stage `JournalEntryRecord` and `JournalPostingRecord` **after** `eventStore.AppendAsync` (so they flush in the final `SaveChangesAsync` alongside read models, outbox, and idempotency) and must **never** leave a `JournalEntryRecord` staged without its `JournalPostingRecord`s before any `SaveChangesAsync()` call! |
| **2** | **Can existing balances be reconciled to opening journal balances during cutover?** | **REQUIRES DESIGN DECISION (Blocker B2 if non-empty pre-cutover DB is used)** | - [`double-entry-ledger-design.md:57-59`](../../docs/engineering/double-entry-ledger-design.md#L57-L59)<br>- [`DepositService.cs:116-149`](../../src/Banking.Infrastructure/Deposits/DepositService.cs#L116-L149)<br>- [`MoneyDeposited.cs:1-14`](../../src/Banking.Domain/Accounts/Events/MoneyDeposited.cs#L1-L14) | **In fresh databases (CI, Testcontainers, clean Docker volume):** 100% of accounts open at `$0.00` (`Account.Open` raises `AccountOpened` with `Money.Zero` at `Account.cs:36`), so opening journal balance = `0` minor units and every subsequent deposit/transfer posts a journal. Reconciliation is exact (`0` drift).<br>**In a pre-populated local database volume with pre-cutover balances (`accounts_read_model.balance > 0` and `journal_entries` empty):** If we only backfill `ledger_accounts` (`Liability`) without creating an opening-balance journal entry, then for any account with pre-cutover `balance > 0`, `SUM(Credit) - SUM(Debit)` in `journal_postings` will be `0` while `accounts_read_model.balance > 0`! Conversely, if the migration inserts one deterministic `OpeningBalance` journal entry per pre-cutover account where `balance > 0` (`OperationType = 'OpeningBalance'`, `OperationId = accounts_read_model.id`, `Debit SimulatedUsdClearingAccountId`, `Credit CustomerLiabilityAccountId` for `ROUND(balance * 100)::bigint`), then **every pre-existing account reconciles 100% to `accounts_read_model.balance` immediately at migration cutover without rewriting `event_store` or inventing fake deposit IDs!** (See Blocker B2 resolution below.) |
| **3** | **Is the proposed clearing asset accounting internally consistent, including debit/credit directions and account normal balances?** | **VERIFIED** | - [`LedgerAccount.cs:25-47`](../../src/Banking.Domain/Ledger/LedgerAccount.cs#L25-L47)<br>- [`20261019185948_AddDoubleEntryLedger.cs:45-46,64-65`](../../src/Banking.Infrastructure/Persistence/Migrations/20261019185948_AddDoubleEntryLedger.cs#L45-L65)<br>- [`double-entry-ledger-design.md:10-13,28-37`](../../docs/engineering/double-entry-ledger-design.md#L10-L37) | Under standard double-entry bank accounting:<br>- **Simulated Cash-Clearing Account (`Asset`, Debit-normal):** Balance $= \sum \text{Debit} - \sum \text{Credit}$.<br>- **Customer Banking Account (`Liability`, Credit-normal):** Balance $= \sum \text{Credit} - \sum \text{Debit}$.<br>**Deposit of $X$:** `Debit` Clearing `Asset` $+X$, `Credit` Customer `Liability` $+X$. Asset normal balance increases by $+X$; Customer liability normal balance increases by $+X$. Total Debits ($X$) $=$ Total Credits ($X$).<br>**Transfer of $Y$ from Customer $A$ to Customer $B$:** `Debit` Customer $A$ `Liability` $Y$ (normal credit balance changes by $-Y$), `Credit` Customer $B$ `Liability` $Y$ (normal credit balance changes by $+Y$). Clearing `Asset` untouched. Total Debits ($Y$) $=$ Total Credits ($Y$).<br>**Fundamental Accounting Equation:** $\text{Assets} = \text{Liabilities} + \text{Equity} \implies \text{NormalBalance}(\text{ClearingAsset}) = \sum_{i} \text{NormalBalance}(\text{CustomerLiability}_i)$ holds after every operation. |
| **4** | **Do the existing schema, constraints, and transaction behavior support the proposed concurrent journal writes?** | **VERIFIED (With 1 Index/Constraint Nuance Noted)** | - [`20261019185948_AddDoubleEntryLedger.cs:80-100,144-180`](../../src/Banking.Infrastructure/Persistence/Migrations/20261019185948_AddDoubleEntryLedger.cs#L80-L180)<br>- [`AccountLocks.cs:21-35`](../../src/Banking.Infrastructure/Accounts/AccountLocks.cs#L21-L35) | - All `journal_entries` and `journal_postings` writes are `INSERT`-only with unique `uuid` PKs.<br>- `IX_journal_entries_operation_type_operation_id` (`:81-84`) only conflicts if the exact same `(operation_type, operation_id)` is inserted twice.<br>- Foreign keys `FK_journal_postings_journal_entries_journal_entry_id` (`:67`) and `FK_journal_postings_ledger_accounts_ledger_account_id` (`:73`) take `FOR KEY SHARE` locks on parent rows in PostgreSQL. Because `ledger_accounts` is never updated or deleted (`ledger_accounts_immutable` trigger at `:177-180`), `FOR KEY SHARE` locks on the shared clearing `Asset` row never block concurrent deposits.<br>- `ledger_check_journal_balance()` (`:121-129`) queries `FROM journal_postings WHERE journal_entry_id = target_id`, which uses B-tree index `IX_journal_postings_journal_entry_id` (`:87-89`) and reads only that transaction's own newly inserted postings (`target_id = NEW.id`). |
| **5** | **Does the plan handle transaction retries, duplicate requests, rollbacks, and partial failures?** | **VERIFIED (With 1 Demo-Provisioning Nesting Detail Verified)** | - [`DepositService.cs:38-77`](../../src/Banking.Infrastructure/Deposits/DepositService.cs#L38-L77)<br>- [`TransferService.cs:39-75`](../../src/Banking.Infrastructure/Transfers/TransferService.cs#L39-L75)<br>- [`PixService.cs:105-122`](../../src/Banking.Infrastructure/Pix/PixService.cs#L105-L122)<br>- [`DemoSessionService.cs:31-79`](../../src/Banking.Infrastructure/Demo/DemoSessionService.cs#L31-L79)<br>- [`AccountAtomicityTests.cs:17-52`](../../tests/Banking.IntegrationTests/AccountAtomicityTests.cs#L17-L52)<br>- [`PixIdempotencyTests.cs:76-101`](../../tests/Banking.IntegrationTests/PixIdempotencyTests.cs#L76-L101) | - **Duplicate requests (sequential & concurrent):** `IdempotencyLocks.AcquireAsync` serializes same-key requests at the top of the transaction, and `existingRecord` returns before `AccountLocks`, `eventStore.AppendAsync`, or `LedgerPoster` runs.<br>- **Rollbacks & partial failures:** Tested via `ProjectionSaveInterceptor(fail: true)` (`AccountAtomicityTests.cs:20,40`) and `PixCompletionFailureInterceptor(afterSave: false/true)` (`PixIdempotencyTests.cs:82`). When `SaveChangesAsync` fails (or throws after save before `CommitAsync`), the `await using var transaction` disposes without committing, rolling back all writes across `event_store`, read models, and `journal_*`.<br>- **DemoSessionService ambient transaction:** In `DemoSessionService.ProvisionAsync` (`DemoSessionService.cs:31-79`), `ProvisionAsync` opens the outer transaction (`:31`), calls `accounts.OpenAsync(checking)` (`:60`), `accounts.OpenAsync(savings)` (`:61`), and `deposits.DepositAsync(...)` (`:62`). Because `OpenAsync` calls `dbContext.SaveChangesAsync()` (`AccountService.cs:45`), the `LedgerAccountRecord` for `checking` is already flushed to the database inside the ambient transaction before `DepositAsync` queries `ledger_accounts` for `checking.AccountId`! |
| **6** | **Is every journal entry linked to a unique business operation without preventing legitimate reversals?** | **VERIFIED** | - [`20261019185948_AddDoubleEntryLedger.cs:18-21,80-84`](../../src/Banking.Infrastructure/Persistence/Migrations/20261019185948_AddDoubleEntryLedger.cs#L18-L84) | `IX_journal_entries_operation_type_operation_id` enforces `UNIQUE (operation_type, operation_id)`.<br>- Forward deposit: `('Deposit', depositOperationId)`.<br>- Forward transfer / PIX: `('Transfer', transferId)`.<br>- Legitimate reversal: A reversal is a distinct business operation with either its own `reversalOperationId` (`OperationType = 'TransferReversal'`, `OperationId = reversalId`) or, if keyed by the original `transferId`, a distinct `OperationType` (`OperationType = 'TransferReversal'`, `OperationId = originalTransferId`), which does **not** collide with `('Transfer', originalTransferId)` and guarantees at-most-once reversal of any original transfer! |
| **7** | **Do database triggers enforce all claimed invariants, including immutability and prevention of unbalanced postings?** | **VERIFIED (With 3 Trigger Edge Cases Found — Blockers B3 & B4)** | - [`20261019185948_AddDoubleEntryLedger.cs:102-181`](../../src/Banking.Infrastructure/Persistence/Migrations/20261019185948_AddDoubleEntryLedger.cs#L102-L181) | Inspection of the exact PL/pgSQL in `20261019185948_AddDoubleEntryLedger.cs:103-180` reveals:<br>1. **Immutability (`UPDATE`/`DELETE`) IS enforced on rows:** `ledger_entries_immutable`, `ledger_postings_immutable`, and `ledger_accounts_immutable` (`:167-180`) fire `BEFORE UPDATE OR DELETE FOR EACH ROW`.<br>2. **Unbalanced / empty journals on `INSERT` ARE rejected at `COMMIT`:** `ledger_entry_balance_guard` (`:144-148`) and `ledger_posting_balance_guard` (`:150-154`) fire `DEFERRABLE INITIALLY DEFERRED` at `COMMIT` and verify `posting_count >= 2`, `debit_total > 0`, `credit_total > 0`, and `debit_total = credit_total` (`:131-138`).<br>3. **Edge Case / Hole #1 (Blocker B3 — Post-Facto `INSERT INTO journal_postings` Mutating a Committed Journal):** `ledger_postings_immutable` only blocks `BEFORE UPDATE OR DELETE ON journal_postings` (`:173`). It does **not** block a later transaction from executing `INSERT INTO journal_postings (journal_entry_id, ...) VALUES (<already_committed_journal_id>, ...)` with a balanced pair of extra legs! That would silently mutate a previously committed `JournalEntry` in violation of [`double-entry-ledger-design.md:72`](../../docs/engineering/double-entry-ledger-design.md#L72) (*"A Posted journal is immutable, including its postings"*).<br>4. **Edge Case / Hole #2 (Blocker B4 — Single-Account Self-Balancing in DB Trigger):** `ledger_check_journal_balance()` (`:121-138`) checks `posting_count < 2`, not `COUNT(DISTINCT ledger_account_id) < 2`. A raw SQL transaction can debit and credit the *same* `ledger_account_id` and pass the DB trigger.<br>5. **Edge Case #3 (Minor — Redundant Trigger Firings):** For a normal 2-posting journal, `ledger_check_journal_balance()` fires **3 times** at `COMMIT` (once for the `journal_entries` row, and once for each of the 2 `journal_postings` rows). While fast for 2 rows, it is worth noting. |
| **8** | **Would existing tests catch a transaction that changes an account balance without creating journal postings?** | **VERIFIED: NO (Blocker B5)** | - [`DepositsApiTests.cs:13-29,105-162`](../../tests/Banking.IntegrationTests/DepositsApiTests.cs#L13-L162)<br>- [`TransfersApiTests.cs:11-37,83-185`](../../tests/Banking.IntegrationTests/TransfersApiTests.cs#L11-L185)<br>- [`PixApiTests.cs:28-52`](../../tests/Banking.IntegrationTests/PixApiTests.cs#L28-L52)<br>- [`PixIdempotencyTests.cs:240-259`](../../tests/Banking.IntegrationTests/PixIdempotencyTests.cs#L240-L259)<br>- [`AccountAtomicityTests.cs:162-171`](../../tests/Banking.IntegrationTests/AccountAtomicityTests.cs#L162-L171)<br>- [`LedgerIntegrityTests.cs:78-183`](../../tests/Banking.IntegrationTests/LedgerIntegrityTests.cs#L78-L183) | **VERIFIED FACT:** All 167 existing tests currently pass while `journal_entries` and `journal_postings` receive **zero rows** from any API or service call!<br>- `AccountAtomicityTests.AssertReplayMatchesAsync` (`AccountAtomicityTests.cs:162-171`) only compares `event_store` replay against `accounts_read_model`.<br>- `PixIdempotencyTests.AssertSingleEffectAsync` (`PixIdempotencyTests.cs:240-259`) checks `AccountsReadModel`, `TransfersReadModel`, `StatementEntriesReadModel`, `IdempotencyRecords`, `EventStore`, and `OutboxMessages`, **never `JournalEntries` or `JournalPostings`**.<br>- Even more importantly, **PostgreSQL has no trigger on `accounts_read_model` or `event_store` requiring a `journal_entries` row when a balance changes** (`double-entry-ledger-design.md:77-78`: *"The initial design must not allow ordinary application transactions to commit a financial operation without its Posted journal"*). |

---

### 13.2 Blockers Identified & Smallest Safe Corrections

To make the integration bulletproof against all five gaps identified above (`B1`–`B5`), apply the following minimal, surgical corrections in PR 1:

#### Blocker B1 — EF Core `SaveChangesAsync` Ordering Inside `AccountService`, `DepositService`, and `TransferService`
- **Problem:** `PostgresEventStore.AppendAsync` calls `await dbContext.SaveChangesAsync()` ([`PostgresEventStore.cs:79`](../../src/Banking.Infrastructure/Persistence/EventStore/PostgresEventStore.cs#L79)). If any code staged a `JournalEntryRecord` before `eventStore.AppendAsync` (or staged `JournalEntryRecord` and `JournalPostingRecord` across separate `SaveChangesAsync` calls when an interceptor faults), partial state could hit an interceptor boundary.
- **Smallest Safe Correction:**
  1. In `AccountService.OpenAsync`, call `ledgerPoster.AddCustomerAccount(...)` **after** `eventStore.AppendAsync(...)` and right alongside `dbContext.AccountsReadModel.Add(readModel)` ([`AccountService.cs:43-45`](../../src/Banking.Infrastructure/Accounts/AccountService.cs#L43-L45)).
  2. In `DepositService.DepositAsync` and `TransferService.PostAsync`, call `await ledgerPoster.StageDepositJournalAsync(...)` / `await ledgerPoster.StageTransferJournalAsync(...)` **after** all `eventStore.AppendAsync(...)` calls have completed ([`DepositService.cs:110`](../../src/Banking.Infrastructure/Deposits/DepositService.cs#L110), [`TransferService.cs:162`](../../src/Banking.Infrastructure/Transfers/TransferService.cs#L162)), staging both `JournalEntryRecord` and its `JournalPostingRecord`s together in memory so they are flushed in the single final `dbContext.SaveChangesAsync()` call (`DepositService.cs:164`, `TransferService.cs:92`, `PixService.cs:189`).

#### Blocker B2 — Deterministic Cutover Reconciliation for Pre-Existing Non-Zero Balances
- **Problem:** If a developer runs the new migration against an existing local PostgreSQL volume that already has `accounts_read_model` rows with `balance > 0`, backfilling `ledger_accounts` alone leaves `journal_postings` empty (`0` ledger balance vs. non-zero `accounts_read_model.balance`).
- **Smallest Safe Correction:**
  In the additive migration `<Timestamp>_SeedClearingLedgerAccountAndBackfill.cs`:
  1. Insert the singleton Simulated USD Cash-Clearing `Asset` account (`00000000-0000-0000-0000-000000000001`) `ON CONFLICT (id) DO NOTHING`.
  2. Backfill a `Liability` row in `ledger_accounts` for every row in `accounts_read_model` lacking one.
  3. For any pre-existing `accounts_read_model` row where `balance > 0` and no `journal_entries` exist for its `ledger_account_id`, insert a single balanced cutover journal entry (`operation_type = 'OpeningBalanceCutover'`, `operation_id = accounts_read_model.id`) with two postings (`Debit` clearing `Asset`, `Credit` customer `Liability` for `ROUND(balance * 100)::bigint`).
  - **Result:** In a fresh DB (CI / Testcontainers), step 3 is a no-op (0 rows). In a dirty local volume, every existing account's ledger balance immediately reconciles 1:1 with `accounts_read_model.balance` without modifying `event_store` or inventing fake deposit events.

#### Blocker B3 — Preventing Post-Commit Appending of Extra Postings to an Already-Committed `JournalEntry`
- **Problem:** `ledger_postings_immutable` (`20261019185948_AddDoubleEntryLedger.cs:172-175`) only blocks `BEFORE UPDATE OR DELETE ON journal_postings`. A later transaction could `INSERT INTO journal_postings` referencing an already-committed `journal_entry_id` from an earlier transaction (using `xmin != pg_current_xact_id()::xid8` or when the parent `journal_entries` row was not inserted in the current transaction).
- **Smallest Safe Correction:**
  Update `ledger_check_journal_balance()` in the additive migration so that on `INSERT ON journal_postings`, it verifies that the parent `journal_entries` row was created in the **current transaction** (`xmin = pg_current_xact_id()::xid8` in PostgreSQL, or via a `BEFORE INSERT ON journal_postings` guard checking `EXISTS (SELECT 1 FROM journal_entries WHERE id = NEW.journal_entry_id AND xmin = pg_current_xact_id()::xid8)`). If a transaction attempts to insert additional postings into a `journal_entries` row committed by an earlier transaction, PostgreSQL raises SQLSTATE `23514` (`'Ledger records are immutable; post a reversal instead'`).

#### Blocker B4 — Preventing Single-Account Self-Balancing Journals in Both Domain and PostgreSQL Trigger
- **Problem:** As noted in `LedgerIntegrityTests.cs:36-43`, `CreateAccountsAsync` creates two distinct `ledger_accounts` rows, so existing tests pass, but neither `JournalEntry.Create` nor `ledger_check_journal_balance()` rejects a journal where all postings reference the *same* `ledger_account_id`.
- **Smallest Safe Correction:**
  1. In `JournalEntry.Create` (`JournalEntry.cs:32`), check `if (entries.Select(p => p.AccountId).Distinct().Count() < 2) throw new ArgumentException("A journal requires postings across at least two distinct ledger accounts.", nameof(postings));`.
  2. In `ledger_check_journal_balance()`, add `COUNT(DISTINCT ledger_account_id)` to the aggregate query and reject if `distinct_account_count < 2` with SQLSTATE `23514`.

#### Blocker B5 — Enforcing That Every Account Balance Change Has a Matching Ledger Balance (In Tests and Database)
- **Problem:** Existing tests (`AccountAtomicityTests`, `DepositsApiTests`, `TransfersApiTests`, `PixIdempotencyTests`) do not assert `journal_entries`/`journal_postings`, and PostgreSQL has no cross-check between `accounts_read_model` and `journal_postings`.
- **Smallest Safe Correction:**
  1. **Database-level commit guard (`DEFERRABLE INITIALLY DEFERRED` trigger on `accounts_read_model`):** Add a deferrable constraint trigger `ledger_account_projection_reconciliation_guard` (`AFTER INSERT OR UPDATE ON accounts_read_model DEFERRABLE INITIALLY DEFERRED`) that checks at `COMMIT`:
     - A mapped `Liability` row exists in `ledger_accounts` (`WHERE banking_account_id = NEW.id`).
     - The net normal credit balance in `journal_postings` for that `ledger_account_id` (`COALESCE(SUM(CASE WHEN direction = 'Credit' THEN amount_minor_units ELSE -amount_minor_units END), 0)`) equals `ROUND(NEW.balance * 100)::bigint`!
     - **Why this is a game-changer:** With this single deferrable trigger on `accounts_read_model`, it becomes **mathematically impossible** for *any* application code path (or raw SQL bug) to open an account without a `ledger_accounts` row or change `accounts_read_model.balance` without committing matching, balanced `journal_postings` in the same transaction!
  2. **Test assertions in existing helpers:** Update `AccountAtomicityTests.AssertReplayMatchesAsync` (`AccountAtomicityTests.cs:162`) and `PixIdempotencyTests.AssertSingleEffectAsync` (`PixIdempotencyTests.cs:240`), plus the new `DoubleEntryWorkflowTests`, to assert that `journal_postings` net credit balance equals `accounts_read_model.balance` and `event_store` rehydrated balance.

---

### 13.3 Final Implementation Decision: **CONDITIONAL GO (GO WITH BLOCKERS B1–B5 APPLIED)**

- **Decision:** **GO for PR 1 implementation**, incorporating the five surgical refinements (`B1`–`B5`) above.
- **Why it is a GO:**
  1. **Transaction & `DbContext` Ownership Is Proven Compatible:** `PixService`, `TransferService`, `DepositService`, `AccountService`, and `DemoSessionService` already share a scoped `BankingDbContext` and explicit `ReadCommitted` transactions (`PixService.cs:105`, `TransferService.cs:39,102`, `DepositService.cs:38`, `AccountService.cs:32`, `DemoSessionService.cs:31`).
  2. **Zero Breaking API or Architecture Changes:** All public endpoints, DTOs, status codes, and Clean Architecture boundaries remain 100% preserved.
  3. **Mathematical & Database-Enforced Completeness:** By combining the existing `ledger_check_journal_balance()` and `ledger_reject_mutation()` triggers with `B3` (no post-commit posting inserts), `B4` ($\ge 2$ distinct ledger accounts per journal), and `B5` (deferrable `accounts_read_model.balance == net credit postings` trigger), PostgreSQL itself guarantees at every transaction `COMMIT` that no account can exist without a ledger account and no balance can change without a balanced, immutable double-entry journal.
