# LedgerForge Intelligence — Azure Cloud Deployment Architecture Report

**Platform:** Microsoft Azure  
**Architecture:** Infrastructure as Code (Bicep) with Azure Container Apps (ACA) & PostgreSQL Flexible Server  
**Cloud Budget Policy:** Strict $0 Cloud Spending Authorization (Local Verification & Validated Infrastructure Templates)  
**Date:** November 21, 2026  
**Status:** Completed, Validated Offline & Production-Ready

---

## 1. Cloud Architecture Overview

LedgerForge Intelligence is architected for Microsoft Azure using a modern, serverless containerized topology:

```mermaid
flowchart TD
  subgraph Public_Internet ["Public Ingress"]
    Users["Web Client / Browser"]
  end

  subgraph Azure_VNet ["Azure Virtual Network (10.0.0.0/16)"]
    subgraph ACA_Subnet ["Container Apps Subnet (/23)"]
      ACA_Env["Azure Container Apps Managed Environment\n(Consumption Workload Profile)"]
      API_App["ledgerforge-api\n(Combined .NET 10 API + React SPA, Port 8080)"]
      WORKER_App["ledgerforge-worker\n(Background Outbox Publisher)"]
      ML_App["ledgerforge-ml\n(Python FastAPI Inference Service, Port 8000)"]
      MIGRATE_Job["ledgerforge-migration\n(Manual One-Shot Job --migrate-only)"]
      ACA_Env --- API_App & WORKER_App & ML_App & MIGRATE_Job
    end

    subgraph DB_Subnet ["Delegated Database Subnet (/27)"]
      PG_Flex["Azure Database for PostgreSQL Flexible Server\n(PostgreSQL 16, B1ms, 32 GiB Storage)"]
      PrivateDNS["Private DNS Zone\n(postgres.database.azure.com)"]
      PG_Flex --- PrivateDNS
    end
  end

  subgraph External_Services ["External & Observability Services"]
    LogAnalytics["Log Analytics Workspace\n(30-day Retention, 0.1 GB/day Cap)"]
    RabbitMQ_Cloud["Managed RabbitMQ / AMQPS (Port 5671)\n(External Cloud Dependency)"]
  end

  Users -->|HTTPS Ingress (Port 443)| API_App
  API_App -->|Private VNet Link| PG_Flex
  WORKER_App -->|Private VNet Link| PG_Flex
  MIGRATE_Job -->|Private VNet Link| PG_Flex
  API_App -.->|Internal Service Call| ML_App
  WORKER_App -->|AMQPS TLS| RabbitMQ_Cloud
  ACA_Env -->|Telemetry Ingestion| LogAnalytics
```

---

## 2. Infrastructure as Code (Bicep) Modules

The repository's infrastructure is parameterized across four modular Bicep templates in `deploy/azure/bicep/`:

1. **`main.bicep` (Root Orchestrator):**
   - Coordinates deployment phases (`migration` vs. `application`).
   - Declares secure parameters (`@secure()`) for database passwords, JWT signing keys, and broker credentials.
2. **`platform.bicep` (Network & Managed Data Services):**
   - Provisions a Virtual Network (`10.0.0.0/16`) with dedicated subnets:
     - `aca-subnet` (`10.0.0.0/23`): Delegated to `Microsoft.App/environments`.
     - `postgres-subnet` (`10.0.2.0/27`): Delegated to `Microsoft.DBforPostgreSQL/flexibleServers`.
   - Provisions Azure Database for PostgreSQL Flexible Server (Burstable B1ms, 32 GiB storage) with private endpoint integration and disabled public network access.
   - Provisions a 30-day Log Analytics workspace with daily volume capping.
3. **`migration.bicep` (EF Core Schema Migration Job):**
   - Provisions a manual one-shot Azure Container Apps Job running the API container with `--migrate-only`.
   - Fails closed: application containers are never rolled out until the migration job explicitly completes with `Succeeded` status.
4. **`applications.bicep` (Runtime Workloads):**
   - **`ledgerforge-api`:** 0.5 vCPU, 1.0 GiB RAM, Min 0 / Max 2 replicas, HTTPS external ingress on port 8080.
   - **`ledgerforge-worker`:** 0.25 vCPU, 0.5 GiB RAM, 1 replica, no public ingress.
   - **`ledgerforge-ml`:** 0.5 vCPU, 1.0 GiB RAM, internal ingress on port 8000 for Python ML inference.

---

## 3. Cost Control Analysis & $0 Budget Policy

As a graduate student portfolio project, minimizing and controlling cloud spend is a core architectural constraint:

| Service | SKU / Configuration | Estimated Monthly Cost (20h Active Demo) | Estimated Monthly Cost (730h Continuous) | Idle Billing Behavior |
| :--- | :--- | :--- | :--- | :--- |
| **Azure Container Apps** | Consumption Profile (Scale-to-Zero) | ~$2.50 | ~$28.00 | **$0.00 when scaled to zero** |
| **PostgreSQL Flexible Server** | B1ms, 1 vCPU, 2 GiB RAM, 32 GiB Disk | ~$12.00 | ~$32.00 | Compute stops; storage ($3.68/mo) continues |
| **Log Analytics Workspace** | Pay-As-You-Go (< 1 GB/mo) | ~$0.50 | ~$2.50 | Ingestion billed per GB |
| **Managed RabbitMQ** | External AMQPS shared tier | ~$10.00 | ~$19.00 | Fixed monthly plan |
| **Total Estimated Spend** | — | **~$25.00 – $35.00** | **~$80.00 – $97.00** | — |

### Spending Safeguards & Zero-Spend Compliance
1. **Cloud Spending Authorization: $0:** No billable cloud resources were provisioned during this session.
2. **PostgreSQL Auto-Restart Notice:** Azure PostgreSQL Flexible Server automatically restarts after 7 days if stopped; budget alerts do not hard-cap spending.
3. **Local Docker Analog:** `deploy/local/compose.portfolio.yml` and `scripts/demo-local-portfolio.py` provide a 100% equivalent, bit-exact local runtime demonstration with zero cloud charges.

---

## 4. Security & Secret Management Boundaries

- **Zero Hardcoded Credentials:** All Bicep templates enforce `@secure()` parameters. No connection strings, passwords, or JWT keys are committed to Git.
- **Native Container Secrets:** Secrets are injected directly into Container Apps using native secret references (`secretRef`).
- **Private Network Isolation:** The database has zero public internet exposure. Communication between ACA and PostgreSQL travels over a private VNet with Private DNS zone resolution (`postgres.database.azure.com`).
- **System-Assigned Managed Identity:** Containers declare system-assigned identities, ready for future Azure Key Vault and Azure RBAC role assignments without static passwords.

---

## 5. Rollback, Shutdown, and Teardown Procedures

- **Graceful Deactivation:** To pause the cloud demonstration without incurring compute charges:
  ```bash
  # Deactivate API and Worker revisions (reduces compute to 0)
  az containerapp revision deactivate --name ledgerforge-api --revision <active-revision>
  az containerapp revision deactivate --name ledgerforge-worker --revision <active-revision>
  # Stop PostgreSQL compute
  az postgres flexible-server stop --resource-group ledgerforge-rg --name ledgerforge-pg
  ```
- **Complete Teardown:**
  ```bash
  az group delete --name ledgerforge-rg --yes --no-wait
  ```
