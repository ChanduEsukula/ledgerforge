# Azure Demonstration Deployment Plan

Owner: Chandu Esukula  
Target Date: February 2027  
Audience: Technical interviewers at Microsoft, Stripe, and peer companies  
Status: Proposal & Engineering Plan (Document Only — No cloud provisioning performed)

**Reviewed 2026-11-09 at `71764fd`.** Corrections below supersede earlier cost/readiness claims. No Azure deployment, subscription inspection or regional quote was completed. See [portfolio review](../reviews/portfolio-readiness-2027.md), [next milestone](../roadmap/next-milestone.md), and [AI assessment](../reviews/ai-opportunities-2027.md). Do not execute the existing deployment helper with real secrets before the section 9 fixes: its command logger prints secret arguments.

---

## 1. Overview and Objectives

LedgerForge is an educational banking, double-entry ledger, and AI-assisted payment-risk platform written in .NET 10 with PostgreSQL, RabbitMQ outbox/inbox messaging, in-process CPU CardSim advisory inference (`cardsim-hgb-baseline-sigmoid-v1`), and optional bounded model-directed Customer Money Assistant and Transfer Investigator tool loops. Deterministic assessment explanations are a separate non-LLM path.

This plan proposes a small architecture for deploying a live portfolio demonstration to Microsoft Azure. It preserves financial invariants, packages the React SPA and .NET 10 API into a single-origin container image on port `8080`, provides a `--migrate-only` path whose deployment success must be awaited, and records the operating controls still required for deployment, verification and cost control.

---

## 2. Minimal Single-Origin Architecture Topology

> **Architectural decision (reuse the existing single-origin image):** `src/Banking.Api/Dockerfile` uses a multi-stage frontend/.NET build and embeds the portable CardSim artifact in `Banking.Infrastructure.dll`. Serve the built React SPA and `/api/v1/*` from this image; Azure ingress supplies HTTPS after deployment. This avoids another hosting/deployment surface and cross-origin configuration. No verified Static Web Apps price comparison is claimed. Container Apps compute may fall within a subscription-wide grant, but total hosting is not established as free; see section 6.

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
|   |   - In-process CardSim CPU inference (CardSimJsonModelEvaluator; no Python host)  |   |
|   |   - Health probes: /health/live (liveness) & /health/ready (PostgreSQL readiness)          |   |
|   |   - Database__ApplyMigrationsOnStartup = false (migrations run via dedicated job)          |   |
|   |                                                                                            |   |
|   |  Container App Job: ledgerforge-migrate (Manual / CI Pre-Deploy Trigger)                   |   |
|   |   - Command: ["dotnet", "Banking.Api.dll", "--migrate-only"]                               |   |
|   |   - Runs EF Core MigrateAsync; deploy gate must await successful exit             |   |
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
|   |  * outbox_messages, inbox, audit_receipts |   | (model to verify; deterministic E1 fallback    |   |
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
- **Resources & Scaling:** `0.25 vCPU`, `0.5 GiB RAM`, `minReplicas: 1`, `maxReplicas: 1` during active demonstrations (deactivate revisions for a deliberate shutdown; do not set maximum replicas to zero). Note: `ledgerforge-api` commits transfers, ledger postings, and risk assessments synchronously in PostgreSQL, so a payment can be completed while its background audit is pending. Risk persistence can fail after financial commit; absence of an assessment must remain explicit.

### 3.3. Relational Persistence: Azure Database for PostgreSQL (Flexible Server)
- **SKU:** Burstable `Standard_B1ms` (1 vCore, 2 GiB RAM, 32 GiB storage, PostgreSQL 16) with Storage Auto-grow disabled.
- **Role:** Single transactional source of truth for accounts, transfers, `journal_entries`, `journal_postings`, `payment_risk_assessments`, `monthly_category_budgets`, `transaction_category_assignments`, `outbox_messages`, `inbox_messages`, `transfer_audit_receipts`, and `idempotency_records`.
- **Why Redis Is Omitted:** A full codebase audit (`grep -rn -i "redis" src/`) confirmed that neither `Banking.Api` nor `Banking.Worker` uses Redis at runtime. Account concurrency locks (`AccountLocks.AcquireAsync`), idempotency keys (`idempotency_records`), demo session quotas (`DemoSessionService`), and outbox/inbox leases are all implemented directly in PostgreSQL (`pg_advisory_xact_lock` and ACID tables). Omitting an unused cache avoids an extra resource and its cost; no current cache price was verified.

### 3.4. Message Broker: RabbitMQ
- **`Banking.Worker` Broker Configuration (`src/Banking.Worker/Program.cs`):** Supports `RabbitMq:Host`, `RabbitMq:Port`, `RabbitMq:VirtualHost` (default `"/"`), `RabbitMq:UseSsl` (default `false`), `RabbitMq:Username`, and `RabbitMq:Password`.
- **Option A (Unverified disposable broker example; current script default, not approved durable hosting):** `rabbitmq:3-alpine` (`0.25 vCPU`, `0.5 GiB RAM`, internal TCP ingress on port `5672`) inside the same Container Apps Environment.
- **Option B (Preferred small demo candidate, subject to plan/region/access verification):** CloudAMQP "Little Lemur" (`RabbitMq__Port=5671`, `RabbitMq__UseSsl=true`, `RabbitMq__VirtualHost=<user>`).

### 3.5. Agentic AI & Deterministic Evidence Fallback
- **With a compatible provider configured:** `MoneyAssistant__Enabled=true` enables the customer tool loop (`get_my_accounts`, `get_my_transactions`, `explain_my_transaction`, `get_my_spending_summary`). `Investigations__Enabled=true` separately enables the Admin investigator with five tools (`inspect_payment`, `inspect_delivery`, `inspect_journal`, `inspect_idempotency`, `inspect_risk_assessment`). Azure compatibility and model access are not verified by an endpoint setting alone; see section 9 and the AI assessment.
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
| `RabbitMq__Host` | `worker` | No | Internal ACA app name (`rabbitmq`) or CloudAMQP hostname |
| `RabbitMq__Username` | `worker` | **Yes** | Broker username |
| `RabbitMq__Password` | `worker` | **Yes** | Broker password |
| `MoneyAssistant__Enabled` | `api` | No | `false` (deterministic `[E1]` fallback) or `true` (when API key is set) |
| `MoneyAssistant__ApiKey` | `api` | **Yes** | Optional OpenAI / Azure OpenAI API key |
| `MoneyAssistant__Model` | `api` | No | Explicit compatible model/deployment; C# default is `gpt-5-mini`, now marked deprecated by the direct provider; script default differs. Verify lifecycle/access. |
| `Investigations__Enabled` and provider settings | `api` | Key/token is secret | Separate from customer assistant. Script currently does not configure these. Default disabled. |

---

## 5. Database Migration & Rollback Procedure

### 5.1. Dedicated `--migrate-only` Execution Path
`Program.cs` supports a dedicated one-shot migration CLI flag (`--migrate-only`) and a startup toggle (`Database:ApplyMigrationsOnStartup`):
1. **Run migrations once before deploying/scaling API replicas:**
   ```bash
   dotnet Banking.Api.dll --migrate-only
   ```
   When invoked with `--migrate-only`, the process validates JWT configuration, calls `Database.MigrateAsync()` (including pending `20261108231437_AddPaymentRiskAssessmentsTable`), and returns before starting Kestrel on success. Provider migration-lock behavior is not a bespoke application guarantee. The deployment script starts the job but does not await successful completion; add an execution-status gate and deployment serialization before enabling writers.
2. **Start API replicas with `Database__ApplyMigrationsOnStartup=false`:**
   Running API containers never compete to run schema migrations during horizontal scale-out.

### 5.2. Rollback Strategy
- **Application Rollback:** Retain immutable previous API/worker image digests and compatible revisions. Route traffic back only after testing schema/event/idempotency compatibility for that version pair; worker rollout is separate from API traffic. The script does not establish multiple active compatible revisions.
- **Database Rollback:** Do not assume old writers are safe: ledger migrations add enforcement triggers and historical cutover behavior, not merely nullable tables. Use a disposable restored copy to verify rollback compatibility. Prefer roll-forward; block incompatible writes, preserve backups/evidence and do not run automatic down-migrations. Restore/PITR procedures remain untested.

---

## 6. Cost assumptions and unavailable regional quote

**The previous “verified East US 2” totals are withdrawn.** Official [Container Apps pricing](https://azure.microsoft.com/en-us/pricing/details/container-apps/) and [PostgreSQL pricing](https://azure.microsoft.com/en-us/pricing/details/postgresql/flexible-server/) were opened on 2026-11-09, but region-specific USD meters rendered as placeholders. The public Retail Prices API query was inaccessible through the research tool. No authenticated calculator or subscription was consulted. Search snippets are not sufficient to certify the old `$5.13/month` or `$26.67–$38.24/month` totals.

Use East US 2 as a **candidate**, with PostgreSQL 16/B1ms/32 GiB, no HA, 20 active demo hours and 730-hour storage retention for an illustrative month. Keep this service/region/SKU conditional until verified. Quote each meter and save access date, offer, region, SKU, currency, deployment type and source. Budget alerts do not stop spending.

| Component | Sizing / formula, USD rates to obtain | Remaining cost or uncertainty |
| --- | --- | --- |
| API/SPA | One active replica 0.5 vCPU/1 GiB × 72,000 seconds = 36,000 vCPU-s + 72,000 GiB-s; max 2 means potential extra usage | Cold starts, requests and overlapping active revisions; sustained one-replica 24/7 is 1,314,000 vCPU-s + 2,628,000 GiB-s, not a tiny traffic-only estimate. |
| Worker | 0.25 vCPU/0.5 GiB × 72,000 seconds = 18,000 vCPU-s + 36,000 GiB-s | Polling/broker traffic may incur active rather than idle rates. Must remain active during demo and be deliberately deactivated later. |
| Optional internal broker | Same 20-hour allocation as worker, plus durable storage/operations if adopted | The current ephemeral broker cannot establish durable cloud recovery. Do not omit its cost when comparing architectures. |
| Migration job | Assumed 0.5 vCPU/1 GiB for 60s per deployment, 10 deployments = 300 vCPU-s + 600 GiB-s | Actual duration/retries vary; job success must be checked. |
| PostgreSQL | `20 × quoted_compute_per_hour + 32 × quoted_storage_per_GiB_month + billable_backup + egress` | Storage remains billed while stopped, plus backup over included allowance. Compute automatically resumes after seven days stopped; 20 hours is invalid without verified shutdown/restart management. |
| Managed RabbitMQ candidate | CloudAMQP Little Lemur advertises Free; paid shared option advertises $19/month | Account, region/limits/AMQPS compatibility and inactivity behavior must be verified; do not assume an SLA or zero egress. No broker subscription created. |
| Other resources | Registry/storage, Log Analytics ingestion/retention, Key Vault operations, network egress, optional model tokens | No ACR/NAT/private-endpoint/paid registry assumed in minimum; include them if the chosen network/registry needs them. Public GHCR avoids a dedicated ACR bill, subject to actual image-access/rights policies. |

The documented [Consumption grant](https://learn.microsoft.com/en-us/azure/container-apps/billing) is 180,000 vCPU-s, 360,000 GiB-s and two million HTTP requests per subscription/month. With one API+worker and the above job assumptions, the example uses 54,300 vCPU-s / 108,600 GiB-s; an internal broker adds 18,000 / 36,000. This may fit the grant if it is otherwise unused, but excludes extra replicas, other subscription workloads and all non-ACA charges. It is **not a free total**.

Budget example: set a user-selected monthly amount B with actual/forecast alerts at 50/80/100%, small replica/session caps, bounded model use and low-volume log retention. A provisional $25 planning envelope is a preference to confirm, not a quote, hard cap or spending approval. [Cost Management budgets](https://learn.microsoft.com/en-us/azure/cost-management-billing/costs/tutorial-acm-create-budgets) do not shut down resources and process delayed cost data.

Before approving provision: obtain a current quote for **20-hour**, **730-hour**, and **accidental seven-day restart** cases, including retained storage and broker/log/secrets/network costs. Use the [Azure regional product table](https://azure.microsoft.com/en-us/explore/global-infrastructure/products-by-region/table) and authorized CLI SKU/provider reads. The table did not expose service-region cells in this browser retrieval, so current ACA/PostgreSQL SKU capacity in East US 2 remains **unverified**. No availability guarantee is made.

---

## 7. Observability, Health Checks, and Troubleshooting

- **Liveness Probe:** `GET /health/live` returns `200 OK` if Kestrel is accepting sockets.
- **Readiness Probe:** `GET /health/ready` runs `DatabaseReadinessHealthCheck` using `CanConnectAsync`. It checks PostgreSQL connectivity, not expected schema version, broker health or worker progress.
- **Distributed Tracing & Logs:** Operation/correlation/request/trace IDs and console OpenTelemetry export are implemented in API/worker. Azure log ingestion and queryability depend on deployed logging configuration; no cloud trace exporter/metrics pipeline is wired or verified. Do not equate stdout capture with a searchable distributed trace. Add and verify the minimum redacted query/join before declaring trace acceptance.
- **Common Troubleshooting Checks:**
  1. *503 on `/health/ready`:* Verify `ConnectionStrings__Postgres` (`SslMode=Require`) and confirm `az postgres flexible-server show` reports state `Ready` (not `Stopped`).
  2. *Missing `payment_risk_assessments` table:* Run the migration job (`az containerapp job start -n ledgerforge-migrate -g rg-ledgerforge-demo` or `dotnet Banking.Api.dll --migrate-only`).
  3. *Outbox messages pending (`processed_on IS NULL`):* Ensure `ledgerforge-worker` has `minReplicas = 1` and valid `RabbitMq__Host` / credentials.

---

## 8. Deployment and Smoke-Test Checklist

### Step 1: Historical Local Validation (not rerun on 2026-11-09)
- [ ] Revalidate historical format result: `dotnet format Banking.sln --verify-no-changes`
- [ ] Revalidate historical Release build: `dotnet build -c Release` (0 warnings, 0 errors)
- [ ] Revalidate historical suite report (`186` Unit, `5` Arch, `234` Integration, `123` Python ML, `32` Playwright Browser E2E)
- [ ] Revalidate historical container build: `docker compose -f docker-compose.yml -f frontend/compose.demo.yml build`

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
4. **Explanation (mode explicitly labeled):** `POST /api/v1/risk/assessments/{operationId}/explain` returns cited `[E1]` findings and `transaction_explanation` + `risk_assessment` evidence cards.
5. **Controlled Shutdown:** Use the corrected revision-deactivation and database stop procedure in section 9, verify state, and document retained charges. Do not rely on the current helper stop implementation.

## 9. Verified gaps and smallest implementation path (2026-11-09)

This is a correction to deployment preparation, not authorization to execute it. The shell helper passed `bash -n`; no `az` command or helper mode was run. No credentials/dotenv files were read. The earlier “Ready for Azure” progress statement is historical local evidence, not a completed deployment or secure operating procedure.

### 9.1. Fix these concrete script gaps before provisioning

| Source evidence | Required change / acceptance |
| --- | --- |
| `deploy-azure-demo.sh` `run_cmd()` prints `$*`; execution passes connection strings, DB/broker passwords and signing keys as arguments | Never echo raw secret-bearing commands or environment. Separate safe command descriptions from secret parameters; protect/redact CI output and use secure parameters/references. **Do not run dry-run with real secret variables either.** This is a source-inferred exposure path; no leaked runtime secret was observed. |
| Default model endpoint is `https://api.openai.com/v1`, but adapter POSTs the configured URL directly | Supply a complete verified Responses endpoint. Keep models disabled by default. C# defaults, script defaults and Azure deployment names currently differ; test exact provider/auth/schema/error behavior before enabling. |
| Job start is immediately followed by API creation | Capture migration execution ID, poll terminal Succeeded with a bounded deadline, fail rollout on failure/timeout, and keep API/worker writers inactive until success. `parallelism=1` per job is not a deployment-wide mutex. Disable automatic startup migrations in all normal hosts. |
| PostgreSQL `--public-access 0.0.0.0` and runtime connection with administrator user | The [PostgreSQL firewall CLI documentation](https://learn.microsoft.com/cli/azure/postgres/flexible-server/firewall-rule) identifies this as Azure-services access; that broad access is not least privilege. Choose tested network isolation, or explicit narrow egress/IP access for a bounded demo where supported. Do not assume dynamic ACA egress is one stable IP. Use distinct migration/runtime roles and no DDL rights for API/worker. Price VNet/NAT/private DNS/endpoint additions before choosing them. |
| No Bicep, managed identity, role assignments, explicit probe wiring or budgets in the helper | Define only needed resources declaratively; avoid claiming platform features are already configured. Validate IaC/what-if and safe failure/cleanup before execution. |
| `--stop` sets worker/broker `--max-replicas 0` and only API `--min-replicas 0` | Current [scaling limits](https://learn.microsoft.com/en-us/azure/container-apps/scale-app) document maximum replicas minimum 1. Use revision deactivation for deliberate shutdown; leaving public API ingress active at min=0 allows traffic to wake it. |
| `latest` image tags and rollback traffic command without compatibility checks | Use immutable image digests/commit tags; record active revision names and test allowed old/new schema/event/idempotency combinations. Rollback API traffic and worker version together where needed. |
| API readiness uses only `CanConnectAsync`; no worker probe | Explicit [startup/liveness/readiness probes](https://learn.microsoft.com/en-us/azure/container-apps/health-probes) must point to real endpoints with cold-start tolerance. Verify expected migration version separately. Monitor worker process plus heartbeat/oldest pending/lease state; never restart the financial API just because the broker is unavailable. |

### 9.2. Preserve RabbitMQ; choose hosting honestly

The current internal `rabbitmq:3-alpine` Container App has **no mounted volume**, with only 0.25 vCPU/0.5 GiB allocated. [Container Apps storage](https://learn.microsoft.com/en-us/azure/container-apps/storage-mounts?pivots=azure-cli) distinguishes ephemeral replica storage from persistent Azure Files mounts. Durable queues and publisher confirms cannot retain data when the underlying broker storage is discarded. A PostgreSQL outbox row already marked Processed will not automatically republish after broker data loss. Existing worker/inbox recovery protects different failure windows.

For the smallest hosted demo, prefer evaluating the **external managed RabbitMQ/AMQPS** option already supported by `Banking.Worker/Program.cs`; it avoids turning broker filesystem operations into a new project. [CloudAMQP pricing](https://www.cloudamqp.com/plans/) currently lists Little Lemur RabbitMQ as free, with 20 connections, 100 queues, 10,000 queued messages and one million messages/month. It also states 28-day idle queue limits and deletion of free instances inactive for two months after warning. East US 2 appears in its provider list, but **actual free-plan region capacity and account eligibility were not verified**. Do not select the different LavinMQ product just because it is the first plan tab. No account was created.

Record plan/region, AMQPS hostname/vhost, queue durability/retention, inactivity/deletion conditions, quota behavior and operational limits. Verify MassTransit 8.2.5 topology/TLS behavior against that broker with a disposable test. Establish the consumer queue/bindings before publishing the drill. [RabbitMQ reliability guidance](https://www.rabbitmq.com/docs/reliability) distinguishes publisher confirmation and consumer acknowledgment; neither proves external settlement. Do not claim single-node/free broker HA or an SLA that the plan does not provide.

Alternative if a separate provider is unacceptable: evaluate one broker with stable node identity and tested persistent storage, resource sizing, restart/restore and supported filesystem semantics. Mounting Azure Files is a platform capability, **not proof that RabbitMQ fsync/locking/recovery semantics are suitable**; verify RabbitMQ support and test it before choosing. A small VM with managed disk is an alternative operational/cost trade-off, not an automatic addition. An ephemeral internal broker is acceptable only for an explicitly disposable demonstration that does not claim broker-loss recovery. No Azure Service Bus replacement is justified just to add an Azure name.

### 9.3. Repeatable infrastructure and least privilege

Implement a small Bicep deployment for resource group-scoped ACA environment, API/worker, manual migration job, PostgreSQL, chosen secrets/logging, identities and budget. Reuse existing images; no AKS, new database/cache, API Management or separate frontend host. Declare ports, probes, replica limits, public exposure, retention and tags (`owner`, `purpose=portfolio`, `expiresOn`) explicitly. Bicep is justified by drift review, repeatable teardown/recreation and a reviewable cost/resource inventory. It is **planned**, not present today.

Use [GitHub Actions OIDC](https://learn.microsoft.com/en-us/azure/azure-resource-manager/bicep/deploy-github-actions) for deployment identity, scoped to the demo resource group and expected repository/environment. One-time role-assignment/bootstrap rights are separate from routine deploy permissions; do not grant subscription Owner to the workflow. Runtime identities have no resource-group administration. [Managed identities](https://learn.microsoft.com/en-us/azure/container-apps/managed-identity) can read only required secrets or pull a chosen private registry. [Key Vault-backed secret references](https://learn.microsoft.com/en-us/azure/container-apps/manage-secrets) avoid putting secrets in Bicep outputs. No secret values in state summaries, build layers, frontend assets or evidence files.

Smallest credential path: initially use distinct least-privilege PostgreSQL credentials through secret references, because current connection handling is password-based. Managed identity to PostgreSQL requires actual token acquisition/refresh integration and DB grants; do not claim a connection-string swap provides it. Similarly, current model adapters are not managed-identity aware. Keep hosted models disabled for first cloud acceptance. A SELECT-only investigator role is defense in depth to implement later, not a current guarantee; existing readers already use read-only transactions.

Safe migrations: use the same immutable image as the target API, a dedicated migration credential, one deployment concurrency gate, bounded execution and explicit terminal success before writers. The current `--migrate-only` path still validates JWT configuration, so supply valid configuration without logging it. Record schema version/job execution ID and verify the target matches the intended fresh demo DB. Never run this procedure against an existing valuable database under this planning authorization.

### 9.4. Region, model and price evidence

Access date for these primary sources is 2026-11-09. Region availability, offered SKUs, subscription quota and prices are separate questions.

- The [Azure product table](https://azure.microsoft.com/en-us/explore/global-infrastructure/products-by-region/table) is the official service-region source but did not render usable matrix cells in this retrieval. The planned East US 2 ACA/PostgreSQL 16 B1ms configuration is **not verified available** to this subscription. At implementation time use authorized provider/SKU read commands and capture a current quote; do not silently substitute a larger SKU on failure.
- [Azure Responses documentation](https://learn.microsoft.com/en-us/azure/foundry/openai/how-to/responses) lists East US 2 and supports .NET; [the model/region matrix](https://learn.microsoft.com/en-us/azure/foundry/foundry-models/concepts/models-sold-directly-by-azure-region-availability) varies by deployment type/model version. Listing an API region does not guarantee model quota, access, or regional processing. Keep the AI option conditional; details and cost assumptions are in the AI assessment.
- Official [ACA](https://azure.microsoft.com/en-us/pricing/details/container-apps/) and [PostgreSQL](https://azure.microsoft.com/en-us/pricing/details/postgresql/flexible-server/) price pages were checked, but regional meter prices were placeholders. A Retail Prices API query was inaccessible. Section 6 therefore provides formulas/resource assumptions, not fabricated verified regional dollar totals. Azure model pricing also did not yield a usable regional quote. A calculator export or verified public meter response remains required before spending.

### 9.5. Start, stop, residual charges and cleanup

For an on-demand demonstration, retain the smallest state only when the user accepts its costs. [PostgreSQL stop behavior](https://learn.microsoft.com/en-us/azure/postgresql/configure-maintain/how-to-stop-server) includes automatic start after seven days; stopped servers can also briefly restart for maintenance. [Pricing FAQ](https://azure.microsoft.com/en-us/pricing/details/postgresql/flexible-server/) states storage and excess backup charges remain while compute is stopped. Container App apps also restart failed containers automatically while active; a stopped process is not a disabled revision. [Jobs vs apps](https://learn.microsoft.com/en-us/azure/container-apps/jobs?tabs=azure-cli) documents that lifecycle distinction.

Correct operating sequence to implement and verify:

1. **Start:** verify DB Ready and expected schema; verify retained broker/queue topology; start worker and confirm progress; activate target API revision, warm it and check readiness. Do not seed privileged users with development defaults in Production. Establish a separately secured Admin test identity before the operator demonstration.
2. **Demonstrate:** preserve original customer request identity in the active browser session; use the same local reliability scenario and timestamps. Controlled cloud worker interruption uses operator resource control, not a public chaos endpoint or SQL row reset. Prefer the local disposable lease-crash variant for intrusive fault injection.
3. **Stop:** prevent new ingress/work, record active API/worker revision names and broker retention state, deactivate **all active application revisions**, then stop PostgreSQL after draining/recording intended work. Do not delete or reset pending outbox rows. Verify zero running replicas and inactive ingress behavior. Do not use maximum=0. If using a self-hosted broker, preserve tested storage/identity; never scale away ephemeral state while claiming durability.
4. **Retain briefly:** record residual storage, backup, registry, secret, logging, network and provider charges; set a reminder or separately tested automation before PostgreSQL's seven-day automatic restart. Automation can fail and does not create a spending cap. Idle public health checks/crawlers can wake active min=0 API revisions.
5. **Cleanup:** for longer gaps, prefer deleting the dedicated disposable resource group after exporting only sanitized evidence and any deliberately retained artifacts. Verify deletion completion and inventory retained resources/identities, external broker account, registry images, log workspace/backup retention and model deployments separately. The existing `--no-wait` delete invocation is not evidence of completed cleanup. Never apply teardown to a shared/valuable resource group. Delayed billing may still report prior use.

### 9.6. Cloud acceptance evidence

Proposed gates; none achieved in Azure by this review:

- Working public **HTTPS** SPA/API at one origin, fictional-money notice, valid demo session guards and no development privileged credentials exposed. Anonymous/customer access to Admin investigation remains denied.
- A traced payment journey with operation/request/correlation/trace joins from HTTP to journal/outbox and consumer receipt. Minimum evidence can be console/log queries with joins; current console exporter alone is insufficient. A full cloud exporter is optional follow-up: verify exact package compatibility/license and avoid duplicate instrumentation before adding one.
- Repeatable exact-key lost-response resolution, balanced local journal and separately named global bounded reconciliation; worker interruption/recovery produces one semantic audit receipt without extra money movement. Record broker retention limitations separately.
- Successful serialized migration execution, failed-migration rollout refusal, revision/image/schema manifest and a tested compatible rollback or explicit roll-forward procedure. No unsafe assumption that older financial writers can use new constraints.
- Explicit probes and worker-progress signals. Capture bounded redacted failed-request, oldest-pending, expired-lease/quarantine and completion evidence; never log tokens, request keys, account identities or model prompt bodies. No permanent high-volume logs or public metrics dashboard is required.
- Quote worksheet and cost alerts, tested start/deactivate/stop sequence, recorded residual costs/automatic-restart behavior and verified cleanup inventory. Budget alerts are not a hard spending limit.

Cloud choices requiring user input are monthly budget/uptime and acceptance of an external managed RabbitMQ account. A model evaluation budget and Azure model quota are separate later decisions; neither blocks a deterministic Azure payment demonstration. Implementation and provisioning require separate authorization from this research task.
