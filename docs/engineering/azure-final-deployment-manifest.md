# LedgerForge Intelligence — Final Hybrid Deployment Manifest (Neon Free PostgreSQL + Azure Container Apps)

**Updated:** 2026-11-21  
**Branch:** `feat/cinematic-transfer-animation` (existing uncommitted work preserved)  
**Target Architecture:** Minimal-Cost Hybrid Cloud  
- **Azure Container Apps (`eastus2`, Consumption):** `.NET 10` API (serving single-origin React SPA from `wwwroot` + secure `/api/v1/ml/*` proxy), Internal-Only Python FastAPI ML service, Background Outbox/Audit Worker, Manual EF Core Migration Job  
- **Neon Free PostgreSQL (`ledgerforge`, AWS `us-east-1`):** External serverless PostgreSQL over TLS (`SslMode=Require`/`VerifyFull`) using existing Npgsql + EF Core + Dapper stack (zero JS DB client added)  
- **External Managed RabbitMQ:** AMQPS port `5671` (TLS 1.2/1.3, e.g., CloudAMQP Little Lemur free tier)  
- **GitHub Container Registry (`ghcr.io`):** Public `linux/amd64` images pinned by `@sha256:` digest  
- **Azure Static Web Apps:** **Disabled** (`deployStaticWebApp=false`); React SPA is served single-origin by `ledgerforge-api` (`$0/mo`, zero CORS complexity)

**Current Cloud Spend:** `$0.00` (no Azure providers registered, no Azure resources provisioned, no live Neon database modified, no images published)  
**Deployment Readiness Verdict:** **READY FOR DEPLOYMENT (Pending 3 Operator-Owned External Inputs: Neon TLS Connection Strings, External AMQPS Credentials, GHCR `write:packages` Push + Azure Provider Registration)**

---

## 1. Pre-Deployment Fixes Completed & Verified

| Requirement | Implementation | Verification |
|---|---|---|
| 1. Secure `.NET` ML Proxy (`/api/v1/ml/*`) | Added `MlServiceOptions`, `MlProxyClient`, and `MlProxyController` in `src/Banking.Api/Ml/` & `Controllers/`. Strict 3-route allowlist (`evaluation-artifacts`, `fraud/predict`, `anomaly/predict`), `AllowAutoRedirect=false`, `32 KB` body limit, `MlProxyLimiter` (`30 req/min/user`), server-side `X-API-Key` injection only, cold-start retries (`502`/`503`/`504`/timeout), `DemoSessionFilter` allowlist, and `Authorization: Bearer` header in `frontend/src/services/bankingApi.ts`. | `MlProxyClientTests` (8/8 passed) + live E2E test through `.NET` API → production-mode FastAPI ML service (`200 OK` with real models; `401` unauth). |
| 2. Single-Origin Frontend Hosting | `src/Banking.Api/Dockerfile` builds `frontend/dist` into `./wwwroot`; `Program.cs` serves SPA single-origin with `/api/*` `404` boundary. Set `deployStaticWebApp = false` default in `main.bicep`, `applications.bicep`, and `azure-demo.env.example`. Zero secrets in `frontend/src` or `frontend/dist`. | `npm --prefix frontend run build` clean; Playwright tests passed; zero secret hits in `frontend/dist`. |
| 3. Hybrid Neon Free PostgreSQL in `.NET`, Bicep & Scripts | Added `PostgresConnectionResilience` (remote TLS enforcement, `Timeout>=30s`, `KeepAlive=30s`, `ConnectionIdleLifetime=60s`, `ConnectionPruningInterval=10s`, `MaxPoolSize=15`, local hosts untouched), wake-up retries in `DatabaseMigrationExtensions` & `DatabaseReadinessHealthCheck`. Added `databaseMode='external-neon'` default in `main.bicep`, `platform.bicep`, and `deploy-azure-demo.sh` while preserving `databaseMode='azure-postgres'` as an optional alternative. | `Banking.UnitTests` (206/206), `Banking.ArchitectureTests` (5/5), `az bicep build` (0 errors/0 warnings), `validate-offline.py` PASS, `test-deploy-azure-demo.py` (10/10). |

---

## 2. Neon Free PostgreSQL Compatibility Analysis (`ledgerforge`, AWS `us-east-1`)

| Neon Free Plan Capability | LedgerForge Requirement | Compatibility |
|---|---|---|
| **Storage:** 0.5 GB per project | Fictional demo sessions + ledger entries + outbox/inbox rows (< 20 MB typical) | **Compatible** (demo sessions capped at 100/day, 10/IP/hr) |
| **Compute:** 0.25–2 CU autoscaling, **100 CU-hours/month**, auto-suspend after 5 min idle | Demo traffic + low-frequency worker polling. **Important:** Keep `ledgerforge-worker` stopped (`--stop`) between demos so idle outbox polling does not prevent Neon auto-suspend or burn CU-hours! | **Compatible** when `--stop` is used between demos |
| **Connections:** ~100 direct connections (0.25 CU) / up to 10,000 pooled | `PostgresConnectionResilience` caps remote `MaxPoolSize=15` per app: API (max 2 × 15 = 30) + Worker (1 × 15 = 15) = **≤ 45 connections** on direct endpoint | **Compatible** with direct endpoint (preserves `FOR UPDATE SKIP LOCKED`, `RepeatableRead`, advisory locks, and EF Core migrations without PgBouncer transaction-pooling caveats) |
| **TLS & Auth:** `sslmode=require` / `verify-full` mandatory | Enforced by `PostgresConnectionResilience` and `deploy-azure-demo.sh` (`external-neon` rejects non-TLS connection strings) | **Compatible** |
| **Region Latency:** Neon AWS `us-east-1` ↔ Azure `eastus2` (Virginia) | Both datacenters are in Northern Virginia (~2–5 ms RTT) | **Optimal cross-cloud pairing** |
| **Client Stack:** Npgsql + EF Core 10 + Dapper | Preserved 100% in `.NET` (`Banking.Infrastructure`); no JS/npm database client introduced | **Verified** |

---

## 3. Target Resource & Cost Manifest (Hybrid Neon + Azure `eastus2`)

| Resource | Provider / Type | SKU / Sizing | Scaling / Exposure | Est. Cost (Demo-Only ~40 hrs/mo) | Est. Cost (24/7 Always-On) | Est. Cost While Stopped |
|---|---|---|---|---|---|---|
| Resource Group | Azure (`rg-ledgerforge-demo`) | — | `eastus2` | `$0.00` | `$0.00` | `$0.00` |
| Log Analytics Workspace | Azure (`Microsoft.OperationalInsights`) | `PerGB2018`, 30-day retention, `0.1 GB/day` cap | Internal | `$0.00` (≤3 GB/mo < 5 GB free) | `$0.00` | `$0.00` |
| Container Apps Environment | Azure (`Microsoft.App/managedEnvironments`) | `Consumption` (no VNet / no Private DNS needed) | Public ingress enabled | `$0.00` | `$0.00` | `$0.00` |
| Migration Job | Azure (`ledgerforge-migrate`) | `0.5 vCPU / 1 GiB` | Manual trigger (`--migrate-only`) | `$0.00` | `$0.00` | `$0.00` |
| API + Single-Origin SPA | Azure (`ledgerforge-api`) | `0.5 vCPU / 1 GiB` | `external: true`, `:8080`, `minReplicas: 0`, `maxReplicas: 2` | `$0.00` (within ACA free grant) | `$0.00` (demo traffic) | `$0.00` (revision deactivated) |
| Python ML Service | Azure (`ledgerforge-ml`) | `0.5 vCPU / 1 GiB` | `external: false`, `:8001`, `minReplicas: 0`, `maxReplicas: 1` | `$0.00` (within ACA free grant) | `$0.00` (demo traffic) | `$0.00` (revision deactivated) |
| Outbox/Audit Worker | Azure (`ledgerforge-worker`) | `0.25 vCPU / 0.5 GiB` | No ingress, `minReplicas: 1`, `maxReplicas: 1` | `$0.00` (~40 hrs/mo < 180k vCPU-s free grant) | **`~$11–$15/mo`** (24/7 overage) | `$0.00` (revision deactivated) |
| Financial Database | **Neon Free (`ledgerforge`)** | AWS `us-east-1`, 0.5 GB, 100 CU-hrs/mo | External TLS (`SslMode=Require`/`VerifyFull`) | **`$0.00`** | `$0.00` *(watch 100 CU-hr cap if worker runs 24/7)* | **`$0.00`** *(auto-suspends, no disk charge, no 7-day auto-restart!)* |
| Managed RabbitMQ | External (e.g., CloudAMQP Little Lemur) | Free tier, AMQPS `5671` | TLS 1.2/1.3 | **`$0.00`** | **`$0.00`** | **`$0.00`** |
| Container Registry | GitHub Container Registry (`ghcr.io`) | Public packages | Immutable `@sha256:` digests | **`$0.00`** | **`$0.00`** | **`$0.00`** |
| **TOTAL** | | | | **`$0.00/mo`** | **`~$11–$15/mo`** | **`$0.00/mo`** |

> **Major Cost Improvement vs. Azure PostgreSQL:** Switching to Neon Free eliminates PostgreSQL compute (`~$12.41/mo`), PostgreSQL 32 GiB storage (`~$3.68/mo` even while stopped), Private DNS Zone (`$0.50/mo` even while stopped), and the Azure 7-day PostgreSQL auto-restart risk. Running `--stop` between interviews brings recurring cloud spend to **`$0.00/mo`**.

---

## 4. Security Boundaries

- **Public Frontend:** Served from `ledgerforge-api` `./wwwroot` (single-origin, no CORS wildcard, zero secrets in `frontend/dist`, session JWTs & idempotency keys in JS memory only).
- **Visitor Demo Sessions:** `Demo__Enabled=true`, `100/day`, `10/IP/hr`, max `100` fictional units per write, own-account enforcement, write budget + TTL expiry, `AdminOnly` endpoints rejected (`403`), `Investigations__Enabled=false`, `MoneyAssistant__Enabled=false`.
- **Internal ML Proxy:** `/api/v1/ml/{evaluation-artifacts,fraud/predict,anomaly/predict}` require `[Authorize]`, allow-listed in `DemoSessionFilter`, rate-limited (`30 req/min/user`), `32 KB` max payload, `AllowAutoRedirect=false`, `X-API-Key` injected strictly server-side, `ledgerforge-ml` has `external: false`.
- **Neon Database Credentials:** Passed strictly as Container App secrets (`ConnectionStrings__Postgres=secretref:pg-conn`), TLS enforced (`SslMode=Require` or `VerifyFull`), never logged or committed. Use Neon's **direct (non-pooler)** connection string in Npgsql format (`Host=...neon.tech;Port=5432;Database=neondb;Username=...;Password=...;SslMode=Require;Trust Server Certificate=false`).

---

## 5. Approved Deployment Commands (Execute ONLY When Authorized)

### Step 1 — Register Required Azure Providers (Only 2 Providers Needed for Hybrid Neon Mode!)
```bash
az provider register --namespace Microsoft.App
az provider register --namespace Microsoft.OperationalInsights
# Wait until both report Registered:
for ns in Microsoft.App Microsoft.OperationalInsights; do
  printf "%-32s %s\n" "$ns" "$(az provider show --namespace "$ns" --query registrationState -o tsv)"
done
```

### Step 2 — Grant GHCR Write Scope, Build `linux/amd64` Images & Capture Digests
```bash
gh auth refresh -h github.com -s write:packages
gh auth token | docker login ghcr.io -u ChanduEsukula --password-stdin

SHA="$(git rev-parse --short HEAD)"
docker buildx build --platform linux/amd64 -f src/Banking.Api/Dockerfile -t "ghcr.io/chanduesukula/ledgerforge-api:sha-${SHA}" --push .
docker buildx build --platform linux/amd64 -f src/Banking.Worker/Dockerfile -t "ghcr.io/chanduesukula/ledgerforge-worker:sha-${SHA}" --push .
docker buildx build --platform linux/amd64 -f ml/Dockerfile -t "ghcr.io/chanduesukula/ledgerforge-ml:sha-${SHA}" --push ml/

API_IMAGE="$(docker buildx imagetools inspect "ghcr.io/chanduesukula/ledgerforge-api:sha-${SHA}" --format '{{.Name}}@{{.Manifest.Digest}}')"
WORKER_IMAGE="$(docker buildx imagetools inspect "ghcr.io/chanduesukula/ledgerforge-worker:sha-${SHA}" --format '{{.Name}}@{{.Manifest.Digest}}')"
ML_IMAGE="$(docker buildx imagetools inspect "ghcr.io/chanduesukula/ledgerforge-ml:sha-${SHA}" --format '{{.Name}}@{{.Manifest.Digest}}')"
```

### Step 3 — Phase 1: Provision ACA Platform + Migration Job (`databaseMode=external-neon`, `phase=migration`)
```bash
az group create --name rg-ledgerforge-demo --location eastus2

az deployment group create \
  --resource-group rg-ledgerforge-demo \
  --template-file deploy/azure/bicep/main.bicep \
  --parameters \
    location=eastus2 \
    namePrefix=ledgerforge \
    databaseMode=external-neon \
    phase=migration \
    deployStaticWebApp=false \
    apiImage="$API_IMAGE" \
    workerImage="$WORKER_IMAGE" \
    mlImage="$ML_IMAGE" \
    mlApiKey="$ML_API_KEY" \
    migrationConnection="$NEON_MIGRATION_CONN" \
    runtimeConnection="$NEON_RUNTIME_CONN" \
    jwtSigningKey="$JWT_SIGNING_KEY" \
    rabbitHost="$RABBIT_HOST" \
    rabbitVhost="$RABBIT_VHOST" \
    rabbitUsername="$RABBIT_USER" \
    rabbitPassword="$RABBIT_PASS"
```

### Step 4 — Run & Verify EF Core Migration Gate Against Neon
```bash
EXEC_NAME="$(az containerapp job start -g rg-ledgerforge-demo -n ledgerforge-migrate --query name -o tsv)"
az containerapp job execution show -g rg-ledgerforge-demo -n ledgerforge-migrate \
  --job-execution-name "$EXEC_NAME" --query properties.status -o tsv
# Proceed ONLY when status == "Succeeded".
```

### Step 5 — Phase 2: Deploy Applications (`phase=application`)
Re-run Step 3 with `phase=application`.

### Step 6 — Stop Between Interviews (`$0.00/mo`), Start Before Interviews, or Full Teardown
```bash
# Stop all compute (Neon auto-suspends to $0.00/mo):
DATABASE_MODE=external-neon ML_REVISION="$ML_REV" bash deploy/azure/deploy-azure-demo.sh --stop

# Start before an interview:
DATABASE_MODE=external-neon API_REVISION="$API_REV" WORKER_REVISION="$WORKER_REV" ML_REVISION="$ML_REV" \
  bash deploy/azure/deploy-azure-demo.sh --start

# Complete Azure teardown:
DATABASE_MODE=external-neon bash deploy/azure/deploy-azure-demo.sh --teardown
```
