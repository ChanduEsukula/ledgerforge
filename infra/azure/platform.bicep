// Supports hybrid external-neon (default, $0 Neon Free PostgreSQL over TLS)
// and optional azure-postgres (private VNet + Private DNS + PostgreSQL Flexible Server).
param location string
param prefix string
param tags object
@allowed([
  'external-neon'
  'azure-postgres'
])
param databaseMode string = 'external-neon'
@secure()
param postgresAdminPassword string = ''

var useAzurePostgres = databaseMode == 'azure-postgres'
var databaseName = 'banking_api'
var serverName = '${prefix}-${uniqueString(resourceGroup().id)}'

resource network 'Microsoft.Network/virtualNetworks@2024-05-01' = if (useAzurePostgres) {
  name: '${prefix}-vnet'
  location: location
  tags: tags
  properties: {
    addressSpace: {
      addressPrefixes: [
        '10.42.0.0/16'
      ]
    }
    subnets: [
      {
        name: 'container-apps'
        properties: {
          addressPrefix: '10.42.0.0/23'
          delegations: [
            {
              name: 'aca'
              properties: {
                serviceName: 'Microsoft.App/environments'
              }
            }
          ]
        }
      }
      {
        name: 'postgres'
        properties: {
          addressPrefix: '10.42.2.0/27'
          delegations: [
            {
              name: 'postgres'
              properties: {
                serviceName: 'Microsoft.DBforPostgreSQL/flexibleServers'
              }
            }
          ]
        }
      }
    ]
  }
}

resource dns 'Microsoft.Network/privateDnsZones@2024-06-01' = if (useAzurePostgres) {
  name: '${prefix}.postgres.database.azure.com'
  location: 'global'
  tags: tags
}

resource dnsLink 'Microsoft.Network/privateDnsZones/virtualNetworkLinks@2024-06-01' = if (useAzurePostgres) {
  parent: dns
  name: '${prefix}-link'
  location: 'global'
  properties: {
    registrationEnabled: false
    virtualNetwork: {
      id: network.id
    }
  }
}

resource postgres 'Microsoft.DBforPostgreSQL/flexibleServers@2024-08-01' = if (useAzurePostgres) {
  name: serverName
  location: location
  tags: tags
  sku: {
    name: 'Standard_B1ms'
    tier: 'Burstable'
  }
  properties: {
    version: '16'
    administratorLogin: 'lf_migration_bootstrap'
    administratorLoginPassword: postgresAdminPassword
    storage: {
      storageSizeGB: 32
      autoGrow: 'Disabled'
    }
    backup: {
      backupRetentionDays: 7
      geoRedundantBackup: 'Disabled'
    }
    highAvailability: {
      mode: 'Disabled'
    }
    network: {
      publicNetworkAccess: 'Disabled'
      delegatedSubnetResourceId: '${network.id}/subnets/postgres'
      privateDnsZoneArmResourceId: dns.id
    }
  }
  dependsOn: [
    dnsLink
  ]
}

resource database 'Microsoft.DBforPostgreSQL/flexibleServers/databases@2024-08-01' = if (useAzurePostgres) {
  parent: postgres
  name: databaseName
  properties: {
    charset: 'UTF8'
    collation: 'en_US.utf8'
  }
}

resource logs 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: '${prefix}-logs'
  location: location
  tags: tags
  properties: {
    sku: {
      name: 'PerGB2018'
    }
    retentionInDays: 30
    workspaceCapping: {
      dailyQuotaGb: json('0.1')
    }
  }
}

var environmentProperties = union(
  {
    environmentMode: 'WorkloadProfiles'
    workloadProfiles: [
      {
        name: 'Consumption'
        workloadProfileType: 'Consumption'
      }
    ]
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsConfiguration: {
        customerId: logs.properties.customerId
        sharedKey: logs.listKeys().primarySharedKey
      }
    }
  },
  useAzurePostgres
    ? {
        vnetConfiguration: {
          infrastructureSubnetId: '${network.id}/subnets/container-apps'
          internal: false
        }
      }
    : {}
)

resource environment 'Microsoft.App/managedEnvironments@2026-07-01' = {
  name: '${prefix}-environment'
  location: location
  tags: tags
  properties: environmentProperties
}

output environmentId string = environment.id
output databaseHost string = useAzurePostgres ? postgres!.properties.fullyQualifiedDomainName : 'external-neon'
