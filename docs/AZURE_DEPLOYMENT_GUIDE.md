# LedgerForge — Step-by-Step Azure Deployment Guide

This guide documents the complete, repeatable procedure to deploy, verify, operate, roll back, and clean up LedgerForge on Microsoft Azure from a clean environment.

> **Important Cost & Safety Rule:** Do not run live deployment commands (`--execute` or `az deployment group create`) unless you have explicitly approved cloud provisioning and verified your subscription budget alerts. See [`docs/AZURE_COST_ESTIMATE.md`](AZURE_COST_ESTIMATE.md) first.

---

## 1. Required Azure Subscription & Permissions

1. **Azure Subscription:** An active Azure subscription (e.g., *Azure for Students* or *Pay-As-You-Go*).
2. **RBAC Role Requirements:**
   - **To register Azure Resource Providers (one-time per subscription):** `Owner` or `Contributor` at the subscription scope (or specific `/register/action` permission for the required namespaces).
   - **To deploy Bicep templates & manage Container Apps:** `Contributor` scoped to the dedicated resource group (`rg-ledgerforge-demo`).
   - **To configure GitHub Actions OIDC federated credentials:** Permission in Microsoft Entra ID to create an App Registration (or User-Assigned Managed Identity) and assign `Contributor` on the target resource group.
3. **Required Azure Resource Providers:**
   - `Microsoft.App` (Azure Container Apps & Jobs)
   - `Microsoft.OperationalInsights` (Log Analytics Workspace)
   - `Microsoft.Web` *(only if `deployStaticWebApp=true`)*
   - `Microsoft.DBforPostgreSQL` and `Microsoft.Network` *(only if `databaseMode=azure-postgres`)*

Check current provider registration status (read-only, $0 cost):

```bash
bash deploy/azure/deploy-azure-demo.sh --check-prereqs
```

Register providers (run **only** after explicit approval to deploy):

```bash
az provider register --namespace Microsoft.App
az provider register --namespace Microsoft.OperationalInsights
az provider register --namespace Microsoft.Web
# Optional: only if deploying Azure PostgreSQL Flexible Server instead of external-neon
az provider register --namespace Microsoft.DBforPostgreSQL
az provider register --namespace Microsoft.Network
```

---

## 2. Local Prerequisites

Verify your local toolchain before building or validating templates:

- **Azure CLI (`az`) with Bicep CLI:** `az --version && az bicep version` (tested with `azure-cli 2.93+`, `Bicep CLI 0.49+`)
- **Docker Desktop with Buildx (`linux/amd64` support):** `docker buildx version` (required on Apple Silicon M-series Macs to build `linux/amd64` images for Azure Container Apps)
- **.NET 10 SDK:** `dotnet --version` (`10.0.x`)
- **Node.js 22+ & npm:** `node --version`
- **Python 3.11+:** `python3 --version`

Run offline validation (zero cloud access required):

```bash
python3 deploy/azure/validate-offline.py
az bicep build --file infra/azure/main.bicep --stdout > /dev/null
python3 -m unittest deploy/azure/test-deploy-azure-demo.py -v
```

---

## 3. Azure Identity & GitHub Actions OIDC Configuration

LedgerForge uses **OpenID Connect (OIDC) Workload Identity Federation** in [`.github/workflows/azure-deploy.yml`](../.github/workflows/azure-deploy.yml) so GitHub Actions never stores a long-lived Azure client secret.

### 3.1 Create Entra ID App Registration & Federated Credential

```bash
# 1. Set variables
SUBSCRIPTION_ID="$(az account show --query id -o tsv)"
TENANT_ID="$(az account show --query tenantId -o tsv)"
RG_NAME="rg-ledgerforge-demo"
LOCATION="eastus2"
GITHUB_REPO="ChanduEsukula/ledgerforge"

# 2. Create the target Resource Group
az group create --name "$RG_NAME" --location "$LOCATION"

# 3. Create App Registration & Service Principal
APP_ID="$(az ad app create --display-name "ledgerforge-github-oidc" --query appId -o tsv)"
az ad sp create --id "$APP_ID"

# 4. Grant least-privilege Contributor role scoped strictly to rg-ledgerforge-demo
az role assignment create \
  --assignee "$APP_ID" \
  --role "Contributor" \
  --scope "/subscriptions/${SUBSCRIPTION_ID}/resourceGroups/${RG_NAME}"

# 5. Create OIDC Federated Credential for the 'azure-production' GitHub Environment
az ad app federated-credential create \
  --id "$APP_ID" \
  --parameters '{
    "name": "github-actions-azure-production",
    "issuer": "https://token.actions.githubusercontent.com",
    "subject": "repo:'"${GITHUB_REPO}"':environment:azure-production",
    "description": "GitHub Actions OIDC deploy for LedgerForge azure-production environment",
    "audiences": ["api://AzureADTokenExchange"]
  }'
```

### 3.2 Configure GitHub Environment (`azure-production`)

In GitHub → **Settings → Environments → New environment (`azure-production`)**:
1. Enable **Required reviewers** (add yourself) so no workflow can ever deploy without explicit manual approval.
2. Add the following Environment Secrets:
   - `AZURE_CLIENT_ID`: Value of `$APP_ID`
   - `AZURE_TENANT_ID`: Value of `$TENANT_ID`
   - `AZURE_SUBSCRIPTION_ID`: Value of `$SUBSCRIPTION_ID`
   - `JWT_SIGNING_KEY`: Output of `openssl rand -base64 48`
   - `ML_API_KEY`: Output of `openssl rand -base64 32`
   - `POSTGRES_MIGRATION_CONNECTION`: Dedicated DDL migration connection string (`SslMode=VerifyFull`)
   - `POSTGRES_RUNTIME_CONNECTION`: Least-privilege DML runtime connection string (`SslMode=VerifyFull`)
   - `RABBITMQ_HOST`, `RABBITMQ_VHOST`, `RABBITMQ_USERNAME`, `RABBITMQ_PASSWORD`: External AMQPS broker credentials
   - `GHCR_PULL_USERNAME` & `GHCR_PULL_PASSWORD`: *(Required if GHCR container packages are Private; leave both unset if packages are Public)* A dedicated least-privilege GitHub fine-grained Personal Access Token (PAT) with `read:packages` only. **Never** pass `GITHUB_TOKEN` to Azure Container Apps because `GITHUB_TOKEN` expires when the workflow run ends, causing scale-from-zero pulls to fail.
   - `OTEL_EXPORTER_OTLP_ENDPOINT` *(Optional)*: Absolute `http://` or `https://` OTLP collector endpoint (e.g., Azure Container Apps built-in OpenTelemetry agent endpoint) without embedded credentials.

> **Initial Database Path vs. Future Azure PostgreSQL Option:** The GitHub Actions workflow (`.github/workflows/azure-deploy.yml`) targets **`databaseMode = 'external-neon'`** (external PostgreSQL 16 over TLS with `SslMode=VerifyFull`), where you create the `lf_runtime` role before running the workflow. Private VNet Azure Database for PostgreSQL Flexible Server (`databaseMode = 'azure-postgres'`) remains defined in `infra/azure/platform.bicep` as a future option until VNet-internal role-bootstrap automation is implemented.

> **Container Security Gate (Trivy):** `azure-deploy.yml` runs blocking Trivy scans (`exit-code: '1'`) on **all** deployed images (`ledgerforge-api`, `ledgerforge-worker`, and `ledgerforge-ml` when enabled) for `CRITICAL,HIGH` OS and library vulnerabilities. Narrowly scoped exception: `ignore-unfixed: true` ignores only upstream CVEs that have no released upstream patch; every fixable CRITICAL/HIGH CVE blocks deployment.

---

## 4. Database Initialization & Least-Privilege Role Separation

LedgerForge separates database schema migration (`DDL`) from application runtime execution (`DML`):

1. **Migration Role (`lf_migrator` or bootstrap owner):** Used exclusively by the one-shot `ledgerforge-migrate` Container Apps Job to create tables, indexes, and PL/pgSQL triggers (`journal_entry_balance_guard`, `ledger_reject_mutation`, `transfer_reversal_structure_guard`).
2. **Runtime Role (`lf_runtime`):** Used by `ledgerforge-api` and `ledgerforge-worker`. Needs only `CONNECT`, `USAGE ON SCHEMA public`, and `SELECT, INSERT, UPDATE, DELETE` on application tables (plus `EXECUTE` on trigger functions). Note that `DELETE` is only ever executed by `InboxRetentionWorker` on 90-day expired `inbox_messages` rows; financial tables (`event_store`, `journal_entries`, `journal_postings`, `transfer_reversals`, `reconciliation_runs`) enforce database-level `BEFORE UPDATE OR DELETE` immutability triggers that reject mutations even from superusers.

Bootstrap SQL for creating the least-privilege runtime role after initial migration:

```sql
-- Run once as database administrator after Phase 1 migration completes:
CREATE ROLE lf_runtime WITH LOGIN PASSWORD '<STRONG_GENERATED_RUNTIME_PASSWORD>';
GRANT CONNECT ON DATABASE banking_api TO lf_runtime;
GRANT USAGE ON SCHEMA public TO lf_runtime;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO lf_runtime;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO lf_runtime;
ALTER DEFAULT PRIVILEGES IN SCHEMA public GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO lf_runtime;
```

---

## 5. Container Build & Publishing (`linux/amd64`)

When building on Apple Silicon (ARM64) for Azure Container Apps (`linux/amd64`), always target `linux/amd64` and record the immutable image digest (`@sha256:...`):

```bash
COMMIT_SHA="$(git rev-parse --short HEAD)"
GHCR_OWNER="chanduesukula"

# 1. Build & push Banking.Api (includes React 19 SPA in /app/wwwroot)
docker buildx build --platform linux/amd64 \
  -f src/Banking.Api/Dockerfile \
  -t "ghcr.io/${GHCR_OWNER}/ledgerforge-api:sha-${COMMIT_SHA}" \
  --push .

# 2. Build & push Banking.Worker
docker buildx build --platform linux/amd64 \
  -f src/Banking.Worker/Dockerfile \
  -t "ghcr.io/${GHCR_OWNER}/ledgerforge-worker:sha-${COMMIT_SHA}" \
  --push .

# 3. Build & push ledgerforge-ml (optional Python FastAPI + PyTorch CPU inference image)
docker buildx build --platform linux/amd64 \
  -f ml/Dockerfile \
  -t "ghcr.io/${GHCR_OWNER}/ledgerforge-ml:sha-${COMMIT_SHA}" \
  --push ./ml
```

Retrieve the immutable digests:

```bash
API_IMAGE="$(docker buildx imagetools inspect ghcr.io/${GHCR_OWNER}/ledgerforge-api:sha-${COMMIT_SHA} --format '{{.Name}}@{{.Manifest.Digest}}')"
WORKER_IMAGE="$(docker buildx imagetools inspect ghcr.io/${GHCR_OWNER}/ledgerforge-worker:sha-${COMMIT_SHA} --format '{{.Name}}@{{.Manifest.Digest}}')"
ML_IMAGE="$(docker buildx imagetools inspect ghcr.io/${GHCR_OWNER}/ledgerforge-ml:sha-${COMMIT_SHA} --format '{{.Name}}@{{.Manifest.Digest}}')"
```

---

## 6. Two-Phase Infrastructure & Application Deployment

### Option A: Automated via GitHub Actions OIDC
1. Navigate to **Actions → Azure Deploy (OIDC + Manual Gate) → Run workflow**.
2. Choose `eastus2`, `rg-ledgerforge-demo`, and `database_mode` (`external-neon` or `azure-postgres`).
3. Approve the `azure-production` environment gate when prompted.

### Option B: Repeatable CLI Execution via `infra/azure/main.bicep`

First, preview the deployment in dry-run mode ($0 cost, zero Azure mutations):

```bash
bash deploy/azure/deploy-azure-demo.sh --dry-run
```

To execute the two-phase Bicep rollout directly:

```bash
# Phase 1: Deploy Platform & Manual Migration Job (no active application writers)
az deployment group create \
  --resource-group rg-ledgerforge-demo \
  --template-file infra/azure/main.bicep \
  --parameters \
    location=eastus2 \
    phase=migration \
    databaseMode=external-neon \
    apiImage="$API_IMAGE" \
    workerImage="$WORKER_IMAGE" \
    mlImage="$ML_IMAGE" \
    mlApiKey="$ML_API_KEY" \
    migrationConnection="$POSTGRES_MIGRATION_CONNECTION" \
    runtimeConnection="$POSTGRES_RUNTIME_CONNECTION" \
    jwtSigningKey="$JWT_SIGNING_KEY" \
    rabbitHost="$RABBITMQ_HOST" \
    rabbitVhost="$RABBITMQ_VHOST" \
    rabbitUsername="$RABBITMQ_USERNAME" \
    rabbitPassword="$RABBITMQ_PASSWORD" \
  --only-show-errors --output none

# Gate: Start one-shot migration job and poll exact execution until Succeeded
EXEC_NAME="$(az containerapp job start -g rg-ledgerforge-demo -n ledgerforge-migrate --query name -o tsv)"
az containerapp job execution show -g rg-ledgerforge-demo -n ledgerforge-migrate --job-execution-name "$EXEC_NAME" --query properties.status -o tsv

# Phase 2: Only after status == Succeeded, deploy API, Worker, and internal ML Container Apps
az deployment group create \
  --resource-group rg-ledgerforge-demo \
  --template-file infra/azure/main.bicep \
  --parameters \
    location=eastus2 \
    phase=application \
    databaseMode=external-neon \
    apiImage="$API_IMAGE" \
    workerImage="$WORKER_IMAGE" \
    mlImage="$ML_IMAGE" \
    mlApiKey="$ML_API_KEY" \
    migrationConnection="$POSTGRES_MIGRATION_CONNECTION" \
    runtimeConnection="$POSTGRES_RUNTIME_CONNECTION" \
    jwtSigningKey="$JWT_SIGNING_KEY" \
    rabbitHost="$RABBITMQ_HOST" \
    rabbitVhost="$RABBITMQ_VHOST" \
    rabbitUsername="$RABBITMQ_USERNAME" \
    rabbitPassword="$RABBITMQ_PASSWORD" \
  --only-show-errors --output none
```

---

## 7. Frontend Deployment Options

1. **Default Single-Origin Mode (`deployStaticWebApp=false`):**
   - `src/Banking.Api/Dockerfile` compiles the React 19 SPA (`frontend/dist`) and serves it directly from `/app/wwwroot` on the `ledgerforge-api` Container App (`https://ledgerforge-api.<env>.eastus2.azurecontainerapps.io`).
   - Zero additional frontend deployment step or CORS configuration is needed.
2. **Optional Split-Origin Mode (`deployStaticWebApp=true`):**
   - Bicep provisions `Microsoft.Web/staticSites@2024-04-01` (`ledgerforge-web`, Free tier).
   - Configure `Cors__AllowedOrigins__0="https://<your-static-web-app>.azurestaticapps.net"` on `ledgerforge-api` and deploy `frontend/dist` using `Azure/static-web-apps-deploy@v1`.

---

## 8. Health Checks, Logs & Observability Verification

### 8.1 Verify HTTP Health & Security Headers

```bash
API_FQDN="$(az containerapp show -g rg-ledgerforge-demo -n ledgerforge-api --query properties.configuration.ingress.fqdn -o tsv)"

# Liveness probe (process up)
curl -i "https://${API_FQDN}/health/live"

# Readiness probe (PostgreSQL connectivity verified with transient retry)
curl -i "https://${API_FQDN}/health/ready"
```

Verify that responses include `HTTP/2 200`, `X-Correlation-ID`, `X-Request-ID`, `X-Trace-ID`, `X-Content-Type-Options: nosniff`, and `X-Frame-Options: DENY`.

### 8.2 Live OpenTelemetry Metrics & Traces Verification (After Deployment)

`Banking.Api` and `Banking.Worker` include `OpenTelemetry.Exporter.OpenTelemetryProtocol` (`1.19.1`), exporting `LedgerForge.Operations` spans and metrics (`ledgerforge.financial.operations.total`, `ledgerforge.outbox.delivery.lag.ms`, `ledgerforge.inbox.messages.total`, `ledgerforge.reconciliation.discrepancies.count`) whenever `OTEL_EXPORTER_OTLP_ENDPOINT` (or `Observability:OtlpEndpoint`) is configured. **Live Azure OTLP ingestion has not yet been verified because no Azure resources have been provisioned.** After a live deployment with Azure Container Apps OpenTelemetry agent or an OTLP collector enabled:

1. Confirm `OTEL_EXPORTER_OTLP_ENDPOINT` is present in the Container App environment configuration (`az containerapp show ...`).
2. Trigger one demo session + transfer (`POST /api/v1/demo/sessions`, `POST /api/v1/transfers`).
3. Verify `ledgerforge.financial.operations.total` and `financial.transfer` spans appear in Azure Monitor Metrics / Application Insights or your OTLP backend.

### 8.3 Query Structured Logs in Log Analytics (KQL)

Run from Azure CLI or Azure Portal → Log Analytics Workspace (`ledgerforge-logs`):

```kusto
// Trace a single financial operation across API, Outbox, and Durable Inbox Consumer
ContainerAppConsoleLogs_CL
| where TimeGenerated > ago(1h)
| where Log_s has "CorrelationId" or Log_s has "financial.transfer" or Log_s has "outbox.publish" or Log_s has "inbox.consume"
| project TimeGenerated, ContainerAppName_s, Log_s
| order by TimeGenerated desc
```

---

## 9. Rollback, Pause/Resume & Resource Cleanup Procedures

### 9.1 Coordinated Rollback Procedure
Never roll back `ledgerforge-api` in isolation without checking worker and database schema compatibility (`deploy-azure-demo.sh --rollback` explicitly blocks uncoordinated single-container rollback):
1. Check whether the migration applied in the release was additive (e.g., adding tables/indexes). Additive migrations in LedgerForge are backward-compatible with prior code revisions.
2. Redeploy Phase 2 (`phase=application`) pinning **both** `apiImage` and `workerImage` (and `mlImage` if used) to the last known-good `@sha256` digests from your release manifest.
3. Re-run the post-deployment health and demo-session smoke checks.

### 9.2 Pause Compute Between Interviews (`$0` Compute Spend)

```bash
# Deactivates all active revisions of api, worker, and ml (and stops Azure PG if azure-postgres mode)
bash deploy/azure/deploy-azure-demo.sh --stop
```

To resume before an interview demonstration using recorded revision names:

```bash
API_REVISION="<recorded-api-rev>" WORKER_REVISION="<recorded-worker-rev>" bash deploy/azure/deploy-azure-demo.sh --start
```

### 9.3 Complete Teardown (Halt All Azure Charges Permanently)

```bash
# Deletes rg-ledgerforge-demo and all contained resources
bash deploy/azure/deploy-azure-demo.sh --teardown
# Verify deletion completed:
az group exists --name rg-ledgerforge-demo
```
