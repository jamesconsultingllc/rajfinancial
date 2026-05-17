#requires -Version 7.0
<#
.SYNOPSIS
    Remove the stale broad "Cognitive Services User" role assignment on the
    Foundry account, if present, leaving only the least-privilege
    "Cognitive Services OpenAI User" data-plane grant.

.DESCRIPTION
    Earlier revisions of infra/modules/identity.bicep assigned the broader
    "Cognitive Services User" role (a64f4f43-9dbe-48f5-b3f7-7e22a5e34d50)
    instead of the data-plane "Cognitive Services OpenAI User" role
    (5e0bd9bd-7b93-4f28-af87-19fc36ad61bd). Because Azure deployments run in
    Incremental mode, the stale assignment is not removed by re-running the
    template. This script deletes it explicitly.

    Idempotent — succeeds with no action on environments that never had the
    old assignment.

.PARAMETER Environment
    Target environment: 'dev' or 'prod'. Used to resolve the resource group
    and Function App principal via the same convention as
    deploy-environment.ps1.

.EXAMPLE
    pwsh scripts/infra/cleanup-stale-foundry-role.ps1 -Environment dev
#>

[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('dev', 'prod')]
    [string]$Environment
)

$ErrorActionPreference = 'Stop'

$resourceGroup     = "rg-rajfinancial-$Environment"
$foundryAccount    = "cog-rajfinancial-$Environment"
$functionAppName   = "func-rajfinancial-$Environment"
$staleRoleName     = 'Cognitive Services User'  # a64f4f43-9dbe-48f5-b3f7-7e22a5e34d50

Write-Host "Resolving Function App principal for '$functionAppName' in '$resourceGroup'..."
$principalId = az functionapp identity show `
    --name $functionAppName `
    --resource-group $resourceGroup `
    --query principalId `
    --output tsv 2>$null

if (-not $principalId) {
    Write-Warning "Function App '$functionAppName' not found or has no managed identity — nothing to clean up."
    exit 0
}

$foundryScope = az cognitiveservices account show `
    --name $foundryAccount `
    --resource-group $resourceGroup `
    --query id `
    --output tsv 2>$null

if (-not $foundryScope) {
    Write-Warning "Foundry account '$foundryAccount' not found — nothing to clean up."
    exit 0
}

Write-Host "Checking for stale '$staleRoleName' role assignment..."
$existing = az role assignment list `
    --assignee $principalId `
    --role $staleRoleName `
    --scope $foundryScope `
    --query '[].id' `
    --output tsv 2>$null

if (-not $existing) {
    Write-Host "✅ No stale '$staleRoleName' assignment present — nothing to do."
    exit 0
}

Write-Host "Removing stale '$staleRoleName' assignment ($existing)..."
az role assignment delete `
    --assignee $principalId `
    --role $staleRoleName `
    --scope $foundryScope

Write-Host "✅ Stale role assignment removed. Only 'Cognitive Services OpenAI User' should remain."
