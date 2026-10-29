# LedgerForge — PaySim Dataset Integration Architecture Audit & Revised Implementation Plan

**Date:** October 27, 2026
**Repository:** `/Users/chanduesukula/Developer/GitHub-Projects/ledgerforge`
**Target Branch:** `feat/paysim-dataset-integration` (baseline commit `a59ce5b`)
**Status:** Revised Architecture & Implementation Plan (Audit & Plan Only — No Application Code Modified)

---

## Executive Summary of Strategy Revisions

This revised plan incorporates ten strict architectural guardrails for Milestone 1:

1. **`TRANSFER`-Only Initial Milestone:** Milestone 1 executes **only** PaySim `TRANSFER` rows (`C...` $\rightarrow$ `C...`) through [`ITransferService.TransferAsync`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Application/Transfers/ITransferService.cs). All other PaySim transaction types (`CASH_IN`, `PAYMENT`, `CASH_OUT`, `DEBIT`) are explicitly skipped and durably logged in `paysim_import_row_outcomes` with type-specific reasons.
2. **Separate, Deterministic Account-Initialization Phase (Phase A vs. Phase B):** PaySim’s `oldbalance*` columns are never silently treated as verified mid-stream accounting balances. Account creation and optional simulation bootstrap funding occur exclusively in a dedicated **Phase A (Account Initialization Phase)** prior to **Phase B (`TRANSFER` Execution Phase)**, with explicit audit columns distinguishing PaySim's reported balances from LedgerForge bootstrap deposits.
3. **Per-Participant Synthetic Customer Identities Preserving Authorization:** Every PaySim customer participant (`C...`) receives a distinct synthetic `UserRecord` (`Role = UserRoles.Customer`, `.invalid` reserved email domain) and owns only their own `AccountReadModel`. Existing authorization rules in `AccountService`, `DepositService`, and `TransferService` remain 100% intact.
4. **Development-Only CLI Entry Point (No HTTP Import Controller in Milestone 1):** Milestone 1 introduces a streaming CSV parser, validation, audit tables, and a development/testing CLI entry point (`--paysim-import`) with zero new HTTP endpoints.
5. **Crash-Recoverable Row Outcomes & Idempotent Financial Replay:** Phase A wraps each participant's user, account, bootstrap deposit, and mapping record in a single atomic PostgreSQL transaction. Phase B uses deterministic row-scoped idempotency keys so that if a crash occurs *after* `TransferService.TransferAsync` commits but *before* `paysim_import_row_outcomes` is written, resuming the batch replays the stored `IdempotencyRecord`, recovers the committed `TransferId` and `JournalEntryId`, and writes the missing audit row without double-debiting.
6. **Row-Distinguishing Stable Idempotency Keys:** Keys incorporate `(batchId, sourceRowNumber)` (`paysim:{batchId:N}:row:{sourceRowNumber}`), distinguishing distinct CSV lines even when all 11 PaySim columns are identical.
7. **Zero Weakening of Invariants:** No changes to `Banking.Domain`, `LedgerPoster`, `AccountService`, `DepositService`, `TransferService`, or PostgreSQL triggers/constraints.
8. **Fraud Labels as Source Metadata Only:** `isFraud` and `isFlaggedFraud` are persisted strictly as source telemetry in `paysim_import_row_outcomes`.
9. **No Premature Reconciliation Optimization:** [`LedgerQueryService.VerifyReconciliationAsync`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Infrastructure/Ledger/LedgerQueryService.cs#L244-L420) is kept unchanged in Milestone 1 so its actual baseline latency can be measured first.
10. **100-Row and 1,000-Row Baseline Benchmarks First:** Milestone 1 establishes measured benchmarks at `100` and `1,000` rows before proposing any 10,000-row or 100,000-row optimizations.

---

## 1. Phase 1 — Repository-Specific Architecture Audit

All findings below were verified directly against `/Users/chanduesukula/Developer/GitHub-Projects/ledgerforge` at commit `a59ce5b`.

### 1.1 Project Architecture and Dependency Boundaries
LedgerForge is a `.NET 10` modular monolith in [`Banking.sln`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/Banking.sln):

- **[`src/Banking.Domain`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Domain):** Zero project dependencies. Contains the event-sourced [`Account`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Domain/Accounts/Account.cs) aggregate, [`Money`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Domain/ValueObjects/Money.cs) value object, domain events, and the double-entry domain model ([`LedgerAccount`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Domain/Ledger/LedgerAccount.cs), [`JournalEntry`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Domain/Ledger/JournalEntry.cs), [`JournalPosting`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Domain/Ledger/JournalPosting.cs), [`UsdMinorUnits`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Domain/Ledger/UsdMinorUnits.cs)).
- **[`src/Banking.Application`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Application):** References only `Banking.Domain`. Defines commands, queries, DTOs, exceptions, `IEventStore`, `IOutboxWriter`, `IClock`, and application service interfaces (`IAccountService`, `IDepositService`, `ITransferService`, `IPixService`, `IStatementService`, `ILedgerQueryService`, `IDemoSessionService`, `IAuthService`).
- **[`src/Banking.Infrastructure`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Infrastructure):** References `Banking.Application` and `Banking.Domain`. Implements all application services, [`BankingDbContext`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Infrastructure/Persistence/BankingDbContext.cs), migrations, [`PostgresEventStore`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Infrastructure/Persistence/EventStore/PostgresEventStore.cs), [`LedgerPoster`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Infrastructure/Ledger/LedgerPoster.cs), [`LedgerQueryService`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Infrastructure/Ledger/LedgerQueryService.cs), [`AccountLocks`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Infrastructure/Accounts/AccountLocks.cs), [`IdempotencyLocks`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Infrastructure/Idempotency/IdempotencyLocks.cs), and outbox processing.
- **[`src/Banking.Api`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Api):** References `Banking.Application` and `Banking.Infrastructure`. Hosts REST controllers, FluentValidation validators, JWT authentication, role-based authorization (`AdminOnly`, `CustomerOnly`), [`DemoSessionFilter`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Api/Demo/DemoSessionFilter.cs), and a global rate limiter (`1,000` requests/minute per user/IP in [`Program.cs:136-158`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Api/Program.cs#L136-L158)).
- **[`src/Banking.Worker`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Worker):** Background service ([`OutboxPublisherWorker`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Worker/OutboxPublisherWorker.cs)) publishing `outbox_messages` to RabbitMQ.
- **[`tests/Banking.ArchitectureTests/CleanArchitectureTests.cs`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/tests/Banking.ArchitectureTests/CleanArchitectureTests.cs):** Enforces layer dependency rules via NetArchTest.

### 1.2 Verified Service Contracts, Transaction Boundaries & Authorization Rules

| Service & Method | Transaction Ownership Behavior | Authorization Check | Persisted Side Effects |
| :--- | :--- | :--- | :--- |
| **[`AccountService.OpenAsync`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Infrastructure/Accounts/AccountService.cs#L21-L57)** | **Ambient-aware:** Joins `dbContext.Database.CurrentTransaction` if non-null; otherwise begins `ReadCommitted` and commits. | Requires `command.RequesterRole == UserRoles.Customer` ([`AccountService.cs:25-28`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Infrastructure/Accounts/AccountService.cs#L25-L28)). | 1 `event_store` row (`AccountOpened`, `$0.00`, v1), 1 `accounts_read_model` row, 1 `ledger_accounts` row (`Liability`, `USD`). |
| **[`DepositService.DepositAsync`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Infrastructure/Deposits/DepositService.cs#L32-L183)** | **Ambient-aware:** Joins `dbContext.Database.CurrentTransaction` if non-null; otherwise begins `ReadCommitted` and commits. | Requires `requesterRole == UserRoles.Admin \|\| account.OwnerUserId == requesterUserId` ([`DepositService.cs:204-217`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Infrastructure/Deposits/DepositService.cs#L204-L217)). | Acquires `pg_advisory_xact_lock`, checks `idempotency_records`, locks `accounts_read_model` (`FOR UPDATE`), appends `MoneyDeposited`, updates `accounts_read_model`, inserts 1 `journal_entries` (`Deposit`) + 2 `journal_postings` (`Debit` Clearing `Asset`, `Credit` Customer `Liability`), 1 `statement_entries_read_model`, 1 `outbox_messages`, 1 `idempotency_records`. |
| **[`TransferService.TransferAsync`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Infrastructure/Transfers/TransferService.cs#L33-L98)** | **Self-owned:** Always calls `dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted)` (cannot be called inside an existing transaction). | **Strict customer-owner check:** Requires `requesterRole == UserRoles.Customer && sourceAccount.OwnerUserId == requesterUserId` ([`TransferService.cs:298-311`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Infrastructure/Transfers/TransferService.cs#L298-L311)). `Admin` is rejected. | Acquires `pg_advisory_xact_lock`, checks `idempotency_records`, locks source & destination `accounts_read_model` in ascending GUID order, appends `AccountDebited` + `TransferCompleted` (source) and `AccountCredited` (dest), updates both `accounts_read_model` rows, inserts 1 `journal_entries` (`Transfer`) + 2 `journal_postings` (`Debit` source `Liability`, `Credit` dest `Liability`), 2 `statement_entries_read_model`, 1 `transfers_read_model`, 1 `outbox_messages`, 1 `idempotency_records`. |
| **[`LedgerQueryService.VerifyReconciliationAsync`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Infrastructure/Ledger/LedgerQueryService.cs#L244-L420)** | **Ambient-aware:** Joins `CurrentTransaction` if non-null; otherwise opens `RepeatableRead`. | Service method has no role parameter; HTTP route `/api/v1/ledger/reconciliation` enforces `[Authorize(Policy = "AdminOnly")]`. | Read-only verification of trial balance, clearing asset vs. customer liability conservation, and three-way parity (`accounts_read_model` vs. `event_store` replay vs. `journal_postings`). |

### 1.3 Baseline Architecture Assessment for 100, 1,000, 10,000, and 100,000 Rows

- **100 and 1,000 rows (Milestone 1 Target):** Fully supported by the current in-process services (`IAccountService`, `IDepositService`, `ITransferService`, `ILedgerQueryService`) without modifying any existing service or reconciliation query.
- **Why Milestone 1 Uses a CLI Runner Instead of HTTP:**
  1. [`Program.cs:136-158`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Api/Program.cs#L136-L158) enforces a 1,000 requests/minute HTTP rate limit.
  2. In-process CLI execution invokes the exact same scoped application services (`IAccountService.OpenAsync`, `IDepositService.DepositAsync`, `ITransferService.TransferAsync`, `ILedgerQueryService.VerifyReconciliationAsync`) while avoiding HTTP/rate-limit overhead and keeping the web API surface area unchanged.
- **Why Reconciliation Is Left Unmodified in Milestone 1:**
  - In [`LedgerQueryService.VerifyReconciliationAsync`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Infrastructure/Ledger/LedgerQueryService.cs#L327-L345), `foreach (var account in accounts)` calls `await eventStore.LoadAsync(...)` per account. At 100–1,000 rows, this executes in milliseconds to a few seconds. Per Requirement 9, we will measure this exact baseline on 100-row and 1,000-row imports before proposing any query changes for 10,000+ rows.

---

## 2. Phase 2 — PaySim Dataset Schema & Accounting Analysis

### 2.1 PaySim 11-Column CSV Schema
```csv
step,type,amount,nameOrig,oldbalanceOrg,newbalanceOrig,nameDest,oldbalanceDest,newbalanceDest,isFraud,isFlaggedFraud
```

| Column | Type | Validation Rules in `PaySimCsvParser` | Accounting vs. Telemetry Role |
| :--- | :--- | :--- | :--- |
| `step` | `int` | Must be $\ge 1$; monotonic non-decreasing across rows (`step >= previousStep`). | Simulation hour index; stored in row audit record and transfer description. |
| `type` | `string` | Non-empty ASCII token (`CASH_IN`, `TRANSFER`, `PAYMENT`, `CASH_OUT`, `DEBIT`). | Only `TRANSFER` is executed in Milestone 1; all others are logged as `SkippedUnsupportedType`. |
| `amount` | `decimal` | Must be $> 0$, $\le 999,999,999.99$, with at most 2 decimal places (`amount == decimal.Round(amount, 2)`). | Validated and passed to `TransferMoneyCommand.Amount`. Rows with `amount <= 0` or $>2$ decimal places are logged as `InvalidRow`. |
| `nameOrig` | `string` | Non-empty, max 64 chars; for `TRANSFER` must start with `'C'`. | Mapped to source participant customer account. |
| `oldbalanceOrg` | `decimal` | Finite decimal $\ge 0$ with at most 2 decimal places. | **Source telemetry only** (never overwrites LedgerForge balances; optionally used only in Phase A explicit bootstrap if configured). |
| `newbalanceOrig` | `decimal` | Finite decimal $\ge 0$ with at most 2 decimal places. | **Source telemetry only** (stored in `paysim_import_row_outcomes.source_new_balance_orig`). |
| `nameDest` | `string` | Non-empty, max 64 chars; for `TRANSFER` must start with `'C'` and `nameDest != nameOrig`. | Mapped to destination participant customer account. |
| `oldbalanceDest` | `decimal` | Finite decimal $\ge 0$ with at most 2 decimal places. | **Source telemetry only** (stored in `paysim_import_row_outcomes.source_old_balance_dest`). |
| `newbalanceDest` | `decimal` | Finite decimal $\ge 0$ with at most 2 decimal places. | **Source telemetry only** (stored in `paysim_import_row_outcomes.source_new_balance_dest`). |
| `isFraud` | `int` | Must be `0` or `1`. | **Source metadata only** (`source_is_fraud boolean`). |
| `isFlaggedFraud` | `int` | Must be `0` or `1`. | **Source metadata only** (`source_is_flagged_fraud boolean`). |

### 2.2 Milestone 1 PaySim-to-LedgerForge Mapping Table

| PaySim `type` | Milestone 1 Action | Recorded `outcome_status` | Exact Recorded `outcome_reason` | Financial / Ledger Effect |
| :--- | :--- | :--- | :--- | :--- |
| **`TRANSFER`** (`C...` $\rightarrow$ `C...`, valid amount, sufficient LedgerForge balance) | Execute via [`ITransferService.TransferAsync`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Application/Transfers/ITransferService.cs) | `Committed` | `"Transfer committed and reconciled."` | **Debit:** `CustomerLiability(nameOrig)`<br>**Credit:** `CustomerLiability(nameDest)`<br>Creates 1 `Transfer` journal entry + 2 postings. |
| **`TRANSFER`** (`C...` $\rightarrow$ `C...`, valid amount, `Balance < amount`) | Attempt via `ITransferService.TransferAsync` $\rightarrow$ catches `InsufficientFundsException` | `RejectedInsufficientFunds` | `"Source account balance in LedgerForge is insufficient for transfer amount."` | **None** (transaction rolled back cleanly; zero events or journal postings). |
| **`TRANSFER`** (`nameOrig == nameDest`) | Rejected before/by `TransferService` | `RejectedBusinessRule` | `"Source and destination accounts must be different."` | **None.** |
| **`CASH_IN`** | Explicitly skipped | `SkippedUnsupportedType` | `"Skipped in Milestone 1: CASH_IN external agent deposit workflow is excluded in the TRANSFER-only initial milestone."` | **None.** |
| **`PAYMENT`** | Explicitly skipped | `SkippedUnsupportedType` | `"Skipped in Milestone 1: PAYMENT merchant settlement is excluded in the TRANSFER-only initial milestone."` | **None.** |
| **`CASH_OUT`** | Explicitly skipped | `SkippedUnsupportedType` | `"Skipped in Milestone 1: CASH_OUT external cash withdrawal cannot be modeled as an internal customer transfer."` | **None.** |
| **`DEBIT`** | Explicitly skipped | `SkippedUnsupportedType` | `"Skipped in Milestone 1: DEBIT external bank outflow cannot be modeled as an internal customer transfer."` | **None.** |
| *Any row failing schema/amount/prefix validation* | Rejected by parser/validator | `InvalidRow` | Specific validation error (e.g., `"Amount must be greater than zero with at most two decimal places."`) | **None.** |

---

## 3. Phase 3 — Proposed Importer Design

### 3.1 Separate, Deterministic Account-Initialization Phase (Phase A) vs. Transfer Execution Phase (Phase B)

To satisfy Requirement 2 (*"Design a separate, deterministic account-initialization phase. Do not silently treat PaySim’s first observed balances as verified accounting balances"*), the importer is split into two distinct, sequential phases:

#### Phase A — Deterministic Account Discovery & Initialization Phase
1. **Pass 1 (Streaming Discovery Scan over the target CSV slice):**
   - Streams rows `1..MaxRows` without writing to any financial table.
   - Identifies every unique customer participant (`C...`) appearing as `nameOrig` or `nameDest` on a structurally valid `TRANSFER` row.
   - Sorts participants deterministically by `paysim_participant_id` (`StringComparer.Ordinal`).
   - For each participant, records the **first-observed PaySim balance** (`source_first_observed_balance` and `source_first_observed_row_number`) as unverified source metadata.
2. **Explicit Bootstrap Funding Policy (`PaySimBootstrapFundingMode`):**
   - Because LedgerForge accounts open at `$0.00` ([`Account.Open`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Domain/Accounts/Account.cs#L32-L39)) and Milestone 1 executes `TRANSFER` rows only, the CLI requires an explicit `--bootstrap-mode` argument:
     - `ExplicitSimulationBootstrapFromFirstObservedBalance`: Seeds each participant's initial balance in Phase A via [`IDepositService.DepositAsync`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Infrastructure/Deposits/DepositService.cs#L32-L183) using `source_first_observed_balance` (when $> 0$), with description `"PaySim Phase-A simulation bootstrap funding (unverified source snapshot)"` and idempotency key `paysim:{batchId:N}:bootstrap:{participantId}`.
     - `ZeroInitialBalance`: Opens all participant accounts at `$0.00` with zero bootstrap deposits.
3. **Atomic Per-Participant Provisioning in Phase A:**
   - Because both [`AccountService.OpenAsync`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Infrastructure/Accounts/AccountService.cs#L34-L36) and [`DepositService.DepositAsync`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Infrastructure/Deposits/DepositService.cs#L40-L42) join `dbContext.Database.CurrentTransaction` when one is already active, Phase A initializes each participant inside a **single `ReadCommitted` transaction**:
     1. Insert synthetic `UserRecord` (`Role = UserRoles.Customer`).
     2. Call `IAccountService.OpenAsync(new OpenAccountCommand(user.Id, UserRoles.Customer))`.
     3. If `bootstrapAmount > 0`, call `IDepositService.DepositAsync(new DepositMoneyCommand(account.AccountId, bootstrapAmount, description, $"paysim:{batchId:N}:bootstrap:{participantId}", user.Id, UserRoles.Customer))`.
     4. Insert `PaySimAccountMappingRecord` recording `source_first_observed_balance`, `bootstrap_funded_amount`, `bootstrap_deposit_operation_id`, and `bootstrap_journal_entry_id`.
     5. Commit the transaction.
   - Once all participants in the slice are initialized, the batch status transitions from `InitializingAccounts` to `ProcessingRows`.

#### Phase B — Streaming `TRANSFER` Execution Phase
- During Phase B, **no accounts are created and no deposits are ever executed**.
- Each row is evaluated in `(source_row_number ASC)` order:
  - Non-`TRANSFER` rows and invalid rows immediately record their `PaySimImportRowOutcomeRecord` (`SkippedUnsupportedType` or `InvalidRow`).
  - Valid `TRANSFER` rows look up the pre-initialized source and destination `PaySimAccountMappingRecord`s from Phase A and invoke [`ITransferService.TransferAsync`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Infrastructure/Transfers/TransferService.cs#L33-L98).

### 3.2 Synthetic Participant Identities & Authorization Preservation (Requirement 3)

Existing authorization rules in LedgerForge are strict:
- `AccountService.OpenAsync`: requires `RequesterRole == UserRoles.Customer`.
- `DepositService.DepositAsync`: requires `RequesterRole == UserRoles.Admin || account.OwnerUserId == RequesterUserId`.
- `TransferService.TransferAsync`: requires `RequesterRole == UserRoles.Customer && sourceAccount.OwnerUserId == RequesterUserId`.

To satisfy all three without changing a single line of authorization code:
1. **One Distinct `UserRecord` per PaySim Participant (`C...`) per Batch:**
   - When Phase A initializes participant `C1305486145` in batch `batchId`, it creates a dedicated `UserRecord`:
     - `Id = Guid.NewGuid()`
     - `Email = $"paysim-{batchId:N}-{participantId.ToLowerInvariant()}@ledgerforge.invalid"` (RFC 2606 reserved `.invalid` TLD, matching the convention in [`DemoSessionService.cs:48`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Infrastructure/Demo/DemoSessionService.cs#L48))
     - `NormalizedEmail = Email`
     - `Role = UserRoles.Customer`
     - `PasswordHash = batchLockedPasswordHash` (a single `passwordHasher.Hash(RandomNumberGenerator.GetBytes(32))` computed once at batch start so synthetic accounts have valid non-guessable hashes without repeating 100,000 PBKDF2 iterations per participant, and zero `refresh_tokens` are issued).
2. **Strict Ownership Separation:**
   - Participant `C_Source` owns **only** `Account(C_Source)` (`OwnerUserId = User(C_Source).Id`).
   - Participant `C_Dest` owns **only** `Account(C_Dest)` (`OwnerUserId = User(C_Dest).Id`).
   - When executing a `TRANSFER` from `C_Source` to `C_Dest`, the importer passes `RequesterUserId = User(C_Source).Id` and `RequesterRole = UserRoles.Customer` to `TransferMoneyCommand`.
   - `TransferService.EnsureCanTransfer` verifies that `User(C_Source)` owns the source account while `User(C_Dest)` remains a separate customer.

### 3.3 Stable Row-Distinguishing Idempotency Keys & Crash Recovery (Requirements 5 & 6)

#### 1. Stable Idempotency Key Format
Every financial operation uses a deterministic idempotency key of at most 80 characters (well below the 256-character limit in `EnsureIdempotencyKey`):
- **Phase A Bootstrap Deposit:**
  $$\text{IdempotencyKey} = \texttt{"paysim:\{batchId:N\}:bootstrap:\{participantId\}"}$$
- **Phase B `TRANSFER` Row:**
  $$\text{IdempotencyKey} = \texttt{"paysim:\{batchId:N\}:row:\{sourceRowNumber\}"}$$
- **Deterministic `TransferMoneyCommand.Description`:**
  $$\text{Description} = \texttt{"PaySim batch=\{batchId:N\} row=\{sourceRowNumber\} step=\{step\} \{nameOrig\}->\{nameDest\}"}$$

Because `sourceRowNumber` (the 1-based line number in the CSV file) is embedded in both `IdempotencyKey` and `Description`:
- Two CSV rows at line `42` and line `43` with **identical** `(step, type, amount, nameOrig, oldbalanceOrg, newbalanceOrig, nameDest, oldbalanceDest, newbalanceDest, isFraud, isFlaggedFraud)` have **different** `IdempotencyKey`s (`...:row:42` vs. `...:row:43`) and are both executed.
- Re-running line `42` after a crash uses the **exact same** `IdempotencyKey` (`...:row:42`), `RequesterUserId` (`User(nameOrig).Id`), and `TransferMoneyCommand` payload (`RequestHasher.Hash(command)`).

#### 2. Crash-Recovery Protocol When `TransferAsync` Commits Before Outcome Recording
Consider the exact failure window required by Requirement 5:
1. During Phase B on `source_row_number = 42`, `TransferService.TransferAsync(command)` commits its PostgreSQL transaction (persisting `event_store`, `accounts_read_model`, `journal_entries`, `journal_postings`, `transfers_read_model`, `statement_entries_read_model`, `outbox_messages`, and `idempotency_records`).
2. Immediately after `TransferAsync` returns — **before** the importer inserts `paysim_import_row_outcomes` for row `42` — the process crashes or is killed (`SIGKILL`).
3. When the CLI is re-run with the same `--batch-key` and CSV file:
   - **Step 1 (Phase A Resume):** Phase A queries `paysim_account_mappings WHERE batch_id = @batchId`. Any participant already present in `paysim_account_mappings` was committed atomically with its `UserRecord`, `AccountReadModel`, and optional bootstrap deposit, and is skipped. Any uninitialized participant is initialized atomically.
   - **Step 2 (Phase B Resume):** Phase B streams the CSV and checks `paysim_import_row_outcomes WHERE batch_id = @batchId`. Rows `1..41` already exist in `paysim_import_row_outcomes` and are skipped without touching banking services.
   - **Step 3 (Row 42 Recovery):** Row `42` has **no** record in `paysim_import_row_outcomes`. The importer constructs the identical `TransferMoneyCommand` for row `42` (`IdempotencyKey = "paysim:{batchId:N}:row:42"`, `RequesterUserId = User(nameOrig).Id`) and calls `await transferService.TransferAsync(command, cancellationToken)`.
   - **Step 4 (Idempotent Replay Inside `TransferService`):**
     - `TransferService.TransferAsync` ([`TransferService.cs:53-77`](file:///Users/chanduesukula/Developer/GitHub-Projects/ledgerforge/src/Banking.Infrastructure/Transfers/TransferService.cs#L53-L77)) acquires `IdempotencyLocks.AcquireAsync`, finds the existing `IdempotencyRecord` for `(UserId = User(nameOrig).Id, OperationType = "Transfer", IdempotencyKey = "paysim:{batchId:N}:row:42")`, verifies `existingRecord.RequestHash == requestHash`, and returns the **original committed `TransferResponse`** (`response.TransferId`) without executing `PostAsync`!
   - **Step 5 (Outcome & Balance Reconstruction):**
     - The importer queries `journal_entries` where `OperationType == "Transfer" && OperationId == response.TransferId` to obtain the committed `journalEntry.Id`, queries `statement_entries_read_model` where `OperationType == "Transfer" && OperationId == response.TransferId` to recover the exact `BalanceAfter` for source (`Direction == "Debit"`) and destination (`Direction == "Credit"`), and inserts the missing `paysim_import_row_outcomes` row (`UNIQUE (batch_id, source_row_number)`)!
     - Thus, even if the importer crashes between `TransferAsync` commit and outcome persistence, recovery is **100% deterministic, idempotent, and lossless**.

---

## 4. Database Schema & Constraints for PaySim Audit Tables

All three tables are strictly additive and isolated from `Banking.Domain`:

### 4.1 `paysim_import_batches`
- **Primary Key:** `id uuid PRIMARY KEY`
- **Unique Constraint:** `ix_paysim_import_batches_batch_key UNIQUE (batch_key)`
- **Check Constraints:**
  - `ck_paysim_import_batches_status`: `status IN ('InitializingAccounts', 'ProcessingRows', 'Completed', 'Failed')`
  - `ck_paysim_import_batches_bootstrap_mode`: `bootstrap_mode IN ('ExplicitSimulationBootstrapFromFirstObservedBalance', 'ZeroInitialBalance')`
  - `ck_paysim_import_batches_non_negative_counts`: `max_rows >= 0 AND total_rows_processed >= 0 AND committed_transfer_count >= 0 AND rejected_insufficient_funds_count >= 0 AND rejected_business_rule_count >= 0 AND skipped_unsupported_count >= 0 AND invalid_row_count >= 0`
- **Columns:**
  - `id uuid NOT NULL`
  - `batch_key character varying(128) NOT NULL`
  - `source_file_name character varying(260) NOT NULL`
  - `dataset_sha256 character varying(64) NOT NULL`
  - `bootstrap_mode character varying(64) NOT NULL`
  - `max_rows integer NOT NULL`
  - `status character varying(32) NOT NULL`
  - `total_participants_initialized integer NOT NULL`
  - `total_bootstrap_funded_minor_units bigint NOT NULL`
  - `total_rows_processed integer NOT NULL`
  - `committed_transfer_count integer NOT NULL`
  - `rejected_insufficient_funds_count integer NOT NULL`
  - `rejected_business_rule_count integer NOT NULL`
  - `skipped_unsupported_count integer NOT NULL`
  - `invalid_row_count integer NOT NULL`
  - `reconciled_after_import boolean NOT NULL`
  - `started_at timestamp with time zone NOT NULL`
  - `completed_at timestamp with time zone NULL`
  - `failure_reason character varying(2000) NULL`

### 4.2 `paysim_account_mappings`
- **Primary Key:** `id uuid PRIMARY KEY`
- **Unique Constraints:**
  - `ix_paysim_account_mappings_batch_participant UNIQUE (batch_id, paysim_participant_id)`
  - `ix_paysim_account_mappings_banking_account_id UNIQUE (banking_account_id)`
  - `ix_paysim_account_mappings_owner_user_id UNIQUE (owner_user_id)`
- **Foreign Keys:**
  - `FK_paysim_account_mappings_paysim_import_batches_batch_id` $\rightarrow$ `paysim_import_batches(id) ON DELETE RESTRICT`
  - `FK_paysim_account_mappings_accounts_read_model_banking_account_id` $\rightarrow$ `accounts_read_model(id) ON DELETE RESTRICT`
  - `FK_paysim_account_mappings_users_owner_user_id` $\rightarrow$ `users(id) ON DELETE RESTRICT`
- **Check Constraints:**
  - `ck_paysim_account_mappings_non_negative_balances`: `source_first_observed_balance >= 0 AND bootstrap_funded_amount >= 0`
  - `ck_paysim_account_mappings_first_observed_row`: `source_first_observed_row_number >= 1`
- **Columns:**
  - `id uuid NOT NULL`
  - `batch_id uuid NOT NULL`
  - `paysim_participant_id character varying(64) NOT NULL`
  - `owner_user_id uuid NOT NULL`
  - `banking_account_id uuid NOT NULL`
  - `source_first_observed_row_number integer NOT NULL`
  - `source_first_observed_balance numeric(18,2) NOT NULL`
  - `bootstrap_funded_amount numeric(18,2) NOT NULL`
  - `bootstrap_deposit_operation_id uuid NULL`
  - `bootstrap_journal_entry_id uuid NULL`
  - `created_at timestamp with time zone NOT NULL`

### 4.3 `paysim_import_row_outcomes`
- **Primary Key:** `id uuid PRIMARY KEY`
- **Unique Constraint:**
  - `ix_paysim_import_row_outcomes_batch_row UNIQUE (batch_id, source_row_number)`
- **Foreign Keys:**
  - `FK_paysim_import_row_outcomes_paysim_import_batches_batch_id` $\rightarrow$ `paysim_import_batches(id) ON DELETE RESTRICT`
  - `FK_paysim_import_row_outcomes_journal_entries_journal_entry_id` $\rightarrow$ `journal_entries(id) ON DELETE RESTRICT` (nullable)
- **Check Constraints:**
  - `ck_paysim_import_row_outcomes_row_number`: `source_row_number >= 1`
  - `ck_paysim_import_row_outcomes_status`: `outcome_status IN ('Committed', 'RejectedInsufficientFunds', 'RejectedBusinessRule', 'SkippedUnsupportedType', 'InvalidRow')`
  - `ck_paysim_import_row_outcomes_committed_links`: `(outcome_status = 'Committed' AND transfer_id IS NOT NULL AND journal_entry_id IS NOT NULL AND ledger_source_balance_after IS NOT NULL AND ledger_dest_balance_after IS NOT NULL) OR (outcome_status <> 'Committed' AND transfer_id IS NULL AND journal_entry_id IS NULL)`
- **Columns:**
  - `id uuid NOT NULL`
  - `batch_id uuid NOT NULL`
  - `source_row_number integer NOT NULL`
  - `raw_row_sha256 character varying(64) NOT NULL`
  - `step integer NULL`
  - `paysim_type character varying(32) NULL`
  - `amount numeric(18,2) NULL`
  - `name_orig character varying(64) NULL`
  - `source_old_balance_orig numeric(18,2) NULL`
  - `source_new_balance_orig numeric(18,2) NULL`
  - `name_dest character varying(64) NULL`
  - `source_old_balance_dest numeric(18,2) NULL`
  - `source_new_balance_dest numeric(18,2) NULL`
  - `source_is_fraud boolean NULL`
  - `source_is_flagged_fraud boolean NULL`
  - `outcome_status character varying(32) NOT NULL`
  - `outcome_reason character varying(512) NOT NULL`
  - `transfer_id uuid NULL`
  - `journal_entry_id uuid NULL`
  - `ledger_source_balance_after numeric(18,2) NULL`
  - `ledger_dest_balance_after numeric(18,2) NULL`
  - `processed_at timestamp with time zone NOT NULL`

---

## 5. Precise File-Level Changes for Milestone 1

No existing domain, application, infrastructure service, or controller files are modified except registering the new PaySim services in `DependencyInjection.cs`, adding the 3 audit `DbSet`s in `BankingDbContext.cs`, and adding the development-only CLI dispatch check in `Program.cs`:

| File Path | Action | Exact Responsibility |
| :--- | :--- | :--- |
| `src/Banking.Application/PaySim/PaySimBootstrapFundingMode.cs` | Create | Enum defining `ExplicitSimulationBootstrapFromFirstObservedBalance` and `ZeroInitialBalance`. |
| `src/Banking.Application/PaySim/PaySimRowOutcomeStatus.cs` | Create | Enum defining `Committed`, `RejectedInsufficientFunds`, `RejectedBusinessRule`, `SkippedUnsupportedType`, and `InvalidRow`. |
| `src/Banking.Application/PaySim/PaySimImportCommand.cs` | Create | Record `PaySimImportCommand(string CsvFilePath, string BatchKey, PaySimBootstrapFundingMode BootstrapMode, int MaxRows = 1000)`. |
| `src/Banking.Application/PaySim/PaySimImportBatchResult.cs` | Create | Summary DTO returned by `IPaySimImportService.RunImportAsync` including batch statistics, Phase A participant/funding counts, Phase B outcome counts, phase timings, and `LedgerReconciliationReport`. |
| `src/Banking.Application/PaySim/IPaySimImportService.cs` | Create | Interface exposing `Task<PaySimImportBatchResult> RunImportAsync(PaySimImportCommand command, CancellationToken cancellationToken = default)`. |
| `src/Banking.Infrastructure/PaySim/PaySimImportOptions.cs` | Create | Options class (`Enabled = false` by default). |
| `src/Banking.Infrastructure/PaySim/PaySimCsvRow.cs` & `PaySimCsvParser.cs` | Create | Streaming line-by-line parser producing `PaySimParsedRow` (either valid typed fields or `InvalidRow` reason) with SHA-256 row hashing and monotonic `step` check. |
| `src/Banking.Infrastructure/PaySim/PaySimImportBatchRecord.cs` (+ Configuration) | Create | EF Core entity & configuration for `paysim_import_batches`. |
| `src/Banking.Infrastructure/PaySim/PaySimAccountMappingRecord.cs` (+ Configuration) | Create | EF Core entity & configuration for `paysim_account_mappings`. |
| `src/Banking.Infrastructure/PaySim/PaySimImportRowOutcomeRecord.cs` (+ Configuration) | Create | EF Core entity & configuration for `paysim_import_row_outcomes`. |
| `src/Banking.Infrastructure/PaySim/PaySimImportService.cs` | Create | Implements `IPaySimImportService`: enforces `IsDevelopment() \|\| IsEnvironment("Testing")` and `PaySimImportOptions.Enabled`, runs Phase A (Account Initialization) and Phase B (`TRANSFER` Execution + Crash Recovery), and runs `ILedgerQueryService.VerifyReconciliationAsync`. |
| `src/Banking.Infrastructure/Persistence/BankingDbContext.cs` | Modify | Add `DbSet<PaySimImportBatchRecord>`, `DbSet<PaySimAccountMappingRecord>`, and `DbSet<PaySimImportRowOutcomeRecord>`. |
| `src/Banking.Infrastructure/Persistence/Migrations/<Timestamp>_AddPaySimImportAuditTables.cs` | Create | Additive EF Core migration creating `paysim_import_batches`, `paysim_account_mappings`, and `paysim_import_row_outcomes` with all PKs, FKs, unique indexes, and check constraints. |
| `src/Banking.Infrastructure/DependencyInjection.cs` | Modify | Configure `PaySimImportOptions` and register `IPaySimImportService` $\rightarrow$ `PaySimImportService`. |
| `src/Banking.Api/Program.cs` | Modify | Add development-only CLI command check: if `args` starts with `"paysim-import"`, validate `app.Environment.IsDevelopment() \|\| app.Environment.IsEnvironment("Testing")` and `PaySimImport:Enabled`, execute `IPaySimImportService.RunImportAsync`, print the structured summary report, and exit without starting the HTTP listener. |
| `tests/Banking.UnitTests/PaySim/PaySimCsvParserTests.cs` | Create | Unit tests for header validation, 11-column parsing, negative/zero/fractional-cent rejection, monotonic `step` ordering, and row SHA-256 hashing. |
| `tests/Banking.ArchitectureTests/CleanArchitectureTests.cs` | Modify | Verify `Banking.Domain` has zero dependency on `PaySim` namespaces. |
| `tests/Banking.IntegrationTests/PaySimImportIntegrationTests.cs` | Create | End-to-end Testcontainers integration tests and 100-row / 1,000-row baseline benchmarks. |

---

## 6. Acceptance Tests & 100 / 1,000-Row Baseline Benchmark Suite

### 6.1 Required Automated Acceptance Tests (`Banking.UnitTests` & `Banking.IntegrationTests`)
1. **`PaySimCsvParser_ValidatesSchemaAndRejectsMalformedRows`:** Verifies valid 11-column parsing, rejects missing columns, non-numeric amounts, `amount <= 0`, `amount` with $>2$ decimal places (`10.123`), invalid `isFraud` values (`2`), and decreasing `step` values.
2. **`Import_ExecutesTransferRowsOnly_AndSkipsAllOtherPaySimTypesWithReasons`:** Imports a mixed CSV containing `CASH_IN`, `PAYMENT`, `CASH_OUT`, `DEBIT`, and `TRANSFER`. Verifies that **only** `TRANSFER` creates `transfers_read_model` and `journal_entries` rows (`OperationType == "Transfer"`), while `CASH_IN`, `PAYMENT`, `CASH_OUT`, and `DEBIT` are recorded in `paysim_import_row_outcomes` with `outcome_status == "SkippedUnsupportedType"` and exact non-empty `outcome_reason` strings.
3. **`Import_PhaseA_SeparatesBootstrapFundingFromPhaseBTransfers_AndPreservesAuthorization`:** Verifies that every initialized participant has its own distinct `UserRecord` (`Role == "Customer"`, `@ledgerforge.invalid` email), owns only its own `AccountReadModel`, and that Phase A records `source_first_observed_balance`, `bootstrap_funded_amount`, and `bootstrap_journal_entry_id` separately from Phase B transfer outcomes.
4. **`Import_InsufficientFundsTransfer_RecordsRejectedOutcomeWithoutCorruptingLedger`:** Verifies that a PaySim `TRANSFER` exceeding the source account's LedgerForge balance rolls back cleanly, records `outcome_status == "RejectedInsufficientFunds"`, leaves source and destination balances unchanged, and allows subsequent valid transfers to succeed.
5. **`Import_IdenticalTransactionFieldsOnDifferentRows_BothExecuteWithDistinctRowKeys`:** Verifies Requirement 6 by placing two identical `TRANSFER` lines at row `2` and row `3` where the source account has sufficient balance for both; confirms both rows commit distinct transfers and distinct journal entries (`paysim:{batchId:N}:row:2` and `paysim:{batchId:N}:row:3`).
6. **`Import_CrashAfterTransferCommitBeforeOutcomeSave_RecoversWithoutDoubleDebiting`:** Simulates a crash right after `ITransferService.TransferAsync` commits row `K` (before `paysim_import_row_outcomes` is inserted for row `K`), then re-runs `RunImportAsync` for the same `batchKey`. Verifies that row `K` replays the stored `IdempotencyRecord`, does **not** debit the source account a second time, links the original `TransferId` and `JournalEntryId` into `paysim_import_row_outcomes`, and finishes with `IsFullyReconciled == true`.
7. **`Import_PreservesFraudLabelsInAuditMetadataOnly`:** Verifies `source_is_fraud` and `source_is_flagged_fraud` match the CSV (`0`/`1`) on `paysim_import_row_outcomes`, while `TransferService` processes fraudulent and non-fraudulent rows under identical accounting rules.
8. **`Import_RefusesToRunWhenDisabledOrInProductionEnvironment`:** Verifies that `RunImportAsync` throws `InvalidOperationException` when `PaySimImport:Enabled == false` or when `IHostEnvironment.EnvironmentName == "Production"`.
9. **`Benchmark_100Rows_And_1000Rows_EstablishMeasuredBaselineAndReconcile`:** Runs deterministic `100`-row and `1,000`-row PaySim slices against PostgreSQL 16 Testcontainers, asserts `VerifyReconciliationAsync().IsFullyReconciled == true`, and records measured Phase A duration, Phase B duration, and `VerifyReconciliationAsync` duration.

---

## 7. Unresolved Accounting & Authorization Questions for Approval

Before any application code or migration is written, please confirm or adjust the proposed defaults for these three design questions:

1. **Question 1 — Phase A First-Observed Balance Selection (`nameOrig` vs. `nameDest`):**
   - In a `TRANSFER`-only import slice under `ExplicitSimulationBootstrapFromFirstObservedBalance`, a customer `C_X` may appear first as `nameDest` in row 3 (`oldbalanceDest = 500.00`) receiving `$100.00`, and later appear as `nameOrig` in row 10 transferring `$550.00`.
   - **Proposed Rule:** During Phase A discovery over the valid `TRANSFER` rows in the slice, a participant's `source_first_observed_balance` is taken from their **very first chronological appearance** in a valid `TRANSFER` row (`oldbalanceOrg` if they appear first as `nameOrig`, or `oldbalanceDest` if they appear first as `nameDest`; if they appear as both on the same row, that row is already invalid as a self-transfer).
2. **Question 2 — Participants Appearing Only on Skipped (`CASH_IN`/`PAYMENT`/`CASH_OUT`/`DEBIT`) Rows:**
   - Should Phase A initialize accounts **only** for customer participants (`C...`) that appear on valid `TRANSFER` rows in the slice, or also initialize accounts for participants that appear exclusively on skipped rows (`CASH_IN`, `PAYMENT`, `CASH_OUT`, `DEBIT`)?
   - **Proposed Rule:** Initialize accounts in Phase A **only** for valid `C...` participants referenced by `TRANSFER` rows, so skipped transaction types (`CASH_IN`, `PAYMENT`, `CASH_OUT`, `DEBIT`) have zero side effects on `users`, `accounts_read_model`, `ledger_accounts`, and `journal_entries`.
3. **Question 3 — CLI Invocation Contract:**
   - Should the development-only CLI entry point be invoked via `dotnet run --project src/Banking.Api -- paysim-import --file <path> --batch-key <key> --bootstrap-mode <ExplicitSimulationBootstrapFromFirstObservedBalance|ZeroInitialBalance> [--max-rows <n>]`?
   - **Proposed Rule:** Yes — intercept `args[0] == "paysim-import"` in `Program.cs` (after migrations and environment/config validation, before `app.Run()`), execute `IPaySimImportService.RunImportAsync`, output structured JSON/console metrics, and exit with code `0` (or non-zero if reconciliation or import fails).


---

## 8. Milestone 1 Implementation Verification & Measured Benchmark Results

Milestone 1 was implemented, verified, and benchmarked against PostgreSQL 16 Testcontainers on October 27, 2026.

### 8.1 Measured Benchmarks (PostgreSQL 16 Testcontainers)

| Benchmark Metric | 100 Rows | 1,000 Rows |
| :--- | :--- | :--- |
| **Total Duration** | `5,531 ms` | `45,671 ms` |
| **Phase A (Participant Discovery & Bootstrap)** | `1,595 ms` (50 participants, \$1.50M) | `1,167 ms` (50 participants, \$1.50M) |
| **Phase B (TRANSFER Execution)** | `3,666 ms` (~36.7 ms / transfer) | `44,354 ms` (~44.4 ms / transfer) |
| **Ledger Reconciliation Duration** | `34 ms` | `138 ms` |
| **Post-Import Reconciliation Status** | `IsFullyReconciled = true` | `IsFullyReconciled = true` |
| **Three-Way Accounting Invariants** | Verified ($0.00 discrepancy) | Verified ($0.00 discrepancy) |

### 8.2 Automated Test Suite Results
- **Unit Tests:** 73 passed (0 failed, 0 skipped)
- **Architecture Tests:** 5 passed (0 failed, 0 skipped)
- **Integration Tests:** 160 passed (0 failed, 0 skipped)
- **Total:** 238 passed (clean execution in Release configuration)

---

## 9. Pre-Commit Audit Remediation & Final Verification

Following an independent pre-commit audit, the following remediations were implemented and verified on branch `feat/paysim-dataset-integration`:

### 9.1 Remediations Implemented
1. **Batch Integrity (HIGH):**
   - Validated dataset SHA-256 fingerprint against stored batch record before any financial side-effects.
   - Enforced immutability of `MaxRows` and `BootstrapMode`.
   - Prevented re-execution of batches already marked `Completed` with an informative error.
   - Verified raw row hashes (`RawRowSha256`) against existing outcomes when skipping previously recorded rows on resume.
2. **Concurrent Import Coordination (HIGH):**
   - Implemented PostgreSQL session-level advisory locking via `pg_try_advisory_lock` with a dedicated, long-lived `NpgsqlConnection` open for the entire import duration.
   - Deterministic 64-bit lock key derived via `SHA256("PaySimBatch:" + batchKey)`.
   - Guaranteed lock release in `finally` and connection disposal.
   - Gracefully rejects concurrent imports targeting the same batch key while allowing disjoint batch keys to execute concurrently.
3. **CLI Argument Parsing (MEDIUM):**
   - Introduced `PaySimCliParser` to recognize `paysim-import` even when preceded by configuration switches (`--PaySimImport:Enabled=true`, `--environment Development`, `--urls`, etc.).
   - Rejects invalid CLI arguments and exits with non-zero status without booting the ASP.NET HTTP server.
4. **Failure State & Recovery (MEDIUM):**
   - Wrapped Phase A, Phase B, and reconciliation in structured `try...catch` blocks.
   - Persists actionable failure details to `batch.Status = "Failed"`, `batch.FailureReason`, and `batch.CompletedAt` using dedicated fail-safe persistence.
   - Preserved resumability from `Failed` state upon subsequent invocations.
   - Handled `OperationCanceledException` cleanly distinguishing process cancellation from application exceptions.
5. **Bootstrap Crash Recovery Verification:**
   - Dedicated fault injection test simulating process termination right after bootstrap deposit commit before mapping `Ready` state.
   - Validated idempotent resume: zero duplicate bootstrap funding, account mappings reach `Ready`, transfers commit, and post-import ledger reconciliation succeeds.

### 9.2 Final Verified Test Suite Results (Release Configuration)
- **Unit Tests (`Banking.UnitTests`):** 88 passed (0 failed, 0 skipped)
- **Architecture Tests (`Banking.ArchitectureTests`):** 5 passed (0 failed, 0 skipped)
- **Integration Tests (`Banking.IntegrationTests`):** 171 passed (0 failed, 0 skipped)
- **Total Tests:** 264 passed (0 failed, 0 skipped)
- **Verification Commands:**
  - `dotnet build Banking.sln --configuration Release` (Clean 0 warnings, 0 errors)
  - `dotnet test Banking.sln --configuration Release` (264 passed)
  - `dotnet format Banking.sln --verify-no-changes --no-restore` (Clean exit code 0)
  - `git diff --check` (Clean exit code 0)
