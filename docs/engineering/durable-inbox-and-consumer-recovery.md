# Durable inbox and transfer audit consumer recovery

## Architecture audit and scope

Baseline: `main` at `5fd48ca` (PRs #5 and #6). The baseline had **no inbound
business-message consumer**: the worker configured RabbitMQ publication only.
Account, deposit, transfer and simulated PIX services already committed events,
read models, journals, API idempotency records and outbox rows in PostgreSQL
transactions. Account locks, aggregate version uniqueness and journal operation
uniqueness protected API writes. The outbox used atomic claims, five delivery
attempts, expiring leases and token-fenced completion. A publish followed by a
crash before recording completion could still publish the same MessageId again.
There was no durable record proving that a downstream handler consumed it.

The smallest meaningful new boundary is **transfer posting audit**. The consumer
handles the existing `TransferCompletedIntegrationEvent`, verifies the committed
transfer against its two USD journal postings and journal occurrence time, and records a receipt. It also
covers the transfer underlying simulated PIX. It does not debit/credit accounts,
create journals, score fraud, invoke external services or send notifications.
Money-deposit and PIX-completion notifications have no new consumer in this
milestone; inventing monetary behavior for them would misrepresent this system.

```mermaid
flowchart LR
    API[Existing financial API transaction] --> Journal[(Journal and account state)]
    API --> Outbox[(Existing outbox)]
    Outbox --> Publisher[Existing leased publisher]
    Publisher --> Broker[RabbitMQ durable transfer-audit queue]
    Broker --> Claim[Short inbox claim transaction]
    Claim --> Work[Inbox row lock and fenced work transaction]
    Journal --> Work
    Work --> Receipt[(One audit receipt per TransferId)]
    Work --> Completed[(Inbox Completed)]
    Completed --> Ack[Consumer returns then broker ACK]
```

The claim key is `(consumer, MessageId)`, enforced by a PostgreSQL primary key.
A canonical SHA-256 fingerprint covers the event contract and business fields,
including description and UTC occurrence time, normalizing decimal scale and
time-zone offset. Execution headers are excluded. A reused key with a different
fingerprint or operation ID is rejected, including after completion.

Receipts additionally have a primary key on **TransferId**, so assigning a fresh
MessageId to the same operation cannot create a second receipt. A conflicting
fingerprint cannot replace that outcome. Receipt inserts and inbox completion
share the same scoped DbContext/transaction. Receipt rows contain UUID references,
a fingerprint and verification time, not raw customer identifiers or amounts.

## Transactions, ownership and acknowledgment

1. In a short Read Committed transaction, `INSERT ... ON CONFLICT DO NOTHING`
   admits the message. Existing identities are locked with `SELECT FOR UPDATE`.
   Completed deliveries return Duplicate; conflicting or terminal deliveries fail.
2. A successful claim durably reserves an attempt, a random token and a 60-second
   lease. A crash immediately afterward consumes its attempt budget.
3. The work transaction locks that inbox row and verifies token, status, attempt,
   fingerprint and lease. It validates the committed transfer/journal and inserts
   the receipt. Completion again checks ownership and **clock_timestamp()** before
   committing. `NOW()` would incorrectly use transaction-start time for expiry.
4. Only after this commit does the consumer return to MassTransit. Its normal
   receive pipeline then acknowledges the delivery. An ACK is not part of the
   PostgreSQL transaction and may be lost.

An expired claim can be reclaimed only while holding the row lock. A running
work transaction keeps competitors out even if its lease expires; its final
expiry check then prevents committing stale work. A stale owner cannot overwrite
another token's state. There are no in-memory correctness locks. PostgreSQL
releases work locks on connection/process loss, and redelivery can reclaim the
expired durable claim. Local lock/statement/idle-transaction timeouts bound
stalls (5/20/30 seconds respectively). No broker/HTTP calls occur inside work
transactions; PostgreSQL queries are the handler's only I/O.

```mermaid
stateDiagram-v2
    [*] --> Processing: durable claim attempt 1
    Processing --> Completed: receipt and completion commit atomically
    Processing --> RetryableFailed: work rollback and owned failure update
    Processing --> Failed: permanent error or attempt budget exhausted
    RetryableFailed --> Processing: next durable claim
    Processing --> Processing: expired lease reclaimed with a new token
    Completed --> Completed: identical replay suppressed
    Failed --> Failed: terminal within retention window
```

Processing and completion are intentionally separate transactions: this preserves
attempt counts across crashes. A crash may leave Processing rather than a failure
reason. A failed attempt's separate diagnostic update is token-fenced; if database
access also fails, its persisted claim expires instead. If work commit confirmation
throws, the failure path checks for a matching durable Completed row when its
owned failure update affects no rows. That positive proof reconciles success,
including on the fifth attempt; an unknown database outcome is never ACKed as
success. If reconciliation cannot reach the database, broker retry/replay checks
the committed row and semantic receipt later.

## Retries, error queues and controlled recovery

There are at most **five durably admitted processing attempts per identity**.
Concurrent `InboxBusy` responses do not consume another owner's attempt.
MassTransit applies four bounded in-process retries at 1, 5, 15 and 60 seconds;
the last interval crosses an abandoned 60-second claim lease. Permanent inbox
exceptions bypass retries. Exhausted retries/permanent failures go through the
normal MassTransit `_error` transport and fault handling. Infrastructure outages
can exhaust broker retries before admitting work; they must not be treated as
successful consumption.

`WaitUntilStarted` ensures the worker establishes its receive topology before
starting outbox publication. This matters on the first deployment: a publisher
confirmation alone does not prove that any queue was bound to an exchange.
The production endpoint is `ledgerforge-transfer-audit-v1`, durable, with prefetch
16 and consumer concurrency 8. These are conservative configuration bounds, not
measured throughput claims. Retries retain receive slots; sustained outages need
operator intervention or a future delayed-redelivery policy.

For an abandoned Processing row, repair the dependency and redeliver the unchanged
message after lease expiry. Do not delete or reset a Completed row. A Failed row
is terminal within the retention window: retain and investigate its evidence. After investigating/fixing a retry-exhausted
failure, an operator may explicitly publish a recovery copy of the same event
with a **new MessageId**, preserving correlation and using the old MessageId as
InitiatorId/causation. TransferId and the permanent receipt remain the semantic
protection. A bad payload must be corrected from the trusted source of truth,
never edited in place under its original identity. Do not bulk replay an error
queue without classifying errors and verifying source hashes.

## Failure matrix and exact guarantees

| Failure/scenario | Durable result and recovery |
| --- | --- |
| First valid delivery | One receipt and Completed inbox row commit together; then ACK. |
| Same identity, same payload | Completed replay skips the handler; no new receipt. |
| Concurrent same identity | PK admission, row locks and lease fencing permit one owner. Competitors retry or suppress. |
| Same identity, conflicting payload | Permanent identity conflict; original outcome/fingerprint stay unchanged; offending delivery is parked. |
| New identity, same TransferId | Receipt uniqueness suppresses a second semantic receipt; conflicting outcomes fail. |
| Crash after claim, before work | Processing lease remains; redelivery reclaims after expiry, with an incremented attempt. |
| Crash/cancellation before work commit | Receipt rolls back. Interrupted ownership expires; no financial or receipt commit. |
| Lease expires during work | Completion fence fails; receipt rolls back; another token may recover. |
| Commit succeeds, client commit confirmation lost | Matching durable completion reconciles success instead of falsely reporting terminal failure. |
| Commit succeeds, ACK/connection lost | Broker redelivers; Completed suppresses the handler. |
| Transient SQL failure | Work rolls back; RetryableFailed records a bounded code; next claim retries. |
| Permanent outcome/journal mismatch | Work rolls back; Failed is durable; broker parks the delivery. |
| Process repeatedly crashes | Durable reservations exhaust the same five-attempt budget. |
| Database unavailable during failure recording | Original claim remains recoverable after expiry; broker/error queue retains payload. |
| Legacy event without trace headers | TransferId comes from the payload; optional trace/request/causation remain absent; a local consumer span is generated. |

The demonstrated guarantee is **at-least-once delivery with effectively-once
committed audit receipts**, subject to durable broker/database storage and receipt
retention. It is not exactly-once message delivery. This handler has **no financial
side effect**. Tests establish unchanged balances, events, journals and postings;
they do not pretend to demonstrate a new message-driven monetary operation.
A future monetary handler must enlist its actual financial writes in this same
work transaction and add its own operation-level uniqueness and invariants.

## Observability, privacy and retention

Logs/activities identify MessageId, TransferId/OperationId, correlation, consumer,
reserved attempt, Completed/Duplicate result, latency and bounded failure reason.
Failures are observable in inbox status/last_error_code and broker `_error` queues.
Original request, causation and valid W3C traceparent are stored once; retry
execution produces fresh spans without making those headers business authority.
No payloads, account IDs, descriptions, JWTs or provider exception text are added
to application diagnostics. Broker error messages necessarily retain the original
payload: restrict access, export evidence securely, and apply an operator-reviewed
retention policy. Generic broker/framework logging is not a universal PII redactor. Production
deployment should restrict the worker database role to reading financial tables
and writing only outbox/inbox/receipt state; the local demo uses the existing
shared development role and does not demonstrate that privilege separation.

The hourly retention worker deletes terminal delivery records older than 90 days
in batches of 1,000. Completed rows require a matching permanent transfer receipt;
Failed rows expire 90 days after their last admitted attempt. MessageId collision
protection and terminal-failure history are therefore a **90-day delivery-history
window**, not indefinite storage. After expiry, that delivery identity can be
admitted again. The per-transfer receipt remains with the financial audit history
and protects semantic duplicate effects beyond the window. Do not delete it
independently of the ledger's retention policy.
Processing/RetryableFailed rows are not silently purged. Broker redelivery/error
recovery must drive them to completion or terminal failure. Operators must monitor
oldest ages/counts, investigate and securely export terminal evidence before its
90-day expiry, and bound error-queue retention. Deployment-specific alerting and
secure archival are operational prerequisites, not implemented dashboards. A
stopped retention worker or unresolved active backlog requires intervention; no
infinite-storage guarantee is claimed under those operational failures.

Useful redacted diagnostic queries:

```sql
SELECT status, count(*), min(received_at) FROM inbox_messages GROUP BY status;
SELECT consumer, message_id, operation_id, attempt_count, last_error_code
FROM inbox_messages WHERE status IN ('Failed', 'RetryableFailed');
SELECT consumer, message_id, attempt_count FROM inbox_messages
WHERE status = 'Processing' AND lease_expires_at <= clock_timestamp();
```

## Migration, tests and limitations

Apply the additive `AddDurableInboxAndTransferAudit` EF migration before starting
the new worker. The API's existing startup migration path does this for the local
Compose stack, whose worker waits on API readiness. For rolling deployments,
apply migrations and provision the subscription before enabling publishers.
Do not roll back the new tables while deliveries may be replayed: the Down migration
removes deduplication/audit evidence, even though it does not remove financial tables.
Existing event/outbox payloads and financial code are unchanged. Messages
published before this queue existed are not retroactively delivered; historical
backfill must explicitly replay trusted retained outbox records. Notifications
for pre-ledger historical transfers without a matching journal are parked after
bounded retries; the consumer never fabricates accounting entries to repair them.

```bash
python3 scripts/test_verify_release.py
bash scripts/verify-release.sh inbox-your-unique-run-id
# Focused deterministic PostgreSQL and RabbitMQ cases:
dotnet test tests/Banking.IntegrationTests/Banking.IntegrationTests.csproj \
  --configuration Release --filter 'FullyQualifiedName~DurableInboxTests|FullyQualifiedName~InboxRabbitMqTests'
JWT_SIGNING_KEY="$(openssl rand -base64 32)" docker compose build
```

Tests use disposable Testcontainers. Cancellation/transaction disposal simulates
pre-commit process interruption; a real unacknowledged RabbitMQ connection is
closed after database commit and a restarted consumer observes redelivery.
These are controlled failure-boundary tests, not an OS/process-kill chaos campaign.
Journal-corruption and pre-ledger fixtures use a privileged, transaction-local
trigger bypass only while preparing disposable test data. Consumer execution runs
with the existing ledger triggers enabled. These cases do not imply that normal
application writes can mutate immutable journals.
No load/volume claims, failover certification, broker HA guarantees or production
readiness certification are implied. The status/lease index does not index the
retention age predicates; benchmark and tune retention queries/indexes before a
high-volume deployment. No Python ML models, datasets or advisory
scoring behavior are changed.

Broker ACKs alone cannot atomically commit local database effects. MassTransit's
EF consumer inbox/outbox is a legitimate alternative with integrated inbox state,
outgoing message buffering and cleanup. This small custom inbox keeps the existing
publisher/schema intact, exposes its token/expiry/fingerprint semantics explicitly,
and needs no additional package. The cost is maintaining and testing this state
machine ourselves. Do not stack another inbox on this endpoint casually. A future
consumer that sends messages or calls external systems needs a transactional
outbox for those new outgoing effects; this receipt handler does neither.
See [MassTransit exception handling](https://masstransit.io/documentation/concepts/exceptions)
and [consumer outbox concepts](https://masstransit.io/documentation/patterns/transactional-outbox).

## Five-minute interview walkthrough

1. **0–1 min: Start with the real gap.** The API already commits money and its
   outbox atomically. Publisher retries can duplicate delivery. There was no
   downstream business consumer, so add a useful audit receipt, not another debit.
2. **1–2 min: Draw the two transactions.** Admission reserves durable identity,
   attempt and lease. Work locks/fences that identity and commits receipt plus
   completion together. ACK happens afterward and can be lost safely.
3. **2–3 min: Explain competing owners.** Unique keys arbitrate insertion; row
   locks serialize work; tokens and wall-clock expiry reject stale owners. A
   second MessageId still meets the unique TransferId receipt guard.
4. **3–4 min: Show the failure tests.** Pause before commit and cancel: no receipt.
   Close a real broker connection after commit without ACK: redelivery is suppressed.
   Change the payload under the same identity: preserve the original and park it.
5. **4–5 min: State the limits.** Effectively-once committed receipts, not exactly-once
   transport or newly proven message-driven money. Explain retention windows,
   error-queue operations, historical backfill and the MassTransit EF alternative.
