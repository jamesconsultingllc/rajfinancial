# Offline stand-in for the Azure CLI, dot-sourced by EntraRegistrationScriptTests before it runs a
# script. It keeps a tenant in the FAKE_AZ_STATE JSON file, logs every call to FAKE_AZ_LOG, and
# fails calls matching FAKE_AZ_FAIL. Writes matching FAKE_AZ_IGNORE succeed but change nothing.
# As Microsoft Graph does, a PATCH replaces each property it sends, and no two apps share an
# identifier URI. FAKE_AZ_CHANGE names a script that alters the state just before an app is read by ID.
# A call that names no output format gets FAKE_AZ_DEFAULT_OUTPUT, like the CLI's core.output.
function global:az {
    $answer = Invoke-FakeAz @args
    if (($args -join ' ') -notmatch '(--output|-o) ') {
        if ($env:FAKE_AZ_DEFAULT_OUTPUT -eq 'none') { return }
        if ($env:FAKE_AZ_DEFAULT_OUTPUT -eq 'table' -and $answer) { 'Result'; '--------'; return }
    }
    $answer
}

function global:Invoke-FakeAz {
    $line = $args -join ' '
    $method = if ($args[0] -eq 'rest') { $args[[array]::IndexOf($args, '--method') + 1] } else { $null }
    $uri = if ($args[0] -eq 'rest') { $args[[array]::IndexOf($args, '--uri') + 1] } else { $null }
    $entry = if ($method) { "$method $uri" } else { $line }
    Add-Content -LiteralPath $env:FAKE_AZ_LOG -Value $entry
    $global:LASTEXITCODE = 0

    $state = Get-Content -Raw -LiteralPath $env:FAKE_AZ_STATE | ConvertFrom-Json -AsHashtable
    $save = { $state | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath $env:FAKE_AZ_STATE }
    $ignored = $env:FAKE_AZ_IGNORE -and $entry -match $env:FAKE_AZ_IGNORE
    $option = { param($name) $args_[[array]::IndexOf($args_, $name) + 1] }
    $args_ = $args
    # Notes how each file handed to az was protected, to check it afterwards.
    foreach ($flag in '--body', '--file') {
        if ($args -contains $flag) {
            $handed = (& $option $flag).TrimStart('@')
            $protection = if ($IsWindows) {
                $acl = Get-Acl -LiteralPath $handed
                $rules = @($acl.GetAccessRules($true, $true, [System.Security.Principal.SecurityIdentifier]))
                $me = [System.Security.Principal.WindowsIdentity]::GetCurrent().User
                "protected=$($acl.AreAccessRulesProtected);rules=$($rules.Count);owner=$($rules.Count -eq 1 -and $rules[0].IdentityReference -eq $me)"
            }
            else { [System.IO.File]::GetUnixFileMode($handed) }
            Add-Content -LiteralPath "$env:FAKE_AZ_LOG.files" -Value "$protection|$handed|$entry"
        }
    }
    if ($env:FAKE_AZ_FAIL -and $entry -match $env:FAKE_AZ_FAIL) {
        $global:LASTEXITCODE = 1
        return
    }
    if ($args[0] -eq 'keyvault' -and $args[1] -eq 'secret' -and $args[2] -eq 'set') {
        $state.secrets[(& $option '--name')] = Get-Content -Raw -LiteralPath (& $option '--file')
        & $save
        return
    }
    if ($args[0] -eq 'account' -and $args[1] -eq 'show') {
        return @{ tenantId = $state.tenantId } | ConvertTo-Json
    }
    if ($args[0] -eq 'ad') {
        $id = if ($args -contains '--id') { & $option '--id' }
        $app = @($state.apps | Where-Object { $_.appId -eq $id -or $_.id -eq $id })[0]
        switch -Regex ($line) {
            '^ad app show ' { if (-not $app) { $global:LASTEXITCODE = 3; return }; return $app | ConvertTo-Json -Depth 20 }
            '^ad sp list ' {
                $wanted = if ((& $option '--filter') -match "appId eq '([^']*)'") { $Matches[1] }
                return ConvertTo-Json -Depth 20 -InputObject @($state.servicePrincipals | Where-Object { $_.appId -eq $wanted })
            }
            '^ad sp create ' {
                $sp = @{ id = "sp-$id"; appId = $id }
                if (-not $ignored) { $state.servicePrincipals = @($state.servicePrincipals) + $sp; & $save }
                return $sp | ConvertTo-Json
            }
            '^ad app owner list ' { return ConvertTo-Json -Depth 20 -InputObject @($app.owners | Where-Object { $_ } | ForEach-Object { @{ id = $_ } }) }
            '^ad app owner add ' { if (-not $ignored) { $app.owners = @($app.owners | Where-Object { $_ }) + (& $option '--owner-object-id'); & $save }; return }
            '^ad app permission add ' {
                $roleId, $type = (& $option '--api-permissions') -split '='
                if (-not $ignored) {
                    $app.requiredResourceAccess = @($app.requiredResourceAccess | Where-Object { $_ }) +
                        @{ resourceAppId = (& $option '--api'); resourceAccess = @(@{ id = $roleId; type = $type }) }
                    & $save
                }
                return
            }
            '^ad app federated-credential list ' { return ConvertTo-Json -Depth 20 -InputObject @($app.federatedCredentials | Where-Object { $_ }) }
            '^ad app federated-credential create ' {
                $credential = Get-Content -Raw -LiteralPath (& $option '--parameters').TrimStart('@') | ConvertFrom-Json -AsHashtable
                if (-not $ignored) { $app.federatedCredentials = @($app.federatedCredentials | Where-Object { $_ }) + $credential; & $save }
                return
            }
        }
        $global:LASTEXITCODE = 1
        return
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
    $uriTaken = {
        param($uris, $ownId)
        [bool]($state.apps | Where-Object { $_.id -ne $ownId } | ForEach-Object { $_.identifierUris } | Where-Object { $uris -contains $_ })
    }

    switch -Regex ("$method $path") {
        '^GET applications$' {
            $items = if ($query -match "identifierUris/any\(\w+:\w+ eq '([^']*)'\)") {
                $wanted = $Matches[1]; @($state.apps | Where-Object { $_.identifierUris -contains $wanted })
            } elseif ($query -match 'appId eq') { @(& $filtered $state.apps 'appId') } else { @(& $filtered $state.apps 'displayName') }
            $result = @{ value = @($items) }
        }
        '^GET applications/(.+)$' {
            $id = $Matches[1]
            if ($env:FAKE_AZ_CHANGE) { & $env:FAKE_AZ_CHANGE $state $id (Get-Content -LiteralPath $env:FAKE_AZ_LOG) ; & $save }
            $result = @($state.apps | Where-Object { $_.id -eq $id })[0]
        }
        '^PATCH applications/(.+)$' {
            $id = $Matches[1]
            if ($body.identifierUris -and (& $uriTaken $body.identifierUris $id)) { $global:LASTEXITCODE = 1; return }
            if (-not $ignored) {
                $app = @($state.apps | Where-Object { $_.id -eq $id })[0]
                foreach ($key in @($body.Keys)) { $app[$key] = $body[$key] }
            }
        }
        '^POST applications$' {
            if ($body.identifierUris -and (& $uriTaken $body.identifierUris '')) { $global:LASTEXITCODE = 1; return }
            $body.id = "new-object-$($state.apps.Count)"
            # The API app gets the client ID the parameter file expects.
            $body.appId = if ($body.displayName -like '*-api*') { $env:FAKE_AZ_API_CLIENT_ID } else { "new-app-$($state.apps.Count)" }
            $state.apps = @($state.apps) + $body
            $result = $body
        }
        '^GET servicePrincipals/([^/]+)/appRoleAssignments$' {
            $principal = $Matches[1]
            $result = @{ value = @($state.assignments | Where-Object { $_.principalId -eq $principal }) }
        }
        '^POST servicePrincipals/[^/]+/appRoleAssignments$' {
            if (-not $ignored) { $state.assignments = @($state.assignments | Where-Object { $_ }) + $body }
            $result = $body
        }
        '^GET servicePrincipals/[^/]+/appRoleAssignedTo$' { $result = @{ value = @($state.assignments) } }
        '^POST servicePrincipals/[^/]+/appRoleAssignedTo$' { $state.assignments = @($state.assignments | Where-Object { $_ }) + $body; $result = $body }
        '^GET groups$' { $result = @{ value = @(& $filtered $state.groups 'displayName') } }
        '^POST groups$' { $body.id = 'group'; $state.groups = @($body); $result = $body }
        '^GET groups/[^/]+/members$' { $result = @{ value = @($state.members | ForEach-Object { @{ id = $_ } }) } }
        '^POST groups/[^/]+/members/\$ref$' { $state.members = @($state.members) + ($body.'@odata.id' -split '/')[-1] }
        '^GET users$' { $result = @{ value = @(& $filtered $state.users 'userPrincipalName') } }
        '^GET users/(.+)$' { $id = $Matches[1]; $result = @($state.users | Where-Object { $_.id -eq $id })[0] }
        '^PATCH users/(.+)$' {
            $id = $Matches[1]
            $user = @($state.users | Where-Object { $_.id -eq $id })[0]
            foreach ($key in @($body.Keys)) { $user[$key] = $body[$key] }
        }
        '^POST users$' { $body.id = "user-$($body.mailNickname)"; $state.users = @($state.users) + $body; $result = $body }
        '^GET identity/conditionalAccess/policies$' { $result = @{ value = @($state.policies) } }
        '^POST identity/conditionalAccess/policies$' { $body.id = 'policy'; $state.policies = @($body); $result = $body }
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
        '^PATCH oauth2PermissionGrants/(.+)$' {
            $id = $Matches[1]
            if (-not $ignored) { @($state.grants | Where-Object { $_.id -eq $id })[0].scope = $body.scope }
        }
        '^POST oauth2PermissionGrants$' { $body.id = "grant-$($state.grants.Count)"; $state.grants = @($state.grants) + $body; $result = $body }
        default { $global:LASTEXITCODE = 1; return }
    }

    if ($method -ne 'GET' -and -not $ignored) { & $save }
    if ($null -ne $result) { $result | ConvertTo-Json -Depth 20 }
}
