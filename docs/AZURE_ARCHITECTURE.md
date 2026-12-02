# LedgerForge — Azure Cloud Deployment Architecture

> **Historical Design Reference (Partially Superseded):** This document captures the initial `eastus2` / PostgreSQL 16 design baseline. For the current verified student deployment configuration (`northcentralus` application region in `rg-ledgerforge-prod`, Neon PostgreSQL 18.7, User-Assigned Managed Identity `ledgerforge-github-deploy`, and `deployWorker=false` default), see [`docs/SYSTEM_DESIGN.md`](./SYSTEM_DESIGN.md), [`docs/AZURE_DEPLOYMENT_GUIDE.md`](./AZURE_DEPLOYMENT_GUIDE.md), and [`docs/AZURE_DEPLOYMENT_CHECKPOINT.md`](./AZURE_DEPLOYMENT_CHECKPOINT.md).

**Status:** Infrastructure-as-Code Validated (`az bicep build` + Offline Policy Checks) · Zero Unapproved Cloud Spend  
**Canonical IaC Location:** [`infra/azure/`](../infra/azure/) (single canonical Bicep source)  
**Target Platform:** Azure Container Apps (Consumption Profile), External PostgreSQL 16 over TLS (initial deployment path; private Azure Database for PostgreSQL Flexible Server retained as a future option), optional Azure Static Web Apps, Log Analytics, and OpenTelemetry OTLP export.

---

## 1. Architectural Principles

LedgerForge's Azure topology is designed around four engineering constraints appropriate for a graduate-student financial systems portfolio project:

1. **Preserve Financial & Distributed Systems Invariants:** Cloud hosting never weakens double-entry accounting, deterministic row-level account locking, PostgreSQL advisory-locked idempotency, transactional outbox lease fencing, or durable inbox consumer deduplication.
2. **Low Cost & Scale-to-Zero Elasticity:** Avoid expensive always-on enterprise tiers (such as AKS, Application Gateway/WAF, Azure Service Bus Premium, or General Purpose PostgreSQL). Use **Azure Container Apps (Consumption Workload Profile)** and **GitHub Container Registry (GHCR, $0/mo)** so idle compute scales to zero or can be cleanly deactivated between interview demonstrations.
3. **Fail-Closed Schema Migration Gate:** Runtime containers (`Database__ApplyMigrationsOnStartup=false`) never execute schema DDL on startup in production. Instead, an isolated manual **Azure Container Apps Job (`ledgerforge-migrate`)** executes `dotnet Banking.Api.dll --migrate-only` using a dedicated migration credential before application revisions roll out.
4. **Optional Decoupled ML Inference:** The core C# / .NET 10 API evaluates simulated card transactions in-process (`CardSimJsonModelEvaluator`, fail-open) with zero external network dependency. When `mlImage` is supplied, the Python FastAPI service (`ledgerforge-ml`) runs as an internal-only Container App (`ingress.external: false`, scale `0..1`) reachable exclusively by `Banking.Api` over the Container Apps internal environment envoy proxy.

---

## 2. Cloud Topology Diagram

```mermaid
flowchart TD
    subgraph Internet ["Public Internet"]
        Browser["Browser / API Client"]
        SWA["Optional: Azure Static Web Apps\n(Free Tier, Global CDN)"]
    end

    subgraph Azure_RG ["Azure Resource Group (eastus2)"]
        subgraph VNet ["Virtual Network 10.42.0.0/16 (when databaseMode = azure-postgres)"]
            subgraph ACA_Subnet ["Delegated Subnet: container-apps (10.42.0.0/23)"]
                API["Container App: ledgerforge-api\n(.NET 10 API + wwwroot SPA, Port 8080)\n0.5 vCPU, 1 GiB RAM, Scale 0..2\nExternal HTTPS Ingress Only"]
                WORKER["Container App: ledgerforge-worker\n(Outbox Publisher + Durable Inbox Consumer)\n0.25 vCPU, 0.5 GiB RAM, Scale 1..1\nNo Ingress"]
                ML["Optional Container App: ledgerforge-ml\n(Python 3.13 FastAPI + PyTorch/SHAP, Port 8001)\n0.5 vCPU, 1 GiB RAM, Scale 0..1\nInternal Ingress Only (X-API-Key)"]
                MIGRATE["Container Apps Job: ledgerforge-migrate\n(Manual Trigger: --migrate-only)\n0.5 vCPU, 1 GiB RAM, Timeout 300s"]
            end

            subgraph PG_Subnet ["Delegated Subnet: postgres (10.42.2.0/27)"]
                PG["Azure Database for PostgreSQL Flexible Server\n(PG 16, Standard_B1ms, 32 GiB Storage)\npublicNetworkAccess: Disabled"]
                DNS["Private DNS Zone\n(ledgerforge.postgres.database.azure.com)"]
            end
        end

        LA["Log Analytics Workspace\n(PerGB2018, 30-Day Retention, 0.1 GB/day Quota Cap)"]
    end

    subgraph External_Deps ["External Managed Services / Registries"]
        GHCR["GitHub Container Registry (ghcr.io)\nDigest-Pinned linux/amd64 Images ($0/mo)"]
        RMQ["Managed RabbitMQ Broker\n(AMQPS TLS Port 5671)"]
        NEON["Alternative DB Mode: External Neon Free PostgreSQL\n(Serverless Scale-to-Zero, TLS VerifyFull, $0/mo)"]
    end

    Browser -->|"HTTPS (TLS 1.2/1.3)"| API
    Browser -.->|"Optional Split-Origin HTTPS"| SWA
    SWA -.->|"CORS Allow-Listed API Calls"| API
    API -->|"Internal HTTPS + X-API-Key"| ML
    API -->|"Npgsql TLS (Runtime DML Role)"| PG
    WORKER -->|"Dapper SKIP LOCKED + Npgsql TLS"| PG
    MIGRATE -->|"EF Core Migrations (DDL Role)"| PG
    API -.->|"When databaseMode = external-neon"| NEON
    WORKER -.->|"When databaseMode = external-neon"| NEON
    WORKER -->|"MassTransit AMQPS (Port 5671)"| RMQ
    GHCR -->|"Pull Immutable @sha256 Images"| ACA_Subnet
    ACA_Subnet -->|"Structured JSON Logs & OTel Traces/Metrics"| LA
```

---

## 3. Component Mapping & Resource Sizing

| Component | Azure Resource Type | Bicep Module | Sizing & Scale | Ingress & Network Posture |
| :--- | :--- | :--- | :--- | :--- |
| **Core REST API & Single-Origin SPA** | `Microsoft.App/containerApps@2025-01-01` (`ledgerforge-api`) | [`infra/azure/applications.bicep`](../infra/azure/applications.bicep) | `0.5 vCPU`, `1.0 GiB` RAM, `minReplicas: 0`, `maxReplicas: 2` | `external: true`, `allowInsecure: false` (HTTPS-only on 443 -> targetPort 8080). Startup/Liveness on `/health/live`, Readiness on `/health/ready`. |
| **Outbox Publisher & Audit Worker** | `Microsoft.App/containerApps@2025-01-01` (`ledgerforge-worker`) | [`infra/azure/applications.bicep`](../infra/azure/applications.bicep) | `0.25 vCPU`, `0.5 GiB` RAM, `minReplicas: 1`, `maxReplicas: 1` | **No ingress** (outbound connections only to PostgreSQL 5432 and RabbitMQ 5671). |
| **Python ML Service *(Optional)*** | `Microsoft.App/containerApps@2025-01-01` (`ledgerforge-ml`) | [`infra/azure/applications.bicep`](../infra/azure/applications.bicep) | `0.5 vCPU`, `1.0 GiB` RAM, `minReplicas: 0`, `maxReplicas: 1` | `external: false` (internal environment ingress only on port 8001). Protected by `LEDGERFORGE_ML_API_KEY` (`secretRef: ml-api-key`). |
| **Schema Migration Job** | `Microsoft.App/jobs@2025-01-01` (`ledgerforge-migrate`) | [`infra/azure/migration.bicep`](../infra/azure/migration.bicep) | `0.5 vCPU`, `1.0 GiB` RAM, `triggerType: Manual`, `replicaTimeout: 300` | **No ingress**. Runs `dotnet Banking.Api.dll --migrate-only` once per deployment when triggered by CI/CD. |
| **Frontend Static Hosting *(Optional)*** | `Microsoft.Web/staticSites@2024-04-01` (`ledgerforge-web`) | [`infra/azure/applications.bicep`](../infra/azure/applications.bicep) | `Free` SKU (`$0/mo`) | Optional global CDN hosting when `deployStaticWebApp = true`. Default `false` serves React SPA single-origin from `ledgerforge-api` `/wwwroot`. |
| **Relational Ledger Store** | `Microsoft.DBforPostgreSQL/flexibleServers@2024-08-01` | [`infra/azure/platform.bicep`](../infra/azure/platform.bicep) | `Standard_B1ms` (Burstable 1 vCPU, 2 GiB RAM), 32 GiB storage, 7-day backup, `autoGrow: Disabled` | Provisioned when `databaseMode == 'azure-postgres'`. `publicNetworkAccess: 'Disabled'`, delegated `/27` VNet subnet + Private DNS zone. When `databaseMode == 'external-neon'`, connects over TLS to external serverless PostgreSQL. |
| **Observability Sink** | `Microsoft.OperationalInsights/workspaces@2023-09-01` (`ledgerforge-logs`) | [`infra/azure/platform.bicep`](../infra/azure/platform.bicep) | `PerGB2018`, 30-day retention, `dailyQuotaGb: 0.1` | Collects Container Apps stdout/stderr JSON logs (`Serilog` + `JsonConsole`) and OpenTelemetry traces/metrics. |

---

## 4. Architectural Trade-Off Decisions

### 4.1 Why Azure Container Apps (ACA) Instead of AKS or App Service?
- **Vs. Azure Kubernetes Service (AKS):** AKS control-plane and minimum system node pools (`Standard_D2s_v5`) cost $70–$150+/month before running a single pod and require managing cluster upgrades, CNI plugins, and ingress controllers. ACA provides serverless Kubernetes-backed containers (Envoy ingress, KEDA scale-to-zero, native revision management, and Container Apps Jobs for migrations) with a generous monthly free grant (`180,000 vCPU-seconds` and `360,000 GiB-seconds` free per month).
- **Vs. Azure App Service:** App Service plans bill per-hour for the underlying VM tier regardless of request volume and do not natively model multi-container internal microservices (`api` + `worker` + internal `ml` + one-shot `migrate` job) as cleanly as an ACA Managed Environment.

### 4.2 Why GitHub Container Registry (GHCR) Instead of Azure Container Registry (ACR)?
- **Cost & Simplicity:** Azure Container Registry `Basic` costs a fixed **~$5.00/month** ($0.167/day) even when zero containers are running. By contrast, **GitHub Container Registry (`ghcr.io`)** is **$0.00/month** for public portfolio repositories and integrates natively with GitHub Actions `GITHUB_TOKEN` and Container Apps registry pull secrets (`registryServer`, `registryUsername`, `passwordSecretRef`).
- Our Bicep modules parameterize `registryServer`, `registryUsername`, and `@secure() param registryPassword`, supporting either GHCR ($0) or ACR without template changes.

### 4.3 Messaging Architecture: Retaining RabbitMQ vs. Azure Service Bus
We evaluated three options for asynchronous event delivery in Azure:

1. **Retain RabbitMQ (MassTransit over AMQPS 5671 or Internal Container App TCP 5672) — *Selected***
2. **Migrate to Azure Service Bus (`Standard` tier required for MassTransit pub/sub topics)**
3. **Remove Broker & Poll PostgreSQL Directly**

**Why we retained RabbitMQ:**
- MassTransit relies on publish/subscribe exchanges (or topics) to route `TransferCompletedIntegrationEvent` and `MoneyDepositedIntegrationEvent`. In Azure Service Bus, topics require the **Standard tier (~$10.00/month base cost)**; the cheap Basic tier only supports raw queues without topics.
- More importantly, LedgerForge's distributed-systems thesis is that **PostgreSQL (`outbox_messages` with `FOR UPDATE SKIP LOCKED` lease fencing + `inbox_messages` composite-PK deduplication) is the durability boundary**, while the message broker is an at-least-once transport pipe. Retaining RabbitMQ preserves 100% code and transport parity between the 258 local Testcontainers integration tests and the cloud deployment without adding a $10/month cloud vendor tax.

### 4.4 Dual Database Hosting Modes (`external-neon` vs. `azure-postgres`)
To ensure a graduate student can keep a live cloud demo online for 12+ months without exhausting a $100 student credit, [`infra/azure/platform.bicep`](../infra/azure/platform.bicep) supports two explicit `databaseMode` configurations:

- **`databaseMode = 'external-neon'` (Default Ultra-Low-Cost Hybrid):** Connects over TLS (`SslMode=VerifyFull` / `Require`, normalized by [`PostgresConnectionResilience.cs`](../src/Banking.Infrastructure/Persistence/PostgresConnectionResilience.cs)) to an external serverless PostgreSQL 16 instance (Neon Free tier in `us-east-1`), eliminating the ~$16/month Azure PostgreSQL + VNet charge while preserving every PostgreSQL trigger, advisory lock, and `FOR UPDATE SKIP LOCKED` query.
- **`databaseMode = 'azure-postgres'` (Full Azure Private VNet Topology):** Provisions a dedicated VNet (`10.42.0.0/16`), delegated `/23` Container Apps subnet, delegated `/27` PostgreSQL subnet, Private DNS zone, and Azure Database for PostgreSQL Flexible Server (`Standard_B1ms`) with `publicNetworkAccess: 'Disabled'`.
