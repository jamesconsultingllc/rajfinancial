# Reads an environment's Entra identifiers from infra/parameters/<environment>.bicepparam, the one
# place they are maintained. Dot-source this file, then call Get-EntraEnvironment.
function Get-EntraEnvironment {
    param(
        [Parameter(Mandatory = $true)]
        [ValidateSet('dev', 'prod')]
        [string]$Environment
    )

    $path = Join-Path $PSScriptRoot '..' '..' 'infra' 'parameters' "$($Environment.ToLowerInvariant()).bicepparam"
    $content = Get-Content -Raw -LiteralPath $path

    # Fail rather than hand an empty identifier to a script that writes to Entra.
    $read = {
        param($name)
        $match = [regex]::Match($content, "(?m)^param $name = '([0-9a-fA-F-]{36})'")
        if (-not $match.Success) { throw "$name is missing from $path." }
        $match.Groups[1].Value
    }

    [pscustomobject]@{
        TenantId    = & $read 'entraExternalIdTenantId'
        ApiClientId = & $read 'entraExternalIdClientId'
        RoleGuids   = @{
            Client        = & $read 'appRoleClient'
            Administrator = & $read 'appRoleAdministrator'
            Advisor       = & $read 'appRoleAdvisor'
        }
    }
}
