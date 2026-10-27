# LedgerForge Current-State Repository Audit

**Audit Date:** October 21, 2026
**Repository Path:** `/Users/chanduesukula/Developer/GitHub-Projects/ledgerforge`
**Inspected Branch / HEAD Commit:** `feat/double-entry-ledger` (`f09f370`, 3 commits ahead of `main` `df33bc4`)
**Total Commits Inspected:** 19 commits (2026-10-14 to 2026-10-19)
**Source Modifications Performed:** None (read-only audit; test execution ran against an isolated scratch copy)

---

## Epistemic Classification Standard

All findings in this document are explicitly classified using four strict categories:

- **VERIFIED FACT:** Directly supported by repository source code, database migrations, configuration files, git history, or automated test execution recorded during this audit.
- **REASONABLE INFERENCE:** Technical conclusion derived directly from verified repository code paths, SQL queries, or runtime configurations.
- **FUTURE SCENARIO:** Plausible 2027–2028 architectural or operational trajectory not yet present in the codebase.
- **UNKNOWN:** Cannot be verified from repository contents or local test execution alone.

---

## 1. Existing Architecture and Technologies

### 1.1 Solution Structure and Codebase Metrics (VERIFIED FACT)

The repository is a C# / .NET 10 modular monolith (`Banking.sln`) paired with a background outbox publisher worker and a React 19 interactive demo frontend:

| Project / Directory | Target / Stack | Tracked Files / Size | Architectural Role | File-Path Evidence |
|---|---|---|---|---|
| `src/Banking.Domain` | `.NET 10.0` (`net10.0`) | 23 C# files | Pure domain aggregates (`Account`), value objects (`Money`, `AccountId`, `UserId`), domain events, and foundational double-entry ledger domain types (`JournalEntry`, `JournalPosting`, `LedgerAccount`, `UsdMinorUnits`) | [Banking.Domain.csproj](../../src/Banking.Domain/Banking.Domain.csproj), [Account.cs](../../src/Banking.Domain/Accounts/Account.cs) |
| `src/Banking.Application` | `.NET 10.0` (`net10.0`) | 45 C# files | Use-case service interfaces, command/query records, DTO responses, domain/application exceptions, and integration event contracts | [Banking.Application.csproj](../../src/Banking.Application/Banking.Application.csproj) |
| `src/Banking.Infrastructure` | `.NET 10.0` (`net10.0`) | 45 non-migration C# files + 21 migration files | EF Core 10.0.13 (`BankingDbContext`), PostgreSQL event store (`PostgresEventStore`), Dapper 2.1.35 statement queries, advisory/row lock helpers, transactional outbox claimer/completion, PBKDF2/SHA-256 auth services, and ledger EF configurations | [Banking.Infrastructure.csproj](../../src/Banking.Infrastructure/Banking.Infrastructure.csproj), [DependencyInjection.cs](../../src/Banking.Infrastructure/DependencyInjection.cs) |
| `src/Banking.Api` | `.NET 10.0` (`Microsoft.NET.Sdk.Web`) | 19 C# files | ASP.NET Core Web API controllers (`/api/v1/*`), JWT bearer authentication, RBAC policies, FluentValidation 11.3.1, fixed-window rate limiter, correlation ID middleware, Serilog 8.0.3, OpenTelemetry 1.19.1, and demo session filter | [Banking.Api.csproj](../../src/Banking.Api/Banking.Api.csproj), [Program.cs](../../src/Banking.Api/Program.cs) |
| `src/Banking.Worker` | `.NET 10.0` (`Microsoft.NET.Sdk.Worker`) | 2 C# files | `OutboxPublisherWorker` (`BackgroundService`) polling `outbox_messages` and publishing to RabbitMQ via MassTransit 8.2.5 | [Banking.Worker.csproj](../../src/Banking.Worker/Banking.Worker.csproj), [OutboxPublisherWorker.cs](../../src/Banking.Worker/OutboxPublisherWorker.cs) |
| `tests/Banking.UnitTests` | `.NET 10.0`, xUnit 2.5.3 | 7 C# files (44 test cases) | Domain unit tests for `Money`, `Account`, transfers, and double-entry `JournalEntry`/`LedgerAccount`/`UsdMinorUnits` | [Banking.UnitTests.csproj](../../tests/Banking.UnitTests/Banking.UnitTests.csproj) |
| `tests/Banking.ArchitectureTests` | `.NET 10.0`, NetArchTest 1.3.2 | 1 C# file (4 test cases) | Enforces Clean Architecture layer dependency direction and prohibits controllers from referencing `BankingDbContext` | [CleanArchitectureTests.cs](../../tests/Banking.ArchitectureTests/CleanArchitectureTests.cs) |
| `tests/Banking.IntegrationTests` | `.NET 10.0`, Testcontainers 4.16.0 | 20 C# files (119 test cases) | Full-stack integration tests against real PostgreSQL 16, Redis 7, and RabbitMQ 3 containers | [Banking.IntegrationTests.csproj](../../tests/Banking.IntegrationTests/Banking.IntegrationTests.csproj), [BankingApiFactory.cs](../../tests/Banking.IntegrationTests/Support/BankingApiFactory.cs) |
| `frontend/` | React 19, TypeScript 5.7, Vite 8.0.5, Tailwind 4, Playwright 1.58 | 1,852 LOC across `frontend/src/*` | Interactive local banking UI and Playwright end-to-end browser demo suite | [package.json](../../frontend/package.json), [App.tsx](../../frontend/src/App.tsx) |

Across `src/`, non-migration C# source files total **11,677 lines** (including migration snapshots/designers, total C# in `src/` is ~17k lines), and `tests/` contains **4,282 lines** of C# test code.

### 1.2 Architectural Pattern Versus Implementation Reality (VERIFIED FACT)

1. **Clean Architecture & CQRS-Style Separation:**
   - **VERIFIED FACT:** `Banking.Domain` has zero external NuGet dependencies ([Banking.Domain.csproj](../../src/Banking.Domain/Banking.Domain.csproj#L1-L8)). `Banking.Application` defines command/query contracts (`OpenAccountCommand`, `DepositMoneyCommand`, `TransferMoneyCommand`, `PayPixCommand`, `GetStatementQuery`) without referencing EF Core or infrastructure libraries ([CleanArchitectureTests.cs](../../tests/Banking.ArchitectureTests/CleanArchitectureTests.cs#L13-L56)).
   - **VERIFIED FACT:** Contrary to classic MediatR-based CQRS pipelines, `Banking.Infrastructure` implements service classes (`AccountService`, `DepositService`, `TransferService`, `PixService`, `StatementService`) injected directly into ASP.NET Core controllers ([DependencyInjection.cs](../../src/Banking.Infrastructure/DependencyInjection.cs#L41-L75)).
   - **VERIFIED FACT:** Only `StatementService.GetStatementAsync` uses Dapper (`connection.QueryAsync<StatementEntryRow>`) for read queries ([StatementService.cs](../../src/Banking.Infrastructure/Statements/StatementService.cs#L36-L65)). All other read paths (`AccountService.GetAccountsAsync`, `AccountService.GetByIdAsync`, `TransferService.GetByIdAsync`, `PixService.GetKeysAsync`) use EF Core `.AsNoTracking()` queries against read-model tables.

2. **Event-Sourced Account Aggregate with Synchronous Read-Model Projections:**
   - **VERIFIED FACT:** Account state is event-sourced via `event_store` (`PostgresEventStore`) using seven domain events: `AccountOpened`, `AccountActivated`, `AccountDeactivated`, `MoneyDeposited`, `AccountDebited`, `AccountCredited`, and `TransferCompleted` ([Account.cs](../../src/Banking.Domain/Accounts/Account.cs#L158-L194)).
   - **VERIFIED FACT:** Projections (`accounts_read_model`, `statement_entries_read_model`, `transfers_read_model`) are updated **synchronously inside the same PostgreSQL transaction** as the event store append ([DepositService.cs](../../src/Banking.Infrastructure/Deposits/DepositService.cs#L103-L168), [TransferService.cs](../../src/Banking.Infrastructure/Transfers/TransferService.cs#L147-L225)). There is no asynchronous projection builder or event stream replay tool to rebuild read models.

3. **Declared vs. Actual Dependency Usage (Redis & RabbitMQ):**
   - **VERIFIED FACT (Unused Redis Dependency):** `docker-compose.yml` starts `redis:7-alpine` ([docker-compose.yml](../../docker-compose.yml#L66-L75)) and `BankingApiFactory` starts a `RedisContainer` and injects `ConnectionStrings:Redis` ([BankingApiFactory.cs](../../tests/Banking.IntegrationTests/Support/BankingApiFactory.cs#L27-L28)). However, neither `Banking.Api.csproj` nor `Banking.Infrastructure.csproj` references `StackExchange.Redis` or any Redis library, and zero C# source files in `src/` read `ConnectionStrings:Redis` or connect to Redis. Rate limiting uses ASP.NET Core's in-memory `PartitionedRateLimiter` ([Program.cs](../../src/Banking.Api/Program.cs#L108-L127)), and idempotency/locking use PostgreSQL (`idempotency_records`, `pg_advisory_xact_lock`).
   - **VERIFIED FACT (One-Way Outbox Publication Without Consumers):** `Banking.Worker` polls `outbox_messages` and publishes `MoneyDepositedIntegrationEvent`, `TransferCompletedIntegrationEvent`, and `PixPaymentCompletedIntegrationEvent` to RabbitMQ via MassTransit ([OutboxPublisherWorker.cs](../../src/Banking.Worker/OutboxPublisherWorker.cs#L121-L135)). However, `Banking.Worker/Program.cs` registers zero consumers (`AddConsumer` or `ReceiveEndpoint` is absent) ([Banking.Worker/Program.cs](../../src/Banking.Worker/Program.cs#L9-L28)). Published messages go to RabbitMQ exchanges with no application subscribers outside integration test harnesses ([OutboxRabbitMqDeliveryTests.cs](../../tests/Banking.IntegrationTests/OutboxRabbitMqDeliveryTests.cs)).

---

## 2. Implemented Financial Ledger Capabilities

### 2.1 Database Schema Inventory (VERIFIED FACT)

Across 10 EF Core migrations ([Migrations](../../src/Banking.Infrastructure/Persistence/Migrations)), PostgreSQL holds 13 tables:

| Table Name | Migration Introduced | Purpose | Primary & Unique Constraints |
|---|---|---|---|
| `event_store` | `20260529004247_InitialEventStore` | Append-only event stream for `Account` aggregates | PK `(id)`, Unique `(aggregate_id, aggregate_version)` |
| `users` | `20260529123816_AddAuthTables` | Customer and Admin identities | PK `(id)`, Unique `(normalized_email)` |
| `refresh_tokens` | `20260529123816_AddAuthTables` | SHA-256 hashed refresh tokens with rotation tracking | PK `(id)`, Unique `(token_hash)`, FK `user_id` |
| `accounts_read_model` | `20260529125240_AddAccountsReadModel` | Synchronous account projection (`balance numeric(18,2)`, `status`, `version`) | PK `(id)`, Index `(owner_user_id)` |
| `idempotency_records` | `20260529125540_AddIdempotencyRecords` | Stored HTTP responses and SHA-256 request hashes | PK `(id)`, Unique `(user_id, operation_type, idempotency_key)` |
| `transfers_read_model` | `20260529125847_AddTransfersReadModel` | Synchronous projection of completed transfers | PK `(id)` |
| `statement_entries_read_model` | `20260529130149_AddStatementEntriesReadModel` | Synchronous credit/debit line items with `balance_after` | PK `(id)`, Index `(account_id, occurred_on)` |
| `pix_keys` | `20260529130622_AddPixKeys` | Simulated PIX aliases (`Email`, `FakeCpf`, `Phone`, `Random`) | PK `(id)`, Unique `(normalized_key)` |
| `outbox_messages` | `20260529130948_AddOutboxMessages` + `20261014200413_AddOutboxProcessingLeases` | Transactional outbox with 60s lease tokens and retry schedule | PK `(id)`, Index `(status, next_attempt_at, lease_expires_at, occurred_on)` |
| `demo_sessions` | `20261015192318_AddDemoSessions` | Rate-limited public sandbox sessions with write budgets | PK `(user_id)` |
| `ledger_accounts` | `20261019185948_AddDoubleEntryLedger` | Double-entry ledger accounts (`Asset` or `Liability`, `USD`) | PK `(id)`, Unique `(banking_account_id)` |
| `journal_entries` | `20261019185948_AddDoubleEntryLedger` | Double-entry journal headers | PK `(id)`, Unique `(operation_type, operation_id)` |
| `journal_postings` | `20261019185948_AddDoubleEntryLedger` | Double-entry debit/credit legs (`amount_minor_units bigint`) | PK `(id)`, FKs to `journal_entries` and `ledger_accounts` |

### 2.2 Feature Implementation Status Matrix (VERIFIED FACT)

| Capability | Status | Evidence & Technical Assessment |
|---|---|---|
| Customer Registration, Login, JWT & Atomic Refresh Token Rotation | **Implemented** | [AuthService.cs](../../src/Banking.Infrastructure/Auth/AuthService.cs#L76-L119) uses `ExecuteUpdateAsync` predicate checking `RevokedOn == null && ExpiresOn > now` inside a `ReadCommitted` transaction to prevent concurrent refresh token reuse ([RefreshTokenRotationTests.cs](../../tests/Banking.IntegrationTests/RefreshTokenRotationTests.cs)). However, compromised token replay does not revoke the descendant token family, and `LogoutAsync` only revokes the refresh token while active access JWTs remain valid up to 15 minutes. |
| Account Opening, Activation & Deactivation | **Implemented** | [AccountService.cs](../../src/Banking.Infrastructure/Accounts/AccountService.cs#L19-L121) wraps `OpenAsync`, `ActivateAsync`, and `DeactivateAsync` in `ReadCommitted` transactions, acquires `FOR UPDATE` locks on `accounts_read_model`, and appends events atomically with read-model updates ([AccountAtomicityTests.cs](../../tests/Banking.IntegrationTests/AccountAtomicityTests.cs)). |
| Single-Currency Deposits (`POST /api/v1/deposits`) | **Implemented (Single-Entry / Event-Sourced)** | [DepositService.cs](../../src/Banking.Infrastructure/Deposits/DepositService.cs#L30-L173) validates `Idempotency-Key`, acquires transaction-scoped advisory and row locks, rehydrates `Account`, appends `MoneyDeposited`, updates `accounts_read_model`, inserts `StatementEntryReadModel` and `IdempotencyRecord`, and enqueues `MoneyDepositedIntegrationEvent`. **Does not write to `journal_entries` or `journal_postings`**. |
| Internal Account Transfers (`POST /api/v1/transfers`) | **Implemented (Event-Sourced Dual-Aggregate)** | [TransferService.cs](../../src/Banking.Infrastructure/Transfers/TransferService.cs#L31-L226) locks source and destination accounts in deterministic GUID order, appends `AccountDebited` + `TransferCompleted` on source and `AccountCredited` on destination, updates both read models, inserts two statement entries and `TransferReadModel`, and enqueues `TransferCompletedIntegrationEvent`. **Does not write to `journal_entries` or `journal_postings`**. |
| Simulated PIX Alias Registry & Payments (`POST /api/v1/pix/payments`) | **Implemented (Internal Alias Lookup)** | [PixService.cs](../../src/Banking.Infrastructure/Pix/PixService.cs#L87-L193) resolves a local `pix_keys` row and delegates within the same PostgreSQL transaction to `TransferService.PostAsync`, emitting `PixPaymentCompletedIntegrationEvent`. No external payment rail, settlement state machine, or webhook ingress exists. |
| Account Statements (`GET /api/v1/accounts/{id}/statement`) | **Implemented (With Pagination Flaw)** | [StatementService.cs](../../src/Banking.Infrastructure/Statements/StatementService.cs#L37-L65) queries `statement_entries_read_model` via Dapper using `ORDER BY occurred_on DESC LIMIT @PageSize OFFSET @Offset`. Missing a secondary deterministic tie-breaker (`id DESC`) and total-count metadata. |
| Transactional Outbox & Lease-Based Worker | **Implemented (At-Least-Once Publisher)** | [OutboxMessageClaimer.cs](../../src/Banking.Infrastructure/Outbox/OutboxMessageClaimer.cs#L65-L114) uses `FOR UPDATE SKIP LOCKED` with a 60-second `lease_expires_at` and `lease_token` fencing in [OutboxMessageCompletion.cs](../../src/Banking.Infrastructure/Outbox/OutboxMessageCompletion.cs#L10-L71), exponential backoff (`2^attempt` seconds), and quarantine (`Failed`) after 5 attempts. |
| Isolated Public Demo Sessions (`POST /api/v1/demo/sessions`) | **Implemented** | [DemoSessionService.cs](../../src/Banking.Infrastructure/Demo/DemoSessionService.cs) and [DemoSessionFilter.cs](../../src/Banking.Api/Demo/DemoSessionFilter.cs) provision ephemeral demo users with checking/savings accounts, enforce per-IP/per-day session caps via `pg_advisory_xact_lock(748310052)`, and cap demo writes. |
| Double-Entry General Ledger (`ledger_accounts`, `journal_entries`, `journal_postings`) | **Partially Implemented (Foundation Only — Unwired)** | Domain classes ([Banking.Domain/Ledger](../../src/Banking.Domain/Ledger)), EF Core mappings ([Banking.Infrastructure/Ledger](../../src/Banking.Infrastructure/Ledger)), and PostgreSQL triggers ([20261019185948_AddDoubleEntryLedger.cs](../../src/Banking.Infrastructure/Persistence/Migrations/20261019185948_AddDoubleEntryLedger.cs)) exist and are tested in isolation, **but are completely disconnected from `AccountService`, `DepositService`, `TransferService`, and `PixService`**. |
| Reversals, Refunds, Holds/Pending Authorizations, Settlement & Reconciliation | **Absent** | Zero domain classes, tables, endpoints, or background jobs exist for compensating journal reversals, two-phase holds (`pending` -> `posted`/`voided`), external settlement batches, or automated reconciliation between `event_store`, `journal_postings`, and `accounts_read_model`. |

---

## 3. Double-Entry Accounting Correctness

### 3.1 What Exists on `feat/double-entry-ledger` (VERIFIED FACT)

Commits `67cc062`, `b3e1bd1`, and `f09f370` (dated 2026-10-19) introduced the double-entry foundation:

1. **Domain Layer Invariants:**
   - [`UsdMinorUnits.FromDecimal`](../../src/Banking.Domain/Ledger/UsdMinorUnits.cs#L5-L28) converts positive `decimal` USD amounts into `long` minor units (cents), rejecting `<= 0`, fractional cents (`cents != decimal.Truncate(cents)`), and overflow (`> long.MaxValue / 100m`).
   - [`LedgerAccount`](../../src/Banking.Domain/Ledger/LedgerAccount.cs#L25-L47) enforces that customer accounts are `LedgerAccountType.Liability` with a non-empty `BankingAccountId`, and simulated clearing accounts are `LedgerAccountType.Asset` with a `null` `BankingAccountId`.
   - [`JournalPosting`](../../src/Banking.Domain/Ledger/JournalPosting.cs#L5-L27) requires non-empty `AccountId`, valid `PostingDirection` (`Debit` or `Credit`), positive 2-decimal `Amount`, and `"USD"` currency.
   - [`JournalEntry.Create`](../../src/Banking.Domain/Ledger/JournalEntry.cs#L23-L45) requires a non-empty `Id`, at least 2 postings, single currency, `debits > 0`, `credits > 0`, and `debits == credits`.

2. **Database-Level Enforcement in PostgreSQL:**
   - [`20261019185948_AddDoubleEntryLedger.cs`](../../src/Banking.Infrastructure/Persistence/Migrations/20261019185948_AddDoubleEntryLedger.cs#L14-L181) creates `ledger_accounts`, `journal_entries`, and `journal_postings` with:
     - Check constraints: `amount_minor_units > 0`, `direction IN ('Debit', 'Credit')`, `currency = 'USD'`, and `(account_type = 'Liability' AND banking_account_id IS NOT NULL) OR (account_type = 'Asset' AND banking_account_id IS NULL)`.
     - Unique indexes: `IX_journal_entries_operation_type_operation_id` on `(operation_type, operation_id)` and `IX_ledger_accounts_banking_account_id` on `(banking_account_id)`.
     - **Deferrable Constraint Triggers (`DEFERRABLE INITIALLY DEFERRED`):** `ledger_entry_balance_guard` (AFTER INSERT on `journal_entries`) and `ledger_posting_balance_guard` (AFTER INSERT OR UPDATE OR DELETE on `journal_postings`) execute PL/pgSQL function `ledger_check_journal_balance()`, which verifies at transaction `COMMIT` time that `posting_count >= 2`, `debit_total > 0`, `credit_total > 0`, and `debit_total = credit_total` (raising SQLSTATE `23514` if violated).
     - **Immutability Triggers:** `ledger_entries_immutable`, `ledger_postings_immutable`, and `ledger_accounts_immutable` execute `ledger_reject_mutation()` BEFORE UPDATE OR DELETE on all three tables, raising `'Ledger records are immutable; post a reversal instead'` (SQLSTATE `23514`).

### 3.2 Critical Accounting Gaps and Flaws (VERIFIED FACT & REASONABLE INFERENCE)

1. **Zero Application Wiring (VERIFIED FACT):**
   - Searching `src/Banking.Application`, `src/Banking.Infrastructure`, and `src/Banking.Api` confirms that `BankingDbContext.LedgerAccounts`, `BankingDbContext.JournalEntries`, and `BankingDbContext.JournalPostings` ([BankingDbContext.cs](../../src/Banking.Infrastructure/Persistence/BankingDbContext.cs#L37-L41)) are **never read or written** by `AccountService`, `DepositService`, `TransferService`, or `PixService`.
   - When a customer opens an account, deposits \$100, or transfers \$30 via the API, **zero rows** are inserted into `ledger_accounts`, `journal_entries`, or `journal_postings`.
   - Furthermore, deposits in `DepositService` currently create money out of thin air via a single-sided `MoneyDeposited` event without debiting an external clearing/settlement asset account ([DepositService.cs](../../src/Banking.Infrastructure/Deposits/DepositService.cs#L101-L149)) and generate a throwaway `OperationId = Guid.NewGuid()` for `StatementEntryReadModel` that is not persisted in `MoneyDeposited` or `DepositResponse`.

2. **Representation Mismatch Between Domain and Persistence (VERIFIED FACT):**
   - `JournalPosting` in `Banking.Domain` stores `decimal Amount` ([JournalPosting.cs](../../src/Banking.Domain/Ledger/JournalPosting.cs#L31)), whereas `JournalPostingRecord` in `Banking.Infrastructure` stores `long AmountMinorUnits` ([JournalPostingRecord.cs](../../src/Banking.Infrastructure/Ledger/JournalPostingRecord.cs)). Meanwhile, `Money` in `Banking.Domain` ([Money.cs](../../src/Banking.Domain/ValueObjects/Money.cs#L16)) silently rounds arbitrary input decimals using `decimal.Round(amount, 2, MidpointRounding.ToEven)` instead of rejecting inputs with more than 2 decimal places (unlike `UsdMinorUnits.FromDecimal`, which throws `ArgumentException` on fractional cents). Thus, a request for `10.005` is silently rounded to `10.00` by `Money`, creating a discrepancy between API validation and strict minor-unit accounting.

3. **Same-Account Self-Balancing Bypass in `JournalEntry` and PL/pgSQL Trigger (REASONABLE INFERENCE):**
   - Neither `JournalEntry.Create` ([JournalEntry.cs](../../src/Banking.Domain/Ledger/JournalEntry.cs#L23-L45)) nor `ledger_check_journal_balance()` ([20261019185948_AddDoubleEntryLedger.cs](../../src/Banking.Infrastructure/Persistence/Migrations/20261019185948_AddDoubleEntryLedger.cs#L103-L142)) prevents a journal entry from debiting and crediting the **exact same `ledger_account_id`** for the same amount (e.g., Debit Account A \$100, Credit Account A \$100). In `LedgerIntegrityTests.cs` ([LedgerIntegrityTests.cs](../../tests/Banking.IntegrationTests/LedgerIntegrityTests.cs#L36-L43)), both test accounts are created as `Asset` accounts with `banking_account_id = NULL`.

---

## 4. Transaction Atomicity and Idempotency

### 4.1 Transaction Boundaries (VERIFIED FACT)

- **`AccountService` ([AccountService.cs](../../src/Banking.Infrastructure/Accounts/AccountService.cs#L31-L120)):** `OpenAsync`, `ActivateAsync`, and `DeactivateAsync` execute inside explicit `IsolationLevel.ReadCommitted` transactions (joining an ambient transaction if invoked by `DemoSessionService.ProvisionAsync`). Both `event_store` and `accounts_read_model` commits share this transaction boundary. Verified by 5 tests in [AccountAtomicityTests.cs](../../tests/Banking.IntegrationTests/AccountAtomicityTests.cs).
- **`DepositService` ([DepositService.cs](../../src/Banking.Infrastructure/Deposits/DepositService.cs#L38-L169)):** Wraps advisory lock acquisition, idempotency check, `FOR UPDATE` account lock, event append, `accounts_read_model` update, `statement_entries_read_model` insert, `outbox_messages` insert, and `idempotency_records` insert in a single `ReadCommitted` transaction.
- **`TransferService` ([TransferService.cs](../../src/Banking.Infrastructure/Transfers/TransferService.cs#L39-L94)):** Wraps the entire transfer lifecycle (two aggregate event streams, two account read models, two statement rows, one transfer read model, one outbox message, and one idempotency record) in a single `ReadCommitted` transaction.
- **`PixService` ([PixService.cs](../../src/Banking.Infrastructure/Pix/PixService.cs#L105-L191)):** Starts a `ReadCommitted` transaction, acquires a `PixPayment`-scoped advisory lock, invokes `TransferService.PostAsync` within that same transaction, enqueues `PixPaymentCompletedIntegrationEvent`, and records the `PixPayment` idempotency row before committing.
- **Note on Documentation Drift (VERIFIED FACT):** `README.md` (lines 35, 53, 256) and `docs/engineering/known-limitations.md` (line 14) still state that *"Concurrent identical-key replay for direct deposits and transfers remains incomplete."* Inspection of the actual code in `DepositService.cs` (lines 43–77) and `TransferService.cs` (lines 44–75), plus passing integration tests `should_replay_concurrent_deposits_without_duplicate_effects` ([DepositsApiTests.cs](../../tests/Banking.IntegrationTests/DepositsApiTests.cs#L105)) and `should_replay_concurrent_transfers_without_duplicate_effects` ([TransfersApiTests.cs](../../tests/Banking.IntegrationTests/TransfersApiTests.cs#L83)), proves that concurrent same-key serialization via `IdempotencyLocks.AcquireAsync` **was implemented** in commit `10565ba`, and the README/limitations docs are stale on that point.

### 4.2 Idempotency Implementation and Edge-Case Flaws (VERIFIED FACT & REASONABLE INFERENCE)

1. **How Idempotency Works (VERIFIED FACT):**
   - Scoped to `(user_id, operation_type, idempotency_key)` with a unique constraint `ix_idempotency_records_user_operation_key` ([IdempotencyRecordConfiguration.cs](../../src/Banking.Infrastructure/Idempotency/IdempotencyRecordConfiguration.cs#L54-L56)).
   - Before reading `idempotency_records`, the transaction executes `SELECT pg_advisory_xact_lock(@lockId)` where `lockId` is the big-endian `int64` prefix of `SHA256("{operationType}:{userId:N}:{key}")` ([IdempotencyLocks.cs](../../src/Banking.Infrastructure/Idempotency/IdempotencyLocks.cs#L23-L27)).
   - If a matching record exists with the same `RequestHash`, the stored JSON payload is deserialized and returned. If `RequestHash` differs, `IdempotencyConflictException` (`409 Conflict`) is thrown.

2. **Edge-Case Flaw 1 — Decimal Scale Formatting Sensitivity in `DepositService` and `TransferService` (REASONABLE INFERENCE):**
   - `PixService.PayAsync` normalizes `command.Amount.ToString("G29", CultureInfo.InvariantCulture)` before hashing ([PixService.cs](../../src/Banking.Infrastructure/Pix/PixService.cs#L101)), and tests `10m` vs `10.00m` replay ([PixIdempotencyTests.cs](../../tests/Banking.IntegrationTests/PixIdempotencyTests.cs#L144)).
   - In contrast, `DepositService` ([DepositService.cs](../../src/Banking.Infrastructure/Deposits/DepositService.cs#L35)) and `TransferService` ([TransferService.cs](../../src/Banking.Infrastructure/Transfers/TransferService.cs#L36)) pass the raw `DepositMoneyCommand` / `TransferMoneyCommand` directly to `RequestHasher.Hash(command)`. In .NET `System.Text.Json`, `decimal` preserves trailing zeros (`10m` serializes as `"10"`, while `10.00m` serializes as `"10.00"`). Consequently, retrying a deposit or transfer with the same `Idempotency-Key` where a client serializes `10` on attempt 1 and `10.00` on attempt 2 produces a different SHA-256 hash and erroneously fails with `409 Idempotency conflict`.

3. **Edge-Case Flaw 2 — Only `201 Created` Outcomes Are Persisted; `ExpiresAt` Is Never Enforced (VERIFIED FACT):**
   - Domain/validation failures (`InsufficientFundsException`, `InactiveAccountException`) throw and roll back the transaction, leaving no `idempotency_records` entry.
   - `ExpiresAt = DateTimeOffset.UtcNow.AddHours(24)` is written ([TransferService.cs](../../src/Banking.Infrastructure/Transfers/TransferService.cs#L89)), but no query filters on `ExpiresAt` and no background job purges expired keys.

---

## 5. Concurrency Handling

### 5.1 Locking and Optimistic Concurrency Architecture (VERIFIED FACT)

1. **Deterministic Pessimistic Lock Ordering (`AccountLocks.AcquireAsync`):**
   - In [AccountLocks.cs](../../src/Banking.Infrastructure/Accounts/AccountLocks.cs#L21-L35), all account-modifying services (`AccountService.ActivateAsync`, `AccountService.DeactivateAsync`, `DepositService.DepositAsync`, `TransferService.PostAsync`) lock affected rows in `accounts_read_model` in ascending `Guid` order (`accountIds.Distinct().Order()`) using `SELECT * FROM accounts_read_model WHERE id = {id} FOR UPDATE`.
   - Consistent lock ordering prevents A->B vs. B->A deadlocks when two opposing transfers run concurrently (verified by `should_conserve_funds_during_opposing_transfers` in [AccountAtomicityTests.cs](../../tests/Banking.IntegrationTests/AccountAtomicityTests.cs#L133)).

2. **Optimistic Event-Stream Guard (`PostgresEventStore.AppendAsync`):**
   - [PostgresEventStore.cs](../../src/Banking.Infrastructure/Persistence/EventStore/PostgresEventStore.cs#L41-L86) queries `MAX(aggregate_version)` from `event_store`, compares it to `expectedVersion`, and translates PostgreSQL unique violation `23505` on `ix_event_store_aggregate_id_aggregate_version` into `ConcurrencyConflictException` (`409 Conflict`).

### 5.2 Subtle Concurrency Contradiction: Why `ConcurrentTransfersTests` Actually Returns `409 Conflict` (VERIFIED FACT & REASONABLE INFERENCE)

- **VERIFIED FACT:** In [ConcurrentTransfersTests.cs](../../tests/Banking.IntegrationTests/ConcurrentTransfersTests.cs#L44-L74), an account is funded with \$100, and 10 concurrent transfers of \$30 are submitted. Exactly 3 succeed (`201 Created`), 7 return `409 Conflict`, and the final balance is \$10.
- **REASONABLE INFERENCE (Architectural Distinction):** The README (lines 197, 260–273) frames this scenario under *"Concurrency Strategy"* and states that if two requests try to append the next event, one wins and the other receives a conflict. In reality, because `AccountLocks.AcquireAsync` acquires a blocking `SELECT ... FOR UPDATE` row lock on `accounts_read_model` **before** `eventStore.LoadAsync` reads the event stream ([TransferService.cs](../../src/Banking.Infrastructure/Transfers/TransferService.cs#L114-L133)), all 10 concurrent requests **serialize sequentially** on the PostgreSQL row lock under `ReadCommitted` isolation. Each waiting transaction sees the committed `event_store` rows of the preceding transaction, rehydrates the updated `Account` with the latest `Version` and reduced `Balance`, and the 7 losing requests fail with **`InsufficientFundsException`** (which `TransfersController.cs` line 70 maps to `409 Conflict`), **not** `ConcurrencyConflictException`!
- **Impact:** While this guarantees balance safety and prevents lost updates, it means the optimistic concurrency check in `PostgresEventStore` is almost never exercised during normal locked operations, and legitimate concurrent transfers on a hot account serialize rather than failing fast or batching.

---

## 6. Existing Tests, Execution Results, and Quality Assessment

### 6.1 Test Suite Execution Results (VERIFIED FACT)

During this audit on October 21, 2026, the complete automated test suite was executed against an isolated scratch copy of the repository using `.NET SDK 10.0.402` and Docker Engine `29.4.3` (Testcontainers spinning up `postgres:16-alpine`, `redis:7-alpine`, and `rabbitmq:3-management-alpine`):

1. **Unit Tests (`Banking.UnitTests`):**
   - **Command:** `dotnet test tests/Banking.UnitTests/Banking.UnitTests.csproj --verbosity minimal`
   - **Result:** **44 passed, 0 failed, 0 skipped** (Duration: 18 ms).
   - **Breakdown:** `AccountTests` (10), `TransferTests` (6), `JournalEntryTests` (6), `JournalValidationTests` (5), `LedgerAccountTests` (4), `UsdMinorUnitsTests` (4), `MoneyTests` (5) — total 40 `[Fact]`/`[Theory]` attributes expanding to 44 test cases.

2. **Architecture Tests (`Banking.ArchitectureTests`):**
   - **Command:** `dotnet test tests/Banking.ArchitectureTests/Banking.ArchitectureTests.csproj --verbosity minimal`
   - **Result:** **4 passed, 0 failed, 0 skipped** (Duration: 68 ms).

3. **Integration Tests (`Banking.IntegrationTests`):**
   - **Command:** `dotnet test tests/Banking.IntegrationTests/Banking.IntegrationTests.csproj --verbosity minimal --logger "trx;LogFileName=integration.trx"`
   - **Result:** **119 passed, 0 failed, 0 skipped** (Duration: 23 s).
   - **Breakdown across 19 test classes (87 `[Fact]`/`[Theory]` methods expanding to 119 parameterized runs):**
     - `DemoSessionTests`: 20 methods
     - `PixIdempotencyTests`: 9 methods (11 runs)
     - `OutboxMessageClaimerTests`: 8 methods
     - `AccountAtomicityTests`: 5 methods
     - `DepositsApiTests`: 5 methods
     - `JwtAuthenticationTests`: 5 methods
     - `LedgerIntegrityTests`: 5 methods
     - `AuthApiTests`: 4 methods
     - `ConcurrentTransfersTests`: 3 methods
     - `OutboxWorkerTests`: 3 methods (4 runs)
     - `PixApiTests`: 3 methods
     - `RefreshTokenRotationTests`: 3 methods
     - `TransfersApiTests`: 3 methods
     - `AccountsApiTests`: 2 methods
     - `OutboxTests`: 2 methods
     - `HealthApiTests`, `JwtStartupTests`, `OutboxRabbitMqDeliveryTests`, `StatementApiTests`: 1 method each

- **Total Verified Test Count:** **167 passing test executions** (44 unit + 4 architecture + 119 integration). Note that `README.md` (lines 11, 27) still claims *"87 tests: 22 unit, 4 architecture, and 61 integration tests"*, which is outdated by 80 test executions added between commits `a98b5bc` and `f09f370`.

### 6.2 Test Quality Strengths and Weaknesses (VERIFIED FACT)

- **Strengths:**
  - Real infrastructure testing via Testcontainers (`PostgreSqlContainer`, `RabbitMqContainer`) rather than mocked EF Core InMemory providers ([BankingApiFactory.cs](../../tests/Banking.IntegrationTests/Support/BankingApiFactory.cs#L21-L34)).
  - Fault-injection and barrier tests for atomicity and outbox recovery, including `AccountAtomicityTests` (injecting projection failures and interleaving activation with deposits), `OutboxMessageClaimerTests` (testing expired leases and fenced completion from stale lease owners), `OutboxWorkerTests` (testing multi-batch draining, lease recovery after publication, and 5-attempt quarantine), and `LedgerIntegrityTests` (testing deferred balance constraint triggers and immutability triggers directly against PostgreSQL).
- **Weaknesses:**
  - `LedgerIntegrityTests` only tests raw SQL `INSERT`/`UPDATE`/`DELETE` via `NpgsqlConnection` ([LedgerIntegrityTests.cs](../../tests/Banking.IntegrationTests/LedgerIntegrityTests.cs#L79-L183)); no test verifies that API deposits, transfers, or PIX payments create `journal_entries` or `journal_postings` (because they do not).
  - No consumer/inbox deduplication test exists because no downstream consumer exists when an outbox message is republished after lease expiry (`OutboxWorkerTests.should_recover_after_publication_without_reposting_money` verifies that money isn't reposted locally, even though RabbitMQ receives a duplicate message).

---

## 7. Twelve-Dimension Engineering Capability Matrix

| # | Dimension | Current Rating | Verified Evidence & Key Technical Findings |
|---|---|---|---|
| 1 | **Accounting Correctness** | **Partial (Foundation Unwired)** | Double-entry schema (`ledger_accounts`, `journal_entries`, `journal_postings`), minor-unit converter (`UsdMinorUnits`), and PostgreSQL deferred balance/immutability triggers exist ([20261019185948_AddDoubleEntryLedger.cs](../../src/Banking.Infrastructure/Persistence/Migrations/20261019185948_AddDoubleEntryLedger.cs)), but **zero financial services write to them**. Live API operations use single-currency decimal event sourcing without double-entry journal postings, reversals, or clearing counterparties. |
| 2 | **Transaction Atomicity** | **Strong** | `AccountService`, `DepositService`, `TransferService`, `PixService`, and `DemoSessionService` all execute within explicit `ReadCommitted` PostgreSQL transactions covering event store appends, read models, idempotency records, and outbox inserts ([TransferService.cs](../../src/Banking.Infrastructure/Transfers/TransferService.cs#L39-L94)). |
| 3 | **Concurrency Safety** | **Good (Serialized via Row Locks)** | `AccountLocks.AcquireAsync` locks `accounts_read_model` rows in deterministic GUID order via `SELECT ... FOR UPDATE` ([AccountLocks.cs](../../src/Banking.Infrastructure/Accounts/AccountLocks.cs#L21-L35)), and `event_store` enforces unique `(aggregate_id, aggregate_version)` ([EventStoreRecordConfiguration.cs](../../src/Banking.Infrastructure/Persistence/EventStore/EventStoreRecordConfiguration.cs#L70-L72)). Refresh token rotation uses atomic `ExecuteUpdateAsync` predicate checking ([AuthService.cs](../../src/Banking.Infrastructure/Auth/AuthService.cs#L99-L108)). |
| 4 | **Idempotency** | **Good (With Edge-Case Gaps)** | Transaction-scoped `pg_advisory_xact_lock` serializes concurrent same-key requests across Deposits, Transfers, and PIX ([IdempotencyLocks.cs](../../src/Banking.Infrastructure/Idempotency/IdempotencyLocks.cs#L11-L28)). Gaps: `DepositService`/`TransferService` request hashes are sensitive to trailing decimal zeros (`10` vs `10.00`); `ExpiresAt` is never enforced or pruned; non-2xx outcomes are not recorded. |
| 5 | **Database Integrity** | **Good (Partial Immutability)** | `journal_entries`, `journal_postings`, and `ledger_accounts` have DB-level `CHECK` constraints, deferrable balance triggers, and `BEFORE UPDATE OR DELETE` immutability triggers. However, `event_store` has **no** immutability trigger preventing `UPDATE`/`DELETE`, and `accounts_read_model.balance` has no `CHECK (balance >= 0)` constraint ([AccountReadModelConfiguration.cs](../../src/Banking.Infrastructure/Accounts/AccountReadModelConfiguration.cs#L25-L28)). |
| 6 | **API Design** | **Good (Some Semantic Quirks)** | Versioned `/api/v1` REST routes, RFC 9457 `ProblemDetails` responses, FluentValidation, and `Idempotency-Key` headers. Quirks: `InsufficientFundsException` and `InactiveAccountException` return `409 Conflict` (ambiguous with concurrency/idempotency conflicts); `GetAccountsAsync` and `GetKeysAsync` are unpaginated; `StatementService` uses `OFFSET` pagination ordered only by `occurred_on DESC` without a deterministic `id` tie-breaker ([StatementService.cs](../../src/Banking.Infrastructure/Statements/StatementService.cs#L54-L55)); controller try/catch blocks are duplicated across controllers instead of using an `IExceptionHandler`. |
| 7 | **Security** | **Moderate (Local-Grade)** | Strengths: PBKDF2-SHA256 (100k iterations, 16B salt, constant-time verify in [Pbkdf2PasswordHasher.cs](../../src/Banking.Infrastructure/Auth/Pbkdf2PasswordHasher.cs)), SHA-256 hashed refresh tokens, startup validation rejecting weak/missing JWT keys outside Development ([JwtOptionsValidator.cs](../../src/Banking.Infrastructure/Auth/JwtOptionsValidator.cs)), loopback-bound Docker ports (`127.0.0.1`), and ownership checks in services. Gaps: **Email normalization bug** — `DevelopmentDataSeeder.cs` line 38 normalizes seeded emails with `.ToUpperInvariant()` while `AuthService.cs` line 174 uses `.ToLowerInvariant()`, making seeded `customer@test.com`/`admin@test.com` accounts impossible to log into; Dockerfiles run as `root` (no `USER` directive); no refresh-token family revocation on replay; per-process in-memory rate limiting. |
| 8 | **Observability** | **Weak / Superficial** | `CorrelationIdMiddleware` sets `X-Correlation-ID` on the HTTP response and Serilog `LogContext` ([CorrelationIdMiddleware.cs](../../src/Banking.Api/Middleware/CorrelationIdMiddleware.cs#L11-L21)), **but application services ignore it and generate a brand-new `Guid.NewGuid()` for `EventMetadata.CorrelationId` and `outboxWriter.Add(..., correlationId)`** ([TransferService.cs](../../src/Banking.Infrastructure/Transfers/TransferService.cs#L175), [ TransferService.cs](../../src/Banking.Infrastructure/Transfers/TransferService.cs#L272)), severing end-to-end trace/correlation lineage! Health checks (`/health/live`, `/health/ready`) register `AddHealthChecks()` with **zero database or broker checks** ([Program.cs](../../src/Banking.Api/Program.cs#L36)). OpenTelemetry exports only ASP.NET Core/HttpClient traces to stdout (`AddConsoleExporter()`) with zero custom `ActivitySource`, zero `Meter` metrics, and zero OTel wiring in `Banking.Worker`. |
| 9 | **Test Coverage & Quality** | **Strong** | 167 passing tests (44 unit, 4 architecture, 119 integration) with Testcontainers and concurrency/fault-injection coverage. |
| 10 | **Deployment Readiness** | **Local Demo Only** | Startup runs `dbContext.Database.MigrateAsync()` automatically inside `Banking.Api/Program.cs` ([Program.cs](../../src/Banking.Api/Program.cs#L133)), which is unsafe for multi-replica rollouts. Container images run as root, `redis` is deployed unused, `rabbitmq` has no persistent volume in `docker-compose.yml` ([docker-compose.yml](../../docker-compose.yml#L76-L86)), and zero cloud IaC (Bicep/Terraform) exists. |
| 11 | **Failure Recovery** | **Partial** | Outbox worker recovers expired 60s leases and quarantines messages after 5 failed attempts ([OutboxMessageClaimer.cs](../../src/Banking.Infrastructure/Outbox/OutboxMessageClaimer.cs#L29-L114)), and `PostgresEventStore`/`OutboxWriter` store `AssemblyQualifiedName` strings ([PostgresEventStore.cs](../../src/Banking.Infrastructure/Persistence/EventStore/PostgresEventStore.cs#L63), [OutboxWriter.cs](../../src/Banking.Infrastructure/Outbox/OutboxWriter.cs#L20)) which break deserialization if any event/message class or namespace is renamed. No dead-letter replay tool, projection rebuild tool, or reconciliation service exists. |
| 12 | **Maintainability** | **Good** | Clean layer separation enforced by NetArchTest, concise domain/application types, reproducible local scripts (`scripts/start-local.sh`, `scripts/benchmark-local.py`), and honest internal audit docs (`docs/audits/*`), offset by documentation drift between `README.md`/`known-limitations.md` and the newer commits on `feat/double-entry-ledger`. |

---

## 8. Missing Capabilities Relevant to Stripe and Microsoft Backend Engineering

Based strictly on the verified repository state above, the following high-value capabilities are missing or incomplete for backend, distributed systems, and financial infrastructure evaluations at companies such as Stripe and Microsoft:

1. **End-to-End Double-Entry Journal Integration (Critical Gap):**
   - The double-entry tables (`ledger_accounts`, `journal_entries`, `journal_postings`) and domain types (`JournalEntry`, `JournalPosting`, `UsdMinorUnits`) must be wired into `AccountService.OpenAsync`, `DepositService.DepositAsync`, and `TransferService.PostAsync` within the existing atomic PostgreSQL transaction so that every account movement produces balanced, immutable minor-unit journal postings.
2. **Compensating Reversals, Refunds, and Two-Phase Holds (Pending -> Posted/Voided):**
   - Real payment and ledger systems never mutate historical entries and rarely settle externally in a single synchronous step. LedgerForge lacks a payment/transfer state machine supporting `Pending` (funds reserved/held) -> `Posted` (captured/settled) or `Voided`/`Reversed` (compensating journal entry linked to original `operation_id`).
3. **Automated Internal and External Reconciliation Engine:**
   - Because LedgerForge maintains three representations of money movement (`event_store`, `accounts_read_model`/`statement_entries_read_model`, and the new `journal_postings` tables), it needs a deterministic reconciliation verifier that detects drift across all three sources and reconciles simulated external settlement files against internal ledger journals.
4. **End-to-End Consumer Pipeline with Idempotent Inbox Deduplication:**
   - Currently, `Banking.Worker` publishes outbox messages to RabbitMQ into a void (zero consumers). Because `OutboxPublisherWorker` is at-least-once (and can republish if a lease expires before `MarkProcessedAsync`), demonstrating distributed systems reliability requires at least one downstream consumer backed by an idempotent `inbox_messages` deduplication table (or signed outbound webhook dispatcher with retry/DLQ semantics).
5. **Versioned Event/Message Type Registry (Decoupling Persistence from CLR `AssemblyQualifiedName`):**
   - Replacing `domainEvent.GetType().AssemblyQualifiedName` in `PostgresEventStore.cs:63` and `typeof(TMessage).AssemblyQualifiedName` in `OutboxWriter.cs:20` with a versioned, explicit contract name registry (e.g., `"account.money_deposited.v1"`) so refactoring C# namespaces does not corrupt historical event streams or queued outbox rows.
6. **End-to-End Trace & Correlation Propagation + Real Readiness Probes & Custom Metrics:**
   - Propagating the incoming HTTP `X-Correlation-ID` / W3C `Activity.Current` from `CorrelationIdMiddleware` into `EventMetadata.CorrelationId`, `outbox_messages.correlation_id`, and MassTransit publish headers (fixing the current bug where `TransferService` and `DepositService` overwrite correlation IDs with `Guid.NewGuid()`).
   - Adding real PostgreSQL and RabbitMQ readiness checks to `/health/ready` while keeping `/health/live` lightweight, and adding custom `System.Diagnostics.Metrics` (`Meter`) instruments for outbox lag, lease expirations, idempotency replays, and ledger posting latency.
7. **Removal of Unused Infrastructure (`Redis`) and Hygiene Fixes:**
   - Removing the unused `redis` container from `docker-compose.yml` and `BankingApiFactory.cs` (or actually using it with a clear non-authoritative boundary), fixing the `.ToUpperInvariant()` vs `.ToLowerInvariant()` email normalization bug in `DevelopmentDataSeeder.cs:38`, enforcing integer minor units consistently across API/Domain/DB, and adding a deterministic `(occurred_on DESC, id DESC)` cursor/keyset pagination option to `StatementService`.
