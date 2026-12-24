#!/usr/bin/env pwsh

<#
.SYNOPSIS
    Lets one GitHub environment sign in as an existing Entra app registration, to maintain that
    app's own redirect URIs.

.DESCRIPTION
    Sets up, on the app registration given:
    - one federated credential: the 'preview' GitHub environment for dev, 'production' for prod
    - the Microsoft Graph permission Application.ReadWrite.OwnedBy
    - its service principal as an owner of the app, so that permission covers this app only

    It only adds. It stops before any change if an existing credential of that name or subject
    differs, fails on any failed Azure CLI call, and reads the result back before reporting success.
    It doesn't remove other credentials or permissions; it lists them.

.PARAMETER Environment
    dev or prod.

.PARAMETER EntraTenantId
    The tenant ID of your Entra External ID tenant.

.PARAMETER AppClientId
    The Application (Client) ID of the existing app registration (e.g., rajfinancial-spa-dev).

.EXAMPLE
    .\add-entra-federated-credentials.ps1 -Environment dev -EntraTenantId "your-tenant-id" -AppClientId "your-app-client-id"

.NOTES
    Prerequisites: Azure CLI, and rights to manage the app registration and to grant Microsoft Graph
    application permissions in the tenant.
#>

param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('dev', 'prod')]
    [string]$Environment,

    [Parameter(Mandatory = $true)]
    [string]$EntraTenantId,

    [Parameter(Mandatory = $true)]
    [string]$AppClientId,

    [Parameter()]
    [int]$VerifyDelaySeconds = 5
)

$ErrorActionPreference = "Stop"

$graphAppId = "00000003-0000-0000-c000-000000000000"
$permission = "Application.ReadWrite.OwnedBy"
$gitHubRepo = "jamesconsultingllc/rajfinancial"
# The only GitHub environment that signs in to each tenant.
$gitHubEnvironment = @{ dev = 'preview'; prod = 'production' }[$Environment]
$wanted = [ordered]@{
    name        = "github-oidc-$gitHubEnvironment"
    issuer      = "https://token.actions.githubusercontent.com"
    subject     = "repo:${gitHubRepo}:environment:$gitHubEnvironment"
    description = "GitHub Actions OIDC for the $gitHubEnvironment environment"
    audiences   = @("api://AzureADTokenExchange")
}

# Runs an Azure CLI command and stops the script if it fails.
function Invoke-Az {
    $output = & az @args
    if ($LASTEXITCODE -ne 0) {
        throw "Azure CLI call failed (exit $LASTEXITCODE): az $($args -join ' ')"
    }
    $output
}

function Invoke-AzJson {
    Invoke-Az @args | Out-String | ConvertFrom-Json
}

# Hands a request body to az in a temporary file.
function Invoke-WithBodyFile {
    param($Body, [scriptblock]$Call)

    $file = [System.IO.Path]::GetTempFileName()
    try {
        [System.IO.File]::WriteAllText($file, ($Body | ConvertTo-Json -Depth 10))
        & $Call "@$file"
    }
    finally {
        [System.IO.File]::Delete($file)
    }
}

function Find-ServicePrincipal {
    param([string]$AppId)
    @(Invoke-AzJson ad sp list --filter "appId eq '$AppId'" --output json)[0]
}

function Get-State {
    param($ServicePrincipal)
    @{
        Owners      = @(Invoke-AzJson ad app owner list --id $AppClientId --output json)
        Assignments = @(if ($ServicePrincipal) {
                (Invoke-AzJson rest --method GET --uri "https://graph.microsoft.com/v1.0/servicePrincipals/$($ServicePrincipal.id)/appRoleAssignments" --output json).value
            })
        Credentials = @(Invoke-AzJson ad app federated-credential list --id $AppClientId --output json)
    }
}

function Test-Assigned {
    param($State)
    [bool]($State.Assignments | Where-Object { $_.appRoleId -eq $roleId -and $_.resourceId -eq $graphSp.id })
}

Write-Host "Setting up GitHub sign-in for $Environment (GitHub environment '$gitHubEnvironment')..." -ForegroundColor Cyan

Invoke-Az login --tenant $EntraTenantId --allow-no-subscriptions --output none
$account = Invoke-AzJson account show --output json
if ($account.tenantId -ne $EntraTenantId) {
    throw "The Azure CLI is in tenant '$($account.tenantId)', not '$EntraTenantId'. Nothing was changed."
}

# Read everything before writing anything.
$app = Invoke-AzJson ad app show --id $AppClientId --output json
$sp = Find-ServicePrincipal $AppClientId
$graphSp = Find-ServicePrincipal $graphAppId
$roleId = ($graphSp.appRoles | Where-Object { $_.value -eq $permission }).id
if (-not $roleId) { throw "The Microsoft Graph permission $permission was not found." }
$state = Get-State $sp

$existing = $state.Credentials | Where-Object { $_.name -eq $wanted.name }
if ($existing) {
    if ($existing.issuer -cne $wanted.issuer -or $existing.subject -cne $wanted.subject -or
        (@($existing.audiences) -join ',') -cne ($wanted.audiences -join ',')) {
        throw "Federated credential '$($wanted.name)' exists with issuer '$($existing.issuer)' and subject '$($existing.subject)', not the expected ones. Nothing was changed."
    }
}
else {
    $sameSubject = $state.Credentials | Where-Object { $_.issuer -ceq $wanted.issuer -and $_.subject -ceq $wanted.subject }
    if ($sameSubject) {
        throw "Subject '$($wanted.subject)' is already used by federated credential '$($sameSubject.name)', not '$($wanted.name)'. Nothing was changed."
    }
}

if (-not $sp) {
    Write-Host "  Creating the service principal"
    $sp = Invoke-AzJson ad sp create --id $AppClientId --output json
}

if ($state.Owners.id -notcontains $sp.id) {
    Write-Host "  Making the service principal an owner of $($app.displayName)"
    Invoke-Az ad app owner add --id $AppClientId --owner-object-id $sp.id
}

$declared = $app.requiredResourceAccess | Where-Object { $_.resourceAppId -eq $graphAppId } |
    ForEach-Object { $_.resourceAccess } | Where-Object { $_.id -eq $roleId -and $_.type -eq 'Role' }
if (-not $declared) {
    Write-Host "  Requesting $permission"
    Invoke-Az ad app permission add --id $AppClientId --api $graphAppId --api-permissions "$roleId=Role" --output none
}

# Grant this one permission directly; granting consent for the app would grant everything it requests.
if (-not (Test-Assigned $state)) {
    Write-Host "  Granting $permission"
    Invoke-WithBodyFile @{ principalId = $sp.id; resourceId = $graphSp.id; appRoleId = $roleId } {
        param($body)
        $null = Invoke-Az rest --method POST --uri "https://graph.microsoft.com/v1.0/servicePrincipals/$($sp.id)/appRoleAssignments" `
            --headers Content-Type=application/json --body $body
    }
}

if (-not $existing) {
    Write-Host "  Creating federated credential $($wanted.name)"
    Invoke-WithBodyFile $wanted {
        param($body)
        Invoke-Az ad app federated-credential create --id $AppClientId --parameters $body --output none
    }
}

# Read back. Microsoft Graph is eventually consistent, so try more than once.
foreach ($attempt in 1..6) {
    $state = Get-State $sp
    $missing = @()
    if ($state.Owners.id -notcontains $sp.id) { $missing += 'app ownership' }
    if (-not (Test-Assigned $state)) { $missing += "the $permission grant" }
    if (-not ($state.Credentials | Where-Object { $_.name -eq $wanted.name -and $_.subject -ceq $wanted.subject })) {
        $missing += 'the federated credential'
    }
    if (-not $missing) { break }
    if ($attempt -lt 6) { Start-Sleep -Seconds $VerifyDelaySeconds }
}
if ($missing) { throw "These do not show when read back: $($missing -join ', ')." }

$others = @($state.Credentials | Where-Object { $_.name -ne $wanted.name })
if ($others) {
    Write-Host "Other federated credentials on this app (kept; remove them if nothing uses them):" -ForegroundColor Yellow
    $others | ForEach-Object { Write-Host "  = $($_.name): $($_.subject)" }
}
$extra = @($state.Assignments | Where-Object { $_.appRoleId -ne $roleId })
if ($extra) {
    $names = $extra | ForEach-Object { $id = $_.appRoleId; ($graphSp.appRoles | Where-Object { $_.id -eq $id }).value ?? $id }
    Write-Host "Other application permissions this identity still holds (kept): $($names -join ', ')" -ForegroundColor Yellow
}

Write-Host ""
Write-Host "Setup complete." -ForegroundColor Green
Write-Host "GitHub secrets the workflow uses (https://github.com/$gitHubRepo/settings/secrets/actions):"
Write-Host "  ENTRA_CLIENT_ID      $AppClientId"
Write-Host "  ENTRA_DEV_TENANT_ID  $EntraTenantId  (the dev tenant)"
Write-Host "  ENTRA_SPA_APP_OBJECT_ID  $($app.id)"
