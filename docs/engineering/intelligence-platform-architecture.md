# LedgerForge Intelligence — System Architecture Specification

**Project:** LedgerForge Intelligence  
**Role:** AI-Powered Financial Transaction Simulation, Fraud Detection, Anomaly Detection & Distributed-Systems Monitoring Platform  
**Target Roles:** Software Engineer, AI Engineer, Machine Learning Engineer, Payments & Backend Engineer (Microsoft, Stripe, etc.)  
**Date:** November 21, 2026  
**Status:** Verified & Documented

---

## 1. System Overview & Core Capabilities

LedgerForge Intelligence combines three foundational engineering pillars:
1. **Digital Banking Simulator:** An event-sourced, double-entry accounting engine written in .NET 10 / C# and PostgreSQL, modeling accounts, deposits, transfers, compensating reversals, and idempotent retries.
2. **Financial Intelligence (ML & Deep Learning):** Supervised fraud classification (Gradient Boosted Trees, Random Forest, Logistic Regression), unsupervised anomaly detection (PyTorch Tabular Autoencoder vs. Isolation Forest), and SHAP explainability served via a decoupled Python FastAPI microservice.
3. **Engineering Reliability Center:** Real-time visibility into the transactional outbox pattern, lease fencing, RabbitMQ at-least-once transport, durable inbox consumer deduplication, and mathematical ledger reconciliation.

```mermaid
flowchart TD
  subgraph Frontend ["React 19 + TypeScript (Vite)"]
    UI["Lavender Flow Glassmorphic UI\n(Overview, Intelligence, Reliability, Simulator)"]
  end

  subgraph DotNet_Backend [".NET 10 Modular Monolith (ASP.NET Core)"]
    API["Banking.Api\n(REST Controllers, Rate Limiter, ProblemDetails)"]
    APP["Banking.Application\n(Commands, Queries, Domain Interfaces)"]
    INFRA["Banking.Infrastructure\n(EF Core, Dapper, CardSim In-Process Evaluator)"]
    WORKER["Banking.Worker\n(Background Outbox Publisher)"]
  end

  subgraph Database_Messaging ["Storage & Message Broker"]
    PG[("PostgreSQL 16\n(Event Store, Double-Entry Journals,\nOutbox, Idempotency Records, Inbox)")]
    RMQ["RabbitMQ Broker\n(AMQP Integration Events)"]
  end

  subgraph Python_ML ["Python ML Microservice (FastAPI)"]
    ML_API["FastAPI Inference Server\n(Port 8000 /health, /predict)"]
    MODELS["Trained Models & Explainers\n(HistGradientBoosting, PyTorch Autoencoder,\nIsolation Forest, SHAP Explainer)"]
  end

  UI -->|HTTP / REST| API
  API --> APP --> INFRA
  INFRA -->|ACID Transaction\nOrdered Locks| PG
  WORKER -->|SKIP LOCKED Claim\nLease Token Fencing| PG
  WORKER -->|Publish Events| RMQ
  RMQ -->|Consume & Deduplicate| WORKER
  API -.->|Advisory HTTP (Fail-Open)| ML_API
  ML_API --> MODELS
```

---

## 2. Distributed Systems & Financial Correctness Invariants

### 2.1 Double-Entry Bookkeeping Invariant
- **Minor Units Storage:** All monetary ledger entries are stored as immutable 64-bit integer minor units (`UsdMinorUnits`, cents) in `journal_postings`. Floating point arithmetic is strictly forbidden in financial calculation paths.
- **Trial Balance Invariant:** Every journal entry must satisfy:
  $$\sum \text{Debits} = \sum \text{Credits}$$
- **Conservation of Liability:** External clearing asset accounts exactly balance total customer liability accounts across the entire institution.

### 2.2 Transactional Outbox Pattern & Lease Fencing
Financial posting and event publication are atomic. To prevent dual-write anomalies (where money commits in the database but the message broker fails):
1. The domain event is inserted into `outbox_messages` in the **exact same ACID transaction** as the account events and journal entries.
2. The independent background worker (`OutboxPublisherWorker`) claims pending work using:
   ```sql
   SELECT * FROM outbox_messages
   WHERE status = 'Pending' OR (status = 'Processing' AND lease_expires_at < NOW())
   ORDER BY created_at ASC
   FOR UPDATE SKIP LOCKED
   LIMIT 10;
   ```
3. **Lease Token Fencing:** Each claim generates a fresh GUID `lease_token`. When publishing to RabbitMQ succeeds, the worker marks the row processed:
   ```sql
   UPDATE outbox_messages
   SET status = 'Processed', processed_at = NOW()
   WHERE id = @id AND lease_token = @leaseToken;
   ```
   If a worker stalls and its lease expires, a second worker claims the message with a new `lease_token`. When the stale worker wakes up, its update affects 0 rows, rejecting stale completion.

### 2.3 Durable Inbox Consumer Deduplication
Network partitions or connection drops between the publisher and RabbitMQ can cause transport redeliveries (at-least-once delivery).
- Downstream consumers store `(consumer_name, message_id)` in the PostgreSQL `inbox_messages` table with a composite primary key.
- Redelivered messages hit the unique constraint and are safely absorbed, ensuring that consumer side effects (such as `transfer_audit_receipts`) occur **exactly once**.

### 2.4 Exact-Idempotency Financial Reconciliation
- Every financial request requires an `Idempotency-Key` header.
- If a network failure occurs after server commit but before the client receives the `201 Created` response, the client reconciles via `GET /api/v1/risk/simulated-card-transactions/reconcile` with the retained original `Idempotency-Key`.
- Reconciliations query strictly by `(user_id, operation_type, idempotency_key)` and **never** match on loose attributes like amount or merchant.

---

## 3. Machine Learning & Advisory Intelligence Architecture

### 3.1 Strict Advisory Separation (Fail-Open Invariant)
Machine learning fraud probabilities and anomaly scores are strictly **advisory telemetry** (`is_advisory_only = True`, `authoritative_accounting_impact = "NONE"`):
- A high fraud risk score ($\ge 0.95$) or anomaly detection flag does **not** block, reject, or alter financial ledger postings.
- If the Python ML service is offline, slow, or throws an unhandled error, the .NET backend fails open: the financial transfer commits normally, and the advisory risk record is flagged as `Unavailable (Fail-Open)`.

### 3.2 In-Process vs. Microservice Inference Architecture
- **In-Process Bit-Exact CPU Evaluator (`CardSimJsonModelEvaluator.cs`):** Evaluates the frozen portable CardSim JSON specification in pure C# in $< 0.1 \text{ ms}$, ensuring zero external runtime dependency for the core banking API.
- **Python ML Microservice (FastAPI):** Hosts the complete model registry, PyTorch tabular autoencoder anomaly detector, Isolation Forest, and SHAP explainability engine.

---

## 4. Security & Role Boundaries

| Role | Allowed Capabilities | Restricted Actions |
| :--- | :--- | :--- |
| **Anonymous** | View marketing landing page, register account, login. | Any financial write, viewing account balances, reading outbox. |
| **Customer** | Open personal accounts, initiate transfers, run simulated card payments, chat with scoped Money Assistant. | Cannot reverse transfers, cannot inspect global outbox, cannot view other customers' transactions. |
| **Demo Session** | Ephemeral customer session with 20-attempt financial quota, 15-minute lease, fictional funds only. | Cannot access Admin APIs, cannot alter production configuration. |
| **Admin** | Read trial balance, trigger reconciliation runs, inspect global outbox status, execute full compensating transfer reversals. | Cannot bypass double-entry constraints (reversals are balanced compensating transfers). |
