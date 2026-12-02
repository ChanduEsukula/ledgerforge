# LedgerForge — Repository Audit & Azure Deployment Plan

> **Historical Planning Document (Superseded):** Earlier references to `deploy/azure/bicep/`, `eastus2`, and PostgreSQL 16 have been superseded by canonical `infra/azure/` Bicep (`northcentralus`), Neon PostgreSQL 18.7, and [`docs/AZURE_DEPLOYMENT_CHECKPOINT.md`](./AZURE_DEPLOYMENT_CHECKPOINT.md).

**Date:** November 23, 2026  
**Project:** LedgerForge Intelligence (Non-Commercial Graduate Portfolio Project — M.S. CS, Dec 2027)  
**Target Roles:** Software Engineering, Distributed Systems, and Cloud Infrastructure Interviews (Stripe, Microsoft, 2027–2028)  
**Cloud Spending Authorization:** Strict **$0.00** (No paid cloud resources provisioned without explicit user approval)

---

## 1. Executive Summary & Repository Audit Findings

Before modifying any source code, the complete LedgerForge repository structure, configuration, source implementation, database migrations, container builds, CI/CD pipelines, and automated test suites were inspected and executed.

### 1.1 Baseline Test Execution Results (Verified Locally)

| Test / Validation Suite | Command Executed | Actual Result |
| :--- | :--- | :--- |
| **.NET 10 Unit Tests** | `dotnet test tests/Banking.UnitTests/Banking.UnitTests.csproj --no-restore -m:1` | **206 passed, 0 failed, 0 skipped** (355 ms) |
| **.NET 10 Architecture Tests** | `dotnet test tests/Banking.ArchitectureTests/Banking.ArchitectureTests.csproj --no-restore -m:1` | **5 passed, 0 failed, 0 skipped** (87 ms) |
| **.NET 10 Core Integration Demos** | `dotnet test tests/Banking.IntegrationTests/... --filter "CoreWorkflowDemonstrationTests\|PaymentReliabilityDemonstrationTests\|ConcurrentTransfersTests"` | **5 passed, 0 failed, 0 skipped** (13 s, Testcontainers PG + RabbitMQ) |
| **Python ML & FastAPI Suite** | `python3 -m pytest ml/tests -q` | **140 passed, 0 failed, 0 skipped** |
| **Azure Deployment Helper Tests** | `python3 -m unittest deploy/azure/test-deploy-azure-demo.py -v` | **10 passed, 0 failed** (5.6 s) |
| **Azure Bicep Offline & Compiler Validation** | `python3 deploy/azure/validate-offline.py && az bicep build --file deploy/azure/bicep/main.bicep --stdout > /dev/null` | **PASS** (0 errors, 0 warnings) |
| **React 19 / TypeScript Production Build** | `npm --prefix frontend run build` (`tsc --noEmit && vite build`) | **PASS** (0 TypeScript errors, 336 ms) |

### 1.2 Service Inventory & Communication Topology

LedgerForge consists of three application runtimes and two stateful infrastructure dependencies:

1. **`Banking.Api` (C# / .NET 10 / ASP.NET Core Web API, Port 8080):**
   - Primary synchronous REST API and single-origin static file host (`wwwroot`) for the React 19 SPA.
   - Enforces JWT authentication (`Customer` and `Admin` roles), isolated public demo sessions (`DemoSessionFilter`), rate limiting, FluentValidation, and RFC 9457 `ProblemDetails` error contracts.
   - Connects to **PostgreSQL 16** via Entity Framework Core (`BankingDbContext`) and Npgsql (with `PostgresConnectionResilience` connection pooling/TLS normalization).
   - Evaluates simulated card transactions synchronously in-process using `CardSimJsonModelEvaluator` (fail-open design) and proxies interactive ML dashboard requests (`/api/v1/ml/*`) over HTTP to the internal Python FastAPI service (`MlProxyClient`).
   - Supports one-shot database schema migration execution via `dotnet Banking.Api.dll --migrate-only`.

2. **`Banking.Worker` (C# / .NET 10 Background Worker):**
   - Runs `OutboxPublisherWorker` (polls PostgreSQL `outbox_messages` using Dapper `FOR UPDATE SKIP LOCKED` with 60-second lease tokens and exponential backoff) and publishes integration events to **RabbitMQ** via MassTransit.
   - Runs `TransferAuditConsumer` (MassTransit RabbitMQ consumer on queue `ledgerforge-transfer-audit-v1`), which deduplicates incoming messages through `DurableInbox` (`inbox_messages` composite PK `(consumer, message_id)`) and writes immutable `transfer_audit_receipts` after verifying committed double-entry journals.
   - Runs `InboxRetentionWorker` to prune terminal inbox records older than 90 days while retaining permanent `transfer_audit_receipts`.

3. **`ledgerforge-ml` (Python 3.13 / FastAPI Inference Microservice, Port 8001):**
   - Serves pre-trained, SHA-256-verified scikit-learn and PyTorch model artifacts (`ml/artifacts/models/*.joblib`) for supervised fraud probability prediction (Platt-calibrated HistGradientBoosting, Random Forest, Logistic Regression), SHAP feature attribution, and unsupervised anomaly detection (PyTorch 569-parameter Tabular Autoencoder vs. Isolation Forest).
   - Hardened with `X-API-Key` authentication (`hmac.compare_digest`, fail-closed in production), per-IP sliding-window rate limiting, and `/health/live` + `/health/ready` probes.
   - **Optional for Core Ledger Operation:** Because `Banking.Api` includes the deterministic in-process `CardSimJsonModelEvaluator` and static evaluation artifacts fallback, the core banking ledger and simulated card risk flows operate with zero dependency on the Python container.

4. **PostgreSQL 16 (`banking_api` database):**
   - Authoritative ACID system of record storing `event_store`, `ledger_accounts`, `journal_entries`, `journal_postings`, `accounts_read_model`, `transfers_read_model`, `transfer_reversals`, `reconciliation_runs`, `statement_entries_read_model`, `idempotency_records`, `outbox_messages`, `inbox_messages`, `transfer_audit_receipts`, `users`, `refresh_tokens`, `demo_sessions`, and `payment_risk_assessments`.
   - Enforces financial invariants at the database layer via `DEFERRABLE INITIALLY DEFERRED` constraint triggers (`journal_entry_balance_guard`, `journal_posting_balance_guard`) and immutability triggers (`ledger_reject_mutation`, `transfer_reversal_structure_guard`).

5. **RabbitMQ 3 (AMQP 0-9-1 / AMQPS 5671):**
   - Asynchronous message broker decoupling committed PostgreSQL financial transactions from downstream audit and notification consumers.

*(Note on Redis: `docker-compose.yml` and `BankingApiFactory.cs` currently start a `redis:7-alpine` container, but inspection of `src/` confirmed zero C# references to Redis. PostgreSQL provides all idempotency and consistency guarantees.)*

---

## 2. Detailed Feature Audit: Complete vs. Partial vs. Missing

| Area | Status | Codebase Evidence | Identified Gaps & Planned Improvements |
| :--- | :--- | :--- | :--- |
| **Double-Entry Accounting & Invariants** | **Complete & Verified** | `JournalEntry.cs`, `UsdMinorUnits.cs`, `LedgerPoster.cs`, `20261018150000_AddDoubleEntryLedger.cs` | Debits and credits balance in integer USD minor units (`long`), enforced in domain and PostgreSQL deferred constraint triggers. |
| **Atomic Posting & Concurrency** | **Complete & Verified** | `AccountLocks.cs` (`SELECT ... FOR UPDATE` in deterministic GUID order), `PostgresEventStore.cs` (`ix_event_store_aggregate_id_aggregate_version`) | Prevents AB-BA deadlocks and negative balances under 10-way concurrent transfer contention. |
| **Transaction Idempotency** | **Complete & Verified** | `IdempotencyLocks.cs` (`pg_advisory_xact_lock`), `RequestHasher.cs` (SHA-256), `TransferService.cs`, `DepositService.cs`, `PixService.cs`, `TransferReversalService.cs` | Atomic commit of idempotency record with ledger postings; returns 409 Conflict on payload hash mismatch. |
| **Reversals & Immutable Audit History** | **Complete & Verified** | `TransferReversalService.cs`, `20261121231435_CompleteCoreLedgerWorkflows.cs` | Admin-only full transfer reversals post opposite compensating journals linked 1:1 with database immutability triggers. |
| **Transactional Outbox & Consumer Deduplication** | **Complete, Needs Dead-Letter Replay** | `OutboxMessageClaimer.cs`, `OutboxMessageCompletion.cs`, `OutboxPublisherWorker.cs`, `DurableInbox.cs`, `TransferAuditConsumer.cs` | **Gap 1:** Exhausted (`Failed`) outbox messages have no operator replay/requeue mechanism once a broker or poison-message issue is resolved. |
| **Reconciliation & Discrepancy Detection** | **Complete & Verified** | `LedgerQueryService.cs`, `OperationReconciliation.cs`, `ReconciliationHistoryService.cs` | Verifies 4-way parity (Trial Balance, Clearing vs. Customer Liabilities, Event Store vs. Read Model vs. Ledger Postings, Operation vs. Statement entries) and persists immutable `reconciliation_runs`. |
| **Observability (OpenTelemetry & Metrics)** | **Partial — Traces Only, Missing Metrics & Cloud Exporter** | `OperationContext.cs`, `Banking.Api/Program.cs`, `Banking.Worker/Program.cs` | **Gap 2:** OpenTelemetry currently configures Tracing with Console exporter only. Custom `System.Diagnostics.Metrics` (`Meter` for transfer latency, failed attempts, outbox lag, message retries, reconciliation discrepancies) and configurable OTLP / Azure Monitor exporters are missing. |
| **API Security & Authentication** | **Complete, Can Strengthen Headers** | `JwtOptionsValidator.cs`, `DemoSessionFilter.cs`, `Program.cs` (Rate Limiting, ForwardedHeaders) | **Gap 3:** Evaluate Microsoft Entra ID vs. Built-in JWT + Demo Session architecture (documented below); add defensive HTTP security headers (`X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`) and explicit CORS policy configuration for optional SWA split-origin deployments. |
| **Azure Infrastructure as Code (Bicep)** | **Implemented in `deploy/azure/bicep/`, Needs `infra/azure/` Standardization** | `deploy/azure/bicep/{main,platform,migration,applications}.bicep` | **Gap 4:** Create `infra/azure/` with clean, modular Bicep templates (`main.bicep`, `platform.bicep`, `migration.bicep`, `applications.bicep`, `main.bicepparam.example`), optional Application Insights / OTLP wiring, and full validation. |
| **CI/CD Pipelines (GitHub Actions)** | **Partial — Missing Frontend & Azure OIDC Deploy Workflow** | `.github/workflows/ci.yml` | **Gap 5:** `ci.yml` tests .NET, Docker single-origin smoke, and Python ML, but omits Frontend TypeScript/build check and Bicep validation. Missing dedicated `.github/workflows/azure-deploy.yml` using GitHub Actions OIDC (`azure/login@v2`) with manual approval gate (`workflow_dispatch` + `environment: azure-production`). |
| **Azure & Interview Documentation** | **Partial — Spread Across Older Files** | `docs/engineering/*`, `docs/audits/*` | **Gap 6:** Create standardized documentation at `docs/AZURE_DEPLOYMENT_PLAN.md`, `docs/AZURE_ARCHITECTURE.md`, `docs/AZURE_DEPLOYMENT_GUIDE.md`, `docs/AZURE_COST_ESTIMATE.md`, `docs/SECURITY_MODEL.md`, `docs/FAILURE_RECOVERY.md`, `docs/PERFORMANCE_RESULTS.md`, and `docs/INTERVIEW_GUIDE.md`. |

---

## 3. Architectural Evaluations & Engineering Decisions

### 3.1 Messaging Trade-Off Analysis: RabbitMQ vs. Azure Service Bus vs. PostgreSQL-Only Polling

| Criteria | Option 1: Retain RabbitMQ (MassTransit AMQP / AMQPS) | Option 2: Migrate to Azure Service Bus | Option 3: Internal ACA RabbitMQ Container (Demo Mode) |
| :--- | :--- | :--- | :--- |
| **Monthly Azure Cost** | **$0.00** (External free tier e.g., CloudAMQP Lemur) or paid plan if exceeded | **~$0.05/M ops** (Basic, lacks topics/pub-sub) or **~$10.00/mo base** (Standard tier required for MassTransit pub/sub topics) | **$0.00 idle** when deactivated; shares ACA Consumption free grant (180,000 vCPU-s / 360,000 GiB-s per month) |
| **Migration Effort** | **Zero** — preserves existing MassTransit RabbitMQ topology and 40+ Testcontainers integration tests | **Medium** — requires `MassTransit.Azure.ServiceBus.Core`, dual transport config, and separate local vs. cloud test harnesses | **Zero** — uses standard `rabbitmq:3-alpine` image over internal ACA TCP ingress (port 5672) or external AMQPS (5671) |
| **Reliability & Semantics** | At-least-once broker delivery + PostgreSQL `DurableInbox` idempotent consumer | At-least-once broker delivery + native DLQ; still requires `DurableInbox` for DB-atomic side effects | Ephemeral broker storage if container restarts, **but** PostgreSQL `outbox_messages` + `inbox_messages` provide durable recovery across restarts |
| **Educational & Interview Value** | **High** — demonstrates vendor-neutral AMQP topology, outbox lease fencing, andTestcontainers parity | **Medium** — shows Azure SDK familiarity, but obscures local-to-cloud transport parity | **High** — enables 100% self-contained Azure Container Apps deployment with zero third-party SaaS signups |

**Recommendation:** **Retain RabbitMQ with MassTransit** and support both **External Managed AMQPS (Port 5671, TLS)** and **Internal ACA Container App Broker (Port 5672, VNet-internal TCP)** via Bicep parameters.
- *Why:* Replacing RabbitMQ with Azure Service Bus Standard adds a fixed ~$10/month base charge just to support MassTransit's topic/exchange publish topology, while breaking 1:1 transport parity with the local Testcontainers suite. Keeping RabbitMQ avoids resume-driven cloud lock-in while allowing the interviewer discussion to focus on **why the PostgreSQL Transactional Outbox and Durable Inbox make the system resilient even if the message broker is transient or unavailable**.

### 3.2 Authentication Evaluation: Custom JWT + Isolated Demo Sessions vs. Microsoft Entra ID

- **Evaluation of Microsoft Entra ID (formerly Azure AD / Entra External ID):**
  - Entra ID is the gold standard for enterprise workforce authentication and internal back-office microservices at Microsoft.
  - However, for a **public portfolio simulator** evaluated by recruiters and interviewers at Stripe and Microsoft, requiring visitors to sign in with a Microsoft organizational account or complete an External ID signup flow introduces severe friction—most reviewers will bounce rather than authenticate.
- **Decision:** **Retain the self-contained JWT Bearer + Ephemeral Demo Session (`POST /api/v1/demo/sessions`) architecture** for runtime execution, and document the exact Microsoft Entra ID integration boundary (`Microsoft.Identity.Web` / OIDC federation for `AdminOnly` back-office operations) in `docs/SECURITY_MODEL.md`.
  - Visitors get a one-click, zero-PII, isolated 15-minute `Customer` JWT session with pre-seeded checking/savings accounts and strict per-session/per-IP write quotas.
  - Privileged operations (`AdminOnly` policy: transfer reversals, reconciliation runs, outbox replay, transfer investigations) are strictly blocked for demo tokens (`403 Forbidden`).

### 3.3 Frontend Hosting Evaluation: Single-Origin ACA vs. Azure Static Web Apps

- **Current Implementation:** `src/Banking.Api/Dockerfile` builds the React 19 SPA (`npm ci && npm run build`) in Stage 1 and copies `/frontend/dist` into `/app/wwwroot` inside the `.NET 10` API image.
- **Comparison:**
  - **Single-Origin (`Banking.Api` serves `/wwwroot` + `/api/v1/*`):** Zero CORS preflight overhead, atomic single-container revision rollout, and zero API URL mismatch.
  - **Azure Static Web Apps (`Microsoft.Web/staticSites`, Free SKU, $0/mo):** Global CDN edge caching for static assets (`vendor-three`, `vendor-echarts`), independent frontend deploy capability, and demonstrates Azure SWA in Bicep.
- **Decision:** Support **both** seamlessly!
  - `Banking.Api` continues to bundle `/wwwroot` for single-origin reliability and zero-config local/container execution.
  - Bicep (`infra/azure/applications.bicep`) includes the optional `Microsoft.Web/staticSites@2024-04-01` (Free tier) resource (`deployStaticWebApp` parameter) and `Banking.Api` supports an explicit, config-driven `Cors:AllowedOrigins` allow-list (never wildcard `*` with credentials) when SWA is enabled.

### 3.4 Python ML Service (`ledgerforge-ml`) Optionality Assessment

- **Assessment:** Is the Python FastAPI ML service required for initial Azure deployment?
  - **No.** All core financial operations (`Accounts`, `Deposits`, `Transfers`, `PIX`, `Statements`, `Ledger`, `Reconciliation`, `Reversals`) and simulated card payment risk scoring (`CardSimJsonModelEvaluator` in C#) run natively inside `Banking.Api`.
  - When `ledgerforge-ml` is deployed as an internal scale-to-zero Container App (`minReplicas: 0, maxReplicas: 1`, `external: false`), `Banking.Api` proxies `/api/v1/ml/*` requests to it for live PyTorch Autoencoder and SHAP exploration. When `mlImage` is omitted (`mlImage = ''`), Bicep skips provisioning the ML Container App entirely, and the React frontend gracefully renders pre-computed evaluation artifacts (`evaluationArtifacts.json`).

---

## 4. Implementation Phases & Action Plan

### Phase 1 — Audit & Plan (Current Phase)
- [x] Inspect repository structure, source code, migrations, Dockerfiles, Bicep templates, and GitHub Actions.
- [x] Execute baseline .NET unit, architecture, and integration tests, Python ML pytest suite, Bicep compilation, and frontend build.
- [x] Document findings and architectural decisions in `docs/AZURE_DEPLOYMENT_PLAN.md`.

### Phase 2 — Financial Correctness, Outbox Recovery & Distributed Systems
- **Dead-Letter / Exhausted Outbox Replay (`POST /api/v1/outbox/{messageId}/replay`):**
  - Currently, if RabbitMQ is unreachable across all 5 retry attempts, an outbox message transitions to `Status = "Failed"` (quarantined dead-letter state in PostgreSQL). Once the broker recovers, there is no safe operational mechanism to replay quarantined messages.
  - We will implement an `AdminOnly` replay operation (`IOperationalReadService.ReplayFailedOutboxMessageAsync` and `POST /api/v1/outbox/{messageId}/replay`) that atomically resets a `Failed` outbox message back to `Pending` (`retry_count = 0`, `error = null`, `next_attempt_at = null`, `lease_token = null`) using an optimistic status predicate (`WHERE id = @id AND status = 'Failed'`), while rejecting (`409 Conflict`) any attempt to replay `Pending`, `Processing`, or `Processed` messages.
- **Verification Tests:**
  - Add unit and integration tests verifying outbox dead-letter quarantine after retry exhaustion, safe operator replay to `Pending`, successful subsequent delivery and consumer deduplication via `DurableInbox`, and rejection of invalid state transitions.

### Phase 3 — Security, Observability & Backend Architecture
- **Production-Style Observability (`OperationMetrics` + OpenTelemetry Metrics & Exporters):**
  - Implement `LedgerForge.Operations` OpenTelemetry `Meter` (`OperationMetrics`) tracking:
    - `ledgerforge.financial.operations.total` (Counter by `operation_type`, `outcome`)
    - `ledgerforge.financial.operation.duration.ms` (Histogram by `operation_type`)
    - `ledgerforge.idempotency.replays.total` and `ledgerforge.idempotency.conflicts.total`
    - `ledgerforge.outbox.published.total`, `ledgerforge.outbox.failures.total`, `ledgerforge.outbox.replayed.total`, and `ledgerforge.outbox.delivery.lag.ms`
    - `ledgerforge.inbox.processed.total` (by `outcome`: `Completed`, `Duplicate`, `Failed`)
    - `ledgerforge.reconciliation.runs.total` and `ledgerforge.reconciliation.discrepancies.active`
  - Wire OpenTelemetry `.WithMetrics(...)` in `Banking.Api` and `Banking.Worker`.
  - Make OpenTelemetry exporters configurable via environment variables (`Observability:EnableConsoleExporter`, `OTEL_EXPORTER_OTLP_ENDPOINT`) so noisy console span dumps can be disabled in production/benchmarks while supporting OTLP / Azure Monitor ingestion.
- **Security Hardening:**
  - Add defensive security headers middleware in `Banking.Api` (`X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: strict-origin-when-cross-origin`, `Permissions-Policy`).
  - Add explicit, configuration-bound CORS support (`Cors:AllowedOrigins`) for optional Azure Static Web Apps frontend origin while defaulting to strict single-origin when unconfigured.

### Phase 4 — Containers, Azure Bicep (`infra/azure/`) & Cost Estimates
- Consolidate all Azure Bicep definitions into **`infra/azure/`** as the single canonical Infrastructure-as-Code source:
  - `main.bicep` (targetScope `resourceGroup`, explicit parameters for `databaseMode` defaulting to `external-neon`, optional `mlImage`, `deployStaticWebApp`, `otlpEndpoint`, and `@secure()` secrets).
  - `platform.bicep` (Log Analytics Workspace with `0.1 GB/day` quota cap, ACA Consumption Environment, and future optional VNet + Private DNS + PostgreSQL Flexible Server `Standard_B1ms`).
  - `migration.bicep` (Manual one-shot ACA Job running `--migrate-only` with least-privilege secret references).
  - `applications.bicep` (`ledgerforge-api` scale `0..2`, `ledgerforge-worker` scale `1..1`, optional internal `ledgerforge-ml` scale `0..1`, optional `Microsoft.Web/staticSites` Free tier, and optional `OTEL_EXPORTER_OTLP_ENDPOINT` wiring).
  - `main.bicepparam.example` and `README.md`.
- Note: Private Azure PostgreSQL Flexible Server (`databaseMode = 'azure-postgres'`) remains a separate future option in Bicep until VNet-internal role-bootstrap automation is implemented; the initial deployment path uses external PostgreSQL over TLS (`databaseMode = 'external-neon'`).

### Phase 5 — CI/CD Pipelines (GitHub Actions)
- Enhance `.github/workflows/ci.yml` to include:
  - Frontend TypeScript typecheck, production Vite build, and npm audit / dependency check.
  - Azure Bicep compilation (`az bicep build` on both `infra/azure/main.bicep` and `deploy/azure/bicep/main.bicep`) and deployment script unit tests.
  - .NET package vulnerability check (`dotnet list Banking.sln package --vulnerable --include-transitive`).
- Create `.github/workflows/azure-deploy.yml`:
  - Triggered ONLY via manual `workflow_dispatch` (never auto-deploys PRs or unapproved pushes).
  - Uses **GitHub Actions OIDC (`azure/login@v2`)** with `permissions: id-token: write` (zero long-lived Azure client secrets).
  - Builds and pushes immutable SHA-tagged `linux/amd64` container images (`api`, `worker`, optional `ml`) to GitHub Container Registry (`ghcr.io`), scans images with Trivy, executes the two-phase Bicep migration gate, deploys application revisions, and runs post-deployment HTTP `/health/live`, `/health/ready`, and demo session smoke tests.

### Phase 6 — Validation & Performance Verification
- Validate Bicep templates with `az bicep build`, `validate-offline.py`, and `test-deploy-azure-demo.py`.
- Run the full .NET unit, architecture, and integration test suites, Python ML test suite, and frontend build.

### Phase 7 — Comprehensive Documentation & Interview Guide
- Author the required engineering and interview documentation:
  - `docs/AZURE_ARCHITECTURE.md`
  - `docs/AZURE_DEPLOYMENT_GUIDE.md`
  - `docs/AZURE_COST_ESTIMATE.md`
  - `docs/SECURITY_MODEL.md`
  - `docs/FAILURE_RECOVERY.md`
  - `docs/PERFORMANCE_RESULTS.md`
  - `docs/INTERVIEW_GUIDE.md`
- Update `README.md` with clear links to all new architecture, Azure deployment, cost, performance, failure recovery, and interview guides.

---

## 5. Azure Cost Considerations Summary

> **Important:** Do not assume Azure resources are free. Below is the realistic monthly cost profile in **East US 2** before applying student credits (`$100` Azure for Students credit):

| Deployment Profile | Components | Est. Monthly Cost (24/7 Continuous) | Est. Monthly Cost (On-Demand Demo / Stopped Idle) | Idle Charge Risks |
| :--- | :--- | :--- | :--- | :--- |
| **Profile A: Ultra-Low-Cost Hybrid (Recommended for Student Credit)** | ACA (`api` 0–2, `worker` 1, optional `ml` 0–1) + GHCR ($0) + SWA Free ($0) + External Neon Free PG ($0) + CloudAMQP Free ($0) + Log Analytics (0.1 GB/day cap) | **~$0.00 – $5.00 / mo** (Covered by ACA 180k vCPU-s & 5 GB Log Analytics monthly free grants) | **$0.00 / mo** when worker revision is deactivated between demos | Worker with `minReplicas: 1` consumes ~648,000 vCPU-s/mo if left running 24/7 (~$4.50/mo after free grant). Deactivate revision when idle! |
| **Profile B: Full Azure-Native Private VNet** | Profile A + Azure PostgreSQL Flexible Server (`Standard_B1ms`, 32 GiB storage, Private VNet + Private DNS) | **~$16.00 – $25.00 / mo** (PG compute ~$12.41 + 32 GiB storage $3.68 + Private DNS $0.50 + ACA worker ~$0–$5) | **~$4.20 / mo** (PG compute stopped = $0; 32 GiB disk + Private DNS continue billing) | **Auto-Restart Trap:** Stopped Azure PostgreSQL Flexible Server automatically restarts after **7 days**! Delete resource group when done. |

---

## 6. Final Acceptance Criteria Checklist

- [ ] All .NET unit, architecture, and integration tests pass with zero skipped tests.
- [ ] All Python ML and deployment helper unit tests pass.
- [ ] Double-entry invariants, atomic idempotency, concurrent transfer safety, compensating reversals, and dead-letter outbox replay are implemented and tested.
- [ ] Custom OpenTelemetry metrics, distributed tracing, structured logs, correlation IDs, and defensive security headers are wired and verified.
- [ ] `infra/azure/` Bicep definitions compile cleanly with `az bicep build` and pass offline policy validation.
- [ ] GitHub Actions CI (`ci.yml`) and OIDC Azure Deployment (`azure-deploy.yml`) workflows are valid and documented.
- [ ] All 8 required documentation guides (`AZURE_DEPLOYMENT_PLAN.md`, `AZURE_ARCHITECTURE.md`, `AZURE_DEPLOYMENT_GUIDE.md`, `AZURE_COST_ESTIMATE.md`, `SECURITY_MODEL.md`, `FAILURE_RECOVERY.md`, `PERFORMANCE_RESULTS.md`, `INTERVIEW_GUIDE.md`) are complete and grounded in actual repository code and measured results.
