// ============================================================================
// RAJ Financial - Identity & RBAC Module
// ============================================================================
// Configures role assignments for Managed Identity access to resources.
// This enables passwordless, secure access between Azure services.
// ============================================================================

@description('The principal ID of the Function App Managed Identity')
param functionAppPrincipalId string

@description('The name of the Storage Account')
param storageAccountName string

@description('The name of the Azure AI Foundry (Cognitive Services) account. The Function App MI is granted Cognitive Services OpenAI User (data-plane inference role) on this account so it can call OpenAI inference endpoints without an API key (AB#683).')
param foundryAccountName string

// ============================================================================
// Role Definition IDs (Built-in Azure RBAC Roles)
// ============================================================================

// Storage Blob Data Contributor - read/write blobs
var storageBlobDataContributorRoleId = 'ba92f5b4-2d11-453d-a403-e96b0029c9fe'

// Storage Queue Data Contributor - read/write queues (for Azure Functions triggers)
var storageQueueDataContributorRoleId = '974c5e8b-45b9-4653-ba55-5f855dd0fb88'

// Cognitive Services OpenAI User - data-plane access to call inference
// endpoints (chat, completions, embeddings) on Azure OpenAI / Foundry
// accounts via DefaultAzureCredential. This is the correct least-privilege
// role for callers — the generic "Cognitive Services User" role is
// management-plane (list keys) and does NOT grant data-plane inference,
// so with disableLocalAuth=true the Function App would be denied.
// Ref: https://learn.microsoft.com/azure/ai-services/openai/how-to/role-based-access-control
var cognitiveServicesOpenAIUserRoleId = '5e0bd9bd-7b93-4f28-af87-19fc36ad61bd'

// ============================================================================
// Existing Resources
// ============================================================================

resource storageAccount 'Microsoft.Storage/storageAccounts@2023-05-01' existing = {
  name: storageAccountName
}

resource foundry 'Microsoft.CognitiveServices/accounts@2024-10-01' existing = {
  name: foundryAccountName
}

// Note: SQL Server access is configured via T-SQL after deployment
// See: scripts/infra/configure-sql-access.ps1

// ============================================================================
// Storage Account Role Assignments
// ============================================================================

resource storageBlobContributorAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(storageAccount.id, functionAppPrincipalId, storageBlobDataContributorRoleId)
  scope: storageAccount
  properties: {
    principalId: functionAppPrincipalId
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', storageBlobDataContributorRoleId)
    principalType: 'ServicePrincipal'
  }
}

resource storageQueueContributorAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(storageAccount.id, functionAppPrincipalId, storageQueueDataContributorRoleId)
  scope: storageAccount
  properties: {
    principalId: functionAppPrincipalId
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', storageQueueDataContributorRoleId)
    principalType: 'ServicePrincipal'
  }
}

// ============================================================================
// Azure AI Foundry Role Assignment (AB#683)
// ============================================================================
// Function App MI → Cognitive Services OpenAI User on the Foundry account,
// enabling keyless DefaultAzureCredential auth from FoundryChatClientProvider
// to invoke chat/completion endpoints. The Foundry account itself sets
// disableLocalAuth=true so this is the ONLY way the Function App can reach
// the inference endpoints in cloud.
//
// MIGRATION NOTE (PR #136 / AB#683 fix): an earlier revision of this module
// declared a role-ID of a64f4f43-9dbe-48f5-b3f7-7e22a5e34d50 (labelled
// "Cognitive Services User" in the source — though that label does NOT
// match the real "Cognitive Services User" role, whose GUID is
// a97b65f3-24c7-4388-baec-2e87135dc908; the a64f4f43-… GUID itself
// does not reliably resolve to any built-in role, which is the original
// symptom this PR fixes) and assigned it to the Function App MI on the
// Foundry account.
//
// PR #136 switches to "Cognitive Services OpenAI User"
// (5e0bd9bd-7b93-4f28-af87-19fc36ad61bd). Because deployments run in
// Incremental mode and the role-assignment NAME is
// guid(foundry.id, principalId, roleId), the new name differs from the
// old one — re-running this template does NOT remove the old assignment.
// Environments deployed against the prior revision retain both grants
// until cleaned up explicitly.
//
// To clean up an environment that received the old role, run (PowerShell
// — backtick is the PS line-continuation character; do not use a bash
// backslash here):
//
//   pwsh scripts/infra/cleanup-stale-foundry-role.ps1 `
//        -Environment dev `
//        -SubscriptionId <id>
//
// (Single-line equivalent — either works:)
//   pwsh scripts/infra/cleanup-stale-foundry-role.ps1 -Environment dev -SubscriptionId <id>
//
// Note: as of PR #136, the infra-release.yml apply job runs this same
// cleanup automatically after every successful Bicep apply (dev or
// prod-from-main), so manual invocation is only needed for environments
// that have not gone through a pipeline-driven apply since the role
// rename. The script requires an explicit -SubscriptionId, switches to
// it before any lookup (so a wrong-subscription mistake fails loudly
// instead of silently no-op'ing), and refuses to delete the stale
// assignment unless the replacement 'Cognitive Services OpenAI User'
// (5e0bd9bd-…) assignment is already present (-Force overrides).
// Idempotent — safe to re-run on environments that never had the old
// assignment.

resource foundryCognitiveServicesUserAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(foundry.id, functionAppPrincipalId, cognitiveServicesOpenAIUserRoleId)
  scope: foundry
  properties: {
    principalId: functionAppPrincipalId
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', cognitiveServicesOpenAIUserRoleId)
    principalType: 'ServicePrincipal'
  }
}

// ============================================================================
// Note: SQL Database Access
// ============================================================================
// SQL Database access via Managed Identity requires T-SQL commands after
// infrastructure deployment. Run this in the database:
//
//   CREATE USER [func-rajfinancial-dev] FROM EXTERNAL PROVIDER;
//   ALTER ROLE db_datareader ADD MEMBER [func-rajfinancial-dev];
//   ALTER ROLE db_datawriter ADD MEMBER [func-rajfinancial-dev];
//
// This is handled by the post-deployment script: scripts/infra/configure-sql-access.ps1
// ============================================================================
