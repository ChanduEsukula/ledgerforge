# LedgerForge — Student Portfolio Demonstration & Interview Guide

**Author:** Chandu Esukula  
**Target Roles:** Backend Engineering, Payments Engineering, Distributed Systems, and Applied AI/ML Engineering (Microsoft, Stripe, and peer companies)  
**Scope:** Non-commercial graduate-student portfolio project using fictional financial data and simulated payment-card fraud data.

---

## 1. Public & Local Demo Entry Points

- **Hosted Azure Single-Origin Entry Point (Once Approved & Deployed):**
  `https://ledgerforge-api.<environment-id>.eastus2.azurecontainerapps.io/`
- **Local Single-Origin Docker Entry Point (Zero External Cloud Dependency):**
  `http://127.0.0.1:5000/`

Both entry points run the exact same multi-stage container image (`src/Banking.Api/Dockerfile`), serving the React 19 / Vite single-page application from `/app/wwwroot` and the .NET 10 REST API (`/api/v1/*`) on a single origin with in-process CPU CardSim fraud-risk inference.

---

## 2. Step-by-Step Live Interview Walkthrough (5 Minutes)

### Step 1: Start an Isolated Fictional Demo Session
1. Open the application root URL (`/`).
2. Click **Launch Interactive Demo** in the top navigation or hero banner.
3. Behind the scenes, the browser sends `POST /api/v1/demo/sessions`, which:
   - Enforces per-IP hourly and global daily provisioning limits (`DemoSessionService`).
   - Creates an ephemeral synthetic customer with a 15-minute JWT (`demo_write_budget = 20`).
   - Opens two accounts (**Demo Checking** and **Demo Savings**) and seeds an initial **$1,000.00 USD** deposit into Demo Checking via a balanced double-entry journal entry (`Debit` System Cash Asset / `Credit` Customer Checking Liability).

### Step 2: Run the Three CardSim Payment-Risk Scenarios
1. In the left sidebar, click **Payment Risk AI** (`Payment Risk & AI Investigation`).
2. Test each of the three CardSim presets by clicking the preset button and then clicking **Submit simulated card transaction**:

| Preset Button | Simulated Card Features (`cardsim-baseline-5f-v1`) | Calibrated Score (`cardsim-hgb-baseline-sigmoid-v1`) | Category & Advisory Decision | Primary Counterfactual Risk Drivers ($\Delta p_i$ vs. Non-Fraud Median) |
| :--- | :--- | :--- | :--- | :--- |
| **1. Routine Local POS (Low Risk)** | `amount = 28.50`, `creditCard = 0 (Debit)`, `remote = 0 (POS)`, `hour = 14 UTC`, `distance = 3.2` | **`0.03% (0.0003)`** (`0.000254`) | **`Low`** · `StandardMonitoring` (`< 0.15`) | None above baseline (`hour=14`, `remote=0`, `amount=28.50` match routine daytime POS behavior) |
| **2. Late-Night Remote Debit (Medium Risk)** | `amount = 31.95`, `creditCard = 0 (Debit)`, `remote = 1 (CNP)`, `hour = 3 UTC`, `distance = 80.0` | **`29.70% (0.2970)`** (`0.297004`) | **`Medium`** · `ElevatedMonitoring` (`0.15 .. 0.46`) | `hour = 3` ($\Delta +0.2957$), `remote = 1` ($\Delta +0.2542$) |
| **3. High-Amount Nocturnal CNP (High Risk)** | `amount = 240.00`, `creditCard = 1 (Credit)`, `remote = 1 (CNP)`, `hour = 2 UTC`, `distance = 45.0` | **`53.78% (0.5378)`** (`0.537800`) | **`High`** · `ReviewRecommended` ($\ge 0.46$) | `amount = 240.00` ($\Delta +0.5311$), `hour = 2` ($\Delta +0.5250$), `remote = 1` ($\Delta +0.3422$) |

### Step 3: Inspect the Linked Double-Entry Ledger Operation
1. Observe the **Operation ID** displayed on the `ADVISORY RISK ASSESSMENT` card (for example, `10460d2f-38ce-400a-a95b-a44f5cf611d4`). This `operationId` is the exact `transferId` of the committed financial transfer.
2. Click **Overview** or **Transaction History** in the left sidebar:
   - **Demo Checking** balance has decreased by the exact sum of the three simulated card transactions (`1,000.00 - 28.50 - 31.95 - 240.00 = 699.55 USD`).
   - Even the **High Risk (`ReviewRecommended`)** transaction completed and posted to the ledger because risk scoring is strictly **post-transaction advisory and fail-open**.
3. In PostgreSQL (`journal_entries`, `journal_postings`, `payment_risk_assessments`, `transfer_audit_receipts`), every simulated card transaction has:
   - `2` balanced `journal_postings` in integer USD minor units (`Debit` Customer Checking Liability + `Credit` Counterparty Liability, net sum = `0`).
   - `1` transactional outbox event (`TransferCompletedIntegrationEvent`) published to RabbitMQ and verified asynchronously by `Banking.Worker` into `transfer_audit_receipts`.

### Step 4: Request an Evidence-Grounded AI Explanation
1. Return to **Payment Risk AI**, select the **High Risk** assessment in the table, and click **Ask AI why this transaction was assessed**.
2. Inspect the **EVIDENCE-GROUNDED AI EXPLANATION** panel (`POST /api/v1/risk/assessments/{operationId}/explain`):
   - **Verified Findings:** Every claim cites `[E1]` (`explain_my_transaction`), referencing the exact `operationId`, committed `240.00 USD` amount, double-entry journal verification, model version `cardsim-hgb-baseline-sigmoid-v1`, calibrated score `0.5378`, thresholds (`elevated >= 0.15`, `review >= 0.46`), and top counterfactual upward drivers (`amount=240`, `hour=2`).
   - **Observed Evidence Cards:** Displays `[E1] Transfer · 240.00 USD` (`transaction_explanation`) and `[E1] Advisory Risk Assessment · High (ReviewRecommended)` (`risk_assessment`).
   - **Deterministic Fallback:** When running without an external OpenAI API key (`MoneyAssistant__Enabled=false`), the endpoint uses the exact same read-only `explain_my_transaction` (`E1`) tool to synthesize a deterministic, citation-verified explanation at `$0.00` external API cost.

---

## 3. Model, Dataset, and Architectural Limitations (Honest Disclosure)

1. **Post-Transaction Advisory Semantics (Not Pre-Authorization Blocking):**
   - `PaymentRiskAssessmentService.SimulateCardTransactionAsync` commits the idempotent transfer and double-entry ledger postings **first** (`ITransferService.TransferAsync`), then evaluates the 5 pre-authorization-compatible CardSim features on CPU inside a fail-open `try/catch` block. It never blocks or reverses payment authorization.
2. **Synthetic Data Generating Process (CardSim + DCPC):**
   - Trained on `59,757` simulated transactions (`1.01%` fraud prevalence) generated by upstream CardSim (`jeffallen13/cardsim` commit `eb8b73cf78a6f3267c219417a79b9d1e4d8c9c5e`), a Bayesian network parameterized by the Federal Reserve Diary of Consumer Payment Choice (DCPC). Synthetic distributions do not capture adversarial concept drift, card testing rings, or merchant collusion found in live production traffic.
3. **Memoryless 5-Feature Baseline Schema (`cardsim-baseline-5f-v1`):**
   - Because upstream CardSim's mathematical fraud likelihood ratio depends only on current-transaction marginals (`amount`, `credit_card`, `remote`, `hour`, `distance`), rolling historical velocity features added variance without improving tree-model PR-AUC in offline ablation experiments (`0.7537` baseline vs. `0.6840` engineered). Real production payment-risk models combine transaction marginals with stateful cardholder velocity, device fingerprint, and merchant graph signals.
4. **Advisory Probability vs. Ground-Truth Proof:**
   - A high calibrated risk score (`0.5378`) indicates statistical similarity to simulated fraud patterns in the training distribution and recommends human/operator review (`ReviewRecommended`); it does not prove fraud.

---

## 4. Key Interview Talking Points

- **Why Double-Entry Integer Minor Units + Idempotency Keys?**
  - Floating-point arithmetic introduces rounding drift; LedgerForge enforces `amount_minor_units > 0` (`bigint`) and balanced `Debit == Credit` journal postings inside PostgreSQL ACID transactions guarded by ordered account locks (`AccountLocks.AcquireAsync`) and client-to-server `Idempotency-Key` replay protection.
- **Why In-Process CPU Tree Evaluation (`CardSimJsonModelEvaluator`) Instead of a Python Microservice?**
  - Exporting the fitted 38-tree `HistGradientBoostingClassifier` and Platt scaling parameters (`a = -1.023828`, `b = 3.483199`) to a SHA-256-verified JSON specification (`cardsim_hgb_baseline_sigmoid_v1.json`) yields bit-exact probability parity with Python `scikit-learn` (`max diff < 1e-14`), `< 0.1 ms` CPU latency, exact 5-feature counterfactual attributions in 6 tree passes, and `$0/month` extra container cost.
- **Why Temporal 4-Way Splitting (`Train / Calibration / Validation / Test`) and Platt Scaling?**
  - Under `1.01%` class imbalance, uncalibrated models distort posterior probabilities (`ECE = 0.1327` for uncalibrated Logistic Regression). Fitting Platt scaling on an isolated chronological Calibration fold reduced `HistGradientBoosting` test `ECE` to `0.0031` (`Brier = 0.0049`, `PR-AUC = 0.7537`, `ROC-AUC = 0.9953`, `Recall@1%FPR = 0.8667`), enabling meaningful probability thresholds (`0.15` Elevated, `0.46` Review).
- **How Does the Agentic AI Avoid Hallucinating Financial Facts?**
  - Both `CustomerMoneyAssistant` and `TransferInvestigator` execute strictly over `RepeatableRead` `READ ONLY` database snapshots, strip/bound untrusted free-text memos, validate that every finding cites a real observed `evidenceId` (`E1`, `E2`, ...), and fall back to deterministic evidence synthesis when external LLMs are unavailable.
