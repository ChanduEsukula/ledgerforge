# LedgerForge — System Design & Architecture Reference

**Version:** 1.0 (Azure Container Apps + Neon PostgreSQL + Python ML)  
**Target Engineering Domains:** Financial Infrastructure, Distributed Systems, Applied ML/AI Engineering

---

## 1. Architectural Overview

LedgerForge separates **authoritative financial settlement** (.NET 10 + PostgreSQL ACID double-entry ledger) from **advisory machine learning intelligence** (in-process C# CardSim HGB evaluator + internal Python 3.13 FastAPI ML/SHAP/PyTorch service) and **optional asynchronous event delivery** (PostgreSQL transactional outbox + RabbitMQ + durable inbox worker).

```mermaid
flowchart TD
    Browser["Browser (React 19 + Vite SPA)"] -->|"HTTPS (TLS 1.3)"| API

    subgraph Azure ["Azure Container Apps Environment (eastus2, Consumption)"]
        API["ledgerforge-api (.NET 10 + wwwroot SPA)\n0.5 vCPU / 1 GiB | Scale 0..2\nStartup: /health/ready | Live/Ready: /health/live"]
        ML["ledgerforge-ml (Internal Only, Python 3.13 FastAPI)\n0.75 vCPU / 1.5 GiB | Scale 0..1\nAuth: X-API-Key | SHA-256 Frozen Models"]
        MIGRATE["ledgerforge-migrate (Manual ACA Job)\ndotnet Banking.Api.dll --migrate-only"]
        WORKER["Optional: ledgerforge-worker\n(deployWorker=false by default)\nOutbox Publisher + Durable Inbox Consumer"]
        LA["Log Analytics Workspace\nPerGB2018 | 0.1 GB/day Cap"]
    end

    subgraph External ["External Managed Services"]
        NEON_P["Neon PostgreSQL 16 (Pooled -pooler)\nDML Role: ledgerforge_runtime\n5-min Auto-Suspend"]
        NEON_D["Neon PostgreSQL 16 (Direct)\nDDL Role: neondb_owner"]
        RMQ["Optional: CloudAMQP LavinMQ Free\nAMQPS 5671"]
        GHCR["GitHub Container Registry (ghcr.io)\nDigest-Pinned linux/amd64 Images"]
    end

    Browser -->|"REST + Idempotency-Key"| API
    API -->|"Internal HTTPS + X-API-Key (Fail-Open)"| ML
    API -->|"Npgsql TLS (NoResetOnClose=true)"| NEON_P
    MIGRATE -->|"EF Core MigrateAsync"| NEON_D
    WORKER -.->|"FOR UPDATE SKIP LOCKED"| NEON_P
    WORKER -.->|"MassTransit AMQPS"| RMQ
    GHCR -->|"Pull @sha256"| Azure
    API --> LA
    ML --> LA
```

---

## 2. Clean Architecture & .NET 10 Solution Structure

| Layer | Project | Responsibility | Dependency Rule |
|---|---|---|---|
| **Domain** | `Banking.Domain` | Aggregates, `JournalEntry`, `UsdMinorUnits`, domain invariants & exceptions | Zero external dependencies (enforced by `Banking.ArchitectureTests`) |
| **Application** | `Banking.Application` | Use-case contracts, commands/queries, DTOs, `IOutboxWriter`, `IClock`, `OperationContext` | Depends only on `Banking.Domain` |
| **Infrastructure** | `Banking.Infrastructure` | EF Core `BankingDbContext`, Npgsql/Neon resilience, `LedgerPoster`, `DurableInbox`, `CardSimJsonModelEvaluator`, OpenAI clients | Implements Application ports |
| **API Host** | `Banking.Api` | ASP.NET Core controllers, `DemoSessionFilter`, `ForwardedHeadersConfiguration`, rate limiters, `MlProxyClient`, colocated SPA | Composition root for HTTP |
| **Worker Host** | `Banking.Worker` | `OutboxPublisherWorker`, `TransferAuditConsumer`, `InboxRetentionWorker`, MassTransit RabbitMQ | Optional async messaging host |

---

## 3. Core Financial & Distributed Systems Invariants

### 3.1 Double-Entry Accounting & Database-Enforced Immutability
- Every monetary movement posts a balanced `JournalEntry` where `Σ Debits == Σ Credits` in integer minor units (`UsdMinorUnits`, avoiding IEEE-754 floating-point drift).
- PostgreSQL `BEFORE UPDATE OR DELETE` triggers on `journal_entries`, `journal_postings`, `ledger_accounts`, `transfer_reversals`, and `reconciliation_runs` enforce append-only immutability at the database engine level.
- Corrections use explicit compensating `TransferReversal` journal entries rather than mutating history.

### 3.2 Concurrency, Deadlock Prevention & Idempotency
- **Deterministic Account Locking:** Multi-account writes (`TransferService`) lock rows via `SELECT ... FOR UPDATE` ordered deterministically by `AccountId` (`AccountLocks.cs`) to eliminate AB/BA deadlocks.
- **Idempotency Serialization:** Every financial write requires an `Idempotency-Key` header. `IdempotencyLocks.cs` acquires a transaction-scoped `pg_advisory_xact_lock` on `(scope, key)` and stores the SHA-256 request payload hash:
  - Identical key + identical payload → replays original response without double-posting.
  - Identical key + conflicting payload → returns `409 Conflict`.
- **No Blind DB Retries on Financial Writes:** `PostgresConnectionResilience.ExecuteReadWithColdStartRetryAsync` is strictly restricted to `AsNoTracking()` reads; financial writes rely on client-driven `Idempotency-Key` replay so ambiguous commit timeouts can never cause duplicate postings.

### 3.3 Transactional Outbox & Durable Inbox (When Messaging Enabled)
- **Outbox:** Financial writes stage `OutboxMessageRecord` rows in the **same PostgreSQL transaction** as the journal entry. `OutboxPublisherWorker` claims batches via `FOR UPDATE SKIP LOCKED` with 60-second lease tokens and publishes to RabbitMQ (30s timeout).
- **Durable Inbox:** `TransferAuditConsumer` claims deliveries via `INSERT ... ON CONFLICT DO NOTHING` on composite PK `(ConsumerName, MessageId)` with `clock_timestamp()` lease fencing and writes a non-financial semantic receipt (`transfer_audit_receipts`).
- **Demo Mode Outbox Hygiene:** When `deployWorker=false` in public demo mode, `DemoSessionService` prunes up to 200 `Pending` outbox rows >24h old **strictly** matching expired `demo_sessions` accounts via structured JSONB field extraction (`om.payload ->> 'accountId'`, `'sourceAccountId'`, `'destinationAccountId'`), never touching non-demo rows or ledger tables.

---

## 4. Machine Learning & AI Architecture

- **Strict Advisory Boundary:** ML fraud/anomaly scores and AI explanations are **strictly post-transaction and advisory (`is_advisory_only: true`, `authoritative_accounting_impact: "NONE"`)**. A slow or unavailable ML/LLM dependency never blocks or mutates a ledger commit.
- **Two-Tier ML Serving:**
  1. **In-Process C# Evaluator (`CardSimJsonModelEvaluator`):** Runs the frozen HistGradientBoosting + Platt sigmoid JSON artifact (`491 KB`, bit-exact parity with sklearn) inside `Banking.Api` with zero network hops.
  2. **Internal FastAPI Service (`ledgerforge-ml`):** Serves calibrated HGB, Random Forest, Logistic Regression, Deterministic Rule Baseline, PyTorch Tabular Autoencoder, Isolation Forest, and Statistical MAD with per-model SHAP explainers and model-specific calibrated thresholds (`0.24` HGB/RF, `0.09` LR, `0.51` rule baseline). Verifies `manifest.json` SHA-256 digests before `joblib.load()` and fails closed in production (`0.05s` cold load, `260 MiB` RSS, zero startup training).
- **Agentic AI Safeguards:** OpenAI Responses API integrations (`MoneyAssistant`, `TransferInvestigator`) are disabled by default in public demo (`Enabled=false`), wrap untrusted inputs in XML tags, execute DB evidence reads under `RepeatableRead` + `SET TRANSACTION READ ONLY`, send `store: false`, and fall back to deterministic evidence synthesis on risk explanations.

---

## 5. Trust Boundaries & Observability

- **Network & Proxy Boundary:** `ForwardedHeadersConfiguration` enforces `ForwardLimit=1`, rejects `/0` wildcard CIDRs, and trusts only private RFC1918/RFC6598 proxy hops when `TrustPrivateNetworkProxies=true` in ACA — preventing public `X-Forwarded-For` spoofing.
- **Authentication & Rate Limiting:** PBKDF2-HMAC-SHA256 (100k iterations), SHA-256 rotated refresh tokens, short-lived 15-minute demo JWTs (in-memory only on frontend), `AuthLimiter` (`10 req/min/IP`), `MlProxyLimiter` (`30/min`), `MoneyAssistantLimiter` (`15/min`), `InvestigationLimiter` (`10/min`), and Swagger disabled in `Production`.
- **Observability:** Correlation/Request/Operation IDs + W3C `traceparent` flow across HTTP, outbox headers, Serilog JSON logs, and OpenTelemetry spans into Log Analytics (capped at `0.1 GB/day` < `5 GB/mo` free grant).
