#!/usr/bin/env pwsh
# ============================================================================
# RAJ Financial - Complete Environment Deployment Script
# ============================================================================
# This script deploys all Azure infrastructure AND configures Entra External ID
# app registrations to fully reproduce an environment.
#
# Usage:
#   .\deploy-environment.ps1 -Environment dev
#   .\deploy-environment.ps1 -Environment prod                 # Entra step is a dry run
#   .\deploy-environment.ps1 -Environment prod -ApplyEntra     # Entra step makes changes
#   .\deploy-environment.ps1 -Environment prod -ConfigureGitHubSignIn
#   .\deploy-environment.ps1 -Environment dev -SkipInfra  # Entra only
#   .\deploy-environment.ps1 -Environment dev -SkipEntra  # Infra only
#
# Prerequisites:
#   - Azure CLI installed and logged in (az login)
#   - Permissions to create resources in the Azure subscription
#   - Permissions to create app registrations in Entra External ID tenant
# ============================================================================

[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('dev', 'prod')]
    [string]$Environment,

    [Parameter()]
    [switch]$SkipInfra,

    [Parameter()]
    [switch]$SkipEntra,

    [Parameter()]
    [switch]$SkipSqlAccess,

    # Make the Entra app registration changes in prod. Without it they are only listed.
    [Parameter()]
    [switch]$ApplyEntra,

    # Set up GitHub sign-in (a federated credential and Application.ReadWrite.OwnedBy) for prod.
    # Dev does this without the switch.
    [Parameter()]
    [switch]$ConfigureGitHubSignIn,

    [Parameter()]
    [string]$Location = 'southcentralus'
)

$ErrorActionPreference = "Stop"
$scriptDir = $PSScriptRoot

# Runs an Azure CLI command and stops the script if it fails.
function Invoke-Az {
    $output = & az @args
    if ($LASTEXITCODE -ne 0) {
        throw "Azure CLI call failed (exit $LASTEXITCODE): az $($args[0..2] -join ' ')"
    }
    $output
}

# ============================================================================
# Configuration
# ============================================================================

# Tenant and app role identifiers come from the Bicep parameter files.
. (Join-Path $scriptDir "entra-environment.ps1")
$entra = Get-EntraEnvironment -Environment $Environment

$config = @{
    dev = @{
        SubscriptionId = "3f3156c6-94bc-4752-a9d7-0d43fe99c92a"  # Visual Studio Enterprise
        SubscriptionTenantId = "a2bc6fb5-fba9-40b4-9ecc-2acf61cae876"  # Azure subscription tenant
        ResourceGroup = "raj-financial-dev-rg"
        EntraTenantId = $entra.TenantId  # Entra External ID tenant
        EntraTenantDomain = "rajfinancialdev.onmicrosoft.com"
    }
    prod = @{
        SubscriptionId = "3f3156c6-94bc-4752-a9d7-0d43fe99c92a"  # Visual Studio Enterprise (or separate prod sub)
        SubscriptionTenantId = "a2bc6fb5-fba9-40b4-9ecc-2acf61cae876"  # Azure subscription tenant
        ResourceGroup = "raj-financial-prod-rg"
        EntraTenantId = $entra.TenantId  # Entra External ID tenant
        EntraTenantDomain = "rajfinancialprod.onmicrosoft.com"
    }
}

$envConfig = $config[$Environment]

Write-Host ""
Write-Host "╔════════════════════════════════════════════════════════════════╗" -ForegroundColor Cyan
Write-Host "║  RAJ Financial - Environment Deployment                        ║" -ForegroundColor Cyan
Write-Host "║  Environment: $Environment                                              ║" -ForegroundColor Cyan
Write-Host "╚════════════════════════════════════════════════════════════════╝" -ForegroundColor Cyan
Write-Host ""

# ============================================================================
# Pre-flight Checks
# ============================================================================

Write-Host "→ Pre-flight checks..." -ForegroundColor Yellow

# Check Azure CLI
if (-not (Get-Command az -ErrorAction SilentlyContinue)) {
    Write-Error "Azure CLI not found. Install from https://aka.ms/install-azure-cli"
    exit 1
}

# Check if logged in
$account = az account show 2>$null | ConvertFrom-Json
if (-not $account) {
    Write-Error "Not logged into Azure CLI. Run: az login"
    exit 1
}

Write-Host "  ✓ Azure CLI authenticated as: $($account.user.name)" -ForegroundColor Green

# ============================================================================
# Step 1: Deploy Azure Infrastructure
# ============================================================================

if (-not $SkipInfra) {
    Write-Host ""
    Write-Host "═══════════════════════════════════════════════════════════════" -ForegroundColor Cyan
    Write-Host "  Step 1: Deploying Azure Infrastructure" -ForegroundColor Cyan
    Write-Host "═══════════════════════════════════════════════════════════════" -ForegroundColor Cyan

    # Switch to Azure subscription (different tenant from Entra External ID)
    Write-Host "  Switching to Azure subscription..." -ForegroundColor Yellow
    az account set --subscription $envConfig.SubscriptionId 2>$null
    if ($LASTEXITCODE -ne 0) {
        Write-Host "  Logging into Azure subscription tenant..." -ForegroundColor Yellow
        Invoke-Az login --tenant $envConfig.SubscriptionTenantId --output none
        Invoke-Az account set --subscription $envConfig.SubscriptionId
    }
    # Confirm where the CLI is pointing before anything is written.
    $current = Invoke-Az account show --output json | Out-String | ConvertFrom-Json
    if ($current.id -ne $envConfig.SubscriptionId -or $current.tenantId -ne $envConfig.SubscriptionTenantId) {
        throw "The Azure CLI is on subscription '$($current.id)' in tenant '$($current.tenantId)', not '$($envConfig.SubscriptionId)' in '$($envConfig.SubscriptionTenantId)'. Nothing was deployed."
    }
    Write-Host "  ✓ Using subscription: $($envConfig.SubscriptionId)" -ForegroundColor Green

    $infraDir = Join-Path $scriptDir ".." ".." "infra"
    $paramFile = Join-Path $infraDir "parameters" "$Environment.bicepparam"
    $templateFile = Join-Path $infraDir "main.bicep"

    if (-not (Test-Path $templateFile)) {
        Write-Error "Bicep template not found: $templateFile"
        exit 1
    }

    # Fail-fast preflight for required environment-injected secrets that the
    # bicepparam files read via readEnvironmentVariable(). Without this guard
    # the deployment fails much later inside ARM/Bicep validation with a less
    # actionable error (typically @minLength on a @secure() parameter).
    $secretEnvVar = "AI_MERCHANT_HASH_SECRET_$($Environment.ToUpperInvariant())"
    $secretRaw = [System.Environment]::GetEnvironmentVariable($secretEnvVar)
    # Trim whitespace defensively — operators often paste values with a
    # trailing newline (Get-Clipboard, here-strings, copy from terminal).
    # Without trimming, ' placeholder\n' would slip past the -eq check.
    $secretValue = if ($null -eq $secretRaw) { $null } else { $secretRaw.Trim() }
    # Mirrors AiTelemetryRedactorOptions.DevPlaceholderSecret; rejecting the
    # known committed default here prevents an operator from passing it through
    # and watching the Function App crash at startup with the runtime
    # validator's "must be explicitly configured" failure.
    $devPlaceholder = "rajfin-telemetry-dev-only-do-not-use-in-prod"
    if ([string]::IsNullOrWhiteSpace($secretValue)) {
        Write-Error ("Required environment variable '$secretEnvVar' is not set (or is whitespace-only). " +
            "It supplies Ai:Telemetry:MerchantHashSecret to the Function App " +
            "(must be 32+ characters of high-entropy random material, and must NOT " +
            "equal the committed dev placeholder '$devPlaceholder'). " +
            "Generate one with a cryptographic RNG, e.g. (PowerShell):`n" +
            "  `$env:$secretEnvVar = [Convert]::ToBase64String([System.Security.Cryptography.RandomNumberGenerator]::GetBytes(48))")
        exit 1
    }
    if ($secretValue.Length -lt 32) {
        Write-Error "$secretEnvVar is set but only $($secretValue.Length) characters after trim; minimum is 32 (Bicep @minLength gate)."
        exit 1
    }
    if ($secretValue -eq $devPlaceholder) {
        Write-Error "$secretEnvVar is set to the committed dev placeholder '$devPlaceholder' (whitespace was trimmed before this check). The runtime validator (AiTelemetryRedactorOptionsValidator) rejects this in non-Development environments and the Function App will crash at startup. Generate a fresh secret with a cryptographic RNG."
        exit 1
    }
    # Re-export the trimmed value so the bicepparam readEnvironmentVariable()
    # call and the deployment see the cleaned form, not the raw whitespace-
    # wrapped original.
    [System.Environment]::SetEnvironmentVariable($secretEnvVar, $secretValue)
    Write-Host "  ✓ Required secret '$secretEnvVar' present ($($secretValue.Length) chars after trim, not the dev placeholder)" -ForegroundColor Green

    Write-Host "  Template: $templateFile" -ForegroundColor Gray
    Write-Host "  Parameters: $paramFile" -ForegroundColor Gray
    Write-Host ""

    # Deploy to existing resource group instead of subscription scope
    Write-Host "  Deploying infrastructure (this may take 10-15 minutes)..." -ForegroundColor Yellow

    $deploymentName = "rajfinancial-$Environment-$(Get-Date -Format 'yyyyMMddHHmmss')"

    # Check if resource group exists
    $rgExists = (Invoke-Az group exists --name $envConfig.ResourceGroup --subscription $envConfig.SubscriptionId | Out-String).Trim()
    if ($rgExists -notin 'true', 'false') {
        throw "Could not tell whether resource group $($envConfig.ResourceGroup) exists."
    }
    if ($rgExists -eq "false") {
        Write-Host "  Creating resource group: $($envConfig.ResourceGroup)" -ForegroundColor Yellow
        Invoke-Az group create --name $envConfig.ResourceGroup --location $Location --subscription $envConfig.SubscriptionId --output none
    }

    # Warnings and errors go to the console, so the JSON on stdout stays parseable.
    $deployment = Invoke-Az deployment sub create `
        --name $deploymentName `
        --location $Location `
        --template-file $templateFile `
        --parameters $paramFile `
        --subscription $envConfig.SubscriptionId `
        --output json

    $outputs = $deployment | ConvertFrom-Json
    Write-Host "  ✓ Infrastructure deployed successfully" -ForegroundColor Green
    Write-Host ""
    Write-Host "  Resources created:" -ForegroundColor Cyan
    Write-Host "    Resource Group: $($outputs.properties.outputs.resourceGroupName.value)" -ForegroundColor Gray
    Write-Host "    Function App: $($outputs.properties.outputs.functionAppUrl.value)" -ForegroundColor Gray
    Write-Host "    SQL Server: $($outputs.properties.outputs.sqlServerFqdn.value)" -ForegroundColor Gray
    Write-Host "    Redis: $($outputs.properties.outputs.redisHostName.value)" -ForegroundColor Gray
    Write-Host "    (SWA exists in 'rajfinancial' RG - uses preview environments)" -ForegroundColor Gray

    # Save outputs for later steps
    $infraOutputs = $outputs.properties.outputs
} else {
    Write-Host ""
    Write-Host "  ⊘ Skipping infrastructure deployment (--SkipInfra)" -ForegroundColor DarkGray
}

# ============================================================================
# Step 2: Configure SQL Database Access for Managed Identity
# ============================================================================

if (-not $SkipInfra -and -not $SkipSqlAccess) {
    Write-Host ""
    Write-Host "═══════════════════════════════════════════════════════════════" -ForegroundColor Cyan
    Write-Host "  Step 2: Configuring SQL Database Access" -ForegroundColor Cyan
    Write-Host "═══════════════════════════════════════════════════════════════" -ForegroundColor Cyan

    $sqlAccessScript = Join-Path $scriptDir "configure-sql-access.ps1"
    if (Test-Path $sqlAccessScript) {
        $global:LASTEXITCODE = 0
        & $sqlAccessScript -Environment $Environment -SubscriptionId $envConfig.SubscriptionId
        if ($LASTEXITCODE -ne 0) {
            throw "Configuring SQL database access failed."
        }
    } else {
        Write-Host "  ⚠ SQL access script not found. Run manually:" -ForegroundColor Yellow
        Write-Host "    .\configure-sql-access.ps1 -Environment $Environment" -ForegroundColor Gray
    }
}

# ============================================================================
# Step 3: Register Entra External ID Applications
# ============================================================================

if (-not $SkipEntra) {
    Write-Host ""
    Write-Host "═══════════════════════════════════════════════════════════════" -ForegroundColor Cyan
    Write-Host "  Step 3: Registering Entra External ID Applications" -ForegroundColor Cyan
    Write-Host "═══════════════════════════════════════════════════════════════" -ForegroundColor Cyan

    # Switch to Entra tenant
    Write-Host "  Switching to Entra External ID tenant..." -ForegroundColor Yellow
    az login --tenant $envConfig.EntraTenantId --allow-no-subscriptions --output none
    if ($LASTEXITCODE -ne 0) {
        Write-Error "Could not sign in to the Entra External ID tenant."
    }

    $entraScript = Join-Path $scriptDir "register-entra-apps.ps1"
    if (Test-Path $entraScript) {
        # A failure in the script stops this one too.
        & $entraScript -Environment $Environment -Apply:$ApplyEntra -AzureSubscriptionId $envConfig.SubscriptionId
    } else {
        Write-Error "Entra registration script not found: $entraScript"
        exit 1
    }

    # GitHub sign-in lets GitHub Actions jobs act in this tenant, so prod needs its own switch.
    $entraConfigFile = Join-Path $scriptDir "entra-config-$Environment.json"
    if ($Environment -eq 'prod' -and -not $ConfigureGitHubSignIn) {
        Write-Host "  ⊘ GitHub sign-in setup is off for prod (use -ConfigureGitHubSignIn)" -ForegroundColor DarkGray
    } elseif (Test-Path $entraConfigFile) {
        $entraConfig = Get-Content $entraConfigFile | ConvertFrom-Json
        $spaAppId = $entraConfig.spa.appId

        Write-Host ""
        Write-Host "  Adding GitHub OIDC federated credentials..." -ForegroundColor Yellow

        $fedCredScript = Join-Path $scriptDir ".." "add-entra-federated-credentials.ps1"
        if (Test-Path $fedCredScript) {
            $global:LASTEXITCODE = 0
            & $fedCredScript -Environment $Environment -EntraTenantId $envConfig.EntraTenantId -AppClientId $spaAppId
            if ($LASTEXITCODE -ne 0) {
                Write-Error "Adding the GitHub federated credentials failed."
            }
        }
    }
} else {
    Write-Host ""
    Write-Host "  ⊘ Skipping Entra configuration (--SkipEntra)" -ForegroundColor DarkGray
}

# ============================================================================
# Step 4: Summary
# ============================================================================

Write-Host ""
Write-Host "╔════════════════════════════════════════════════════════════════╗" -ForegroundColor Green
Write-Host "║  ✓ Deployment Complete!                                        ║" -ForegroundColor Green
Write-Host "╚════════════════════════════════════════════════════════════════╝" -ForegroundColor Green
Write-Host ""

if (-not $SkipInfra) {
    Write-Host "Azure Infrastructure:" -ForegroundColor Cyan
    Write-Host "  • Resource Group: rg-rajfinancial-$Environment" -ForegroundColor Gray
    Write-Host "  • All resources use Managed Identity (no secrets in code)" -ForegroundColor Gray
    Write-Host ""
}

if (-not $SkipEntra) {
    Write-Host "Entra External ID:" -ForegroundColor Cyan
    Write-Host "  • Tenant: $($envConfig.EntraTenantDomain)" -ForegroundColor Gray
    if ($Environment -eq 'prod' -and -not $ApplyEntra) {
        Write-Host "  • Dry run only: the app registrations were not changed (use -ApplyEntra)" -ForegroundColor Gray
    } else {
        Write-Host "  • SPA and API apps registered with roles and scopes" -ForegroundColor Gray
        Write-Host "  • Configuration saved to: scripts/infra/entra-config-$Environment.json" -ForegroundColor Gray
    }
    Write-Host ""
}

Write-Host "Next Steps:" -ForegroundColor Yellow
Write-Host "  1. Update src/Client/wwwroot/appsettings.$Environment.json" -ForegroundColor Gray
Write-Host "  2. Update src/Api/local.settings.json (or appsettings.$Environment.json)" -ForegroundColor Gray
Write-Host "  3. Grant admin consent in Entra portal for API permissions" -ForegroundColor Gray
Write-Host "  4. Add GitHub secrets for OIDC authentication" -ForegroundColor Gray
Write-Host ""
