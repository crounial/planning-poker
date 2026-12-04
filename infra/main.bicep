// Planning Poker on Azure: one Linux App Service (B1, one instance, in-process SignalR), Azure SQL Database with
// Microsoft Entra-only sign-in, and a Key Vault that holds the two GitHub App secrets.
//
// Deploy at resource group scope:
//   az deployment group create --resource-group <group> --parameters infra/main.bicepparam
//
// What this file never contains or creates: a SQL password (there is none), the GitHub client secret, or the GitHub
// App private key. Those two go into the Key Vault by hand (README, "Deploy with Bicep and Azure Pipelines").
// The web app's database user cannot be created from Bicep either; see infra/grant-sql-access.cs.

targetScope = 'resourceGroup'

// ---------------------------------------------------------------------------------------------------------------
// Parameters
// ---------------------------------------------------------------------------------------------------------------

@description('Name of the web app. It becomes the host name <name>.azurewebsites.net, so it must be unique in Azure. Lowercase letters, digits and hyphens.')
@minLength(2)
@maxLength(40)
param webAppName string

@description('Azure region for every resource. Defaults to the resource group\'s region.')
param location string = resourceGroup().location

@description('The GitHub organization whose members may use the app (GitHub:Organization). Production refuses to start without it.')
@minLength(1)
@maxLength(39)
param gitHubOrganization string

@description('Client ID of the production GitHub App (GitHub:ClientId). Not a secret.')
@minLength(1)
param gitHubClientId string

@description('Object ID of the Microsoft Entra group or user that becomes the SQL server administrator. Use a group so people can be added without redeploying; put the pipeline\'s service principal in it.')
@minLength(36)
@maxLength(36)
param sqlAdminObjectId string

@description('Display name of that Entra group or user principal name of that user.')
@minLength(1)
param sqlAdminLogin string

@description('What the SQL administrator is.')
@allowed([
  'Group'
  'User'
  'Application'
])
param sqlAdminPrincipalType string = 'Group'

@description('Name of the SQL logical server (globally unique, lowercase). The pipeline assumes the default.')
@minLength(1)
@maxLength(63)
param sqlServerName string = 'sql-${webAppName}'

@description('Name of the database. The pipeline assumes the default.')
param sqlDatabaseName string = 'planningpoker'

@description('Database size and price. Basic is about 5 DTUs and 2 GB; S0 is about 10 DTUs and 250 GB.')
@allowed([
  'Basic'
  'S0'
])
param databaseSku string = 'Basic'

@description('Where backups are stored. Geo survives a regional outage; Local is the cheapest.')
@allowed([
  'Local'
  'Zone'
  'Geo'
])
param backupStorageRedundancy string = 'Geo'

@description('App Service plan size. One instance only: the app keeps rooms, timers and SignalR groups in memory.')
@allowed([
  'B1'
  'B2'
  'B3'
  'S1'
])
param appServicePlanSku string = 'B1'

@description('Name of the Key Vault (3 to 24 characters, globally unique). The default is built from the web app name.')
@minLength(3)
@maxLength(24)
param keyVaultName string = 'kv-${take(replace(webAppName, '-', ''), 15)}-${take(uniqueString(resourceGroup().id), 5)}'

@description('Name of the Key Vault secret that holds the GitHub App client secret.')
param gitHubClientSecretName string = 'github-client-secret'

@description('Name of the Key Vault secret that holds the GitHub App private key (the PEM, or its base64).')
param gitHubPrivateKeySecretName string = 'github-private-key'

@description('Purge protection stops anyone, including you, from purging a deleted vault or secret during its retention period. It cannot be turned off again once on.')
param enablePurgeProtection bool = true

@description('Days a deleted vault or secret stays recoverable (7 to 90).')
@minValue(7)
@maxValue(90)
param softDeleteRetentionInDays int = 7

@description('Optional object ID of a person or group that gets "Key Vault Secrets Officer" on the vault, so they can store the two secrets. Leave empty to assign that role yourself.')
param vaultOfficerObjectId string = ''

@description('What the Key Vault Secrets Officer is.')
@allowed([
  'User'
  'Group'
  'ServicePrincipal'
])
param vaultOfficerPrincipalType string = 'User'

@description('Extra host names (custom domains) the app should accept, added to AllowedHosts after the azurewebsites.net name.')
param additionalHosts array = []

@description('Send the app\'s own logs (JSON console output, platform and audit logs) to a Log Analytics workspace. Cost: the first 5 GB a month is free, then about $2.30 per GB; this app writes very little.')
param enableMonitoring bool = true

@description('Also turn on Application Insights auto-instrumentation. Off by default: it records full request URLs, which contain room codes, and the app deliberately logs only route templates.')
param enableApplicationInsights bool = false

@description('Set Security:RequireTrustedTypes. Leave false until you have walked the app under it in staging (README).')
param requireTrustedTypes bool = false

@description('Tags added to every resource.')
param tags object = {
  app: 'planning-poker'
}

// ---------------------------------------------------------------------------------------------------------------
// Variables
// ---------------------------------------------------------------------------------------------------------------

// Built-in role definition IDs: https://learn.microsoft.com/azure/role-based-access-control/built-in-roles/security
var keyVaultSecretsUserRoleId = '4633458b-17de-408a-b874-0445c86b69e6'
var keyVaultSecretsOfficerRoleId = 'b86a8fe4-44ce-4948-aee5-eccb2c155cd7'

var databaseSkus = {
  Basic: {
    name: 'Basic'
    tier: 'Basic'
    capacity: 5
    maxSizeBytes: 2147483648
  }
  S0: {
    name: 'S0'
    tier: 'Standard'
    capacity: 10
    maxSizeBytes: 268435456000
  }
}
var selectedDatabaseSku = databaseSkus[databaseSku]

var planName = 'asp-${webAppName}'
var workspaceName = 'log-${webAppName}'
var appInsightsName = 'appi-${webAppName}'

var keyVaultSecretUriPrefix = '${keyVault.properties.vaultUri}secrets/'

// ---------------------------------------------------------------------------------------------------------------
// Monitoring (optional)
// ---------------------------------------------------------------------------------------------------------------

resource workspace 'Microsoft.OperationalInsights/workspaces@2026-03-01' = if (enableMonitoring) {
  name: workspaceName
  location: location
  tags: tags
  properties: {
    sku: {
      name: 'PerGB2018'
    }
    retentionInDays: 30
    features: {
      disableLocalAuth: true
    }
  }
}

resource appInsights 'Microsoft.Insights/components@2020-02-02' = if (enableMonitoring && enableApplicationInsights) {
  name: appInsightsName
  location: location
  kind: 'web'
  tags: tags
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: workspace.id
    DisableLocalAuth: false
  }
}

// ---------------------------------------------------------------------------------------------------------------
// Key Vault (RBAC mode; the two GitHub secrets are added by hand, never by this template)
// ---------------------------------------------------------------------------------------------------------------

resource keyVault 'Microsoft.KeyVault/vaults@2026-05-15' = {
  name: keyVaultName
  location: location
  tags: tags
  properties: {
    tenantId: tenant().tenantId
    sku: {
      family: 'A'
      name: 'standard'
    }
    enableRbacAuthorization: true
    enableSoftDelete: true
    softDeleteRetentionInDays: softDeleteRetentionInDays
    // Purge protection can be switched on but never off; send null instead of false so a redeploy cannot fail.
    enablePurgeProtection: enablePurgeProtection ? true : null
    publicNetworkAccess: 'Enabled'
    networkAcls: {
      defaultAction: 'Allow'
      bypass: 'AzureServices'
    }
  }
}

// ---------------------------------------------------------------------------------------------------------------
// Azure SQL: Microsoft Entra-only authentication, so there is no SQL login and no password anywhere
// ---------------------------------------------------------------------------------------------------------------

resource sqlServer 'Microsoft.Sql/servers@2025-01-01' = {
  name: sqlServerName
  location: location
  tags: tags
  // The server's own identity is what lets a *service principal* create Entra database users (it needs the
  // Directory Readers role or Graph permissions for that). It is not used otherwise. See the README.
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    version: '12.0'
    minimalTlsVersion: '1.2'
    publicNetworkAccess: 'Enabled'
    administrators: {
      administratorType: 'ActiveDirectory'
      principalType: sqlAdminPrincipalType
      login: sqlAdminLogin
      sid: sqlAdminObjectId
      tenantId: tenant().tenantId
      azureADOnlyAuthentication: true
    }
  }
}

// 0.0.0.0 to 0.0.0.0 is Azure's way of saying "allow Azure services and resources to access this server".
resource allowAzureServices 'Microsoft.Sql/servers/firewallRules@2025-01-01' = {
  parent: sqlServer
  name: 'AllowAllWindowsAzureIps'
  properties: {
    startIpAddress: '0.0.0.0'
    endIpAddress: '0.0.0.0'
  }
}

resource sqlDatabase 'Microsoft.Sql/servers/databases@2025-01-01' = {
  parent: sqlServer
  name: sqlDatabaseName
  location: location
  tags: tags
  sku: {
    name: selectedDatabaseSku.name
    tier: selectedDatabaseSku.tier
    capacity: selectedDatabaseSku.capacity
  }
  properties: {
    collation: 'SQL_Latin1_General_CP1_CI_AS'
    maxSizeBytes: selectedDatabaseSku.maxSizeBytes
    zoneRedundant: false
    requestedBackupStorageRedundancy: backupStorageRedundancy
  }
}

// ---------------------------------------------------------------------------------------------------------------
// App Service: Linux plan, one instance, .NET 10
// ---------------------------------------------------------------------------------------------------------------

resource plan 'Microsoft.Web/serverfarms@2025-03-01' = {
  name: planName
  location: location
  tags: tags
  kind: 'linux'
  sku: {
    name: appServicePlanSku
    capacity: 1
  }
  properties: {
    reserved: true
    zoneRedundant: false
  }
}

resource webApp 'Microsoft.Web/sites@2025-03-01' = {
  name: webAppName
  location: location
  tags: tags
  kind: 'app,linux'
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    // One instance, so there is nothing for ARR affinity to stick to. WebSockets carry SignalR; long polling and
    // server-sent events are fallbacks that would need sticky sessions on more than one instance.
    clientAffinityEnabled: false
    publicNetworkAccess: 'Enabled'
    siteConfig: {
      linuxFxVersion: 'DOTNETCORE|10.0'
      alwaysOn: true
      webSocketsEnabled: true
      http20Enabled: true
      ftpsState: 'Disabled'
      minTlsVersion: '1.2'
      scmMinTlsVersion: '1.2'
      remoteDebuggingEnabled: false
      use32BitWorkerProcess: false
      // Liveness only. /api/health/ready also checks the database, and a short database outage must not make the
      // platform treat the app as broken.
      healthCheckPath: '/api/health'
    }
  }
}

// No password-based deployment: the pipeline deploys with its Entra identity (AzureWebApp@1 supports that).
resource ftpPublishing 'Microsoft.Web/sites/basicPublishingCredentialsPolicies@2025-03-01' = {
  parent: webApp
  name: 'ftp'
  properties: {
    allow: false
  }
}

resource scmPublishing 'Microsoft.Web/sites/basicPublishingCredentialsPolicies@2025-03-01' = {
  parent: webApp
  name: 'scm'
  properties: {
    allow: false
  }
}

// The web app's identity reads the two secrets (App Service resolves @Microsoft.KeyVault(...) references with it).
resource secretsUser 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: keyVault
  name: guid(keyVault.id, webApp.id, keyVaultSecretsUserRoleId)
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', keyVaultSecretsUserRoleId)
    principalId: webApp.identity.principalId
    principalType: 'ServicePrincipal'
  }
}

resource secretsOfficer 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (!empty(vaultOfficerObjectId)) {
  scope: keyVault
  name: guid(keyVault.id, vaultOfficerObjectId, keyVaultSecretsOfficerRoleId)
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', keyVaultSecretsOfficerRoleId)
    principalId: vaultOfficerObjectId
    principalType: vaultOfficerPrincipalType
  }
}

var allowedHosts = join(concat([webApp.properties.defaultHostName], additionalHosts), ';')

var applicationInsightsSettings = enableMonitoring && enableApplicationInsights
  ? {
      APPLICATIONINSIGHTS_CONNECTION_STRING: appInsights!.properties.ConnectionString
      ApplicationInsightsAgent_EXTENSION_VERSION: '~3'
      XDT_MicrosoftApplicationInsights_Mode: 'recommended'
      XDT_MicrosoftApplicationInsights_PreemptSdk: '1'
      // The agent would otherwise inject a script into the pages, which the page's Content Security Policy refuses.
      APPINSIGHTS_JAVASCRIPT_ENABLED: 'false'
    }
  : {}

// Settings are their own resource so they can use the host name and vault address, and wait for the role above.
// Names with __ are the app's nested configuration (ConnectionStrings:PlanningPoker, GitHub:Organization, ...).
resource appSettings 'Microsoft.Web/sites/config@2025-03-01' = {
  parent: webApp
  name: 'appsettings'
  dependsOn: [
    secretsUser
  ]
  properties: union(
    {
      ASPNETCORE_ENVIRONMENT: 'Production'
      // The app answers only for these host names (and warns at startup if it is left at "localhost").
      AllowedHosts: allowedHosts
      // The web app's managed identity signs in to SQL. There is no secret in this value.
      ConnectionStrings__PlanningPoker: 'Server=tcp:${sqlServer.properties.fullyQualifiedDomainName},1433;Database=${sqlDatabase.name};Authentication=Active Directory Managed Identity;Encrypt=True;TrustServerCertificate=False;Connection Timeout=30;'
      GitHub__Organization: gitHubOrganization
      GitHub__ClientId: gitHubClientId
      // No version at the end: App Service picks up a new secret version by itself (daily, or on restart).
      GitHub__ClientSecret: '@Microsoft.KeyVault(SecretUri=${keyVaultSecretUriPrefix}${gitHubClientSecretName}/)'
      GitHub__PrivateKey: '@Microsoft.KeyVault(SecretUri=${keyVaultSecretUriPrefix}${gitHubPrivateKeySecretName}/)'
      Security__RequireTrustedTypes: string(requireTrustedTypes)
      // The pipeline deploys a finished build; App Service must not try to build it again.
      SCM_DO_BUILD_DURING_DEPLOYMENT: 'false'
    },
    applicationInsightsSettings
  )
}

// 2021-05-01-preview is the version Azure's own docs and portal use for diagnostic settings on a resource; the only
// newer-looking stable one (2016-09-01) is the classic API with a different shape.
#disable-next-line use-recent-api-versions
resource webAppLogs 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = if (enableMonitoring) {
  scope: webApp
  name: 'to-log-analytics'
  properties: {
    workspaceId: workspace.id
    // Not AppServiceHTTPLogs: they record every URL, and room codes are part of the URLs.
    logs: [
      {
        category: 'AppServiceConsoleLogs'
        enabled: true
      }
      {
        category: 'AppServicePlatformLogs'
        enabled: true
      }
      {
        category: 'AppServiceAuditLogs'
        enabled: true
      }
    ]
  }
}

// ---------------------------------------------------------------------------------------------------------------
// Outputs (no secrets)
// ---------------------------------------------------------------------------------------------------------------

output webAppName string = webApp.name
output webAppDefaultHostName string = webApp.properties.defaultHostName
output webAppUrl string = 'https://${webApp.properties.defaultHostName}'
@description('Register exactly this as the production GitHub App\'s callback URL.')
output gitHubCallbackUrl string = 'https://${webApp.properties.defaultHostName}/api/auth/github/callback'
output webAppPrincipalId string = webApp.identity.principalId
output sqlServerName string = sqlServer.name
output sqlServerFqdn string = sqlServer.properties.fullyQualifiedDomainName
output sqlServerPrincipalId string = sqlServer.identity.principalId
output sqlDatabaseName string = sqlDatabase.name
output keyVaultName string = keyVault.name
output keyVaultUri string = keyVault.properties.vaultUri
output logAnalyticsWorkspaceName string = enableMonitoring ? workspace.name : ''
