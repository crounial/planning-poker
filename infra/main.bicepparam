// Parameters for infra/main.bicep. This file holds no values: each one is read from an environment variable, so
// nothing about your tenant or organization is committed. Export them (or set them in the pipeline) first. See the
// README section "Deploy with Bicep and Azure Pipelines" for what each one is.
using './main.bicep'

param webAppName = readEnvironmentVariable('WEB_APP_NAME')
param gitHubOrganization = readEnvironmentVariable('GITHUB_ORGANIZATION')
param gitHubClientId = readEnvironmentVariable('GITHUB_CLIENT_ID')
param sqlAdminObjectId = readEnvironmentVariable('SQL_ADMIN_OBJECT_ID')
param sqlAdminLogin = readEnvironmentVariable('SQL_ADMIN_LOGIN')
param sqlAdminPrincipalType = readEnvironmentVariable('SQL_ADMIN_PRINCIPAL_TYPE', 'Group')

// Optional: lets a person or group store the two secrets without a separate role assignment.
param vaultOfficerObjectId = readEnvironmentVariable('VAULT_OFFICER_OBJECT_ID', '')
param vaultOfficerPrincipalType = readEnvironmentVariable('VAULT_OFFICER_PRINCIPAL_TYPE', 'User')

// Optional extras; the defaults in main.bicep apply when these stay as they are.
param enableMonitoring = true
param enableApplicationInsights = false
param enablePurgeProtection = true
