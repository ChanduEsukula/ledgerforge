# LedgerForge Intelligence — 5–7 Minute Interview Demo Walkthrough

**Presenter:** Chandu Esukula (MSCS Candidate, Dec 2027)  
**Target Roles:** Software Engineer, Full-Stack Engineer, AI/ML Systems Engineer (Microsoft, Stripe)  
**Disclaimer:** Educational financial simulation using fictional USD units. No real money or real bank accounts.

---

## Quick Local Startup (Full Stack)

Run these three commands in separate terminals from the repository root:

```bash
# 1. Start FastAPI ML Inference Service (port 8001)
PYTHONPATH=ml/src python3 -m uvicorn ledgerforge_ml.service.main:app --host 127.0.0.1 --port 8001

# 2. Start .NET 10 Banking API + Disposable PostgreSQL/RabbitMQ/Redis (port 15001)
cd frontend && dotnet tests/BackendHost/bin/Debug/net10.0/BackendHost.dll

# 3. Start React + Three.js + ECharts Frontend (port 5173)
API_PROXY_TARGET=http://127.0.0.1:15001 ML_API_PROXY_TARGET=http://127.0.0.1:8001 npm --prefix frontend run dev -- --port 5173
```

Open **http://127.0.0.1:5173/** in Chrome/Edge/Safari.

---

## Minute-by-Minute Walkthrough (6 Minutes)

### Minute 0:00–1:00 — Cinematic 3D Landing & Architecture Overview
1. **Point out the real-time WebGL 3D hero scene** (React Three Fiber + Three.js): floating translucent LedgerForge card, curved glowing transaction light trails, orbiting financial nodes, and pointer-responsive lighting.
2. **Highlight engineering discipline:** Heavy 3D chunks (`vendor-three`) are lazy-loaded via `React.lazy`, critical headlines and CTAs live in semantic HTML, `prefers-reduced-motion` pauses all motion, and a non-WebGL SVG fallback is built in.
3. Scroll briefly past the **Built With** strip and the **4 Intelligence & Reliability Showcase cards** showing real measured CardSim metrics (PR-AUC 0.544, ROC-AUC 0.994, 569-parameter PyTorch Autoencoder, Δ $0.00 trial balance).
4. Click **Launch Interactive Demo** — this provisions an isolated 15-minute session in PostgreSQL with $1,000.00 fictional USD in Demo Checking (zero localStorage/sessionStorage token leakage).

### Minute 1:00–2:30 — Double-Entry Banking & Animated Payment Flow
1. On **Home**, highlight the animated balance display (`$1,000.00 USD`), account selection, and recent transactions table.
2. Click **Launch simulated card payment** (or open `Payments -> Payment Risk AI`).
3. Select a scenario (e.g., **Late-Night Remote Debit** or **High-Risk E-Commerce**) and click **Submit simulated card transaction**.
4. Show the **Animated Payment Flow Visualizer**:
   - While in flight, it displays an honest indeterminate progressbar (`Submitting to ledger...`).
   - Only *after* the .NET 10 backend commits the ACID double-entry transaction in PostgreSQL does the confirmation beam animate across the rail and update balances.
5. Open the **Confirmed Payment Receipt** and explain the **Fail-Open Invariant**: even if ML inference fails or times out, the financial transfer still commits cleanly with balanced debits and credits.

### Minute 2:30–4:00 — Interactive 3D Fraud Intelligence & Live SHAP
1. Navigate to `Intelligence -> Fraud Intelligence`.
2. **Orbit the Interactive 3D Transaction Risk Space**:
   - Explain the documented linear feature axes: **X = Amount ($0–$500)**, **Y = Distance (0–200 km)**, **Z = Hour (00–23 UTC)**.
   - Click a high-risk crimson node to load its features directly into the live evaluator.
3. Move the **Amount / Distance / Hour** sliders and watch the **`● Live FastAPI ML`** badge return real probabilities and **Live SHAP TreeExplainer** feature attributions in ~15–40 ms.
4. Point to the **Apache ECharts Model Benchmark Comparison** comparing HistGradientBoosting, Random Forest, Logistic Regression, and Rule Baseline on the held-out chronological test split ($N = 1,330$).

### Minute 4:00–5:00 — Deep Learning Anomaly Detection & Model Performance
1. Open `Intelligence -> Anomaly Detection`:
   - Toggle between the **PyTorch 7-Layer Tabular Autoencoder** (569 parameters, trained only on legitimate transactions) and **Isolation Forest** (100 trees).
   - Adjust sliders to watch live MSE reconstruction error move across the threshold line and point out the honest scientific takeaway: on low-dimensional tabular data, Isolation Forest achieved slightly higher ROC-AUC (0.938 vs. 0.920).
2. Open `Intelligence -> Model Performance`:
   - Show the held-out **Confusion Matrix**, SHA-256 artifact digest, and **ECharts Calibration Comparison** (Platt Sigmoid scaling reducing ECE to 0.005).

### Minute 5:00–6:00 — Living System Architecture & Distributed Failure Drills
1. Open `Reliability -> Failure Simulation Lab` and click **Execute Failure Drill** on Scenario 1 (*Lost HTTP Response*) to demonstrate exact-key idempotency recovery without double-posting.
2. Open `More -> Architecture` to explore the **Living System Architecture Map**:
   - Filter between **Sync Ledger**, **Async Outbox / RabbitMQ**, and **Advisory ML (Fail-Open)** conceptual data-flow animations.
   - Click **PostgreSQL Database** and **RabbitMQ Broker** to show atomic outbox staging, `FOR UPDATE SKIP LOCKED` lease fencing, and durable inbox deduplication.
