# LedgerForge ML — PaySim Fraud Detection Foundation (`ledgerforge-ml`)

This package implements the leakage-safe, reproducible fraud-detection machine-learning pipeline and advisory prediction contract for **LedgerForge**.

> **Advisory-Only Financial Invariant:** All probability scores and risk classifications produced by `ledgerforge-ml` are strictly **advisory telemetry** (`is_advisory_only = True`, `authoritative_accounting_impact = "NONE"`). They never move money, mutate account balances, or override double-entry ledger invariants in `Banking.Domain` or `Banking.Infrastructure`.

---

## 1. Phase 1 Architectural Findings: Source CSV vs. Imported Database Records

Before designing this pipeline, the existing `.NET 10` backend (`Banking.Domain`, `Banking.Application`, `Banking.Infrastructure`) was audited:

1. **Exact PaySim CSV Schema (`src/Banking.Infrastructure/PaySim/PaySimCsvParser.cs`):**
   - Header: `step,type,amount,nameOrig,oldbalanceOrg,newbalanceOrig,nameDest,oldbalanceDest,newbalanceDest,isFraud,isFlaggedFraud`
   - Enforces 11 columns, positive non-decreasing `step` (`step >= lastValidStep`), positive `amount <= 999,999,999.99` with at most 2 decimal places, non-negative balances with at most 2 decimal places, binary `isFraud` / `isFlaggedFraud` in `{0, 1}`, and customer prefix `'C'` on both `nameOrig` and `nameDest` for `TRANSFER` rows.
2. **Why Offline Training Must Read the Source PaySim CSV (Not LedgerForge Database Tables):**
   - In [`PaySimImportService.cs`](../src/Banking.Infrastructure/PaySim/PaySimImportService.cs), Milestone 1 executes **only** `TRANSFER` rows through `ITransferService.TransferAsync`.
   - All `CASH_OUT`, `PAYMENT`, `CASH_IN`, and `DEBIT` rows are skipped (`OutcomeStatus = "SkippedUnsupportedType"`) and never enter `transfers_read_model`, `journal_entries`, or `statement_entries_read_model`.
   - Furthermore, even among `TRANSFER` rows, transactions where a participant's simulated LedgerForge balance is lower than `amount` are rejected (`OutcomeStatus = "RejectedInsufficientFunds"`), and self-transfers are rejected (`OutcomeStatus = "RejectedBusinessRule"`).
   - **Selection Bias Impact:** In the canonical PaySim dataset, fraud occurs across both `TRANSFER` and `CASH_OUT` transactions. Training only on committed database transfers in `transfers_read_model` would discard 100% of `CASH_OUT` frauds, exclude normal background transaction types (`PAYMENT`, `CASH_IN`, `DEBIT`), and condition the training distribution on LedgerForge's Phase-A bootstrap funding rules.
   - **Architectural Decision:** Offline training ingests the **source PaySim CSV** directly via `ledgerforge_ml.data.load_paysim_csv`, using the same source columns and monetary limits, with a stricter supported-type and participant-prefix policy. The .NET parser accepts arbitrary non-empty types and only requires customer prefixes for TRANSFER; Python restricts types to the five PaySim categories and C/M participant prefixes.

---

## 2. Package Layout

```text
ml/
├── .gitignore
├── README.md
├── pyproject.toml
├── requirements.txt
├── src/
│   └── ledgerforge_ml/
│       ├── __init__.py
│       ├── data.py       # PaySim CSV parser, SHA-256 hashing, schema & row validation
│       ├── features.py   # Pre-authorization feature policy, leakage guards, sklearn Pipeline
│       ├── splits.py     # Deterministic chronological step-boundary train/val/test split
│       ├── evaluate.py   # Validation-only threshold tuning, PR-AUC, confusion matrix, ECE/Brier
│       ├── train.py      # Reproducible CLI & multi-model training orchestrator
│       └── predict.py    # Advisory FraudPredictor contract, SHA-256 verification, error handling
└── tests/
    ├── conftest.py
    ├── fixtures/
    │   └── paysim_synthetic_fixture.csv
    ├── test_data.py
    ├── test_features_and_leakage.py
    ├── test_predict.py
    ├── test_splits.py
    └── test_train_and_evaluate.py
```

---

## 3. Scoring-Time Feature Availability Policy (`paysim-preauth-v1`)

To prevent target and post-settlement leakage, `ledgerforge_ml.features` enforces a strict pre-authorization feature policy:

| Column / Feature | Policy Status | Rationale |
| :--- | :--- | :--- |
| `step` | **Permitted** | Simulation hour index (`>= 1`); used for chronological ordering and cyclical time features (`hour_of_day`, `day_of_week`). |
| `type` | **Permitted** | One-hot encoded (`CASH_IN`, `CASH_OUT`, `DEBIT`, `PAYMENT`, `TRANSFER`) inside the fitted `ColumnTransformer`. |
| `amount` | **Permitted** | Transaction amount (`amount`, `log1p_amount`, balance ratios). |
| `oldbalanceOrg` | **Permitted** | Pre-transaction source balance (`oldbalanceOrg`, `log1p_oldbalance_org`, `orig_balance_zero_flag`, `is_full_balance_drain`, `amount_exceeds_oldbalance_org`). |
| `oldbalanceDest` | **Permitted (Configurable)** | Pre-transaction destination balance (`oldbalanceDest`, `log1p_oldbalance_dest`, `dest_balance_zero_flag`). Can be disabled via `--no-dest-balance`. |
| `nameOrig`, `nameDest` | **Prefix Role Only** | Raw account strings (`C123...`, `M456...`) are **never** memorized or target/one-hot encoded. Only the merchant role indicator (`dest_is_merchant = nameDest.startswith('M')`) is extracted. |
| `isFraud` | **Excluded (Target)** | Supervised classification label (`0` or `1`). Passing `isFraud` inside feature matrix `X` raises `FeatureLeakageError`. |
| `newbalanceOrig` | **Excluded (Leakage)** | Post-transaction balance known only after execution/settlement; in PaySim, `oldbalanceOrg - amount != newbalanceOrig` directly leaks synthetic fraud injection. |
| `newbalanceDest` | **Excluded (Leakage)** | Post-transaction destination balance known only after settlement. |
| `isFlaggedFraud` | **Excluded (Policy)** | PaySim static rule indicator excluded in baseline. |

### Assumptions on Online Balance Availability in LedgerForge
- **`oldbalanceOrg` (Source Account Pre-Transaction Balance):** Available synchronously in LedgerForge's online transfer path via `accounts_read_model.balance` prior to executing `ITransferService.TransferAsync`.
- **`oldbalanceDest` (Destination Account Pre-Transaction Balance):**
  - For **internal account-to-account transfers (`TRANSFER`)** within LedgerForge, the destination account is a local customer account whose pre-transaction `AccountReadModel.Balance` can be read by the backend service layer (not exposed to the sender API caller).
  - For **external payment rails** (e.g., outbound Pix/ACH to an external institution), the counterparty's pre-transaction balance is unknown. For those deployments, `PaySimPreAuthFeatureExtractor(include_dest_balance=False)` (or CLI `--no-dest-balance`) zeroes out destination balance features during both training and inference.

---

## 4. Setup and Reproduction Instructions

### 4.1 Environment & Dependencies
Requires **Python 3.11+**; the pinned environment was verified on Python 3.13.7, not across all supported Python versions. All dependencies are pinned in [`requirements.txt`](./requirements.txt) and declared in [`pyproject.toml`](./pyproject.toml):

```bash
# Install ledgerforge-ml in editable mode (using existing environment packages)
python3 -m pip install --no-build-isolation --no-deps -e ml

# Or in a fresh virtual environment:
python3 -m venv ml/.venv
source ml/.venv/bin/activate
pip install -r ml/requirements.txt
pip install --no-build-isolation --no-deps -e ml
```

### 4.2 Run Automated Test Suite
```bash
pytest ml/tests -v
```

The complete suite requires upstream `cardsim` and its bundled DCPC CSV resources. `requirements.txt` now includes the exact existing research revision `eb8b73cf78a6f3267c219417a79b9d1e4d8c9c5e`; installing only the base `pyproject.toml` dependencies does not provide that simulator. The [upstream package definition](https://github.com/jeffallen13/cardsim/blob/eb8b73cf78a6f3267c219417a79b9d1e4d8c9c5e/pyproject.toml) includes those resources. Install the pinned requirements in an isolated environment before running the full suite. Missing upstream data is a prerequisite failure, not grounds to silently enable the synthetic fallback or skip scientific reproducibility tests. This preserves an existing research integration; it adds no LLM functionality.

### 4.3 Run Reproducible Training CLI
```bash
python3 -m ledgerforge_ml.train \
  --data ml/tests/fixtures/paysim_synthetic_fixture.csv \
  --output ml/artifacts/baseline_run \
  --seed 42 \
  --primary-model random_forest \
  --models rule_baseline logistic_regression random_forest hist_gradient_boosting
```

Generated artifacts in the `--output` directory (excluded from git via `ml/.gitignore`):
- `model.joblib` — Primary fitted scikit-learn `Pipeline` bundled with feature schema and validation threshold metadata.
- `models/<model_name>.joblib` — Individual candidate model bundles (`rule_baseline`, `logistic_regression`, `random_forest`, `hist_gradient_boosting`).
- `manifest.json` — Reproducibility manifest containing `model_version`, `feature_schema_version`, `threshold_version`, `selected_threshold`, `input_dataset_sha256`, `artifact_sha256`, `training_config`, `dependencies`, and `split_manifest`.
- `metrics.json` — Full train, validation, and test metrics (PR-AUC, ROC-AUC, precision, recall, F1, FPR, confusion matrix, Brier score, log loss, ECE calibration bins, and alert volume).

### 4.4 Measured Baseline Results on Synthetic Fixture (`seed=42`)
> **Disclaimer:** Evaluated on the 240-row synthetic PaySim fixture (`steps 1..14` train = 168 rows, `steps 15..17` validation = 36 rows, `steps 18..20` test = 36 rows). Synthetic PaySim metrics validate pipeline correctness and leakage controls only and do not represent production fraud-detection performance.

| Model Family | Val Threshold (`val-f1-v1`) | Val PR-AUC | Val F1 | Test PR-AUC | Test Precision | Test Recall | Test F1 | Test FPR | Test Brier | Test ECE | Test Alerts |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: |
| `rule_baseline` | `0.1100` | `0.9306` | `0.8571` | `0.9762` | `0.8571` | `1.0000` | `0.9231` | `0.0333` | `0.0264` | `0.0658` | `7 / 36 (19.4%)` |
| `logistic_regression` | `0.6835038060386277` | `1.0000` | `1.0000` | `1.0000` | `1.0000` | `1.0000` | `1.0000` | `0.0000` | `0.0033` | `0.0205` | `6 / 36 (16.7%)` |
| `random_forest` | `0.3916250884240294` | `1.0000` | `1.0000` | `1.0000` | `1.0000` | `1.0000` | `1.0000` | `0.0000` | `0.0002` | `0.0076` | `6 / 36 (16.7%)` |
| `hist_gradient_boosting` | `0.999892218539834` | `1.0000` | `1.0000` | `1.0000` | `1.0000` | `1.0000` | `1.0000` | `0.0000` | `0.0277` | `0.0278` | `6 / 36 (16.7%)` |

---

## 5. Python Prediction Contract (`ledgerforge_ml.predict`)

```python
from ledgerforge_ml.predict import FraudPredictor

predictor = FraudPredictor.from_artifact_dir(
    "ml/artifacts/baseline_run",
    trusted=True,  # Only artifacts produced and stored under your control
    allowed_online_types={"TRANSFER"},  # Optional: restrict to LedgerForge Milestone 1 online types
)

result = predictor.predict_transaction({
    "step": 18,
    "type": "TRANSFER",
    "amount": 125000.00,
    "nameOrig": "C123456789",
    "oldbalanceOrg": 125000.00,
    "nameDest": "C987654321",
    "oldbalanceDest": 0.00,
})

print(result.to_json())
```

Example structured output:
```json
{
  "authoritative_accounting_impact": "NONE",
  "errors": [],
  "feature_schema_version": "paysim-preauth-v1",
  "is_advisory_only": true,
  "model_version": "lf-paysim-fraud-v1.0.0+<run-specific-hash>",
  "probability_score": 0.993357,
  "reason": "Advisory fraud probability 0.9934 >= high-risk threshold 0.3916.",
  "review_threshold": 0.195812,
  "risk_decision": "ADVISORY_HIGH_RISK",
  "selected_threshold": 0.3916250884240294,
  "status": "SCORED",
  "threshold_version": "val-f1-v1"
}
```

---

## 6. Future .NET Backend Integration Options

When integrating `ledgerforge-ml` with the `.NET 10` backend (`Banking.Application` / `Banking.Infrastructure`), the scoring adapter must implement an application-layer port (e.g., `IFraudRiskScoringService`) invoked strictly **as an advisory telemetry observer** without modifying `TransferService` accounting logic or PostgreSQL transaction atomicity.

### Option 1: In-Process ONNX Runtime within .NET (`Microsoft.ML.OnnxRuntime`)
- **Architecture:**
  - Export the fitted scikit-learn pipeline (`LogisticRegression` / `RandomForestClassifier`) to an `.onnx` model graph alongside `manifest.json`.
  - Load `InferenceSession` as a singleton in `Banking.Infrastructure` using `Microsoft.ML.OnnxRuntime`.
  - Re-implement the deterministic feature formulas from `PaySimPreAuthFeatureExtractor` in C# (`PaySimPreAuthFeatureVectorBuilder.cs`) and verify parity via shared golden test vectors between `pytest` and `xUnit`.
- **Pros:**
  - Sub-millisecond in-process latency (~0.1–0.5 ms per transaction) with zero network hops.
  - No additional container or sidecar process required in `docker-compose.ledgerforge.yml`.
- **Cons / Risks:**
  - Requires maintaining bit-exact parity between Python `PaySimPreAuthFeatureExtractor` and C# feature computation (or embedding custom ONNX operators).
  - Native C++ `onnxruntime` binary lifecycle is coupled to the `.NET` API process.

### Option 2: Isolated FastAPI Inference Service (`ledgerforge-ml-service`)
- **Architecture:**
  - Wrap `FraudPredictor` in a minimal, stateless FastAPI service running in its own container (`POST /internal/v1/fraud/score`).
  - `Banking.Infrastructure` calls the service via a typed `HttpClient` with a strict timeout (e.g., `150 ms`) and fail-open fallback (`PredictionStatus.MODEL_ERROR` $\rightarrow$ log advisory degradation, proceed with normal ledger execution).
- **Pros:**
  - **100% Training-Serving Feature Parity:** Uses the exact same Python `FraudPredictor` and `PaySimPreAuthFeatureExtractor` code path used during offline training and `pytest` verification—zero feature-skew risk between Python and C#.
  - **Process & Memory Isolation:** Python ML dependencies and model reloads cannot impact `.NET` thread-pool scheduling or PostgreSQL connection pools.
- **Cons / Risks:**
  - Adds a local network hop (~1–3 ms over loopback/Docker bridge) and a separate service container to manage and monitor.


## Independent review constraints

See [REVIEW.md](REVIEW.md) for findings, fixes, exact verification results, and limitations.

- `joblib` artifacts are executable Python pickle data. `trusted=True` acknowledges trust in the producer and storage; it does not sandbox or authenticate the artifact. Never load user-uploaded or otherwise untrusted models. A checksum stored alongside the model only detects accidental corruption when that manifest is trusted. An optional `expected_artifact_sha256` can pin a digest obtained through a separate trusted channel. Protect the complete artifact directory from untrusted writes, including symlinks. The loader checks path containment, metadata agreement, and exact recorded runtime dependency versions before use. Retrain after environment changes.
- Chronological cutoffs use row counts and steps only. If fixed splits lack either class, training fails; boundaries are never moved based on held-out labels. The primary model is specified before evaluation. Comparing test results and then choosing a winner invalidates the test as a final holdout.
- Thresholds retain full precision. FPR-constrained selection fails if the constraint cannot be met; it never silently falls back to an unconstrained policy. The review threshold remains an unvalidated heuristic at half the high-risk threshold. Scores are uncalibrated; Brier/log-loss/ECE reporting is calibration analysis, not probability calibration. Class weighting changes score interpretation.
- The fixture has 16.7% fraud and broad separation between legitimate and fraudulent balance-drain patterns. Six test frauds and thirty test negatives cannot establish production effectiveness, low false-positive rates, or reliable calibration. Average precision is reported (the README's PR-AUC label refers to AP, not trapezoidal area).
- CSV ingestion reads lines incrementally but stores all validated row dictionaries, then creates and copies DataFrames. Training, splitting, and prediction are in memory. `predict_batch` currently scores rows individually. A generated 100,000-row ingestion/feature benchmark used approximately 386 MiB peak RSS; this is not a training benchmark. Six-million-row runs on 16 GB RAM are unverified and risk swapping or OOM. Start with a bounded dataset spanning enough steps; `--max-rows` reads a temporal prefix and may lack enough steps/classes. For larger runs, first reduce row-dictionary and DataFrame copies, consider compact columnar staging and bounded evaluation batches, and use a representative training sample while preserving validation/test prevalence. Chunked CSV reading alone does not make these estimators train out of core.
- Duplicate pre-authorization events (including step and both account IDs) fail closed, including conflicting labels or outcomes. PaySim supplies no transaction ID, so legitimate identical events require source investigation rather than automatic deletion. Duplicate detection applies even with non-strict CSV row validation.
- `--no-dest-balance` disables destination balance signals in every candidate. The input schema still requires `oldbalanceDest`; send `0.0` for an unavailable destination balance with a model trained in this mode.
- A future .NET adapter must map real account IDs to the C/M role contract, establish a step/time origin, and define authoritative pre-transaction balance snapshots. An eventually consistent account read model is not automatically a current balance snapshot. Treat `MODEL_ERROR` as unavailable advisory telemetry, never as permission or a financial decision. The integration options above are proposals; their latency estimates and feature-parity claims have not been benchmarked or proven.
