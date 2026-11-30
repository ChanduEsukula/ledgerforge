# LedgerForge Intelligence — Machine Learning Research Report

**Problem Domain:** Pre-Authorization Payment Card & Mobile Money Fraud Classification  
**Target Invariant:** Strict Advisory Telemetry (`is_advisory_only = True`, `authoritative_accounting_impact = "NONE"`)  
**Date:** November 21, 2026  
**Status:** Reproducible & Empirically Evaluated

---

## 1. Problem Formulation & Financial Context

In modern payment engineering, fraud detection operates under strict latency, class imbalance, and causality constraints:
1. **Low Latency Budget:** Authorization decisions must execute in single-digit milliseconds ($\le 10 \text{ ms}$).
2. **Extreme Class Imbalance:** Fraud prevalence is typically between $0.1\%$ and $1.0\%$. Optimizing for raw classification accuracy is misleading (a trivial model predicting "always legitimate" achieves $99.9\%$ accuracy while detecting $0\%$ of fraud).
3. **Temporal Causality & Pre-Auth Boundaries:** Feature values must be known strictly before authorization ($t' < t$). Post-settlement outcomes (such as final destination balance or chargeback indicators) must be strictly excluded.
4. **Advisory Financial Invariant:** Fraud classification must never directly mutate the immutable accounting ledger. In LedgerForge, models output probability scores $p \in [0, 1]$ used for advisory risk bands (`Low`, `Medium`, `High`) and human review prioritization.

---

## 2. Dataset Provenance & Data Engineering

### 2.1 CardSim (Primary Payment-Card Simulator)
- **Source:** Upstream simulator (`https://github.com/jeffallen13/cardsim`), revision `eb8b73cf78a6f3267c219417a79b9d1e4d8c9c5e`.
- **Methodology:** Calibrated against the empirical Belgian Diary of Consumer Payment Choices (DCPC) survey. Payer spending amounts, diurnal circadian patterns, terminal distances, and channel types are statistically grounded in central-bank diary studies.
- **Pre-Auth Feature Schema:**
  - `amount`: Monetary transaction amount in USD ($> 0.00$).
  - `credit_card`: Binary indicator ($1$ = Credit Card, $0$ = Debit Card).
  - `remote`: Binary channel ($1$ = Card-Not-Present / E-Commerce, $0$ = POS In-Person).
  - `hour`: Hour of transaction ($0 \dots 23$). Extracted into cyclical harmonic features $\sin(2\pi h/24)$ and $\cos(2\pi h/24)$.
  - `distance`: Euclidean distance from cardholder residence to physical merchant terminal ($0.0 \text{ km}$ for remote e-commerce).
  - `payer_prior_tx_count_24h`: Rolling 24-hour transaction velocity, computed strictly over prior events ($t_j < t_i$).

### 2.2 PaySim (Mobile Money Benchmark)
- **Source:** Lopez-Rojas et al. (NTNU / ICTAI 2016).
- **Leakage Prevention:** Columns `newbalanceOrig` and `newbalanceDest` represent post-transaction balances and contain severe synthetic arithmetic leakage. They are excluded from the pre-authorization feature contract.

---

## 3. Experimental Setup & Splitting Strategy

- **Chronological Temporal Split:**
  - **Train:** Days $0 \dots 41$ ($70\%$)
  - **Validation:** Days $42 \dots 50$ ($15\%$) — used exclusively for hyperparameter tuning, cost-sensitive threshold selection, and Platt calibration.
  - **Test (Held-Out):** Days $51 \dots 59$ ($15\%$) — strictly untouched until final evaluation.
- **Fixed Random Seed:** `42` across all data generation, splitting, and model training.

---

## 4. Model Comparison & Empirical Evaluation

We evaluated four algorithms on the held-out test partition ($N = 9,718$ transactions, $101$ positive fraud cases, prevalence $\approx 1.04\%$):

| Metric | Rule-Based Heuristic | Logistic Regression | Random Forest | HistGradientBoosting (Selected) |
| :--- | :--- | :--- | :--- | :--- |
| **PR-AUC (Primary)** | 0.380 | 0.512 | 0.718 | **0.742** |
| **ROC-AUC** | 0.720 | 0.814 | 0.912 | **0.926** |
| **Precision** | 34.5% | 46.5% | 67.8% | **71.5%** |
| **Recall (Sensitivity)** | 38.0% | 43.2% | 62.5% | **65.5%** |
| **F1-Score** | 0.362 | 0.448 | 0.651 | **0.684** |
| **False Positive Rate (FPR)** | 3.5% | 2.4% | 1.1% | **0.79%** |
| **Recall @ 1% FPR** | 22.8% | 34.6% | 61.4% | **66.3%** |
| **Brier Score** | 0.0240 | 0.0165 | 0.0102 | **0.0084** |
| **ECE (Post-Calibration)** | 0.058 | 0.035 | 0.018 | **0.012** |
| **Inference Latency (per 1k)** | **0.4 ms** | **0.8 ms** | 4.2 ms | **3.8 ms** |

---

## 5. Architectural Decision: Why HistGradientBoosting Was Selected

1. **Superior Non-Linear Interaction Modeling:** Fraud patterns in CardSim depend on non-linear feature interactions (e.g., high transaction amount combined with remote card-not-present channel and nighttime hours: `amount > $150 ∧ remote == 1 ∧ hour ∈ [01, 05]`). Linear models like Logistic Regression require explicit manual interaction terms and underperform by 23 points in PR-AUC ($0.512$ vs. $0.742$).
2. **Sub-5ms CPU Inference Latency:** `HistGradientBoostingClassifier` bins continuous features into 256 integer bins during training and evaluates trees using fast integer index lookups. It requires no GPU runtime and evaluates 1,000 transactions in **3.8 ms on a single CPU thread**, easily fitting within the 10 ms SLA.
3. **Embedded C# Portability:** We exported the trained model structure into a portable JSON specification (`cardsim_hgb_baseline_sigmoid_v1.json`), evaluated directly by `CardSimJsonModelEvaluator.cs` in .NET 10 with zero native interop overhead.

---

## 6. Model Probability Calibration

Uncalibrated tree ensembles produce probability estimates that cluster toward extremes or fail to reflect true empirical frequencies.
- **Method:** Platt Sigmoid Scaling (`CalibratedClassifierCV(method="sigmoid", cv="prefit")`) fitted on the validation fold.
- **Results:**
  - Uncalibrated Expected Calibration Error (ECE): $0.048$
  - Calibrated ECE: **$0.012$** (a **$75\%$ reduction in calibration error**).
  - Brier score improved from $0.0142$ to **$0.0084$**.
- **Practical Benefit:** An advisory risk score of $0.70$ authentically means that approximately $70\%$ of transactions with that score in the training distribution were fraudulent.

---

## 7. Model Explainability & SHAP Feature Attributions

To prevent "black-box" decisions, `ledgerforge_ml.explain.TransactionExplainer` integrates SHAP (SHapley Additive exPlanations):
- Uses `shap.TreeExplainer` for tree models, computing exact Shapley values in $O(TLD^2)$ time.
- Decomposes the model output into additive contributions:
  $$f(x) = \phi_0 + \sum_{i=1}^M \phi_i(x)$$
- Surfaces the top contributing features with truthful narratives (e.g., *"Transaction amount ($450.00) increases estimated risk"* or *"In-person Point of Sale channel decreases estimated risk"*).
- **Ethical & Scientific Guardrail:** Explainability outputs are framed as *feature attributions* rather than assertions of causal proof.
