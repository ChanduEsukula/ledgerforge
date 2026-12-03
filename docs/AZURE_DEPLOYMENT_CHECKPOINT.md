# LedgerForge — Azure Student Deployment & Final Security Checkpoint

**Checkpoint Date:** 2026-12-03  
**Deployment Status:** **Live & Finalized (`v1.0.0`)** — Azure Deployment #7 ([run `47228765210`](https://github.com/ChanduEsukula/ledgerforge/actions/runs/47228765210)) and CI ([run `47222435845`](https://github.com/ChanduEsukula/ledgerforge/actions/runs/47222435845)) passed all gates on commit `4ab3ed32bf2b3f8cde035d2459af271cb42e7669`

---

## 1. Verified Live Azure Configuration (Read-Only Audit 2026-12-03 — Deployment #7)

| Component | Verified Live State |
|---|---|
| **Subscription Offer** | **Azure for Students** — `Enabled` (**Spending Limit = ON**) |
| **Resource Group** | `rg-ledgerforge-prod` (only 6 minimal resources; **no** Azure PostgreSQL, **no** ACR, **no** NAT Gateway, **no** Worker) |
| **Deployment Region & Mode** | **`northcentralus`**, `Microsoft.App/managedEnvironments@2026-07-01`, `environmentMode: WorkloadProfiles`, **`Consumption` workload profile only** |
| **External API + SPA** | `ledgerforge-api` (`ledgerforge-api--0000001`, `Running`, `External: true`, `minReplicas: 0`, `maxReplicas: 2`, `Consumption`) — `https://ledgerforge-api.blackpond-2a103e3f.northcentralus.azurecontainerapps.io` (`/health/live`, `/health/ready`, `/` all verified `200 OK` with `X-Content-Type-Options: nosniff` & `X-Frame-Options: DENY`) |
| **Internal Python ML Service** | `ledgerforge-ml` (`ledgerforge-ml--0000001`, `Running`, `External: false` — internal ingress only, `minReplicas: 0`, `maxReplicas: 1`, `Consumption`) |
| **Migration Safety Gate** | `ledgerforge-migrate` (`Manual` Container Apps Job, `Succeeded`) + `deploy/azure/migration-gate.sh` (tolerates documented transient `Unknown` status within bounded timeout; fail-closed unless `Succeeded`) |
| **Background Worker & Cloud LLM** | **Disabled** (`deployWorker=false`, `MoneyAssistant__Enabled=false`, `Investigations__Enabled=false`, `Database__ApplyMigrationsOnStartup=false`) |
| **Log Analytics Workspace** | `ledgerforge-logs` — `30`-day retention, hard daily cap **`0.1 GB/day`** (within 5 GB/month free grant) |
| **Container Registry (GHCR)** | Public digest-pinned images (`ledgerforge-api@sha256:f7ccd4e4a823...` and `ledgerforge-ml@sha256:bb5b3324796e...`) |
| **OIDC & Secret Preflight** | User-assigned managed identity `ledgerforge-github-deploy` federated strictly to `environment:azure-production` + fail-closed `deploy/azure/validate-deploy-secrets.py` + canonical `deploy/azure/smoke-verify.py` (passed in Deployment #7) |
| **Cost & Scale Posture** | Configured for free-tier/minimal hosting via scale-to-zero (`minReplicas: 0`) and Neon Free tier (**not a verified `$0.00` billing claim**; protected by `$10/mo` budget alert + Azure for Students Spending Limit ON) |

---

## 2. Final Security Verification Summary (Commit `1e08a9d`)

> **Honest Security Posture:** LedgerForge is **not** claimed to be vulnerability-free. The table below records exact scanner versions, database timestamps, fixable vs. unfixed counts, and coverage limitations.

| Scan / Tool | Target & Version / DB Timestamp | Actual Verified Result | Limitations |
|---|---|---|---|
| **Trivy Container Scan (API)** | `ledgerforge-api` (`sha256:15d96c3b7303...`, Ubuntu 24.04 + .NET 10.0.15); Trivy `0.77.0`, DB v2 `UpdatedAt: 2026-12-02 19:16:36 UTC` | **0 CRITICAL / HIGH findings** across OS packages and all 3 `.NET` dependency targets | Reflects DB state at scan time; future OS/runtime CVEs will require rebuilds |
| **Trivy Container Scan (ML)** | `ledgerforge-ml` (`sha256:0be2d4313e8a...`, Debian 13.8 + Python 3.13); Trivy `0.77.0`, DB v2 `UpdatedAt: 2026-12-02 19:16:36 UTC` | **0 fixable CRITICAL / HIGH findings** (`--ignore-unfixed --exit-code 1` exits `0`); **0 Python package findings** (after `starlette==1.3.1`, `apt-get upgrade` for `libzstd1`, and removing build-time `pip`/`ensurepip`); **53 unfixed Debian 13.8 OS HIGH findings** remain (`fix=None` upstream across `util-linux`, `openssl`, `libsqlite3-0`, `libacl1`, `libncursesw6`, `libsystemd0`, `perl-base`) | `.github/workflows/azure-deploy.yml` uses `--ignore-unfixed` (`exit-code: 1`, `CRITICAL,HIGH`), so unfixed upstream Debian OS advisories do not block deployment, but remain present until Debian releases patched packages |
| **CI/CD Trivy Action Supply-Chain Pin** | `aquasecurity/trivy-action@ed142fd0673e97e23eac54620cfb913e5ce36c25` (`v0.36.0`, signed commit `2026-04-22`, transitive `aquasecurity/setup-trivy@3fb12ec12f41e471780db15c232d5dd185dcb514` [`v0.2.6`], default Trivy `v0.70.0`) | **Remediated run `47013733582` failure** (`Unable to resolve action aquasecurity/trivy-action@0.28.0`) caused by Aqua Security removing compromised unprefixed tags after March 2026 advisory `GHSA-69fq-xp46-6x23`. LedgerForge never ran `azure-deploy.yml` during the March 2026 exposure window. | Enforced by offline policy check in `deploy/azure/validate-offline.py` requiring a 40-char commit SHA pin |
| **Isolated `pip-audit`** | `pip-audit 2.10.1` against remediated ML container `site-packages` | **`No known vulnerabilities found`** | `torch 2.15.0+cpu` is skipped by `pip-audit` because the PyTorch CPU wheel index is not on PyPI (`torch 2.15.0+cpu` was scanned by Trivy with 0 CRITICAL/HIGH findings) |
| **NuGet & npm Audits** | `dotnet list package --vulnerable --include-transitive` & `npm audit --audit-level=moderate` | **0 NuGet vulnerabilities** across 8 projects; **0 npm vulnerabilities** (after `cross-spawn 7.0.6 -> 7.1.2`) | Advisory-database dependent |
| **Full Git History Secret Scan** | `zricethezav/gitleaks:latest` (redacted, full history) | **0 real secrets** in tracked files or commit history; 2 verified benign false positives (`FailureSimulationLab.tsx` example UUID, `local-portfolio-2026-11-10.json` DLL SHA-256) | Pattern/entropy scanners do not inspect untracked local gitignored files (e.g., local `.env.benchmark`) and cannot prove absence of non-standard secret formats |

---

## 3. Verified GitHub Plan, Environment Protection & GHCR Billing Rules

Verified against official GitHub documentation (`docs.github.com`):

1. **GitHub Packages General Billing vs. GHCR-Specific Billing & Package Visibility:**
   - **GitHub Packages general billing:** Public packages are free for storage and data transfer. Private packages on standard GitHub Packages registries consume your account's monthly plan allowance (`500 MB` storage / `1 GB` transfer on GitHub Free; `2 GB` storage / `10 GB` transfer on GitHub Pro).
   - **GHCR-specific billing (`ghcr.io`):** Per current official GitHub documentation, **Container Registry (`ghcr.io`) image storage and bandwidth are currently free** (including for private container images), and GitHub states users will be notified at least one month in advance of any billing changes. *Future pricing is not guaranteed.*
   - **Public vs. private container visibility (independent of repository visibility):** GitHub Container Registry uses **granular package permissions** independent of repository visibility. Newly pushed container images default to private, and **changing a repository from private to public does NOT automatically change existing GHCR package visibility**.
   - **Pull authentication:** Public container images allow anonymous pulls (no `GHCR_PULL_USERNAME` / `GHCR_PULL_PASSWORD` needed). Private container images require authentication (`GHCR_PULL_USERNAME` and `GHCR_PULL_PASSWORD` must be set for Azure Container Apps to pull private GHCR images).
   - Reference: https://docs.github.com/en/billing/managing-billing-for-products/managing-billing-for-github-packages/about-billing-for-github-packages
2. **GitHub Environment Protection Rules Availability:**
   - **GitHub Free (private repo):** Environments are unavailable (`404` on `azure-production`).
   - **GitHub Pro / GitHub Education (private repo):** Environments and environment secrets are available, **however** deployment protection rules (**Required reviewers** and **Wait timers**) are **only available on public repositories** for GitHub Free, GitHub Pro, and GitHub Team plans (private repositories require **GitHub Enterprise** for Required reviewers / Wait timers).
   - **Public repository (GitHub Free or Pro):** Supports Environments (`azure-production`), environment secrets, Required reviewers, Wait timers, deployment branch restrictions (`main`), and existing Azure OIDC subject `repo:ChanduEsukula/ledgerforge:environment:azure-production` unchanged.

---

## 4. Exact Remaining Manual Azure Deployment Steps

Application development is frozen. All remaining actions below require your manual execution:

1. **Choose Visibility & Unblock `azure-production` Environment:**
   - Recommended for a public 2027–2028 Microsoft/Stripe portfolio: switch `ChanduEsukula/ledgerforge` visibility to **Public** (unlocks free `azure-production` Environment, Required reviewers, Wait timers, and `$0` public GHCR packages).
   - Verify your **Azure for Students** credit balance in Azure Education Hub and confirm **Spending Limit = ON**.
2. **Create `azure-production` Environment & Protection Rules:**
   - GitHub -> Settings -> Environments -> New environment: `azure-production`.
   - Enable **Required reviewers** (add yourself) and **Deployment branches and tags -> Selected branches -> `main`**.
3. **Configure `azure-production` Environment Secrets (Never in Git, Chat, or Terminal History):**
   - `AZURE_CLIENT_ID` (client ID of `ledgerforge-github-deploy`)
   - `AZURE_TENANT_ID` (Azure tenant ID)
   - `AZURE_SUBSCRIPTION_ID` (Azure for Students subscription ID)
   - `POSTGRES_MIGRATION_CONNECTION` (Neon `production` direct `neondb_owner` URI, `SslMode=VerifyFull`)
   - `POSTGRES_RUNTIME_CONNECTION` (Neon `production` pooled `-pooler` `ledgerforge_runtime` URI, `SslMode=VerifyFull`)
   - `JWT_SIGNING_KEY` (`openssl rand -base64 48`)
   - `ML_API_KEY` (`openssl rand -hex 32`)
   - Leave `RABBITMQ_*`, `OTEL_EXPORTER_OTLP_ENDPOINT`, and (for public GHCR packages) `GHCR_PULL_*` unset.
4. **Run Isolated Read-Only OIDC Verification First:**
   - GitHub -> Actions -> **Azure OIDC Read-Only Verification** (`.github/workflows/azure-oidc-verify.yml`) -> **Run workflow** on `main` (`resource_group=rg-ledgerforge-prod`).
   - Approve the `azure-production` gate and verify OIDC login, `az account show`, `az group show`, and provider registration checks pass with **zero** builds, publishes, migrations, or deployments.
5. **Execute First Live Deployment (`workflow_dispatch`):**
   - GitHub -> Actions -> **Azure Deploy (OIDC + Manual Gate)** (`.github/workflows/azure-deploy.yml`) -> **Run workflow** on `main` with defaults:
     - `azure_location=northcentralus`
     - `resource_group=rg-ledgerforge-prod`
     - `deploy_ml_service=true`
     - `deploy_worker=false`
     - `deploy_static_web_app=false`
   - After `build-scan-publish` pushes `ledgerforge-api` and `ledgerforge-ml` to GHCR, verify each package's visibility in GitHub Packages (set to **Public** if you want anonymous pulls without `GHCR_PULL_*` secrets, or configure `GHCR_PULL_USERNAME`/`GHCR_PULL_PASSWORD` for private pulls), then approve the `azure-production` gate.
6. **Live Application Smoke Testing & Scale-to-Zero Confirmation:**
   - Verify `$API_URL/health/live` (`200`), `$API_URL/health/ready` (`200`), `$API_URL/swagger/index.html` (`404`), `$API_URL/api/v1/ml/evaluation-artifacts` (`200`), demo session launch, transfer + risk assessment, **Live ML Service Artifacts** badge in Model Performance, and idle scale-to-zero (`0` replicas on ACA + Neon 5-minute auto-suspend).
   - Only after live verification passes, tag `v1.0.0`.
