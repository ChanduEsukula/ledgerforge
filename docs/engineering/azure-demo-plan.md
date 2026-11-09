# Azure Demonstration Deployment Plan

Owner: Chandu Esukula  
Target Date: February 2027  
Audience: Technical interviewers at Microsoft, Stripe, and peer companies  
Status: Proposal & Engineering Plan (Document Only — No cloud provisioning performed)

---

## 1. Overview and Objectives

LedgerForge is an educational banking, double-entry ledger, and AI-assisted payment-risk platform written in .NET 10 with PostgreSQL, RabbitMQ outbox/inbox messaging, in-process CPU CardSim fraud-risk inference (`cardsim-hgb-baseline-sigmoid-v1`), and an Agentic AI Customer Money Assistant & Transfer Investigator.

This plan details the smallest, most cost-effective architecture for deploying a live portfolio demonstration to Microsoft Azure. It preserves financial invariants, packages the React SPA and .NET 10 API into a single-origin container image on port `8080`, executes database migrations safely via `--migrate-only`, and provides a complete runbook for deployment, verification, and cost control.

---

## 2. Minimal Single-Origin Architecture Topology

> **Architectural Decision (Single-Origin Container App vs. Static Web Apps):** Azure Static Web Apps (SWA) Free tier does **not** support linked Azure Container Apps backends (which require the SWA Standard plan at ~$9.00/month) and otherwise requires cross-origin CORS and dual deployment pipelines. Instead, `src/Banking.Api/Dockerfile` uses a multi-stage build (`node:22-alpine` → `dotnet/sdk:10.0` → `dotnet/aspnet:10.0`) that compiles the React 19 / Vite SPA into `/app/wwwroot` inside the `Banking.Api` image and embeds the calibrated CardSim model (`cardsim_hgb_baseline_sigmoid_v1.json`) in `Banking.Infrastructure.dll`. Both UI and `/api/v1/*` are served from a **single HTTPS origin** on port `8080` at **$0.00/month** within the Azure Container Apps Consumption free grant.

```
+----------------------------------------------------------------------------------------------------+
|                                         MICROSOFT AZURE                                            |
|                                                                                                    |
|   +--------------------------------------------------------------------------------------------+   |
|   | Azure Container Apps Environment (Consumption Workload Profile — Free Grant Eligible)      |   |
|   |                                                                                            |   |
|   |  Container App 1: ledgerforge-api (External HTTPS Ingress -> Target Port 8080)             |   |
|   |   - Serves colocated React 19 / Vite SPA from /app/wwwroot (same-origin)                   |   |
|   |   - REST API (/api/v1/*), JWT auth, DemoSessionFilter, rate limiting                       |   |
|   |   - In-process CardSim CPU inference (CardSimJsonModelEvaluator, <1 ms, zero Python host)  |   |
|   |   - Health probes: /health/live (liveness) & /health/ready (PostgreSQL readiness)          |   |
|   |   - Database__ApplyMigrationsOnStartup = false (migrations run via dedicated job)          |   |
|   |                                                                                            |   |
|   |  Container App Job: ledgerforge-migrate (Manual / CI Pre-Deploy Trigger)                   |   |
|   |   - Command: ["dotnet", "Banking.Api.dll", "--migrate-only"]                               |   |
|   |   - Applies EF Core migrations once under exclusive lock and exits with code 0             |   |
|   |                                                                                            |   |
|   |  Container App 2: ledgerforge-worker (No Ingress, Min=1 / Max=1 during active demo)        |   |
|   |   - OutboxProcessor (PostgreSQL outbox_messages -> RabbitMQ)                               |   |
|   |   - TransferCompletedAuditConsumer (RabbitMQ -> inbox_messages & transfer_audit_receipts)  |   |
|   +----------------------------+---------------------------------------+-----------------------+   |
|                                | SQL (TLS)                             | AMQP                      |
|                                v                                       v                           |
|   +----------------------------+--------------+   +--------------------+-----------------------+   |
|   | Azure Database for PostgreSQL             |   | RabbitMQ Broker                            |   |
|   | Flexible Server (Burstable Standard_B1ms) |   | (CloudAMQP Free "Little Lemur" or          |   |
|   |                                           |   |  internal Container App rabbitmq:3-alpine) |   |
|   |  * Accounts, Transfers, Idempotency       |   +--------------------------------------------+   |
|   |  * Double-entry journal_entries/postings  |                                                    |
|   |  * payment_risk_assessments               |   +--------------------------------------------+   |
|   |  * monthly_category_budgets & assignments |   | Optional: Azure OpenAI / OpenAI API        |   |
|   |  * outbox_messages, inbox, audit_receipts |   | (gpt-4o-mini; deterministic E1 fallback    |   |
|   +-------------------------------------------+   |  when MoneyAssistant__Enabled=false)       |   |
|                                                   +--------------------------------------------+   |
+----------------------------------------------------------------------------------------------------+
```

---

## 3. Component Details & Hosting Decisions

### 3.1. Single-Origin Web UI + API + CPU ML Inference (`ledgerforge-api`)
- **Multi-Stage Docker Image (`src/Banking.Api/Dockerfile`):**
  1. `node:22-alpine AS frontend-build`: Runs `npm ci && npm run build` in `frontend/`.
  2. `mcr.microsoft.com/dotnet/sdk:10.0 AS build`: Restores and publishes `Banking.Api.csproj` in `Release` mode, embedding `cardsim_hgb_baseline_sigmoid_v1.json` inside `Banking.Infrastructure.dll`.
  3. `mcr.microsoft.com/dotnet/aspnet:10.0 AS final`: Copies published .NET binaries to `/app` and `/frontend/dist` to `/app/wwwroot`, runs as non-root `$APP_UID`, and exposes port `8080`.
- **Single-Origin Routing (`Program.cs`):**
  - Serves `wwwroot/index.html` and hashed `/assets/*` bundles via `UseDefaultFiles()` and `UseStaticFiles()`.
  - Client-side SPA routes (e.g., `/dashboard`, `/architecture`) fall back to `index.html`, while unmatched `/api/*`, `/health/*`, and `/swagger/*` routes return `404 Not Found`.
- **Payment-Risk Execution Semantics:**
  - `POST /api/v1/risk/simulated-card-transactions` executes a **post-transaction advisory assessment**: it commits the idempotent double-entry transfer first (`ITransferService.TransferAsync`), then evaluates the 5 pre-authorization-compatible CardSim features (`amount`, `credit_card`, `remote`, `hour`, `distance`) on CPU in a fail-open `try/catch` block and persists `payment_risk_assessments`. It never blocks payment authorization.
- **Resources & Scaling:** `0.5 vCPU`, `1.0 GiB RAM`, `minReplicas: 0` (or `1` during active interview sessions), `maxReplicas: 2`.

### 3.2. Background Outbox & Audit Worker (`ledgerforge-worker`)
- **Image (`src/Banking.Worker/Dockerfile`):** `mcr.microsoft.com/dotnet/runtime:10.0`, non-root `$APP_UID`.
- **Role:** Polls `outbox_messages` every 5 seconds, publishes integration events to RabbitMQ via MassTransit, consumes `TransferCompletedIntegrationEvent`, verifies balanced double-entry journal postings, and writes `transfer_audit_receipts`.
- **Resources & Scaling:** `0.25 vCPU`, `0.5 GiB RAM`, `minReplicas: 1`, `maxReplicas: 1` during active demonstrations (set to `0` when the environment is stopped between interviews). Note: `ledgerforge-api` commits transfers, ledger postings, and risk assessments synchronously in PostgreSQL, so the interactive UI remains functional even before `ledgerforge-worker` drains the outbox.

### 3.3. Relational Persistence: Azure Database for PostgreSQL (Flexible Server)
- **SKU:** Burstable `Standard_B1ms` (1 vCore, 2 GiB RAM, 32 GiB storage, PostgreSQL 16) with Storage Auto-grow disabled.
- **Role:** Single transactional source of truth for accounts, transfers, `journal_entries`, `journal_postings`, `payment_risk_assessments`, `monthly_category_budgets`, `transaction_category_assignments`, `outbox_messages`, `inbox_messages`, `transfer_audit_receipts`, and `idempotency_records`.
- **Why Redis Is Omitted:** A full codebase audit (`grep -rn -i "redis" src/`) confirmed that neither `Banking.Api` nor `Banking.Worker` uses Redis at runtime. Account concurrency locks (`AccountLocks.AcquireAsync`), idempotency keys (`idempotency_records`), demo session quotas (`DemoSessionService`), and outbox/inbox leases are all implemented directly in PostgreSQL (`pg_advisory_xact_lock` and ACID tables). Omitting Azure Cache for Redis avoids ~$16.00+/month in unnecessary cloud spend.

### 3.4. Message Broker: RabbitMQ
- **`Banking.Worker` Broker Configuration (`src/Banking.Worker/Program.cs`):** Supports `RabbitMq:Host`, `RabbitMq:Port`, `RabbitMq:VirtualHost` (default `"/"`), `RabbitMq:UseSsl` (default `false`), `RabbitMq:Username`, and `RabbitMq:Password`.
- **Option A (Self-contained internal Container App — Default in `deploy/azure/deploy-azure-demo.sh`):** `rabbitmq:3-alpine` (`0.25 vCPU`, `0.5 GiB RAM`, internal TCP ingress on port `5672`) inside the same Container Apps Environment.
- **Option B (External Managed AMQPS):** CloudAMQP "Little Lemur" (`RabbitMq__Port=5671`, `RabbitMq__UseSsl=true`, `RabbitMq__VirtualHost=<user>`).

### 3.5. Agentic AI & Deterministic Evidence Fallback
- **With OpenAI / Azure OpenAI configured (`MoneyAssistant__Enabled=true`):** Uses tool-calling over `CustomerMoneyEvidenceReader` (`get_my_accounts`, `get_my_transactions`, `explain_my_transaction`, `get_my_spending_summary`) and `TransferInvestigationEvidenceReader` (`inspect_risk_assessment`).
- **Without an external LLM key (`MoneyAssistant__Enabled=false`):** `POST /api/v1/risk/assessments/{operationId}/explain` automatically executes a deterministic evidence-grounded synthesis using the exact same read-only `explain_my_transaction` (`E1`) tool and returns cited findings (`[E1]`) and `transaction_explanation` + `risk_assessment` evidence cards with zero external API cost.

---

## 4. Environment Variables and Secrets

| Variable | Target | Secret? | Recommended Value / Source |
| :--- | :--- | :--- | :--- |
| `ASPNETCORE_URLS` | `api` | No | `http://+:8080` |
| `ASPNETCORE_ENVIRONMENT` | `api`, `worker` | No | `Production` |
| `ConnectionStrings__Postgres` | `api`, `worker`, `migrate` | **Yes** | `Host=<server>.postgres.database.azure.com;Port=5432;Database=banking_api;Username=banking;Password=<secret>;SslMode=Require` |
| `Database__ApplyMigrationsOnStartup` | `api` | No | `false` (prevents multi-replica startup migration races) |
| `Demo__Enabled` | `api` | No | `true` (enables `/api/v1/demo/sessions` and demo write guardrails) |
| `Jwt__Issuer` | `api` | No | `Banking.Api` |
| `Jwt__Audience` | `api` | No | `Banking.Api` |
| `Jwt__SigningKey` | `api` | **Yes** | Base64-encoded 32+ byte random key (`openssl rand -base64 32`) |
| `RabbitMq__Host` | `api`, `worker` | No | Internal ACA app name (`rabbitmq`) or CloudAMQP hostname |
| `RabbitMq__Username` | `api`, `worker` | **Yes** | Broker username |
| `RabbitMq__Password` | `api`, `worker` | **Yes** | Broker password |
| `MoneyAssistant__Enabled` | `api` | No | `false` (deterministic `[E1]` fallback) or `true` (when API key is set) |
| `MoneyAssistant__ApiKey` | `api` | **Yes** | Optional OpenAI / Azure OpenAI API key |
| `MoneyAssistant__Model` | `api` | No | `gpt-4o-mini` |

---

## 5. Database Migration & Rollback Procedure

### 5.1. Dedicated `--migrate-only` Execution Path
`Program.cs` supports a dedicated one-shot migration CLI flag (`--migrate-only`) and a startup toggle (`Database:ApplyMigrationsOnStartup`):
1. **Run migrations once before deploying/scaling API replicas:**
   ```bash
   dotnet Banking.Api.dll --migrate-only
   ```
   When invoked with `--migrate-only`, the process validates configuration, acquires EF Core's `ACCESS EXCLUSIVE` lock on `__EFMigrationsHistory`, applies all pending migrations (including `20261108231437_AddPaymentRiskAssessmentsTable`), and exits immediately with code `0` without starting Kestrel.
2. **Start API replicas with `Database__ApplyMigrationsOnStartup=false`:**
   Running API containers never compete to run schema migrations during horizontal scale-out.

### 5.2. Rollback Strategy
- **Application Rollback:** Route 100% of Container App ingress traffic back to the previous revision.
- **Database Rollback:** All migrations (`AddDoubleEntryLedger`, `AddDurableInboxAndTransferAudit`, `AddCustomerSpendingPlanningTables`, `AddPaymentRiskAssessmentsTable`) are strictly additive. Previous revisions continue operating safely without destructive schema down-migrations.

---

## 6. Verified Azure Cost Estimate (Without Assuming Free-Tier Eligibility)

The table below provides two verified cost columns using standard Azure East US 2 pay-as-you-go pricing:
1. **Unconditional Pay-As-You-Go (24/7 Continuous Operation, Assuming Zero Free Tier / Zero Credits):** Worst-case monthly cost if every service runs 24/7 for 730 hours/month and the subscription has already exhausted the monthly Azure Container Apps Consumption free grant.
2. **Scheduled Interview Demo Operation (`deploy/azure/deploy-azure-demo.sh --stop` Between Demos, Assuming Zero Free Tier):** Cost when PostgreSQL compute is stopped and Container Apps replicas are scaled to `0` outside ~20 hours/month of active interview demonstrations.

| Resource | SKU / Allocation | 24/7 Pay-As-You-Go (No Free Tier Assumed) | Scheduled Demo (~20 hrs/mo Active, No Free Tier Assumed) | Notes on Monthly Free Grant (If Applicable) |
| :--- | :--- | :--- | :--- | :--- |
| **PostgreSQL Flexible Server** | Burstable `Standard_B1ms` (1 vCore, 2 GiB RAM) + 32 GiB storage (`$0.115/GiB-mo`) | **`~$16.10/mo`** (`~$12.41` compute + `$3.68` storage) | **`~$4.02/mo`** (`$3.68` storage + `~$0.34` for 20 hrs compute) | Stopped via `az postgres flexible-server stop` when idle |
| **Container App: `ledgerforge-api`** | `0.5 vCPU, 1.0 GiB RAM`, `minReplicas = 0`, `maxReplicas = 2` (scales to `0` when idle) | **`~$0.50 – $2.00/mo`** (idle scale-to-zero; billed only during active requests) | **`~$0.55/mo`** (20 hrs active at `~$0.0276/hr`) | ACA includes 180k vCPU-s & 360k GiB-s/mo free per subscription |
| **Container App: `ledgerforge-worker`** | `0.25 vCPU, 0.5 GiB RAM`, `minReplicas = 1` when active (`0` when stopped) | **`~$10.07/mo`** (if pinned at `minReplicas = 1` for 730 hrs without free grant) | **`~$0.28/mo`** (20 hrs active; scaled to `0` via `--stop` when idle) | Covered by ACA monthly free grant if unused by other apps |
| **Container App: `rabbitmq`** | `0.25 vCPU, 0.5 GiB RAM` internal container (or `$0.00` with CloudAMQP Little Lemur) | **`~$10.07/mo`** (internal container 24/7) or **`$0.00/mo`** (CloudAMQP) | **`~$0.28/mo`** (20 hrs active; scaled to `0` via `--stop`) | Or `$0.00/mo` with CloudAMQP free plan |
| **Container App Job: `ledgerforge-migrate`** | `0.5 vCPU, 1.0 GiB RAM` (`~15s` per deployment) | **`<$0.01/mo`** | **`<$0.01/mo`** | Runs only on schema changes |
| **Frontend + CardSim ML + Registry + AI** | Colocated `wwwroot` + in-process CPU model + `ghcr.io` + deterministic `[E1]` fallback | **`$0.00/mo`** (`~$0.10/mo` if OpenAI `gpt-4o-mini` enabled) | **`$0.00/mo`** | No Azure Static Web Apps (`$9/mo` saved), no Redis (`$16/mo` saved) |
| **Total Verified Monthly Cost** | | **`~$26.67 – $38.24/mo`** (24/7 continuous, zero free grants) | **`~$5.13/mo`** (stopped between demos, zero free grants) | **`~$0.00 – $4.02/mo`** when ACA monthly free grant applies |

### Budget Protection Controls
- **Automated Stop/Start Commands:** `bash deploy/azure/deploy-azure-demo.sh --stop` scales `ledgerforge-worker`, `rabbitmq`, and `ledgerforge-api` to `0` replicas and stops the PostgreSQL Flexible Server compute in one command.
- **Storage Auto-Grow Disabled:** `--storage-auto-grow Disabled` caps PostgreSQL storage at 32 GiB (`$3.68/month`).
- **Replica & Session Caps:** `maxReplicas = 2` on `ledgerforge-api`, `maxReplicas = 1` on `ledgerforge-worker`, `Demo__MaxSessionsPerDay = 100`, and `Demo__MaxSessionsPerIpPerHour = 10`.
- **Zero-Cost AI Default:** `MoneyAssistant__Enabled = false` uses deterministic evidence synthesis (`explain_my_transaction` `[E1]`) with zero external token billing unless an OpenAI API key is explicitly enabled.

---

## 7. Observability, Health Checks, and Troubleshooting

- **Liveness Probe:** `GET /health/live` returns `200 OK` if Kestrel is accepting sockets.
- **Readiness Probe:** `GET /health/ready` runs `DatabaseReadinessHealthCheck` (verifying `SELECT 1` on PostgreSQL and schema connectivity).
- **Distributed Tracing & Logs:** Enriched with `X-Correlation-ID`, `X-Request-ID`, and `X-Trace-ID` by `CorrelationIdMiddleware` and streamed to stdout / Azure Log Analytics (`ContainerAppConsoleLogs_CL`).
- **Common Troubleshooting Checks:**
  1. *503 on `/health/ready`:* Verify `ConnectionStrings__Postgres` (`SslMode=Require`) and confirm `az postgres flexible-server show` reports state `Ready` (not `Stopped`).
  2. *Missing `payment_risk_assessments` table:* Run the migration job (`az containerapp job start -n ledgerforge-migrate -g rg-ledgerforge-demo` or `dotnet Banking.Api.dll --migrate-only`).
  3. *Outbox messages pending (`processed_on IS NULL`):* Ensure `ledgerforge-worker` has `minReplicas = 1` and valid `RabbitMq__Host` / credentials.

---

## 8. Deployment and Smoke-Test Checklist

### Step 1: Pre-Deployment Validation
- [x] Format check passed: `dotnet format Banking.sln --verify-no-changes`
- [x] Clean Release build: `dotnet build -c Release` (0 warnings, 0 errors)
- [x] Unit, Architecture, Integration, ML, and Playwright suites passed (`186` Unit, `5` Arch, `234` Integration, `123` Python ML, `32` Playwright Browser E2E)
- [x] Multi-stage single-origin Docker image built and verified: `docker compose -f docker-compose.yml -f frontend/compose.demo.yml build`

### Step 2: Infrastructure Provisioning (When Ready to Deploy)
- [ ] Create Resource Group: `rg-ledgerforge-demo` (`eastus2` or `westus2`).
- [ ] Create Azure Database for PostgreSQL Flexible Server (`Standard_B1ms`, PostgreSQL 16).
- [ ] Create Azure Container Apps Environment (Consumption workload profile).

### Step 3: Migration & Container Deployment
- [ ] Push `ledgerforge-api` and `ledgerforge-worker` images to `ghcr.io` or ACR.
- [ ] Execute one-shot migration command: `dotnet Banking.Api.dll --migrate-only`.
- [ ] Deploy `ledgerforge-api` (`targetPort: 8080`, `external: true`, `Database__ApplyMigrationsOnStartup=false`, `Demo__Enabled=true`).
- [ ] Deploy `ledgerforge-worker` (`minReplicas: 1`, `maxReplicas: 1`).

### Step 4: Live End-to-End Smoke-Test Sequence
1. **Single-Origin UI & Health:** `GET /` serves React `index.html`; `GET /health/live` and `GET /health/ready` return `200 OK`.
2. **Demo Session:** `POST /api/v1/demo/sessions` provisions Demo Checking (`$1,000.00`) and Demo Savings (`$0.00`).
3. **Simulated Card Transaction & CPU ML Scoring:** `POST /api/v1/risk/simulated-card-transactions` commits the double-entry transfer and records the post-transaction advisory `cardsim-hgb-baseline-sigmoid-v1` risk assessment (`Low` / `Medium` / `High`).
4. **Evidence-Grounded AI Explanation:** `POST /api/v1/risk/assessments/{operationId}/explain` returns cited `[E1]` findings and `transaction_explanation` + `risk_assessment` evidence cards.
5. **Cost Teardown Between Interviews:** Scale `ledgerforge-worker` to `0` and run `az postgres flexible-server stop`.
