# The Azure subscription that holds each environment, for the scripts in this folder, and the check a
# script makes before it looks at or changes anything in it. The Static Web Apps workflow keeps its
# own copy in its backend resource IDs: change both together. Dot-source this file.
function Get-AzureSubscription {
    param(
        [Parameter(Mandatory = $true)]
        [ValidateSet('dev', 'prod')]
        [string]$Environment
    )

    # Dev and prod share one subscription (Visual Studio Enterprise).
    $shared = [pscustomobject]@{
        Id                   = "3f3156c6-94bc-4752-a9d7-0d43fe99c92a"
        SubscriptionTenantId = "a2bc6fb5-fba9-40b4-9ecc-2acf61cae876"  # not an Entra External ID tenant
    }
    @{ dev = $shared; prod = $shared }[$Environment]
}

# Stops the script unless the Azure CLI's current account is in that subscription and tenant.
function Assert-AzureSubscription {
    param(
        [Parameter(Mandatory = $true)]
        [pscustomobject]$Expected
    )

    $answer = az account show --output json | Out-String
    if ($LASTEXITCODE -ne 0) {
        throw "Could not read the Azure CLI's account (az account show, exit $LASTEXITCODE). Run: az login"
    }
    try {
        $current = $answer | ConvertFrom-Json -ErrorAction Stop
    }
    catch {
        throw "Could not read the Azure CLI's account: az account show did not answer with JSON."
    }
    # An empty answer leaves both values empty, so it stops here too.
    if ($current.id -ne $Expected.Id -or $current.tenantId -ne $Expected.SubscriptionTenantId) {
        throw "The Azure CLI is on subscription '$($current.id)' in tenant '$($current.tenantId)', not '$($Expected.Id)' in '$($Expected.SubscriptionTenantId)'. Run: az account set --subscription $($Expected.Id)"
    }
}
