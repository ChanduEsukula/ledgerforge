# LedgerForge — Failure Modes, Recovery & Consistency Guarantees

**Primary Code References:** [`TransferService.cs`](../src/Banking.Infrastructure/Transfers/TransferService.cs), [`OutboxMessageClaimer.cs`](../src/Banking.Infrastructure/Outbox/OutboxMessageClaimer.cs), [`OutboxMessageCompletion.cs`](../src/Banking.Infrastructure/Outbox/OutboxMessageCompletion.cs), [`OutboxPublisherWorker.cs`](../src/Banking.Worker/OutboxPublisherWorker.cs), [`DurableInbox.cs`](../src/Banking.Infrastructure/Inbox/DurableInbox.cs), [`TransferAuditConsumer.cs`](../src/Banking.Worker/TransferAuditConsumer.cs), [`OperationalReadService.cs`](../src/Banking.Infrastructure/Observability/OperationalReadService.cs)

---

## 1. Consistency Boundaries & Delivery Semantics

LedgerForge explicitly separates its **Synchronous Financial Consistency Boundary** from its **Asynchronous Integration Boundary**:

1. **Synchronous Financial Boundary (Strong ACID Consistency in PostgreSQL):**
   - Every deposit, transfer, PIX payment, and compensating transfer reversal executes inside a single PostgreSQL `ReadCommitted` transaction with deterministic row-level locks (`SELECT ... FOR UPDATE` ordered by `AccountId`) and transaction-scoped advisory locks (`pg_advisory_xact_lock`).
   - Within that single transaction, LedgerForge atomically commits:
     1. Append-only domain events in `event_store` (guarded by unique constraint `(aggregate_id, aggregate_version)`).
     2. Double-entry journal header (`journal_entries`) and balanced debit/credit postings (`journal_postings` in integer USD minor units, guarded by `DEFERRABLE INITIALLY DEFERRED` constraint triggers).
     3. Account and statement read models (`accounts_read_model`, `transfers_read_model`, `statement_entries_read_model`).
     4. Saved idempotency response (`idempotency_records` with SHA-256 request payload hash).
     5. Pending integration event in `outbox_messages` (`Status = 'Pending'`).
   - **Guarantee:** If any step fails or throws, the entire transaction rolls back with zero partial postings, zero orphaned outbox messages, and zero balance drift.

2. **Asynchronous Integration Boundary (At-Least-Once Transport + Effectively-Once Consumer Side Effects):**
   - LedgerForge **does not claim broker-level exactly-once delivery** (which is impossible across independent PostgreSQL and RabbitMQ systems without distributed 2PC XA transactions).
   - Instead, `Banking.Worker` implements **At-Least-Once publishing** from `outbox_messages` combined with **Idempotent Consumer Deduplication** in `DurableInbox` (`inbox_messages` composite primary key `(consumer, message_id)` + `transfer_audit_receipts` unique `transfer_id`), achieving **demonstrable effectively-once business outcomes**.

---

## 2. Failure Scenarios & Verified Recovery Mechanisms

### Scenario A: Client Network Timeout / Lost HTTP 201 Response After Database Commit
- **Failure Mode:** Client sends `POST /api/v1/transfers` with `Idempotency-Key: K1`. PostgreSQL commits the transfer, but the network drops the HTTP 201 response before it reaches the client.
- **Recovery Mechanism:**
  1. Client safely retries `POST /api/v1/transfers` with the same `Idempotency-Key: K1` and payload (or calls `GET /api/v1/risk/simulated-card-transactions/reconcile` with `Idempotency-Key: K1`).
  2. `IdempotencyLocks.AcquireAsync` serializes same-key requests in PostgreSQL via `pg_advisory_xact_lock`.
  3. `TransferService` finds the committed `IdempotencyRecord`, verifies that `existingRecord.RequestHash == RequestHasher.Hash(command)`, restores the original `OperationId` and `CorrelationId` into response headers (`OperationResponseMetadata.Restore`), increments `ledgerforge.idempotency.events.total{outcome="replay"}`, and returns the stored `201 Created` `TransferResponse` without re-debiting the account.
  4. If a client reuses `Idempotency-Key: K1` with a different amount or destination account, the SHA-256 hash mismatch throws `IdempotencyConflictException` → `HTTP 409 Conflict`.
- **Verification Test:** [`PaymentReliabilityDemonstrationTests`](../tests/Banking.IntegrationTests/PaymentReliabilityDemonstrationTests.cs), [`CoreLedgerWorkflowTests.Reversal_posts_exact_compensation_and_replays_after_lost_response_without_mutating_original`](../tests/Banking.IntegrationTests/CoreLedgerWorkflowTests.cs#L30).

### Scenario B: Concurrent Transfers Attempting to Overdraw an Account
- **Failure Mode:** Account has `$100.00` balance. 10 concurrent threads simultaneously request `$30.00` transfers with distinct idempotency keys.
- **Recovery Mechanism:**
  1. `AccountLocks.AcquireAsync` locks both `SourceAccountId` and `DestinationAccountId` in ascending `Guid` order (`foreach (var id in accountIds.Distinct().Order())`) using `SELECT * FROM accounts_read_model WHERE id = {id} FOR UPDATE`.
  2. Ascending lock ordering guarantees **deadlock freedom** even when Account A transfers to Account B while Account B simultaneously transfers to Account A.
  3. Exactly 3 transfers succeed (leaving a `$10.00` balance), and the remaining 7 requests observe `$10.00 < $30.00`, throw `InsufficientFundsException`, and return `HTTP 409 Conflict`.
- **Verification Test:** [`ConcurrentTransfersTests`](../tests/Banking.IntegrationTests/ConcurrentTransfersTests.cs).

### Scenario C: RabbitMQ Broker Outage or Worker Crash Mid-Publish
- **Failure Mode:** PostgreSQL commits a transfer and inserts an `outbox_messages` row (`Status = 'Pending'`). Before `Banking.Worker` can publish to RabbitMQ—or right after `publishEndpoint.Publish` succeeds but before PostgreSQL marks the row `Processed`—the worker process crashes or RabbitMQ becomes unreachable.
- **Recovery Mechanism:**
  1. **Atomic Claim with Lease Token:** [`OutboxMessageClaimer.cs`](../src/Banking.Infrastructure/Outbox/OutboxMessageClaimer.cs) claims one eligible message at a time using `FOR UPDATE SKIP LOCKED`, sets `status = 'Processing'`, increments `retry_count`, and assigns a fresh `lease_token` (`Guid`) and `lease_expires_at = NOW() + 60 seconds`.
  2. **Publish Error & Exponential Backoff:** If RabbitMQ is unreachable, `OutboxPublisherWorker` catches the exception, records `ledgerforge.outbox.messages.total{outcome="failed_attempt"}`, and calls `OutboxMessageCompletion.MarkFailedAsync`, which transitions the message back to `Pending` with exponential backoff (`next_attempt_at = NOW() + min(MaxRetryDelaySeconds, 2^attemptCount)`).
  3. **Lease Expiry & Fencing Stale Workers:** If a worker stalls or crashes after claiming a message, its 60-second lease expires (`lease_expires_at <= NOW()`). A healthy worker reclaims the message and overwrites `lease_token` with a new `Guid`. If the stalled worker wakes up late and attempts to call `MarkProcessedAsync` or `MarkFailedAsync`, the conditional update `WHERE id = @id AND status = 'Processing' AND lease_token = @leaseToken AND lease_expires_at > NOW()` affects `0` rows—fencing out the zombie worker.
- **Verification Tests:** [`OutboxWorkerTests`](../tests/Banking.IntegrationTests/OutboxWorkerTests.cs), [`OutboxMessageClaimerTests`](../tests/Banking.IntegrationTests/OutboxMessageClaimerTests.cs), [`CoreWorkflowDemonstrationTests`](../tests/Banking.IntegrationTests/CoreWorkflowDemonstrationTests.cs).

### Scenario D: Duplicate Broker Message Delivery to Consumer
- **Failure Mode:** Due to a worker crash after `publishEndpoint.Publish` but before `MarkProcessedAsync`, the reclaimed outbox message is published a second time to RabbitMQ with the same deterministic `context.MessageId = message.Id`.
- **Recovery Mechanism:**
  1. `TransferAuditConsumer` passes the message envelope (`Consumer = "transfer-audit-v1"`, `MessageId`, `PayloadSha256`, `OperationId`) to [`DurableInbox.ProcessAsync`](../src/Banking.Infrastructure/Inbox/DurableInbox.cs).
  2. `DurableInbox.ClaimAsync` executes `INSERT INTO inbox_messages ... ON CONFLICT (consumer, message_id) DO NOTHING`.
  3. When the duplicate delivery arrives, `inserted == 0`; `ClaimAsync` locks the existing row (`FOR UPDATE`), verifies that `PayloadSha256` and `OperationId` match (throwing `InboxPermanentException("MessageIdentityConflict")` if a poisoned message reused a `MessageId` with different content), sees `Status == 'Completed'`, and returns `InboxOutcome.Duplicate` without re-running `TransferAuditHandler`.
- **Verification Tests:** [`DurableInboxTests`](../tests/Banking.IntegrationTests/DurableInboxTests.cs), [`InboxRabbitMqTests`](../tests/Banking.IntegrationTests/InboxRabbitMqTests.cs).

### Scenario E: Dead-Letter Quarantine (`Failed` Outbox State) & Operator Replay
- **Failure Mode:** A prolonged broker outage exceeds `OutboxDelivery:MaxAttempts` (default 5 attempts), causing `OutboxMessageCompletion` (or `OutboxMessageClaimer` quarantine cleanup) to transition the message to terminal `Status = 'Failed'`.
- **Recovery Mechanism:**
  1. Operators inspect quarantined messages via `GET /api/v1/outbox?status=Failed` (Admin-only, redacted delivery metadata).
  2. Once the broker outage is resolved, an administrator invokes `POST /api/v1/outbox/{messageId}/replay` ([`OperationalReadsController.ReplayOutbox`](../src/Banking.Api/Controllers/OperationalReadsController.cs)).
  3. [`OperationalReadService.ReplayFailedOutboxMessageAsync`](../src/Banking.Infrastructure/Observability/OperationalReadService.cs) executes an atomic guarded update (`WHERE id = @messageId AND status = 'Failed'`) resetting `status = 'Pending'`, `retry_count = 0`, `error = NULL`, `lease_token = NULL`, and `next_attempt_at = NULL`, and increments `ledgerforge.outbox.messages.total{outcome="dead_letter_replayed"}`.
  4. `OutboxPublisherWorker` claims the re-queued message on its next poll cycle and delivers it to RabbitMQ, while `DurableInbox` guarantees idempotency even if an earlier attempt had actually reached the broker.
- **Verification Test:** [`CoreLedgerWorkflowTests.Configured_outbox_attempt_budget_quarantines_without_touching_finances`](../tests/Banking.IntegrationTests/CoreLedgerWorkflowTests.cs#L228).

### Scenario F: Python ML Inference Service Outage or High Latency (Fail-Open Boundary)
- **Failure Mode:** During a simulated card transaction (`POST /api/v1/risk/simulated-card-transactions`), the ML risk evaluator throws an exception or the assessment persistence fails.
- **Recovery Mechanism:**
  - In [`PaymentRiskAssessmentService.cs`](../src/Banking.Infrastructure/Risk/PaymentRiskAssessmentService.cs#L97-L185), `transfers.TransferAsync(...)` commits the double-entry financial transfer **before** advisory risk scoring runs.
  - Any exception during risk evaluation is caught, logged as a warning, and recorded with `Status = "failed_open"`, `RiskCategory = "Unavailable"`, and `RiskScore = null`. Advisory ML failures never block, roll back, or corrupt money movement.

---

## 3. Outbox & Durable Inbox State Machine Diagram

```mermaid
stateDiagram-v2
    direction LR
    [*] --> Pending: Committed in PostgreSQL TX with Journal & Event
    Pending --> Processing: ClaimNextAsync (FOR UPDATE SKIP LOCKED)\nAssigns lease_token & lease_expires_at (+60s)\nIncrements retry_count
    Processing --> Processed: Publish OK + MarkProcessedAsync\n(WHERE lease_token matches & not expired)
    Processing --> Pending: Publish Error (< MaxAttempts)\nMarkFailedAsync sets exponential backoff next_attempt_at
    Processing --> Processing: Worker Crash / Lease Expired\nReclaimed with new lease_token (stale worker fenced)
    Processing --> Failed: Attempts Exhausted (retry_count >= MaxAttempts)\nQuarantined Dead-Letter State
    Failed --> Pending: Admin Operator Replay\nPOST /api/v1/outbox/{id}/replay (resets retry_count = 0)
    Processed --> [*]
```
