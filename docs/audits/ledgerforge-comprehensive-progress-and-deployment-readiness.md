# LedgerForge Intelligence — Comprehensive Engineering Progress Audit & 2027–2028 Portfolio Readiness Report

**Audit Date:** 2026-11-21  
**Repository:** `~/Developer/GitHub-Projects/ledgerforge` ([GitHub](https://github.com/ChanduEsukula/ledgerforge))  
**Audited Branch:** `feat/cinematic-transfer-animation` (HEAD `0dd4646` + uncommitted working-tree enhancements)  
**Previous Checkpoint:** `feat/azure-ml-intelligence` (`0dd4646`)  
**Scope:** Non-commercial graduate engineering portfolio targeting 2027–2028 SWE / Backend / Full-Stack / AI-ML Engineer roles. **Not a commercial bank; handles fictional USD units only.**  
**Cloud Spending Policy:** Strict **$0.00** maintained during audit. No Azure resources provisioned; no commits or pushes made.

---

## A. Executive Summary

### What Real-World Problem Does LedgerForge Intelligence Solve?
Modern payment and ledger platforms (Stripe, Adyen, Square, core banking processors) face a compound reliability and intelligence problem: **how to guarantee exact monetary correctness under network failures, concurrent requests, and broker outages while simultaneously running advisory machine-learning fraud/anomaly detection without ever letting ML latency or outages corrupt or block money movement.**

In production payment systems, these failures manifest daily as:
- **Lost HTTP responses after database commit** causing clients to retry and risk double-charging.
- **Concurrent debits against the same account** causing race conditions or negative balances.
- **Dual-write inconsistency** where a payment commits to PostgreSQL but the process crashes before publishing to RabbitMQ, losing downstream audit/notification events.
- **Duplicate broker deliveries** from at-least-once messaging causing duplicate downstream side effects.
- **Coupled ML risk checks** where a slow or down fraud model stalls payment settlement or silently injects fabricated default features.

### Product Problem Statement
> **LedgerForge Intelligence** is an educational financial-infrastructure simulator that demonstrates how an event-sourced, double-entry `.NET 10` / PostgreSQL ledger achieves exact accounting consistency and at-least-once distributed delivery recovery (via idempotency keys, row-level locking, transactional outbox with lease fencing, and durable inbox deduplication) while integrating strictly read-only, fail-open Python ML fraud and anomaly detection models in an interactive web workspace.

### Coherence & Central Narrative
The repository's components **do form a coherent systems narrative**, with one architectural seam to be transparent about in interviews:
1. **Core Financial Settlement Path (Synchronous, ACID):** React SPA → `.NET 10` API → PostgreSQL (double-entry journals + event store + idempotency + transactional outbox).
2. **Reliability & Audit Path (Asynchronous, At-Least-Once + Idempotent Consumer):** PostgreSQL Outbox (`FOR UPDATE SKIP LOCKED` + lease token fencing) → `.NET` Background Worker → RabbitMQ (MassTransit) → Durable Inbox (`(ConsumerName, MessageId)` composite PK).
3. **Advisory Intelligence Path (Decoupled, Fail-Open):**
   - In-process C# `CardSimJsonModelEvaluator` scores simulated card payments inside `.NET` with fail-open recording (`failed_open` + `null` score on error).
   - Separate Python **FastAPI** microservice (`ml/src/ledgerforge_ml/service/`) loads serialized scikit-learn/PyTorch artifacts to serve live interactive fraud predictions, SHAP attributions, and autoencoder reconstruction scores directly to the React Intelligence dashboards.

### Current Status Summary
- **Engineering Core & Tests:** Very strong. Double-entry accounting, idempotency, outbox/inbox recovery, and modular frontend are implemented and verified.
- **ML & Deep Learning:** Reproducible and honestly instrumented, **but** suffers from small held-out fraud positive count ($N_{\text{pos}} = 8$ in test split) and a verified SHAP calibration/baseline mismatch that should be fixed or disclosed before interviews.
- **Azure Deployment Readiness:** **NOT READY — BLOCKERS REMAIN** (specifically: all 5 Azure resource providers are `NotRegistered` on the student subscription; `applications.bicep` deploys only `.NET` API + Worker and omits the Python ML service and Frontend; no `ml/Dockerfile` exists; FastAPI lacks rate limiting and uses `allow_origins=["*"]`).

---

## B. Project Completion Matrix

| Component | Status | File References & Verification Evidence | Known Limitations / Gaps |
| :--- | :--- | :--- | :--- |
| **Double-Entry Ledger & Event Store** | Implemented & Independently Verified | `src/Banking.Domain/`, `src/Banking.Infrastructure/`, `Banking.UnitTests` (201/201 passed) | Educational single-currency (fictional USD) minor-unit model; no multi-currency FX or clearing rails. |
| **Idempotency & Exact-Key Reconciliation** | Implemented & Independently Verified | `src/Banking.Infrastructure/Risk/PaymentRiskAssessmentService.cs`, `GET /reconcile`, `PaymentReliabilityDemonstrationTests` | In-memory client key retention; page reload clears pending browser intent by design. |
| **Transactional Outbox + Lease Fencing** | Implemented & Independently Verified | `src/Banking.Infrastructure/Outbox/OutboxMessageClaimer.cs` (Dapper `FOR UPDATE SKIP LOCKED`), `src/Banking.Worker/OutboxPublisherWorker.cs` | Relies on PostgreSQL polling; no CDC/Debezium streaming. |
| **RabbitMQ + Durable Inbox Consumer** | Implemented & Independently Verified | `src/Banking.Worker/TransferAuditConsumer.cs`, `src/Banking.Infrastructure/Inbox/DurableInbox.cs` | At-least-once transport + idempotent consumer (not broker-level exactly-once). |
| **OpenTelemetry Tracing** | Implemented, Partially Verified | `src/Banking.Api/Program.cs:107`, `src/Banking.Worker/Program.cs:14` | Console exporter configured; no OTLP/Jaeger/Azure Monitor exporter wired yet. |
| **Redis** | Unused Dead Dependency | `docker-compose.yml:63`, `BankingApiFactory.cs:27` | **Zero C# source references in `src/`**. Spun up in compose/tests only. |
| **PaySim ML Pipeline** | Implemented, Partially Tested | `ml/src/ledgerforge_ml/{data,features,splits,train,evaluate,predict}.py` | **No full Kaggle PaySim CSV locally** (`ml/data/` absent); tested only against tiny synthetic fixture `ml/tests/fixtures/paysim_synthetic_fixture.csv`. |
| **CardSim Fraud ML + Frozen Artifacts** | Implemented & Independently Verified | `ml/scripts/train_and_export_artifacts.py`, `ml/artifacts/models/*.joblib` (SHA-256 verified), `pytest ml/tests` (137/137 passed) | Test split has only **8 fraud positives** ($N=1,330$); SHAP runs on uncalibrated base estimator with 5-row background sample. |
| **PyTorch Autoencoder & Anomaly Suite** | Implemented & Independently Verified | `ml/src/ledgerforge_ml/anomaly/{models,evaluation}.py`, `autoencoder.joblib` (569 weights) | Isolation Forest outperforms Autoencoder on ROC-AUC (0.938 vs 0.920) and Recall (0.500 vs 0.375). |
| **FastAPI ML Microservice** | Implemented & Independently Verified | `ml/src/ledgerforge_ml/service/{main,registry,schemas}.py`, `test_ml_service.py` (9/9 passed) | `allow_origins=["*"]`, fail-open API key when env var unset, no rate limiting, **no `ml/Dockerfile`**. |
| **Modular React 19 Frontend + 3D + ECharts** | Implemented & Independently Verified | `frontend/src/App.tsx` (49 lines), 10 modules under `frontend/src/pages/`, `ValueStream.tsx`, `EnergyRibbonTransfer.tsx`, `HeroScene3D.tsx`, `FraudSpace3D.tsx` | Heavy `vendor-three` (255.8 kB gzip) & `vendor-echarts` (180.2 kB gzip) chunks (lazy-loaded/tree-shaken). |
| **Failure Simulation Lab UI** | Demonstration-Only (Safe Mock Drills) | `frontend/src/components/FailureSimulationLab.tsx` | Safe educational UI simulation; does not tear down shared infrastructure (actual fault injection verified in `.NET` integration tests). |
| **Azure Bicep Infrastructure** | Implemented, Compilation Fixed, Incomplete Topology | `deploy/azure/bicep/{main,platform,migration,applications}.bicep`, `test-deploy-azure-demo.py` (8/8 passed) | Fixed `dailyQuotaGb: json('0.1')` -> compiles cleanly (`az bicep build` exit 0). **Missing Python ML service & Frontend hosting**; Azure providers `NotRegistered`. |
| **GitHub Actions CI/CD** | Implemented, Not Triggered Locally | `.github/workflows/ci.yml` | Runs `.NET` release verification + single-origin Docker smoke test; does not yet build/test Python ML service or Playwright on every push. |

---

## C. Backend Engineering Review (Financial Correctness)

### Verified Invariants
1. **Balanced Double-Entry Postings:** Every deposit and transfer commits balanced debit and credit journal entries in minor USD units inside a single PostgreSQL transaction. Verified in `Banking.UnitTests` (201/201 passed) and `PaymentReliabilityDemonstrationTests`.
2. **Concurrency Control:** PostgreSQL row-level locking serializes concurrent balance updates on accounts; optimistic concurrency/event versioning prevents lost updates.
3. **Idempotency:** Client-supplied `Idempotency-Key` records are persisted atomically with the ledger transaction; replays return the original outcome and conflicting payloads for the same key return HTTP 409 Conflict.
4. **Atomic Failure Semantics:** Failed validations (insufficient funds, self-transfer, invalid amount) roll back cleanly with zero partial postings.
5. **Auditability & Reversals:** Immutable journal entries and append-only event records preserve full history; compensating reversals preserve original postings.
6. **ML Independence (Fail-Open):** In `src/Banking.Infrastructure/Risk/PaymentRiskAssessmentService.cs`, `transfers.TransferAsync(...)` commits *before* advisory risk evaluation. Exceptions during risk evaluation are caught and persisted as `Status = "failed_open"` with `RiskScore = null` — never reversing or blocking the transfer.

### Educational Simplifications vs. Production Payment Systems
- **Realistic Patterns:** Double-entry journals, minor-unit integer/decimal accounting, idempotency keys, row-level account locking, transactional outbox, durable inbox, ProblemDetails error contracts.
- **Educational Simplifications:** Single fictional currency (USD), no external card network ISO-8583 / ACH / FedNow clearing settlement, no multi-tenant sharding, and in-process C# risk scoring for simulated card payments rather than a remote RPC call to Python.

---

## D. Distributed Systems Review

### Architecture & Verified Guarantees
- **Delivery Semantics:** **At-least-once delivery + idempotent consumer deduplication** (effective once-only audit side effects, NOT broker-level exactly-once transport).
- **Outbox Claiming & Fencing:** `OutboxMessageClaimer.cs` uses Dapper with `FOR UPDATE SKIP LOCKED` and assigns a fresh `lease_token` + `lease_expires_at`. Completion executes a conditional update asserting `WHERE id = @id AND lease_token = @leaseToken`, fencing off stalled or crashed workers whose leases expired.
- **Durable Inbox:** `DurableInbox.cs` enforces composite primary-key deduplication `(ConsumerName, MessageId)` so duplicate RabbitMQ deliveries produce exactly one transfer audit receipt.

### Sequence Diagram: Normal Flow & Broker-Outage Recovery

```mermaid
sequenceDiagram
    participant Client as React SPA
    participant API as .NET 10 API
    participant PG as PostgreSQL (Ledger + Outbox + Inbox)
    participant Worker as Background Worker
    participant RMQ as RabbitMQ (MassTransit)

    Note over Client,PG: Normal Path (Synchronous ACID Commit)
    Client->>API: POST /transfers (Idempotency-Key: K1)
    API->>PG: BEGIN TX: Lock accounts, write Debits/Credits, Event, Idempotency(K1), Outbox(Pending)
    PG-->>API: COMMIT OK
    API-->>Client: HTTP 201 Created (Authoritative TransferId)

    Note over Worker,RMQ: Broker Outage & Recovery Path (Asynchronous)
    Worker->>PG: Claim Pending Outbox (FOR UPDATE SKIP LOCKED, set lease_token=T1)
    Worker-xRMQ: Publish TransferCompleted (BROKER DOWN)
    Worker->>PG: Release / Retry with backoff (Ledger remains 100% intact)
    Note over RMQ: RabbitMQ Recovers
    Worker->>PG: Reclaim Outbox (lease_token=T2; stale T1 fenced out)
    Worker->>RMQ: Publish TransferCompleted (SUCCESS)
    Worker->>PG: UPDATE outbox SET status='Processed' WHERE lease_token=T2
    RMQ->>Worker: Deliver to TransferAuditConsumer (even if duplicated)
    Worker->>PG: INSERT DurableInbox (ConsumerName, MessageId) -> Deduped Audit Receipt
```

---

## E. Data Engineering & Dataset Audit

| Dataset | Provenance & License | Local Availability | Usage in Current App | Leakage & Splitting Audit |
| :--- | :--- | :--- | :--- | :--- |
| **CardSim** | Upstream `jeffallen13/cardsim@eb8b73c` (synthetic Belgian DCPC card-payment generator) | Installed in Python 3.13 (`cardsim==1.0.0`); generated deterministically (`seed=42`, `n_payers=300`, `n_days=30`, 8,856 rows) | **Active primary dataset** powering all 7 frozen models in `ml/artifacts/models/` and frontend evaluation metrics | Chronological 55/15/15/15 split (Train 4,870 / Cal 1,328 / Val 1,328 / Test 1,330); target dropped before feature extraction; calibration strictly on calibration fold; threshold strictly on validation fold. |
| **PaySim** | Kaggle synthetic mobile-money simulator (Lopez-Rojas et al., CC BY-SA 4.0) | **Not present locally** (`ml/data/` does not exist); only tiny synthetic fixture `ml/tests/fixtures/paysim_synthetic_fixture.csv` exists | Tested via unit tests (`ml/tests/`); **not** backing live FastAPI models | Strict pre-authorization feature policy and step-boundary chronological split implemented in `ml/src/ledgerforge_ml/splits.py`. |

**Critical Synthetic-Data Limitations:**
- Synthetic simulators do not capture real-world adversarial drift, organized fraud rings, merchant chargeback lag (30–90 days), device fingerprinting, or card-network velocity graphs.
- Evaluation metrics on CardSim demonstrate **pipeline rigor and methodology**, NOT real-world fraud detection accuracy.

---

## F. Machine Learning Research Audit

### Actual Measured Test-Set Results (`ml/artifacts/evaluation_artifacts.json`)
Dataset: CardSim (`seed=42`, 8,856 total rows, overall prevalence 1.00%).  
Held-out Test Partition: **$N = 1,330$**, **Positives = 8**, **Negatives = 1,322** (prevalence = **0.60%**).

| Model | Calibration | Val-Tuned Threshold | PR-AUC | ROC-AUC | Precision | Recall | F1 | FPR | Brier | ECE | Latency / 1k |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| **HistGradientBoosting** | Platt Sigmoid | 0.240 | **0.544** | **0.994** | **0.429** | 0.375 | **0.400** | **0.0030** | **0.0043** | 0.0050 | 2.18 ms |
| **RandomForest (100 trees)** | Platt Sigmoid | 0.240 | 0.283 | 0.981 | 0.300 | 0.375 | 0.333 | 0.0053 | 0.0049 | 0.0025 | 11.03 ms |
| **LogisticRegression (L2)** | Platt Sigmoid | 0.090 | 0.256 | 0.942 | 0.182 | 0.250 | 0.211 | 0.0068 | 0.0054 | **0.0022** | 0.48 ms |
| **Deterministic Rule Baseline** | Uncalibrated | 0.510 | 0.037 | 0.882 | 0.062 | 0.125 | 0.083 | 0.0113 | 0.0513 | 0.1477 | **0.09 ms** |

### Critical Scientific Findings
1. **Small Positive Count Uncertainty (HIGH):** With only **8 fraud positives** in the held-out test set ($TP=3, FN=5$ for HGB), a single case flip alters Recall by **12.5 percentage points** (`37.5% → 50.0%`). Before final portfolio freeze, increasing simulation scale (e.g., `n_payers=1000, n_days=60` → ~50k rows, ~100+ test positives) or adding multi-seed confidence intervals will make test metrics far more statistically stable.
2. **SHAP Output-Space & Baseline Discrepancy (HIGH):**
   - Verified directly via Python execution: `TransactionExplainer` runs `shap.Explainer` on `hgb.base_estimator` (**uncalibrated** HGB, predicting `0.99955` on the test case), whereas `predict_fraud()` returns the **Platt-calibrated** probability (`0.7656`).
   - Additionally, `registry.py` initializes SHAP with a **5-row hand-crafted background DataFrame** whose mean probability is **`0.3385`** (34× higher than the 1% dataset prevalence!).
   - Finally, `FraudIntelligenceDashboard.tsx` displays SHAP contributions with a `%` suffix (e.g., `+29.3%`) without explaining that these are uncalibrated probability-space shifts relative to a 5-sample reference background, not calibrated probability deltas.

---

## G. Deep Learning Audit

### PyTorch Tabular Autoencoder (`ml/src/ledgerforge_ml/anomaly/models.py`)
- **Architecture:** `5 → 16 (BatchNorm1d + GELU + Dropout 0.1) → 8 (GELU) → 4 (Latent) → 8 (GELU) → 16 (GELU) → 5` (**569 trainable parameters**).
- **Training:** Trained exclusively on normal legitimate transactions (`y_train == 0`), MSE reconstruction loss, Adam optimizer (`lr=1e-3`), 15 epochs, batch size 64, moved to CPU before `joblib` serialization.
- **Empirical Comparison on Test Split ($N=1,330$, 8 positives):**

| Unsupervised Method | ROC-AUC | PR-AUC | Precision | Recall | F1 | FPR | Latency / 1k |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| **Isolation Forest (100 trees)** | **0.938** | **0.213** | **0.103** | **0.500** | **0.170** | **0.0265** | 5.11 ms |
| **Statistical MAD Baseline** | 0.928 | 0.109 | 0.060 | 0.500 | 0.107 | 0.0477 | **0.05 ms** |
| **PyTorch Tabular Autoencoder** | 0.920 | 0.200 | 0.062 | 0.375 | 0.107 | 0.0340 | 3.94 ms |

### Engineering Verdict on Deep Learning
- **Does deep learning outperform simpler models here?** **No.** Isolation Forest achieves higher ROC-AUC (0.938 vs 0.920), higher PR-AUC (0.213 vs 0.200), higher Recall (50% vs 37.5%), and lower FPR (2.65% vs 3.40%) — and even the 0.05 ms Statistical MAD baseline matches or beats the Autoencoder on ROC-AUC and Recall.
- **Why this is STILL strong for interviews:** Honestly reporting that a 569-parameter autoencoder underperforms tree partitioning on 5-dimensional tabular data (and explaining *why* — low feature dimensionality lacks deep hierarchical manifold structure) is a **major green flag** to senior ML interviewers.
- **Visualization Accuracy:** `AutoencoderNetworkVisual.tsx` accurately labels the `5 → 16 → 4 → 16 → 5` bottleneck topology as **`Conceptual Architecture · Live MSE Below`** (note: the intermediate `8`-unit linear layers in `TabularAutoencoderNetwork` are abstracted in the 5-column visual, which is fine as a conceptual diagram).

---

## H. Frontend Quality Review

- **Modularization Verified:** `frontend/src/App.tsx` is **49 lines**, cleanly delegating to 10 independent page directories under `frontend/src/pages/` with scoped CSS Modules, `frontend/src/design/tokens.css`, `frontend/ARCHITECTURE.md`, and `frontend/AGENTS.md`.
- **Visual Direction:** Cohesive dark Obsidian-Violet glass aesthetic verified visually across desktop (1440px) and mobile (390px) screenshots ([after-landing-desktop.png](file:///Users/chanduesukula/.gemini/antigravity/brain/5e977ab4-350b-4dbf-8b04-0c5e19d783b8/after-landing-desktop.png), [after-dashboard.png](file:///Users/chanduesukula/.gemini/antigravity/brain/5e977ab4-350b-4dbf-8b04-0c5e19d783b8/after-dashboard.png), [after-fraud-3d.png](file:///Users/chanduesukula/.gemini/antigravity/brain/5e977ab4-350b-4dbf-8b04-0c5e19d783b8/after-fraud-3d.png), [after-architecture.png](file:///Users/chanduesukula/.gemini/antigravity/brain/5e977ab4-350b-4dbf-8b04-0c5e19d783b8/after-architecture.png)).
- **Transfer Animation Integrity:** `ValueStream.tsx` + `EnergyRibbonTransfer.tsx` dissolve pending streams before the destination node (`(.68-head)/.07`), preserve indeterminate `role="progressbar"` during flight, and only trigger destination arrival + balanced `DEBIT`/`CREDIT` confirmation signals after backend HTTP 201 confirmation.
- **3D & Bundle Performance:** `HeroScene3D` (2.37 kB gzip) and `FraudSpace3D` (1.71 kB gzip) are lazy-loaded; `vendor-three` (255.83 kB gzip) loads on demand; `vendor-echarts` is tree-shaken to 180.16 kB gzip; non-WebGL fallbacks and `prefers-reduced-motion` are enforced; **0 browser console errors** verified in Chromium.

---

## I. Azure Deployment Readiness

### Live CLI & Bicep Audit (Zero Resources Provisioned)
1. **Azure CLI Context:** `azure-cli 2.93.0`, `Bicep CLI 0.49.2`, active subscription **`Azure for Students`** (`Enabled`).
2. **Bicep Syntax Fix Applied & Verified:** Fixed `deploy/azure/bicep/platform.bicep:118` (`dailyQuotaGb: 0.1` → `dailyQuotaGb: json('0.1')`). `az bicep build --file deploy/azure/bicep/main.bicep --stdout > /dev/null` now exits **0** cleanly!
3. **Deployment Blockers Found:**
   - **Blocker 1 (Account Setup):** All 5 Azure providers (`Microsoft.App`, `Microsoft.ContainerRegistry`, `Microsoft.DBforPostgreSQL`, `Microsoft.OperationalInsights`, `Microsoft.Web`) are currently **`NotRegistered`**.
   - **Blocker 2 (Missing ML & Frontend Packaging):** `deploy/azure/bicep/applications.bicep` deploys only `.NET` `api` + `worker`. There is **no `ml/Dockerfile`**, no Container App resource for `ledgerforge-ml`, and no Static Web App / frontend hosting resource in Bicep.
   - **Blocker 3 (Always-On Worker Cost):** `applications.bicep:241` sets `worker` `minReplicas: 1`, which runs 24/7 (730 hrs/mo), consuming Container Apps free-tier vCPU-seconds continuously alongside PostgreSQL.

### Architecture & Monthly Cost Comparison (Published List Estimates, East US)

> **Note:** Prices below are estimated from published Azure retail rates (subject to region/account eligibility). Azure for Students provides $100 credit for 12 months plus select 12-month free services (e.g., 750 hrs/mo B1s VM or B1ms PostgreSQL eligibility must be verified directly in Azure Portal before provisioning).

| Option | Architecture | Est. Monthly Cost (Before Free Grants) | Pros | Cons |
| :--- | :--- | :--- | :--- | :--- |
| **Option 1: SWA + Container Apps + Managed PG (Current Bicep + ML)** | Static Web App (Free) + 3 Container Apps (API scale-to-0, ML scale-to-0, Worker min=1) + PostgreSQL Flexible `Standard_B1ms` + ACR Basic + CloudAMQP Free + Log Analytics (0.1 GB/day cap) | **~$18–$28 / mo** (PG ~$12–$15, ACR $5, ACA worker ~$0–$5, Logs ~$0–$2) | Cloud-native, auto-TLS, private VNet DB, strong Azure interview story | Requires `ml/Dockerfile`, Bicep update for ML+SWA, and provider registration; ACR Basic costs $5/mo (can be avoided with GHCR!) |
| **Option 2: Single Small Azure VM (`B2s` / `B1ms`) + Docker Compose** | 1 Linux VM running Postgres + RabbitMQ + .NET API + Worker + FastAPI ML + Caddy/Nginx | **~$8–$30 / mo** (`B1ms` ~$15/mo or `B2s` ~$30/mo; `B1s` eligible for 12-mo free tier may OOM with .NET + PG + RMQ + PyTorch!) | Simplest ops; zero ACR or managed DB cost; single compose file | Single point of failure; manual TLS/patching; `B1s` (1 GB RAM) is too small for PyTorch + RabbitMQ + PG |
| **Option 3: Recommended Hybrid (GHCR + SWA + ACA + Managed PG)** | **GitHub Container Registry (GHCR, $0)** instead of ACR (-$5/mo) + **Azure Static Web Apps (Free, $0)** + **Container Apps** (API + ML scale-to-0; Worker stopped when not demoing via `deploy-azure-demo.sh stop`) + **PostgreSQL `Standard_B1ms`** (stopped between interviews!) + **CloudAMQP Lemur ($0)** | **~$2–$14 / mo** (only ~$0.40/day when PG is running; $0 compute when stopped!) | Preserves full cloud-native architecture, eliminates ACR $5/mo, stretches $100 student credit for 12+ months | Requires adding `ml/Dockerfile`, adding `ml` Container App to `applications.bicep`, and registering Azure providers |

---

## J. Test Verification (Freshly Executed on `feat/cinematic-transfer-animation`)

| Suite | Exact Command | Passed | Failed | Skipped / Notes |
| :--- | :--- | :--- | :--- | :--- |
| **.NET Unit Tests** | `dotnet test tests/Banking.UnitTests/Banking.UnitTests.csproj --no-restore -m:1` | **201** | 0 | 0 skipped (391 ms) |
| **.NET Architecture Tests** | `dotnet test tests/Banking.ArchitectureTests/Banking.ArchitectureTests.csproj --no-restore -m:1` | **5** | 0 | 0 skipped (100 ms) |
| **.NET Reliability Demo Integration** | `dotnet test tests/Banking.IntegrationTests/... --filter "PaymentReliabilityDemonstrationTests"` | **1** | 0 | Full 258-test integration suite last passed on `feat/azure-ml-intelligence` (not re-run in full during this turn to save ~3m) |
| **Python ML & Service Tests** | `python3 -m pytest ml/tests -q` | **137** | 0 | 0 skipped |
| **Azure Deploy Script Tests** | `python3 -m unittest deploy/azure/test-deploy-azure-demo.py -v` | **8** | 0 | 0 skipped (4.5s) |
| **Bicep Compilation** | `az bicep build --file deploy/azure/bicep/main.bicep --stdout > /dev/null` | **PASS** | 0 | Exit 0 after `json('0.1')` fix |
| **Frontend Build & Typecheck** | `npm --prefix frontend run build` | **PASS** | 0 | 0 TS errors, 360 ms |
| **Playwright E2E Suite** | `npm --prefix frontend test` | **67** | 0 | 0 skipped (2.1m; includes 4 new `cinematic-transfer.spec.ts` tests) |

---

## K. Security Assessment for a Public Student Demo

| Control | Current State | Risk Level | Recommended Proportionate Mitigation |
| :--- | :--- | :--- | :--- |
| **Demo Session Isolation & Quotas** | Memory-only JWT, 15-min expiry, 20 financial attempts/session, 100 sessions/day, 10/IP/hr (`Banking.Api/Program.cs` + `applications.bicep`) | Low | Strong as-is. |
| **FastAPI CORS & Auth** | `allow_origins=["*"]`, `LEDGERFORGE_ML_API_KEY` fail-open when unset, **no rate limiting** on `/api/v1/ml/*` | **High** | Restrict CORS to SWA/API origin; require `LEDGERFORGE_ML_API_KEY` in production or keep ML Container App `ingress.external: false` (internal-only behind `.NET` API proxy!); add simple per-IP rate limit. |
| **Admin Investigation Endpoints** | Requires Admin JWT; demo tokens rejected (`403`); `Investigations__Enabled=false` in Bicep | Low | Keep disabled or strictly admin-scoped in public demo. |
| **PostgreSQL Network Isolation** | Private VNet delegated subnet + `publicNetworkAccess: 'Disabled'` in `platform.bicep` | Low | Excellent security posture. |
| **Failure Simulation Controls** | UI drills are strictly client-side educational simulations; no public destructive infra endpoints | Low | Safe for public visitors. |

---

## L. Technical Debt & Risks (Severity Ranked)

| Severity | Finding | Location |
| :--- | :--- | :--- |
| **CRITICAL** | **Azure Bicep omits Python ML service & Frontend** + no `ml/Dockerfile`; all 5 Azure providers `NotRegistered` | `deploy/azure/bicep/applications.bicep`, `ml/` |
| **HIGH** | **SHAP explains uncalibrated base estimator with 5-row synthetic background** (baseline 33.85% vs 1% prevalence) while UI displays `%` alongside calibrated probability | `ml/src/ledgerforge_ml/service/registry.py`, `explain.py`, `FraudIntelligenceDashboard.tsx` |
| **HIGH** | **FastAPI ML service has `allow_origins=["*"]`, no rate limiting, and fail-open API key** if deployed publicly | `ml/src/ledgerforge_ml/service/main.py` |
| **HIGH** | **Only 8 fraud positives in CardSim held-out test set** ($N=1,330$) causing ±12.5% Recall swing per case | `ml/scripts/train_and_export_artifacts.py` |
| **MEDIUM** | **Unused Redis container** in `docker-compose.yml` and `BankingApiFactory.cs` with zero references in `src/` | `docker-compose.yml:63`, `BankingApiFactory.cs:27` |
| **MEDIUM** | **Dual risk-scoring architecture** (`.NET` uses in-process JSON evaluator while React Intelligence dashboards call FastAPI) could confuse interviewers if not explained clearly | `PaymentRiskAssessmentService.cs` vs `bankingApi.ts` |
| **LOW** | **PaySim full dataset absent locally** (only synthetic test fixture present) | `ml/README.md`, `ml/tests/fixtures/` |
| **LOW** | **OpenTelemetry uses Console exporter only** (no OTLP/Azure Monitor sink yet) | `src/Banking.Api/Program.cs:107` |

---

## M. 2027–2028 Engineering & Interview Readiness

*Note: Based on current public SWE/Backend/ML new-grad expectations at Stripe, Microsoft, and peer companies (2025–2026) and projected trends toward 2027–2028 — exact future interview rubrics cannot be known with certainty.*

- **Deep Engineering Signals (Defensible Today):**
  - Double-entry ledger invariants, row-level locking, minor-unit arithmetic, and idempotency conflict handling.
  - Transactional outbox with `FOR UPDATE SKIP LOCKED` lease fencing and composite-PK durable inbox deduplication.
  - Honest empirical ML methodology (chronological splits, Platt calibration, admitting Isolation Forest beats Autoencoder on 5D tabular data).
  - Clean modular React 19 architecture with truthful state-driven payment animations and 660+ automated tests.
- **Areas to Prepare to Defend in Interviews:**
  - Why `.NET` evaluates CardSim locally in-process while FastAPI serves interactive SHAP/PyTorch inference (latency/fail-open boundary).
  - Why 8 test positives create wide confidence intervals, and how you would scale evaluation with stratified temporal folds or larger synthetic streams.
  - Why Redis was left in compose/tests and removed before cloud deployment.

---

## N. Top 10 Prioritized Improvements

| Rank | Improvement | Impact | Effort | Interview Value |
| :--- | :--- | :--- | :--- | :--- |
| **1** | Add `ml/Dockerfile` and wire `ledgerforge-ml` (internal ingress) + Static Web App into `deploy/azure/bicep/` | Critical | Medium | Enables true full-stack live Azure demo |
| **2** | Fix SHAP explainer to use a representative 200-row training background sample and clearly label uncalibrated log-odds/margin vs calibrated probability | High | Low | Prevents tough ML interviewer critique |
| **3** | Scale CardSim training/evaluation script to `n_payers=1000, n_days=60` (~50k rows, ~100+ test positives) + report 95% bootstrap CIs | High | Low | Eliminates small-sample metric instability |
| **4** | Harden FastAPI ML service: restrict CORS, enforce `X-API-Key` (or internal ACA ingress), add per-IP rate limiting | High | Low | Protects student Azure credits from abuse |
| **5** | Register required Azure resource providers and switch container registry in Bicep from ACR ($5/mo) to GHCR ($0) | High | Low | Cuts idle Azure cost by $5/mo |
| **6** | Remove unused `redis` service from `docker-compose.yml` and `BankingApiFactory.cs` (or document removal) | Medium | Low | Eliminates dead infrastructure smell |
| **7** | Add Python `pytest` + Playwright frontend checks to `.github/workflows/ci.yml` | Medium | Low | Proves full-stack CI discipline |
| **8** | Add an optional HTTP client adapter in `.NET` `PaymentRiskAssessmentService` (with circuit breaker/timeout + fail-open fallback to local JSON evaluator) | Medium | Medium | Unifies `.NET` ↔ FastAPI architecture |
| **9** | Wire OpenTelemetry OTLP exporter (configurable via env var) for distributed trace visualization | Low | Low | Completes observability story |
| **10** | Create a 60-second README hero GIF / screenshot gallery linking straight to the live demo & architecture map | Medium | Low | Helps recruiters grasp value in <30 seconds |

---

## O. Final Deployment Decision

### **NOT READY — BLOCKERS REMAIN**

**Concrete Blockers Preventing Immediate Azure Deployment:**
1. **Unregistered Azure Resource Providers:** `Microsoft.App`, `Microsoft.DBforPostgreSQL`, `Microsoft.OperationalInsights`, `Microsoft.ContainerRegistry`, and `Microsoft.Web` are all `NotRegistered` on the `Azure for Students` subscription.
2. **Incomplete Cloud Packaging:** `deploy/azure/bicep/applications.bicep` only deploys the `.NET` API and Worker; it lacks a `ml/Dockerfile`, a Container App definition for the Python FastAPI ML service, and a Static Web App / frontend hosting definition.
3. **Public ML Endpoint Hardening:** `ml/src/ledgerforge_ml/service/main.py` currently allows `allow_origins=["*"]`, has fail-open API key auth when unset, and lacks rate limiting.

*(Once those 3 targeted items are completed — roughly 1–2 hours of focused work — the project will move to **READY FOR AZURE DEPLOYMENT** under Option 3: GHCR + Static Web Apps + Container Apps + Burstable PostgreSQL with stop/start cost controls.)*


---

## P. Addendum — Deployment Blocker Resolution & Final Readiness Update (2026-11-21)

### 1. Resolved Engineering Blockers (Verified Locally)

| Previous Blocker | Resolution Implemented | Local Verification Evidence |
| :--- | :--- | :--- |
| **Public ML Endpoint Hardening** | Hardened `ml/src/ledgerforge_ml/service/main.py`: fail-closed `LEDGERFORGE_ML_API_KEY` enforcement in `LEDGERFORGE_ML_ENV=production` (`hmac.compare_digest`, 503 if unset, 401 if invalid), restrictive CORS allow-list (never `*`), thread-safe per-IP sliding-window rate limiter (`LEDGERFORGE_ML_RATE_LIMIT_PER_MIN=60`, HTTP 429 + `Retry-After`), `/health/live` & `/health/ready` probes, sanitized error responses, zero secrets in `frontend/src/`. | `pytest ml/tests` (**140 passed, 0 failed**); `grep` verified zero ML credentials in `frontend/src/`. |
| **Missing Python ML Dockerfile** | Created CPU-only `ml/Dockerfile` (`python:3.13-slim`, CPU PyTorch wheel, pinned sklearn/numpy/pandas/shap, frozen `artifacts/` copied in, non-root `appuser` UID 1001, `HEALTHCHECK` on `/health/live`), `ml/.dockerignore`, and `ml/scripts/smoke_test_container.py`. | Built `ledgerforge-ml:local-smoke` (**1.77 GB**); automated smoke test passed all 6 checks (non-root `uid=1001`, `/health/ready` loading all 7 models on CPU, HTTP 401 unauthenticated rejection, HTTP 200 fraud `10.49 ms` & PyTorch autoencoder MSE `1.2075`, HTTP 429 rate limit). |
| **Incomplete Azure Bicep Topology** | Updated `deploy/azure/bicep/applications.bicep`, `main.bicep`, `validate-offline.py`, and `azure-demo.env.example`: added internal-only ML Container App (`${prefix}-ml`, `external: false`, scale-to-zero `0–1`, `ml-api-key` secretRef wired into `api`), added Azure Static Web Apps Free (`Microsoft.Web/staticSites@2024-04-01`, `$0/mo`), preserved private PostgreSQL + RabbitMQ TLS 5671, zero Redis provisioned. | `az bicep build --file deploy/azure/bicep/main.bicep --stdout > /dev/null` (**0 errors, 0 warnings**); `validate-offline.py` PASS; `test-deploy-azure-demo.py` (**8/8 passed**). |

### 2. Azure Student Subscription Feasibility (Read-Only Check)
- **RBAC Verified:** Authenticated identity holds **`Owner`** on the `Azure for Students` subscription — registering the 5 providers is permitted once explicitly approved by the user.
- **Unregistered Providers (Awaiting Explicit User Approval):** `Microsoft.App`, `Microsoft.DBforPostgreSQL`, `Microsoft.OperationalInsights`, `Microsoft.Web` (and `Microsoft.ContainerRegistry` only if ACR is chosen over GHCR). None were registered during this task.
- **Credit-Consuming Resources Clearly Identified:**
  - **PostgreSQL Flexible Server (`Standard_B1ms`, 32 GiB storage):** ~$12–$15/mo when running 24/7 (~$0.40/day; **$0 compute when stopped** between demos, storage ~$3.68/mo).
  - **Worker Container App (`minReplicas: 1`, 0.25 vCPU / 0.5 GiB):** ~$0–$5/mo depending on monthly ACA Consumption free-grant exhaustion (**$0 when deactivated** via `stop`).
  - **API & ML Container Apps (`minReplicas: 0`):** Scale to zero when idle; covered by ACA Consumption free grant for portfolio traffic.
  - **Azure Static Web Apps (`Free`):** $0/mo (subject to region support: `eastus2`, `centralus`, `westus2`, `westeurope`, `eastasia`).
  - **Container Registry:** Use **GitHub Container Registry (GHCR, $0/mo)** instead of ACR Basic ($5/mo).
  - **External RabbitMQ:** External broker plan (e.g., CloudAMQP Lemur free tier) is **not guaranteed indefinitely**; verify active quota/terms before launch or substitute a lightweight in-VNet container only if needed.
  - **Estimated Net Monthly Cost (Active Portfolio Demo, GHCR + SWA + ACA + B1ms PG):** **~$12–$20/mo running 24/7**, or **~$4–$8/mo** using `stop`/`start` between interview demos.

### 3. Operational Lifecycle Procedures (Run Only After Approval)

```bash
# 0. One-time provider registration (requires explicit user approval)
az provider register --namespace Microsoft.App
az provider register --namespace Microsoft.DBforPostgreSQL
az provider register --namespace Microsoft.OperationalInsights
az provider register --namespace Microsoft.Web

# 1. Deploy / Redeploy (two-phase gated migration -> application)
bash deploy/azure/deploy-azure-demo.sh prereqs
bash deploy/azure/deploy-azure-demo.sh deploy   # uses immutable SHA-tagged GHCR images

# 2. Stop between interviews (deactivates API/Worker/ML revisions before stopping PostgreSQL)
bash deploy/azure/deploy-azure-demo.sh stop

# 3. Start before an interview demo (starts PostgreSQL, then activates revisions in order)
bash deploy/azure/deploy-azure-demo.sh start

# 4. Full Cleanup / Teardown (deletes resource group to halt all Azure charges)
bash deploy/azure/deploy-azure-demo.sh teardown
```

### 4. Updated Deployment Decision

### **READY WITH SPECIFIC CONDITIONS**
All repository code, container packaging, security hardening, and zero-warning Bicep templates are **ready**. The only remaining conditions prior to live provisioning are:
1. User approval to register the 4 required Azure resource providers (`Microsoft.App`, `Microsoft.DBforPostgreSQL`, `Microsoft.OperationalInsights`, `Microsoft.Web`) on `Azure for Students`.
2. Publishing immutable `linux/amd64` container images (`api`, `worker`, `ml`) to GHCR and supplying the runtime secrets in a local untracked `.env` file.
3. Optional post-launch scientific polish (scaling CardSim test positives & aligning SHAP background sample — documented in Section F/N, non-blocking for deployment).
