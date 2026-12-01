# LedgerForge — Neon PostgreSQL Setup & Verification Guide

**Database Provider:** Neon Serverless PostgreSQL (Free Tier — `$0.00/month`)  
**Target Region:** `aws-us-east-1` (lowest cross-cloud latency to Azure `eastus2`)  
**PostgreSQL Version:** 18 (verified locally on `postgres:18-alpine` — 274/274 integration tests passing; **live Neon PostgreSQL 18.7 verified 2026-12-01** — see [`docs/LIVE_NEON_VERIFICATION_REPORT.md`](./LIVE_NEON_VERIFICATION_REPORT.md))  
**Local vs. Cloud Verification Status:** Both local PostgreSQL 18 (Testcontainers) and live Neon PostgreSQL 18.7 (`verify-integration` branch: TLS 1.3 `verify-full`, 18/18 migrations, `ledgerforge_runtime` least-privilege checks, pooled `pg_advisory_xact_lock`, concurrent transfers, immutability triggers, and 5-minute auto-suspend + cold-start recovery) have been verified. Live Azure Container Apps connectivity remains pending Step 3–4.

---

## 1. Free Tier Limits & Cost Controls (Verified 2026)

| Resource | Neon Free Limit | Paid Launch Overage (If Upgraded) | LedgerForge Mitigation |
|---|---|---|---|
| **Compute** | **100 CU-hours / month** (0.25–2 CU autoscaling) | `$0.106 / CU-hour` | ACA `Readiness`/`Liveness` probes use `/health/live` (zero DB polling); `deployWorker=false` by default → Neon auto-suspends after **5 min idle** (`0 CU-h`). |
| **Storage** | **1 GB** per project | `$0.35 / GB-month` | Bounded demo quotas (`100/day`, `10/IP/hr`) + structured JSONB pruning of expired demo-owned outbox rows. |
| **Egress** | **5 GB / month** | `$0.10 / GB` | Paginated API queries (`pageSize <= 100`), compact JSON responses. |
| **Branches** | 10 branches | Included | Use Neon branching for safe staging tests or instant demo resets. |

---

## 2. Step-by-Step Neon Provisioning (No Credentials in Git)

### Step 1 — Create the Project
1. Sign in to [console.neon.tech](https://console.neon.tech) and click **New Project**.
2. Configure:
   - **Project Name:** `ledgerforge-prod`
   - **PostgreSQL Version:** `16`
   - **Region:** `AWS US East 1 (N. Virginia)` (`aws-us-east-1`) — closest to Azure `eastus2`
   - **Compute Size:** `0.25 CU` min – `2 CU` max (Free Tier default)
   - **Auto-suspend:** `5 minutes` (Free Tier default)
3. Default database `neondb` and owner role `neondb_owner` are created automatically.

### Step 2 — Bootstrap the Least-Privilege Runtime Role
1. In the Neon Console → **Connection Details**, toggle **Pooled connection = OFF** to copy the **direct** `neondb_owner` connection URI.
2. Generate a strong random password for the runtime DML role locally (never store in git):
   ```bash
   openssl rand -base64 32 | tr -dc 'A-Za-z0-9' | head -c 32
   ```
3. Run [`deploy/neon/bootstrap-roles.sql`](../deploy/neon/bootstrap-roles.sql) against the **direct** endpoint via `psql` (substituting `<STRONG_RUNTIME_PASSWORD>` locally in your terminal session, never committing it):
   ```bash
   # Example (replace placeholders in your shell only):
   psql "postgresql://neondb_owner:<OWNER_PW>@ep-<id>.us-east-1.aws.neon.tech/neondb?sslmode=verify-full" \
     -v ON_ERROR_STOP=1 -f /tmp/bootstrap-roles-local.sql
   ```
   This creates `ledgerforge_runtime` (`NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT`), revokes `CREATE ON SCHEMA public`, grants DML (`SELECT, INSERT, UPDATE, DELETE`) + sequence `USAGE`, and configures `ALTER DEFAULT PRIVILEGES FOR ROLE neondb_owner` so future EF Core migrations automatically grant DML to `ledgerforge_runtime`.

### Step 3 — Prepare the Two Connection Strings (GitHub Environment Secrets)
`PostgresConnectionResilience.cs` natively parses both `postgresql://` URIs and ADO.NET key-value strings, enforces `SslMode >= Require`, caps `MaxPoolSize=15`, sets `Timeout >= 30s`, and automatically enables `NoResetOnClose=true` + `MaxAutoPrepare=0` on `-pooler.` hosts.

Store these **only** in GitHub → Settings → Environments → `azure-production` → Secrets:

| GitHub Secret | Endpoint Type | Role | Format |
|---|---|---|---|
| `POSTGRES_MIGRATION_CONNECTION` | **Direct** (NO `-pooler`) | `neondb_owner` (DDL) | `postgresql://neondb_owner:<OWNER_PW>@ep-<id>.us-east-1.aws.neon.tech/neondb?sslmode=verify-full` |
| `POSTGRES_RUNTIME_CONNECTION` | **Pooled** (`-pooler`) | `ledgerforge_runtime` (DML) | `postgresql://ledgerforge_runtime:<RUNTIME_PW>@ep-<id>-pooler.us-east-1.aws.neon.tech/neondb?sslmode=verify-full` |

---

## 3. Applying EF Core Migrations Against Neon

Migrations are **never** executed by runtime web containers in Azure (`Database__ApplyMigrationsOnStartup=false`). Instead:
- **In CI/CD (`azure-deploy.yml`):** Phase 1 deploys the manual Container Apps Job `ledgerforge-migrate` configured with `POSTGRES_MIGRATION_CONNECTION` (direct endpoint) and runs `dotnet Banking.Api.dll --migrate-only` gated by `deploy/azure/migration-gate.sh`.
- **Manual local dry-run (against a disposable Neon branch):**
  ```bash
  export ConnectionStrings__Postgres="postgresql://neondb_owner:<OWNER_PW>@ep-<branch-id>.us-east-1.aws.neon.tech/neondb?sslmode=verify-full"
  export Jwt__SigningKey="$(openssl rand -base64 48)"
  dotnet run --project src/Banking.Api/Banking.Api.csproj -- --migrate-only
  ```

---

## 4. Post-Deployment Live Neon Verification Checklist

Execute these checks immediately after your first live Azure + Neon deploy:

1. **TLS & Role Verification:** Confirm `ledgerforge-api` connects via `ledgerforge_runtime` over TLS (`sslmode=verify-full`) and that `ledgerforge_runtime` cannot execute DDL (`CREATE TABLE` fails with `permission denied`).
2. **Cold-Start Wake-Up Verification:** Wait 6 minutes with zero traffic, confirm Neon Console shows compute **Suspended (0 CU)**, then load the live URL or call `POST /api/v1/demo/sessions`. Verify the request succeeds cleanly (bounded `Timeout=30s` + read cold-start retry).
3. **Advisory Lock & Isolation Verification:** Trigger two concurrent transfers with the same `Idempotency-Key` against the live `-pooler` endpoint and confirm exactly one journal entry is posted (`pg_advisory_xact_lock` + `RepeatableRead` snapshot compatibility under Neon PgBouncer).
4. **Idle Auto-Suspend Verification:** After smoke tests complete, leave the app idle for 10 minutes and confirm in Neon Console → **Monitoring** that Active Compute drops to **0 CU** (proving probes and idle connections do not keep Neon awake).
5. **Usage Monitoring:** Check Neon Console → **Usage** weekly during interview season to track CU-hours (cap: 100/mo), storage (cap: 1 GB), and active connections (capped at `MaxPoolSize=15` per API replica).
