# LedgerForge Phase 1 (P0 Blockers) Completion Report

**Date:** 2026-11-30  
**Branch:** `feat/phase1-p0-deployment-blockers` (branched from `feat/azure-deployment-readiness` @ `a0d62dd`)  
**Scope:** All 5 P0 deployment blockers from `LEDGERFORGE_FINAL_READINESS_AUDIT.md`  
**Cloud Provisioning / PR Merges Performed:** None (stopped cleanly at Phase 1 approval checkpoint)

---

## 1. Summary of All Changes & Affected Files

### P0-1 — ML Deployment, Artifact Integrity & Fail-Closed Startup
- **`ml/src/ledgerforge_ml/service/registry.py`**:
  - Added `_verify_artifact_manifest()` to verify SHA-256 digests in `artifacts/manifest.json` (using constant-time `hmac.compare_digest` + path-traversal rejection) **before** calling `joblib.load()` on any model file.
  - Enforced **fail-closed production startup**: when `LEDGERFORGE_ML_ENV=production`, missing or tampered artifacts immediately raise `RuntimeError` instead of falling back to online training/synthesis.
  - Added optional `LEDGERFORGE_ML_ARTIFACTS_DIR` override for isolated integrity testing.
- **`ml/Dockerfile`**:
  - Pinned `torch==2.15.0` (CPU wheel index) and `pydantic==2.13.3` to match artifact serialization versions deterministically.
- **`ml/tests/test_ml_service.py`**:
  - Added 3 regression tests: missing artifacts fail closed in production, single-byte SHA-256 tamper fails closed, and production startup loads verified frozen artifacts without invoking `_initialize_from_synthesis`.

### P0-2 — CI/CD GHCR Normalization & Pre-Publish Trivy Security Gate
- **`.github/workflows/azure-deploy.yml`**:
  - Added `meta_init` step to lowercase `github.repository_owner` (`owner_lc`) and replaced all mixed-case `ghcr.io/${{ github.repository_owner }}` references.
  - Added Python 3.13 + `ml/scripts/train_and_export_artifacts.py` step before `build_ml` so frozen `.joblib` models and `manifest.json` are reproducibly generated and verified prior to `docker build`.
  - Reordered container build/scan/publish: images are now built locally (`load: true`, `push: false`) and scanned with blocking `aquasecurity/trivy-action@0.28.0` (`CRITICAL,HIGH`, `exit-code: '1'`, `ignore-unfixed: true`) **before** any image is pushed to GHCR.
  - Added `deploy_worker` workflow input (`default: false`).
- **`deploy/azure/validate-offline.py`**:
  - Extended offline policy assertions to verify lowercase GHCR refs, `train_and_export_artifacts.py` execution in `azure-deploy.yml`, `deploy_worker` defaulting to `false`, Trivy scan ordering before `push: true`, and updated Bicep probes/env vars.

### P0-3 — Cloud Cost Optimization, Scale-to-Zero Probes, Optional Worker & Outbox Hygiene
- **`infra/azure/main.bicep` & `infra/azure/applications.bicep`**:
  - Added `param deployWorker bool = false` (default off) and gated `resource worker` behind `if (deployWorker)` so RabbitMQ credentials and the 24/7 polling worker are not provisioned by default.
  - Redesigned `ledgerforge-api` ACA probes:
    - **`Startup` probe:** `/health/ready` (`periodSeconds: 5, timeoutSeconds: 5, failureThreshold: 12`) — verifies Neon PostgreSQL connectivity once per replica startup/rollout before routing traffic.
    - **`Liveness` & `Readiness` probes:** `/health/live` (`periodSeconds: 15`) — zero continuous DB polling after startup, allowing Neon to auto-suspend after 5 minutes of inactivity and ACA to scale cleanly to 0 replicas.
  - Set `ledgerforge-ml` resources to `0.75 vCPU / 1.5 GiB` (valid ACA Consumption pair; `minReplicas: 0`, `maxReplicas: 1`) for comfortable headroom above measured `260 MiB` RSS.
  - Wired `ForwardedHeaders__TrustPrivateNetworkProxies=true`, `Demo__AllowAdminLogin=true`, and `Demo__PruneExpiredPendingOutboxHours = deployWorker ? '0' : '24'`.
- **`src/Banking.Infrastructure/Demo/DemoSessionOptions.cs`, `DependencyInjection.cs`, `DemoSessionService.cs`**:
  - Added opt-in `Demo:PruneExpiredPendingOutboxHours` (`0` by default in code; `24` in Azure when `deployWorker=false`). During `POST /api/v1/demo/sessions` (inside the existing `pg_advisory_xact_lock(748310052)` transaction — zero background polling), prunes up to `200` abandoned `Pending` `outbox_messages` rows older than 24 hours without touching any ledger, event-store, or journal tables.

### P0-4 — Neon PostgreSQL URI Support, Direct vs. Pooled Separation & Role Bootstrap
- **`src/Banking.Infrastructure/Persistence/PostgresConnectionResilience.cs`**:
  - Added full `postgresql://` and `postgres://` URI parser supporting URL-encoded credentials, `sslmode`, `channel_binding`, `connect_timeout`, `command_timeout`, `options`, and pool settings without leaking credentials in exception messages.
  - Added `IsPooledNeonHost()` (`-pooler.` detection) which automatically sets `NoResetOnClose = true` and `MaxAutoPrepare = 0` for Neon PgBouncer transaction pooling while leaving direct endpoints untouched.
  - Added `ResolveOptionalDirectMigrationConnectionString()` supporting separate `ConnectionStrings:PostgresDirect` / `ConnectionStrings:PostgresMigrations` overrides.
- **`src/Banking.Infrastructure/Persistence/DatabaseMigrationExtensions.cs`**:
  - Uses the direct migration connection string when configured, falling back seamlessly to DI `BankingDbContext` (local dev, tests, and `--migrate-only` job).
- **`deploy/neon/bootstrap-roles.sql`** *(new)*:
  - Idempotent SQL bootstrap script creating least-privilege `ledgerforge_runtime` DML role (`SELECT, INSERT, UPDATE, DELETE` + sequence `USAGE`, no DDL) plus `ALTER DEFAULT PRIVILEGES` for future EF Core migrations.
- **`tests/Banking.UnitTests/Persistence/PostgresConnectionResilienceTests.cs`**:
  - Added 5 unit tests covering pooled/direct Neon URIs, URL-encoded special-character passwords, credential redaction on malformed URIs, and direct migration connection resolution.

### P0-5 — Forwarded-Header Trust Boundary & Secure Admin Auth in Demo Mode
- **`src/Banking.Api/Networking/ForwardedHeadersConfiguration.cs`** *(new)* & **`src/Banking.Api/Program.cs`**:
  - Replaced ad-hoc `KnownProxies` loop with a validated trust-boundary configurator (`ForwardLimit = 1`, fail-closed on malformed IPs/CIDRs, explicitly forbids `/0` wildcard CIDRs).
  - Added opt-in `ForwardedHeaders:TrustPrivateNetworkProxies` (`false` by default; `true` in ACA Bicep) trusting only private RFC1918 / RFC6598 (`10.0.0.0/8`, `172.16.0.0/12`, `192.168.0.0/16`, `100.64.0.0/10`, `fc00::/7`) proxy hops — never arbitrary internet clients.
  - Added dedicated `AuthLimiter` fixed-window rate limiter (`10 req/min` per IP by default, configurable via `Auth:PermitLimitPerMinute`) applied to `AuthController.Register`, `Login`, and `Refresh`.
- **`src/Banking.Api/Demo/DemoSessionFilter.cs`, `src/Banking.Infrastructure/Auth/AuthService.cs`, `src/Banking.Api/Controllers/AuthController.cs`**:
  - Added opt-in `Demo:AllowAdminLogin` (`false` by default in code; `true` in ACA Bicep).
  - When `Demo:Enabled=true` and `Demo:AllowAdminLogin=true`, anonymous `POST /api/v1/auth/login` and `/refresh` are allowed through the filter **only** while `AuthService` rejects all non-`Admin` credentials before minting any token; public `/register` stays blocked (`401`) and authenticated demo visitors remain blocked (`403`) on all auth routes.
- **`tests/Banking.IntegrationTests/ForwardedHeadersConfigurationTests.cs`** *(new)*, **`DemoSessionTests.cs`**, **`Support/BankingApiFactory.cs`**:
  - Added 3 `ForwardedHeadersConfiguration` trust-boundary tests, 1 end-to-end Admin-login-in-demo-mode test (verifying Admin succeeds, Customer password login fails with `401`, and public registration fails with `401`), and 1 expired-outbox pruning integration test. Raised test-harness `Auth:PermitLimitPerMinute` to `1000` in `BankingApiFactory.cs` so 272 shared-IP tests don't trip the `10/min` production brute-force limiter.

---

## 2. Before-and-After Behavior

| Area | Before Phase 1 | After Phase 1 |
|---|---|---|
| **Neon Connection String** | `postgresql://...` URI threw `ArgumentException` in `NpgsqlConnectionStringBuilder`. | Both `postgresql://` URIs and ADO.NET key-value strings work; `-pooler.` auto-configures `NoResetOnClose=true` + `MaxAutoPrepare=0`; migrations support separate direct endpoint. |
| **Neon Auto-Suspend & ACA Cost** | `worker` (`minReplicas: 1`) polled Neon every 5s + `api` Readiness probed `/health/ready` every 5s → Neon never suspended (~180 CU-h/mo > 100 CU-h Free cap) & ACA burned ~648k vCPU-s/mo. | `deployWorker=false` by default; `Startup` probe checks `/health/ready` once on boot, `Readiness`/`Liveness` use `/health/live` → Neon suspends after 5 min idle and ACA scales to 0 (`$0.00/mo` idle). |
| **Unbounded Demo Outbox** | With worker off, `outbox_messages` grew indefinitely. | Bounded pruning (`LIMIT 200` for `Pending` rows >24h old) runs inside demo provisioning with zero idle polling and zero ledger mutation. |
| **ML Container Build & Startup** | `azure-deploy.yml` failed immediately (`COPY artifacts/` missing); missing artifacts in prod crashed on `import cardsim`; unpinned `torch`. | CI generates & verifies frozen artifacts before build; `torch==2.15.0` & `pydantic==2.13.3` pinned; prod startup verifies `manifest.json` SHA-256 digests and fails closed (0.05s load, zero startup training). |
| **GHCR & Trivy Security Gate** | Mixed-case `ChanduEsukula` broke GHCR tags; Trivy ran *after* pushing images. | All GHCR refs lowercased via `owner_lc`; Trivy scans local images and blocks on CRITICAL/HIGH *before* GHCR push. |
| **Proxy IPs & Admin Auth in Demo** | ACA Envoy IP collapsed all visitors into one `10/hr` demo bucket; Admin login returned `401` in Demo mode; `AuthController` had no brute-force limiter. | Private-network proxy CIDR trust (`ForwardLimit=1`, `/0` rejected) restores per-visitor quotas; opt-in `AllowAdminLogin` permits Admin-only auth in Demo mode under `10 req/min/IP` `AuthLimiter`. |

### Functionality Unavailable When `deployWorker = false` (Default `$0/mo` Mode)
- Asynchronous RabbitMQ publication of `TransferCompletedIntegrationEvent` and `MoneyDepositedIntegrationEvent` is paused (`outbox_messages` rows remain `Pending` until pruned after 24h in demo mode).
- Non-financial post-transfer audit receipts (`transfer_audit_receipts`) and `inbox_messages` consumer records are not populated while the worker is off.
- **100% unaffected:** Double-entry ledger postings, deposits, transfers, reversals, idempotency, row-level locking, trial balance & reconciliation runs, demo sessions, spending budgets, embedded C# CardSim fraud scoring, Python FastAPI ML inference, and Admin evidence reads all work identically.

---

## 3. Actual Test & Verification Results (Executed 2026-11-30)

> **Important Distinction:** All database-backed test suites below ran against **local disposable PostgreSQL 16 (Testcontainers on Docker 29.9.2)**. Actual cloud **Neon PostgreSQL** validation (live TLS handshake, PgBouncer `-pooler` endpoint, role bootstrap, and 5-minute compute auto-suspend observation) has **NOT** been executed yet because no Neon project or Azure resources have been provisioned.

| Suite | Command / Target | Actual Result | Notes |
|---|---|---|---|
| **.NET Unit Tests** | `dotnet test tests/Banking.UnitTests` | **PASS — 222 / 222** (642 ms) | Includes 5 new Neon URI / direct-vs-pooled tests. |
| **.NET Architecture Tests** | `dotnet test tests/Banking.ArchitectureTests` | **PASS — 5 / 5** (130 ms) | Clean Architecture dependency boundaries verified. |
| **.NET Integration Tests (Docker)** | `dotnet test tests/Banking.IntegrationTests` | **PASS — 272 / 272** (3m 9s) | Real Testcontainers PG 16, RabbitMQ 3, Redis 7; includes EF Core migrations (`CoreMigrationTests`), ledger integrity, outbox/inbox, `ForwardedHeadersConfigurationTests` (3), Admin-in-demo auth (1), and demo outbox pruning (1). |
| **Python ML Complete Suite** | `python3 -m pytest ml/tests -q` | **PASS — 143 / 143** | Includes 3 new fail-closed + SHA-256 tamper regression tests. |
| **Production ML Docker Container** | `docker build -f ml/Dockerfile ./ml` + live `docker run` (`LEDGERFORGE_ML_ENV=production`) | **PASS** | Image `1.76 GB`; startup loaded all 7 SHA-256-verified models in **0.05 s** (`260 MiB` RSS); `401` without API key; `200` on live `/fraud/predict` (`0.8028`) and `/anomaly/predict` (`autoencoder`). |
| **Frontend Build & Typecheck** | `cd frontend && npm run build` | **PASS** (505 ms) | `tsc --noEmit` + Vite 8.3.4 build succeeded (0 errors). |
| **Playwright End-to-End Suite** | `cd frontend && npx playwright test` | **PASS — 67 / 67** (2.2 m) | Real disposable PG-backed `BackendHost` + Vite dev server. |
| **Azure Bicep Compiler** | `az bicep build --file infra/azure/main.bicep` | **PASS — 0 errors** | Full Bicep compilation verified via Azure CLI. |
| **Azure Policy & Script Tests** | `validate-offline.py`, `test-migration-gate.py`, `test-deploy-azure-demo.py` | **PASS — 18 / 18 + YAML/Bicep checks** | Verified `azure-deploy.yml` valid YAML and all policy assertions. |
| **Repository Script Tests** | `unittest discover -s scripts -p "test_*.py"` | **PASS — 17 / 17** (11.0 s) | Release verification & benchmark safety checks. |

---

## 4. Remaining Blockers & PR #8 Review

### PR #8 Review (`feat/azure-deployment-readiness` → `main`)
- **Scope:** 304 files changed (+71,473 / -2,105 lines) across 12 commits (`src` 88, `frontend` 67, `docs` 42, `ml` 31, `tests` 28, `devtools` 13, `deploy` 10, `scripts` 6, `infra` 6, `.agents` 5, `.github` 2).
- **Verdict:** **Do NOT merge PR #8 as-is** — it contains all 5 P0 deployment blockers fixed on `feat/phase1-p0-deployment-blockers`, plus 2 stray root scratch scripts (`test_structured.py`, `test_tool_loop.py`) and the P1 frontend/ML/security items. Merge `feat/phase1-p0-deployment-blockers` (and Phase 2 fixes) into PR #8 before merging to `main`.

### Remaining Non-P0 Blockers (Scheduled for Phase 2 / P1)
1. **Frontend UI bugs (`P1-1`):** Broken `"risk-ml"` SVG click target in `ArchitectureDiagram.tsx:287`; stale live score in `AnomalyDetectionDashboard.tsx`; mismatched `LIVE-PROBE` 3D ID; raw `$\Sigma D = \Sigma C$` LaTeX and contradictory `"Pass"` badge in `ReliabilityCenterDashboard.tsx`.
2. **ML reporting/SHAP bugs (`P1-2`):** Hardcoded HGB feature importances in `train_and_export_artifacts.py:175-193`; SHAP fallback to HGB for non-HGB models; hardcoded `0.50` threshold vs tuned thresholds; ignored `payer_prior_tx_count_24h`.
3. **Production security polish (`P1-3`):** Gate Swagger behind `IsDevelopment()`; sanitize ML/Admin frontend `fetch()` errors and add `credentials: 'omit'` + timeouts.
4. **Live Neon validation (`P2-4`):** First real deployment against Neon Free + Azure Container Apps has not been executed yet.

---

## 5. Neon PostgreSQL Configuration Requirements

1. **Create Neon Free Project:** Select region **`aws-us-east-1`** (lowest latency to Azure `eastus2`), PostgreSQL 16, autoscaling `0.25 – 2 CU`, auto-suspend `5 minutes` (default).
2. **Bootstrap Least-Privilege Runtime Role:** Connect to Neon's **direct** (non-`-pooler`) endpoint as `neondb_owner` and run `deploy/neon/bootstrap-roles.sql` with a randomly generated 32+ char password for `ledgerforge_runtime`.
3. **Configure Two Distinct Connection Strings (in GitHub Environment `azure-production` Secrets — NEVER in git):**
   - `POSTGRES_MIGRATION_CONNECTION` (**Direct endpoint**, `neondb_owner`, DDL role, used ONLY by `ledgerforge-migrate` job):  
     `postgresql://neondb_owner:<OWNER_PW>@ep-<id>.us-east-1.aws.neon.tech/neondb?sslmode=verify-full`
   - `POSTGRES_RUNTIME_CONNECTION` (**Pooled `-pooler` endpoint**, `ledgerforge_runtime`, DML-only role, used by `ledgerforge-api`):  
     `postgresql://ledgerforge_runtime:<RUNTIME_PW>@ep-<id>-pooler.us-east-1.aws.neon.tech/neondb?sslmode=verify-full`
4. **Compatibility Notes:**
   - `PostgresConnectionResilience` automatically parses both URI and key-value formats, enforces TLS, caps `MaxPoolSize=15`, sets `Timeout >= 30s` (for Neon cold starts), and enables `NoResetOnClose=true` + `MaxAutoPrepare=0` on `-pooler.` hosts.
   - `PaySimImportService` uses session-level `pg_try_advisory_lock` (Dev/Test only) and requires the direct endpoint if ever run remotely.

---

## 6. Updated Cloud Cost Estimates (Verified 2026 Pricing)

*Free-tier grants: Neon Free = 100 CU-h/mo, 1 GB storage, 5 GB egress, 5-min auto-suspend ($0). Azure Container Apps Consumption = 180,000 vCPU-s, 360,000 GiB-s, 2M HTTP reqs/mo ($0). Log Analytics = 5 GB/mo free (hard-capped at 0.1 GB/day = ~3 GB/mo). GHCR public = $0. CloudAMQP LavinMQ Free = $0.*

| Profile | Sizing / State | ACA (`api` 0.5/1Gi + `ml` 0.75/1.5Gi) | ACA (`worker` 0.25/0.5Gi) | Neon PostgreSQL | Logs + GHCR + RMQ | **Monthly Total** |
|---|---|---|---|---|---|---|
| **Idle** | Live URL, 0 traffic, `deployWorker=false`, Neon auto-suspended | `$0.00` (0 replicas) | `$0.00` (not deployed) | `$0.00` (0 CU-h) | `$0.00` | **`$0.00 / mo`** |
| **Demonstration** | ~25 hrs/mo active `api` + ~10 hrs/mo `ml` (~72k vCPU-s, ~144k GiB-s < free grant); Neon ~20 CU-h (< 100 free) | `$0.00` | `$0.00` *(or `$0.00` if enabled <20h/mo for live demos)* | `$0.00` | `$0.00` | **`$0.00 / mo`** |
| **Moderate Traffic** | ~120 hrs/mo `api` + ~40 hrs/mo `ml` (~324k vCPU-s, ~648k GiB-s); Neon ~60 CU-h | `~$4.30` | `$0.00` | `$0.00` *(within 100 CU-h free)* | `$0.00` | **`~$4.30 / mo`** |

**Hidden Cost Risks Mitigated:**
- **Worker 24/7 trap:** Eliminated by `deployWorker=false` default. If you ever enable `deployWorker=true` for an interview, re-run with `deploy_worker=false` (or deactivate the worker revision) immediately afterward.
- **Readiness probe Neon wake-up:** Eliminated by moving DB check to `Startup` probe only.
- **Unbounded logs:** Capped at `0.1 GB/day` (~3 GB/mo < 5 GB free) in `platform.bicep`.
- **LLM API spend:** `MoneyAssistant__Enabled=false` and `Investigations__Enabled=false` in Bicep.

---

## 7. Exact Manual Steps Required From You (Before First Cloud Deploy)

1. **Review & approve Phase 1** on branch `feat/phase1-p0-deployment-blockers` (and approve proceeding to Phase 2 before deploying or merging PR #8).
2. **Provision Neon Free project** (`aws-us-east-1`, PG 16) and run `deploy/neon/bootstrap-roles.sql` on the direct endpoint.
3. **Configure Azure OIDC & Budget Alerts** (in Azure Portal / CLI):
   - Register providers: `Microsoft.App`, `Microsoft.OperationalInsights`.
   - Create Entra ID App Registration + federated credential for `repo:ChanduEsukula/ledgerforge:environment:azure-production` with `Contributor` on `rg-ledgerforge-demo`.
   - Create Azure Cost Management budget alerts at **$5.00** and **$10.00**.
4. **Configure GitHub Environment `azure-production` Secrets:**
   - `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`
   - `POSTGRES_MIGRATION_CONNECTION` (direct, `neondb_owner`), `POSTGRES_RUNTIME_CONNECTION` (pooled `-pooler`, `ledgerforge_runtime`)
   - `JWT_SIGNING_KEY` (`openssl rand -base64 48`), `ML_API_KEY` (`openssl rand -hex 32`)
   - *(Optional, only if toggling `deploy_worker=true`)*: `RABBITMQ_HOST`, `RABBITMQ_VHOST`, `RABBITMQ_USERNAME`, `RABBITMQ_PASSWORD` (CloudAMQP LavinMQ Free).

---

## 8. Phase 2 Readiness Assessment

**Ready to begin Phase 2 (P1 Integrity, ML Accuracy & Security Polish) immediately upon your approval.**

All P0 deployment blockers are resolved and locally verified with **744 automated tests passing (0 failures)** plus live production ML container inference and Bicep compilation. Completing Phase 2 (~8–9 hours) will eliminate the remaining visible frontend UI bugs, ML explainability/threshold inaccuracies, and Swagger/fetch security gaps so the first live Azure + Neon deployment is fully interview-ready for Stripe and Microsoft 2027–2028 roles.
