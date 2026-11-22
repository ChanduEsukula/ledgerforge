param location string
param prefix string
param tags object
param environmentId string
param apiImage string
param workerImage string
@secure()
param runtimeConnection string
@secure()
param jwtSigningKey string
param rabbitHost string
param rabbitVhost string
@secure()
param rabbitUsername string
@secure()
param rabbitPassword string
param registryServer string
@secure()
param registryUsername string
@secure()
param registryPassword string
var pullSecrets = empty(registryServer) ? [] : [
  {
    name: 'registry-password'
    value: registryPassword
  }
]
var registries = empty(registryServer) ? [] : [
  {
    server: registryServer
    username: registryUsername
    passwordSecretRef: 'registry-password'
  }
]
var runtimeEnv = [
  {
    name: 'ConnectionStrings__Postgres'
    secretRef: 'pg-conn'
  }
  {
    name: 'Database__ApplyMigrationsOnStartup'
    value: 'false'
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
resource api 'Microsoft.App/containerApps@2025-01-01' = {
  name: '${prefix}-api'
  location: location
  tags: tags
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    environmentId: environmentId
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: {
        external: true
        targetPort: 8080
        transport: 'auto'
        allowInsecure: false
      }
      secrets: concat([
        {
          name: 'pg-conn'
          value: runtimeConnection
        }
        {
          name: 'jwt-key'
          value: jwtSigningKey
        }
      ], pullSecrets)
      registries: registries
    }
    template: {
      containers: [
        {
          name: 'api'
          image: apiImage
          resources: {
            cpu: json('0.5')
            memory: '1Gi'
          }
          env: concat(runtimeEnv, [
            {
              name: 'ASPNETCORE_ENVIRONMENT'
              value: 'Production'
            }
            {
              name: 'ASPNETCORE_URLS'
              value: 'http://+:8080'
            }
            {
              name: 'Demo__Enabled'
              value: 'true'
            }
            {
              name: 'Demo__MaxSessionsPerDay'
              value: '100'
            }
            {
              name: 'Demo__MaxSessionsPerIpPerHour'
              value: '10'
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
          ])
          probes: [
            {
              type: 'Startup'
              httpGet: {
                path: '/health/live'
                port: 8080
                scheme: 'HTTP'
              }
              periodSeconds: 5
              timeoutSeconds: 2
              failureThreshold: 60
            }
            {
              type: 'Liveness'
              httpGet: {
                path: '/health/live'
                port: 8080
                scheme: 'HTTP'
              }
              periodSeconds: 10
              timeoutSeconds: 2
              failureThreshold: 3
            }
            {
              type: 'Readiness'
              httpGet: {
                path: '/health/ready'
                port: 8080
                scheme: 'HTTP'
              }
              periodSeconds: 5
              timeoutSeconds: 2
              failureThreshold: 3
            }
          ]
        }
      ]
      scale: {
        minReplicas: 0
        maxReplicas: 2
      }
    }
  }
}
resource worker 'Microsoft.App/containerApps@2025-01-01' = {
  name: '${prefix}-worker'
  location: location
  tags: tags
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    environmentId: environmentId
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      secrets: concat([
        {
          name: 'pg-conn'
          value: runtimeConnection
        }
        {
          name: 'rmq-user'
          value: rabbitUsername
        }
        {
          name: 'rmq-pass'
          value: rabbitPassword
        }
      ], pullSecrets)
      registries: registries
    }
    template: {
      containers: [
        {
          name: 'worker'
          image: workerImage
          resources: {
            cpu: json('0.25')
            memory: '0.5Gi'
          }
          env: concat(runtimeEnv, [
            {
              name: 'DOTNET_ENVIRONMENT'
              value: 'Production'
            }
            {
              name: 'RabbitMq__Host'
              value: rabbitHost
            }
            {
              name: 'RabbitMq__Port'
              value: '5671'
            }
            {
              name: 'RabbitMq__VirtualHost'
              value: rabbitVhost
            }
            {
              name: 'RabbitMq__UseSsl'
              value: 'true'
            }
            {
              name: 'RabbitMq__Username'
              secretRef: 'rmq-user'
            }
            {
              name: 'RabbitMq__Password'
              secretRef: 'rmq-pass'
            }
          ])
        }
      ]
      // No HTTP listener exists on this worker. Use process and delivery-progress observations.
      scale: {
        minReplicas: 1
        maxReplicas: 1
      }
    }
  }
}
