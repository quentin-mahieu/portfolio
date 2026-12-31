// OrderFlow API - Azure infrastructure (Bicep)
// Resources: Log Analytics, Application Insights, Key Vault (RBAC), Azure SQL (Entra-only auth),
// Azure Cache for Redis, App Service Plan (Linux), Web App + staging deployment slot.
// All secrets are stored in Key Vault and referenced from App Service settings; none is written in clear text.
targetScope = 'resourceGroup'

@description('Short workload name used as a prefix for every resource (lower-case letters and digits, 3-10 characters).')
@minLength(3)
@maxLength(10)
param workloadName string = 'orderflow'

@description('Deployment environment. Only non-production environments may enable the demo seed.')
@allowed(['dev', 'staging', 'prod'])
param envName string = 'dev'

@description('Azure region for all resources.')
param location string = resourceGroup().location

@description('Entra ID object id of the Azure SQL administrator (user or group).')
param sqlEntraAdminObjectId string

@description('Entra ID display name (user principal name or group name) of the Azure SQL administrator.')
param sqlEntraAdminLogin string

@description('App Service Plan SKU name. Standard (S1) or higher is required for deployment slots and swaps.')
param appServicePlanSku string = 'P1v3'

@description('App Service Plan SKU tier matching appServicePlanSku.')
param appServicePlanTier string = 'PremiumV3'

@description('Azure SQL database SKU name (Basic, S0, S1, ...).')
param sqlDatabaseSku string = 'Basic'

@description('Azure SQL database SKU tier matching sqlDatabaseSku.')
param sqlDatabaseTier string = 'Basic'

@description('Redis cache SKU name (Basic or Standard).')
@allowed(['Basic', 'Standard'])
param redisSkuName string = 'Basic'

@description('Redis cache SKU family (C for Basic/Standard).')
param redisSkuFamily string = 'C'

@description('Redis cache capacity (0 = 250 MB, 1 = 1 GB, ...).')
param redisCapacity int = 0

@description('JWT signing key (32+ characters). Defaults to a freshly generated GUID; pass a stable secret in production so tokens survive redeployments.')
@secure()
param jwtSigningKey string = newGuid()

@description('Create the demo catalogue and the three demo accounts (admin, manager, customer1) on first start. Rejected for the prod environment.')
param seedDemoData bool = true

var suffix = '${workloadName}-${envName}'
var isProd = envName == 'prod'
var effectiveSeed = seedDemoData && !isProd

var logAnalyticsName = 'log-${suffix}'
var appInsightsName = 'appi-${suffix}'
var keyVaultName = 'kv-${suffix}'
var sqlServerName = 'sql-${suffix}'
var sqlDatabaseName = 'sqldb-${workloadName}'
var redisName = 'redis-${suffix}'
var planName = 'plan-${suffix}'
var webAppName = 'app-${suffix}'
var stagingSlotName = 'staging'

// ---------------------------------------------------------------------------
// Observability
// ---------------------------------------------------------------------------
resource logAnalytics 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: logAnalyticsName
  location: location
  properties: {
    sku: {
      name: 'PerGB2018'
    }
    retentionInDays: isProd ? 90 : 30
    features: {
      enableLogAccessUsingOnlyResourcePermissions: true
    }
    publicNetworkAccessForIngestion: 'Enabled'
    publicNetworkAccessForQuery: 'Enabled'
  }
}

resource appInsights 'Microsoft.Insights/components@2020-02-02' = {
  name: appInsightsName
  location: location
  kind: 'web'
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: logAnalytics.id
    IngestionMode: 'LogAnalytics'
  }
}

// ---------------------------------------------------------------------------
// Key Vault (RBAC only, soft delete + purge protection)
// ---------------------------------------------------------------------------
resource keyVault 'Microsoft.KeyVault/vaults@2023-07-01' = {
  name: keyVaultName
  location: location
  properties: {
    tenantId: subscription().tenantId
    sku: {
      family: 'A'
      name: 'standard'
    }
    enableRbacAuthorization: true
    enableSoftDelete: true
    softDeleteRetentionInDays: 90
    enablePurgeProtection: true
    publicNetworkAccess: 'Enabled'
    networkAcls: {
      defaultAction: 'Allow'
      bypass: 'AzureServices'
    }
  }
}

// ---------------------------------------------------------------------------
// Azure SQL: Entra-only authentication, no SQL password anywhere
// ---------------------------------------------------------------------------
resource sqlServer 'Microsoft.SqlServer/servers@2023-08-01' = {
  name: sqlServerName
  location: location
  properties: {
    version: '12.0'
    minimalTlsVersion: '1.2'
    publicNetworkAccess: 'Enabled'
    administrators: {
      administratorType: 'ActiveDirectory'
      principalType: 'User'
      login: sqlEntraAdminLogin
      sid: sqlEntraAdminObjectId
      tenantId: subscription().tenantId
      azureADOnlyAuthentication: true
    }
  }
}

// Allows the App Service outbound addresses to reach the logical server. Tighten with Private Endpoint + VNet integration in production.
resource sqlFirewallAllowAzure 'Microsoft.SqlServer/servers/firewallRules@2023-08-01' = {
  parent: sqlServer
  name: 'AllowAzureServices'
  properties: {
    startIpAddress: '0.0.0.0'
    endIpAddress: '0.0.0.0'
  }
}

resource sqlDatabase 'Microsoft.SqlServer/servers/databases@2023-08-01' = {
  parent: sqlServer
  name: sqlDatabaseName
  location: location
  sku: {
    name: sqlDatabaseSku
    tier: sqlDatabaseTier
  }
  properties: {
    collation: 'SQL_Latin1_General_CP1_CI_AS'
    maxSizeBytes: 2147483648
    zoneRedundant: false
    requestedBackupStorageRedundancy: isProd ? 'Geo' : 'Local'
  }
  dependsOn: [
    sqlFirewallAllowAzure
  ]
}

// ---------------------------------------------------------------------------
// Redis cache (TLS only)
// ---------------------------------------------------------------------------
resource redis 'Microsoft.Cache/redis@2024-03-01' = {
  name: redisName
  location: location
  properties: {
    sku: {
      name: redisSkuName
      family: redisSkuFamily
      capacity: redisCapacity
    }
    enableNonSslPort: false
    minimumTlsVersion: '1.2'
  }
}

// ---------------------------------------------------------------------------
// App Service
// ---------------------------------------------------------------------------
resource appServicePlan 'Microsoft.Web/serverfarms@2023-12-01' = {
  name: planName
  location: location
  kind: 'linux'
  sku: {
    name: appServicePlanSku
    tier: appServicePlanTier
    capacity: 1
  }
  properties: {
    reserved: true
    zoneRedundant: false
  }
}

var baseAppSettings = [
  {
    name: 'ASPNETCORE_ENVIRONMENT'
    value: isProd ? 'Production' : 'Staging'
  }
  {
    name: 'ApplicationInsights__ConnectionString'
    value: '@Microsoft.KeyVault(VaultName=${keyVault.name};SecretName=appinsights-connection-string)'
  }
  {
    name: 'Jwt__Key'
    value: '@Microsoft.KeyVault(VaultName=${keyVault.name};SecretName=jwt-signing-key)'
  }
  {
    name: 'ConnectionStrings__DefaultConnection'
    value: '@Microsoft.KeyVault(VaultName=${keyVault.name};SecretName=sql-connection-string)'
  }
  {
    name: 'Cache__RedisEnabled'
    value: 'true'
  }
  {
    name: 'Cache__RedisConnectionString'
    value: '@Microsoft.KeyVault(VaultName=${keyVault.name};SecretName=redis-connection-string)'
  }
  {
    name: 'Monitoring__StockCheckIntervalMinutes'
    value: '5'
  }
  {
    name: 'Seed__Enabled'
    value: effectiveSeed ? 'true' : 'false'
  }
]

resource webApp 'Microsoft.Web/sites@2023-12-01' = {
  name: webAppName
  location: location
  kind: 'app,linux'
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    serverFarmId: appServicePlan.id
    httpsOnly: true
    clientAffinityEnabled: false
    siteConfig: {
      linuxFxVersion: 'DOTNETCORE|8.0'
      alwaysOn: true
      ftpsState: 'Disabled'
      minTlsVersion: '1.2'
      http20Enabled: true
      healthCheckPath: '/health/ready'
      appSettings: baseAppSettings
    }
  }
}

// Staging slot: the CD pipeline deploys here, runs the smoke test, then swaps with production.
resource stagingSlot 'Microsoft.Web/sites/slots@2023-12-01' = {
  parent: webApp
  name: stagingSlotName
  location: location
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    serverFarmId: appServicePlan.id
    httpsOnly: true
    clientAffinityEnabled: false
    siteConfig: {
      linuxFxVersion: 'DOTNETCORE|8.0'
      alwaysOn: true
      ftpsState: 'Disabled'
      minTlsVersion: '1.2'
      http20Enabled: true
      healthCheckPath: '/health/ready'
      appSettings: baseAppSettings
    }
  }
}

// ---------------------------------------------------------------------------
// Key Vault secrets
// ---------------------------------------------------------------------------
resource secretJwtKey 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = {
  parent: keyVault
  name: 'jwt-signing-key'
  properties: {
    value: jwtSigningKey
  }
}

resource secretAppInsights 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = {
  parent: keyVault
  name: 'appinsights-connection-string'
  properties: {
    value: appInsights.properties.ConnectionString
  }
}

resource secretSqlConnection 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = {
  parent: keyVault
  name: 'sql-connection-string'
  properties: {
    value: 'Server=tcp:${sqlServer.properties.fullyQualifiedDomainName},1433;Database=${sqlDatabase.name};Authentication=Active Directory Managed Identity;Encrypt=True;TrustServerCertificate=False;'
  }
}

resource secretRedisConnection 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = {
  parent: keyVault
  name: 'redis-connection-string'
  properties: {
    value: '${redis.properties.hostName}:6380,password=${redis.listKeys().primaryKey},ssl=True,abortConnect=False,connectTimeout=5000'
  }
}

// ---------------------------------------------------------------------------
// RBAC: both App Service identities can read secrets from Key Vault
// (Key Vault Secrets User = 4633458b-17de-408a-b874-0445c86b69e6)
// ---------------------------------------------------------------------------
var keyVaultSecretsUserRoleId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '4633458b-17de-408a-b874-0445c86b69e6')

resource kvSecretsUserWebApp 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(keyVault.id, webApp.id, 'kv-secrets-user')
  scope: keyVault
  properties: {
    roleDefinitionId: keyVaultSecretsUserRoleId
    principalId: webApp.identity.principalId
    principalType: 'ServicePrincipal'
  }
}

resource kvSecretsUserStagingSlot 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(keyVault.id, stagingSlot.id, 'kv-secrets-user')
  scope: keyVault
  properties: {
    roleDefinitionId: keyVaultSecretsUserRoleId
    principalId: stagingSlot.identity.principalId
    principalType: 'ServicePrincipal'
  }
}

// ---------------------------------------------------------------------------
// Diagnostics: App Service console/HTTP logs -> Log Analytics
// ---------------------------------------------------------------------------
resource webAppDiagnostics 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = {
  scope: webApp
  name: 'send-to-log-analytics'
  properties: {
    workspaceId: logAnalytics.id
    logs: [
      {
        category: 'AppServiceConsoleLogs'
        enabled: true
      }
      {
        category: 'AppServiceHTTPLogs'
        enabled: true
      }
      {
        category: 'AppServiceAppLogs'
        enabled: true
      }
      {
        category: 'AppServicePlatformLogs'
        enabled: true
      }
    ]
    metrics: [
      {
        category: 'AllMetrics'
        enabled: true
      }
    ]
  }
}

// ---------------------------------------------------------------------------
// Outputs used by the CD pipeline and the post-deployment bootstrap
// ---------------------------------------------------------------------------
output resourceGroupName string = resourceGroup().name
output webAppName string = webApp.name
output webAppUrl string = 'https://${webApp.properties.defaultHostName}'
output stagingSlotName string = stagingSlot.name
output stagingSlotUrl string = 'https://${stagingSlot.name}.${webApp.properties.defaultHostName}'
output keyVaultName string = keyVault.name
output sqlServerFqdn string = sqlServer.properties.fullyQualifiedDomainName
output sqlDatabaseName string = sqlDatabase.name
output appInsightsName string = appInsights.name
output logAnalyticsWorkspaceId string = logAnalytics.id
output webAppPrincipalId string = webApp.identity.principalId
output stagingSlotPrincipalId string = stagingSlot.identity.principalId
