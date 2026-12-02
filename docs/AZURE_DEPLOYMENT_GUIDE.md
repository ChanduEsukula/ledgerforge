# LedgerForge — Azure Container Apps Deployment Guide

**Target Platform:** Azure Container Apps (Consumption Profile, `northcentralus` in resource group `rg-ledgerforge-prod`) + Neon PostgreSQL 18.7 Free (`aws-us-east-1`) + GitHub Container Registry (`ghcr.io`)  
**Canonical IaC:** [`infra/azure/`](../infra/azure/) (`main.bicep`, `platform.bicep`, `migration.bicep`, `applications.bicep`)  
**Deployment Workflow:** [`.github/workflows/azure-deploy.yml`](../.github/workflows/azure-deploy.yml) (manual `workflow_dispatch` + GitHub OIDC via User-Assigned Managed Identity `ledgerforge-github-deploy`)  
**Current Setup Checkpoint:** [`docs/AZURE_DEPLOYMENT_CHECKPOINT.md`](./AZURE_DEPLOYMENT_CHECKPOINT.md)

---

## 1. Billable Resource Inventory & Monthly Cost Estimates (Verified 2026)

> **Honest FinOps Disclaimer:** While idle and light demonstration usage targets `$0.00/month` within Azure and Neon free grants, **zero cost is never guaranteed** if traffic spikes, if `deploy_worker=true` is left running 24/7, or if provider free-tier terms change. Always configure Azure Cost Management budget alerts ($5 and $10) before deploying.

| Resource | SKU / Sizing | Free Grant / Cap | Idle Cost | Demo Cost (5–10 Interviews/mo) | Moderate Cost (~120h API + 40h ML) |
|---|---|---|---|---|---|
| **`ledgerforge-api`** (ACA) | Consumption, `0.5 vCPU / 1 GiB`, `minReplicas: 0`, `maxReplicas: 2` | 180k vCPU-s, 360k GiB-s, 2M reqs/mo | `$0.00` | `$0.00` | `~$2.00 – $3.00` |
| **`ledgerforge-ml`** (ACA, internal) | Consumption, `0.75 vCPU / 1.5 GiB`, `minReplicas: 0`, `maxReplicas: 1` | Shares ACA free grant | `$0.00` | `$0.00` | `~$1.30 – $2.00` |
| **`ledgerforge-migrate`** (ACA Job) | Manual one-shot, `0.5 vCPU / 1 GiB` (~15s/deploy) | Shares ACA free grant | `$0.00` | `$0.00` | `$0.00` |
| **`ledgerforge-worker`** (Optional) | `deployWorker=false` by default (`0.25 vCPU / 0.5 GiB`, `minReplicas: 1` if enabled) | **Warning:** 24/7 uses ~648k vCPU-s/mo (~$5–$12/mo) + prevents Neon auto-suspend | `$0.00` (off) | `$0.00` (enable only during live demo) | `$0.00` (off) |
| **Log Analytics** (`ledgerforge-logs`) | `PerGB2018`, 30-day retention, `dailyQuotaGb: 0.1` | First **5 GB/mo** free (capped at ~3 GB/mo) | `$0.00` | `$0.00` | `$0.00` |
| **Neon PostgreSQL 18.7** | Free Tier (`aws-us-east-1`), 5-min auto-suspend | 100 CU-h/mo, 1 GB storage, 5 GB egress | `$0.00` | `$0.00` | `$0.00` (within 100 CU-h) |
| **GHCR (`ghcr.io`)** | Public OCI container images | Free for public repos | `$0.00` | `$0.00` | `$0.00` |
| **ACA Secrets (`@secure()`)** | Native encrypted container secrets (no Key Vault) | Included | `$0.00` | `$0.00` | `$0.00` |
| **Estimated Total** | | | **`$0.00 / mo`** | **`$0.00 / mo`** | **`~$3.30 – $5.00 / mo`** |

---

## 2. One-Time Preflight Setup (Manual Steps)

### 2.1 Complete Neon Setup
Follow [`docs/NEON_SETUP_GUIDE.md`](./NEON_SETUP_GUIDE.md) to create your Neon Free project (`aws-us-east-1`) and run `deploy/neon/bootstrap-roles.sql`.

### 2.2 Register Azure Providers & Configure Managed Identity OIDC
*(Note: For university Entra tenants that restrict App Registrations, use a User-Assigned Managed Identity `ledgerforge-github-deploy` as configured in [`docs/AZURE_DEPLOYMENT_CHECKPOINT.md`](./AZURE_DEPLOYMENT_CHECKPOINT.md).)*

```bash
# 1. Sign in and set target subscription
az login
az account set --subscription "<YOUR_SUBSCRIPTION_ID>"

# 2. Register required Azure resource providers (fail-closed in workflow)
az provider register --namespace Microsoft.App
az provider register --namespace Microsoft.OperationalInsights
az provider register --namespace Microsoft.ManagedIdentity

# 3. Create Resource Group (deployment target region: northcentralus)
az group create --name rg-ledgerforge-prod --location eastus2

# 4. Create User-Assigned Managed Identity & resource-group-scoped Contributor role
az identity create --name ledgerforge-github-deploy --resource-group rg-ledgerforge-prod --location northcentralus
PRINCIPAL_ID=$(az identity show -n ledgerforge-github-deploy -g rg-ledgerforge-prod --query principalId -o tsv)
az role assignment create \
  --assignee-object-id "$PRINCIPAL_ID" \
  --assignee-principal-type ServicePrincipal \
  --role "Contributor" \
  --scope "/subscriptions/<YOUR_SUBSCRIPTION_ID>/resourceGroups/rg-ledgerforge-prod"

# 5. Add Federated Credential bound strictly to the 'azure-production' GitHub Environment
az identity federated-credential create \
  --name github-azure-production \
  --identity-name ledgerforge-github-deploy \
  --resource-group rg-ledgerforge-prod \
  --issuer "https://token.actions.githubusercontent.com" \
  --subject "repo:ChanduEsukula/ledgerforge:environment:azure-production" \
  --audience "api://AzureADTokenExchange"
```

### 2.3 Configure Azure Budget Alerts
In Azure Portal / CLI (**Cost Management + Billing → Budgets**), configure a monthly **`$10.00`** budget on `rg-ledgerforge-prod` with **`$5`**, **`$8`**, and **`$10`** alerts (alongside Azure for Students Spending Limit = ON).

### 2.4 Configure GitHub Environment `azure-production` Secrets
In GitHub → **Settings → Environments → `azure-production`** (enable **Required reviewers** for manual approval):
- `AZURE_CLIENT_ID` (`$APP_ID`), `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`
- `POSTGRES_MIGRATION_CONNECTION` (Neon **direct** URI, `neondb_owner`, `sslmode=verify-full`)
- `POSTGRES_RUNTIME_CONNECTION` (Neon **pooled `-pooler`** URI, `ledgerforge_runtime`, `sslmode=verify-full`)
- `JWT_SIGNING_KEY` (`openssl rand -base64 48`)
- `ML_API_KEY` (`openssl rand -hex 32`)
- *(Optional — only if enabling `deploy_worker=true`)*: `RABBITMQ_HOST`, `RABBITMQ_VHOST`, `RABBITMQ_USERNAME`, `RABBITMQ_PASSWORD` (CloudAMQP LavinMQ Free)

---

## 3. Deployment Procedure

1. Open GitHub → **Actions → `Azure Deploy (OIDC + Manual Gate)` → Run workflow**.
2. Inputs:
   - `azure_location`: `northcentralus`
   - `resource_group`: `rg-ledgerforge-prod`
   - `deploy_ml_service`: `true`
   - `deploy_worker`: `false` *(keep `false` for `$0/mo` idle hosting; set `true` only during live RabbitMQ demos)*
   - `deploy_static_web_app`: `false` *(SPA is served single-origin from `ledgerforge-api`)*
3. Pipeline execution stages:
   - Validates Bicep (`az bicep build`), offline policy checks, and migration-gate tests.
   - Generates frozen ML artifacts (`train_and_export_artifacts.py`) + SHA-256 manifest.
   - Builds `linux/amd64` containers locally and runs **blocking pre-publish Trivy scans** (`CRITICAL,HIGH`).
   - Pushes scanned images to lowercased `ghcr.io/chanduesukula/ledgerforge-*:sha-<commit>` and exports `@sha256:...` digests.
   - Verifies existing resource group `rg-ledgerforge-prod` read-only (`az group show`, preserving `eastus2` RG metadata region and RG-scoped `Contributor` RBAC) and deploys resources into `northcentralus`.
   - **Phase 1 Bicep (`phase=migration`):** Provisions Log Analytics, ACA Environment, and `ledgerforge-migrate` job.
   - **Fail-Closed Migration Gate:** Runs `deploy/azure/migration-gate.sh` to execute `--migrate-only` and blocks rollout unless terminal state is `Succeeded`.
   - **Phase 2 Bicep (`phase=application`):** Deploys `ledgerforge-api` (and internal `ledgerforge-ml`).
   - **Post-Deployment Smoke Tests:** Verifies `/health/live`, `/health/ready`, `/`, security headers (`X-Content-Type-Options`, `X-Frame-Options`), and `POST /api/v1/demo/sessions` (`201 Created`).

---

## 4. Post-Deployment Smoke Test & Rollback Procedures

### Manual Verification Commands
```bash
BASE_URL="https://$(az containerapp show -g rg-ledgerforge-prod -n ledgerforge-api --query properties.configuration.ingress.fqdn -o tsv)"
curl -sfI "$BASE_URL/health/live" | grep -iE "200|x-content-type-options|x-frame-options"
curl -sf "$BASE_URL/health/ready"
# Confirm Swagger is disabled in Production (expect 404)
curl -s -o /dev/null -w "%{http_code}\n" "$BASE_URL/swagger/v1/swagger.json"
```

### Rollback & Emergency Cost-Stop Procedures
- **Instant Revision Rollback:** Re-run `azure-deploy.yml` from the last known-good commit SHA (digest-pinned images ensure bit-exact rollback; EF Core migrations are forward-compatible).
- **Pause All Compute (Zero Spend Between Interview Cycles):**
  ```bash
  az containerapp revision list -g rg-ledgerforge-prod -n ledgerforge-api --query "[?properties.active].name" -o tsv \
    | xargs -I{} az containerapp revision deactivate -g rg-ledgerforge-prod -n ledgerforge-api --revision {}
  ```
- **Complete Teardown:**
  ```bash
  az group delete --name rg-ledgerforge-prod --yes --no-wait
  ```
