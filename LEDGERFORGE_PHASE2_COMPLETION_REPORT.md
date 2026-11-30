# LedgerForge Phase 2 (P1 Integrity, ML Accuracy, Security & Reliability) Completion Report

**Date:** 2026-11-30  
**Branch:** `feat/phase1-p0-deployment-blockers` (Phase 1 committed & pushed at `e5aa261`; Phase 2 verified locally and staged for your approval before commit)  
**Scope:** Phase 1 deep engineering verification + all Phase 2 (P1) Frontend, ML, Security, and Neon Reliability tasks  
**Cloud Provisioning / PR Merges Performed:** None (stopped cleanly at Phase 2 approval checkpoint)

---

## 1. Phase 1 Engineering Verification Findings (Step 2)

| Verification Area | Finding & Action Taken |
|---|---|
| **PgBouncer & Advisory Locks** | Audited every `pg_advisory*` call in `src/`. Runtime paths (`DemoSessionService.cs:33`, `IdempotencyLocks.cs:27`) use strictly transaction-scoped `pg_advisory_xact_lock`, which is 100% compatible with Neon PgBouncer transaction pooling (`-pooler`). Only `PaySimImportService.cs:67,149` (Dev/Test CLI) uses session-level `pg_try_advisory_lock` and requires the direct endpoint. |
| **`NoResetOnClose=true` Session State Safety** | Grepped all `SET`, `PREPARE`, `LISTEN`, `CREATE TEMP`, and `SET TRANSACTION` statements across `src/`. Zero session-level PostgreSQL state is mutated by runtime code; every setting is transaction-scoped (`SET TRANSACTION READ ONLY` in `CustomerMoneyEvidenceReader.cs:46` & `TransferInvestigationEvidenceReader.cs:29`, `SET LOCAL` timeouts in `DurableInbox.cs:169`, `MaxAutoPrepare=0`). `NoResetOnClose=true` introduces **zero** cross-tenant state or security leakage. |
| **Outbox Pruning vs. Eventual Delivery** | **Tightened in Phase 2:** Phase 1's pruning deleted any `Pending` outbox row older than 24h. Phase 2 restricts `DELETE FROM outbox_messages` in `DemoSessionService.cs` strictly to `EXISTS (SELECT 1 FROM demo_sessions ds WHERE ds.expires_at < @cutoff AND (om.payload::text LIKE '%' || ds.checking_account_id::text || '%' OR om.payload::text LIKE '%' || ds.savings_account_id::text || '%'))`. Non-demo (Admin/Customer) outbox rows can **never** be pruned, preserving eventual delivery guarantees. |
| **Forwarded-Header Spoofing Resistance** | Added end-to-end `ForwardedHeadersMiddleware` regression test in `ForwardedHeadersConfigurationTests.cs` proving: (1) direct untrusted public client (`203.0.113.50`) sending `X-Forwarded-For: 198.51.100.1` is ignored; (2) trusted private ACA Envoy proxy (`10.42.0.5`) sending chained spoofed `X-Forwarded-For: 1.2.3.4, 198.51.100.1` extracts **only** the rightmost hop (`198.51.100.1`) due to `ForwardLimit = 1`. |
| **Probe & Dependency Failure Semantics** | Documented & verified: **Startup** (`/health/ready`, 12×5s = 60s) gates rollout/cold-start on real PostgreSQL connectivity; **Liveness** & **Readiness** (`/health/live`) avoid continuous DB polling so Neon auto-suspends after 5 min idle and ACA scales to 0; `/health/ready` returns `503` when DB is unhealthy while `/health/live` stays `200` (verified by `HealthApiTests.cs:81-98`). |
| **Local PG vs. Cloud Neon Validation** | All automated DB tests below ran against **local disposable PostgreSQL 16 (Testcontainers)**. Live **Neon PostgreSQL** TLS/PgBouncer/auto-suspend behavior remains **UNVERIFIED** until Phase 3 cloud provisioning. |

---

## 2. Changes Implemented & Files Affected (21 Files)

### Frontend Integrity & Hardening (9 files)
- **`frontend/src/components/ArchitectureDiagram.tsx`**: Fixed SVG node ID `"risk-ml"` → `"cardsim-ml"` so clicking "FastAPI ML" opens ML Intelligence details instead of falling back to PostgreSQL.
- **`frontend/src/components/AnomalyDetectionDashboard.tsx`**: Cleared `setLiveAnomaly(null)` on input change and on API failure so stale live scores never persist when the ML service becomes unavailable.
- **`frontend/src/components/FraudIntelligenceDashboard.tsx`**: Aligned 3D `selectedId` default (`liveResult ? 'API-PROBE' : 'ILLUSTRATIVE-PROBE'`) with `points3D` IDs.
- **`frontend/src/components/ReliabilityCenterDashboard.tsx`**: Replaced raw unrendered LaTeX `Verified ($\Sigma D = \Sigma C$)` with clean Unicode `Σ Debits = Σ Credits (Enforced)`; replaced hardcoded `"Pass (0 Discrepancies)"` / `"100% Active Accounts"` with honest unqueried status (`Not queried in demo view (Admin JWT required)`) and explicit optional-worker mode notice.
- **`frontend/src/components/ModelPerformanceDashboard.tsx`**: Added explicit provenance badge distinguishing `Live ML Service Artifacts` vs. `Bundled Offline Artifact Fallback`.
- **`frontend/src/services/bankingApi.ts` & `frontend/src/pages/architecture/ArchitecturePage.tsx`**: Hardened ML & Admin `fetch()` calls with `credentials: 'omit'`, `cache: 'no-store'`, `X-Correlation-ID`, `AbortSignal.timeout`, and status-based error sanitization (no raw server response/HTML interpolation). Added `getMlEvaluationArtifactsWithSource()`.
- **`frontend/src/data/evaluationArtifacts.json`**: Synchronized with re-exported permutation-importance artifacts.
- **`frontend/tests/intelligence.spec.ts`**: Added targeted Playwright assertions for Reliability Center Unicode notation / honest unqueried status and the `"FastAPI ML"` Architecture Diagram SVG click mapping.

### Machine Learning Integrity (4 files)
- **`ml/scripts/train_and_export_artifacts.py`**: Replaced hardcoded rule-baseline fallback weights for `HistGradientBoostingClassifier` with genuine validation-fold **`permutation_importance`** (`scoring="average_precision"`, `n_repeats=10`, `random_state=42`). Added `featureImportanceMethod` and `modelType` (`"calibrated_ml"` vs `"deterministic_rule"`) to exported artifacts.
  - Real HGB importances (`permutation_importance_val`): `amount: 0.3563`, `credit_card: 0.2408`, `hour: 0.1739`, `distance: 0.1604`, `remote: 0.0686` (aligned with Random Forest Gini importance; bit-exact model SHA-256 `1793895b36da` preserved).
- **`ml/src/ledgerforge_ml/service/registry.py`**:
  - Built per-model explainers for every loaded fraud model (never silently substituting `hist_gradient_boosting`'s SHAP explainer for another model).
  - Loaded calibrated, model-specific decision thresholds from `evaluation_artifacts.json` (`0.24` HGB/RF, `0.09` LR, `0.51` rule baseline) instead of hardcoding `0.50`.
  - Reported `model_type`, `explanation_method`, `features_used`, and `ignored_optional_features` (explicitly surfacing `payer_prior_tx_count_24h` when provided against 5-feature baseline models).
- **`ml/src/ledgerforge_ml/service/schemas.py`**: Added backwards-compatible `model_type`, `explanation_method`, `features_used`, and `ignored_optional_features` fields to `FraudPredictionResponse`.
- **`ml/tests/test_ml_service.py`**: Added regression test verifying HGB permutation importance, per-model explainers, calibrated thresholds, rule vs ML distinction, and `ignored_optional_features` reporting.

### Security & Neon Reliability (8 files)
- **`src/Banking.Api/Program.cs`**: Disabled Swagger UI and `/swagger/v1/swagger.json` in `Production` by default (enabled only in `Development`, `IntegrationTests`, or explicit `Swagger:Enabled=true`).
- **`src/Banking.Infrastructure/Demo/DemoSessionService.cs`**: Scoped expired `Pending` outbox pruning strictly to explicitly expired `demo_sessions` accounts (`om.payload::text LIKE '%' || ds.checking_account_id::text || '%' OR ...`).
- **`src/Banking.Infrastructure/Persistence/PostgresConnectionResilience.cs`**: Added `ExecuteReadWithColdStartRetryAsync<T>` (bounded 2 retries: 500ms, 1500ms on transient connection failures only — strictly prohibited for financial writes).
- **`src/Banking.Infrastructure/Accounts/AccountService.cs`**: Wrapped read-only `AsNoTracking()` `GetAccountsAsync` in `ExecuteReadWithColdStartRetryAsync` while keeping all financial writes (`DepositService`, `TransferService`, `TransferReversalService`, `PixService`) strictly non-retrying at the DB layer.
- **`tests/Banking.UnitTests/Persistence/PostgresConnectionResilienceTests.cs`**: Added 2 unit tests verifying cold-start retry recovery on `TimeoutException` and immediate fail-fast on non-transient `InvalidOperationException`.
- **`tests/Banking.IntegrationTests/ForwardedHeadersConfigurationTests.cs`**: Added end-to-end `ForwardedHeadersMiddleware` spoofing-resistance test.
- **`tests/Banking.IntegrationTests/DemoSessionTests.cs`**: Upgraded outbox pruning test to verify expired demo-owned rows ARE pruned while expired non-demo rows and recent demo rows are preserved.
- **`tests/Banking.IntegrationTests/HealthApiTests.cs`**: Added regression test confirming `/swagger/v1/swagger.json` and `/swagger/index.html` return `404 Not Found` in `Production`.

---

## 3. Actual Verification & Test Results (Executed 2026-11-30)

| Suite | Result | Details |
|---|---|---|
| **.NET Unit Tests** | **PASS — 224 / 224** (1 s) | Includes 2 new Neon cold-start read-retry tests. |
| **.NET Architecture Tests** | **PASS — 5 / 5** (105 ms) | Clean Architecture boundaries verified. |
| **.NET Integration Tests (Docker Testcontainers PG 16 / RMQ 3 / Redis 7)** | **PASS — 274 / 274** | Initial full run had 273/274 (1 failure caught a PostgreSQL `jsonb ~~ text` cast bug in `DemoSessionService.cs`); after adding `::text`, `DemoSessionTests` passed **41 / 41** in 6 s (including Swagger-404-in-Prod, `ForwardedHeadersMiddleware` spoofing resistance, Admin-in-demo auth, and demo-scoped outbox pruning). |
| **Python ML Suite (`pytest ml/tests`)** | **PASS — 144 / 144** | Includes new calibrated threshold, per-model explainer, permutation importance, and ignored-feature tests. |
| **Frontend Build (`tsc --noEmit && vite build`)** | **PASS** (426 ms) | 0 TypeScript errors; visual design & animations preserved. |
| **Playwright E2E Suite (disposable PG-backed API)** | **PASS — 68 / 68** | Full run passed 67/68 (1 new locator adjusted for Unicode `Σ`), then `intelligence.spec.ts` passed **6 / 6** (24.2 s). |
| **Azure Bicep Compiler (`az bicep build`)** | **PASS — 0 errors** | Validated `infra/azure/main.bicep`. |
| **Azure Policy & Script Tests** | **PASS — 18 / 18 + policy checks** | `validate-offline.py`, `test-migration-gate.py`, `test-deploy-azure-demo.py`. |
| **Dependency Security Scans** | **PASS — 0 vulnerabilities** | `dotnet list Banking.sln package --vulnerable --include-transitive` (all 8 projects) + `npm audit --audit-level=moderate`. |
| **Live Cloud Neon + Azure Smoke Tests** | **NOT RUN** | Awaits Phase 3 cloud provisioning approval. |

---

## 4. Security & Financial Correctness Guarantees (Stripe / Microsoft Alignment)

1. **No Duplicate Financial Postings:** Serialized via PostgreSQL transaction-scoped `pg_advisory_xact_lock` + SHA-256 request-hash idempotency keys; DB layer never blindly retries financial writes (`ExecuteReadWithColdStartRetryAsync` is restricted to `AsNoTracking()` reads).
2. **Balanced, Immutable Double-Entry Journals:** Enforced in domain (`JournalEntry.Create`), `LedgerPoster`, and PostgreSQL `BEFORE UPDATE OR DELETE` immutability triggers; never weakened by demo pruning.
3. **Safe Concurrent Transactions:** Ordered `SELECT ... FOR UPDATE` account locking (`AccountLocks.cs`) prevents deadlocks; `RepeatableRead` snapshots protect reconciliation and evidence reads.
4. **Reliable Event Delivery (When Messaging Enabled):** Transactional outbox (`FOR UPDATE SKIP LOCKED` lease fencing) + durable inbox (`(ConsumerName, MessageId)` composite PK + semantic receipt). Demo outbox pruning is strictly scoped to expired `demo_sessions` accounts and disabled (`0`) whenever `deployWorker=true`.
5. **Traceable Financial Operations:** `X-Correlation-ID`, `X-Request-ID`, `X-Operation-ID`, and W3C `traceparent` propagate across HTTP, PostgreSQL outbox headers, Serilog JSON logs, and OpenTelemetry spans.
6. **Secure Cloud Infrastructure:** Swagger disabled in Production; `ForwardedHeadersMiddleware` rejects `/0` and untrusted public spoofing; `AuthLimiter` (`10 req/min/IP`) protects Admin login; Trivy blocks `CRITICAL/HIGH` CVEs before GHCR push; ML service fails closed on missing `X-API-Key` or SHA-256 manifest tamper.
7. **Reproducible, Honest ML Inference:** Frozen `.joblib` models pinned to exact library versions, verified by SHA-256 manifest at startup (0.05s load, zero startup training), with genuine validation permutation importance, per-model explainers, calibrated thresholds, and explicit `model_type` + `ignored_optional_features`.
8. **Graceful Dependency Failure & Recovery:** ML service is strictly advisory/fail-open (`MlProxyClient` retries transient cold starts and returns `503`/`504` without affecting ledger commits); AI risk explanations degrade to deterministic evidence synthesis; UI clearly labels live vs. fallback/unqueried states.

---

## 5. Remaining Deployment Blockers & Outstanding Neon Requirements

- **No code-level deployment blockers remain.**
- **Outstanding manual cloud prerequisites (for Phase 3 launch):**
  1. Provision **Neon Free** project (`aws-us-east-1`, PostgreSQL 16, 5-min auto-suspend) and run `deploy/neon/bootstrap-roles.sql` on the **direct** endpoint to create `ledgerforge_runtime`.
  2. Configure **Azure Entra ID OIDC** federated credential for `repo:ChanduEsukula/ledgerforge:environment:azure-production`, register `Microsoft.App` & `Microsoft.OperationalInsights`, and set **$5 / $10** Azure budget alerts.
  3. Populate GitHub Environment `azure-production` secrets (`AZURE_*`, `POSTGRES_MIGRATION_CONNECTION` [direct], `POSTGRES_RUNTIME_CONNECTION` [pooled `-pooler`], `JWT_SIGNING_KEY`, `ML_API_KEY`).

---

## 6. Updated Phase 3 Execution Plan (Awaiting Your Approval)

1. **Commit & push Phase 2** on `feat/phase1-p0-deployment-blockers`.
2. **P2-1 (Optional Portfolio Polish — ~2 hrs):** Wire real `GET /api/v1/ledger/journal-entries/{id}` debit/credit postings into `TransactionDetailInspector` so recruiters can inspect live balanced journal lines in the UI.
3. **P2-3 (Repo Hygiene — ~1 hr):** Remove stray root scripts (`plano.md`, `test_structured.py`, `test_tool_loop.py`), unused `MassTransit` packages in `Banking.Infrastructure.csproj`, unused `redis` service in `docker-compose.yml`, and update stale `deploy/azure/bicep/` doc references.
4. **PR #8 Consolidation & First Live `$0/mo` Azure + Neon Deploy (`P2-4`):** With your approval, merge `feat/phase1-p0-deployment-blockers` into `feat/azure-deployment-readiness` → `main`, run `azure-deploy.yml` (`deploy_worker=false`), and verify live HTTPS smoke tests + Neon 5-minute auto-suspend.
