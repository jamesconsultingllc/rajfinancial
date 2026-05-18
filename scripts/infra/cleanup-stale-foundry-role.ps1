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

    If the GUID resolved to a real (but mis-labeled) role on the deployed
    tenant, the role-ASSIGNMENT resource was created and is now an
    over-privileged or wrongly-named grant that needs cleanup. If the GUID
    resolved to nothing (ARM returns RoleDefinitionDoesNotExist), no
    assignment was created in the first place — in that case the deployment
    failed loudly and this script will simply find nothing to delete (which
    is the correct, idempotent behavior). Either way, PR #136 switches to
    "Cognitive Services OpenAI User" (5e0bd9bd-…); because deployments run
    in Incremental mode and the role-assignment NAME is
    guid(foundry.id, principalId, roleId), the new name differs from any
    old one and Incremental cannot prune the old assignment automatically.

    This script deletes any assignment on the Foundry account whose
    roleDefinitionId ends in the stale GUID a64f4f43-…, scoped to the
    Function App MI. It does NOT rely on the role NAME (which is
    unreliable for a GUID that may not resolve). Idempotent — succeeds
    with no action on environments that never had the stale assignment
    (whether because the role-ID was always unresolvable there, or because
    the environment was provisioned after PR #136 merged).

    SAFETY: by default, the script REFUSES to delete the stale assignment
    unless the replacement 'Cognitive Services OpenAI User' (5e0bd9bd-…)
    assignment is already present on the same principal/scope. This
    prevents an operator from running this script before the new Bicep
    deployment has applied/propagated, which would leave the Function App
    with no working Foundry access. Pass -Force to override this safety
    check (only do so after verifying the new role assignment exists, or
    when removing the stale grant from an environment being decommissioned).

    All `az` CLI calls fail-fast on a non-zero exit code; auth/RBAC/query
    failures surface as terminating errors instead of being silently
    swallowed as 'resource not found'.

.PARAMETER Environment
    Target environment: 'dev' or 'prod'. Resource group is resolved as
    raj-financial-<Environment>-rg to match infra/parameters/<env>.bicepparam
    and scripts/infra/deploy-environment.ps1.

.PARAMETER SubscriptionId
    Azure subscription ID containing the target environment. REQUIRED.
    The script calls `az account set --subscription <id>` before any
    lookups so that an operator who happens to be logged in to the wrong
    subscription cannot get a false-success "nothing to clean up" result
    while the stale role assignment lingers in the intended environment.

.PARAMETER Force
    Bypass the precheck that requires the replacement
    'Cognitive Services OpenAI User' role assignment to be present before
    deletion. Use with caution — running -Force before the new Bicep
    deployment has applied will leave the Function App without keyless
    Foundry inference access.

.PARAMETER AllowMissing
    Treat a missing Function App or missing Foundry account as a clean
    "nothing to do" exit (return 0) instead of a terminating error. By
    default the script fails LOUDLY when expected resources are absent,
    because the most likely cause is a wrong-subscription / wrong-tenant
    operator mistake — silently exit-0'ing on those would leave the stale
    role assignment lingering in the intended environment. Use this
    switch only when intentionally cleaning a decommissioned environment.

.EXAMPLE
    # Safe default for dev:
    pwsh scripts/infra/cleanup-stale-foundry-role.ps1 -Environment dev `
        -SubscriptionId 00000000-0000-0000-0000-000000000000

.EXAMPLE
    # Safe default for PROD — same shape as dev. The script's built-in
    # precheck refuses to delete the stale assignment unless the
    # replacement 'Cognitive Services OpenAI User' role is already
    # present, so this CANNOT leave prod without Foundry access:
    pwsh scripts/infra/cleanup-stale-foundry-role.ps1 -Environment prod `
        -SubscriptionId 00000000-0000-0000-0000-000000000000

.EXAMPLE
    # DECOMMISSIONING ONLY — bypasses the replacement-role precheck.
    # Use this only when the Function App is being torn down (the
    # missing-replacement-role guard becomes irrelevant because nothing
    # needs Foundry access anymore). Do NOT copy this for routine prod
    # cleanup — the safe default above (no -Force) is correct for that.
    pwsh scripts/infra/cleanup-stale-foundry-role.ps1 -Environment prod `
        -SubscriptionId 00000000-0000-0000-0000-000000000000 -Force

.EXAMPLE
    # Clean a fully decommissioned environment (resources already deleted):
    pwsh scripts/infra/cleanup-stale-foundry-role.ps1 -Environment dev `
        -SubscriptionId 00000000-0000-0000-0000-000000000000 -AllowMissing
#>

[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('dev', 'prod')]
    [string]$Environment,

    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$')]
    [string]$SubscriptionId,

    [switch]$Force,

    [switch]$AllowMissing
)

$ErrorActionPreference = 'Stop'

# Switch to the requested subscription FIRST, before any resource lookup.
# A wrong-subscription mistake would otherwise make every `az ... show`
# return ResourceNotFound (exit 3) and the script would exit 0 reporting
# "nothing to clean up" while the stale assignment lingered in the real
# environment. Setting the subscription explicitly + showing the resolved
# subscription name gives the operator a chance to abort visually too.
Write-Host "Switching active subscription to $SubscriptionId..."
& az account set --subscription $SubscriptionId 2>&1 | Out-Null
if ($LASTEXITCODE -ne 0) {
    throw "Failed to set subscription $SubscriptionId (az exit $LASTEXITCODE). Verify the ID and that you have access (az login + az account list)."
}
$subName = & az account show --query name --output tsv 2>$null
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($subName)) {
    throw "Failed to read current subscription after 'az account set'. Re-run 'az login' and retry."
}
Write-Host "  Active subscription: $subName ($SubscriptionId)"

# Helper: invoke `az` and fail the script on a non-zero exit. Native
# binaries do not trigger $ErrorActionPreference='Stop'; we must check
# $LASTEXITCODE explicitly. Stderr is propagated to the host so callers
# see real CLI errors instead of silent no-ops.
function Invoke-Az {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [string[]]$Args,
        [string]$ErrorContext = 'az command failed'
    )
    $output = & az @Args 2>&1
    if ($LASTEXITCODE -ne 0) {
        throw "$ErrorContext (az exit $LASTEXITCODE): $output"
    }
    return $output
}

# Helper: like Invoke-Az but tolerant of a "resource not found" 3-exit
# from `az ... show`. Returns $null on 3 and rethrows on any other
# non-zero exit. Use ONLY for `show` commands; never for `list`/`delete`.
function Invoke-AzShow {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] [string[]]$Args,
        [string]$ErrorContext = 'az show failed'
    )
    $stderrFile = [System.IO.Path]::GetTempFileName()
    try {
        $output = & az @Args 2>$stderrFile
        $code = $LASTEXITCODE
        $stderr = Get-Content -Raw -LiteralPath $stderrFile
        if ($code -eq 0) { return $output }
        # az exit-code 3 = ResourceNotFound for `show` operations.
        if ($code -eq 3) { return $null }
        throw "$ErrorContext (az exit $code): $stderr"
    } finally {
        Remove-Item -LiteralPath $stderrFile -ErrorAction SilentlyContinue
    }
}

# Resource-group naming convention is raj-financial-<env>-rg
# (see infra/parameters/<env>.bicepparam:9 and
# scripts/infra/deploy-environment.ps1:50-61). Foundry account and
# Function App names follow the cog-/func- prefix convention.
$resourceGroup     = "raj-financial-$Environment-rg"
$foundryAccount    = "cog-rajfinancial-$Environment"
$functionAppName   = "func-rajfinancial-$Environment"
# The stale role-DEFINITION-ID from the pre-PR-#136 identity.bicep.
$staleRoleId       = 'a64f4f43-9dbe-48f5-b3f7-7e22a5e34d50'
# The replacement role-DEFINITION-ID introduced by PR #136.
$newRoleId         = '5e0bd9bd-7b93-4f28-af87-19fc36ad61bd'

Write-Host "Resolving Function App principal for '$functionAppName' in '$resourceGroup'..."
$principalId = Invoke-AzShow `
    -Args @('functionapp', 'identity', 'show',
            '--name', $functionAppName,
            '--resource-group', $resourceGroup,
            '--query', 'principalId',
            '--output', 'tsv') `
    -ErrorContext "Failed to query Function App identity"

if (-not $principalId) {
    $msg = "Function App '$functionAppName' not found in '$resourceGroup' (subscription '$subName') or has no managed identity."
    if ($AllowMissing) {
        Write-Warning "$msg -AllowMissing was specified — exiting clean."
        exit 0
    }
    throw @"
$msg

This is most likely a wrong-subscription / wrong-tenant mistake — the
script defaults to FAILING here to prevent a false-success 'nothing to
clean up' result while the stale assignment lingers in the intended
environment. If you are intentionally cleaning a decommissioned
environment, re-run with -AllowMissing.
"@
}

Write-Host "Resolving Foundry account scope..."
$foundryScope = Invoke-AzShow `
    -Args @('cognitiveservices', 'account', 'show',
            '--name', $foundryAccount,
            '--resource-group', $resourceGroup,
            '--query', 'id',
            '--output', 'tsv') `
    -ErrorContext "Failed to query Foundry account"

if (-not $foundryScope) {
    $msg = "Foundry account '$foundryAccount' not found in '$resourceGroup' (subscription '$subName')."
    if ($AllowMissing) {
        Write-Warning "$msg -AllowMissing was specified — exiting clean."
        exit 0
    }
    throw @"
$msg

This is most likely a wrong-subscription / wrong-tenant mistake — the
script defaults to FAILING here to prevent a false-success 'nothing to
clean up' result while the stale assignment lingers in the intended
environment. If you are intentionally cleaning a decommissioned
environment, re-run with -AllowMissing.
"@
}

Write-Host "Checking for stale role assignment (roleDefinitionId ends with $staleRoleId)..."
# Use ends_with on roleDefinitionId because the GUID may not resolve to a
# real role name on this tenant — filtering by name would silently no-op.
$staleJson = Invoke-Az `
    -Args @('role', 'assignment', 'list',
            '--assignee', $principalId,
            '--scope', $foundryScope,
            '--query', "[?ends_with(roleDefinitionId, '/$staleRoleId')].{id:id, name:name}",
            '--output', 'json') `
    -ErrorContext "Failed to query stale role assignment"

$assignments = if ($staleJson) { $staleJson | ConvertFrom-Json } else { @() }

if (-not $assignments -or $assignments.Count -eq 0) {
    Write-Host "✅ No stale assignment for role-ID $staleRoleId present — nothing to do."
    exit 0
}

# Only NOW do we check for the replacement role, because we know we're about
# to delete something. Running this precheck before the stale-assignment
# query would (correctly) fail in environments where the old assignment was
# never created AND the new Bicep hasn't been applied yet — but there'd be
# nothing to delete in that case, so the failure would be a spurious
# blocker on the documented idempotent no-op path.
if (-not $Force) {
    Write-Host "Verifying replacement 'Cognitive Services OpenAI User' assignment (5e0bd9bd-…) is present..."
    $newJson = Invoke-Az `
        -Args @('role', 'assignment', 'list',
                '--assignee', $principalId,
                '--scope', $foundryScope,
                '--query', "[?ends_with(roleDefinitionId, '/$newRoleId')]",
                '--output', 'json') `
        -ErrorContext "Failed to query replacement role assignment"
    $newAssignments = if ($newJson) { $newJson | ConvertFrom-Json } else { @() }
    if (-not $newAssignments -or $newAssignments.Count -eq 0) {
        throw @"
Replacement role assignment (Cognitive Services OpenAI User, $newRoleId) is NOT
present on principal $principalId at scope $foundryScope.

Refusing to delete the stale role assignment because doing so would leave the
Function App without any Foundry access path. Run the PR #136 Bicep
deployment first so the new role assignment is created, then retry.

If you really want to proceed anyway (e.g., decommissioning the environment),
re-run with -Force.
"@
    }
    Write-Host "  ✓ Replacement assignment present."
}

foreach ($a in $assignments) {
    Write-Host "Removing stale role assignment $($a.id)..."
    Invoke-Az `
        -Args @('role', 'assignment', 'delete', '--ids', $a.id) `
        -ErrorContext "Failed to delete stale role assignment $($a.id)" | Out-Null
}

if ($Force) {
    Write-Host "✅ Cleanup complete. Stale role assignment(s) removed (replacement role NOT verified because -Force was specified)."
} else {
    Write-Host "✅ Cleanup complete. Only 'Cognitive Services OpenAI User' ($newRoleId) should remain (verified present above)."
}


