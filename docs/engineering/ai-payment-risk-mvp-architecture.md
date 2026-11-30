# LedgerForge — End-to-End AI Payment Risk MVP & Azure Deployment Architecture

**Status:** Implemented & Verified End-to-End in Browser & Docker (Phase G & Phase H)  
**Scope:** Educational graduate-student portfolio project (non-commercial, fictional financial data)

---

## 1. End-to-End Workflow Overview

LedgerForge connects offline payment-card fraud research to a live, auditable double-entry banking workflow and an evidence-grounded AI investigator:

```mermaid
flowchart LR
    UI["React Demo UI\n(PaymentRiskView)"]
    API["ASP.NET Core API\n(RiskController)"]
    SVC["PaymentRiskAssessmentService\n(Fail-Open Orchestrator)"]
    XFER["TransferService\n(Idempotent + Double-Entry Ledger)"]
    EVAL["CardSimJsonModelEvaluator\n(In-Process CPU HGB + Platt Sigmoid)"]
    DB[("PostgreSQL\ntransfers / journal_entries /\npayment_risk_assessments")]
    AI["CustomerMoneyAssistant &\nTransferInvestigator"]

    UI -->|"1. POST /api/v1/risk/simulated-card-transactions\n(Idempotency-Key)"| API
    API --> SVC
    SVC -->|"2. Atomic transfer + journal + outbox"| XFER
    XFER --> DB
    SVC -->|"3. Advisory CPU inference\n(fail-open try/catch)"| EVAL
    SVC -->|"4. Persist assessment\n(evaluated / failed_open)"| DB
    UI -->|"5. POST /api/v1/risk/assessments/{id}/explain"| API
    API --> AI
    AI -->|"Read-only snapshot:\nexplain_my_transaction /\ninspect_risk_assessment"| DB
```

---

## 2. Offline CardSim Training & Model Artifact Export

- **Upstream Simulator:** Pinned CardSim (`eb8b73cf78a6f3267c219417a79b9d1e4d8c9c5e`), a Bayesian payment-card fraud simulator parameterized by the Federal Reserve Diary of Consumer Payment Choice (DCPC).
- **Dataset & Partitioning (`seed=42, n_payers=1000, n_days=60`):**
  - `59,757` chronologically ordered transactions (`604` fraud, `1.0108%` prevalence).
  - Strict chronological 4-way split (`55%` Train / `15%` Calibration / `15%` Validation / `15%` Test) with zero future leakage.
- **Selected MVP Model (`cardsim-hgb-baseline-sigmoid-v1`):**
  - `HistGradientBoostingClassifier` (38 trees) calibrated via Platt scaling (`CalibratedClassifierCV(method="sigmoid")` on the held-out Calibration partition using `FrozenEstimator` and `PredefinedSplit`).
  - **Pre-Authorization Feature Schema (`cardsim-baseline-5f-v1`):**
    1. `amount` (`USD > 0`)
    2. `credit_card` (`0 = Debit`, `1 = Credit`)
    3. `remote` (`0 = In-Person POS`, `1 = Remote Card-Not-Present`)
    4. `hour` (`0..23 UTC`)
    5. `distance` (`Euclidean merchant distance >= 0`)
  - **Held-Out Test Partition Metrics (`8,964` transactions, `90` positive):**
    - **PR-AUC:** `0.7537`
    - **ROC-AUC:** `0.9953`
    - **Recall @ 1% FPR:** `0.8667`
    - **Brier Score:** `0.0049`
    - **Expected Calibration Error (ECE):** `0.0031`
    - **Validation F1-Optimal Review Threshold:** `0.46` (`Precision = 0.6977`, `Recall = 0.6667`, `F1 = 0.6818`, `FPR = 0.0029`)
- **Dual Artifact Export (`ml/src/ledgerforge_ml/cardsim/inference.py`):**
  - `ml/artifacts/cardsim_mvp/hist_gradient_boosting_baseline_sigmoid.joblib`: Standard `scikit-learn` estimator.
  - `ml/artifacts/cardsim_mvp/cardsim_hgb_baseline_sigmoid_v1.json` (and embedded resource in `Banking.Infrastructure`): Portable 38-tree structure + Platt scaling parameters (`a = -1.023828`, `b = 3.483199`) + non-fraud training median baseline (`amount = 12.40, credit_card = 0, remote = 0, hour = 12, distance = 84.8764`) + SHA-256 provenance manifest.

---

## 3. In-Process CPU Runtime Inference & Counterfactual Attribution

Instead of deploying a second Python microservice container (which would double Azure Container Apps memory/CPU consumption and introduce network timeout failure modes), `Banking.Infrastructure` evaluates the exported `cardsim_hgb_baseline_sigmoid_v1.json` specification directly in C# (`CardSimJsonModelEvaluator`):

1. **Bit-Exact Numerical Parity:** Both Python (`scikit-learn`) and .NET (`CardSimJsonModelEvaluator`) evaluate:
   $$\text{raw}(x) = b_0 + \sum_{t=1}^{38} \text{Tree}_t(x), \quad P(\text{fraud} \mid x) = \frac{1}{1 + \exp(a \cdot \text{raw}(x) + b)}$$
   Automated tests in both `pytest` and `xUnit` verify parity within `1e-14` (`< 1e-6` after 6-decimal rounding).
2. **Single-Feature Counterfactual Attribution:** For each of the 5 features $i \in \{1..5\}$, the evaluator computes the counterfactual probability when feature $i$ is replaced by its non-fraud training median $x^{\text{ref}}_i$:
   $$\Delta p_i = P(\text{fraud} \mid x) - P(\text{fraud} \mid x_{-i}, x^{\text{ref}}_i)$$
   This executes in `< 0.1 ms` on CPU (6 passes over 38 trees) and provides grounded, model-derived feature attributions.
3. **Advisory Risk Categories:**
   - `Low` (`StandardMonitoring`): `score < 0.15`
   - `Medium` (`ElevatedMonitoring`): `0.15 <= score < 0.46`
   - `High` (`ReviewRecommended`): `score >= 0.46`

---

## 4. Fail-Open Double-Entry Ledger Integration

- **Financial Integrity First:** When a demo session submits `POST /api/v1/risk/simulated-card-transactions` with an `Idempotency-Key`, `PaymentRiskAssessmentService` executes the real `ITransferService.TransferAsync` from the customer's Demo Checking account to the session's isolated fictional merchant counterparty account.
- **Preserved Invariants:**
  - Account-level locking (`AccountLocks.AcquireAsync`)
  - Event store append + account read-model projection update
  - Balanced double-entry journal (`LedgerPoster.StageTransferJournalAsync`, `Debit == Credit` in USD minor units)
  - Transactional outbox event (`TransferCompletedIntegrationEvent`)
  - Idempotency record (`IdempotencyRecords`)
- **Fail-Open Post-Transaction Advisory Design:** The workflow is explicitly a **post-transaction advisory assessment** using 5 pre-authorization-compatible transaction features (`amount`, `credit_card`, `remote`, `hour`, `distance`). `ITransferService.TransferAsync` commits the idempotent transfer and double-entry ledger postings first, and ML risk evaluation then runs inside an isolated `try/catch` block. It never blocks payment authorization. If the ML evaluator throws or is unavailable, the financial transfer remains committed and `payment_risk_assessments` records `status = "failed_open"` and `advisory_decision = "UnavailableFailOpen"`.

---

## 5. Evidence-Grounded Agentic AI Explanation

- **Customer Money Assistant (`explain_my_transaction`):** `CustomerMoneyEvidenceReader.ExplainTransactionAsync` joins `payment_risk_assessments` and `journal_entries` inside a `RepeatableRead` `READ ONLY` transaction, returning verified ledger facts, the full `riskAssessment` object, and a dedicated `"risk_assessment"` `AssistantEvidenceCard`.
- **Admin Transfer Investigator (`inspect_risk_assessment`):** `TransferInvestigationEvidenceReader` exposes `inspect_risk_assessment` (`InvestigationTools.RiskAssessment`) alongside `inspect_payment`, `inspect_journal`, `inspect_delivery`, and `inspect_idempotency`.
- **Citation Verification & Deterministic Fallback:** `POST /api/v1/risk/assessments/{operationId}/explain` invokes `ICustomerMoneyAssistant` when OpenAI is configured and falls back to deterministic evidence synthesis over `ICustomerMoneyEvidenceReader` (`E1`) when running without external API keys.

---

## 6. Low-Cost Azure MVP Deployment Architecture

To avoid the **$9.00/month Azure Static Web Apps Standard plan** required for linked Container Apps backends, LedgerForge uses a **single colocated web container** in Azure Container Apps:

| Component | Azure Resource / SKU | Est. Monthly Cost (USD) |
|---|---|---|
| **Web + API + In-Process ML** | Azure Container Apps (`0.25 vCPU, 0.5 GiB RAM`, scale `0–1`, colocated `wwwroot` React SPA + `Banking.Api` + embedded CardSim model) | **$0.00 – $3.00** (covered by ACA free grant of 180k vCPU-s / 360k GiB-s) |
| **Database** | Azure Database for PostgreSQL Flexible Server (`Burstable B1ms`, 32 GiB storage) | **$0.00** (12-month Azure Free Account / Student credits) or **~$13.00 – $16.00** pay-as-you-go |
| **Migrations** | One-time pre-deployment command (`dotnet Banking.Api.dll --migrate-only`) with `Database__ApplyMigrationsOnStartup=false` on web replicas | **$0.00** |
| **Container Registry** | GitHub Container Registry (`ghcr.io`) or Azure Container Registry Basic | **$0.00** (`ghcr.io`) or **~$5.00** (ACR Basic) |

**Estimated Total Monthly Portfolio Cost:** **$0.00 – $5.00/month** on Azure for Students / Free Tier (or **~$15.00 – $20.00/month** on standard pay-as-you-go).
