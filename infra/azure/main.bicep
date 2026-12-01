// DESIGN ONLY: Azure resources cost money. Do not provision without explicit approval.
targetScope = 'resourceGroup'

@description('Primary Azure region for Container Apps, Log Analytics, and optional future PostgreSQL.')
param location string = 'northcentralus'

@minLength(3)
@maxLength(18)
@description('Resource naming prefix (3–18 lowercase alphanumeric characters).')
param namePrefix string = 'ledgerforge'

@description('Deployment phase: migration provisions platform + one-shot migration job only; application deploys runtime workloads after external migration verification.')
@allowed([
  'migration'
  'application'
])
param phase string = 'migration'

@description('Immutable linux/amd64 API container image (digest-pinned recommended for production rollouts).')
param apiImage string

@description('Deploy optional background worker + RabbitMQ consumer (disabled by default to preserve $0 Neon and ACA free tiers; enable for live async-messaging demos).')
param deployWorker bool = false

@description('Immutable linux/amd64 background worker container image; required only when deployWorker is true.')
param workerImage string = ''

@description('Database hosting mode: external-neon (initial supported path: external PostgreSQL over TLS) or azure-postgres (future private VNet Flexible Server option; requires separate VNet role-bootstrap).')
@allowed([
  'external-neon'
  'azure-postgres'
])
param databaseMode string = 'external-neon'

@description('Optional immutable linux/amd64 Python FastAPI ML inference image (internal-only Container App). Leave empty to omit ML container.')
param mlImage string = ''

@secure()
@description('Shared internal API key for API-to-ML authentication; required when mlImage is set.')
param mlApiKey string = ''

@description('Deploy Azure Static Web Apps (Free tier, $0/mo). Defaults to false because Banking.Api serves the React SPA single-origin from wwwroot.')
param deployStaticWebApp bool = false

@description('Supported Azure Static Web Apps region (eastus2, centralus, westus2, westeurope, eastasia).')
@allowed([
  'eastus2'
  'centralus'
  'westus2'
  'westeurope'
  'eastasia'
])
param staticWebAppLocation string = 'centralus'

@secure()
@description('Required only when databaseMode is azure-postgres.')
param postgresAdminPassword string = ''

@secure()
@description('Dedicated migration role connection string; SslMode=VerifyFull; bootstrap role separately.')
param migrationConnection string

@secure()
@description('Least-privilege runtime DML role connection string; no DDL; SslMode=VerifyFull.')
param runtimeConnection string

@secure()
@description('Base64-encoded HMAC-SHA256 JWT signing key (>= 32 bytes).')
param jwtSigningKey string

@description('External managed RabbitMQ hostname (AMQPS port 5671); required only when deployWorker is true.')
param rabbitHost string = ''

@description('RabbitMQ virtual host; required only when deployWorker is true.')
param rabbitVhost string = ''

@secure()
@description('RabbitMQ username; required only when deployWorker is true.')
param rabbitUsername string = ''

@secure()
@description('RabbitMQ password; required only when deployWorker is true.')
param rabbitPassword string = ''

@description('Optional private container registry hostname (e.g., ghcr.io); leave empty for public images.')
param registryServer string = ''

@secure()
@description('Optional private container registry username.')
param registryUsername string = ''

@secure()
@description('Optional private container registry password or PAT.')
param registryPassword string = ''

@description('Optional OpenTelemetry OTLP collector endpoint (e.g., Azure Container Apps OpenTelemetry agent or OTLP collector URL).')
param otlpEndpoint string = ''

var tags = {
  owner: 'Chandu Esukula'
  project: 'LedgerForge'
  purpose: 'portfolio-financial-infrastructure'
  data: 'synthetic-only'
}

module platform 'platform.bicep' = {
  name: '${namePrefix}-platform'
  params: {
    location: location
    prefix: namePrefix
    tags: tags
    databaseMode: databaseMode
    postgresAdminPassword: postgresAdminPassword
  }
}

module migration 'migration.bicep' = {
  name: '${namePrefix}-migration'
  params: {
    location: location
    prefix: namePrefix
    tags: tags
    environmentId: platform.outputs.environmentId
    apiImage: apiImage
    migrationConnection: migrationConnection
    jwtSigningKey: jwtSigningKey
    registryServer: registryServer
    registryUsername: registryUsername
    registryPassword: registryPassword
  }
}

// Bicep cannot observe job terminal success. An external exact-execution gate is mandatory.
// Setting phase=application is NOT proof of a successful migration.
module applications 'applications.bicep' = if (phase == 'application') {
  name: '${namePrefix}-applications'
  params: {
    location: location
    prefix: namePrefix
    tags: tags
    environmentId: platform.outputs.environmentId
    apiImage: apiImage
    deployWorker: deployWorker
    workerImage: workerImage
    mlImage: mlImage
    mlApiKey: mlApiKey
    deployStaticWebApp: deployStaticWebApp
    staticWebAppLocation: staticWebAppLocation
    runtimeConnection: runtimeConnection
    jwtSigningKey: jwtSigningKey
    rabbitHost: rabbitHost
    rabbitVhost: rabbitVhost
    rabbitUsername: rabbitUsername
    rabbitPassword: rabbitPassword
    registryServer: registryServer
    registryUsername: registryUsername
    registryPassword: registryPassword
    otlpEndpoint: otlpEndpoint
  }
}

// No credentials, connection strings, account identifiers or resource keys in outputs.
output migrationJobName string = migration.outputs.jobName
output databaseHost string = platform.outputs.databaseHost
