// ============================================================================
// RAJ Financial - Azure AI Foundry (Azure OpenAI) Module
// ============================================================================
// Provisions an Azure OpenAI account and two model deployments (chat + vision/PDF).
//
// The Function App MI's data-plane role assignment on this account
// (Cognitive Services OpenAI User) is declared in infra/modules/identity.bicep
// — NOT here — so RBAC concerns live in one place. This module owns only
// the account + deployments.
//
// Underlying models are gpt-4.1-mini (chat) and gpt-4.1 (vision). The
// DEPLOYMENT names are kept as 'gpt-4o-mini' and 'gpt-4o' so existing
// appsettings.json capability rows (which reference deployment names, not
// underlying model names) do not have to change. Operators validating
// Foundry-account quota MUST check the gpt-4.1 family, NOT gpt-4o.
//
// AB#683 — AI backend pivot from per-user-API-key Anthropic to platform-
// managed Foundry as the default for all supported environments (dev and
// prod; see infra/main.bicep's @allowed list).
//
// References:
//   - Azure OpenAI quickstart (RBAC + MI):
//     https://learn.microsoft.com/azure/ai-services/openai/how-to/managed-identity
//   - Cognitive Services OpenAI User built-in role (data-plane inference):
//     5e0bd9bd-7b93-4f28-af87-19fc36ad61bd
// ============================================================================

@description('The Azure region for the Foundry account. Required — no module-level default. Callers (main.bicep) supply East US 2 via foundryLocation in infra/parameters/<env>.bicepparam because that region has confirmed quota for the gpt-4.1 family (gpt-4.1-mini + gpt-4.1) on standard tier; deployment names are kept as gpt-4o-mini/gpt-4o for appsettings compat. Operators validating quota MUST check the gpt-4.1 family, NOT gpt-4o.')
param location string

@description('The name of the Azure OpenAI / Cognitive Services account.')
param foundryAccountName string

@description('The chat model DEPLOYMENT name (also used as Ai:Providers:Foundry:Model). Kept as gpt-4o-mini for appsettings.json capability-row compatibility; the underlying model is gpt-4.1-mini (see chatModelName).')
param chatModelDeploymentName string = 'gpt-4o-mini'

@description('The underlying chat model name. gpt-4.1-mini is the durable successor to gpt-4o-mini (2024-07-18 retired 2026-03-31 for new deployments). Deployment name stays "gpt-4o-mini" so appsettings.json capability rows do not need to change.')
param chatModelName string = 'gpt-4.1-mini'

@description('The chat model version. Pin to a specific snapshot to avoid silent rollouts; use "0" with VersionUpgradeOption=OnceCurrentVersionExpired for auto-upgrade.')
param chatModelVersion string = '2025-04-14'

@description('TPM (tokens-per-minute) capacity in thousands for the chat deployment. Standard tier baseline is 10 (10K TPM). Increase if rate-limit telemetry shows 429s on chat path.')
@minValue(1)
@maxValue(2000)
param chatModelCapacity int = 10

@description('The vision/PDF model DEPLOYMENT name. Kept as gpt-4o for appsettings.json capability-row compatibility; the underlying model is gpt-4.1 (see visionModelName) — multimodal, higher quality for image/document parsing, only invoked when an attachment is in the request.')
param visionModelDeploymentName string = 'gpt-4o'

@description('The underlying vision model name. gpt-4.1 is multimodal and shares the 2026-10-14 deprecation horizon with gpt-4.1-mini, keeping both deployments on the same upgrade cadence.')
param visionModelName string = 'gpt-4.1'

@description('The vision model version snapshot.')
param visionModelVersion string = '2025-04-14'

@description('TPM (tokens-per-minute) capacity in thousands for the vision deployment. Standard tier baseline is 10 (10K TPM). Vision requests cost more tokens; size up if statement-parsing volume grows.')
@minValue(1)
@maxValue(2000)
param visionModelCapacity int = 10

@description('Tags to apply to the Foundry account.')
param tags object

// ============================================================================
// Foundry Account (Azure OpenAI)
// ============================================================================

resource foundry 'Microsoft.CognitiveServices/accounts@2024-10-01' = {
  name: foundryAccountName
  location: location
  tags: tags
  // OpenAI kind is the only one that exposes /openai/deployments. AIServices
  // (multi-service Foundry "hub") is the newer SKU and works too, but our
  // Azure.AI.OpenAI 2.1.0 SDK targets the OpenAI dataplane directly, so
  // staying on the OpenAI kind keeps the surface minimal.
  kind: 'OpenAI'
  sku: {
    // S0 is the only public tier for OpenAI accounts.
    name: 'S0'
  }
  identity: {
    // No managed identity needed on the Foundry account itself — the Function
    // App is the principal that calls in, not the other way around.
    type: 'None'
  }
  properties: {
    // Custom subdomain is required for AAD/MI authentication (the SDK builds
    // https://<customSubdomain>.openai.azure.com/ from this value). Without it,
    // only key auth works and DefaultAzureCredential token exchange fails.
    customSubDomainName: foundryAccountName
    // Disable local (key) auth in cloud to force MI-only access. Mirrors the
    // "no per-user API keys" decision documented in AB#683.
    disableLocalAuth: true
    publicNetworkAccess: 'Enabled'
    networkAcls: {
      defaultAction: 'Allow'
    }
  }
}

// ============================================================================
// Model Deployments
// ============================================================================

// Chat deployment — used by every Foundry IChatClient call by default.
resource chatDeployment 'Microsoft.CognitiveServices/accounts/deployments@2024-10-01' = {
  parent: foundry
  name: chatModelDeploymentName
  sku: {
    // Standard SKU is on-demand, pay-per-token. ProvisionedManaged would
    // pre-reserve capacity (~10x cost minimum); not needed at our scale.
    name: 'Standard'
    capacity: chatModelCapacity
  }
  properties: {
    model: {
      format: 'OpenAI'
      name: chatModelName
      version: chatModelVersion
    }
    // OnceCurrentVersionExpired auto-upgrades when Azure deprecates the
    // snapshot; until then we pin. NoAutoUpgrade is too conservative (we'd
    // get 410 Gone with no migration path). UpgradeWhenExpired is the same
    // thing renamed in newer API versions; OnceCurrentVersionExpired works
    // on the 2024-10-01 API.
    versionUpgradeOption: 'OnceCurrentVersionExpired'
    // Default content-filter policy. We can scope this tighter later but the
    // default is appropriate for a finance assistant: blocks self-harm,
    // hate, sexual, violence categories at the "low" sensitivity threshold.
    raiPolicyName: 'Microsoft.DefaultV2'
  }
}

// Vision deployment — used only when the Foundry provider's routing layer
// (deferred to a follow-up PR per AB#683) detects an image attachment.
// Provisioned now so the routing PR has a target to point at.
resource visionDeployment 'Microsoft.CognitiveServices/accounts/deployments@2024-10-01' = {
  parent: foundry
  name: visionModelDeploymentName
  sku: {
    name: 'Standard'
    capacity: visionModelCapacity
  }
  properties: {
    model: {
      format: 'OpenAI'
      name: visionModelName
      version: visionModelVersion
    }
    versionUpgradeOption: 'OnceCurrentVersionExpired'
    raiPolicyName: 'Microsoft.DefaultV2'
  }
  // ARM does not allow concurrent deployment creates against the same parent
  // account — running both in parallel reliably yields "Conflict: another
  // operation is in progress". Force serial ordering.
  dependsOn: [
    chatDeployment
  ]
}

// ============================================================================
// Outputs
// ============================================================================

output foundryAccountName string = foundry.name
output foundryEndpoint string = foundry.properties.endpoint
output chatModelDeploymentName string = chatDeployment.name
output visionModelDeploymentName string = visionDeployment.name
