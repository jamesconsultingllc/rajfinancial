// ============================================================================
// RAJ Financial - Development Environment Parameters
// ============================================================================
using '../main.bicep'

param environment = 'dev'
param location = 'southcentralus'
param baseName = 'rajfinancial'
param resourceGroupNameOverride = 'raj-financial-dev-rg'

// Microsoft Entra External ID - Development Tenant
// Tenant: rajfinancialdev.onmicrosoft.com
param entraExternalIdTenantId = '496527a2-41f8-4297-a979-c916e7255a22'

// API App Registration (rajfinancial-api-dev)
param entraExternalIdClientId = '211438af-9f00-47be-a367-796dd7770113'

// Entra External ID authority for CIAM token issuance + OIDC discovery
param entraExternalIdInstance = 'https://rajfinancialdev.ciamlogin.com/'

// Accepted audiences for the JWT 'aud' claim. CIAM may emit either the App ID URI
// or the client-id GUID form; accept both.
param entraExternalIdValidAudiences = [
  'api://rajfinancial-api-dev'
  '211438af-9f00-47be-a367-796dd7770113'
]

// App Roles (defined in API app registration)
param appRoleClient = 'bc34bd6c-38b8-46a6-9d4c-d338afeea81f'
param appRoleAdministrator = '2202014c-e4b9-4ab9-9e6a-4cc53e13598f'
param appRoleAdvisor = '4e553302-8f00-43ff-a903-359adb9de807'

// Entra Service Principal ID (API app's enterprise application Object ID)
param entraServicePrincipalId = '36d45037-7129-43d5-928b-9daab4862ff1'

// SQL Admin - Rudy James Jr (from Azure subscription tenant)
param sqlAdminObjectId = '5641fa2a-0ebd-4b2b-9a2a-76e1bcbfff28'
param sqlAdminName = 'Rudy James Jr'
param sqlAdminPrincipalType = 'User'

// SQL Server location override (Free tier not available in South Central US)
param sqlLocation = 'centralus'

// Function App location override (no Dynamic VM quota in South Central US)
param functionAppLocation = 'centralus'

// Foundry/Azure OpenAI region — AB#687 upgrade kept East US 2 for continuity
// with the prior gpt-4.1 deployment. The gpt-5 family is listed as available
// in East US 2 in the Microsoft Foundry models region-availability docs; the
// underlying models that the bicep deploys are gpt-5-mini (chat) and gpt-5
// (vision/PDF). Subscription quota on standard tier for those models is NOT
// validated by anything in this repo — check Quotas on the Foundry account
// (Azure portal → Foundry → Quotas, or `az cognitiveservices usage list`)
// before applying. Deployment names match the underlying model names — no
// more gpt-4o-named indirection (see infra/modules/foundry.bicep header).
param foundryLocation = 'eastus2'

// AI telemetry merchant-hash secret. Sourced from a GitHub Actions secret
// (AI_MERCHANT_HASH_SECRET_DEV) at infra-deploy time. The default empty
// fallback intentionally fails Bicep's @minLength(32) validation if the env
// var is not set — this is a hard gate, not a soft warning.
param aiTelemetryMerchantHashSecret = readEnvironmentVariable('AI_MERCHANT_HASH_SECRET_DEV', '')

// The deployed dev app's AZURE_FUNCTIONS_ENVIRONMENT. It is not Development, so the app runs with
// production behaviour (MemoryPack by default, no Development-only features), apart from the
// contact test seeding below.
param functionsEnvironment = 'Dev'

// Dev integration tests seed contacts via /api/testing/seed-contact. The API
// guard in ContactResolverRegistration refuses to honour this outside
// Development and Dev, so this only enables the endpoint in dev.
param enableContactTestSeeding = true

param tags = {
  Project: 'RAJ Financial'
  Environment: 'dev'
  ManagedBy: 'Bicep'
  CostCenter: 'Development'
}

