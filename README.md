# LedgerForge — Financial Infrastructure, Double-Entry Ledger & Applied ML Platform

<p align="center">
  <strong>Production-styled financial ledger, distributed reliability engine, and fail-open advisory fraud ML platform.</strong><br/>
  Built with <strong>.NET 10 (C#)</strong>, <strong>PostgreSQL 18 (Neon Serverless)</strong>, <strong>Python 3.13 (FastAPI / PyTorch / SHAP)</strong>, <strong>React 19 + TypeScript</strong>, and <strong>Azure Container Apps (Bicep + OIDC)</strong>.
</p>

<p align="center">
  <a href="https://ledgerforge-api.blackpond-2a103e3f.northcentralus.azurecontainerapps.io"><strong>Live Interactive Demo (Azure)</strong></a> ·
  <a href="https://github.com/ChanduEsukula/ledgerforge/releases/tag/v1.0.0"><strong>v1.0.0 Release</strong></a> ·
  <a href="docs/SYSTEM_DESIGN.md"><strong>System Design</strong></a> ·
  <a href="docs/INTERVIEW_GUIDE.md"><strong>Engineering Q&amp;A</strong></a>
</p>

<p align="center">
  <img src="docs/screenshots/01-landing-hero.jpg" alt="LedgerForge Landing — 3D Transaction Core Hero" width="100%" />
</p>

> **Educational Portfolio Notice:** LedgerForge is a non-commercial graduate student engineering portfolio project using **100% synthetic/fictional USD units** and **synthetic CardSim ML benchmarks**. It does not process real money or real customer PII and is not PCI-DSS/SOC 2 certified. *(Live demo scales to zero when idle — allow `3–5s` on first load.)*

---

## Interface & Capabilities Showcase

| Liquid-Glass Banking Overview (Obsidian Dark & Platinum Light) | Double-Entry Simulated Transfers & Deposits |
| :---: | :---: |
| ![Banking Overview](docs/screenshots/02-banking-overview.jpg) | ![Payments Transfer](docs/screenshots/03-payments-transfer.jpg) |

| Fraud Intelligence — 3D Risk Space, SHAP & Calibrated Benchmarks | Live Deployment Highlights (`v1.0.0`) |
| :---: | :--- |
| ![Fraud Intelligence](docs/screenshots/04-fraud-intelligence.jpg) | • **15 interactive routes** (Banking, Payments, Risk AI, Fraud 3D, PyTorch Anomaly Detection, Model Performance, Reliability Center, Failure Lab, Architecture)<br/>• **Ephemeral 15-min demo sandboxes** provisioned on demand with `$1,000` fictional USD<br/>• **Dual themes** (`Obsidian Dark` & `Platinum Light`) with zero `localStorage` writes<br/>• **753 / 753 automated tests** passing across `.NET`, `Testcontainers`, `pytest`, `Playwright`, and Azure deployment gates |

---

## System Architecture

```mermaid
flowchart LR
    User["Browser / Client<br/>React 19 + TypeScript + ECharts + Three.js"]
    API["Azure Container Apps (External)<br/>ledgerforge-api (.NET 10)<br/>Scale-to-Zero: 0–2 replicas"]
    ML["Azure Container Apps (Internal-Only)<br/>ledgerforge-ml (Python 3.13 / FastAPI)<br/>PyTorch + HGB + SHAP · 0–1 replicas"]
    Neon[("Neon Serverless PostgreSQL 18<br/>Pooled Runtime DML Role<br/>Immutable Double-Entry Ledger")]
    Migrate["ACA Manual Job<br/>ledgerforge-migrate<br/>Direct DDL · Fail-Closed Gate"]
    CI["GitHub Actions (OIDC)<br/>Trivy + Secret Preflight + Smoke Verify"]
    GHCR["GHCR<br/>Digest-Pinned Containers"]

    User -->|"HTTPS + JWT + Idempotency-Key"| API
    API -->|"SELECT FOR UPDATE + Advisory Locks"| Neon
    API -->|"Internal HTTPS · Fail-Open Scoring"| ML
    CI -->|"Build, Scan & Publish"| GHCR
    CI -->|"Bicep Deploy (WorkloadProfiles)"| API
    CI -->|"Run --migrate-only First"| Migrate
    Migrate -->|"Direct SSL verify-full"| Neon
```

---

## What Engineering Problems LedgerForge Solves

1. **Immutable Double-Entry Accounting & Deadlock-Free Concurrency (`.NET 10` + `PostgreSQL 18`)**
   - Every transfer and deposit records balanced debit/credit journals in integer minor units (`UsdMinorUnits`), enforced by domain invariants and PostgreSQL `BEFORE UPDATE OR DELETE` immutability triggers (`ledger_reject_mutation()`), with explicit compensating reversals and live journal inspection in the UI.
   - Deterministic account-ID ordering with `SELECT ... FOR UPDATE` (`AccountLocks.cs`) eliminates AB/BA deadlocks; transaction-scoped `pg_advisory_xact_lock` idempotency (`IdempotencyLocks.cs`) enforces SHA-256 payload conflict detection (`409 Conflict`); `REPEATABLE READ` snapshots guarantee consistent trial-balance reconciliation.
2. **Fail-Open Advisory Fraud & Anomaly ML (`Python 3.13` + `FastAPI` + `PyTorch` + `SHAP`)**
   - Post-transaction fraud scoring (`HistGradientBoosting` + Platt sigmoid calibration, `PR-AUC 0.754` / `ROC-AUC 0.995` on the synthetic CardSim test split `N = 8,964`) and unsupervised anomaly detection (`PyTorch Tabular Autoencoder` `ROC-AUC 0.925` vs. `Isolation Forest` `ROC-AUC 0.968`) run **strictly after** ledger commit — ML latency or downtime never blocks or reverses a settled payment.
   - Frozen artifacts are verified via SHA-256 manifest at startup (`0.05s` load, zero startup training) with per-model SHAP explainers and validation-fold permutation importance.
3. **Cloud-Native Delivery, Supply-Chain Security & Scale-to-Zero (`Azure Container Apps` + `Bicep` + `GitHub OIDC`)**
   - Passwordless GitHub OIDC deployment via User-Assigned Managed Identity (`environment:azure-production` manual approval gate), pre-deploy secret preflight validation (`validate-deploy-secrets.py`), bounded migration safety gate (`migration-gate.sh`), SHA-pinned Trivy container scanning, digest-pinned GHCR images, and canonical post-deploy HTTPS smoke verification (`smoke-verify.py`).
   - Minimal 6-resource Azure footprint in `northcentralus` (Consumption-only `WorkloadProfiles`, `minReplicas: 0`, internal-only ML ingress, Log Analytics capped at `0.1 GB/day`).

---

## Tech Stack

| Layer | Technologies |
|---|---|
| **Backend & Financial Core** | `.NET 10` (`C#`), Clean Architecture, EF Core / Npgsql, PostgreSQL 18 triggers & advisory locks, Transactional Outbox (`FOR UPDATE SKIP LOCKED`) & Durable Inbox |
| **Applied ML & Explainability** | `Python 3.13`, `FastAPI`, `scikit-learn` (HGB, Random Forest, Logistic Regression, Isolation Forest), `PyTorch` (Tabular Autoencoder), `SHAP`, upstream CardSim synthetic generator |
| **Frontend & Visualization** | `React 19`, `TypeScript`, `Vite`, `ECharts`, `Three.js` / React Three Fiber, `Motion`, `Playwright` |
| **Cloud, IaC & Security** | `Azure Container Apps`, `Bicep IaC`, `Neon Serverless PostgreSQL 18`, `Docker`, `GHCR`, `GitHub Actions` (OIDC), `Trivy`, `Gitleaks` |

---

## Verification Status (`v1.0.0`)

| Scope | Status | Verified Evidence |
|---|---|---|
| **Automated Test Suites** | **753 / 753 passed** | `224` .NET unit, `5` architecture, `274` Testcontainers (PG 18 / RMQ 3 / Redis 7) integration, `144` Python ML, `68` Playwright E2E, `38` Azure deployment/migration/secret/smoke tests |
| **Visual & Responsive QA** | **105 / 105 passed** | 15 routes × 7 viewports (`390px`–`2560px`, `0` horizontal overflows), Obsidian Dark & Platinum Light WCAG AA contrast, `0` console/page/network errors |
| **Security & Supply Chain** | **Verified** | `0` NuGet CVEs (8 projects); `0` npm production CVEs; `0` fixable API/ML container CRITICAL/HIGH CVEs; `0` real secrets in redacted Gitleaks scan |
| **Live Cloud Deployment** | **Live (`v1.0.0`)** | Azure Deployment #7 ([run `47228765210`](https://github.com/ChanduEsukula/ledgerforge/actions/runs/47228765210)) & CI ([run `47222435845`](https://github.com/ChanduEsukula/ledgerforge/actions/runs/47222435845)) passed on `4ab3ed3`; `/health/live`, `/health/ready`, `/` → `HTTP 200` with `nosniff` & `DENY` |

---

## Fresh-Clone Local Quickstart

### Prerequisites
- [.NET 10 SDK](https://dotnet.microsoft.com/) · [Node.js 22+](https://nodejs.org/) · [Python 3.11–3.13](https://www.python.org/) · [Docker Desktop](https://www.docker.com/products/docker-desktop/)

### 1. Run Full Stack Locally (API + React SPA + PostgreSQL 18 + RabbitMQ + Worker)
```bash
export JWT_SIGNING_KEY="$(openssl rand -base64 48)"
docker compose -f docker-compose.yml -f frontend/compose.demo.yml up --build
```
Open `http://127.0.0.1:5000` and click **Launch Interactive Demo**.

### 2. Run the Python ML Intelligence Service Locally (Optional)
```bash
python3 -m pip install -e ./ml
python3 ml/scripts/train_and_export_artifacts.py
LEDGERFORGE_ML_ENV=development uvicorn ledgerforge_ml.service.main:app --app-dir ml/src --host 127.0.0.1 --port 8001
```

### 3. Run All Verification Suites
```bash
dotnet test Banking.sln
python3 -m pytest ml/tests -q
cd frontend && npm ci && npm run build && npx playwright test
az bicep build --file infra/azure/main.bicep --stdout > /dev/null
python3 deploy/azure/validate-offline.py
python3 -m unittest deploy/azure/test-migration-gate.py deploy/azure/test-deploy-azure-demo.py deploy/azure/test-validate-deploy-secrets.py deploy/azure/test-smoke-verify.py -v
```

---

## Deep-Dive Documentation

| Document | Purpose |
|---|---|
| [`docs/SYSTEM_DESIGN.md`](docs/SYSTEM_DESIGN.md) | End-to-end architecture, Clean Architecture boundaries, financial invariants & ML trust boundaries |
| [`docs/RELEASE_NOTES_v1.0.0.md`](docs/RELEASE_NOTES_v1.0.0.md) | Public `v1.0.0` release notes, live vs. local vs. disabled hosted capabilities, and known limitations |
| [`docs/PREMIUM_UI_DESIGN_SYSTEM.md`](docs/PREMIUM_UI_DESIGN_SYSTEM.md) | Obsidian & Brushed Titanium liquid-glass design system, dual-theme contrast & 105-screenshot QA matrix |
| [`docs/AZURE_DEPLOYMENT_CHECKPOINT.md`](docs/AZURE_DEPLOYMENT_CHECKPOINT.md) | Verified live Azure Deployment #7 inventory, security scan ledger, OIDC & cost controls |
| [`docs/AZURE_DEPLOYMENT_GUIDE.md`](docs/AZURE_DEPLOYMENT_GUIDE.md) | Azure Container Apps (`northcentralus`) Bicep deployment, OIDC setup, smoke tests & rollback |
| [`docs/LIVE_NEON_VERIFICATION_REPORT.md`](docs/LIVE_NEON_VERIFICATION_REPORT.md) | Live Neon PostgreSQL 18.7 concurrency, immutability, TLS `verify-full` & cold-start verification |
| [`docs/SECURITY_MODEL.md`](docs/SECURITY_MODEL.md) | Threat model, JWT/OIDC auth boundaries, secret preflight validation & fail-closed controls |
| [`docs/INTERVIEW_GUIDE.md`](docs/INTERVIEW_GUIDE.md) | 32 Stripe & Microsoft technical interview Q&As with evidence-based answers |

---

## Honest Scope, Limitations & Licensing

- **Disabled Hosted Capabilities:** Optional background worker (`deployWorker=false`) and hosted OpenAI LLM chat endpoints (`MoneyAssistant__Enabled=false`, `Investigations__Enabled=false`) are disabled in public cloud demo mode to prevent idle compute and unbounded API spend; both work locally via Docker Compose / opt-in keys, and the deterministic model-free evidence path remains active in cloud demo mode.
- **Cost & Security Disclosures:** Scale-to-zero (`minReplicas: 0`), Neon Free tier, and `0.1 GB/day` Log Analytics caps target minimal/free-tier hosting (not a billing guarantee; protected by `$10/mo` budget alerts and Azure for Students Spending Limit = ON). `X-Content-Type-Options: nosniff` and `X-Frame-Options: DENY` are verified; a `Content-Security-Policy` header is not currently emitted, and 53 unfixed upstream Debian 13.8 OS advisories in `python:3.13-slim` remain tracked via Trivy (`--ignore-unfixed`).
- **License:** Original source code is licensed under the **[MIT License](LICENSE)** (`Copyright (c) 2026 Chandu Esukula`). See **[`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md)** for third-party attributions (`FluentAssertions 8.10.0` test-only non-commercial notice, U.S. Gov Public Domain CardSim generator).
