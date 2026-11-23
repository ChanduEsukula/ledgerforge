# LedgerForge — Software Engineering Interview Guide (Stripe & Microsoft, 2027–2028)

**Candidate:** Chandu Esukula (M.S. in Computer Science, Dec 2027)  
**Project Classification:** Non-Commercial Graduate Engineering Portfolio Project (Synthetic USD Data Only — Not a Real Bank or Certified Payment Processor)

---

## 1. How to Frame LedgerForge in 60 Seconds

> *"LedgerForge is an educational financial infrastructure and risk-intelligence platform I built in C# / .NET 10, PostgreSQL, RabbitMQ, React 19, and Python (FastAPI / PyTorch / scikit-learn), packaged with Azure Container Apps Bicep templates. I built it to solve a compound problem that payment platforms like Stripe and cloud platforms like Microsoft Azure deal with every day: **how to guarantee exact double-entry monetary correctness under network timeouts, concurrent debits, and message-broker outages, while integrating machine-learning fraud and anomaly detection in a strictly fail-open architecture so ML latency or model failures can never block or corrupt money movement.**"*

### Clear Distinction: Implemented vs. Tested vs. Planned vs. Production-Scale

Always maintain strict intellectual honesty with interviewers:

| Category | What Is Included |
| :--- | :--- |
| **Implemented & Verified by Automated Tests (487 .NET + 140 Python ML + 35 Script/Azure + 67 Playwright)** | Single-currency (fictional USD minor-unit) double-entry ledger, PostgreSQL `DEFERRABLE` balance triggers & immutability triggers, event-sourced `Account` aggregate, deterministic row locking (`FOR UPDATE`), advisory-locked idempotency (`pg_advisory_xact_lock`), full compensating transfer reversals, 4-way reconciliation + persisted history, transactional outbox with `FOR UPDATE SKIP LOCKED` lease token fencing, hardened operator dead-letter replay (`POST /api/v1/outbox/{id}/replay`, rate-limited, audit-logged, capped at 3 manual replays), durable inbox deduplication, fail-open in-process & FastAPI ML inference, OpenTelemetry traces/metrics with OTLP exporter support, defensive HTTP security headers across API/SPA/static/Swagger, and compiled canonical `infra/azure/` Bicep templates. |
| **Measured Locally (Not Cloud SLA)** | k6 transfer load (`51.11 ms` p95 at `9.71 req/s`), k6 statement reads (`19.57 ms` p95 at `19.74 req/s`), outbox drain throughput (`409.31 msg/s` after batch-drain optimization), CPU ML inference (`2.18 ms / 1k` rows for HGB, `3.94 ms / 1k` for PyTorch Autoencoder). |
| **Validated Offline (Awaiting Explicit Cloud Spend Approval)** | Azure Bicep infrastructure definitions (`infra/azure/` and `deploy/azure/bicep/`) compiled via `az bicep build` and GitHub Actions OIDC deployment workflow (`.github/workflows/azure-deploy.yml`). Zero paid Azure resources are kept running by default to preserve student credits. |
| **Hypothetical / Production-Scale Extensions (Not Implemented)** | Multi-currency FX ledger, external payment rail clearing (ACH, FedNow, ISO-8583, real Banco Central PIX), aggregate event snapshotting, horizontal database sharding, and regulated PCI-DSS / SOC2 HSM key management. |

---

## 2. Core System Design Diagram for Whiteboard Walkthroughs

```mermaid
sequenceDiagram
    autonumber
    participant Client as Client / React 19 SPA
    participant API as Banking.Api (.NET 10)
    participant PG as PostgreSQL 16 (ACID Boundary)
    participant Worker as Banking.Worker
    participant RMQ as RabbitMQ Broker
    participant ML as Python FastAPI ML (Optional)

    Client->>API: POST /api/v1/transfers (Idempotency-Key: K1)
    API->>PG: BEGIN TRANSACTION (ReadCommitted)
    API->>PG: SELECT pg_advisory_xact_lock(hash("Transfer", UserId, K1))
    API->>PG: Check idempotency_records for K1 (if found & hash matches -> replay 201)
    API->>PG: SELECT * FROM accounts_read_model WHERE id IN (Src, Dst) ORDER BY id FOR UPDATE
    API->>PG: Load event_store streams -> Rehydrate Account aggregates -> Debit/Credit
    API->>PG: INSERT event_store (unique aggregate_id + aggregate_version)
    API->>PG: INSERT journal_entries + journal_postings (Minor Units, Deferred Balance Trigger)
    API->>PG: UPDATE accounts_read_model + INSERT transfers_read_model & statement_entries
    API->>PG: INSERT outbox_messages (Status = 'Pending', traceparent, CorrelationId)
    API->>PG: INSERT idempotency_records (StatusCode = 201, ResponsePayload, RequestHash)
    API->>PG: COMMIT TRANSACTION (Deferred triggers fire & verify sum(Debits) == sum(Credits))
    API-->>Client: HTTP 201 Created (X-Operation-ID, X-Correlation-ID, X-Trace-ID)

    Note over API,ML: For Simulated Card Payments: Commit Ledger FIRST, then Fail-Open ML Scoring
    API->>ML: Evaluate CardSim features (in-process C# or internal FastAPI proxy)
    ML-->>API: Calibrated Fraud Probability + SHAP / Autoencoder MSE (or catch -> status="failed_open")

    Note over Worker,RMQ: Asynchronous At-Least-Once Outbox + Idempotent Durable Inbox
    Worker->>PG: ClaimNextAsync (FOR UPDATE SKIP LOCKED, set lease_token=L1, lease_expires_at=+60s)
    Worker->>RMQ: MassTransit Publish(TransferCompletedIntegrationEvent, MessageId=Outbox.Id)
    Worker->>PG: MarkProcessedAsync (WHERE id=M1 AND lease_token=L1 AND lease_expires_at > NOW())
    RMQ->>Worker: Deliver to TransferAuditConsumer
    Worker->>PG: DurableInbox.ClaimAsync (INSERT inbox_messages ON CONFLICT (consumer, message_id) DO NOTHING)
    Worker->>PG: Verify committed journal entry -> INSERT transfer_audit_receipts -> Complete Inbox
```

---

## 3. Deep-Dive Interview Q&A (16 Essential Questions)

### Q1. Why use double-entry accounting instead of a single `balance` column on the `accounts` table?
- **The Problem with Single-Column Balances:** Updating ` SET balance = balance - 30` destroys conservation-of-money auditability. If a bug or partial query modifies a balance, you cannot prove *where* the money came from or went, nor can you detect silent corruption.
- **How LedgerForge Implements Double-Entry:**
  - Every financial movement creates an immutable `JournalEntry` ([`JournalEntry.cs`](../src/Banking.Domain/Ledger/JournalEntry.cs)) with at least two `JournalPosting` rows ([`LedgerPoster.cs`](../src/Banking.Infrastructure/Ledger/LedgerPoster.cs)) stored in integer **USD minor units (`long AmountMinorUnits`, 1 cent = 1)** via [`UsdMinorUnits.cs`](../src/Banking.Domain/Ledger/UsdMinorUnits.cs).
  - Customer accounts are modeled as **Liability** ledger accounts (`CustomerLiability`: money the platform owes the customer), while external funding uses a **Simulated Clearing Asset** account (`SimulatedClearingAsset`).
  - A `$100.00` deposit posts `Debit ClearingAsset 10000` / `Credit CustomerLiability 10000`. A `$30.00` transfer from Alice to Bob posts `Debit AliceLiability 3000` / `Credit BobLiability 3000`.
  - **Database-Enforced Invariant:** In [`20261018150000_AddDoubleEntryLedger.cs`](../src/Banking.Infrastructure/Persistence/Migrations/20261018150000_AddDoubleEntryLedger.cs), PostgreSQL `DEFERRABLE INITIALLY DEFERRED` constraint triggers (`journal_entry_balance_guard` and `journal_posting_balance_guard`) execute at `COMMIT` time and abort the transaction if `SUM(Debit) != SUM(Credit)` or if any journal entry has fewer than two distinct ledger accounts.

### Q2. How does idempotency prevent duplicate transfers when retries happen concurrently?
- **Code Reference:** [`IdempotencyLocks.cs`](../src/Banking.Infrastructure/Idempotency/IdempotencyLocks.cs), [`RequestHasher.cs`](../src/Banking.Infrastructure/Idempotency/RequestHasher.cs), [`TransferService.cs`](../src/Banking.Infrastructure/Transfers/TransferService.cs#L44-L102).
- **Mechanism:**
  1. Every financial write endpoint (`POST /api/v1/deposits`, `/transfers`, `/pix/payments`, `/transfers/{id}/reversal`) requires an `Idempotency-Key` header (1–256 chars) and scopes keys by `(UserId, OperationType, IdempotencyKey)`.
  2. Simply checking `SELECT ... FROM idempotency_records` before running the transfer is vulnerable to a **check-then-act race condition** if two identical retries arrive at the exact same millisecond.
  3. To close that race window before the row even exists, `IdempotencyLocks.AcquireAsync` computes `SHA-256($"{operationType}:{userId:N}:{key}")`, extracts a 64-bit big-endian integer, and executes `SELECT pg_advisory_xact_lock(lockId)` inside the database transaction.
  4. The second concurrent request blocks on the advisory lock until the first request commits both the financial journal and the `idempotency_records` row. When the second request unblocks, it reads the committed `IdempotencyRecord`, verifies that the SHA-256 `RequestHash` matches, and returns the saved `201 Created` payload without executing `PostAsync`.
  5. If the caller reuses the same key with a different payload (e.g., different amount), `existingRecord.RequestHash != requestHash` throws `IdempotencyConflictException` (`HTTP 409 Conflict`).

### Q3. What happens if an API request times out after a successful database commit?
- **Code Reference:** [`PaymentRiskAssessmentService.cs`](../src/Banking.Infrastructure/Risk/PaymentRiskAssessmentService.cs#L226-L273), [`OperationResponseMetadata.cs`](../src/Banking.Infrastructure/Observability/OperationResponseMetadata.cs), [`PaymentReliabilityDemonstrationTests.cs`](../tests/Banking.IntegrationTests/PaymentReliabilityDemonstrationTests.cs).
- **Mechanism:**
  - Because `idempotency_records` is committed atomically in the **same PostgreSQL transaction** as the journal postings, event stream, and outbox message, the committed outcome is durable even if the HTTP socket drops before the client receives the response bytes.
  - The client has two safe recovery paths:
    1. **Standard Idempotent Retry:** Re-POST the exact same command with the same `Idempotency-Key`. The server replays the original `201 Created` JSON payload and restores the original `X-Operation-ID` and `X-Correlation-ID` headers (`OperationResponseMetadata.Restore`), while assigning a fresh `X-Request-ID` and `X-Trace-ID` for the retry HTTP attempt.
    2. **Read-Only Key Reconciliation (`GET /api/v1/risk/simulated-card-transactions/reconcile`):** Query the committed status by `Idempotency-Key` without submitting a write payload.

### Q4. How do you prevent concurrent balance corruption and AB-BA deadlocks?
- **Code Reference:** [`AccountLocks.cs`](../src/Banking.Infrastructure/Accounts/AccountLocks.cs), [`PostgresEventStore.cs`](../src/Banking.Infrastructure/Persistence/EventStore/PostgresEventStore.cs), [`ConcurrentTransfersTests.cs`](../tests/Banking.IntegrationTests/ConcurrentTransfersTests.cs).
- **Two-Layer Defense:**
  1. **Pessimistic Row-Level Locking in Canonical Order (`AccountLocks.AcquireAsync`):** Before loading events or checking balances, `TransferService` sorts the involved account IDs (`accountIds.Distinct().Order()`) and executes `SELECT * FROM accounts_read_model WHERE id = {id} FOR UPDATE`. Because every transaction locks Account `min(A, B)` before Account `max(A, B)`, a transfer from `A -> B` and a simultaneous transfer from `B -> A` can **never deadlock**.
  2. **Optimistic Concurrency in the Event Store (`PostgresEventStore.AppendAsync`):** Each domain event carries an incrementing `AggregateVersion`. `event_store` enforces a unique index `ix_event_store_aggregate_id_aggregate_version`. If any code path ever bypassed row locking and attempted concurrent appends, PostgreSQL raises `23505 UniqueViolation`, which is caught and translated into `ConcurrencyConflictException` (`HTTP 409 Conflict`).

### Q5. Why use a Transactional Outbox instead of publishing directly to RabbitMQ in the controller?
- **The Dual-Write Anti-Pattern:**
  - If you publish to RabbitMQ *before* `transaction.CommitAsync()`, and the database commit fails, downstream consumers process a phantom transfer that never happened.
  - If you publish to RabbitMQ *after* `transaction.CommitAsync()`, and the API process crashes or RabbitMQ is unreachable at that millisecond, the money moved in PostgreSQL, but the integration event is permanently lost.
- **How LedgerForge Solves It:**
  - `TransferService` and `DepositService` never talk to RabbitMQ. They call `outboxWriter.Add(...)` ([`OutboxWriter.cs`](../src/Banking.Infrastructure/Outbox/OutboxWriter.cs)), which stages an `outbox_messages` row inside the **same EF Core `BankingDbContext` transaction** as the journal entry.
  - `Banking.Worker` asynchronously claims and publishes pending rows to RabbitMQ.

### Q6. What happens when RabbitMQ is unavailable, or a worker crashes mid-publish?
- **Code Reference:** [`OutboxMessageClaimer.cs`](../src/Banking.Infrastructure/Outbox/OutboxMessageClaimer.cs), [`OutboxMessageCompletion.cs`](../src/Banking.Infrastructure/Outbox/OutboxMessageCompletion.cs), [`OutboxPublisherWorker.cs`](../src/Banking.Worker/OutboxPublisherWorker.cs).
- **Mechanism:**
  - **Synchronous API Impact: Zero.** Financial transfers continue succeeding at full speed because they only write to PostgreSQL.
  - **Lease Token Fencing:** `OutboxMessageClaimer.ClaimNextAsync` uses `FOR UPDATE SKIP LOCKED` to claim a message, sets `status = 'Processing'`, increments `retry_count`, and stamps a unique `lease_token` (`Guid`) valid for `LeaseSeconds` (60s).
  - **Broker Outage Backoff:** When `publishEndpoint.Publish` fails, `OutboxMessageCompletion.MarkFailedAsync` returns the row to `status = 'Pending'` with exponential backoff (`2^attemptCount` seconds, capped at `MaxRetryDelaySeconds`).
  - **Crash / Zombie Worker Protection:** If Worker 1 freezes for 75 seconds after claiming a message, its lease expires (`lease_expires_at <= NOW()`). Worker 2 reclaims the row and stamps `lease_token = T2`. When Worker 1 unfreezes and tries to update the row with `lease_token = T1`, the `WHERE lease_token = @leaseToken` predicate matches 0 rows and logs a warning.

### Q7. How are failed (dead-lettered) events replayed, and how do consumers handle duplicates?
- **Code Reference:** [`OperationalReadService.cs`](../src/Banking.Infrastructure/Observability/OperationalReadService.cs#L46-L73), [`DurableInbox.cs`](../src/Banking.Infrastructure/Inbox/DurableInbox.cs), [`TransferAuditConsumer.cs`](../src/Banking.Worker/TransferAuditConsumer.cs).
- **Dead-Letter Quarantine & Operator Replay:**
  - After `MaxAttempts` (5 failures), the outbox message transitions to `status = 'Failed'` (quarantined in PostgreSQL so poison messages don't block the queue).
  - Once the underlying issue is fixed, an Admin calls `POST /api/v1/outbox/{messageId}/replay`, which atomically resets `status = 'Pending'` and `retry_count = 0` (`WHERE id = @id AND status = 'Failed'`).
- **Consumer Deduplication (`DurableInbox`):**
  - Because `OutboxPublisherWorker` sets `context.MessageId = message.Id` on every publish attempt, any redelivery (whether from lease recovery, MassTransit retry, or operator dead-letter replay) carries the **exact same `MessageId`**.
  - `DurableInbox.ClaimAsync` inserts `(consumer, message_id)` into `inbox_messages` (`ON CONFLICT DO NOTHING`). If the row already reached `Completed`, `ClaimAsync` returns `null` (`InboxOutcome.Duplicate`), and `TransferAuditConsumer` acknowledges the message without re-executing business logic.

### Q8. How does reconciliation detect inconsistencies without masking errors?
- **Code Reference:** [`LedgerQueryService.cs`](../src/Banking.Infrastructure/Ledger/LedgerQueryService.cs#L217-L430), [`OperationReconciliation.cs`](../src/Banking.Application/Ledger/OperationReconciliation.cs), [`ReconciliationHistoryService.cs`](../src/Banking.Infrastructure/Ledger/ReconciliationHistoryService.cs).
- **4-Way Verification inside a `RepeatableRead` Snapshot:**
  1. **Trial Balance Parity:** Verifies every `journal_entries` row has `>= 2` postings across `>= 2` distinct ledger accounts and `SUM(Debits) == SUM(Credits)` globally and per-entry.
  2. **Clearing vs. Customer Liability Parity:** Verifies that net debits on `SimulatedClearingAsset` equal net credits across all `CustomerLiability` accounts (proving no money was created or destroyed out of thin air).
  3. **3-Way Account Balance Parity:** For every customer account, compares (a) `accounts_read_model.balance`, (b) the balance rehydrated from `event_store` events, and (c) the sum of `journal_postings` in minor units.
  4. **Operation-Level Cross-Check (`OperationReconciliation.Compare`):** Even if total debits equal total credits, a bug could omit a `statement_entries_read_model` row. `OperationReconciliation` cross-checks every `transfers_read_model` row against `journal_entries`, `journal_postings`, and `statement_entries_read_model`.
- **Immutable Audit Trail:** `ReconciliationHistoryService.RunAsync` persists each run in `reconciliation_runs` (protected by a `BEFORE UPDATE OR DELETE` immutability trigger) and computes `UnresolvedDiscrepancies` and `ResolvedSincePreviousRun`. **Reconciliation never silently auto-mutates balances**; discrepancies require an auditable compensating journal or operator investigation.

### Q9. What are the application's consistency guarantees?
- **Within PostgreSQL (Financial State):** **Strong Consistency (ACID)** for account balances, event streams, double-entry journals, statement read models, and idempotency records. A client reading `GET /api/v1/accounts/{id}` or `GET /statement` immediately after `POST /transfers` returns `201 Created` is guaranteed to see the updated balance and statement entry.
- **Across RabbitMQ (Downstream Audit & Notifications):** **Eventual Consistency** with **At-Least-Once Delivery** and **Idempotent Consumer Processing** (effectively-once audit receipts in `transfer_audit_receipts`).
- **Across ML Risk Scoring:** **Best-Effort / Fail-Open Eventual Annotation.** The transfer commits first; advisory risk assessment (`payment_risk_assessments`) is written after commit and defaults to `status = "failed_open"` if inference fails.

### Q10. How would this system handle 10x or 100x more traffic?
Reference actual bottlenecks from [`docs/PERFORMANCE_RESULTS.md`](PERFORMANCE_RESULTS.md):
1. **Batch Outbox Claiming (10x Outbox Throughput):** Change `OutboxMessageClaimer.ClaimNextAsync` from `LIMIT 1` to `LIMIT 50` in a single `UPDATE ... RETURNING` query and publish the batch concurrently via `Task.WhenAll`.
2. **Aggregate Event Snapshots (10x Faster Hot-Account Writes):** Add an `account_snapshots` table storing `(aggregate_id, version, serialized_state)` every 100 events so `eventStore.LoadAsync` only loads `WHERE aggregate_version > @snapshotVersion` instead of replaying from version 1.
3. **Read Replica Offloading & Keyset Pagination (10x Read Throughput):** Route read-only queries (`GET /statement`, `GET /ledger/accounts/{id}/entries`, `MoneyAssistant` read-only snapshots) to a PostgreSQL read replica, and replace `OFFSET / LIMIT` pagination with cursor/keyset pagination (`WHERE (occurred_on, id) < (@lastOccurredOn, @lastId)`).
4. **Sub-Account Sharding for Hot Platform Accounts (100x Write Contention):** If a single merchant or clearing account receives 5,000 credits/second, row-level `FOR UPDATE` locking on that one account becomes a serialization bottleneck. Production ledgers (like Stripe's) split hot accounts into $N$ virtual sub-shards (`clearing_shard_01..64`) for writes and aggregate them on read.

### Q11. Why use PostgreSQL as the single source of truth (and why remove Redis)?
- Financial correctness requires atomic transactions spanning the event stream, double-entry postings, idempotency table, and transactional outbox.
- Storing idempotency keys in Redis while storing journals in PostgreSQL introduces a distributed two-system consistency bug: if Redis records the key or lock and PostgreSQL fails (or vice versa), you risk dropped retries or double charges.
- PostgreSQL 16 provides `pg_advisory_xact_lock`, `FOR UPDATE SKIP LOCKED`, `DEFERRABLE` constraint triggers, and `jsonb` in one ACID engine—making Redis redundant for correctness (and saving ~$16/month on Azure Cache for Redis).

### Q12. Why use C# / .NET 10 and ASP.NET Core for the financial core, paired with Python for ML?
- **C# / .NET 10 for the Ledger Core:** Strong static typing, `decimal` and 64-bit `long` minor-unit arithmetic, first-class `async`/`await` with `CancellationToken` propagation, high-performance Kestrel + Npgsql connection pooling, built-in `System.Diagnostics.Activity` / `Meter` OpenTelemetry primitives, and compile-time architecture enforcement via `NetArchTest`.
- **Python 3.13 (FastAPI / scikit-learn / PyTorch / SHAP) for ML:** The scientific ecosystem (`HistGradientBoostingClassifier`, `CalibratedClassifierCV`, `IsolationForest`, PyTorch `nn.Module`, and `shap.Explainer`) is native to Python. Decoupling Python behind an internal-only HTTP microservice (while also exporting a deterministic JSON decision-tree/table evaluator to C# for zero-dependency fail-open scoring) gets the best of both ecosystems.

### Q13. Why choose Azure Container Apps (ACA) and GitHub Container Registry (GHCR)?
- **ACA Consumption Profile:** Provides managed HTTPS ingress, scale-to-zero (`minReplicas: 0`) for the API and ML services, native VNet subnet delegation for private PostgreSQL, and **Container Apps Jobs** for one-shot `--migrate-only` schema migrations—all while offering `180,000 vCPU-seconds` and `360,000 GiB-seconds` free every month.
- **GHCR over ACR:** Avoids ACR Basic's fixed $5.00/month idle fee while supporting digest-pinned (`@sha256:...`) `linux/amd64` pulls authenticated via Container Apps `passwordSecretRef`.

### Q14. Why retain RabbitMQ instead of switching to Azure Service Bus?
- MassTransit's publish/subscribe topology requires exchanges/topics. In Azure Service Bus, topics are only available in the **Standard tier (~$10/month fixed base cost)**, not the Basic tier.
- Retaining RabbitMQ preserves 100% transport parity with our local Testcontainers integration tests and demonstrates that **durability lives in PostgreSQL (`outbox_messages` + `inbox_messages`)**, not in cloud-vendor-specific broker features.

### Q15. How would the architecture change for a real regulated payment platform?
Be proactive in explaining what separates an educational portfolio project from Stripe or a regulated bank:
1. **External Settlement & Asynchronous Clearing States:** Real payments are not single-phase `Completed` transactions. A journal requires multi-state lifecycle accounting (`Pending_Authorization` → `Authorized_Hold` → `Captured` → `Settled` / `Disputed_Chargeback`) with separate pending-hold and settled-balance ledger accounts.
2. **External Rail Reconciliation:** Reconciliation would ingest external settlement files (e.g., Visa/Mastercard Base II clearing files, FedNow/ACH NACHA files, or Banco Central PIX camt.053 statements) and match them against internal `journal_entries`.
3. **Compliance, KMS/HSM & PII Tokenization:** Card numbers (PANs) would never touch the core ledger; they would be isolated in a PCI-DSS Level 1 card vault using envelope encryption backed by Azure Key Vault Managed HSM, and database roles would use short-lived Microsoft Entra ID managed-identity tokens with strict audit logging.

### Q16. What did AI coding agents generate vs. what engineering decisions did you personally design and validate?
In 2027–2028 interviews, interviewers respect candidates who use AI tooling effectively **and** can prove deep ownership of the architecture and edge cases:
- **Where AI Agents Accelerated Development:** Scaffolding boilerplate DTOs, React CSS module layouts, Bicep parameter repetition, and drafting comprehensive documentation tables.
- **What Required Deep Engineering Judgment & Direct Verification:**
  1. **Database-Level Invariants & Lock Ordering:** Designing the `DEFERRABLE INITIALLY DEFERRED` PostgreSQL triggers for double-entry minor-unit balance enforcement, ascending `AccountId` `FOR UPDATE` locking to prevent AB-BA deadlocks, and `pg_advisory_xact_lock` to close the same-key concurrent idempotency race window.
  2. **Clock-Skew & Lease-Fencing Bugs in Outbox/Inbox:** Catching and fixing subtle distributed systems bugs—such as using PostgreSQL `clock_timestamp()` / `NOW()` instead of host UTC time for lease expiry checks (`DurableInbox.cs` and `OutboxMessageClaimer.cs`), and ensuring full 20-message outbox batches drain continuously (`0.244s` vs `20.631s`).
  3. **Scientific Honesty in ML & Deep Learning:** Enforcing strict chronological train/calibration/validation/test splits (`55/15/15/15`), Platt sigmoid probability calibration, and honestly reporting that a 100-tree **Isolation Forest outperforms the 569-parameter PyTorch Tabular Autoencoder** (`0.938` vs `0.920` ROC-AUC) on 5-dimensional tabular data—and being able to explain *why* from first principles.
