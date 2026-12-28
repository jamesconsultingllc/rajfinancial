// ============================================================================
// RAJ Financial - Azure Functions Module
// ============================================================================
// Creates an Azure Functions app for the API backend.
// Uses Consumption (Y1) plan — upgrade to EP1 if VNet/always-warm needed.
//
// Security:
//   - System-assigned Managed Identity
//   - HTTPS only
// ============================================================================

@description('The Azure region for resources')
param location string

@description('The name for Function App')
param functionAppName string

@description('The storage account name for Function App')
param storageAccountName string

@description('Application Insights connection string')
param appInsightsConnectionString string

@description('Application Insights instrumentation key')
param appInsightsInstrumentationKey string

@description('Entra External ID Service Principal ID')
param entraServicePrincipalId string

@description('SQL Server FQDN')
param sqlServerFqdn string

@description('SQL Database name')
param sqlDatabaseName string

@description('Entra External ID Tenant ID')
param entraExternalIdTenantId string

@description('Entra External ID API Client ID')
param entraExternalIdClientId string

@description('Entra External ID authority instance URL (e.g., https://rajfinancialdev.ciamlogin.com/). Used by JwtBearerValidator to build the OIDC discovery URL.')
@minLength(1)
param entraExternalIdInstance string

@description('Accepted values for the JWT aud claim. Include both the App ID URI (api://...) and the client-id GUID to tolerate token issuance variants.')
@minLength(1)
param entraExternalIdValidAudiences array

@description('Client App Role GUID')
param appRoleClient string

@description('Administrator App Role GUID')
param appRoleAdministrator string

@description('Advisor App Role GUID')
param appRoleAdvisor string

@description('Secret used by Ai:Telemetry:MerchantHashSecret to hash merchant strings before they enter telemetry. Must be at least 32 characters of high-entropy random material AND must NOT equal the committed dev placeholder "rajfin-telemetry-dev-only-do-not-use-in-prod" (defined in src/Api/Services/Ai/Telemetry/AiTelemetryRedactorOptions.cs as DevPlaceholderSecret). The placeholder is rejected by scripts/infra/deploy-environment.ps1 (preflight) and by AiTelemetryRedactorOptionsValidator (runtime, last line of defense). Bicep itself can only enforce length here without enabling the experimental "Assertions" feature; the two enforcement layers above cover the value check.')
@secure()
@minLength(32)
param aiTelemetryMerchantHashSecret string

@description('Azure AI Foundry endpoint URL (https://<account>.openai.azure.com/). Emitted as Ai__Providers__Foundry__BaseUrl. AB#683.')
@minLength(1)
param foundryEndpoint string

@description('Azure AI Foundry chat model deployment name (default gpt-5-mini post-AB#687). Emitted as Ai__Providers__Foundry__Model.')
@minLength(1)
param foundryChatModelDeploymentName string

@description('Enable the /api/testing/seed-contact endpoint (dev only). Required by integration tests that seed contacts via the API. Must remain false in production — the API itself refuses it outside Development and Dev, but defense in depth lives here too.')
param enableContactTestSeeding bool = false


@description('AZURE_FUNCTIONS_ENVIRONMENT of the Function App. Dev is the deployed development app: it behaves as non-Development and allows contact test seeding. Development is deliberately not allowed: it is for local hosts only.')
@allowed([
  'Production'
  'Dev'
])
param functionsEnvironment string = 'Production'

@description('Tags to apply to resources')
param tags object

// ============================================================================
// App Service Plan
// ============================================================================

var planName = 'asp-${functionAppName}'

// Expand the ValidAudiences array into individual app settings. The .NET configuration
// binder flattens `EntraExternalId__ValidAudiences__N` entries into the IList<string>
// ValidAudiences property on EntraExternalIdOptions.
var validAudiencesAppSettings = [for (audience, index) in entraExternalIdValidAudiences: {
  name: 'EntraExternalId__ValidAudiences__${index}'
  value: audience
}]

// Use Consumption (Y1) plan for all environments - pay per execution only.
// To use EP1 (Elastic Premium) for VNet integration or always-warm, update this SKU explicitly.
resource appServicePlan 'Microsoft.Web/serverfarms@2023-12-01' = {
  name: planName
  location: location
  tags: tags
  sku: {
    name: 'Y1'
    tier: 'Dynamic'
  }
  properties: {
    reserved: false // Windows
  }
}

// ============================================================================
// Function App
// ============================================================================

resource functionApp 'Microsoft.Web/sites@2023-12-01' = {
  name: functionAppName
  location: location
  tags: tags
  kind: 'functionapp'
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    serverFarmId: appServicePlan.id
    httpsOnly: true
    publicNetworkAccess: 'Enabled'
    siteConfig: {
      netFrameworkVersion: 'v10.0'
      use32BitWorkerProcess: false
      ftpsState: 'Disabled'
      minTlsVersion: '1.2'
      http20Enabled: true
      cors: {
        allowedOrigins: [
          'https://localhost:5001'
          'https://localhost:7001'
          'https://*.azurestaticapps.net'
          'https://app.rajfinancial.net'
        ]
        supportCredentials: true
      }
      appSettings: concat([
        // ====================================================================
        // Azure Functions Runtime
        // ====================================================================
        {
          name: 'AzureWebJobsStorage__accountName'
          value: storageAccountName
        }
        // Full key-based connection string (resolved at deploy time via listKeys
        // on the same storage account that hosts AzureWebJobsStorage). Required by:
        //   - AI Safety confirm-token store (TableServiceClient(connectionString))
        //   - Rate-limit store (TableServiceClient(connectionString))
        // Both currently take a connection string, not an identity-based account
        // name. Keeping the AzureWebJobsStorage__accountName setting above means
        // the Functions runtime itself still uses managed identity for queues +
        // blobs; only the AI/RateLimit services use this key-based string.
        // TODO(infra-#653-followup): switch AI/RateLimit to identity-based
        // TableServiceClient (TokenCredential overload) and remove this setting.
        {
          name: 'AzureStorageConnection'
          value: 'DefaultEndpointsProtocol=https;AccountName=${storageAccountName};AccountKey=${listKeys(resourceId('Microsoft.Storage/storageAccounts', storageAccountName), '2023-01-01').keys[0].value};EndpointSuffix=core.windows.net'
        }
        {
          name: 'FUNCTIONS_EXTENSION_VERSION'
          value: '~4'
        }
        {
          name: 'FUNCTIONS_WORKER_RUNTIME'
          value: 'dotnet-isolated'
        }
        // The API treats every value except Development as non-Development, and unset as
        // Production; set it anyway so each deployed app states what it is.
        {
          name: 'AZURE_FUNCTIONS_ENVIRONMENT'
          value: functionsEnvironment
        }
        {
          name: 'WEBSITE_RUN_FROM_PACKAGE'
          value: '1'
        }
        // ====================================================================
        // AI Safety — confirm-token distributed store (B2 AC6 / PR #124)
        // Validator (AiOptionsValidator) demands these in non-Development envs;
        // missing them would crash startup with OptionsValidationException.
        // ====================================================================
        {
          name: 'Ai__Safety__Confirm__Storage__Type'
          value: 'Azure'
        }
        {
          name: 'Ai__Safety__Confirm__Storage__ConnectionStringName'
          value: 'AzureStorageConnection'
        }
        {
          name: 'Ai__Safety__Confirm__Storage__TableName'
          value: 'AiConfirmTokens'
        }
        // ====================================================================
        // AI Telemetry — merchant string hash secret (PR #124)
        // Validator demands non-default 32+ char secret outside Development.
        // ====================================================================
        {
          name: 'Ai__Telemetry__MerchantHashSecret'
          value: aiTelemetryMerchantHashSecret
        }
        // ====================================================================
        // AI Provider — Azure AI Foundry (AB#683)
        // BaseUrl + Model wire FoundryChatClientProvider to the
        // Foundry account provisioned in modules/foundry.bicep. Auth is
        // DefaultAzureCredential → system MI (granted Cognitive Services User
        // by modules/identity.bicep); no API key flows through here.
        // ====================================================================
        {
          name: 'Ai__Providers__Foundry__BaseUrl'
          value: foundryEndpoint
        }
        {
          name: 'Ai__Providers__Foundry__Model'
          value: foundryChatModelDeploymentName
        }
        // ====================================================================
        // Rate-limit — point storage at the full connection string above.
        // Default is 'AzureWebJobsStorage', which on Azure is identity-based
        // and cannot be parsed by TableServiceClient(connectionString).
        // ====================================================================
        {
          name: 'RateLimit__StorageConnectionName'
          value: 'AzureStorageConnection'
        }
        // ====================================================================
        // Monitoring
        // ====================================================================
        {
          name: 'APPLICATIONINSIGHTS_CONNECTION_STRING'
          value: appInsightsConnectionString
        }
        {
          name: 'APPINSIGHTS_INSTRUMENTATIONKEY'
          value: appInsightsInstrumentationKey
        }
        // ====================================================================
        // Database - Connection string built from components (Managed Identity)
        // ====================================================================
        {
          name: 'SqlConnectionString'
          value: 'Server=tcp:${sqlServerFqdn},1433;Initial Catalog=${sqlDatabaseName};Encrypt=True;TrustServerCertificate=False;Connection Timeout=30;Authentication=Active Directory Default'
        }
        // ====================================================================
        // Entra External ID (non-sensitive - public values from tokens)
        // ====================================================================
        {
          name: 'EntraExternalId__TenantId'
          value: entraExternalIdTenantId
        }
        {
          name: 'EntraExternalId__ClientId'
          value: entraExternalIdClientId
        }
        {
          name: 'EntraExternalId__Instance'
          value: entraExternalIdInstance
        }
        // ====================================================================
        // Entra External ID (Service Principal ID - not sensitive)
        // ====================================================================
        {
          name: 'EntraExternalId__ServicePrincipalId'
          value: entraServicePrincipalId
        }
        // ====================================================================
        // App Roles
        // ====================================================================
        {
          name: 'AppRoles__Client'
          value: appRoleClient
        }
        {
          name: 'AppRoles__Administrator'
          value: appRoleAdministrator
        }
        {
          name: 'AppRoles__Advisor'
          value: appRoleAdvisor
        }
      ], validAudiencesAppSettings, (enableContactTestSeeding ? [
        {
          name: 'ENABLE_CONTACT_TEST_SEEDING'
          value: 'true'
        }
      ] : []))
    }
  }
}

// ============================================================================
// Outputs
// ============================================================================

output functionAppId string = functionApp.id
output functionAppName string = functionApp.name
output functionAppUrl string = 'https://${functionApp.properties.defaultHostName}'
output functionAppPrincipalId string = functionApp.identity.principalId
output functionAppTenantId string = functionApp.identity.tenantId
