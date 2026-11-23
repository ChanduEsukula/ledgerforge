# LedgerForge Intelligence

**AI-Powered Financial Transaction Simulation, Fraud Detection, Anomaly Detection & Distributed-Systems Monitoring Platform**  
*C# · .NET 10 · ASP.NET Core · PostgreSQL · RabbitMQ · Docker · React 19 · TypeScript · Python · PyTorch · scikit-learn · FastAPI · Azure Bicep*

LedgerForge Intelligence is a non-commercial graduate-student portfolio project engineered by Chandu Esukula (M.S. in Computer Science, Dec 2027) demonstrating advanced software engineering, payments architecture, machine learning, and cloud infrastructure for engineering roles at Microsoft, Stripe, and peer technology leaders.

The platform unites three core capabilities:
1. **Digital Banking Simulator:** Event-sourced account movements, double-entry minor-unit ledger postings, transactional outbox pattern, lease token fencing, durable inbox deduplication, and exact-idempotency reconciliation.
2. **Financial Intelligence:** Supervised fraud probability prediction (HistGradientBoosting, Random Forest, Logistic Regression), unsupervised anomaly detection (PyTorch Tabular Autoencoder vs. Isolation Forest), and SHAP-grounded explainability served via a decoupled Python FastAPI microservice.
3. **Engineering Reliability Center & Failure Lab:** Real-time visibility into distributed message broker delivery, outbox lease fencing, trial balance reconciliation, and interactive failure simulation drills (lost HTTP responses, worker crashes, and duplicate delivery absorption).

---

### Key Documentation & Research Reports

- **[Azure Deployment & Readiness Plan](docs/AZURE_DEPLOYMENT_PLAN.md):** Complete repository audit, service communication matrix, messaging/auth evaluations, and implementation roadmap.
- **[Azure Cloud Architecture](docs/AZURE_ARCHITECTURE.md):** Azure Container Apps, Bicep IaC (`infra/azure/`), Private VNet PostgreSQL vs. Serverless TLS, and RabbitMQ trade-offs.
- **[Step-by-Step Azure Deployment Guide](docs/AZURE_DEPLOYMENT_GUIDE.md):** Prerequisites, GitHub Actions OIDC setup, least-privilege DB roles, two-phase migration gate, rollback, and cleanup.
- **[Azure Cost Estimate & FinOps Controls](docs/AZURE_COST_ESTIMATE.md):** Monthly cost comparison across profiles, idle-billing traps (7-day PostgreSQL auto-restart, worker replicas), and $0 safeguards.
- **[Security & Threat Model](docs/SECURITY_MODEL.md):** JWT Bearer + Demo Session sandbox, Microsoft Entra ID evaluation, rate limiting, defensive headers, and telemetry redaction.
- **[Failure Recovery & Consistency Guarantees](docs/FAILURE_RECOVERY.md):** Lost HTTP responses, concurrent debit locking, outbox lease token fencing, dead-letter replay, durable inbox deduplication, and fail-open ML.
- **[Measured Performance & Scalability Results](docs/PERFORMANCE_RESULTS.md):** Actual k6 transfer/statement latency (`51.11 ms` / `19.57 ms` p95), outbox drain (`409.31 msg/s`), ML latency, and 10x/100x scaling analysis.
- **[Stripe & Microsoft Software Engineering Interview Guide (2027–2028)](docs/INTERVIEW_GUIDE.md):** 16 in-depth architectural Q&As with sequence diagrams and exact codebase references.
- **[System Architecture Specification](docs/engineering/intelligence-platform-architecture.md):** Complete end-to-end design, data flow, double-entry invariants, and security boundaries.
- **[Dataset Audit & Lineage Report](docs/audits/dataset-audit-2026-11-21.md):** Provenance, schema, class imbalance, and leakage guards for CardSim and PaySim datasets.
- **[Machine Learning Research Report](docs/research/machine-learning-report.md):** Empirical model evaluation, PR-AUC vs. ROC-AUC, Platt calibration, and SHAP explainability.
- **[Deep Learning Autoencoder Experiment Report](docs/research/deep-learning-autoencoder-report.md):** PyTorch Tabular Autoencoder architecture, MSE reconstruction loss, and comparison with Isolation Forest.

---

**Project status:** Verified local full-stack demonstration & validated Azure Bicep / OIDC CI/CD infrastructure.
- **.NET Tests:** **487 passed (215 unit, 267 integration, 5 architecture), 0 failed.**
- **Python ML & Infra Tests:** **140 pytest + 35 script/migration-gate/Bicep tests passed, 0 failed.**
- **Playwright Browser Tests:** **67 passed, 0 failed.**
- **Release Build:** Clean .NET 10 Release build, Vite production build, and canonical `infra/azure` `az bicep build` validation.
- **Cloud Spending:** Strict $0 cloud spending maintained (local verification and validated Bicep templates).
- **Fictional Data Only:** Does not process real money or connect to external payment rails.

PIX is simulated locally and does not connect to Banco Central or any real payment network.


## Verified Status and Engineering Limitations

LedgerForge is a local educational banking backend, not a production-certified financial platform.

**Verified implementation:**

- All solution projects target .NET 10.
- The Docker Compose stack includes the API, worker, PostgreSQL, Redis, and RabbitMQ.
- The API liveness (`/health/live`) and database readiness (`/health/ready`) endpoints returned HTTP 200 during local verification.
- The October 31, 2026 local verification passed 333 .NET tests (110 unit, 5 architecture, and 218 integration tests) plus 95 Python `pytest` tests in `ml/tests`, with zero failures and zero skipped tests.
- Reverse-proxy `X-Forwarded-For` / `X-Forwarded-Proto` handling (`UseForwardedHeaders`) is configured for trusted proxy deployments.
- Financial posting uses PostgreSQL transactions, account locking, event-version checks, double-entry ledger constraint triggers, and persisted outbox messages.
- Current PIX payment operations provide durable replay with tested concurrent same-key submissions.

**Known limitations:**

- PIX is an internal simulation; no external payment network is connected.
- Double-entry posting and internal reconciliation are implemented for supported financial operations. Admin-authorized full transfer reversals post linked, immutable compensating transfers with the existing balance and idempotency safeguards. Reconciliation runs preserve discrepancy and resolution history. The ledger is not a general-purpose, multi-currency accounting system; deposit/partial reversals and external settlement are not implemented.
- Deposit and transfer idempotency and concurrent replay protections are implemented; broader ambiguous-outcome and process-restart verification remains planned.
- The outbox publisher includes lease-based recovery and retries. A durable inbox-backed transfer audit consumer verifies committed transfer journals without changing balances. Other notification consumers and monetary consumer workflows remain unimplemented.
- `/health/ready` verifies PostgreSQL database connectivity; RabbitMQ broker readiness is not separately probed on the API health endpoint.
- Performance targets have not been validated through measured cloud load testing.
- Production deployment, backup recovery, and operational security have not been certified.

For the detailed technical assessment, see:

- [CardSim, ML & Agentic AI Architecture Plan](docs/engineering/cardsim-and-agentic-ai-plan.md)
- [Double-entry ledger design](docs/engineering/double-entry-ledger-design.md)
- [Reliability guarantees](docs/engineering/reliability-guarantees.md)
- [Operation and trace identity](docs/engineering/operation-tracing.md)
- [Durable inbox and consumer recovery](docs/engineering/durable-inbox-and-consumer-recovery.md)
- [Known limitations](docs/engineering/known-limitations.md)
- [Phase 1 implementation report](docs/audits/phase-1-implementation-report.md)

## Business Rules

- Account balance must never become negative.
- New accounts start active with a zero balance.
- Inactive accounts cannot send or receive money.
- Financial operations require an `Idempotency-Key`.
- Repeating a completed request with the same idempotency key and payload returns its stored response. Concurrent replay protection is implemented, with additional failure-boundary verification planned.
- The same idempotency key with a different request returns `409 Conflict`.
- Customers can operate only their own accounts.
- Admin users can activate, deactivate, and inspect accounts, but cannot bypass financial invariants.
- The Event Store is the source of truth for financial movements.
- Statement and account tables are read models, not the financial source of truth.

## Architecture

```mermaid
flowchart TD
    Client[Client] --> API[Banking.Api]
    API --> APP[Banking.Application]
    APP --> DOMAIN[Banking.Domain]
    API --> INFRA[Banking.Infrastructure]
    INFRA --> PG[(PostgreSQL)]
    INFRA --> REDIS[(Redis)]
    INFRA --> OUTBOX[(Outbox Table)]
    WORKER[Banking.Worker] --> INFRA
    WORKER --> OUTBOX
    WORKER --> RABBIT[(RabbitMQ)]
    WORKER --> PG
```

The solution is split into:

- `Banking.Domain`: pure domain model, value objects, aggregate invariants, and domain events.
- `Banking.Application`: use case contracts, DTOs, CQRS command/query shapes, and infrastructure interfaces.
- `Banking.Infrastructure`: EF Core, PostgreSQL Event Store, Dapper queries, read models, auth persistence, idempotency, PIX persistence, and Outbox persistence.
- `Banking.Api`: HTTP controllers, JWT bearer authentication, authorization, ProblemDetails, correlation ID, OpenTelemetry, Serilog, and health checks.
- `Banking.Worker`: background Outbox publisher using MassTransit and RabbitMQ.

## Tech Stack

- .NET 10
- ASP.NET Core Web API
- PostgreSQL
- EF Core
- Dapper
- Redis
- RabbitMQ
- MassTransit
- JWT Bearer
- xUnit
- FluentAssertions
- NetArchTest
- Testcontainers
- Serilog
- OpenTelemetry
- Docker Compose
- GitHub Actions
- k6

## Why This Architecture?

The project is intentionally more than CRUD. Financial systems need strong invariants, auditability, retry safety, and explicit consistency boundaries. The API accepts REST requests at the edge, routes writes through application services, protects invariants in the domain aggregate, persists append-only events, and updates read models for query performance.

Event Sourcing gives auditability and replayability for account movements. CQRS keeps write rules separate from read optimization. Transactional Outbox prevents a successful database transaction from being coupled to an unreliable broker publish. Idempotency keys make client retries safe.

## System Design Diagram

```mermaid
flowchart LR
    Browser[API Client] --> Api[Banking.Api]
    Api --> Auth[JWT and RBAC]
    Api --> Commands[Application Commands]
    Api --> Queries[Application Queries]
    Commands --> Account[Account Aggregate]
    Account --> EventStore[(event_store)]
    Commands --> ReadModels[(read models)]
    Commands --> Outbox[(outbox_messages)]
    Queries --> Dapper[Dapper]
    Dapper --> ReadModels
    Worker[Banking.Worker] --> Outbox
    Worker --> Broker[(RabbitMQ)]
```

## Request Flow

```mermaid
sequenceDiagram
    participant Client
    participant API
    participant App
    participant Domain
    participant EventStore
    participant ReadModel

    Client->>API: POST /api/v1/transfers
    API->>API: Authenticate, authorize, validate idempotency header
    API->>App: TransferMoneyCommand
    App->>EventStore: Load source and destination streams
    App->>Domain: Debit source and credit destination
    Domain-->>App: Domain events
    App->>EventStore: Append with expected version
    App->>ReadModel: Update transfer and statement views
    API-->>Client: 201 Created
```

## Event Flow

```mermaid
sequenceDiagram
    participant App
    participant Db as PostgreSQL Transaction
    participant Outbox
    participant Worker
    participant RabbitMQ

    App->>Db: Save events and read models
    App->>Outbox: Insert integration message
    Db-->>App: Commit
    Worker->>Outbox: Fetch pending messages
    Worker->>RabbitMQ: Publish integration event
    Worker->>Outbox: Mark Processed or retry
```

## Database Model

Core tables:

- `users`
- `refresh_tokens`
- `accounts_read_model`
- `transfers_read_model`
- `pix_keys`
- `statement_entries_read_model`
- `event_store`
- `outbox_messages`
- `idempotency_records`
- `ledger_accounts`
- `journal_entries`
- `journal_postings`
- `transaction_category_assignments` (customer planning metadata, separate from financial journals)
- `monthly_category_budgets` (customer planning metadata, stored in USD minor units)

`accounts_read_model` and `statement_entries_read_model` are optimized projections. They support reads and operational screens, but they are not the source of truth for financial balances.

## Event Store Design

The `event_store` table is append-only and contains:

- aggregate identity and type;
- event type and event version;
- aggregate version;
- JSON payload;
- metadata containing correlation, causation, and user information;
- occurrence timestamp.

The unique constraint on `aggregate_id + aggregate_version` is the core optimistic concurrency guard. If two requests try to append the next event for the same account, one wins and the other receives a conflict.

## API Contracts

Versioned endpoints use `/api/v1`.

- `POST /api/v1/auth/register`
- `POST /api/v1/auth/login`
- `POST /api/v1/auth/refresh`
- `POST /api/v1/auth/logout`
- `POST /api/v1/accounts`
- `GET /api/v1/accounts`
- `GET /api/v1/accounts/{accountId}`
- `PATCH /api/v1/accounts/{accountId}/activate`
- `PATCH /api/v1/accounts/{accountId}/deactivate`
- `POST /api/v1/deposits`
- `POST /api/v1/transfers`
- `GET /api/v1/transfers/{transferId}`
- `POST /api/v1/pix/keys`
- `GET /api/v1/pix/keys`
- `POST /api/v1/pix/payments`
- `GET /api/v1/accounts/{accountId}/statement?from=&to=&page=&pageSize=`
- `GET /api/v1/ledger/accounts/{accountId}/entries`
- `GET /api/v1/ledger/journal-entries/{journalEntryId}`
- `GET /api/v1/ledger/reconciliation` (admin)
- `GET /api/v1/ledger/trial-balance` (admin)
- `POST /api/v1/ledger/reconciliation-runs` (admin, persisted immutable reconciliation run)
- `GET /api/v1/ledger/reconciliation-runs` (admin)
- `POST /api/v1/transfers/{transferId}/reversal` (admin, idempotent compensating transfer reversal)
- `GET /api/v1/outbox` (admin, redacted delivery status)
- `POST /api/v1/outbox/{messageId}/replay` (admin, dead-letter outbox replay to Pending)
- `POST /api/v1/investigations/transfers/{transferId}` (admin, read-only advisory)
- `POST /api/v1/assistant/messages` (customer & active demo sessions, read-only Money Assistant)
- `GET /api/v1/planning/spending-summary?month=YYYY-MM` (customer & active demo sessions)
- `PUT /api/v1/planning/budgets` (customer & active demo sessions)
- `PUT /api/v1/planning/transactions/{operationId}/category` (customer & active demo sessions)
- `GET /health/live`
- `GET /health/ready`

Financial write endpoints require:

```http
Idempotency-Key: unique-operation-key
```

## Authentication and Authorization

The API implements JWT bearer authentication, refresh tokens, RBAC, and ownership checks.

Roles:

- `Customer`
- `Admin`

JWT claims:

- `sub`
- `email`
- `role`
- `jti`

Customers can open accounts, deposit to their own accounts, transfer from their own accounts, register PIX keys for their own accounts, and view their own statement. Admins can inspect and manage account status, but still cannot violate domain rules.

## Idempotency Strategy

Financial operations store an idempotency record keyed by:

```txt
user_id + operation_type + idempotency_key
```

The record contains a request hash, status code, response payload, creation time, and expiration. Retrying the same key with the same payload returns the stored response. Reusing the key with a different payload returns `409 Conflict`.

PIX payments have a dedicated `PixPayment` scope and store a stable payment response atomically with the transfer and completion events. Concurrent same-key requests are serialized in PostgreSQL before checking the saved outcome. Ambiguous pre-Phase-1 PIX keys return a conflict without moving more funds; see the [Phase 1 report](docs/audits/phase-1-implementation-report.md) for upgrade guidance. Expiration timestamps are currently informational; no key-purging policy is implemented. Direct deposits and transfers also serialize same-key requests using transaction-scoped PostgreSQL advisory locks and persist their saved responses atomically. Concurrent duplicate replay is covered by integration tests; broader ambiguous-outcome and process-restart verification remains planned.

## Concurrency Strategy

Consistency relies on PostgreSQL transactions, append-only event streams, unique constraints, and expected aggregate version checks.

Account status changes, deposits and transfers now lock affected account rows in a consistent order before replaying events. Account commands and money operations use explicit Read Committed transactions for atomic event/projection persistence. Event append-only behavior is an application convention, not database immutability enforcement.

Required concurrency scenario:

```txt
Given balance = 100
When 10 concurrent transfers of 30 are requested
Then only 3 succeed
And final balance = 10
And no negative balance exists
And failed transfers return 409 Conflict
```

Redis may be introduced for optimization, but it must not be the only consistency mechanism and must never become the financial source of truth.

## Outbox Strategy

Application services enqueue integration messages in `outbox_messages` in the same database transaction as the financial operation. `Banking.Worker` publishes pending messages to RabbitMQ through MassTransit, marks successful messages as `Processed`, retries failures, and eventually marks exhausted messages as `Failed`.

Command handlers do not publish directly to RabbitMQ.

The outbox does not guarantee exactly-once delivery. Expired Processing leases (including legacy messages without leases) are recovered, and lease tokens reject stale worker updates. The transfer audit consumer uses PostgreSQL inbox deduplication and per-transfer audit receipts; other notification types have no durable consumer yet.

## Observability

The API includes:

- Serilog structured logs;
- correlation ID middleware using `X-Correlation-ID`;
- OpenTelemetry traces and metrics;
- health checks at `/health/live` and `/health/ready`;
- Swagger/OpenAPI at `/swagger`;
- rate limiting with `429 Too Many Requests`;
- ProblemDetails error responses.

Correlation IDs are propagated through responses, logs, events, and Outbox metadata where applicable.

## Testing Strategy

Implemented:

- domain unit tests for money, account lifecycle, deposits, debits, transfers, and domain events;
- architecture tests enforcing Clean Architecture references;
- Testcontainers integration tests with PostgreSQL, Redis, and RabbitMQ;
- API integration tests for auth, accounts, deposits, transfers, PIX, statement, and Outbox writes;
- idempotency integration tests;
- concurrent transfer tests covering the required two-transfer and ten-transfer scenarios.

The most important test proves that concurrent transfers cannot create a negative balance.

## Performance Considerations

**These are design targets, not measured benchmarks or SLAs.**

Targets:

- `GET /statement` p95 under 300ms with 10k records;
- `POST /transfers` p95 under 500ms under moderate load;
- zero duplicate transfers under retry;
- zero negative balances under concurrency.

The `performance` folder contains starter k6 scripts for transfer and statement scenarios. These scripts are intended to be run against a locally seeded environment.


## Automated Banking Demo

Start LedgerForge:

    ./scripts/start-local.sh

Run the automated banking demonstration:

    python3 scripts/demo-banking.py

The demonstration registers two customers, opens accounts, deposits $100, transfers $30, and verifies final balances of $70 and $30.

It also verifies six persisted account events and checks that the current deposit and transfer outbox messages reach Processed status.

Each run generates unique customer identities and idempotency keys.

Requirements: Python 3, Docker, and the running LedgerForge stack. The script accesses the local PostgreSQL container directly.

A Processed outbox status does not prove exactly-once delivery or downstream message consumption.

## One-Command Local Demo

From the repository root, start the complete Docker stack:

    ./scripts/start-local.sh

The script checks Docker availability, generates a temporary JWT signing key if needed, and uses API port 5001 by default.

Stop the stack without deleting database volumes:

    ./scripts/stop-local.sh

Generating a new signing key when recreating the API invalidates previously issued JWTs. These scripts are intended for local demos.

## Quick Start — macOS / Linux

Prerequisites: Docker Desktop and Docker Compose.

Start Docker Desktop, then run these commands from the repository root:

    export JWT_SIGNING_KEY="$(openssl rand -base64 48)"
    API_PORT=5001 docker compose up --build -d

Verify the API:

    curl -i http://localhost:5001/health/ready

Expected result: HTTP 200.

Check containers:

    docker compose ps

Stop containers without deleting PostgreSQL data:

    docker compose down

The API applies database migrations during startup. The worker waits for the API health check before starting.

Generate JWT_SIGNING_KEY in each new Terminal session before using Docker Compose. Rotating the key invalidates previously issued tokens.

This Docker stack is for local development and demonstration, not production.

## Additional Local Setup Options

For macOS/Linux, use the Quick Start section above.

Keep your JWT signing key private and stable between sessions.

On PowerShell, the following starts an isolated local instance without changing
the Compose file. It is useful when other learning projects already use the
default ports:

```powershell
$keyBytes = New-Object byte[] 32
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
$rng.GetBytes($keyBytes)
$rng.Dispose()
$env:JWT_SIGNING_KEY = [Convert]::ToBase64String($keyBytes)
$env:API_PORT='15000'
$env:POSTGRES_PORT='15432'
$env:REDIS_PORT='16379'
$env:RABBITMQ_PORT='15673'
$env:RABBITMQ_MANAGEMENT_PORT='15674'
docker compose up --build -d
```

Verify the local instance at:

- API health: `http://localhost:15000/health/live`
- Swagger: `http://localhost:15000/swagger`
- RabbitMQ management: `http://localhost:15674`

For a recorded, reproducible local validation, see
[`docs/local-run-evidence.md`](docs/local-run-evidence.md).

Run only the API from source:

```bash
dotnet run --project src/Banking.Api/Banking.Api.csproj
```

Run only the Worker from source:

```bash
dotnet run --project src/Banking.Worker/Banking.Worker.csproj
```

The RabbitMQ management UI is exposed by Docker Compose.

Development seeds are applied when `Banking.Api` runs in `Development`:

- `customer@test.com` / `Password123!`
- `admin@test.com` / `Password123!`

## How to Run Tests

For the reproducible Release baseline, install the .NET 10 SDK and Python 3,
start Docker, and run from the repository root (macOS or Linux):

```bash
bash scripts/verify-release.sh my-run-id
```

The optional run ID defaults to a UTC timestamp. Use 1–100 letters, digits,
underscores or hyphens; each run requires a new ID. Evidence is retained in the
Git-ignored `TestResults/release-<run-id>/`: per-stage console logs, per-suite
TRX and VSTest diagnostic logs, `environment.txt`, `stages.txt`, and
`summary.json`. The JSON records `passed`, `failed`, or `incomplete` status,
exit codes, evidence errors, and observed totals without fixing the test count.
Failed stages stop the run; missing, empty, invalid, failed, or skipped test
evidence also causes a nonzero exit. An interrupted run may have partial logs;
forced termination (such as SIGKILL) cannot guarantee a final summary.
Integration tests create and dispose isolated PostgreSQL, RabbitMQ, and Redis
Testcontainers; a running Compose stack is unnecessary.

Run the isolated verification-script regression tests without Docker or .NET:

```bash
python3 scripts/test_verify_release.py
```

Individual development commands:

```bash
dotnet restore
dotnet build
dotnet test tests/Banking.UnitTests/Banking.UnitTests.csproj
dotnet test tests/Banking.ArchitectureTests/Banking.ArchitectureTests.csproj
dotnet test tests/Banking.IntegrationTests/Banking.IntegrationTests.csproj
```

Run all tests:

```bash
dotnet test
```

## CI/CD Pipeline

The workflow is configured for Ubuntu 24.04 with .NET 10 and Python 3. It runs:

- restore;
- release build;
- format verification;
- unit tests;
- integration tests;
- architecture tests;
- Docker Compose build.

Verification evidence is uploaded even after failure and retained for 14 days.
The October 29, 2026 results above are local evidence. This revised workflow
has not yet been executed on GitHub; hosted CI success is still unverified.

## Trade-offs

- Event Sourcing is used for financial movements, but the project is still a single deployable system rather than distributed microservices.
- Read models are updated inside application flows before introducing a full asynchronous projection pipeline.
- PIX is simulated to keep scope educational and avoid external regulatory integrations.
- Redis is provisioned in the local and test stacks but is not currently used by application services. PostgreSQL provides idempotency and the financial consistency boundary.
- The Outbox worker is deliberately simple and can evolve into richer retry policies, dead-letter handling, and observability dashboards.

## Future Improvements

- Add MFA.
- Add a real OpenID Connect provider.
- Add Keycloak or Auth0 integration.
- Add Saga or Process Manager support for distributed transfers.
- Add Kafka support.
- Add Kubernetes manifests.
- Add multi-tenant support.
- Add advanced fraud detection.
- Extend the existing double-entry ledger with operational reversals and broader accounting support.
- Add an admin dashboard.
- Add real PIX or Open Banking integration.

## Payment Reliability Investigation Agent

LedgerForge includes a bounded, read-only agentic investigation endpoint (`POST /api/v1/investigations/transfers/{transferId}`) restricted to authenticated `Admin` principals (`AdminOnly` policy) and protected by a dedicated per-principal rate limiter (`InvestigationLimiter`).

- **Server-Fixed Scope & Zero-Argument Tools:** The server fixes `transferId` and executes each tool inside an isolated PostgreSQL `RepeatableRead` + `SET TRANSACTION READ ONLY` snapshot. The model can only invoke four parameterless (`{}`) tools: `inspect_payment`, `inspect_delivery`, `inspect_journal`, and `inspect_idempotency`. Any attempt to pass arguments (`transferId`, `accountId`, SQL, URLs) or invoke unknown tools is rejected before tool execution.
- **Privacy & Redaction:** Raw transfer descriptions, user IDs, account IDs, idempotency keys, request hashes, stored response payloads, and raw outbox/inbox error strings are excluded from model inputs and API responses.
- **Safety & Verification:** The feature is disabled by default (`Investigations:Enabled=false`) and makes zero external API calls during automated tests. Every finding must cite observed evidence IDs (`E1..En`) and include `inspect_payment`; recommended recovery checks are restricted to `["inspect_worker", "inspect_broker", "manual_review", "none"]`. Citation validation checks that referenced evidence IDs were observed during the run; it is not a mathematical proof of every natural-language claim, and all outputs are explicitly marked read-only (`isReadOnly: true`).

### Configuration

Configure server-side via environment variables or `Investigations` configuration section:

```bash
export Investigations__Enabled=true
export Investigations__ApiKey="sk-..."
export Investigations__Model="gpt-5-mini"
export Investigations__Endpoint="https://api.openai.com/v1/responses"
export Investigations__MaxOutputTokens=1200
export Investigations__TimeoutSeconds=20
export Investigations__PermitLimitPerMinute=10
```

### Runnable Request Example

```bash
curl -X POST "http://localhost:8080/api/v1/investigations/transfers/0196ed10-5c11-7e20-8a14-649f710b9402" \
  -H "Authorization: Bearer ${ADMIN_ACCESS_TOKEN}" \
  -H "Content-Type: application/json" \
  -d '{
    "question": "The transfer succeeded but its notification is missing. Investigate and recommend the next checks."
  }'
```

## Customer Money Assistant (Milestone 1 — "Understand My Money" & Milestone 2A — "Categories & Monthly Budgets")

LedgerForge provides a customer-scoped read-only **Money Assistant** (`POST /api/v1/assistant/messages`) and **Spending & Budgets** planning endpoints (`/api/v1/planning/...`) restricted to `CustomerOnly` principals (including active demo sessions) and rate-limited via `MoneyAssistantLimiter`. It never exposes admin investigation tools or raw account numbers/UUIDs.

- **Tools (`MoneyAssistantTools`):**
  - `get_my_accounts`: Reads owned accounts (`acct_1`, `acct_2`, ...) and computes total balance in USD minor units.
  - `get_my_transactions`: Reads paginated statement entries (`page: 1..20`, `pageSize: 1..25`) for owned accounts over a bounded explicit-UTC date window (defaults to 30 days ending at `UtcNow` when both `fromUtc` and `toUtc` are omitted; rejects incomplete half-open ranges, reversed ranges, non-UTC timestamps, or ranges `> 90` days). Clearly separates `pageTotals` (`returned_page_only`) from `periodTotals` (`entire_period` / `truncated_at_500_entries`) and emits `isPartialPageOfPeriod` so a partial page never appears to explain an entire month.
  - `explain_my_transaction`: Explains a specific transaction by canonical `transactionRef` (`OperationId` UUID) only if it belongs to the authenticated customer's owned accounts, including its net impact across owned accounts and customer-assigned spending category.
  - `get_my_spending_summary`: Returns the deterministic monthly spending summary (`YYYY-MM`), category breakdowns, explicit `"Uncategorized"` spending, excluded own-account transfers, monthly category budgets, and remaining budget amounts calculated in USD minor units.
- **Customer Memo & Untrusted Data Handling:**
  - `get_my_transactions` omits free-text transaction descriptions from list entries altogether (exposing only `hasCustomerNote: bool`).
  - `explain_my_transaction` strips control characters and angle brackets (`<`, `>`) and bounds `untrustedCustomerNote` to 64 characters. Length bounding is a token limit only—not PII redaction or prompt-injection prevention. Safety relies on server-fixed customer ownership, strict tool argument validation, read-only database transactions, and evidence ID citation checks.
- **Milestone 2A Planning Endpoints (`/api/v1/planning`):**
  - `GET /api/v1/planning/spending-summary?month=YYYY-MM`: Computes actual spending, uncategorized total, excluded own-account transfers, monthly category budgets, and remaining amounts in USD minor units.
  - `PUT /api/v1/planning/budgets`: Sets or updates a monthly budget (`YYYY-MM`) for a budgetable category (`Housing`, `Groceries`, `Dining`, `Utilities`, `Transport`, `Healthcare`, `Entertainment`, `Shopping`, `Education`, `Other`).
  - `PUT /api/v1/planning/transactions/{operationId}/category`: Assigns a category (or resets to `"Uncategorized"`) on an owned external spending debit. Rejects own-account transfers and deposits (`400 Bad Request`) and never infers categories or merchants from free-text descriptions. Planning metadata is stored in `transaction_category_assignments` and `monthly_category_budgets`, strictly separate from `journal_entries` and `journal_postings`.
- **Testing & Evaluation Separation:**
  - Scripted model tests in `tests/Banking.UnitTests/Assistant/` are labeled `[Trait("Category", "DeterministicOrchestration")]` and verify orchestration, date-window validation, and citation checks without network calls.
  - Live-model quality evaluation (`[Trait("Category", "LiveModelEvaluation")]`) is strictly opt-in (`RUN_LIVE_MONEY_ASSISTANT_EVAL=true` + `OPENAI_API_KEY`) and never executes paid calls during standard test runs.
- **Configuration:**
  ```bash
  export MoneyAssistant__Enabled=true
  export MoneyAssistant__ApiKey="sk-..."
  export MoneyAssistant__Model="gpt-5-mini"
  export MoneyAssistant__Endpoint="https://api.openai.com/v1/responses"
  export MoneyAssistant__MaxOutputTokens=1200
  export MoneyAssistant__TimeoutSeconds=20
  export MoneyAssistant__PermitLimitPerMinute=15
  ```
- **Runnable Request Examples (Milestone 1 + Milestone 2A Demo Script):**
  ```bash
  # 1. Set a 250.00 USD monthly Groceries budget for 2026-11
  curl -X PUT "http://localhost:8080/api/v1/planning/budgets" \
    -H "Authorization: Bearer ${CUSTOMER_ACCESS_TOKEN}" \
    -H "Content-Type: application/json" \
    -d '{ "month": "2026-11", "category": "Groceries", "monthlyBudget": 250.00 }'

  # 2. Assign an external spending transaction to Groceries
  curl -X PUT "http://localhost:8080/api/v1/planning/transactions/${EXTERNAL_TRANSFER_OPERATION_ID}/category" \
    -H "Authorization: Bearer ${CUSTOMER_ACCESS_TOKEN}" \
    -H "Content-Type: application/json" \
    -d '{ "category": "Groceries", "month": "2026-11" }'

  # 3. Inspect deterministic monthly spending & remaining budget summary
  curl -X GET "http://localhost:8080/api/v1/planning/spending-summary?month=2026-11" \
    -H "Authorization: Bearer ${CUSTOMER_ACCESS_TOKEN}"

  # 4. Ask the Customer Money Assistant about balances, transactions, or monthly budgets
  curl -X POST "http://localhost:8080/api/v1/assistant/messages" \
    -H "Authorization: Bearer ${CUSTOMER_ACCESS_TOKEN}" \
    -H "Content-Type: application/json" \
    -d '{
      "message": "How am I doing against my monthly budgets?",
      "history": []
    }'
  ```
- **Implemented vs. Planned Customer Assistant Capabilities:**
  - [x] Milestone 1: Read-only customer Money Assistant (`get_my_accounts`, `get_my_transactions`, `explain_my_transaction`), `pageTotals` vs. `periodTotals` coverage semantics, bounded explicit-UTC date windows (`<= 90` days), minimized untrusted customer notes, and evidence cards UI.
  - [x] Milestone 2A: Customer-editable transaction categories, explicit `"Uncategorized"` bucket (no merchant inference from descriptions), monthly category budgets in USD minor units, own-account transfer exclusion, `get_my_spending_summary` tool, and `Spending & Budgets` dashboard view.
  - [ ] Planned (Future Milestones): Recurring bills & upcoming obligations, savings goals, cash-flow forecasting, purchase simulations, and human-confirmed action preparation.

## JWT configuration (LedgerForge Phase 1)

Compose requires a locally generated `JWT_SIGNING_KEY`; see [JWT configuration](docs/engineering/jwt-configuration.md) for secure local setup and production startup validation. No production signing key is included in source.
