# LedgerForge Azure Infrastructure as Code (Bicep)

This directory (`infra/azure/`) contains the canonical Azure Bicep infrastructure templates for deploying LedgerForge to **Azure Container Apps**, **Azure Database for PostgreSQL Flexible Server** (or external serverless PostgreSQL over TLS), **Azure Static Web Apps**, and **Azure Monitor / Log Analytics**.

> **Zero-Spend Safeguard:** These files are declarative Infrastructure-as-Code templates. Do not deploy paid cloud resources without explicit approval and active budget alerts.

## Module Structure

- [`main.bicep`](main.bicep): Resource-group entry point orchestrating the two-phase deployment (`phase = 'migration'` vs. `phase = 'application'`) and enforcing `@secure()` annotations on all credentials.
- [`platform.bicep`](platform.bicep): Provisions the Azure Container Apps Consumption Environment, Log Analytics Workspace (`PerGB2018`, 30-day retention, `0.1 GB/day` cap), and—when `databaseMode == 'azure-postgres'`—the Virtual Network (`10.42.0.0/16`), delegated subnets (`/23` ACA, `/27` PostgreSQL), Private DNS zone (`postgres.database.azure.com`), and PostgreSQL 16 Flexible Server (`Standard_B1ms`, 32 GiB storage, `publicNetworkAccess: 'Disabled'`).
- [`migration.bicep`](migration.bicep): Provisions the manual, one-shot Azure Container Apps Job (`${namePrefix}-migrate`) running `dotnet Banking.Api.dll --migrate-only` with a dedicated migration connection string.
- [`applications.bicep`](applications.bicep): Provisions:
  - `${namePrefix}-api`: Public HTTPS-only Container App (`0.5 vCPU`, `1 GiB RAM`, scale `0..2` replicas) serving the ASP.NET Core REST API and single-origin React 19 bundle (`/wwwroot`).
  - `${namePrefix}-worker`: Background Outbox Publisher and Durable Inbox Consumer (`0.25 vCPU`, `0.5 GiB RAM`, scale `1..1`, no public ingress).
  - `${namePrefix}-ml` *(optional, when `mlImage != ''`)*: Internal-only Python FastAPI ML Inference service (`0.5 vCPU`, `1 GiB RAM`, scale `0..1`, `external: false`, port `8001`).
  - `${namePrefix}-web` *(optional, when `deployStaticWebApp == true`)*: Azure Static Web Apps (`Free` SKU, `$0/mo`).
- [`main.bicepparam.example`](main.bicepparam.example): Example Bicep parameter file reading secrets via `readEnvironmentVariable()`.

## Offline Compilation & Policy Verification

Run from the repository root without connecting to Azure:

```bash
az bicep build --file infra/azure/main.bicep --stdout > /dev/null
python3 deploy/azure/validate-offline.py
python3 -m unittest deploy/azure/test-deploy-azure-demo.py -v
```

For full step-by-step deployment, rollback, and teardown instructions, see [`docs/AZURE_DEPLOYMENT_GUIDE.md`](../../docs/AZURE_DEPLOYMENT_GUIDE.md).
