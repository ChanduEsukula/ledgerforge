# Core ledger workflows

LedgerForge remains a local educational financial system. This phase adds core accounting and operational workflows without adding an AI service or enabling any external model provider.

## Boundaries and data flow

```mermaid
flowchart LR
  Client --> Auth[ASP.NET Core JWT and role checks]
  Auth --> Commands[Existing financial services]
  Auth --> Reads[Authorized bounded read services]
  Commands --> Tx[PostgreSQL transaction and ordered account locks]
  Tx --> Events[(Account event streams)]
  Tx --> Journals[(Immutable balanced journals)]
  Tx --> Views[(Accounts, transfers, statements)]
  Tx --> Idem[(Saved idempotency outcomes)]
  Tx --> Outbox[(Outbox intents)]
  Outbox --> Worker[Independent leased publisher]
  Worker --> Broker[RabbitMQ]
  Broker --> Inbox[Durable inbox and non-financial audit receipt]
  Reads --> Views
  Reads --> Journals
  Reads --> Events
  Reads --> Outbox
  Reads --> Runs[(Immutable reconciliation history)]
```

All accounting remains authoritative in .NET and PostgreSQL. Amounts are explicitly USD, operations reject fractional cents and values outside `numeric(18,2)`, and journals store integer minor units. Existing historical `Money` JSON deserialization remains compatible. Arbitrary SQL, broker controls and financial repair commands are not public APIs.

## Compensating transfer reversals

`POST /api/v1/transfers/{transferId}/reversal` is Admin-only and requires `Idempotency-Key` and `{"reason":"Customer correction"}`. It reverses a completed internal transfer, including a transfer underlying simulated PIX/card payments. It does not reverse external settlement or deposits.

The service posts a new ordinary transfer in the opposite direction for the exact original amount, retaining the operator identity in event metadata. This reuses account locking, event-version checks, active-account and sufficient-funds rules, double-entry guards, statement creation, transactional outbox and the existing transfer-audit consumer. The recipient must still have sufficient funds, and both accounts must be active. There is no overdraft or administrative invariant bypass.

`transfer_reversals` links the original and compensating transfer. Its primary key prevents two compensations for one original; the compensating transfer ID is also unique. A database trigger verifies opposite accounts, equal amount, completed status and no reversal chains. Links cannot be updated or deleted. The original transfer and journal remain unchanged and retain their historical `Completed` status. The paginated transfer history separately reports `reversedByTransferId` and `reversesTransferId`. `GET /api/v1/transfers/{transferId}/reversal` returns both journal IDs, the compensation, reason, requesting operator, correlation ID and timestamp.

Idempotency is scoped to `(operator, TransferReversal, key)`. The same key and request replays the saved response; changed inputs return 409. A second advisory transaction lock on the original transfer serializes different-key and different-operator attempts. The compensation, linkage, account events/projections, statements, journals, outbox and saved response commit together. If any persistence step fails, everything rolls back. Retry uncertain outcomes with the retained original key and body.

## Reconciliation and history

Existing read-only `GET /api/v1/ledger/reconciliation` and `/trial-balance` remain Admin-only. They compare account projections with event-stream replay and journal balances, plus system clearing/liability totals. Operation comparisons now also detect missing/duplicate transfer journals, missing transfer projections, incorrect posting amounts/accounts, missing/duplicate/mismatched statements, and deposit journal/statement discrepancies. The pure comparison rules are unit-tested with synthetic corrupt inputs; PostgreSQL constraints normally prevent several of those states.

`POST /api/v1/ledger/reconciliation-runs` explicitly creates an immutable history record. It holds a repeatable-read snapshot and serializes history creation independently of financial writers. Account event streams are fetched in a batch rather than one query per account. The result includes the full report, stable unresolved discrepancy keys, and keys absent from the new report that were present in the previous run (`resolvedSincePreviousRun`). A resolution means the discrepancy was not observed in the next complete comparison; it is not permission to edit financial records or proof of external settlement. Previous reports remain unchanged.

`GET /api/v1/ledger/reconciliation-runs?page=1&pageSize=20` lists history summaries; `GET /api/v1/ledger/reconciliation-runs/{id}` retrieves the original report. These endpoints are Admin-only and rate-limited. Ordinary GET reconciliation does not write history. Reconciliation never repairs money or balances. Supported comparison data is the internal simulated ledger, transfer/statement projections and account events; PaySim import retains its existing audit/replay workflow. External bank statements and payment rails are not integrated.

## Read APIs

| Endpoint | Authorization | Semantics |
|---|---|---|
| `GET /api/v1/accounts` and `/accounts/{id}` | Existing owner/Admin rules | Account state and operational balance |
| `GET /api/v1/accounts/{id}/statement` | Owner/Admin | Paginated deposit/transfer history |
| `GET /api/v1/transfers` | Authenticated; customers see their own initiated transfers, Admin sees all | Newest first, stable ID tie-break; optional `accountId`, `from`, `to`, `page`, `pageSize`; reversal links included |
| `GET /api/v1/transfers/{id}` | Existing owner/Admin rules | Original committed transfer projection |
| `GET /api/v1/ledger/accounts/{id}/entries` | Owner/Admin | Paginated postings and ledger-derived balance |
| `GET /api/v1/ledger/journal-entries/{id}` | Involved owner/Admin | Balanced journal and postings |
| `GET /api/v1/accounts/{id}/audit` | Owner/Admin | Paginated account event IDs, versions, event names, UTC times and correlation IDs; no raw payload/metadata |
| `GET /api/v1/outbox` | Admin | Paginated delivery metadata; optional status/correlation ID; no raw payload, headers, error text or lease token |
| `GET /api/v1/investigations/transfers/{id}/evidence` | Admin | Existing deterministic, model-independent payment/journal/idempotency/delivery/audit evidence |

New page sizes are 1–100 and invalid or overflowing offsets return 400 ProblemDetails. Use UTC timestamps for date filters. New sensitive read responses use `Cache-Control: no-store`. Demo identities remain restricted by the existing allowlist and cannot reverse transfers or read operator endpoints. Reversal compensation is initiated by an Admin, so affected customers use their statements/ledger/audit for its details; direct compensation transfer retrieval remains under existing initiator/Admin authorization.

Unhandled errors now return sanitized ProblemDetails with a diagnostic request ID, rather than escaping as arbitrary exception responses. Expected business failures retain 400/403/404/409 semantics. This does not expose connection strings, SQL or stack traces to API callers.

## Outbox guarantees and configuration

Financial posting and outbox insertion are atomic. Publication is **at least once**: a crash after broker confirmation but before local completion can cause redelivery with the same message ID. Durable inbox processing deduplicates non-financial transfer audit receipts. `Processed` is publisher completion, not proof of consumer completion; an audit receipt is evidence of consumer verification, not another money movement.

The API and worker share validated configuration keys:

| Setting | Default | Allowed range |
|---|---|---|
| `OutboxDelivery__MaxAttempts` | 5 | 1–20 |
| `OutboxDelivery__LeaseSeconds` | 60 | 60–3600 |
| `OutboxDelivery__MaxRetryDelaySeconds` | 60 | 1–3600 |

Retry delay is exponential and capped. The minimum lease exceeds the worker's 30-second publish timeout. Every attempt consumes the durable attempt count, including expired claims. Exhausted work is quarantined as `Failed` and visible through the Admin read API. Transient failures and stale claims recover automatically within the configured budget. There is no public requeue/reset API; terminal quarantine requires operator diagnosis and a separately designed, audited remediation procedure. Never repost money to resolve missing delivery.

## Local setup and verification

Prerequisites: .NET 10 SDK, Docker Desktop/Engine with Compose, Python 3 for verification scripts, and Node/npm for standalone frontend work. No paid APIs are needed.

For a **new local core instance** (the project name isolates its database from portfolio/default stacks):

```bash
export JWT_SIGNING_KEY="$(openssl rand -base64 48)"
export API_PORT=5001 POSTGRES_PORT=15432 REDIS_PORT=16379
export RABBITMQ_PORT=15672 RABBITMQ_MANAGEMENT_PORT=15673
docker compose -p ledgerforge-core -f docker-compose.yml -f deploy/local/compose.core.yml up --build -d --wait
curl --fail http://127.0.0.1:5001/health/ready
```

Swagger is at `http://127.0.0.1:5001/swagger`. This local-only Development overlay seeds the existing fictional `admin@test.com` and `customer@test.com` fixtures (password `Password123!`), disables Demo restrictions for normal authenticated development, and explicitly disables the existing external model providers. Register other fictional customers through `/api/v1/auth/register`. Do not use Development fixtures, default database/broker credentials or this overlay in public/production environments. Database migrations initialize this new instance at startup; review migrations and back up existing databases before upgrading them. Both app containers run as the .NET image's non-root user. `/health/ready` checks PostgreSQL, not broker availability; posting is intentionally independent of RabbitMQ availability.

Stop while retaining this instance's database:

```bash
docker compose -p ledgerforge-core -f docker-compose.yml -f deploy/local/compose.core.yml down
```

Reproducible checks:

```bash
dotnet restore Banking.sln
dotnet build Banking.sln -c Release --no-restore
dotnet test Banking.sln -c Release --no-restore
bash scripts/run-core-demo.sh
bash scripts/verify-core-compose.sh
dotnet format Banking.sln --verify-no-changes --no-restore
dotnet list Banking.sln package --vulnerable --include-transitive --no-restore
```

`run-core-demo.sh` runs one end-to-end HTTP/domain/messaging scenario on fresh Testcontainers infrastructure. It creates accounts, posts/replays a transfer, verifies journals/balances, stops the actual isolated RabbitMQ container, commits another transfer while the publisher is stopped, observes Pending outbox evidence, restores the broker and recreates the worker, observes a real consumer receipt, persists reconciliation, injects and restores a statement discrepancy **only in the disposable test database**, verifies resolved history, posts a permitted reversal, and verifies final balances and correlated audit history. The scenario deliberately stops the publisher during the outage to retain a deterministic Pending observation; live publish failure, lease fencing and crash-after-publish recovery are separately covered by the existing outbox tests. This is not a claim about a continuously running worker during an unlimited outage.

`verify-core-compose.sh` builds actual API/worker images, starts a uniquely named disposable Compose project, runs `smoke-core-http.py`, and removes only its own containers/volumes. It uses ports 15901–15905 and fails safely if unavailable. It never operates on a developer's existing database. The independent Testcontainers demo is the failure-simulation proof; the Compose smoke is the packaged startup/connectivity proof.

The Compose verifier also stops its worker and actual broker, repeats the financial HTTP workflow while the broker is unavailable, restarts both, and checks real audit receipts for every transfer including the outage backlog. RabbitMQ now uses a named data volume and stable hostname so container recreation does not discard durable broker state. The verification stack permits up to 60 evidence requests/minute solely for its bounded combined-backlog polling; normal local development retains the default of ten. Ordinary `docker compose down` preserves database and broker volumes; `down --volumes` destroys them and is appropriate only for explicitly disposable test projects.

For an existing stack that predates the broker volume, drain queues and back up broker data/definitions before recreating its RabbitMQ container. Adding a named volume does not migrate data from an old container's writable layer. This task verified new isolated stacks and did not recreate or migrate the user's existing broker/database state.

## Remaining production boundaries

Reconciliation still materializes bounded portfolio datasets in memory; it is not a large-scale production batch engine. Deposit reversals, partial reversals, FX, external settlement, public terminal-message remediation, full token-family revocation, distributed rate limiting, worker health/metrics, backups/disaster recovery certification and a deployment security assessment remain outside this local milestone. Account event history and reversal/reconciliation records do not constitute a complete security audit trail of every login/read/admin action. Existing research ML remains advisory and requires its original upstream CardSim prerequisite for the complete Python test suite. None of these limitations should be described as verified production guarantees.

See the dated [core completion audit](../audits/core-completion-2026-11-21.md) for exact commands/results and the AI integration gate.
