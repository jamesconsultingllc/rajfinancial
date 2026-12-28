# ============================================================================
# RAJ Financial - Entra External ID App Registration Script
# ============================================================================
# This script registers the SPA (Blazor WASM) and API (Azure Functions) 
# applications in Microsoft Entra External ID.
#
# The script merges. It keeps what is already registered, adds what is missing and
# updates only the roles and scopes it defines. It never removes or disables anything,
# and lists what is live but not in its config. A role or scope that matches by value
# or by ID but not both stops it before any change. Any failed call stops it.
#
# An app is only ever found by its recorded client ID: the API app's from the parameter file,
# the SPA app's from -SpaClientId or entra-config-<env>.json. It stops if the ID and the
# name point to different apps, if an app has the name but no ID is recorded, or if another
# app holds the API identifier URI. -CreateRecordedApps allows creating a missing app.
#
# Do not edit these apps in the Entra portal while the script runs. It reads each app again
# just before changing it, but Graph has no conditional update: a change made between that
# read and the write is overwritten.
#
# Production is a dry run (reads only) unless -Apply is given. -WhatIf makes any run
# a dry run. -VerifyDelaySeconds sets the pause between read-back attempts.
#
# Prerequisites:
#   - Azure CLI installed (az --version)
#   - Microsoft Graph CLI extension (az extension add --name microsoft-graph)
#   - Logged into the correct tenant (az login --tenant <tenant-id>)
#
# Usage:
#   .\register-entra-apps.ps1 -Environment dev
#   .\register-entra-apps.ps1 -Environment prod          # dry run
#   .\register-entra-apps.ps1 -Environment prod -Apply   # make the changes
#
# Role Model:
#   - Client: Standard user who owns their data and can grant access to others
#   - Administrator: Platform staff with system-wide access
#   - Advisor: Financial advisors who manage client accounts
#
# Fine-grained access control (spouses, attorneys, CPAs viewing client data)
# is handled through DataAccessGrant entities, NOT through app roles.
# ============================================================================

[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('dev', 'prod')]
    [string]$Environment,

    [Parameter(Mandatory = $false)]
    [ValidatePattern('^[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}$')]
    [string]$SpaClientId,

    [Parameter(Mandatory = $false)]
    [switch]$CreateRecordedApps,

    [Parameter(Mandatory = $false)]
    [switch]$UpdateBicepParams,

    [Parameter(Mandatory = $false)]
    [switch]$Apply,

    [Parameter(Mandatory = $false)]
    [int]$VerifyDelaySeconds = 5
)

$ErrorActionPreference = 'Stop'
$applying = ($Environment -eq 'dev' -or $Apply) -and -not $WhatIfPreference

# ============================================================================
# Configuration
# ============================================================================

# Tenant and app role identifiers come from the Bicep parameter files.
. (Join-Path $PSScriptRoot "entra-environment.ps1")
. (Join-Path $PSScriptRoot "entra-merge.ps1")
$entra = Get-EntraEnvironment -Environment $Environment

$config = @{
    dev = @{
        TenantId = $entra.TenantId
        TenantDomain = "rajfinancialdev.onmicrosoft.com"
        SpaName = "rajfinancial-spa-dev"
        ApiName = "rajfinancial-api-dev"
        SpaRedirectUris = @(
            "https://localhost:5001/authentication/login-callback",
            "https://localhost:7001/authentication/login-callback",
            "http://localhost:5000/authentication/login-callback"
        )
        SpaLogoutUri = "https://localhost:5001/authentication/logout-callback"
        ApiAppIdUri = "api://rajfinancial-api-dev"
        UserFlowName = "SignUp_SignIn"
        RoleGuids = $entra.RoleGuids
    }
    prod = @{
        TenantId = $entra.TenantId
        TenantDomain = "rajfinancialprod.onmicrosoft.com"
        SpaName = "rajfinancial-spa"
        ApiName = "rajfinancial-api"
        SpaRedirectUris = @(
            # The web client signs in with the site origin.
            "https://app.rajfinancial.net",
            "https://app.rajfinancial.net/authentication/login-callback"
        )
        SpaLogoutUri = "https://app.rajfinancial.net/authentication/logout-callback"
        ApiAppIdUri = "api://rajfinancial-api"
        UserFlowName = "SignUp_SignIn"
        RoleGuids = $entra.RoleGuids
    }
}

$envConfig = $config[$Environment]

Write-Host "============================================" -ForegroundColor Cyan
Write-Host " RAJ Financial - Entra App Registration" -ForegroundColor Cyan
Write-Host " Environment: $Environment" -ForegroundColor Cyan
Write-Host " Tenant: $($envConfig.TenantDomain)" -ForegroundColor Cyan
Write-Host " Mode: $(if ($applying) { 'apply' } else { 'dry run (reads only)' })" -ForegroundColor Cyan
Write-Host "============================================" -ForegroundColor Cyan
Write-Host ""

# ============================================================================
# Azure CLI calls. Each one is checked: a failure stops the script.
# ============================================================================

$graph = 'https://graph.microsoft.com'
$graphAppId = '00000003-0000-0000-c000-000000000000'

function Invoke-Az {
    $output = & az @args
    if ($LASTEXITCODE -ne 0) {
        throw "Azure CLI call failed (exit $LASTEXITCODE): az $($args -join ' ')"
    }
    $output
}

function Invoke-Graph {
    param([string]$Method, [string]$Path, $Body)

    $arguments = @('rest', '--method', $Method, '--uri', "$graph/$Path", '--output', 'json')
    $file = $null
    try {
        # A file avoids shell escaping problems with az rest --body.
        if ($null -ne $Body) {
            $file = [System.IO.Path]::GetTempFileName()
            [System.IO.File]::WriteAllText($file, ($Body | ConvertTo-Json -Depth 20))
            $arguments += @('--headers', 'Content-Type=application/json', '--body', "@$file")
        }
        $output = Invoke-Az @arguments | Out-String
        if ($output.Trim()) { $output | ConvertFrom-Json -AsHashtable }
    }
    finally {
        if ($file) { [System.IO.File]::Delete($file) }
    }
}

function Get-Applications {
    param([string]$Filter)
    @((Invoke-Graph GET "v1.0/applications?`$filter=$Filter").value)
}

# The app to change: the one with the recorded client ID. A name alone never picks an app,
# because anyone allowed to register apps can give one the same name.
function Resolve-Application {
    param([string]$Name, [string]$RecordedId)

    $byId = if ($RecordedId) { @(Get-Applications "appId eq '$RecordedId'")[0] }
    $byName = @(Get-Applications "displayName eq '$Name'")
    $others = @($byName | Where-Object { $_.appId -ne $RecordedId })
    $parameter = if ($Name -eq $envConfig.SpaName) { ' -SpaClientId' } else { ' its client ID in the parameter file' }
    $conflict = if ($RecordedId -and $others) {
        "The app named '$Name' has client ID $($others.appId -join ', '), not the recorded $RecordedId."
    }
    elseif ($RecordedId -and -not $byId -and -not $CreateRecordedApps) {
        "No app has the recorded client ID $RecordedId of '$Name'. Use -CreateRecordedApps to create a new one."
    }
    elseif (-not $RecordedId -and $byName) {
        "No client ID is recorded for '$Name', but an app has that name (client ID $($byName.appId -join ', ')). If it is ours, give$parameter."
    }
    elseif (-not $RecordedId -and -not $CreateRecordedApps) {
        "No client ID is recorded for '$Name'. Use -CreateRecordedApps to create the app."
    }
    @{ App = $byId; Conflict = $conflict }
}

function Find-ServicePrincipal {
    param([string]$AppId)
    if ($AppId) { @((Invoke-Graph GET "v1.0/servicePrincipals?`$filter=appId eq '$AppId'").value)[0] }
}

function Test-Linked {
    param([string]$FlowId, [string]$AppId)
    $linked = Invoke-Graph GET "beta/identity/authenticationEventsFlows/$FlowId/conditions/applications/includeApplications"
    [bool](@($linked.value) | Where-Object { $_.appId -eq $AppId })
}

# Admin consent for all users. An existing grant keeps its scopes and gets the missing ones.
function Get-MissingGrant {
    param($SpaSp, $ApiSp, $GraphSp)

    $grants = @(
        @{ Name = 'SPA to Graph'; Client = $SpaSp; Resource = $GraphSp; Scope = 'openid profile email offline_access' },
        @{ Name = 'SPA to API'; Client = $SpaSp; Resource = $ApiSp; Scope = 'user_impersonation' },
        @{ Name = 'API to Graph'; Client = $ApiSp; Resource = $GraphSp; Scope = 'User.Read' }
    )
    foreach ($grant in $grants) {
        if ($grant.Client -and $grant.Resource) {
            $existing = @((Invoke-Graph GET "v1.0/oauth2PermissionGrants?`$filter=clientId eq '$($grant.Client.id)' and resourceId eq '$($grant.Resource.id)' and consentType eq 'AllPrincipals'").value)
            if ($existing.Count -gt 0) {
                $have = @("$($existing[0].scope)" -split ' ' | Where-Object { $_ })
                $missing = @($grant.Scope -split ' ' | Where-Object { $have -notcontains $_ })
                if ($missing) {
                    $grant.Id = $existing[0].id
                    $grant.Adds = $missing -join ' '
                    $grant.Scope = @($have + $missing) -join ' '
                    $grant
                }
                continue
            }
        }
        $grant
    }
}

# Define stable scope GUIDs (same across re-runs, different per environment)
# These are derived deterministically so they're stable
$scopeGuids = @{
    dev = @{
        user_impersonation = "e1d2c3b4-a5f6-4789-8901-234567890abc"
        Accounts_Read = "f2e3d4c5-b6a7-4890-9012-345678901bcd"
        Accounts_ReadWrite = "a3b4c5d6-c7d8-4901-0123-456789012cde"
    }
    prod = @{
        user_impersonation = "11111111-2222-3333-4444-555566667777"
        Accounts_Read = "22222222-3333-4444-5555-666677778888"
        Accounts_ReadWrite = "33333333-4444-5555-6666-777788889999"
    }
}

$envScopeGuids = $scopeGuids[$Environment]

# Define API permissions (scopes) that the API will expose
$apiOAuth2PermissionScopes = @(
    @{
        adminConsentDescription = "Allows the app to access RAJ Financial API on behalf of the signed-in user"
        adminConsentDisplayName = "Access RAJ Financial API"
        id = $envScopeGuids.user_impersonation
        isEnabled = $true
        type = "User"
        userConsentDescription = "Allow the application to access RAJ Financial API on your behalf"
        userConsentDisplayName = "Access RAJ Financial API"
        value = "user_impersonation"
    },
    @{
        adminConsentDescription = "Allows the app to read financial accounts"
        adminConsentDisplayName = "Read Accounts"
        id = $envScopeGuids.Accounts_Read
        isEnabled = $true
        type = "User"
        userConsentDescription = "Allow the application to read your financial accounts"
        userConsentDisplayName = "Read your accounts"
        value = "Accounts.Read"
    },
    @{
        adminConsentDescription = "Allows the app to read and write financial accounts"
        adminConsentDisplayName = "Read and Write Accounts"
        id = $envScopeGuids.Accounts_ReadWrite
        isEnabled = $true
        type = "User"
        userConsentDescription = "Allow the application to read and modify your financial accounts"
        userConsentDisplayName = "Manage your accounts"
        value = "Accounts.ReadWrite"
    }
)

# Define App Roles
# NOTE: These GUIDs MUST match the values in appsettings.json and local.settings.json
#   - Client: Standard user who owns their data
#   - Administrator: Platform staff with system-wide access
#   - Advisor: Financial advisors who manage client accounts
# Fine-grained access (spouses, attorneys, CPAs) is handled via DataAccessGrant entities
$apiAppRoles = @(
    @{
        allowedMemberTypes = @("User")
        description = "Standard user who owns their financial data and can grant access to others (spouses, CPAs, attorneys, etc.)"
        displayName = "Client"
        id = $envConfig.RoleGuids.Client
        isEnabled = $true
        value = "Client"
    },
    @{
        allowedMemberTypes = @("User")
        description = "Platform administrator with system-wide access for user management and support"
        displayName = "Administrator"
        id = $envConfig.RoleGuids.Administrator
        isEnabled = $true
        value = "Administrator"
    },
    @{
        allowedMemberTypes = @("User")
        description = "Financial advisors who manage client accounts and portfolios"
        displayName = "Advisor"
        id = $envConfig.RoleGuids.Advisor
        isEnabled = $true
        value = "Advisor"
    }
)


$apiWanted = @{
    AppRoles       = $apiAppRoles
    Scopes         = $apiOAuth2PermissionScopes
    IdentifierUris = @($envConfig.ApiAppIdUri)
}

function Get-SpaWanted {
    param([string]$ApiAppId)
    @{
        RedirectUris   = $envConfig.SpaRedirectUris
        ResourceAccess = @(
            @{
                resourceAppId  = $ApiAppId
                resourceAccess = @(@{ id = $envScopeGuids.user_impersonation; type = 'Scope' })
            },
            @{
                # Microsoft Graph: openid, profile, email, offline_access
                resourceAppId  = $graphAppId
                resourceAccess = @(
                    @{ id = '37f7f235-527c-4136-accd-4a02d197296e'; type = 'Scope' },
                    @{ id = '14dad69e-099b-42c9-810b-d002981feec1'; type = 'Scope' },
                    @{ id = '64a6cdd6-aab1-4aaf-94b8-3cc8405e90d0'; type = 'Scope' },
                    @{ id = '7427e0e9-2fba-42fe-b0c0-848c9e6a8182'; type = 'Scope' }
                )
            }
        )
    }
}

# ============================================================================
# Read the current state and plan. Nothing is written before the plan is complete.
# ============================================================================

$account = Invoke-Az account show --output json | Out-String | ConvertFrom-Json
if ($account.tenantId -ne $envConfig.TenantId) {
    Write-Host "Switching to tenant: $($envConfig.TenantId)" -ForegroundColor Yellow
    Invoke-Az login --tenant $envConfig.TenantId --allow-no-subscriptions --output none
    $account = Invoke-Az account show --output json | Out-String | ConvertFrom-Json
    if ($account.tenantId -ne $envConfig.TenantId) {
        throw "The Azure CLI is in tenant '$($account.tenantId)', not '$($envConfig.TenantId)'. Nothing was changed."
    }
}

$configPath = Join-Path $PSScriptRoot "entra-config-$Environment.json"
$recordedSpaId = $SpaClientId
if (-not $recordedSpaId -and (Test-Path $configPath)) {
    $recordedSpaId = (Get-Content -Raw $configPath | ConvertFrom-Json).spa.appId
}
$apiFound = Resolve-Application $envConfig.ApiName $entra.ApiClientId
$spaFound = Resolve-Application $envConfig.SpaName $recordedSpaId
$apiApp = $apiFound.App
$spaApp = $spaFound.App
$uriHolders = @(Get-Applications "identifierUris/any(u:u eq '$($envConfig.ApiAppIdUri)')" |
        Where-Object { $_.id -ne $apiApp.id })
$apiSp = Find-ServicePrincipal $apiApp.appId
$spaSp = Find-ServicePrincipal $spaApp.appId
$graphSp = Find-ServicePrincipal $graphAppId
if (-not $graphSp) { throw 'The Microsoft Graph service principal was not found.' }
$flow = @((Invoke-Graph GET 'beta/identity/authenticationEventsFlows').value) |
    Where-Object { $_.displayName -eq $envConfig.UserFlowName }
$linked = $flow -and $spaApp -and (Test-Linked $flow.id $spaApp.appId)

$apiChange = Get-EntraApiAppChange -Current $apiApp -Wanted $apiWanted
$spaChange = Get-EntraSpaAppChange -Current $spaApp -Wanted (Get-SpaWanted ($apiApp.appId ?? '<new API app>'))

$conflicts = @($apiFound.Conflict, $spaFound.Conflict | Where-Object { $_ }) + @($apiChange.Conflicts)
if ($uriHolders) {
    $conflicts += "$($envConfig.ApiAppIdUri) is already the identifier URI of $(($uriHolders | ForEach-Object { "'$($_.displayName)' ($($_.appId))" }) -join ', ')."
}
if ($conflicts) {
    $conflicts | ForEach-Object { Write-Host "  Conflict: $_" -ForegroundColor Red }
    throw "Stopped before changing anything: $($conflicts -join ' ')"
}

$plan = @()
if (-not $apiApp) { $plan += "create API app $($envConfig.ApiName)" }
$plan += @($apiChange.Lines | ForEach-Object { "API app: $_" })
if (-not $apiSp) { $plan += 'create the API service principal' }
if (-not $spaApp) { $plan += "create SPA app $($envConfig.SpaName)" }
$plan += @($spaChange.Lines | ForEach-Object { "SPA app: $_" })
if (-not $spaSp) { $plan += 'create the SPA service principal' }
if ($flow -and -not $linked) { $plan += "link the SPA app to user flow $($envConfig.UserFlowName)" }
$plan += @(Get-MissingGrant $spaSp $apiSp $graphSp | ForEach-Object {
        if ($_.Id) { "add to the admin consent, $($_.Name): $($_.Adds)" } else { "grant admin consent, $($_.Name): $($_.Scope)" }
    })

foreach ($found in $apiApp, $spaApp | Where-Object { $_ }) {
    Write-Host "Matched app: '$($found.displayName)' ($($found.appId))"
}
Write-Host "Planned changes:" -ForegroundColor Yellow
if (-not $plan) { Write-Host "  none" }
$plan | ForEach-Object { Write-Host "  + $_" }
$unmanaged = @($apiChange.Unmanaged | ForEach-Object { "API app: $_" }) + @($spaChange.Unmanaged | ForEach-Object { "SPA app: $_" })
if ($unmanaged) {
    Write-Host "Live but not in the config (kept as is):" -ForegroundColor Yellow
    $unmanaged | ForEach-Object { Write-Host "  = $_" }
}
$noFlow = "User flow '$($envConfig.UserFlowName)' was not found. Sign-in will not work until the SPA app is linked to it: create it in the Entra portal, then run this script again."
if (-not $flow) { Write-Warning $noFlow }
Write-Host ""

if (-not $applying) {
    Write-Host "Dry run: nothing was changed.$(if (-not $Apply -and -not $WhatIfPreference) { ' Run again with -Apply to make these changes.' })" -ForegroundColor Cyan
    return
}

# ============================================================================
# Apply
# ============================================================================

function Write-Graph {
    param([string]$Action, [string]$Method, [string]$Path, $Body)
    if ($PSCmdlet.ShouldProcess($envConfig.TenantDomain, $Action)) {
        Write-Host "  $Action"
        Invoke-Graph $Method $Path $Body
    }
}

# Brings one app registration up to date, creating it first if needed. It is read again just
# before the change, so the change is worked out from what is there now. Returns that reading.
function Update-Application {
    param($App, [string]$Name, [scriptblock]$GetChange)

    if (-not $App) {
        $body = (& $GetChange $null).Patch
        # The identifier URI is set once the app exists.
        $body.Remove('identifierUris')
        $body.displayName = $Name
        $body.signInAudience = 'AzureADMyOrg'
        $App = Write-Graph "create app $Name" POST 'v1.0/applications' $body
        if (-not $App.id) { throw "The app registration '$Name' was not created." }
        # Shown at once: if a later step fails, the next run needs this ID.
        Write-Host "  Created '$Name' with client ID $($App.appId)"
    }
    $App = Invoke-Graph GET "v1.0/applications/$($App.id)"
    $change = & $GetChange $App
    if ($change.Conflicts) {
        throw "Stopped: '$Name' changed since it was planned, and was not updated: $($change.Conflicts -join ' ')"
    }
    if ($change.Patch.Count -gt 0) {
        Write-Graph "update app $Name ($($change.Patch.Keys -join ', '))" PATCH "v1.0/applications/$($App.id)" $change.Patch
    }
    $App
}

function New-ServicePrincipal {
    param([string]$AppId)
    $created = Write-Graph "create service principal for $AppId" POST 'v1.0/servicePrincipals' @{ appId = $AppId }
    if (-not $created.id) { throw "No service principal was created for $AppId." }
    $created
}

$getApiChange = { param($app) Get-EntraApiAppChange -Current $app -Wanted $apiWanted }
$apiApp = Update-Application $apiApp $envConfig.ApiName $getApiChange
if (-not $apiSp) { $apiSp = New-ServicePrincipal $apiApp.appId }

$getSpaChange = { param($app) Get-EntraSpaAppChange -Current $app -Wanted (Get-SpaWanted $apiApp.appId) }
$spaApp = Update-Application $spaApp $envConfig.SpaName $getSpaChange
if (-not $spaSp) { $spaSp = New-ServicePrincipal $spaApp.appId }

if ($flow -and -not $linked) {
    $null = Write-Graph "link the SPA app to user flow $($envConfig.UserFlowName)" POST `
        "beta/identity/authenticationEventsFlows/$($flow.id)/conditions/applications/includeApplications" `
        @{ '@odata.type' = '#microsoft.graph.authenticationConditionApplication'; appId = $spaApp.appId }
}

foreach ($grant in @(Get-MissingGrant $spaSp $apiSp $graphSp)) {
    if ($grant.Id) {
        $null = Write-Graph "add to the admin consent, $($grant.Name): $($grant.Adds)" PATCH `
            "v1.0/oauth2PermissionGrants/$($grant.Id)" @{ scope = $grant.Scope }
    }
    else {
        $null = Write-Graph "grant admin consent, $($grant.Name): $($grant.Scope)" POST 'v1.0/oauth2PermissionGrants' @{
            clientId = $grant.Client.id; consentType = 'AllPrincipals'; resourceId = $grant.Resource.id; scope = $grant.Scope
        }
    }
}

# ============================================================================
# Read back. Microsoft Graph is eventually consistent, so try more than once.
# ============================================================================

foreach ($attempt in 1..6) {
    $apiNow = Invoke-Graph GET "v1.0/applications/$($apiApp.id)"
    $spaNow = Invoke-Graph GET "v1.0/applications/$($spaApp.id)"
    $apiLeft = & $getApiChange $apiNow
    $spaLeft = & $getSpaChange $spaNow
    # A conflict is not a change line, but the app is not as wanted either.
    $pending = @($apiLeft.Lines) + @($apiLeft.Conflicts) + @($spaLeft.Lines) + @($spaLeft.Conflicts) +
        @(Get-EntraLostEntry $apiApp $apiNow 'API app') + @(Get-EntraLostEntry $spaApp $spaNow 'SPA app')
    if ($flow -and -not (Test-Linked $flow.id $spaApp.appId)) { $pending += 'user flow link' }
    $pending += @(Get-MissingGrant $spaSp $apiSp $graphSp | ForEach-Object { "admin consent, $($_.Name)" })
    if (-not $pending) { break }
    if ($attempt -lt 6) { Start-Sleep -Seconds $VerifyDelaySeconds }
}
if ($pending) { throw "These changes do not show when read back: $($pending -join '; ')." }

$apiIdentifierUri = $envConfig.ApiAppIdUri
$servicePrincipalId = $apiSp.id

# ============================================================================
# Generate Configuration Files
# ============================================================================

Write-Host "Generating configuration snippets..." -ForegroundColor Yellow
Write-Host ""

$clientConfig = @"
// src/Client/wwwroot/appsettings.$Environment.json
{
  "AzureAd": {
    "Authority": "https://$($envConfig.TenantDomain.Replace('.onmicrosoft.com', '')).ciamlogin.com/",
    "ClientId": "$($spaApp.appId)",
    "ValidateAuthority": true
  },
  "ApiScopes": {
    "Default": "$apiIdentifierUri/user_impersonation"
  },
  "ApiBaseUrl": "https://localhost:7071/api"
}
"@

$apiConfig = @"
// src/Api/appsettings.$Environment.json
{
  "AzureAdB2C": {
    "Instance": "https://$($envConfig.TenantDomain.Replace('.onmicrosoft.com', '')).ciamlogin.com/",
    "Domain": "$($envConfig.TenantDomain)",
    "TenantId": "$($envConfig.TenantId)",
    "ClientId": "$($apiApp.appId)",
    "Scopes": "openid profile email offline_access"
  },
  "AppRoles": {
    "Client": "$($envConfig.RoleGuids.Client)",
    "Administrator": "$($envConfig.RoleGuids.Administrator)",
    "Advisor": "$($envConfig.RoleGuids.Advisor)"
  },
  "EntraExternalId": {
    "ServicePrincipalId": "<service-principal-id-from-above>"
  }
}
"@

Write-Host "Client Configuration:" -ForegroundColor Cyan
Write-Host $clientConfig
Write-Host ""
Write-Host "API Configuration:" -ForegroundColor Cyan
Write-Host $apiConfig
Write-Host ""

# Save to output file
$outputPath = Join-Path $PSScriptRoot "entra-config-$Environment.json"
$output = [ordered]@{
    environment = $Environment
    tenantId = $envConfig.TenantId
    tenantDomain = $envConfig.TenantDomain
    api = @{
        displayName = $envConfig.ApiName
        appId = $apiApp.appId
        objectId = $apiApp.id
        identifierUri = $apiIdentifierUri
        roles = @{
            Client = $envConfig.RoleGuids.Client
            Administrator = $envConfig.RoleGuids.Administrator
            Advisor = $envConfig.RoleGuids.Advisor
        }
    }
    spa = @{
        displayName = $envConfig.SpaName
        appId = $spaApp.appId
        objectId = $spaApp.id
    }
} | ConvertTo-Json -Depth 5

$output | Out-File -FilePath $outputPath -Encoding utf8
Write-Host "Configuration saved to: $outputPath" -ForegroundColor Green
Write-Host ""

# ============================================================================
# Update Bicep Parameter Files (optional)
# ============================================================================

if ($UpdateBicepParams) {
    Write-Host "Updating Bicep parameter files..." -ForegroundColor Yellow

    $bicepParamPath = Join-Path $PSScriptRoot "..\..\infra\parameters\$Environment.bicepparam"

    if (Test-Path $bicepParamPath) {
        $content = Get-Content $bicepParamPath -Raw

        # Update the parameters
        $content = $content -replace "param entraExternalIdClientId = '[^']*'", "param entraExternalIdClientId = '$($apiApp.appId)'"

        $content | Out-File -FilePath $bicepParamPath -Encoding utf8 -NoNewline
        Write-Host "Updated: $bicepParamPath" -ForegroundColor Green
    } else {
        Write-Warning "Bicep parameter file not found: $bicepParamPath"
    }

    Write-Host ""
} else {
    Write-Host "Skipping Bicep parameter update (use -UpdateBicepParams to enable)" -ForegroundColor Yellow
    Write-Host ""
}

# ============================================================================
# Summary & Next Steps
# ============================================================================

if (-not $flow) { throw $noFlow }

Write-Host "============================================" -ForegroundColor Green
Write-Host " Registration Complete!" -ForegroundColor Green
Write-Host "============================================" -ForegroundColor Green
Write-Host ""
Write-Host "Registered Applications:" -ForegroundColor Cyan
Write-Host "  API App ID:           $($apiApp.appId)"
Write-Host "  API Object ID:        $($apiApp.id)"
Write-Host "  Service Principal ID: $servicePrincipalId"
Write-Host "  SPA App ID:           $($spaApp.appId)"
Write-Host ""

Write-Host "============================================" -ForegroundColor Yellow
Write-Host " Next Steps" -ForegroundColor Yellow
Write-Host "============================================" -ForegroundColor Yellow
Write-Host ""
Write-Host "1. Deploy infrastructure (if not already done):" -ForegroundColor White
Write-Host "   az deployment sub create --location southcentralus --template-file infra/main.bicep --parameters infra/parameters/$Environment.bicepparam" -ForegroundColor Cyan
Write-Host ""
Write-Host "2. Deploy the Function App:" -ForegroundColor White
Write-Host "   Push to the '$( if ($Environment -eq 'dev') { 'develop' } else { 'main' })' branch or run the GitHub Action manually" -ForegroundColor Cyan
Write-Host ""
Write-Host "Note: Admin consent has been granted." -ForegroundColor Green
Write-Host ""
Write-Host "App Roles:" -ForegroundColor Yellow
Write-Host "  - Client: Standard users who own their financial data"
Write-Host "  - Administrator: Platform staff with system-wide access"
Write-Host "  - Advisor: Financial advisors who manage client accounts"
Write-Host ""
Write-Host "Note: Fine-grained access (spouses, CPAs, attorneys) is handled"
Write-Host "through DataAccessGrant entities, NOT through app roles."
Write-Host ""

