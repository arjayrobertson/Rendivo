// Rendivo on Azure's free allowances (decision #103): the API on Azure Container Apps, scaling to zero, and its
// database on the Azure SQL Database free offer. The deploy workflow runs it with each new image; see
// docs/deployment.md.

@description('Where it runs. Southeast Asia (Singapore) is closest to the Philippines.')
param location string = resourceGroup().location

@description('Prefix of every resource name.')
param appName string = 'rendivo'

@description('The API image, such as ghcr.io/arjayrobertson/rendivo-api:<commit>.')
param image string

@secure()
@description('The SQL server administrator password.')
param sqlAdminPassword string

@secure()
@description('Jwt:SigningKey, at least 32 bytes.')
param jwtSigningKey string

@secure()
@description('Outbox:PayloadKey, 32 random bytes in base64.')
param outboxPayloadKey string

@secure()
@description('Payments:WebhookSecret, at least 32 characters.')
param paymentsWebhookSecret string

@description('An SMTP server for emails, such as smtp-relay.brevo.com. Empty: emails are only logged.')
param smtpHost string = ''

param smtpPort int = 587

param smtpUserName string = ''

@secure()
param smtpPassword string = ''

@description('Email:From, a sender the SMTP service accepts.')
param emailFrom string = 'Rendivo <no-reply@rendivo.local>'

var suffix = uniqueString(resourceGroup().id)
var sqlAdminLogin = 'rendivoadmin'
var apiName = '${appName}-api'

resource sqlServer 'Microsoft.Sql/servers@2023-08-01-preview' = {
  name: '${appName}-sql-${suffix}'
  location: location
  properties: {
    administratorLogin: sqlAdminLogin
    administratorLoginPassword: sqlAdminPassword
    minimalTlsVersion: '1.2'
    publicNetworkAccess: 'Enabled'
  }
}

// Azure services, such as the Container App, may connect. The deploy workflow adds its runner's address only while it
// applies migrations.
resource allowAzureServices 'Microsoft.Sql/servers/firewallRules@2023-08-01-preview' = {
  parent: sqlServer
  name: 'AllowAzureServices'
  properties: {
    startIpAddress: '0.0.0.0'
    endIpAddress: '0.0.0.0'
  }
}

// The free offer: a serverless database with a monthly allowance of compute and 32 GB, paused rather than billed if
// the allowance runs out.
resource database 'Microsoft.Sql/servers/databases@2023-08-01-preview' = {
  parent: sqlServer
  name: 'Rendivo'
  location: location
  sku: {
    name: 'GP_S_Gen5_2'
    tier: 'GeneralPurpose'
    family: 'Gen5'
    capacity: 2
  }
  properties: {
    useFreeLimit: true
    freeLimitExhaustionBehavior: 'AutoPause'
    autoPauseDelay: 60
    minCapacity: json('0.5')
    maxSizeBytes: 34359738368
    zoneRedundant: false
    requestedBackupStorageRedundancy: 'Local'
  }
}

// Consumption only, and no Log Analytics workspace, which bills for logs: stream them with az containerapp logs show.
resource environment 'Microsoft.App/managedEnvironments@2024-03-01' = {
  name: '${appName}-env'
  location: location
  properties: {}
}

var publicUrl = 'https://${apiName}.${environment.properties.defaultDomain}'
var connectionString = 'Server=tcp:${sqlServer.properties.fullyQualifiedDomainName},1433;Database=${database.name};User ID=${sqlAdminLogin};Password=${sqlAdminPassword};Encrypt=True;TrustServerCertificate=False;Connect Timeout=60'
var hasSmtp = !empty(smtpHost)

resource api 'Microsoft.App/containerApps@2024-03-01' = {
  name: apiName
  location: location
  properties: {
    managedEnvironmentId: environment.id
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: {
        external: true
        targetPort: 8080
        transport: 'auto'
        allowInsecure: false
      }
      secrets: concat(
        [
          { name: 'connection-string', value: connectionString }
          { name: 'jwt-signing-key', value: jwtSigningKey }
          { name: 'outbox-payload-key', value: outboxPayloadKey }
          { name: 'payments-webhook-secret', value: paymentsWebhookSecret }
        ],
        hasSmtp ? [{ name: 'smtp-password', value: smtpPassword }] : [])
    }
    template: {
      containers: [
        {
          name: 'api'
          image: image
          resources: {
            cpu: json('0.25')
            memory: '0.5Gi'
          }
          env: concat(
            [
              { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
              { name: 'ConnectionStrings__Rendivo', secretRef: 'connection-string' }
              { name: 'Jwt__SigningKey', secretRef: 'jwt-signing-key' }
              { name: 'Outbox__PayloadKey', secretRef: 'outbox-payload-key' }
              { name: 'Payments__WebhookSecret', secretRef: 'payments-webhook-secret' }
              { name: 'Payments__FakeCheckoutUrl', value: '${publicUrl}/payments/fake/{reference}' }
              { name: 'Email__ManageAppointmentUrl', value: '${publicUrl}/t/{slug}/appointments/{appointmentId}?token={token}' }
              { name: 'Email__From', value: emailFrom }

              // Every request comes through the ingress, which adds X-Forwarded-For (LIM-001).
              { name: 'ForwardedHeaders__Enabled', value: 'true' }
            ],
            hasSmtp
              ? [
                  { name: 'Email__SmtpHost', value: smtpHost }
                  { name: 'Email__SmtpPort', value: string(smtpPort) }
                  { name: 'Email__SmtpUserName', value: smtpUserName }
                  { name: 'Email__SmtpPassword', secretRef: 'smtp-password' }
                ]
              : [])
          probes: [
            {
              type: 'Liveness'
              httpGet: { path: '/health/live', port: 8080 }
              periodSeconds: 30
            }
            {
              // A paused database takes up to a minute to resume.
              type: 'Readiness'
              httpGet: { path: '/health/ready', port: 8080 }
              initialDelaySeconds: 5
              periodSeconds: 10
              failureThreshold: 12
            }
          ]
        }
      ]

      // To zero when idle, to stay within the free allowance; one replica at most.
      scale: {
        minReplicas: 0
        maxReplicas: 1
      }
    }
  }
}

output url string = publicUrl
output sqlServerName string = sqlServer.name
output sqlServerFqdn string = sqlServer.properties.fullyQualifiedDomainName
output databaseName string = database.name
output sqlAdminLogin string = sqlAdminLogin
