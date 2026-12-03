# LedgerForge v1.0.0 — Release Notes

**Release Tag:** `v1.0.0`  
**Verified Deployed Commit:** `4ab3ed32bf2b3f8cde035d2459af271cb42e7669`  
**Public Application URL:** https://ledgerforge-api.blackpond-2a103e3f.northcentralus.azurecontainerapps.io  
**CI Verification Run:** https://github.com/ChanduEsukula/ledgerforge/actions/runs/47222435845 (`success`)  
**Azure Deployment #7 Run:** https://github.com/ChanduEsukula/ledgerforge/actions/runs/47228765210 (`success` — Trivy scan, GHCR digest publish, secret preflight, Bicep deploy, live Neon migration gate, and HTTPS smoke verification)  
**Release Date:** 2026-12-03

> **Non-Commercial Educational Portfolio Disclaimer:** LedgerForge is an independent graduate student software and applied ML/AI engineering portfolio project. It uses 100% synthetic/fictional USD units and synthetic CardSim data, does not process real money or customer PII, and is not PCI-DSS or SOC 2 certified.

---

## Highlights

### 1. Financial Ledger & Distributed Reliability Core (.NET 10 + PostgreSQL 18)
- **Immutable Double-Entry Accounting:** Balanced debit/credit journals in integer minor units (`UsdMinorUnits`) enforced by domain invariants and PostgreSQL `BEFORE UPDATE OR DELETE` triggers (`ledger_reject_mutation()`), with compensating reversals and live journal inspection in the UI.
- **Concurrency & Idempotency:** Deterministic `SELECT ... FOR UPDATE` account locking (`AccountLocks.cs`), transaction-scoped `pg_advisory_xact_lock` idempotency with SHA-256 payload conflict detection (`409 Conflict`), and `REPEATABLE READ` trial-balance reconciliation.
- **Transactional Outbox & Durable Inbox:** Atomic outbox staging (`FOR UPDATE SKIP LOCKED`) and durable inbox deduplication, with opt-in worker deployment (`deployWorker=false` by default in cloud demo mode).

### 2. Advisory Fraud & Anomaly Intelligence (Python 3.13 + C# Embedded Baseline)
- **Synthetic CardSim Benchmark Pipeline:** Reproducible upstream CardSim generation, strict chronological splits (`N = 8,964` test split, `90` synthetic fraud positives), calibrated probabilities, validation-fold permutation importance, and per-model SHAP explainers.
- **Frozen Artifact Serving:** Pre-exported artifacts verified via SHA-256 manifest at startup (`0.05s` load, zero startup training) across HistGradientBoosting (`PR-AUC 0.754`, `ROC-AUC 0.995` on synthetic test split), Random Forest, Logistic Regression, PyTorch Tabular Autoencoder (`ROC-AUC 0.925`), Isolation Forest (`ROC-AUC 0.968`), and Statistical MAD.
- **Fail-Open Financial Safety:** Advisory ML scoring executes post-transaction and never blocks or reverses committed ledger transfers.

### 3. Premium Liquid-Glass Banking UI (React 19 + TypeScript)
- **Obsidian & Brushed Titanium Design System:** Unified frosted-glass workspace across all 15 routes with in-memory **Obsidian Dark** and **Alabaster Platinum Light** themes (zero `localStorage`/`sessionStorage` writes).
- **Streamlined Payments & Card Risk UX:** Symmetrical payment forms, single-focus emerald amount inputs, progressive disclosure for advanced CardSim risk signals, and non-overlapping 3D fraud-space inspection with accessible keyboard fallbacks.
- **Accessibility & Motion Discipline:** Keyboard-only `:focus-visible` rings (WCAG 2.2 AA), verified dark and light mode contrast, `prefers-reduced-motion` support, and workspace `Pause motion` toggle.

### 4. Cloud-Native Azure + Neon Deployment & Supply-Chain Hardening
- **Azure Container Apps (`northcentralus`):** `Microsoft.App/managedEnvironments@2026-07-01` (`WorkloadProfiles`, Consumption-only), scale-to-zero `ledgerforge-api` (`0–2` replicas) and internal-only `ledgerforge-ml` (`0–1` replicas, `external=false`), and manual `--migrate-only` job `ledgerforge-migrate`.
- **Fail-Closed CI/CD Gates:** Pinned `aquasecurity/trivy-action@ed142fd0673e97e23eac54620cfb913e5ce36c25` (`v0.36.0`), pre-deployment secret preflight (`deploy/azure/validate-deploy-secrets.py`), bounded migration safety gate (`deploy/azure/migration-gate.sh` with transient `Unknown` tolerance), and canonical post-deployment smoke verification (`deploy/azure/smoke-verify.py`).

---

## Verified Capabilities vs. Local & Disabled Boundaries

| Capability | Hosted Azure Demo (`northcentralus`) | Local Docker Compose / Dev |
|---|---|---|
| Ephemeral 15-min isolated demo sessions (`$1,000` fictional USD) | **Live** | **Live** |
| Double-entry transfers, deposits, reversals & journal inspection | **Live** (Neon PG 18.7) | **Live** (PostgreSQL 18) |
| Post-transaction advisory fraud scoring & SHAP intelligence | **Live** (`ledgerforge-ml` internal) | **Live** (local FastAPI ML on `:8001`) |
| Transactional outbox worker & RabbitMQ dispatch | **Disabled** (`deployWorker=false` for `$0/mo` target) | **Live** (`Banking.Worker` + RabbitMQ) |
| Hosted OpenAI LLM chat (`MoneyAssistant`, `Investigations`) | **Disabled** (`Enabled=false` to prevent unbounded spend; deterministic model-free evidence path remains active) | **Opt-in** via local API key |
| ML Metrics (`PR-AUC`, `ROC-AUC`, SHAP) | **Synthetic CardSim benchmark** (not real-world payment fraud rates) | **Synthetic CardSim benchmark** |

---

## Release Candidate Verification Summary (`753 / 753` Automated Tests Passed)

- **.NET Unit Tests:** `224 / 224` passed
- **.NET Architecture Tests:** `5 / 5` passed
- **.NET Integration Tests (Testcontainers PG 18 / RabbitMQ 3 / Redis 7):** `274 / 274` passed
- **Python ML Regression Tests (`pytest ml/tests`):** `144 / 144` passed
- **Playwright Frontend E2E Regression Suite:** `68 / 68` passed
- **Azure Deployment, Migration Gate, Secret Preflight & Smoke Verify Tests:** `38 / 38` passed
- **Frontend Visual Matrix:** `105 / 105` screenshots across 15 routes × 7 viewports (`0` horizontal overflows, `0` console/page/network errors)
- **Infrastructure & Containers:** `az bicep build` passed; `validate-offline.py` passed; production API, Worker & ML Docker builds succeeded
- **Security Scans:** `0` NuGet CVEs (8 projects); `0` npm production CVEs; `0` real secrets in redacted Gitleaks scan (68 commits; 2 documented benign false positives)

---

## Live Azure Deployment Evidence (Deployment #7 — 2026-12-03)

- **Resource Group / Region:** `rg-ledgerforge-prod` (`northcentralus`), `Microsoft.App/managedEnvironments@2026-07-01` (`WorkloadProfiles`, Consumption-only)
- **External API + SPA:** `ledgerforge-api` (`ledgerforge-api--0000001`, `Running`, `External: true`, `minReplicas: 0`, `maxReplicas: 2`, `ghcr.io/chanduesukula/ledgerforge-api@sha256:f7ccd4e4a823...`) — `/health/live`, `/health/ready`, and `/` verified `HTTP 200` with `X-Content-Type-Options: nosniff` and `X-Frame-Options: DENY`
- **Internal ML Service:** `ledgerforge-ml` (`ledgerforge-ml--0000001`, `Running`, `External: false` — internal ingress only, `minReplicas: 0`, `maxReplicas: 1`, `ghcr.io/chanduesukula/ledgerforge-ml@sha256:bb5b3324796e...`)
- **Migration Job:** `ledgerforge-migrate` (`Manual`, `Succeeded`)
- **Disabled Hosted Services:** `deployWorker=false`, `MoneyAssistant__Enabled=false`, `Investigations__Enabled=false`, `Database__ApplyMigrationsOnStartup=false`

---

## Known Limitations

- **Hosting Cost Disclosure:** Consumption scale-to-zero (`minReplicas: 0`), Neon Free PostgreSQL, `0.1 GB/day` Log Analytics capping, and disabled worker/LLM services are configured to target minimal/free-tier hosting, **not a guarantee of `$0.00` billing** (actual invoice/billing totals are not verified by automated scripts; protected by `$10/mo` budget alerts and Azure for Students Spending Limit = ON).
- Unfixed upstream Debian 13.8 OS advisories in `python:3.13-slim` remain tracked via Trivy (`--ignore-unfixed`) until Debian releases patched packages; `0` fixable CRITICAL/HIGH CVEs exist.
- `X-Content-Type-Options: nosniff` and `X-Frame-Options: DENY` are verified on API/SPA responses; a `Content-Security-Policy` header is not currently emitted.
- Cold-start latency after scale-to-zero (Neon auto-suspend + ACA cold start) is typically `2–6s` on the first request.
- Measured animation frame rate in headless software-rendered Chromium averaged `21 fps` idle (`3` long frames over `1.2s`) and `20 fps` under concurrent local build load; users can reduce motion at any time via `Pause motion` or OS `prefers-reduced-motion`.
