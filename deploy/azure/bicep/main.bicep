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
@secure()
param postgresAdminPassword string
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
@description('Optional existing private registry hostname; empty requires public images.')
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
