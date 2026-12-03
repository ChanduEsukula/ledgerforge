# LedgerForge — Financial Infrastructure, Double-Entry Ledger & Applied ML Platform

**LedgerForge** is a production-styled financial infrastructure and applied ML/AI engineering portfolio project built with **.NET 10 (C#)**, **PostgreSQL 18 (Neon Serverless)**, **Python 3.13 (FastAPI / scikit-learn / PyTorch / SHAP)**, **React 19 + TypeScript**, and **Azure Container Apps (Bicep IaC + GitHub Actions OIDC)**.

> **Educational Portfolio Notice:** LedgerForge is a non-commercial graduate student engineering project using 100% synthetic/fictional data. It does not process real money or real customer PII.

---

## Core Engineering Capabilities

- **Double-Entry Accounting & Immutability:** Balanced debit/credit journals in integer minor units (`UsdMinorUnits`) enforced by domain invariants and PostgreSQL `BEFORE UPDATE OR DELETE` triggers, with explicit compensating reversals and live debit/credit journal inspection in the UI.
- **Concurrency & Idempotency:** Deterministic `SELECT ... FOR UPDATE` account locking (`AccountLocks.cs`) to eliminate AB/BA deadlocks, transaction-scoped `pg_advisory_xact_lock` idempotency (`IdempotencyLocks.cs`) with SHA-256 payload conflict detection (`409 Conflict`), and `REPEATABLE READ` trial-balance reconciliation snapshots.
- **Transactional Outbox & Durable Inbox:** Atomic outbox staging with `FOR UPDATE SKIP LOCKED` lease fencing and durable inbox `(ConsumerName, MessageId)` deduplication — plus opt-in worker deployment (`deployWorker=false` by default) to preserve `$0/mo` serverless free tiers without weakening core ledger guarantees.
- **Advisory Fraud & Anomaly ML:** Embedded in-process C# HistGradientBoosting + Platt sigmoid evaluator (`cardsim_hgb_baseline_sigmoid_v1.json`) plus an internal Python 3.13 FastAPI ML microservice (HGB, Random Forest, Logistic Regression, PyTorch Tabular Autoencoder, Isolation Forest, Statistical MAD) with validation-fold permutation importance, per-model SHAP explainers, calibrated thresholds, and SHA-256 manifest verification at startup (`0.05s` load, zero startup training).
- **Cloud-Native Azure + Neon Architecture:** Azure Container Apps (Consumption, `northcentralus`, scale-to-zero), Neon Serverless PostgreSQL 18.7 (pooled `-pooler` runtime DML role + direct DDL migration job), GHCR digest-pinned containers, pre-publish Trivy CVE scanning, GitHub OIDC federation via User-Assigned Managed Identity, and Log Analytics capped under the 5 GB/month free grant.

---

## Architecture & Documentation

| Document | Purpose |
|---|---|
| [`docs/SYSTEM_DESIGN.md`](docs/SYSTEM_DESIGN.md) | End-to-end architecture, Clean Architecture boundaries, financial invariants, ML serving & trust boundaries |
| [`docs/NEON_SETUP_GUIDE.md`](docs/NEON_SETUP_GUIDE.md) | Neon PostgreSQL 18 provisioning, least-privilege DML role bootstrap, pooled vs. direct URIs, cold-start & auto-suspend checks |
| [`docs/LIVE_NEON_VERIFICATION_REPORT.md`](docs/LIVE_NEON_VERIFICATION_REPORT.md) | Actual live Neon PostgreSQL 18.7 verification results, concurrency/immutability proofs, cold-start timings & limitations |
| [`docs/AZURE_DEPLOYMENT_GUIDE.md`](docs/AZURE_DEPLOYMENT_GUIDE.md) | Azure Container Apps (`northcentralus`) Bicep deployment, Managed Identity OIDC setup, cost estimates, smoke tests & rollback |
| [`docs/AZURE_DEPLOYMENT_CHECKPOINT.md`](docs/AZURE_DEPLOYMENT_CHECKPOINT.md) | Live Azure Container Apps deployment verification, security scan ledger, OIDC & cost controls |
| [`docs/PREMIUM_UI_DESIGN_SYSTEM.md`](docs/PREMIUM_UI_DESIGN_SYSTEM.md) | Obsidian & Brushed Titanium liquid-glass UI design system, dual-theme contrast verification, and 7-viewport × 15-route QA matrix |
| [`docs/SECURITY_MODEL.md`](docs/SECURITY_MODEL.md) | Threat model, JWT/OIDC auth boundaries, secret preflight validation, and fail-closed controls |
| [`docs/INTERVIEW_GUIDE.md`](docs/INTERVIEW_GUIDE.md) | 32 Stripe & Microsoft technical interview Q&As with evidence-based answers and live demo commands |
| [`docs/RELEASE_NOTES_v1.0.0.md`](docs/RELEASE_NOTES_v1.0.0.md) | Public `v1.0.0` release notes, verification ledger, live vs. local vs. disabled hosted capabilities, and known limitations |
| [`deploy/neon/bootstrap-roles.sql`](deploy/neon/bootstrap-roles.sql) | Least-privilege `ledgerforge_runtime` PostgreSQL DML role bootstrap script |

---

## Fresh-Clone Local Quickstart

### Prerequisites
- [.NET 10 SDK](https://dotnet.microsoft.com/) (`10.0+`)
- [Node.js 22+](https://nodejs.org/)
- [Python 3.11–3.13](https://www.python.org/)
- [Docker Desktop](https://www.docker.com/products/docker-desktop/) (for PostgreSQL, RabbitMQ, Testcontainers & Playwright)

### 1. Run with Docker Compose (Single-Origin API + React SPA + PostgreSQL + RabbitMQ)
```bash
export JWT_SIGNING_KEY="$(openssl rand -base64 48)"
docker compose -f docker-compose.yml -f frontend/compose.demo.yml up --build
```
Open `http://127.0.0.1:5000` and click **Launch Interactive Demo** (ephemeral 15-minute isolated demo session with fictional USD balances).

### 2. Run the Python ML Intelligence Service Locally (Optional)
```bash
python3 -m pip install -e ./ml
python3 ml/scripts/train_and_export_artifacts.py
LEDGERFORGE_ML_ENV=development uvicorn ledgerforge_ml.service.main:app --app-dir ml/src --host 127.0.0.1 --port 8001
```

### 3. Run All Automated Verification Suites
```bash
# .NET Unit, Architecture & Testcontainers Integration Tests (requires Docker)
dotnet test Banking.sln

# Python ML Suite (144 tests: leakage, calibration, SHAP, tamper resistance)
python3 -m pytest ml/tests -q

# Frontend Typecheck, Production Build & Playwright E2E (requires Docker)
cd frontend && npm ci && npm run build && npx playwright test

# Azure Bicep Compilation, Offline Policy & Deployment Gate Tests (38 tests)
az bicep build --file infra/azure/main.bicep --stdout > /dev/null
python3 deploy/azure/validate-offline.py
python3 -m unittest deploy/azure/test-migration-gate.py deploy/azure/test-deploy-azure-demo.py deploy/azure/test-validate-deploy-secrets.py deploy/azure/test-smoke-verify.py -v
```

---

## Verification Status & Engineering Limitations

| Scope | Status | Details |
|---|---|---|
| **Local Automated Verification (v1.0.0 RC)** | **Verified (`753 / 753` passed)** | 224 .NET unit, 5 architecture, 274 Testcontainers PG 18/RMQ 3/Redis 7 integration, 144 Python ML, 68 Playwright E2E, 38 Azure deployment/migration/secret/smoke tests; API, Worker & ML Docker builds; `az bicep build`; 105-screenshot 7-viewport × 15-route matrix (`0` overflows); 0 NuGet/npm CVEs; 0 real secrets in redacted Gitleaks scan. |
| **Live Neon PostgreSQL 18.7 Verification** | **Verified (2026-12-01)** | 18/18 live migrations, TLS 1.3 `verify-full`, least-privilege `ledgerforge_runtime` DML role, `REPEATABLE READ` + `pg_advisory_xact_lock` on `-pooler`, 5× concurrent transfers (`$0` discrepancy), `409` idempotency conflict, `ledger_reject_mutation()` immutability, 5-min auto-suspend + `1.84s` cold / `0.29s` warm readiness ([`docs/LIVE_NEON_VERIFICATION_REPORT.md`](docs/LIVE_NEON_VERIFICATION_REPORT.md)). |
| **Live Azure Container Apps (`northcentralus`)** | **Live & Verified (2026-12-03)** | WorkloadProfiles Consumption environment (`ledgerforge-environment`), `ledgerforge-api` (external, `0–2` replicas, `/health/live`, `/health/ready`, `/` → `200 OK` with `nosniff` + `DENY`), internal-only `ledgerforge-ml` (`0–1` replicas, `external=false`), manual migration job `ledgerforge-migrate`, Log Analytics capped at `0.1 GB/day`, `deployWorker=false`, public GHCR digest-pinned images, OIDC federated identity ([`docs/AZURE_DEPLOYMENT_CHECKPOINT.md`](docs/AZURE_DEPLOYMENT_CHECKPOINT.md)). |

**Explicit Limitations:**
- LedgerForge is a non-commercial educational portfolio project using synthetic/fictional USD units. It is **not** PCI-DSS/SOC2 certified and does **not** process real money or real payment rails.
- Optional background worker (`deployWorker=false`) and OpenAI LLM endpoints (`MoneyAssistant__Enabled=false`, `Investigations__Enabled=false`) are disabled by default in public cloud demo mode to prevent idle billing and uncontrolled API spend. When the worker is disabled, `outbox_messages` rows are not published to RabbitMQ, and expired demo-owned pending outbox rows are bounded via structured JSONB pruning.
- `$0.00/mo` idle/demo hosting is a FinOps target within current Azure and Neon free grants, **not a guarantee** — always configure Azure Cost Management budget alerts.

---

## Cloud Hosting Summary (Target `$0.00/mo` Idle & Demo)

| Component | Cloud Service | Scaling / Cap | Idle / Demo Est. |
|---|---|---|---|
| **API + React SPA** | Azure Container Apps (`ledgerforge-api`, `0.5 vCPU / 1 GiB`) | `minReplicas: 0`, `maxReplicas: 2` | `$0.00 / mo` |
| **Python ML Service** | Azure Container Apps (`ledgerforge-ml`, internal, `0.75 vCPU / 1.5 GiB`) | `minReplicas: 0`, `maxReplicas: 1` | `$0.00 / mo` |
| **Database** | Neon PostgreSQL 18 Free (`aws-us-east-1`) | 5-min auto-suspend, 100 CU-h/mo, 1 GB | `$0.00 / mo` |
| **Migrations** | Azure Container Apps Manual Job (`ledgerforge-migrate`) | One-shot `--migrate-only` on deploy | `$0.00 / mo` |
| **Worker & RabbitMQ** | Optional (`deployWorker=false` default; CloudAMQP LavinMQ Free for live demos) | Off between demos | `$0.00 / mo` |
| **Logs & Registry** | Azure Log Analytics (`0.1 GB/day` cap < 5 GB free) + GHCR (`ghcr.io`) | Hard-capped | `$0.00 / mo` |

*See [`docs/AZURE_DEPLOYMENT_GUIDE.md`](docs/AZURE_DEPLOYMENT_GUIDE.md) for moderate-traffic estimates (`~$3.30–$5.00/mo`) and FinOps budget alert setup.*

---

## Licensing & Portfolio Disclaimer

- **License:** LedgerForge's original source code is licensed under the **[MIT License](LICENSE)** (`Copyright (c) 2026 Chandu Esukula`).
- **Third-Party Licenses & Provenance:** The MIT License does **not** override third-party dependency, generator, or asset licenses. See **[`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md)** for full attribution details, including the test-only `FluentAssertions 8.10.0` dependency (Xceed Community License for Non-Commercial Use) and the U.S. Government Public Domain CardSim synthetic generator.
- **Graduate Student Portfolio Disclaimer:** LedgerForge is an independent, non-commercial graduate student software and AI/ML engineering portfolio project. It is **not** a commercial bank, regulated financial institution, or production payment processor; it uses exclusively synthetic/fictional data and has not undergone PCI DSS, SOC 2, or external penetration-testing certification.
