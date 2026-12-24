# Offline stand-in for the Azure CLI, dot-sourced by EntraRegistrationScriptTests before it runs a
# script. It keeps a tenant in the FAKE_AZ_STATE JSON file, logs every call to FAKE_AZ_LOG, and
# fails calls matching FAKE_AZ_FAIL. A PATCH replaces each property it sends, as Microsoft Graph does.
function global:az {
    $line = $args -join ' '
    $method = if ($args[0] -eq 'rest') { $args[[array]::IndexOf($args, '--method') + 1] } else { $null }
    $uri = if ($args[0] -eq 'rest') { $args[[array]::IndexOf($args, '--uri') + 1] } else { $null }
    $entry = if ($method) { "$method $uri" } else { $line }
    Add-Content -LiteralPath $env:FAKE_AZ_LOG -Value $entry
    $global:LASTEXITCODE = 0

    if ($env:FAKE_AZ_FAIL -and $entry -match $env:FAKE_AZ_FAIL) {
        $global:LASTEXITCODE = 1
        return
    }

    $state = Get-Content -Raw -LiteralPath $env:FAKE_AZ_STATE | ConvertFrom-Json -AsHashtable
    if ($args[0] -eq 'account' -and $args[1] -eq 'show') {
        return @{ tenantId = $state.tenantId } | ConvertTo-Json
    }
    if (-not $method) { return }

    $body = $null
    $bodyIndex = [array]::IndexOf($args, '--body')
    if ($bodyIndex -ge 0) {
        $body = Get-Content -Raw -LiteralPath $args[$bodyIndex + 1].Substring(1) | ConvertFrom-Json -AsHashtable
    }

    $path, $query = ($uri -replace '^https://graph\.microsoft\.com/(v1\.0|beta)/', '') -split '\?', 2
    $filtered = { param($items, $name) if ($query -match "$name eq '([^']*)'") { $value = $Matches[1]; @($items | Where-Object { $_[$name] -eq $value }) } else { @($items) } }
    $result = $null

    switch -Regex ("$method $path") {
        '^GET applications$' { $result = @{ value = @(& $filtered $state.apps 'displayName') } }
        '^GET applications/(.+)$' { $id = $Matches[1]; $result = @($state.apps | Where-Object { $_.id -eq $id })[0] }
        '^PATCH applications/(.+)$' {
            $id = $Matches[1]
            if (-not $env:FAKE_AZ_IGNORE_PATCH) {
                $app = @($state.apps | Where-Object { $_.id -eq $id })[0]
                foreach ($key in @($body.Keys)) { $app[$key] = $body[$key] }
            }
        }
        '^POST applications$' {
            $body.id = "new-object-$($state.apps.Count)"
            # The API app gets the client ID the parameter file expects.
            $body.appId = if ($body.displayName -like '*-api*') { $env:FAKE_AZ_API_CLIENT_ID } else { "new-app-$($state.apps.Count)" }
            $state.apps = @($state.apps) + $body
            $result = $body
        }
        '^GET servicePrincipals$' { $result = @{ value = @(& $filtered $state.servicePrincipals 'appId') } }
        '^POST servicePrincipals$' {
            $body.id = "sp-$($body.appId)"
            $state.servicePrincipals = @($state.servicePrincipals) + $body
            $result = $body
        }
        '^GET identity/authenticationEventsFlows$' { $result = @{ value = @($state.flows) } }
        '^GET identity/.+/includeApplications$' { $result = @{ value = @($state.linked | ForEach-Object { @{ appId = $_ } }) } }
        '^POST identity/.+/includeApplications$' { $state.linked = @($state.linked) + $body.appId; $result = $body }
        '^GET oauth2PermissionGrants$' {
            $result = @{ value = @($state.grants | Where-Object { $query -match "clientId eq '$($_.clientId)' and resourceId eq '$($_.resourceId)'" }) }
        }
        '^POST oauth2PermissionGrants$' { $body.id = "grant-$($state.grants.Count)"; $state.grants = @($state.grants) + $body; $result = $body }
        default { $global:LASTEXITCODE = 1; return }
    }

    if ($method -ne 'GET') { $state | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath $env:FAKE_AZ_STATE }
    if ($null -ne $result) { $result | ConvertTo-Json -Depth 20 }
}
