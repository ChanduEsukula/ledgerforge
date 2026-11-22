# LedgerForge Intelligence — End-to-End ML Integration Audit

**Date:** 2026-11-21  
**Project:** LedgerForge (Educational Financial Transaction Simulation & Distributed-Systems Platform)  
**Author:** Chandu Esukula (MSCS Candidate, Dec 2027)  
**Branch:** `feat/azure-ml-intelligence`  
**Target Roles:** Software Engineer, AI/ML Systems Engineer, Distributed Systems Engineer (Microsoft, Stripe)  
**Deployment Policy:** Strict \$0.00 cloud spending authorization (Local verification prior to deployment)

---

## Executive Summary

Before deploying LedgerForge Intelligence to Microsoft Azure, we conducted an exhaustive, multi-gate end-to-end audit of the machine learning inference pipeline, model serialization provenance, React frontend telemetry dashboards, distributed resilience invariants, and .NET financial ledger independence.

### Key Audit Outcomes
1. **Model Reproducibility & Provenance (PASS):** All 7 models (supervised classifiers and unsupervised anomaly detectors) are trained deterministically on the pinned CardSim synthetic transaction stream (`eb8b73c`, seed=42, 8,856 transactions, 55/15/15/15 chronological partition).
2. **Artifact Serialization & Integrity (PASS):** Frozen model weights (`.joblib`) are verified with cryptographic SHA-256 digests recorded in `manifest.json`.
3. **Microservice Architecture & Security (PASS):** FastAPI inference service enforces Pydantic input validation, health checks, `/api/v1/ml/evaluation-artifacts`, and optional `X-API-Key` header authentication.
4. **React Dashboard Dynamic Binding (PASS):** Replaced hardcoded sample constants with dynamic binding to verified evaluation artifacts (`evaluationArtifacts.json`) and live inference endpoints (`predictLiveFraud`, `predictLiveAnomaly`) with real-time SHAP attributions.
5. **Double-Entry Ledger Independence (PASS):** Financial transfers commit double-entry ledger postings ($\sum \text{Debit} = \sum \text{Credit}$, \$0.00 discrepancy) strictly before or independent of advisory ML risk evaluation.
6. **Fail-Open Resilience (PASS):** When the ML service is unreachable or errors, transactions succeed with HTTP 201 Created and record `failed_open` advisory status without blocking customer transfers.
7. **Comprehensive Test Suite (PASS):** **664 total tests passing across all three runtime ecosystems** (.NET 10: 464, Python: 137, Playwright: 63), 0 failures.

---

## 1. Model Training & Reproducibility Matrix

The models were evaluated on the held-out chronological test partition ($N = 1,330$, fraud prevalence = $0.006$):

### Supervised Fraud Classifiers

| Model | Architecture | Calibration | Threshold | PR-AUC | ROC-AUC | F1 Score | FPR | Brier Score | Latency (1k) | SHA-256 Digest |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| **HistGradientBoosting** | Histogram-based Boosted Trees (sklearn) | Platt Sigmoid | 0.240 | **0.544** | **0.994** | **0.400** | 0.0030 | **0.0043** | 2.18 ms | `1793895b36da...` |
| **RandomForest** | Cost-Sensitive Bagging (100 Trees) | Platt Sigmoid | 0.240 | 0.283 | 0.981 | 0.333 | 0.0053 | 0.0049 | 11.03 ms | `37b5f38589e0...` |
| **LogisticRegression** | L2 Regularized with StandardScaler | Platt Sigmoid | 0.090 | 0.256 | 0.942 | 0.211 | 0.0068 | 0.0054 | **0.48 ms** | `cc5e4e6f1761...` |
| **RuleBaseline** | Domain Quantile Thresholds | Uncalibrated | 0.510 | 0.037 | 0.882 | 0.083 | 0.0113 | 0.0513 | **0.09 ms** | `2253fd07c4f1...` |

### Unsupervised Anomaly Detectors

| Model | Architecture | Complexity | Threshold | ROC-AUC | Precision | Recall | Latency (1k) | SHA-256 Digest |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| **Autoencoder** | PyTorch 7-layer Bottleneck ($5 \to 16 \to 4 \to 16 \to 5$, GELU) | 569 weights | 0.5387 MSE | 0.920 | 0.062 | 0.375 | 3.94 ms | `eaa64f512062...` |
| **Isolation Forest** | Random Tree Sub-sampling (100 Estimators, 3% contamination) | 100 trees | 0.5000 score | **0.938** | **0.103** | **0.500** | 5.11 ms | `189b6158b956...` |
| **Statistical MAD** | Robust Median Absolute Deviation (MAD) & Top-3 Z-Score | Heuristic | 0.3775 | 0.928 | 0.060 | 0.500 | **0.05 ms** | `5bb68e0e4b2d...` |

---

## 2. Model Persistence & SHA-256 Manifest

Model weights are serialized into `ml/artifacts/models/` and validated against `ml/artifacts/manifest.json`:
- `hist_gradient_boosting.joblib`: `1793895b36da690470611fb165e2af137128bb0b57ed435f71725b853c87d401`
- `random_forest.joblib`: `37b5f38589e08ed81682c17d683ba88cb30836524392ad72854be8624bd44aa7`
- `logistic_regression.joblib`: `cc5e4e6f17618d99bff569955abcad60339b9a7756e4f23eb6aa1e67f6b23ee8`
- `rule_baseline.joblib`: `2253fd07c4f1eb5832dfb7ed990301c00661b94b8fc477d069d8702062357e9a`
- `autoencoder.joblib`: `eaa64f512062902643407ebf329019bfb56b725fe9c194e99c565cc9f1e49c51`
- `isolation_forest.joblib`: `189b6158b95609dca4245ad69eac59bb8088381a4d869716e8b76eff301cd2f8`
- `statistical.joblib`: `5bb68e0e4b2d9663737f0bdd07d953d1bd09cbdfbfdcd975a1abd703d7591b31`

The `ModelRegistry` class verifies artifact presence upon initialization. In the absence of serialized files, it executes an automated fallback to deterministic online synthesis so the service remains fully operational in ephemeral CI/CD environments.

---

## 3. Transparency Matrix: Measured Artifacts vs. Illustrative Simulators

To eliminate any ambiguity during technical evaluations, the frontend interfaces strictly demarcate measured evaluation metrics from interactive demo simulators:

```
┌──────────────────────────────────────────────────────────────────────────────────────────────┐
│                                 TRANSPARENCY TAXONOMY                                        │
├───────────────────────────────┬──────────────────────────────────┬───────────────────────────┤
│ Element                       │ Data Source                      │ Visual Badge Indicator    │
├───────────────────────────────┼──────────────────────────────────┼───────────────────────────┤
│ Model Benchmark Table         │ Held-out test split (N=1,330)    │ [Verified Test Artifact]  │
│ Confusion Matrix Grid         │ Held-out test split (N=1,330)    │ [Artifact SHA: ...]       │
│ PR-AUC & ROC-AUC Scores       │ Held-out test split (N=1,330)    │ [Empirical Metric]        │
│ Feature Importance Bars       │ Base model gain / split weights  │ [Trained Split Weights]   │
│ Interactive Slider Workbench  │ Live FastAPI SHAP Inference      │ [● Live FastAPI ML (X ms)]│
│ Unsupervised Anomaly Curve    │ Live PyTorch Reconstruction MSE  │ [Live PyTorch Inference]  │
│ Fallback Demo Simulator       │ Calibrated polynomial formula    │ [○ Local Heuristic Mode]  │
└───────────────────────────────┴──────────────────────────────────┴───────────────────────────┘
```

---

## 4. Accounting Independence & Fail-Open Verification

Financial transactions and double-entry postings are completely decoupled from machine learning service health:

1. **Double-Entry Balancing ($\sum D = \sum C$):**
   In `PaymentRiskAssessmentService.cs`, the financial operation is executed via `transfers.TransferAsync(command)` inside the database transaction. Double-entry postings are balanced before risk telemetry is attached:
   $$\text{Debit}(ACC\text{-}CPY\text{-}9002) = \$145.50, \quad \text{Credit}(ACC\text{-}CHK\text{-}1001) = \$145.50, \quad \Delta = \$0.00$$

2. **Fail-Open Resilience Invariant:**
   If the Python ML service throws an HTTP 500, encounters network timeout, or is shut down:
   - The financial transfer completes successfully with **HTTP 201 Created**.
   - Account balances update without discrepancy.
   - The risk assessment record is stored with status `failed_open` and `risk_score = null`.
   - The user receives an explicit, honest explanation: *"Advisory ML risk evaluation was unavailable or failed open. The underlying financial transfer and balanced double-entry ledger postings completed normally."*
   - No fake risk scores or arbitrary defaults are invented.

---

## 5. Test Suite Verification Summary

| Ecosystem | Test Project / File | Tests | Passing | Failing | Duration |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **.NET 10** | `Banking.UnitTests.dll` | 201 | 201 | 0 | 0.35s |
| **.NET 10** | `Banking.IntegrationTests.dll` | 258 | 258 | 0 | 3m 08s |
| **.NET 10** | `Banking.ArchitectureTests.dll` | 5 | 5 | 0 | 0.08s |
| **Python** | `ml/tests/test_cardsim_research.py` | 123 | 123 | 0 | 7.12s |
| **Python** | `ml/tests/test_anomaly_and_explainability.py` | 5 | 5 | 0 | 0.82s |
| **Python** | `ml/tests/test_ml_service.py` | 9 | 9 | 0 | 1.22s |
| **Playwright** | `frontend/tests/*.spec.ts` (10 test suites) | 63 | 63 | 0 | 1m 06s |
| **TypeScript** | `npm --prefix frontend run build` | Typecheck | Clean | 0 | 0.08s |
| **TOTAL** | **Full Solution Regressions** | **664** | **664** | **0** | **100% Pass** |

---

## 6. Azure Deployment Architecture & Cost Schedule

### Proposed Azure Resource Topology
- **Resource Group:** `rg-ledgerforge-eastus`
- **Region:** `eastus` (or `eastus2`)
- **Application Hosting:** Azure Container Apps (ACA) on Consumption Plan (serverless microservices scale to zero when idle).
  - `ca-banking-api`: .NET 10 Minimal API container.
  - `ca-banking-worker`: Outbox processor background worker.
  - `ca-ml-service`: FastAPI Python ML inference microservice (CPU-optimized, scikit-learn & PyTorch).
  - `ca-frontend`: Nginx Alpine container serving static React SPA.
- **Database:** Azure Database for PostgreSQL Flexible Server (`Standard_B1ms` burstable SKU).
- **Messaging:** External RabbitMQ (CloudAMQP Lemur free tier or in-cluster lightweight RabbitMQ).
- **Log Analytics:** Workspace on per-GB consumption plan (with 30-day retention and 0.5 GB daily cap).

### Itemized Estimated Monthly Cost Schedule

| Resource | Service / SKU | Specs | Allocation | Estimated Monthly Cost |
| :--- | :--- | :--- | :--- | :--- |
| **PostgreSQL Flexible Server** | `Standard_B1ms` (Burstable) | 1 vCore, 2 GiB RAM, 32 GiB Storage | Primary database | \$12.14 / month |
| **Container Apps (Backend API)** | Consumption Tier | 0.5 vCore, 1.0 GiB RAM (scale 0-2) | 180k reqs / mo | \$0.00 (within free grant) |
| **Container Apps (ML Service)** | Consumption Tier | 0.5 vCore, 1.0 GiB RAM (scale 0-2) | 50k reqs / mo | \$0.00 (within free grant) |
| **Container Apps (Worker)** | Consumption Tier | 0.25 vCore, 0.5 GiB RAM (scale 0-1) | Background jobs | \$0.00 (within free grant) |
| **Container Apps (Frontend SPA)**| Consumption Tier / Static Web | Nginx Alpine / Static Web Apps | Static delivery | \$0.00 (within free grant) |
| **Message Broker** | CloudAMQP (RabbitMQ) | Lemur Shared Plan (1M msgs/mo) | Outbox broker | \$0.00 (Free Community Tier) |
| **Log Analytics Workspace** | Per-GB Consumption | Daily Cap: 0.5 GB/day | Telemetry & Logs | \$0.00 (within 5 GB free) |
| **Container Registry (ACR)** | Basic Tier | 10 GiB storage | Docker image registry | \$5.00 / month |
| **TOTAL ESTIMATED MONTHLY** | — | — | — | **\$17.14 / month** |
| **Azure for Students Credit** | Sponsored Credit (\$100/yr) | Applied against PostgreSQL & ACR | Balance deduction | **\$0.00 Net Out-of-Pocket** |

### Pre-Deployment Checklist
- [x] All 664 automated unit, integration, architecture, ML, and Playwright tests passing.
- [x] Model weights serialized, frozen, and SHA-256 verified.
- [x] ML microservice secured with `X-API-Key` authentication header.
- [x] Accounting independence verified: Double-entry parity strictly enforced ($\Delta = \$0.00$).
- [x] Fail-open resilience verified: ML service disconnection does not abort transactions.
- [x] Frontend dashboards dynamically bound to real evaluation artifacts.
- [x] Zero-dependency static fallback embedded for offline or sandboxed browser execution.
- [x] Docker compose and multi-stage container build definitions verified.
- [x] Strict \$0.00 cloud spending authorization preserved (no live Azure resources provisioned without explicit user instruction).
