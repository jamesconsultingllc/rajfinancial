#requires -Version 7.0
<#
.SYNOPSIS
    Remove the stale Foundry-account role assignment created by the pre-PR-#136
    revision of infra/modules/identity.bicep, leaving only the least-privilege
    "Cognitive Services OpenAI User" data-plane grant.

.DESCRIPTION
    The pre-PR-#136 identity.bicep declared:

        var cognitiveServicesUserRoleId = 'a64f4f43-9dbe-48f5-b3f7-7e22a5e34d50'

    and assigned that role-ID to the Function App MI on the Foundry account.
    The GUID was labeled "Cognitive Services User" in the source but does NOT
    match the real "Cognitive Services User" role
    (a97b65f3-24c7-4388-baec-2e87135dc908) — the actual Azure REST API
    returns RoleDefinitionDoesNotExist for a64f4f43-… on at least some
    tenants/subscriptions, which is the original symptom that PR #136 fixes.

    Whether the GUID resolved to a real (but mis-labeled) role on the
    deployed tenant or to nothing at all, the role-ASSIGNMENT resource was
    still created with that role-definition-ID. PR #136 switches to
    "Cognitive Services OpenAI User" (5e0bd9bd-…); because deployments run
    in Incremental mode and the role-assignment NAME is
    guid(foundry.id, principalId, roleId), the new name differs from the
    old one and Incremental cannot prune the old assignment automatically.

    This script deletes any assignment on the Foundry account whose
    roleDefinitionId is the stale GUID a64f4f43-…, scoped to the Function
    App MI. It does NOT rely on the role NAME (which is unreliable for a
    GUID that may not resolve). Idempotent — succeeds with no action on
    environments that never had the stale assignment.

.PARAMETER Environment
    Target environment: 'dev' or 'prod'. Resource group is resolved as
    raj-financial-<Environment>-rg to match infra/parameters/<env>.bicepparam
    and scripts/infra/deploy-environment.ps1.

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

# Resource-group naming convention is raj-financial-<env>-rg
# (see infra/parameters/<env>.bicepparam:9 and
# scripts/infra/deploy-environment.ps1:50-61). Foundry account and
# Function App names follow the cog-/func- prefix convention.
$resourceGroup     = "raj-financial-$Environment-rg"
$foundryAccount    = "cog-rajfinancial-$Environment"
$functionAppName   = "func-rajfinancial-$Environment"
# The stale role-DEFINITION-ID from the pre-PR-#136 identity.bicep.
# Delete by GUID rather than name — the GUID is the only stable identifier
# and the role NAME on this GUID is unreliable (see .DESCRIPTION).
$staleRoleId       = 'a64f4f43-9dbe-48f5-b3f7-7e22a5e34d50'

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
    Write-Warning "Foundry account '$foundryAccount' not found in '$resourceGroup' — nothing to clean up."
    exit 0
}

Write-Host "Checking for stale role assignment (roleDefinitionId ends with $staleRoleId)..."
# `az role assignment list --role <guid>` resolves the GUID to a role
# definition first and then filters; if the GUID is invalid we'd get an
# empty result regardless. Filter client-side on the returned
# roleDefinitionId to avoid that ambiguity.
$assignments = az role assignment list `
    --assignee $principalId `
    --scope $foundryScope `
    --query "[?ends_with(roleDefinitionId, '/$staleRoleId')].{id:id, name:name}" `
    --output json 2>$null `
    | ConvertFrom-Json

if (-not $assignments -or $assignments.Count -eq 0) {
    Write-Host "✅ No stale assignment for role-ID $staleRoleId present — nothing to do."
    exit 0
}

foreach ($a in $assignments) {
    Write-Host "Removing stale role assignment $($a.id)..."
    az role assignment delete --ids $a.id
}

Write-Host "✅ Cleanup complete. Only 'Cognitive Services OpenAI User' (5e0bd9bd-…) should remain."

