# Moved to Canonical Location: `infra/azure/`

All LedgerForge Azure Bicep templates have been consolidated into [`infra/azure/`](../../../infra/azure/) to maintain a single canonical Infrastructure-as-Code source without drift:

- [`infra/azure/main.bicep`](../../../infra/azure/main.bicep)
- [`infra/azure/platform.bicep`](../../../infra/azure/platform.bicep)
- [`infra/azure/migration.bicep`](../../../infra/azure/migration.bicep)
- [`infra/azure/applications.bicep`](../../../infra/azure/applications.bicep)
- [`infra/azure/main.bicepparam.example`](../../../infra/azure/main.bicepparam.example)

Validation and deployment helper scripts remain in [`deploy/azure/`](../):
- [`deploy/azure/validate-offline.py`](../validate-offline.py)
- [`deploy/azure/migration-gate.sh`](../migration-gate.sh)
- [`deploy/azure/deploy-azure-demo.sh`](../deploy-azure-demo.sh)
