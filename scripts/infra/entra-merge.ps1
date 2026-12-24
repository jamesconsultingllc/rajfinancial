# Works out what to change on an Entra app registration, from its current state and the wanted state.
# Merge, never replace: existing entries are kept, missing ones are added, and only the entries named
# in the wanted state are updated. Nothing here calls Azure.

# App roles and permission scopes are identified by both value and ID. A half match is a conflict:
# changing either would break role assignments or consent that refers to the other.
function Merge-EntraEntry {
    param([string]$Kind, [object[]]$Current = @(), [object[]]$Wanted)

    $items = [System.Collections.Generic.List[object]]@($Current | Where-Object { $_ })
    $added = @(); $updated = @(); $conflicts = @(); $notes = @()

    foreach ($entry in $Wanted) {
        $byValue = @($items | Where-Object { $_.value -eq $entry.value })
        $byId = @($items | Where-Object { $_.id -eq $entry.id })

        if ($byValue.Count -gt 0 -and ($byValue[0].id -ne $entry.id -or $byValue[0].value -cne $entry.value)) {
            $conflicts += "$Kind '$($byValue[0].value)' has ID $($byValue[0].id), but the config has '$($entry.value)' with ID $($entry.id)."
        }
        elseif ($byValue.Count -eq 0 -and $byId.Count -gt 0) {
            $conflicts += "$Kind ID $($entry.id) is used by '$($byId[0].value)', but the config gives it to '$($entry.value)'."
        }
        elseif ($byValue.Count -eq 0) {
            $items.Add($entry)
            $added += $entry.value
        }
        else {
            $live = $byValue[0]
            # Whether an entry is enabled is left as it is: turning one on grants access.
            if ($live.isEnabled -eq $false) { $notes += "$Kind '$($live.value)' is disabled and stays disabled." }
            # Nor is who may consent: turning an admin-only scope into a user one widens access.
            if ($entry.type -and $live.type -and $live.type -cne $entry.type) {
                $notes += "$Kind '$($live.value)' is type '$($live.type)' and stays so (the config has '$($entry.type)')."
            }
            $different = @()
            foreach ($name in @($entry.Keys | Where-Object { $_ -notin 'id', 'value', 'isEnabled', 'type' })) {
                # A list such as allowedMemberTypes is only ever added to.
                $wantedValue = if ($entry[$name] -is [array]) { (Merge-EntraString @($live[$name]) $entry[$name]).Items } else { $entry[$name] }
                if ((@($wantedValue | Sort-Object) -join ',') -cne (@($live[$name] | Sort-Object) -join ',')) {
                    $live[$name] = $wantedValue
                    $different += $name
                }
            }
            if ($different.Count -gt 0) { $updated += "$($entry.value) ($($different -join ', '))" }
        }
    }

    @{
        Items     = $items.ToArray()
        Added     = $added
        Updated   = $updated
        Unmanaged = @($Current | Where-Object { $_ -and $_.value -notin @($Wanted.value) } | ForEach-Object { $_.value })
        Conflicts = $conflicts
        Notes     = $notes
    }
}

function Merge-EntraString {
    param([string[]]$Current = @(), [string[]]$Wanted)

    $present = @($Current | Where-Object { $_ })
    $added = @($Wanted | Where-Object { $present -cnotcontains $_ })
    @{
        Items     = @($present) + $added
        Added     = $added
        Unmanaged = @($present | Where-Object { $Wanted -cnotcontains $_ })
    }
}

function Merge-EntraResourceAccess {
    param([object[]]$Current = @(), [object[]]$Wanted)

    $resources = [System.Collections.Generic.List[object]]@($Current | Where-Object { $_ })
    $added = @(); $unmanaged = @()

    foreach ($wantedResource in $Wanted) {
        $resource = @($resources | Where-Object { $_.resourceAppId -eq $wantedResource.resourceAppId })[0]
        if (-not $resource) {
            $resource = @{ resourceAppId = $wantedResource.resourceAppId; resourceAccess = @() }
            $resources.Add($resource)
        }
        foreach ($access in $wantedResource.resourceAccess) {
            if (-not ($resource.resourceAccess | Where-Object { $_.id -eq $access.id -and $_.type -eq $access.type })) {
                $resource.resourceAccess = @($resource.resourceAccess) + $access
                $added += "$($wantedResource.resourceAppId)/$($access.id)"
            }
        }
    }

    foreach ($resource in $resources) {
        $known = @($Wanted | Where-Object { $_.resourceAppId -eq $resource.resourceAppId } | ForEach-Object { $_.resourceAccess.id })
        $unmanaged += @($resource.resourceAccess | Where-Object { $_.id -notin $known } |
                ForEach-Object { "$($resource.resourceAppId)/$($_.id)" })
    }

    @{ Items = $resources.ToArray(); Added = $added; Unmanaged = $unmanaged }
}

function New-EntraChange {
    @{ Patch = [ordered]@{}; Lines = @(); Unmanaged = @(); Conflicts = @() }
}

function Copy-EntraValue {
    param($Value)
    if ($null -eq $Value) { return @{} }
    $Value | ConvertTo-Json -Depth 20 | ConvertFrom-Json -AsHashtable
}

# Patch holds only the top-level properties that change. Graph replaces each property it is sent, so
# each one carries everything already there.
function Get-EntraApiAppChange {
    param($Current, [hashtable]$Wanted)

    $change = New-EntraChange
    $api = Copy-EntraValue $Current.api

    $roles = Merge-EntraEntry -Kind 'App role' -Current @((Copy-EntraValue $Current).appRoles) -Wanted $Wanted.AppRoles
    $scopes = Merge-EntraEntry -Kind 'Scope' -Current @($api.oauth2PermissionScopes) -Wanted $Wanted.Scopes
    $uris = Merge-EntraString -Current @($Current.identifierUris) -Wanted $Wanted.IdentifierUris

    if ($roles.Added -or $roles.Updated) { $change.Patch.appRoles = @($roles.Items) }
    if ($scopes.Added -or $scopes.Updated -or $api.requestedAccessTokenVersion -ne 2) {
        if ($api.requestedAccessTokenVersion -ne 2) { $change.Lines += 'set access token version 2' }
        $api.oauth2PermissionScopes = @($scopes.Items)
        $api.requestedAccessTokenVersion = 2
        $change.Patch.api = $api
    }
    if ($uris.Added) { $change.Patch.identifierUris = @($uris.Items) }

    $change.Lines += @($roles.Added | ForEach-Object { "add app role $_" })
    $change.Lines += @($roles.Updated | ForEach-Object { "update app role $_" })
    $change.Lines += @($scopes.Added | ForEach-Object { "add scope $_" })
    $change.Lines += @($scopes.Updated | ForEach-Object { "update scope $_" })
    $change.Lines += @($uris.Added | ForEach-Object { "add identifier URI $_" })
    $change.Unmanaged += @($roles.Unmanaged | ForEach-Object { "app role $_" })
    $change.Unmanaged += @($scopes.Unmanaged | ForEach-Object { "scope $_" })
    $change.Unmanaged += @($uris.Unmanaged | ForEach-Object { "identifier URI $_" })
    $change.Unmanaged += $roles.Notes + $scopes.Notes
    $change.Conflicts = @($roles.Conflicts) + @($scopes.Conflicts)
    $change
}

function Get-EntraSpaAppChange {
    param($Current, [hashtable]$Wanted)

    $change = New-EntraChange
    $spa = Copy-EntraValue $Current.spa
    $redirects = Merge-EntraString -Current @($spa.redirectUris) -Wanted $Wanted.RedirectUris
    $access = Merge-EntraResourceAccess -Current @((Copy-EntraValue $Current).requiredResourceAccess) -Wanted $Wanted.ResourceAccess

    if ($redirects.Added) {
        $spa.redirectUris = @($redirects.Items)
        $change.Patch.spa = $spa
    }
    if ($access.Added) { $change.Patch.requiredResourceAccess = @($access.Items) }

    $change.Lines += @($redirects.Added | ForEach-Object { "add redirect URI $_" })
    $change.Lines += @($access.Added | ForEach-Object { "request permission $_" })
    $change.Unmanaged += @($redirects.Unmanaged | ForEach-Object { "redirect URI $_" })
    $change.Unmanaged += @($access.Unmanaged | ForEach-Object { "requested permission $_" })
    $change
}

# Names each entry of a collection in $Before that $After no longer has. Single values may change.
function Get-EntraLostEntry {
    param($Before, $After, [string]$Path)

    if ($Before -is [System.Collections.IDictionary]) {
        foreach ($key in $Before.Keys) { Get-EntraLostEntry $Before[$key] $After.$key "$Path.$key" }
    }
    elseif ($Before -is [System.Collections.IList]) {
        foreach ($item in $Before) {
            if ($item -isnot [System.Collections.IDictionary]) {
                if (@($After) -cnotcontains $item) { "$Path lost $item" }
                continue
            }
            $name = @('id', 'appId', 'resourceAppId', 'keyId' | Where-Object { $item[$_] })[0]
            if ($name) {
                $match = @($After | Where-Object { $_[$name] -eq $item[$name] })[0]
                if ($match) { Get-EntraLostEntry $item $match "$Path[$($item[$name])]" }
                else { "$Path lost $($item[$name])" }
            }
            elseif (@($After | ForEach-Object { ConvertTo-Json $_ -Compress -Depth 20 }) -cnotcontains
                (ConvertTo-Json $item -Compress -Depth 20)) {
                "$Path lost an entry"
            }
        }
    }
}
