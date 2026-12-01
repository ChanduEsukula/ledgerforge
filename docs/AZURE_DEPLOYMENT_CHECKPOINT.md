# LedgerForge — Azure Student Deployment Checkpoint

**Checkpoint Date:** 2026-12-01  
**Deployment Status:** Azure Identity, Resource Group, Regional Policy & Budget Safeguards Configured — **No Container Apps Provisioned Yet (`$0.00` Spend)**

---

## 1. Verified Azure Configuration

| Component | Verified State |
|---|---|
| **Subscription Offer** | **Azure for Students** — `Enabled` |
| **Spending Limit** | **ON** (hard platform cap against accidental credit overrun) |
| **Resource Group** | `rg-ledgerforge-prod` (metadata region: `eastus2`) |
| **Actual Deployment Region** | **`northcentralus`** (updated across Bicep, `azure-deploy.yml`, and deploy scripts) |
| **Registered Providers** | `Microsoft.App`, `Microsoft.OperationalInsights`, `Microsoft.ManagedIdentity` |
| **Billing Budget & Alerts** | Monthly **`$10.00`** budget configured with **`$5`**, **`$8`**, and **`$10`** alert thresholds |
| **ACA Consumption Availability** | Verified available in `northcentralus` |
| **Deployment Identity** | User-assigned managed identity **`ledgerforge-github-deploy`** created (bypasses university Entra app-registration restriction without storing long-lived secrets) |
| **RBAC Scope** | Resource-group-scoped **`Contributor`** on `rg-ledgerforge-prod` verified |
| **GitHub OIDC Federation** | Federated credential **`github-azure-production`** created on `ledgerforge-github-deploy` (configured, not yet end-to-end tested in GitHub Actions) |
| **Cost & Scale Posture** | Scale-to-zero (`minReplicas: 0`) for `api` and `ml`, ACA Consumption profile, optional `deployWorker=false`, LLM endpoints disabled (`false`), `$0.00/mo` idle target preserved |

---

## 2. Known Blockers & Open Items

1. **University Microsoft Entra Policy Restricts App Registrations:** Creating standard Entra ID Application Registrations is restricted by the university tenant. **Resolved cleanly** via User-Assigned Managed Identity (`ledgerforge-github-deploy`) + federated identity credential.
2. **East US 2 Blocked by Subscription Policy:** Deploying compute resources to `eastus2` is disallowed by the Azure for Students regional policy. **Resolved cleanly** by switching all deployment defaults (`infra/azure/main.bicep`, `.github/workflows/azure-deploy.yml`, `deploy/azure/`) to **`northcentralus`** (preserving `rg-ledgerforge-prod` whose metadata region is `eastus2`).
3. **GitHub `azure-production` Environment API Returns HTTP 404:** On a private personal repository without GitHub Pro / GitHub Education, GitHub Environments are unavailable (API returns `404`), blocking environment-scoped secrets and environment-bound OIDC subject matching (`repo:<owner>/<repo>:environment:azure-production`) until either:
   - The repository is made **Public** (also unlocks `$0/mo` unlimited GHCR storage for the `1.76 GB` ML image), OR
   - **GitHub Education** is approved, OR
   - Federated credential subject + workflow are adjusted to branch-scoped OIDC (`repo:<owner>/<repo>:ref:refs/heads/main`) with repository-level secrets (only if keeping the repo private).
4. **GitHub Education Application Deferred:** Deferred for now; not blocking if repo is made public or branch-scoped OIDC is chosen.
5. **Remaining Azure Student Credit Balance Unverified:** Exact remaining credit balance has not yet been confirmed in the Azure Education Hub / Sponsorship portal.
6. **Azure Portal Subscription Visibility Unresolved:** Subscription is accessible and verified via Azure CLI (`az`), but Portal tenant/directory switching visibility remains unresolved.
7. **OIDC Login Not Yet End-to-End Tested:** `github-azure-production` federated credential is created on Azure, but has not yet been exercised by a live `azure-deploy.yml` run.

---

## 3. Exact Remaining Steps Before First Live Cloud Deployment

1. **Resolve GitHub Environment / Visibility Choice (No Action Taken Automatically):**
   - Decide whether to make `ChanduEsukula/ledgerforge` **Public** (recommended for 2027–2028 Stripe/Microsoft portfolio + `$0` GHCR unlimited storage + free GitHub Environments) or obtain GitHub Education / switch OIDC to `ref:refs/heads/main`.
2. **Verify Remaining Student Credit & Portal Visibility:** Confirm remaining credit balance in Azure Education Hub and switch to the matching Entra directory in Azure Portal if needed.
3. **Configure GitHub Secrets (Never in Git or Chat):**
   - `AZURE_CLIENT_ID` (client ID of `ledgerforge-github-deploy`), `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`
   - `POSTGRES_MIGRATION_CONNECTION` (Neon `production` direct `neondb_owner` URI, `sslmode=verify-full`)
   - `POSTGRES_RUNTIME_CONNECTION` (Neon `production` pooled `-pooler` `ledgerforge_runtime` URI, `sslmode=verify-full`)
   - `JWT_SIGNING_KEY` (`openssl rand -base64 48`), `ML_API_KEY` (`openssl rand -hex 32`)
4. **Execute First Live Deployment (`workflow_dispatch`):** Run `.github/workflows/azure-deploy.yml` targeting `northcentralus` / `rg-ledgerforge-prod` with `deploy_ml_service=true`, `deploy_worker=false`, `deploy_static_web_app=false`.
5. **Complete Step 4 Live Cloud Verification & Step 5 v1.0.0 Release:** Verify live HTTPS URL, `/health/live`, `/health/ready`, Production Swagger `404`, demo session isolation, transfers, idempotency, double-entry journal inspector, ML inference, Trivy scan pass, and ACA + Neon scale-to-zero.
