param location string
param prefix string
param tags object
param environmentId string
param apiImage string
@secure()
param migrationConnection string
@secure()
param jwtSigningKey string
param registryServer string
@secure()
param registryUsername string
@secure()
param registryPassword string
resource migration 'Microsoft.App/jobs@2025-01-01' = {
  name: '${prefix}-migrate'
  location: location
  tags: tags
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    environmentId: environmentId
    workloadProfileName: 'Consumption'
    configuration: {
      triggerType: 'Manual'
      replicaTimeout: 300
      replicaRetryLimit: 1
      manualTriggerConfig: {
        parallelism: 1
        replicaCompletionCount: 1
      }
      secrets: concat([
        {
          name: 'pg-conn'
          value: migrationConnection
        }
        {
          name: 'jwt-key'
          value: jwtSigningKey
        }
      ], empty(registryServer) ? [] : [
        {
          name: 'registry-password'
          value: registryPassword
        }
      ])
      registries: empty(registryServer) ? [] : [
        {
          server: registryServer
          username: registryUsername
          passwordSecretRef: 'registry-password'
        }
      ]
    }
    template: {
      containers: [
        {
          name: 'migrate'
          image: apiImage
          command: [
            'dotnet'
          ]
          args: [
            'Banking.Api.dll'
            '--migrate-only'
          ]
          resources: {
            cpu: json('0.5')
            memory: '1Gi'
          }
          env: [
            {
              name: 'ASPNETCORE_ENVIRONMENT'
              value: 'Production'
            }
            {
              name: 'ConnectionStrings__Postgres'
              secretRef: 'pg-conn'
            }
            {
              name: 'Database__ApplyMigrationsOnStartup'
              value: 'false'
            }
            {
              name: 'Jwt__Issuer'
              value: 'Banking.Api'
            }
            {
              name: 'Jwt__Audience'
              value: 'Banking.Api'
            }
            {
              name: 'Jwt__SigningKey'
              secretRef: 'jwt-key'
            }
            {
              name: 'MoneyAssistant__Enabled'
              value: 'false'
            }
            {
              name: 'Investigations__Enabled'
              value: 'false'
            }
          ]
        }
      ]
    }
  }
}
output jobName string = migration.name
