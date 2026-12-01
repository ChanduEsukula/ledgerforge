param location string
param prefix string
param tags object
param environmentId string
param apiImage string
param deployWorker bool = false
param workerImage string = ''
param mlImage string = ''
@secure()
param mlApiKey string = ''
param deployStaticWebApp bool = false
param staticWebAppLocation string = 'centralus'
@secure()
param runtimeConnection string
@secure()
param jwtSigningKey string
param rabbitHost string = ''
param rabbitVhost string = ''
@secure()
param rabbitUsername string = ''
@secure()
param rabbitPassword string = ''
param registryServer string
@secure()
param registryUsername string
@secure()
param registryPassword string
param otlpEndpoint string = ''

var hasMlService = !empty(mlImage)
var hasOtlpEndpoint = !empty(otlpEndpoint)
var otlpEnv = hasOtlpEndpoint ? [
  {
    name: 'OTEL_EXPORTER_OTLP_ENDPOINT'
    value: otlpEndpoint
  }
  {
    name: 'Observability__EnableConsoleExporter'
    value: 'false'
  }
] : [
  {
    name: 'Observability__EnableConsoleExporter'
    value: 'false'
  }
]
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
var runtimeEnv = concat([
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
], otlpEnv)

// Internal-only Python FastAPI ML Inference Service (no public ingress; scale-to-zero).
resource ml 'Microsoft.App/containerApps@2025-01-01' = if (hasMlService) {
  name: '${prefix}-ml'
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
        external: false
        targetPort: 8001
        transport: 'auto'
        allowInsecure: false
      }
      secrets: concat([
        {
          name: 'ml-api-key'
          value: mlApiKey
        }
      ], pullSecrets)
      registries: registries
    }
    template: {
      containers: [
        {
          name: 'ml'
          image: mlImage
          resources: {
            cpu: json('0.75')
            memory: '1.5Gi'
          }
          env: [
            {
              name: 'LEDGERFORGE_ML_ENV'
              value: 'production'
            }
            {
              name: 'LEDGERFORGE_ML_API_KEY'
              secretRef: 'ml-api-key'
            }
            {
              name: 'LEDGERFORGE_ML_RATE_LIMIT_PER_MIN'
              value: '60'
            }
          ]
          probes: [
            {
              type: 'Startup'
              httpGet: {
                path: '/health/live'
                port: 8001
                scheme: 'HTTP'
              }
              periodSeconds: 5
              timeoutSeconds: 3
              failureThreshold: 30
            }
            {
              type: 'Liveness'
              httpGet: {
                path: '/health/live'
                port: 8001
                scheme: 'HTTP'
              }
              periodSeconds: 15
              timeoutSeconds: 3
              failureThreshold: 3
            }
            {
              type: 'Readiness'
              httpGet: {
                path: '/health/ready'
                port: 8001
                scheme: 'HTTP'
              }
              periodSeconds: 10
              timeoutSeconds: 3
              failureThreshold: 3
            }
          ]
        }
      ]
      scale: {
        minReplicas: 0
        maxReplicas: 1
      }
    }
  }
}

// Optional Azure Static Web Apps (Free tier) for React frontend hosting ($0/mo).
resource frontend 'Microsoft.Web/staticSites@2024-04-01' = if (deployStaticWebApp) {
  name: '${prefix}-web'
  location: staticWebAppLocation
  tags: tags
  sku: {
    name: 'Free'
    tier: 'Free'
  }
  properties: {}
}

var apiMlSecrets = hasMlService ? [
  {
    name: 'ml-api-key'
    value: mlApiKey
  }
] : []

var apiMlEnv = hasMlService ? [
  {
    name: 'MlService__BaseUrl'
    value: 'https://${ml!.properties.configuration.ingress.fqdn}'
  }
  {
    name: 'MlService__ApiKey'
    secretRef: 'ml-api-key'
  }
] : []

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
      ], apiMlSecrets, pullSecrets)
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
          env: concat(runtimeEnv, apiMlEnv, [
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
              name: 'Demo__AllowAdminLogin'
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
              name: 'Demo__PruneExpiredPendingOutboxHours'
              value: deployWorker ? '0' : '24'
            }
            {
              name: 'ForwardedHeaders__TrustPrivateNetworkProxies'
              value: 'true'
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
          // Startup probe verifies PostgreSQL connectivity (/health/ready) once on cold start/rollout.
          // Liveness and Readiness probes use /health/live (zero DB queries) so Neon PostgreSQL can
          // auto-suspend after 5 minutes of inactivity and ACA can scale cleanly to zero.
          probes: [
            {
              type: 'Startup'
              httpGet: {
                path: '/health/ready'
                port: 8080
                scheme: 'HTTP'
              }
              periodSeconds: 5
              timeoutSeconds: 5
              failureThreshold: 12
            }
            {
              type: 'Liveness'
              httpGet: {
                path: '/health/live'
                port: 8080
                scheme: 'HTTP'
              }
              periodSeconds: 15
              timeoutSeconds: 2
              failureThreshold: 3
            }
            {
              type: 'Readiness'
              httpGet: {
                path: '/health/live'
                port: 8080
                scheme: 'HTTP'
              }
              periodSeconds: 15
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

// Optional background outbox publisher & durable inbox consumer.
// Disabled by default (deployWorker = false) because 5-second PostgreSQL polling prevents
// Neon Free auto-suspend and exceeds ACA's monthly free compute grant if left running 24/7.
resource worker 'Microsoft.App/containerApps@2025-01-01' = if (deployWorker) {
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
