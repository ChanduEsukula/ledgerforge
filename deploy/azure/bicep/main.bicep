// DESIGN ONLY: Azure resources cost money. Zero-spend policy forbids deployment.
targetScope = 'resourceGroup'
@description('Candidate only; regional availability and subscription quota are unverified.')
param location string = 'eastus2'
@minLength(3)
@maxLength(18)
param namePrefix string = 'ledgerforge'
@description('Migration creates no active application writers. Application is a later, externally gated phase.')
@allowed([
  'migration'
  'application'
])
param phase string = 'migration'
@description('Immutable linux/amd64 API image, also used by migration. No image has been published.')
param apiImage string
param workerImage string
@description('Database hosting mode: external-neon ($0 Neon Free PostgreSQL over TLS) or optional azure-postgres (private VNet Flexible Server).')
@allowed([
  'external-neon'
  'azure-postgres'
])
param databaseMode string = 'external-neon'
@description('Optional immutable linux/amd64 Python ML inference image (internal-only Container App).')
param mlImage string = ''
@secure()
@description('Shared internal API key for API-to-ML authentication; required when mlImage is set.')
param mlApiKey string = ''
@description('Deploy Azure Static Web Apps (Free tier). Defaults to false because Banking.Api serves the React SPA single-origin from wwwroot.')
param deployStaticWebApp bool = false
@description('Supported Azure Static Web Apps region (eastus2, centralus, westus2, westeurope, eastasia).')
@allowed([
  'eastus2'
  'centralus'
  'westus2'
  'westeurope'
  'eastasia'
])
param staticWebAppLocation string = 'eastus2'
@secure()
@description('Required only when databaseMode is azure-postgres.')
param postgresAdminPassword string = ''
@secure()
@description('Dedicated migration role connection; SslMode=VerifyFull; bootstrap role separately.')
param migrationConnection string
@secure()
@description('Runtime DML role connection; no DDL; SslMode=VerifyFull.')
param runtimeConnection string
@secure()
param jwtSigningKey string
@description('External managed RabbitMQ endpoint; account provisioning is outside this design.')
param rabbitHost string
param rabbitVhost string
@secure()
param rabbitUsername string
@secure()
param rabbitPassword string
@description('Optional existing private registry hostname (e.g., ghcr.io); empty requires public images.')
param registryServer string = ''
@secure()
param registryUsername string = ''
@secure()
param registryPassword string = ''
var tags = {
  owner: 'Chandu Esukula'
  purpose: 'portfolio-design-only'
  data: 'fictional'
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
  }
}
// No credentials, connection strings, account identifiers or resource keys in outputs.
output migrationJobName string = migration.outputs.jobName
output databaseHost string = platform.outputs.databaseHost
