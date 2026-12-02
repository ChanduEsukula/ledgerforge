# LedgerForge — Azure Cost Estimate & FinOps Controls

> **Historical Estimate (Superseded):** This estimate reflects the earlier `eastus2` / `rg-ledgerforge-demo` / PostgreSQL 16 (`minReplicas: 1` worker) baseline. For the current `northcentralus` / `rg-ledgerforge-prod` / Neon PostgreSQL 18.7 (`1 GB` free storage, `deployWorker=false` default) cost model, see [`docs/AZURE_DEPLOYMENT_GUIDE.md`](./AZURE_DEPLOYMENT_GUIDE.md) and [`docs/AZURE_DEPLOYMENT_CHECKPOINT.md`](./AZURE_DEPLOYMENT_CHECKPOINT.md).

**Region Evaluated:** `eastus2` (East US 2)  
**Currency:** USD (Estimated from published Microsoft Azure retail pay-as-you-go rates; actual billing depends on subscription type, region, and free-grant eligibility)  
**Current Cloud Spend:** **$0.00** (No paid resources provisioned without explicit approval)

---

## 1. Monthly Cost Comparison Across Deployment Profiles

Do not assume cloud resources are free. Many Azure resources charge fixed hourly or monthly rates even when zero HTTP requests arrive. Below is an honest cost breakdown comparing three deployment profiles:

### Profile A: Recommended Student Portfolio Hybrid (`databaseMode = 'external-neon'` + GHCR)

Uses Azure Container Apps (Consumption profile) for compute, GitHub Container Registry (`ghcr.io`), external serverless PostgreSQL 16 (Neon Free tier over TLS), and external free-tier AMQPS RabbitMQ (CloudAMQP Lemur) or internal ACA broker.

| Resource | SKU / Tier | Sizing & Scaling | Monthly Free Grant Included? | Est. Cost (On-Demand / Stopped Idle) | Est. Cost (24/7 Continuous) |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **`ledgerforge-api`** | ACA Consumption | 0.5 vCPU, 1 GiB RAM, **`minReplicas: 0`**, `maxReplicas: 2` | Yes (180k vCPU-s, 360k GiB-s, 2M reqs/mo per subscription) | **$0.00** (scales to 0 when idle) | **$0.00 – $1.00** (under portfolio traffic) |
| **`ledgerforge-ml`** *(Optional)* | ACA Consumption | 0.5 vCPU, 1 GiB RAM, **`minReplicas: 0`**, `maxReplicas: 1` | Shares ACA monthly free grant | **$0.00** (scales to 0 when idle) | **$0.00 – $1.00** (under portfolio traffic) |
| **`ledgerforge-worker`** | ACA Consumption | 0.25 vCPU, 0.5 GiB RAM, **`minReplicas: 1`**, `maxReplicas: 1` | Uses ~657k vCPU-s/mo if left running 24/7 (~477k above free grant) | **$0.00** (when revision is deactivated between demos) | **~$4.50 – $6.50 / mo** (idle active replica cost after free grant) |
| **`ledgerforge-migrate`** | ACA Manual Job | 0.5 vCPU, 1 GiB RAM (~15s per deploy) | Covered by ACA free grant | **$0.00** | **$0.00** |
| **Azure Static Web Apps** *(Optional)* | `Free` SKU | Global CDN static hosting | Always Free tier | **$0.00** | **$0.00** |
| **Log Analytics Workspace** | `PerGB2018` | 30-day retention, `dailyQuotaGb: 0.1` (max 3 GB/mo) | First **5 GB/month** free per billing account | **$0.00** | **$0.00** (hard-capped at 3 GB/mo < 5 GB free grant) |
| **Container Registry** | GitHub Container Registry (`ghcr.io`) | Public or GH PAT pull | Free for public repos | **$0.00** | **$0.00** (saves $5/mo vs. ACR Basic) |
| **PostgreSQL 16** | Neon Free Serverless | 0.5 GiB storage, scale-to-zero compute, TLS `VerifyFull` | Free tier | **$0.00** | **$0.00** |
| **Total (Profile A)** | | | | **$0.00 / month** | **~$4.50 – $8.50 / month** |

---

### Profile B: Full Azure-Native Private VNet (`databaseMode = 'azure-postgres'` + GHCR)

Adds an isolated Azure Virtual Network (`10.42.0.0/16`), Private DNS Zone, and Azure Database for PostgreSQL Flexible Server (`Standard_B1ms`).

| Resource | SKU / Tier | Billing Behavior When Idle | Est. Cost (Compute Stopped Between Demos) | Est. Cost (24/7 Continuous) |
| :--- | :--- | :--- | :--- | :--- |
| **All Profile A Compute & Logs** | ACA Consumption + Log Analytics | `$0` when revisions deactivated | **$0.00 – $1.00** | **~$4.50 – $8.50** |
| **PostgreSQL Flexible Server Compute** | Burstable `Standard_B1ms` (1 vCPU, 2 GiB RAM) | Billed per hour while `Ready` (~$0.017/hr). **$0 compute while `Stopped`**, *except* Azure auto-restarts stopped servers after 7 days! | **~$0.85** (~50 hrs/mo active demo time) | **~$12.41 / mo** *(Note: may be covered for 12 months if subscription qualifies for Azure Free Account / Student B1ms grant—verify in Cost Management)* |
| **PostgreSQL Managed Storage** | 32 GiB Premium SSD (`autoGrow: Disabled`, 7-day backup) | **Billed 24/7 even when PostgreSQL server is `Stopped`!** ($0.115/GiB/mo) | **~$3.68 / mo** | **~$3.68 / mo** |
| **Azure Virtual Network** | `10.42.0.0/16` (`/23` ACA + `/27` PG) | Free (no NAT Gateway or VNet Peering provisioned) | **$0.00** | **$0.00** |
| **Azure Private DNS Zone** | `ledgerforge.postgres.database.azure.com` | Billed per zone + queries (~$0.50/zone/mo) even when DB is stopped | **~$0.50 / mo** | **~$0.50 / mo** |
| **Total (Profile B)** | | | **~$5.00 – $6.00 / month** | **~$21.00 – $25.00 / month** |

---

### Profile C: Expensive Enterprise Anti-Pattern (Explicitly Rejected)

For interview discussions, here is what an over-engineered enterprise setup would cost—and why we deliberately rejected it for a portfolio project:

| Rejected Component | Why It Was Rejected | Monthly Cost Avoided |
| :--- | :--- | :--- |
| **Azure Container Registry (`Basic` or `Standard`)** | Bills ~$5/mo (`Basic`) or ~$20/mo (`Standard`) continuously; GHCR provides identical OCI digest-pinned hosting for $0. | **-$5.00 to -$20.00 / mo** |
| **Azure Service Bus (`Standard` tier)** | Required for pub/sub topics (~$10/mo base charge); breaks local Testcontainers RabbitMQ parity. | **-$10.00 / mo** |
| **Azure Key Vault** | Per-secret and per-operation charges + RBAC complexity; ACA native `@secure()` encrypted secrets (`secretRef`) provide zero-cost secret injection at the container boundary. | **-$0.50 to -$3.00 / mo** |
| **Azure NAT Gateway / Bastion / Firewall** | NAT Gateway bills ~$32/mo + data processing just to provide a static outbound IP. ACA Consumption VNet integration provides default outbound connectivity at $0. | **-$32.00+ / mo** |
| **Azure Cache for Redis (`Basic C0`)** | Bills ~$16/mo 24/7 and cannot be stopped. Inspection of `src/` proved Redis is unused because PostgreSQL provides ACID idempotency and locking. | **-$16.00 / mo** |

---

## 2. Critical Idle-Billing Traps & How LedgerForge Mitigates Them

### Trap 1: Background Worker `minReplicas: 1` Consumes Free Grant Over 30 Days
- **Why it happens:** `ledgerforge-api` and `ledgerforge-ml` are HTTP-driven and scale to `0` replicas after 5 minutes of inactivity (`$0.00` cost). However, `ledgerforge-worker` polls PostgreSQL every 5 seconds and has no HTTP ingress, so its Bicep definition sets `minReplicas: 1`.
- **The Math:** 1 replica × `0.25 vCPU` × `2,592,000 seconds/month` = `648,000 vCPU-seconds/month`. After subtracting Azure Container Apps' `180,000 vCPU-seconds` monthly free grant, the remaining `468,000 vCPU-seconds` cost roughly **$4.50–$6.00/month**.
- **Mitigation:** Run `bash deploy/azure/deploy-azure-demo.sh --stop` between interview windows. This deactivates all active Container App revisions (`api`, `worker`, `ml`), dropping compute usage to **0 vCPU-seconds**.

### Trap 2: Stopped Azure PostgreSQL Flexible Server Auto-Restarts After 7 Days
- **Why it happens:** Microsoft Azure automatically restarts a stopped PostgreSQL Flexible Server after **7 days** ([official documentation](https://learn.microsoft.com/en-us/azure/postgresql/flexible-server/how-to-stop-start-server)). Furthermore, the 32 GiB storage disk (`~$3.68/mo`) and Private DNS zone (`~$0.50/mo`) continue billing while the server is stopped.
- **Mitigation:**
  1. Default to **`databaseMode = 'external-neon'`** ($0/mo serverless PostgreSQL with automatic scale-to-zero and no 7-day restart trap) for long-term portfolio hosting.
  2. If using `databaseMode = 'azure-postgres'` for an Azure-native demonstration, run `bash deploy/azure/deploy-azure-demo.sh --teardown` (`az group delete --name rg-ledgerforge-demo --yes`) immediately after the interview cycle ends.

### Trap 3: Unbounded Log Ingestion
- **Why it happens:** Verbose console tracing or debug loops can ingest gigabytes of logs into Log Analytics ($2.30+/GB after the first 5 GB/month).
- **Mitigation:**
  1. `infra/azure/platform.bicep` enforces `workspaceCapping: { dailyQuotaGb: json('0.1') }`, hard-capping ingestion at **100 MB/day (~3 GB/month)**—safely inside the 5 GB/month free tier.
  2. `Banking.Api` and `Banking.Worker` support `Observability__EnableConsoleExporter=false` to disable raw OpenTelemetry console span dumps while retaining structured JSON request/error logs.
  3. Azure Budget Alerts do **not** automatically shut down resources; always configure a $5.00 and $10.00 email alert in Azure Cost Management before deploying.
