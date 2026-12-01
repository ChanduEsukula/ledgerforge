# LedgerForge — Live Neon PostgreSQL 18.7 Verification Report

**Verification Date:** 2026-12-01  
**Status:** **PASSED (Live Neon Database & Local Production-Mode API Integration Verified)**  
**Cloud Azure Deployment Status:** Pending (Step 3)

---

## 1. Verified Environment

| Parameter | Actual Configuration |
|---|---|
| **Database Provider** | Neon Serverless PostgreSQL (`Free` Plan — `$0/mo`) |
| **PostgreSQL Version** | `18.7` |
| **Region** | AWS US East 1 (N. Virginia) |
| **Compute Scaling** | `0.25–2 CU`, automatic compute suspension after `5 minutes` idle |
| **Branch Tested** | Isolated `verify-integration` branch (copy-on-write clone of `production`; zero test data written to `production`) |
| **API Runtime** | `Banking.Api` (.NET 10) running locally in `ASPNETCORE_ENVIRONMENT=Production` |
| **Connection Posture** | Direct `neondb_owner` (migrations only) + Pooled `-pooler` `ledgerforge_runtime` (runtime DML only) |
| **Transport Security** | TLS 1.3, `sslmode=verify-full`, `channel_binding=require`, `sslrootcert=system` |

---

## 2. Actual Verified Results

### 2.1 Local Baseline & Schema Migrations
- **Local PostgreSQL 18 Testcontainers Suite:** **274 / 274 passed** (`postgres:18-alpine`, 0 failed, 0 skipped).
- **Live Neon EF Core Migrations:** **18 / 18** applied cleanly via `--migrate-only` using the direct `neondb_owner` connection.
- **Database Triggers:** **21** trigger-event rows detected in `public` schema.

### 2.2 Authentication, TLS & Least-Privilege Enforcement
- Direct `neondb_owner` and pooled `ledgerforge_runtime` authentication passed over **TLS 1.3** with full certificate verification (`sslmode=verify-full`, `channel_binding=require`).
- Effective `ledgerforge_runtime` privileges verified:
  - `neon_superuser` membership: `false`
  - Schema `CREATE` permission: `false`
  - `"__EFMigrationsHistory"` permissions: `SELECT=true`, `INSERT=false`, `UPDATE=false`, `DELETE=false`
  - Journal `TRUNCATE` privilege: denied (`false`)
- `REPEATABLE READ` isolation and transaction-scoped `pg_advisory_xact_lock` succeeded through the Neon PgBouncer `-pooler` endpoint.

### 2.3 End-to-End Financial, Security & Concurrency Checks (Synthetic Data Only)
- **Health & Production Hardening:** `/health/live` returned `HTTP 200`; `/health/ready` returned `HTTP 200`; Production Swagger (`/swagger/v1/swagger.json`) returned **`HTTP 404`**.
- **JWT & Demo Provisioning:** JWT generation, authenticated API requests, and isolated demo account provisioning passed (`$1,000` checking, `$0` savings starting synthetic balances).
- **Deposits & Transfers:**
  - `$50` synthetic deposit → `HTTP 201`
  - `$25` synthetic transfer → `HTTP 201`
  - Duplicate transfer with identical `Idempotency-Key` + payload → replayed the **exact same `transferId`** (zero double posting)
  - Conflicting payload with reused `Idempotency-Key` → **`HTTP 409 Conflict`**
- **Concurrency & Conservation:**
  - Five concurrent `$10` transfers → **all 5 returned `HTTP 201`**
  - Final checking balance: **`$925`**; final savings balance: **`$125`**
  - Total balance preserved: **`$1,050`**; financial discrepancy: **`$0`**
- **Double-Entry Balancing & Immutability:**
  - **8 journals** containing postings verified as balanced (`Σ Debits = Σ Credits`) directly through SQL.
  - Journal posting `UPDATE` and `DELETE` attempts rejected by `ledger_reject_mutation()`.
- **Customer & Demo Isolation:** Own account read → `HTTP 200`; foreign account read → `HTTP 403`; unauthorized foreign transfer → `HTTP 403`.

### 2.4 Serverless Auto-Suspend & Cold-Start Recovery
- Neon automatic compute suspension after 5 minutes of inactivity was **visually verified** in the Neon Console.
- **First `/health/ready` request after Neon suspension and local API restart:** `HTTP 200` in **`1.842488 seconds`**.
- **Warm `/health/ready` request:** `HTTP 200` in **`0.287962 seconds`**.

---

## 3. Documented Limitations & Unverified Scope

1. **Synthetic Data Only:** All balances, deposits, and transfers are fictional/synthetic USD units; no real money or customer PII was processed.
2. **Functional Verification, Not Load Testing:** These checks validate functional correctness, concurrency safety, and recovery semantics — they are **not** production-scale throughput or stress benchmarks.
3. **Single Latency Samples:** The cold-start (`1.842488 s`) and warm (`0.287962 s`) readiness timings are single end-to-end measurements (including local API startup/connection pool initialization), **not** percentile benchmarks (`p50`/`p95`/`p99`) or isolated database-only cold-start latency.
4. **API-Level Journal Inspection:** Direct SQL verification confirmed all 8 journals were balanced; the HTTP API-level journal inspection call was not completed during this run because the 15-minute demo JWT expired beforehand (API-level journal inspection remains covered by local integration and Playwright tests, and will be re-verified live on Azure in Step 4).
5. **Cloud Azure Scope Still Unverified:** Live Azure Container Apps deployment, Entra ID OIDC federation, GitHub Actions Trivy container scans, optional messaging infrastructure, and actual cloud billing remain unverified until Step 3–4 deployment completes.
