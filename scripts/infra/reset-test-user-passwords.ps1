#!/usr/bin/env pwsh
# ============================================================================
# RAJ Financial - Reset Test User Passwords
# ============================================================================
# Resets the passwords of the ROPC test users (test-client, test-admin, test-advisor) and
# sets DisablePasswordExpiration so they do not silently expire again. ROPC reports an
# expired password as AADSTS50126 ("invalid username or password"), so an expired one
# looks exactly like a wrong one.
#
# Production is a dry run (reads only) unless -Apply is given, and leaves the test
# administrator alone.
#
# Passwords are never printed. Each new one is stored in Key Vault before it is set on the
# user; if setting it then fails, run the script again (Key Vault keeps the earlier
# versions). With -SkipKeyVault, give the password of every user that is reset.
# Any failed call stops the script.
#
# Usage:
#   .\reset-test-user-passwords.ps1 -Environment dev -AzureSubscriptionId "<id>"
#   .\reset-test-user-passwords.ps1 -Environment prod                                    # dry run
#   .\reset-test-user-passwords.ps1 -Environment prod -Apply -AzureSubscriptionId "<id>"
#
# Prerequisites:
#   - pwsh 7+ and Azure CLI installed
#   - Logged into the Entra tenant (not the Azure subscription):
#       az login --tenant <EntraTenantId> --allow-no-subscriptions
#     as User Administrator or stronger.
#
# It does not create users (create-test-users.ps1 does) and does not set GitHub secrets.
# ============================================================================

[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('dev', 'prod')]
    [string]$Environment,

    [Parameter()] [securestring]$ClientPassword,
    [Parameter()] [securestring]$AdminPassword,
    [Parameter()] [securestring]$AdvisorPassword,

    [Parameter()] [string]$KeyVaultName,
    [Parameter()] [string]$AzureSubscriptionId,
    [Parameter()] [switch]$SkipKeyVault,
    [Parameter()] [switch]$Apply
)

$ErrorActionPreference = 'Stop'
$applying = $Environment -eq 'dev' -or $Apply

. (Join-Path $PSScriptRoot "entra-environment.ps1")
. (Join-Path $PSScriptRoot "test-user-common.ps1")
$entra = Get-EntraEnvironment -Environment $Environment
$tenantDomain = "rajfinancial$Environment.onmicrosoft.com"
$kvName = if ($KeyVaultName) { $KeyVaultName } else { "kv-rajfinancial-$Environment" }
$graph = 'https://graph.microsoft.com/v1.0'

# Keep in step with create-test-users.ps1.
$testUsers = @(
    @{ Name = 'test-client'; Password = $ClientPassword; Parameter = 'ClientPassword'
        Secret = 'test-client-password'; GitHub = 'TEST_CLIENT_PASSWORD' },
    @{ Name = 'test-admin'; Password = $AdminPassword; Parameter = 'AdminPassword'
        Secret = 'test-admin-password'; GitHub = 'TEST_ADMINISTRATOR_PASSWORD' },
    @{ Name = 'test-advisor'; Password = $AdvisorPassword; Parameter = 'AdvisorPassword'
        Secret = 'test-advisor-password'; GitHub = 'TEST_ADVISOR_PASSWORD' }
)
if ($Environment -eq 'prod') {
    if ($AdminPassword) { throw 'The production test administrator is not reset: leave -AdminPassword out.' }
    $testUsers = @($testUsers | Where-Object { $_.Name -ne 'test-admin' })
}

Write-Host "Reset test user passwords: $Environment ($tenantDomain), $(if ($applying) { 'apply' } else { 'dry run (reads only)' })" -ForegroundColor Cyan

$account = Invoke-Az account show --output json | Out-String | ConvertFrom-Json
if ($account.tenantId -ne $entra.TenantId) {
    throw "The Azure CLI is signed in to tenant '$($account.tenantId)', not '$($entra.TenantId)'. Run: az login --tenant $($entra.TenantId) --allow-no-subscriptions"
}

# Every user is found before anything is written.
foreach ($user in $testUsers) {
    $upn = "$($user.Name)@$tenantDomain"
    $found = @((Invoke-Az rest --method GET --uri "$graph/users?`$filter=userPrincipalName eq '$upn'" --output json |
                Out-String | ConvertFrom-Json).value)[0]
    if (-not $found) { throw "User $upn not found. Create it first with create-test-users.ps1." }
    $user.Upn = $upn
    $user.Id = $found.id
}
Write-Host "Users to reset: $($testUsers.Upn -join ', ')"

if (-not $applying) {
    Write-Host "Dry run: nothing was changed. Run again with -Apply to reset these passwords." -ForegroundColor Cyan
    return
}

if ($SkipKeyVault) {
    $unknown = @($testUsers | Where-Object { -not $_.Password })
    if ($unknown) {
        throw "With -SkipKeyVault a generated password would be lost. Give -$($unknown.Parameter -join ', -')."
    }
}
elseif (-not $AzureSubscriptionId) {
    throw "Give -AzureSubscriptionId (the subscription of Key Vault '$kvName'), or -SkipKeyVault."
}

foreach ($user in $testUsers) {
    $password = if ($user.Password) { [System.Net.NetworkCredential]::new('', $user.Password).Password } else { New-SecurePassword }

    if (-not $SkipKeyVault) {
        Invoke-WithSecretFile $password {
            param($file)
            Invoke-Az keyvault secret set --vault-name $kvName --name $user.Secret `
                --file $file --encoding utf-8 --subscription $AzureSubscriptionId --output none
        }
    }

    $patch = @{
        passwordProfile  = @{ password = $password; forceChangePasswordNextSignIn = $false }
        passwordPolicies = 'DisablePasswordExpiration'
    } | ConvertTo-Json -Depth 5
    Invoke-WithSecretFile $patch {
        param($file)
        Invoke-Az rest --method PATCH --uri "$graph/users/$($user.Id)" `
            --headers Content-Type=application/json --body "@$file" --output none
    }

    $now = Invoke-Az rest --method GET --uri "$graph/users/$($user.Id)`?`$select=passwordPolicies" --output json |
        Out-String | ConvertFrom-Json
    if ($now.passwordPolicies -notlike '*DisablePasswordExpiration*') {
        throw "passwordPolicies on $($user.Upn) is '$($now.passwordPolicies)', not DisablePasswordExpiration."
    }
    Write-Host "  $($user.Name): password reset, expiry off" -ForegroundColor Green
}

Write-Host ""
if ($SkipKeyVault) {
    Write-Host "Set these GitHub secrets to the passwords you gave: $($testUsers.GitHub -join ', ')" -ForegroundColor Yellow
}
else {
    $gitHubEnvironment = if ($Environment -eq 'dev') { 'development' } else { 'production' }
    Write-Host "The new passwords are in Key Vault $kvName. Copy each to GitHub without displaying it:" -ForegroundColor Yellow
    foreach ($user in $testUsers) {
        Write-Host "  az keyvault secret show --vault-name $kvName --name $($user.Secret) --subscription <id> --query value -o tsv | gh secret set $($user.GitHub) --env $gitHubEnvironment"
    }
}
