# LedgerForge Final Readiness Audit & Deployment Plan

**Audit Date:** 2026-11-30  
**Repository:** `/Users/chanduesukula/Developer/GitHub-Projects/ledgerforge`  
**Audited Branch / Commit:** `feat/azure-deployment-readiness` (`a0d62dd`) — **12 commits ahead of `main` (`b845bdf`)**  
**Open Pull Requests:** 1 (`#8` — `feat: LedgerForge financial infrastructure, AI intelligence and Azure deployment readiness`, `MERGEABLE`, CI green on 2026-11-23)  
**Working Tree:** Clean (no uncommitted tracked changes; untracked local runtime/test artifacts are gitignored)

---

## Executive Summary & Overall Readiness Assessment

**Overall Readiness Verdict: 78% — Strong Engineering Core, Blocked from First Cloud Deployment by 5 Concrete P0 Issues**

LedgerForge is already far beyond a typical student CRUD app. The core double-entry ledger, deterministic row-level account locking, PostgreSQL advisory-locked idempotency, transactional outbox with `FOR UPDATE SKIP LOCKED` lease fencing, durable inbox deduplication, embedded C# CardSim HGB+Platt inference, fail-open ML proxy, and Azure Container Apps Bicep templates are genuinely well-engineered and backed by strong unit, architecture, ML, and infra-policy tests.

However, **deploying the repository as-is to Azure + Neon today will fail in CI/CD and silently exhaust both Neon's Free Tier and Azure's free grant within ~16 days** due to five verified P0 blockers:

1. **CI/CD ML Docker build will fail immediately:** `ml/Dockerfile:41` copies `artifacts/`, but `ml/artifacts/` is gitignored (`ml/.gitignore:23,27`) and `.github/workflows/azure-deploy.yml:100-111` never runs `ml/scripts/train_and_export_artifacts.py` before `docker build`. If artifacts are missing at runtime, `registry.py:163` crashes because `cardsim` is not installed in the container.
2. **CI/CD GHCR image push will fail on mixed-case owner:** `.github/workflows/azure-deploy.yml:84,96,109,118,128,139` embeds `ghcr.io/${{ github.repository_owner }}/...` verbatim (`ChanduEsukula`), which Docker Buildx/GHCR rejects (uppercase characters are invalid in OCI repository names; line 150 lowercases it too late).
3. **Neon Free Tier compute exhaustion + ACA idle billing trap:** `infra/azure/applications.bicep:391-394` runs `ledgerforge-worker` 24/7 (`minReplicas: 1`), and `OutboxPublisherWorker.cs:15-16` polls PostgreSQL **every 5 seconds** (plus `InboxRetentionWorker.cs` hourly, and `applications.bicep:300-309` probes `/health/ready` every 5 seconds). Continuous polling prevents Neon from auto-suspending (5-minute idle threshold), burning **~180 CU-hours/month** (exceeding Neon Free's **100 CU-hours/month** cap around Day 16) and burning **~648k vCPU-s/month** on ACA (exceeding ACA's 180k free grant → ~$4.50–$6.50+/mo).
4. **Neon URI connection string crash:** `PostgresConnectionResilience.cs:24` passes `ConnectionStrings:Postgres` straight to `new NpgsqlConnectionStringBuilder(...)`, which throws `ArgumentException` if a user pastes Neon's default `postgresql://user:pass@host/db?sslmode=require` URI format instead of ADO.NET key-value syntax.
5. **Public Demo IP-Quota Collapse & Admin Lockout:** `Banking.Api/Program.cs:52-71` does not trust Azure Container Apps' Envoy proxy by default (`ForwardedHeaders:KnownProxies` is unset in `applications.bicep`), causing all public visitors to share a single `Demo__MaxSessionsPerIpPerHour=10` bucket. Simultaneously, `DemoSessionFilter.cs:61-67` blocks `/api/v1/auth/login` when `Demo:Enabled=true`, locking out Admin investigation workflows in production.

Fixing P0 + P1 requires an estimated **12–18 hours of focused engineering** with **$0.00/month** idle/demo cloud cost.

---

## 1. Comprehensive Repository Audit

### 1.1 Git State, Branches & Unresolved Pull Requests
- **Active branch:** `feat/azure-deployment-readiness` (`a0d62dd`) is **12 commits ahead of `main`** (`b845bdf`).
- **Open PR:** PR `#8` (`feat/azure-deployment-readiness` → `main`), status `OPEN`, `MERGEABLE`, all 3 CI checks (`build-test`, `ml-verify`, `frontend-and-infra-verify`) passed on run `45291440293` (2026-11-23).
- **Stale branches:** 9 older feature branches (`feat/azure-ml-intelligence`, `feat/cinematic-transfer-animation`, `feat/double-entry-ledger`, `feat/durable-inbox-consumer-recovery`, `feat/ledger-reliability`, `feat/operation-tracing`, `feat/paysim-dataset-integration`, `feat/paysim-fraud-ml`, `feat/phase0-baseline-and-cardsim-audit`, `feat/release-verification-baseline`) remain locally and on `origin`.
- **Uncommitted changes:** None in tracked files (`git status --short` is clean).
- **Local untracked/gitignored clutter on disk:** `.env.benchmark` (contains expired Oct 2026 local benchmark JWTs), `TestResults/` (~35 historical run directories), `test-results/`, `test-results.txt` (942 KB stale .NET 8 log), `.local-logs/`, `.local-pids/`.

### 1.2 Feature Implementation Status Summary

| Category | Status | Evidence (File Paths) |
|---|---|---|
| **Core Double-Entry Ledger & Immutability Triggers** | **Fully Implemented** | `src/Banking.Domain/Ledger/`, `src/Banking.Infrastructure/Ledger/LedgerPoster.cs`, `Migrations/20261019185948_AddDoubleEntryLedger.cs:167-177` |
| **Deposits, Transfers, Reversals & Idempotency** | **Fully Implemented** | `DepositsController.cs`, `TransfersController.cs`, `TransferReversalsController.cs`, `IdempotencyLocks.cs:27`, `AccountLocks.cs:25` |
| **Transactional Outbox & Durable Inbox Worker** | **Fully Implemented** | `OutboxMessageClaimer.cs:89`, `DurableInbox.cs:157-169`, `OutboxPublisherWorker.cs`, `TransferAuditConsumer.cs`, `InboxRetentionWorker.cs` |
| **Ephemeral Demo Sessions & Quotas** | **Fully Implemented (with 2 P0/P1 gaps)** | `DemoSessionService.cs`, `DemoSessionFilter.cs` |
| **In-Process CardSim Fraud Risk + Simulated Card Txns** | **Fully Implemented** | `RiskController.cs`, `CardSimJsonModelEvaluator.cs`, `PaymentRiskAssessmentService.cs`, `cardsim_hgb_baseline_sigmoid_v1.json` (committed, 491 KB) |
| **Spending Budgets & Category Planning** | **Fully Implemented** | `PlanningController.cs`, `frontend/src/pages/dashboard/DashboardPage.tsx:601-1031` |
| **Python FastAPI ML Service (Fraud + Anomaly + SHAP)** | **Partially Implemented (CI/Docker broken + model reporting bugs)** | `ml/src/ledgerforge_ml/service/main.py`, `registry.py`, `ml/Dockerfile:41`, `ml/scripts/train_and_export_artifacts.py` |
| **AI Money Assistant & Admin Transfer Investigations** | **Fully Implemented (OpenAI-backed, disabled by default in prod)** | `OpenAiMoneyAssistantModel.cs`, `OpenAiInvestigationModel.cs`, `AssistantController.cs`, `InvestigationsController.cs` |
| **PIX Payments & Account Creation/Activation** | **Backend Only (Disconnected from Frontend)** | `PixController.cs`, `AccountsController.cs:15,72,86` — zero references in `frontend/src/` |
| **Ledger Journal Explorer & Trial Balance / Reconciliation Runs** | **Backend Only (Disconnected from Frontend)** | `LedgerController.cs:15-97`, `ReconciliationRunsController.cs:15-30` — zero calls in `frontend/src/` |
| **Reliability Center & Failure Lab** | **Frontend Conceptual Reference / Simulation Only** | `ReliabilityCenterDashboard.tsx` (zero API calls; contradictory hardcoded `"Pass"` badge), `FailureSimulationLab.tsx` (`setTimeout(1200)`) |
| **Azure Bicep & GitHub Actions Deployment** | **Partially Ready (blocked by P0 CI/worker bugs)** | `infra/azure/*.bicep`, `.github/workflows/azure-deploy.yml`, `deploy/azure/` |

### 1.3 Broken / Disconnected Frontend Components & Bugs
1. **Broken SVG Click Target (`frontend/src/components/ArchitectureDiagram.tsx:287` vs `:135`):** The SVG node for FastAPI ML has `id: "risk-ml"`, while `ARCHITECTURE_NODES` defines `id: "cardsim-ml"`. Clicking "FastAPI ML" silently falls back to `ARCHITECTURE_NODES[2]` ("PostgreSQL Database", `:178`).
2. **Stale Live-Inference State (`frontend/src/components/AnomalyDetectionDashboard.tsx:37-71,114-124`):** Unlike `FraudIntelligenceDashboard.tsx:80`, `AnomalyDetectionDashboard` never clears `liveAnomaly` when sliders change or a subsequent request fails; after one success + one failure, the badge says `"illustrative heuristic"` while rendering the stale previous API score.
3. **Mismatched 3D Probe Selection (`frontend/src/components/FraudIntelligenceDashboard.tsx:339` vs `:222`):** Passes `selectedId={selectedPoint?.id ?? 'LIVE-PROBE'}`, but `probePoint.id` is `'API-PROBE'` or `'ILLUSTRATIVE-PROBE'`, so the default 3D highlight never matches.
4. **Unrendered LaTeX & Contradictory Hardcoded Status (`frontend/src/components/ReliabilityCenterDashboard.tsx:228,244,270-280`):** Renders literal `Verified ($\Sigma D = \Sigma C$)` (no KaTeX installed) and hardcoded `"Last Automated Run: Pass (0 Discrepancies)"` directly contradicting the top KPI `"Trial Balance Reconciliation: Not queried"` (`:70`).
5. **Inconsistent `fetch()` Hardening (`frontend/src/services/bankingApi.ts:686-755`, `ArchitecturePage.tsx:220-238`):** ML and Admin `fetch()` calls omit `credentials: 'omit'`, `cache: 'no-store'`, `X-Correlation-ID`, `AbortSignal.timeout`, and ProblemDetails sanitization (interpolating raw server error text into the UI).

### 1.4 Technical Debt & Redundant Code
- **Unused packages & services:** `MassTransit` + `MassTransit.RabbitMQ` are referenced in `src/Banking.Infrastructure/Banking.Infrastructure.csproj:10-11` with zero usage there. `docker-compose.yml:63-71` spins up an unused `redis:7-alpine` container (zero Redis code exists in `src/`).
- **Tracked stray root files:** `plano.md` (outdated Portuguese .NET 8/Redis plan), `test_structured.py` and `test_tool_loop.py` (ad-hoc `langchain_ollama` scratch scripts).
- **Controller duplication:** `GetUserId()` / `GetRole()` copy-pasted across 9 controllers; older controllers duplicate `try/catch` blocks already handled by global `ApiExceptionHandler` (`Program.cs:49,421`).
- **Dockerfile cache inefficiency:** `src/Banking.Worker/Dockerfile:12` runs `COPY . .` instead of `COPY src/ src/`.
- **Dead frontend exports/props:** `TransactionsPage` (`frontend/src/pages/transactions/TransactionsPage.tsx:141-147`) and `bankingApi.getRiskAssessment()` (`bankingApi.ts:630-636`) are unused; `FraudIntelligenceDashboard` and `AnomalyDetectionDashboard` discard `transactions`/`onInspectTransaction` props.
- **Conflicting docs:** `docs/engineering/azure-final-deployment-manifest.md:102` and `docs/AZURE_DEPLOYMENT_PLAN.md:23,70,158` still reference the old `deploy/azure/bicep/main.bicep` path (moved to `infra/azure/main.bicep`). Cost estimates conflict between `docs/AZURE_COST_ESTIMATE.md:21` (`$4.50–$6.50/mo`) and `azure-final-deployment-manifest.md:50` (`$11–$15/mo`).

---

## 2. Neon PostgreSQL Integration Analysis

### 2.1 Compatibility Matrix

| Area | Current State | Neon Compatibility & Required Changes |
|---|---|---|
| **EF Core & Npgsql** | `EF Core 10.0.13`, `Npgsql.EF.PostgreSQL 10.0.3`, `Dapper 2.1.35` | **Fully compatible** with Neon PostgreSQL 16/17. |
| **Database Migrations** | 18 migrations (`Migrations/20260529...` → `20261121...`), applied via `MigrateAsync()` and `--migrate-only` job (`Banking.Api/Program.cs:350-363`). Raw SQL creates PL/pgSQL immutability triggers only; **zero `CREATE EXTENSION` or superuser DDL**. | **Fully compatible** with Neon `neondb_owner` role. **Must use Neon's DIRECT (unpooled) endpoint** for `POSTGRES_MIGRATION_CONNECTION`. |
| **Connection String Parsing** | `PostgresConnectionResilience.cs:24` calls `new NpgsqlConnectionStringBuilder(connectionString)`. | **BLOCKER (P0):** Throws `ArgumentException` on Neon's `postgresql://` URI format. Add URI-to-`NpgsqlConnectionStringBuilder` conversion (extracting host, port, db, user, password, `sslmode`, `channel_binding`). |
| **Pooled (`-pooler`) vs Direct Endpoints** | Single `ConnectionStrings:Postgres` key at runtime; Bicep separates `migrationConnection` (job) vs `runtimeConnection` (API/Worker). | **Good separation in Bicep.** Use **pooled (`-pooler`)** endpoint for `runtimeConnection` and **direct** endpoint for `migrationConnection`. Add `NoResetOnClose=true` when host contains `-pooler.` to avoid redundant `DISCARD ALL` round-trips. |
| **SSL/TLS** | `PostgresConnectionResilience.cs:33-36` upgrades `Disable/Allow/Prefer` to `SslMode.Require`. | **Compatible.** Prefer `SslMode=VerifyFull` in Neon connection strings (supported by Neon's public CA chain and enforced by `deploy/azure/deploy-azure-demo.sh:139-142`). |
| **Cold-Start & Transient Retries** | `Timeout >= 30s`, `CommandTimeout >= 30s`, `MaxPoolSize = 15`, `ConnectionIdleLifetime = 60s` (`PostgresConnectionResilience.cs:13-67`). **No EF `EnableRetryOnFailure`** (intentionally omitted because explicit `BeginTransactionAsync` conflicts with EF retrying strategies). | **Gap (P1):** Neon cold starts take ~300ms–2s (occasionally up to 5s). `Timeout=30s` covers TCP/TLS handshake, but a stale pooled socket dropped during Neon suspend throws `NpgsqlException`/`IOException` on the first query. Add a lightweight transient-connection retry wrapper (or `NpgsqlDataSource` connection validation / idempotent read retry) for first-query cold wake-ups without breaking explicit transactions. |
| **Transaction Isolation & Concurrency** | `ReadCommitted` for writes + `RepeatableRead` for reads/reconciliation; `SELECT ... FOR UPDATE` (ordered by `AccountId`), `FOR UPDATE SKIP LOCKED`, `LOCK TABLE reconciliation_runs IN EXCLUSIVE MODE`, `SET LOCAL` timeouts. | **100% compatible** with Neon PgBouncer transaction pooling. |
| **Advisory Locks** | `IdempotencyLocks.cs:27` & `DemoSessionService.cs:33` use `pg_advisory_xact_lock` (transaction-scoped). **`PaySimImportService.cs:67,149` uses `pg_try_advisory_lock` / `pg_advisory_unlock` (session-scoped).** | `IdempotencyLocks` & `DemoSessionService` are **PgBouncer-safe**. `PaySimImportService` is **NOT PgBouncer-safe**, but is safely restricted to Dev/Testing (`PaySimImportService.cs:163-169`). Document that PaySim import requires the direct endpoint. |
| **Double-Entry Integrity & Idempotency** | Enforced by domain invariants, `LedgerPoster.cs`, DB triggers, and `pg_advisory_xact_lock` + SHA-256 request hashing. | **100% preserved** on Neon. |
| **Outbox / Inbox Polling & Health Probes** | `OutboxPublisherWorker.cs:15-16` polls DB **every 5 seconds**; `InboxRetentionWorker.cs:11` polls **every 1 hour**; `applications.bicep:300-309` probes `/health/ready` (`CanConnectAsync`) **every 5 seconds**. | **CRITICAL BLOCKER (P0):** Completely prevents Neon's 5-minute auto-suspend! Running `ledgerforge-worker` 24/7 burns **~180 CU-hours/month** (0.25 CU × 720h) vs Neon Free's **100 CU-hours/month** cap — database suspends mid-month! Fix: (1) Point ACA Readiness probe to `/health/live` (keep `/health/ready` for deploy smoke tests only), and (2) Do NOT run a 24/7 5-second polling worker against Neon Free (see §3). |
| **Database Seeding & Storage Limits** | `DevelopmentDataSeeder.cs` only runs in `Development`. Demo sessions self-provision rows permanently; **no cleanup/TTL deletion job exists**. | **Gap (P1):** Neon Free includes **1 GB storage** (verified 2026) and **5 GB egress/month**. At 100 demo sessions/day with no purge, tables grow indefinitely. Add a periodic/on-demand cleanup job (or `ledgerforge-cleanup` ACA Cron Job running weekly) to purge expired demo sessions older than 7 days (respecting ledger immutability triggers, or truncating/resetting demo branch via Neon branching). |
| **Least-Privilege Roles** | `infra/azure/main.bicep:56-62` expects separate `migrationConnection` (DDL) and `runtimeConnection` (DML-only). | **Action needed (P0):** Create a documented SQL bootstrap script for Neon (`CREATE ROLE ledgerforge_runtime LOGIN PASSWORD ...`, `GRANT SELECT, INSERT, UPDATE, DELETE` on tables + `USAGE` on sequences, no `CREATE`/`ALTER`/`DROP`). |

### 2.2 Neon Free Tier Limits (Verified 2026)
- **Price:** `$0.00/month` (no credit card required)
- **Compute:** **100 CU-hours/month** per project (scales up to 2 CU; minimum active size 0.25 CU; auto-suspends after **5 minutes** of inactivity; cold start ~300ms–1s)
- **Storage:** **1 GB** per project
- **Egress:** **5 GB/month**
- **Branches:** 10 branches per project (bonus: great for staging/demo-reset!)
- **Paid overage (Launch plan if ever needed):** Usage-based, no monthly minimum — `$0.106/CU-hour`, `$0.35/GB-month` storage.

---

## 3. Cloud Deployment Architecture & Verified Cost Model

### 3.1 Evaluation of Existing Infrastructure-as-Code (`infra/azure/` & `.github/workflows/azure-deploy.yml`)
**Verdict: Keep and fix the existing Azure Container Apps + Neon + GHCR architecture — do NOT rewrite it.**

The existing Bicep (`infra/azure/main.bicep`, `platform.bicep`, `migration.bicep`, `applications.bicep`) is already well-architected for a low-cost student portfolio:
- Uses **Azure Container Apps (Consumption)** with scale-to-zero (`minReplicas: 0`) for `api` and `ml`.
- Uses **GitHub Container Registry (`ghcr.io`)** instead of ACR Basic (saves **$5/month**).
- Uses **single-origin SPA hosting** (`Banking.Api` serves Vite `dist/` from `./wwwroot`), avoiding CORS complexity and extra deployment pipelines (while keeping optional `$0` Azure Static Web Apps Free if ever wanted).
- Uses **ACA native `@secure()` secrets** instead of Azure Key Vault (saves cost/RBAC overhead).
- Caps **Log Analytics (`PerGB2018`)** at `dailyQuotaGb: 0.1` (~3 GB/month max, safely inside Azure's **5 GB/month free grant**).
- Uses **GitHub OIDC** (`azure/login@v2`) with zero long-lived Azure client secrets and a fail-closed two-phase **Container Apps Job (`ledgerforge-migrate`)** migration gate.

### 3.2 Component-by-Component Hosting Recommendation

| Component | Recommended Hosting | Justification |
|---|---|---|
| **React Frontend** | **Colocated in `ledgerforge-api` (`./wwwroot`) on Azure Container Apps** *(Alternative: Azure Static Web Apps Free `$0`)* | Already built in `src/Banking.Api/Dockerfile:1-6,26`. Single-origin eliminates CORS preflights, keeps relative `/api/v1/*` paths working with zero config, and costs `$0`. |
| **ASP.NET Core Backend** | **Azure Container Apps (`ledgerforge-api`)**, Consumption, `0.5 vCPU / 1 GiB`, `minReplicas: 0`, `maxReplicas: 2` | Scales to 0 when idle (`$0`). Covered by ACA's permanent monthly free grant (**180,000 vCPU-s, 360,000 GiB-s, 2M HTTP reqs/mo**). |
| **PostgreSQL Database** | **Neon PostgreSQL (Free Tier)** in `us-east-1` (low latency to Azure `eastus2`) | `$0/mo`, 100 CU-hours/mo, 1 GB storage, 5-minute auto-suspend. Avoids Azure PostgreSQL Flexible Server's ~$16–$20/mo floor and 7-day auto-restart trap. |
| **Python ML Service** | **Azure Container Apps (`ledgerforge-ml`)**, internal ingress only (`external: false`), `0.5 vCPU / 1–1.5 GiB`, `minReplicas: 0`, `maxReplicas: 1` | Scales to 0 when idle (`$0`). Protected by `X-API-Key`. Bump memory to `1.5 GiB` (or profile SHAP/PyTorch peak RSS) if OOM occurs on cold start. |
| **RabbitMQ & Background Worker** | **Make `ledgerforge-worker` optional/on-demand (default `deployWorker = false` for 24/7 idle demo) + CloudAMQP LavinMQ Free (`$0`) for live interview demos** | **Critical insight:** `Banking.Api` has **zero RabbitMQ dependency**; 100% of core banking, ledger, risk, ML, and demo flows work without `Banking.Worker`. Running `ledgerforge-worker` 24/7 (`minReplicas: 1` + 5s poll) breaks BOTH ACA's free grant and Neon's 100 CU-hr free cap. **Recommendation:** Parameterize `deployWorker` (default `false` for always-available public link, or run as an ACA Manual/Scheduled Job or activate with `CloudAMQP LavinMQ Free` `$0` during live interview demos). *Rejected:* Azure Service Bus Basic (`$0.05/M` ops) does not support MassTransit pub/sub topics; Standard costs `~$10/mo`. Self-hosted RabbitMQ requires always-on compute. |
| **LLM / AI Explanations** | **Keep OpenAI Responses API disabled by default in public demo (`MoneyAssistant__Enabled=false`, `Investigations__Enabled=false`)** | Zero Ollama dependency exists. Risk explanations already degrade gracefully to deterministic evidence synthesis (`PaymentRiskAssessmentService.cs:384-446`). Only enable OpenAI temporarily for live interviews (or after adding a strict global daily token/spend cap). |
| **Monitoring & Logs** | **Azure Log Analytics (`PerGB2018`, `dailyQuotaGb: 0.1`, 30-day retention)** + optional free Grafana Cloud OTLP if distributed traces are desired | Hard-capped at ~3 GB/mo < 5 GB/mo free tier = `$0.00/mo`. Serilog JSON + Worker JSON console logs flow automatically from ACA. |
| **Container Registry** | **GitHub Container Registry (`ghcr.io`)**, public images | `$0.00/mo` (saves `$5.00/mo` vs ACR Basic). |

### 3.3 Proposed Final Cloud Architecture

```mermaid
flowchart TD
    User["Recruiter / Interviewer Browser"] -->|"HTTPS (TLS 1.3)"| API

    subgraph Azure ["Azure Resource Group (eastus2) — Consumption Profile"]
        API["ACA: ledgerforge-api\n.NET 10 + React SPA (wwwroot)\n0.5 vCPU / 1 GiB | Scale 0..2\nProbes: /health/live only"]
        ML["ACA: ledgerforge-ml (Internal Only)\nPython 3.13 FastAPI + Frozen Artifacts\n0.5 vCPU / 1.5 GiB | Scale 0..1\nAuth: X-API-Key"]
        MIGRATE["ACA Job: ledgerforge-migrate\nManual One-Shot (--migrate-only)\n0.5 vCPU / 1 GiB"]
        WORKER["Optional ACA: ledgerforge-worker\n(Activated for Live Demos Only)\n0.25 vCPU / 0.5 GiB | Scale 0 or 1"]
        LA["Log Analytics Workspace\nPerGB2018 | 0.1 GB/day Cap ($0)"]
    end

    subgraph External ["$0 Free-Tier External Services"]
        NEON_POOL["Neon PostgreSQL (Pooled -pooler)\nFree Tier: 100 CU-h/mo, 1 GB\nAuto-Suspend 5 min"]
        NEON_DIRECT["Neon PostgreSQL (Direct)\nMigrations Only"]
        RMQ["CloudAMQP LavinMQ Free ($0)\nAMQPS 5671 (When Worker Active)"]
        GHCR["GitHub Container Registry\nDigest-Pinned Images ($0)"]
    end

    API -->|"Internal HTTPS + X-API-Key"| ML
    API -->|"Npgsql TLS (DML Role)"| NEON_POOL
    MIGRATE -->|"EF Core MigrateAsync (DDL Role)"| NEON_DIRECT
    WORKER -.->|"Outbox/Inbox (Demo Mode)"| NEON_POOL
    WORKER -.->|"MassTransit AMQPS"| RMQ
    GHCR -->|"Pull @sha256"| Azure
    API --> LA
    ML --> LA
```

### 3.4 Verified Monthly Cost Estimates (2026 Retail Pricing)

*Verified rates: ACA Consumption free grant = 180k vCPU-s, 360k GiB-s, 2M reqs/mo; overage ~$0.000024/vCPU-s active, ~$0.000003/vCPU-s idle, ~$0.000003/GiB-s. Log Analytics = 5 GB/mo free, then $2.30/GB. Neon Free = 100 CU-h/mo, 1 GB storage, $0. GHCR public = $0. CloudAMQP LavinMQ Free = $0.*

| Scenario | Traffic / Usage Profile | ACA (`api` + `ml`) | ACA (`worker`) | Neon PostgreSQL | Logs + GHCR + RMQ | **Estimated Total** |
|---|---|---|---|---|---|---|
| **1. Idle** (Link live on resume, no active visits) | 0 requests; `api`/`ml` at 0 replicas; `worker` off; Neon auto-suspended | `$0.00` | `$0.00` | `$0.00` (0 CU-h) | `$0.00` | **`$0.00 / mo`** |
| **2. Demonstration** (Recruiters + 5–10 live interviews/mo) | ~30 hrs/mo active `api`+`ml` (~54k vCPU-s < 180k free); `worker` enabled ~10 hrs/mo during live interviews; Neon ~25 CU-h/mo (< 100 free) | `$0.00` (within free grant) | `$0.00` (within free grant) | `$0.00` (within 100 CU-h free) | `$0.00` | **`$0.00 / mo`** |
| **3. Moderate Portfolio Traffic** (Viral LinkedIn/HN post, or worker left on 24/7) | ~150 hrs/mo active `api`+`ml` (270k vCPU-s); or `worker` 24/7 (648k vCPU-s) + Neon Launch (~180 CU-h @ $0.106/CU-h) | `$0.00 – $2.50` | `$0.00` *(or `~$5–$12` if 24/7)* | `$0.00 – $19.00` *(if >100 CU-h on Launch)* | `$0.00` (cap < 3 GB) | **`$2.50 / mo`** *(worker off)* / **`~$25–$33 / mo`** *(if 24/7 worker left on!)* |

> **FinOps Takeaway:** Keeping `ledgerforge-worker` off between live demos (and fixing `/health/ready` probing) is the single biggest cost lever — it keeps Idle and Demonstration usage at strictly **`$0.00/month`** and protects Neon's 100 CU-hour free allowance. Always set Azure Cost Management budget alerts at **$5** and **$10**.

---

## 4. End-to-End Functionality Verification Matrix

| # | Feature | Verdict | Frontend Entrypoint | Backend Endpoint / Service | Notes & Gaps |
|---|---|---|---|---|---|
| 1 | **Dashboard** | **Real backend-integrated** | `DashboardPage.tsx:39-116,404-1031` | `POST /api/v1/demo/sessions`, `GET /api/v1/accounts`, `GET /api/v1/accounts/{id}/statement`, `GET /api/v1/risk/assessments`, `/api/v1/planning/*` | Fully wired end-to-end. |
| 2 | **Account management** | **Partially integrated** | `DashboardPage.tsx:404-439,1270-1299` | `GET /api/v1/accounts` | Read-only for the 2 demo accounts. `POST /api/v1/accounts` & `PATCH .../activate\|deactivate` are not exposed in UI. |
| 3 | **Financial transactions** | **Partially integrated** | `PaymentsPage.tsx`, `TransactionsPage.tsx` | `POST /api/v1/deposits`, `GET /api/v1/accounts/{id}/statement` | Deposits & statements are real. **PIX** (`PixController.cs`) has zero frontend integration. |
| 4 | **Double-entry accounting** | **Backend real / UI disconnected** | `PaymentRiskWorkspace.tsx:253-255` (static label only) | `LedgerController.cs` (`/api/v1/ledger/accounts/{id}/entries`, `/journal-entries/{id}`) | Backend writes real balanced journals on every tx, but **customer UI never calls `/api/v1/ledger/*`**. Only Admin Investigation panel surfaces raw journal JSON. |
| 5 | **Money transfers** | **Real backend-integrated** | `PaymentsPage.tsx:34-69`, `PaymentRiskWorkspace.tsx:547-602` | `POST /api/v1/transfers`, `GET /api/v1/transfers/{id}`, `POST /api/v1/risk/simulated-card-transactions` | Real double-entry transfers with client+server `Idempotency-Key` retry protection. Reversals (`TransferReversalsController.cs`) are backend-only. |
| 6 | **Fraud Intelligence** | **Real + labeled fallback** | `FraudIntelligencePage.tsx`, `FraudIntelligenceDashboard.tsx` | `GET /api/v1/risk/assessments`, `POST /api/v1/ml/fraud/predict`, `GET /api/v1/ml/evaluation-artifacts` | Real when ML service is up; clearly labeled heuristic fallback when offline. Has 10 hardcoded `CARDSIM_REFERENCE_POINTS` (labeled illustrative) and 3D `LIVE-PROBE` highlight bug. |
| 7 | **Anomaly Detection** | **Real + labeled fallback (buggy)** | `AnomalyDetectionPage.tsx`, `AnomalyDetectionDashboard.tsx` | `POST /api/v1/ml/anomaly/predict`, `GET /api/v1/ml/evaluation-artifacts` | Real when ML service is up; clearly labeled fallback + conceptual SVG density curve. **Bug:** stale `liveAnomaly` state not cleared on slider change/error. |
| 8 | **Model Performance** | **Real + silent fallback** | `ModelPerformancePage.tsx`, `ModelPerformanceDashboard.tsx` | `GET /api/v1/ml/evaluation-artifacts` (fallback: `src/data/evaluationArtifacts.json`) | Works, but does **not** label whether data came from live ML service or bundled JSON fallback. |
| 9 | **Reliability Center** | **Simulated / static reference (misleading sub-tab)** | `ReliabilityCenterPage.tsx`, `ReliabilityCenterDashboard.tsx` | **None** (zero API calls; does not call `/api/v1/outbox` or `/api/v1/ledger/reconciliation`) | Top header says *"Architecture reference, not a live monitoring feed"*, **but** Reconciliation sub-tab hardcodes `"Verified ($\Sigma D = \Sigma C$)"` (raw LaTeX) and `"Pass (0 Discrepancies)"`. |
| 10 | **Failure Lab** | **Intentionally simulated (clearly labeled)** | `FailureLabPage.tsx`, `FailureSimulationLab.tsx` | **None** (`setTimeout(1200)` across 4 scenarios) | Clearly labeled as *"Conceptual walkthroughs, not live fault injection"*. Acceptable as-is. |
| 11 | **Reconciliation** | **Split: Payment real / Ledger disconnected** | `PaymentRiskWorkspace.tsx:604-651` vs `ReliabilityCenterDashboard.tsx:214-285` | `GET /api/v1/risk/simulated-card-transactions/reconcile` (real) vs `LedgerController.cs:96-97`, `ReconciliationRunsController.cs` (unused) | Payment idempotency reconciliation works end-to-end. Trial balance / ledger reconciliation runs are never called by frontend. |
| 12 | **Architecture visualization** | **Conceptual diagram + real Admin tool** | `ArchitecturePage.tsx`, `ArchitectureDiagram.tsx` | Diagram static (clearly labeled); `AdminInvestigationPanel` calls `GET/POST /api/v1/investigations/transfers/{id}` | **Bug:** Clicking "FastAPI ML" SVG node (`id: "risk-ml"`) fails to match `"cardsim-ml"` and opens PostgreSQL details instead. |
| 13 | **AI-powered explanations** | **Real backend-integrated** | `DashboardPage.tsx:1033-1268`, `PaymentRiskWorkspace.tsx:158-177` | `POST /api/v1/assistant/messages`, `POST /api/v1/risk/assessments/{opId}/explain` | Risk explanations degrade cleanly to deterministic evidence synthesis when OpenAI is disabled. Money Assistant returns `503` when disabled (expected). |

---

## 5. Machine Learning Readiness Assessment

### 5.1 Architecture & Training vs. Inference
- **Two ML inference paths exist:**
  1. **Embedded C# CPU Evaluator (`CardSimJsonModelEvaluator.cs` + `cardsim_hgb_baseline_sigmoid_v1.json`):** Committed to git (491 KB), bit-exact parity verified against sklearn `.joblib` (`test_cardsim_artifact_inference.py`), zero external dependency, zero training at startup. **Production-ready.**
  2. **Python FastAPI Service (`ml/src/ledgerforge_ml/service/main.py`):** Loads 7 serialized `.joblib` models (HGB, RF, LR, Rule Baseline, PyTorch Autoencoder, Isolation Forest, Statistical MAD) + `evaluation_artifacts.json` + `manifest.json` from `/app/artifacts/` during FastAPI `lifespan`. **Does NOT train during normal startup when artifacts exist.**

### 5.2 Critical ML Deployment & Integrity Findings
1. **P0 — Missing Artifacts Break Docker Build & Crash Startup Fallback:**
   - `ml/.gitignore:23,27` ignores `artifacts/` and `*.joblib` (`git ls-files ml/artifacts/` is empty).
   - `ml/Dockerfile:41` runs `COPY artifacts/ /app/artifacts/`, so `.github/workflows/azure-deploy.yml:100-111` fails immediately on clean checkout.
   - If artifacts are absent or incompatible at runtime, `registry.py:82,163` falls back to `_initialize_from_synthesis()` with `allow_synthetic_fallback=False`, which imports `cardsim` (not installed in `ml/Dockerfile`) and **crashes startup with `RuntimeError`**.
   - **Fix:** Run `ml/scripts/train_and_export_artifacts.py` inside a dedicated CI step (or multi-stage Dockerfile builder stage) with deterministic `seed=42` before building the runtime image, AND make `registry.py` fail closed cleanly with a clear error instead of attempting online uncalibrated training in production.
2. **P1 — Unpinned `torch` in `ml/Dockerfile:25`:** `pip install ... torch` (and `pydantic>=2.8.0` on `:32`) can drift across builds and break `autoencoder.joblib` deserialization. Pin exact versions matching the training environment.
3. **P1 — Model Reporting & Explainability Bugs:**
   - **Fabricated HGB Feature Importance (`train_and_export_artifacts.py:175-193`):** `HistGradientBoostingClassifier` lacks `.feature_importances_`, so it silently writes hardcoded `rule_baseline` weights (`remote: 0.35, amount: 0.28, ...`) into `evaluation_artifacts.json:64-85`. Replace with permutation importance or mean absolute SHAP values on the validation fold.
   - **Wrong SHAP Explainer for Non-HGB Models (`registry.py:118-122, 326-328`):** Only `hist_gradient_boosting` gets a SHAP explainer; requesting `random_forest`, `logistic_regression`, or `rule_baseline` silently explains using `hist_gradient_boosting`!
   - **Hardcoded Threshold (`registry.py:353`):** Always returns `threshold=0.50` even though `evaluation_artifacts.json` stores tuned thresholds (`0.24` HGB/RF, `0.09` LR, `0.51` rule baseline).
   - **Silently Ignored Input (`schemas.py:18`, `registry.py:42,311`):** `payer_prior_tx_count_24h` is accepted by the API schema and then discarded before inference.
   - **High-Variance Evaluation (`evaluation_artifacts.json:24-25`):** `n_payers=300, n_days=30` yields only **8 fraud positives** in the 1,330-row test split. Increase dataset size (e.g., `n_payers=1000, n_days=60`) for statistically meaningful PR-AUC/recall metrics.
4. **Data Leakage & Reproducibility (Strengths):** Both PaySim (`features.py:98-120`, `splits.py:103-120`) and CardSim (`cardsim/splits.py:71-120`, `cardsim/features.py:48-120`) enforce strict chronological splits, causal feature computation (`t' < t`), SHA-256 artifact manifests, and pinned upstream CardSim commit.

---

## 6. Security & Reliability Audit

### 6.1 Verified Strengths
- **Cryptography & Auth:** PBKDF2-HMAC-SHA256 (100k iterations, constant-time compare), SHA-256 hashed single-use refresh tokens with atomic rotation, strict Base64 ≥32-byte `Jwt:SigningKey` validation on startup (`JwtOptionsValidator.cs`).
- **Frontend Token Hygiene:** Strictly in-memory JWT storage; zero `localStorage`/`sessionStorage`/`cookie` writes; zero `dangerouslySetInnerHTML`/`eval`.
- **AI Prompt Injection & Data Scope:** Untrusted XML delimiters, `SET TRANSACTION READ ONLY` + `RepeatableRead`, strict JSON schemas, `store: false` sent to OpenAI, server-enforced JWT customer scope.
- **Dependencies:** **0 vulnerable NuGet packages** (all 8 projects, transitive included) and **0 npm vulnerabilities** (verified 2026-11-30).
- **HTTP Security Headers:** `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy`, `Permissions-Policy`.

### 6.2 Security & Reliability Gaps

| Severity | Finding | Evidence | Required Fix |
|---|---|---|---|
| **P0** | **`ForwardedHeaders` misconfigured behind ACA Envoy** — all public users share 1 IP rate-limit & demo-session quota (`10/hr`). | `src/Banking.Api/Program.cs:52-71`, `infra/azure/applications.bicep` (no `ForwardedHeaders` env vars) | Clear `KnownNetworks`/`KnownProxies` (with `ForwardLimit = 1`) when running behind ACA's managed Envoy ingress, or configure ACA subnet CIDR. |
| **P0** | **Admin login locked out when `Demo:Enabled=true`** — `DemoSessionFilter` blocks `POST /api/v1/auth/login` with `401`. | `src/Banking.Api/Demo/DemoSessionFilter.cs:61-67` | Allow `AuthController.Login` / `Refresh` (for pre-seeded Admin/operator accounts only, keeping `Register` blocked) or document explicit admin bypass policy. |
| **P1** | **Swagger UI exposed unconditionally in Production.** | `src/Banking.Api/Program.cs:411-418` | Gate behind `app.Environment.IsDevelopment()` or explicit `Swagger:Enabled` flag (`false` in prod). |
| **P1** | **No dedicated brute-force rate limiter on `AuthController`** (`login`/`register`/`refresh` share 1,000/min global cap). | `src/Banking.Api/Program.cs:248-342`, `AuthController.cs` | Add strict `AuthLimiter` (e.g., 10 req/min per IP). |
| **P1** | **Unmetered demo DB writes & missing demo data retention** — `Planning` `PUT` endpoints bypass the 20-write demo cap; demo rows accumulate forever against Neon's 1 GB limit. | `DemoSessionFilter.cs:83-97`, `DemoSessionService.cs` | Count `Planning` mutations toward demo write budget (or tighter rate limit) and add a scheduled cleanup strategy for expired demo sessions. |
| **P1** | **Trivy scans run AFTER pushing images to GHCR** in `azure-deploy.yml:83-144`. | `.github/workflows/azure-deploy.yml:83,95,108,115-144` | Load/scan locally (`load: true`) or scan before tagging/pushing release images. |
| **P2** | **ML service `_client_ip()` trusts `X-Forwarded-For` blindly** (`ml/src/ledgerforge_ml/service/main.py:94-98`). | `ml/src/ledgerforge_ml/service/main.py:94-98` | Mitigated in Azure by `external: false` internal ingress, but harden by only trusting `X-Forwarded-For` from trusted proxy hops. |
| **P2** | **OpenAI cost abuse risk if ever enabled in public demo** — rate limit is per `sub`, bypassable by minting new demo sessions. | `Banking.Api/Program.cs:303-306` | Keep `MoneyAssistant__Enabled=false` in public demo; if enabled later, add a global daily request/token cap in PostgreSQL. |

---

## 7. Testing & Verification Results (Actual Executions — 2026-11-30)

All non-Docker suites were executed locally on this machine (`.NET 10.0.402`, `Node v25.9.0`, `Python 3.13.7`). Docker Desktop is not running locally (`docker.sock` unavailable), so Docker-dependent suites are reported honestly as **NOT RUN LOCALLY** alongside the most recent GitHub Actions CI run (`45291440293`, 2026-11-23).

| Suite | Command Executed | Local Result (2026-11-30) | Latest CI (`45291440293`) |
|---|---|---|---|
| **.NET Unit Tests** | `dotnet test tests/Banking.UnitTests/Banking.UnitTests.csproj` | **PASS — 217/217 passed** (416 ms) | PASS |
| **.NET Architecture Tests** | `dotnet test tests/Banking.ArchitectureTests/Banking.ArchitectureTests.csproj` | **PASS — 5/5 passed** (113 ms) | PASS |
| **.NET Integration Tests (Non-Docker)** | `dotnet test tests/Banking.IntegrationTests/... --filter "MlProxyClientTests\|JwtStartupTests"` | **PASS — 20/20 passed** (1 s) | PASS |
| **.NET Integration Tests (Docker / Testcontainers)** | Requires Docker daemon (`postgres:16`, `redis:7`, `rabbitmq:3`) | **BLOCKED LOCALLY** (Docker daemon not running) | **PASS** (`build-test` job) |
| **Python ML Tests** | `ml/.venv/bin/pytest ml/tests -q` | **PASS — 140/140 passed** (84 test funcs across 14 files) | **PASS** (`ml-verify` job) |
| **Frontend Typecheck & Production Build** | `cd frontend && npm run build` (`tsc --noEmit && vite build`) | **PASS** (1,629 modules built in 356 ms; chunk >500 kB warnings for `vendor-echarts` 533 kB and `vendor-three` 963 kB) | **PASS** (`frontend-and-infra-verify`) |
| **Frontend Playwright E2E Tests** | Requires Docker (`BackendHost` uses `BankingApiFactory` Testcontainers) | **BLOCKED LOCALLY** (Docker daemon not running); note: Playwright does **not** start Python ML service (only tests offline fallback) | Not run in `ci.yml` |
| **Azure Offline Bicep Policy & Script Tests** | `validate-offline.py`, `test-migration-gate.py`, `test-deploy-azure-demo.py` | **PASS — 18/18 unit tests + Bicep policy checks passed** (standalone Bicep CLI not installed locally) | **PASS** (`az bicep build` passed in CI) |
| **Repo Script Tests** | `python3 -m unittest discover -s scripts -p "test_*.py"` | **PASS — 17/17 passed** (6.8 s) | PASS |
| **Dependency Vulnerability Scans** | `dotnet list ... --vulnerable --include-transitive` & `npm audit` | **PASS — 0 NuGet vulnerabilities, 0 npm vulnerabilities** | PASS |
| **Cloud Deployment Smoke Tests** | `azure-deploy.yml` post-deploy HTTPS check | **NOT RUN** (no cloud resources provisioned yet) | Not run |

---

## 8. Final Completion Roadmap (Prioritized)

### P0 — Deployment Blockers (Must Fix Before First Cloud Deploy)

| ID | Task | Existing Status | Evidence | Required Changes | Dependencies | Acceptance Criteria | Est. Effort | Infra Cost |
|---|---|---|---|---|---|---|---|---|
| **P0-1** | **Fix ML artifact build in `azure-deploy.yml` & fail-closed startup in `registry.py`** | `ml/artifacts/` is gitignored; `azure-deploy.yml` builds `ml/Dockerfile` without generating artifacts; fallback crashes without `cardsim`. | `ml/.gitignore:23,27`, `ml/Dockerfile:41`, `.github/workflows/azure-deploy.yml:100-111`, `ml/src/ledgerforge_ml/service/registry.py:82,163` | Run `ml/scripts/train_and_export_artifacts.py` in `azure-deploy.yml` before `build_ml` (or via a Docker build stage); pin `torch` & `pydantic` in `ml/Dockerfile`; make `registry.py` fail closed cleanly in `production` when artifacts are missing. | None | `docker build -f ml/Dockerfile ./ml` succeeds from a clean `git clone`; `/health/ready` returns `200` with all 7 models loaded. | 2–3 hrs | `$0` |
| **P0-2** | **Lowercase `github.repository_owner` in `azure-deploy.yml`** | Mixed-case `ChanduEsukula` breaks GHCR push & Trivy scan refs. | `.github/workflows/azure-deploy.yml:84,96,109,118,128,139` | Compute `owner_lc` in an early step and use `${{ steps.meta_init.outputs.owner_lc }}` for all GHCR tags and Trivy image refs. | None | Dry-run / GHCR push succeeds under `ChanduEsukula` without OCI uppercase tag error. | 30 min | `$0` |
| **P0-3** | **Eliminate Neon Free Tier & ACA 24/7 polling trap** | `worker` is `minReplicas: 1` polling Neon every 5s; `api` probes `/health/ready` every 5s. | `infra/azure/applications.bicep:300-309,391-394`, `src/Banking.Worker/OutboxPublisherWorker.cs:15-16` | (1) Change `api` ACA Readiness probe from `/health/ready` to `/health/live` (keep `/health/ready` for deploy smoke check). (2) Add `param deployWorker bool = false` to `main.bicep`/`applications.bicep` (and optional workflow input) so `worker` + RabbitMQ are off by default for 24/7 idle demo and toggled on for live demos. | None | With zero user traffic for 10 min, ACA scales to 0 replicas and Neon dashboard confirms compute auto-suspends to 0 CU. | 2 hrs | Saves `$5–$30/mo` |
| **P0-4** | **Support Neon `postgresql://` URI format + least-privilege SQL bootstrap** | `PostgresConnectionResilience.cs` crashes on `postgresql://` URIs; no Neon role bootstrap script exists. | `src/Banking.Infrastructure/Persistence/PostgresConnectionResilience.cs:24`, `infra/azure/main.bicep:56-62` | Parse `postgresql://` / `postgres://` URIs into `NpgsqlConnectionStringBuilder` in `PostgresConnectionResilience.cs`; set `NoResetOnClose=true` when host contains `-pooler.`; add unit tests; add `deploy/neon/bootstrap-roles.sql` for least-privilege DML runtime role. | None | Unit tests pass for both URI and key-value Neon strings (pooled & direct); `--migrate-only` succeeds against a Neon Free branch using direct URL, and API runs on pooled DML role. | 2–3 hrs | `$0` |
| **P0-5** | **Fix `ForwardedHeaders` behind ACA Envoy & merge PR `#8` to `main`** | All public users share Envoy's IP for `Demo__MaxSessionsPerIpPerHour`; PR `#8` is still unmerged. | `src/Banking.Api/Program.cs:52-71`, `infra/azure/applications.bicep` | Configure `ForwardedHeaders` to accept ACA's single proxy hop (`ForwardLimit = 1`, configurable `TrustCloudProxy=true` clearing `KnownNetworks`/`KnownProxies` in ACA); verify distinct client IPs in logs/quotas; merge PR `#8` to `main`. | P0-1..P0-4 | Two distinct external IPs receive independent `Demo__MaxSessionsPerIpPerHour` quotas in ACA; `main` is up to date and green. | 1.5 hrs | `$0` |

### P1 — Essential Functionality, ML Integrity & Security

| ID | Task | Existing Status | Evidence | Required Changes | Dependencies | Acceptance Criteria | Est. Effort | Infra Cost |
|---|---|---|---|---|---|---|---|---|
| **P1-1** | **Fix 4 verified Frontend UI bugs** | Broken ML SVG node click, stale Anomaly live score, mismatched 3D `LIVE-PROBE`, raw LaTeX + contradictory `"Pass"` badge in Reliability Center. | `ArchitectureDiagram.tsx:287`, `AnomalyDetectionDashboard.tsx:37-71`, `FraudIntelligenceDashboard.tsx:339`, `ReliabilityCenterDashboard.tsx:228,244,270-280` | Fix `"risk-ml"` → `"cardsim-ml"`; clear `liveAnomaly` before fetch/on error; align `LIVE-PROBE` ID; remove raw `$\Sigma D = \Sigma C$` and relabel Reconciliation sub-tab honestly as conceptual/not-queried (or wire to real API); add live vs fallback badge to `ModelPerformanceDashboard`. | None | All 4 bugs verified fixed via manual check + new Playwright assertions; `npm run build` passes. | 2–3 hrs | `$0` |
| **P1-2** | **Fix 4 ML model integrity & explainability bugs** | Fabricated HGB feature importances, wrong SHAP explainer for non-HGB models, hardcoded `0.50` threshold, ignored `payer_prior_tx_count_24h`. | `ml/scripts/train_and_export_artifacts.py:175-193`, `ml/src/ledgerforge_ml/service/registry.py:42,118-122,311,326-328,353` | Compute real permutation/SHAP importance for HGB; build per-model explainers (or clearly return `explainer_model`); return each model's tuned threshold from `evaluation_artifacts.json`; either use or remove `payer_prior_tx_count_24h` from request schema. | P0-1 | `pytest ml/tests` passes with new tests asserting real HGB importances, per-model thresholds, and accurate explainer attribution. | 3–4 hrs | `$0` |
| **P1-3** | **Production security hardening (Swagger, Auth limiter, Admin login in Demo mode, Trivy order)** | Swagger always on; no `AuthLimiter`; `DemoSessionFilter` blocks Admin login; Trivy scans after GHCR push. | `Program.cs:248-342,411-418`, `DemoSessionFilter.cs:61-67`, `azure-deploy.yml:83-144`, `bankingApi.ts:686-755` | Gate Swagger behind `IsDevelopment()`; add `AuthLimiter` (10/min/IP); allow Admin login when `Demo:Enabled=true` (while keeping `register` blocked); scan images with Trivy before pushing to GHCR; harden ML/Admin `fetch()` calls with `credentials: 'omit'`, timeout, and error sanitization. | P0-5 | `/swagger` returns 404 in Production; rapid login attempts return 429; Admin can log in during Demo mode; CI blocks push on CRITICAL/HIGH CVEs. | 2–3 hrs | `$0` |
| **P1-4** | **Neon cold-start resilience & demo data retention** | No first-query retry on stale pooled sockets after Neon suspend; demo rows grow forever. | `DependencyInjection.cs:55-64`, `DemoSessionService.cs` | Add transient-connection retry helper for read/health/session-launch calls on Neon wake-up; count `Planning` mutations in demo quota; add a documented Neon demo-data cleanup command (or weekly ACA Cron Job / Neon branch reset runbook). | P0-4 | First request after Neon 5-min suspend succeeds transparently without 500 error; storage stays well under 1 GB. | 2–3 hrs | `$0` |

### P2 — Interview & Portfolio Readiness

| ID | Task | Existing Status | Evidence | Required Changes | Dependencies | Acceptance Criteria | Est. Effort | Infra Cost |
|---|---|---|---|---|---|---|---|---|
| **P2-1** | **Wire Customer Double-Entry Journal Drawer** | Backend `GET /api/v1/ledger/accounts/{id}/entries` & `/journal-entries/{id}` exist; UI shows static text. | `LedgerController.cs:15-58`, `PaymentRiskWorkspace.tsx:253-255` | Call real `/api/v1/ledger/journal-entries/{id}` inside `TransactionDetailInspector` to display balanced debit/credit postings (live proof of double-entry accounting!). | P1-1 | Clicking any transfer/deposit in the UI displays real server-fetched debit & credit postings summing to 0. | 2–3 hrs | `$0` |
| **P2-2** | **Increase CardSim evaluation sample size & add live ML Playwright E2E test** | Test split has only 8 fraud positives; Playwright never tests live FastAPI ML. | `evaluation_artifacts.json:24-25`, `frontend/tests/intelligence.spec.ts:19` | Increase `train_and_export_artifacts.py` default to `n_payers=1000, n_days=60` (~50+ test positives); add an opt-in CI Playwright test exercising live FastAPI ML endpoints. | P0-1, P1-2 | Re-exported `evaluation_artifacts.json` shows ≥30 held-out positives; Playwright verifies live ML prediction badge. | 2 hrs | `$0` |
| **P2-3** | **Repo hygiene & documentation sync** | Stray `plano.md`, `test_structured.py`, `test_tool_loop.py`; unused Redis in Compose & MassTransit in Infrastructure; stale `deploy/azure/bicep/` doc links; 9 old branches. | Repo root, `docker-compose.yml:63-71`, `Banking.Infrastructure.csproj:10-11`, `docs/AZURE_DEPLOYMENT_PLAN.md` | Delete stray root scripts & unused `MassTransit`/`redis` references; fix `Banking.Worker/Dockerfile:12` (`COPY src/ src/`); update stale doc paths & reconcile cost estimates; prune merged remote/local branches. | P0-5 | Clean repo root; zero broken doc references; single consistent cost table across `README.md` and `docs/`. | 1.5 hrs | `$0` |
| **P2-4** | **First live Azure + Neon deployment & smoke verification** | Never deployed to live Azure/Neon yet. | `.github/workflows/azure-deploy.yml`, `docs/AZURE_DEPLOYMENT_GUIDE.md` | Provision Neon Free project + roles, configure Entra OIDC + `azure-production` GitHub Environment secrets, set $5/$10 Azure budget alerts, trigger `azure-deploy.yml`, verify live HTTPS smoke tests + Neon auto-suspend. | P0-1..P0-5, P1-1..P1-3 | Live `https://ledgerforge-api...azurecontainerapps.io` passes full demo journey, ML inference, and scales to $0 idle. | 2–3 hrs | `$0.00/mo` |

### P3 — Optional Enhancements (Post-Launch / Only If Desired)
- **P3-1: Live Admin Outbox & Reconciliation UI** — Wire `ReliabilityCenterDashboard` to real `GET /api/v1/outbox`, `POST /api/v1/outbox/{id}/replay`, and `GET /api/v1/ledger/reconciliation` when an Admin JWT is supplied (3–4 hrs, `$0`).
- **P3-2: Split-Origin Azure Static Web Apps (`Free` SKU)** — Complete `deployStaticWebApp=true` by adding `Cors__AllowedOrigins__0` in `applications.bicep` and an SWA upload step in `azure-deploy.yml` (2 hrs, `$0`).
- **P3-3: Free Distributed Trace Viewer** — Point `OTEL_EXPORTER_OTLP_ENDPOINT` to Grafana Cloud Free OTLP so OpenTelemetry traces & metrics are viewable alongside Log Analytics (1–2 hrs, `$0`).
- **P3-4: Global-Capped Public AI Money Assistant** — Add a PostgreSQL daily token/request cap (e.g., 50 calls/day globally) if you want `MoneyAssistant` enabled live with OpenAI `gpt-5-mini` (~$1–$3/mo cap, 3 hrs).

---

## Recommended Execution Order (Awaiting Approval)

1. **Phase 1 (P0 Blockers — ~8 hrs):** Execute `P0-1` through `P0-5` so CI/CD builds cleanly, Neon URI & scale-to-zero work properly, ACA proxy headers work, and PR `#8` merges cleanly to `main`.
2. **Phase 2 (P1 Integrity & Security — ~9 hrs):** Execute `P1-1` through `P1-4` to eliminate all frontend UI bugs, ML reporting defects, and production security gaps.
3. **Phase 3 (P2 Launch & Polish — ~8 hrs):** Execute `P2-1` through `P2-4` (real double-entry journal drawer, repo cleanup, and first live `$0/mo` Azure + Neon deployment with smoke verification).
