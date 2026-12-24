# ============================================================================
# RAJ Financial - Create Test Users for ROPC Integration Testing
# ============================================================================
# This script creates test users in Microsoft Entra External ID for use with
# ROPC (Resource Owner Password Credentials) integration and E2E testing.
#
# What it does:
#   1. Creates a "Test Users - No MFA" security group (for CA policy exclusion)
#   2. Creates 3 test users: test-client, test-admin, test-advisor
#   3. Adds all test users to the security group
#   4. Assigns app roles on the API app's service principal
#   5. Stores the new passwords in Azure Key Vault
#   6. Creates a Conditional Access policy requiring MFA (excludes test users)
#
# Prerequisites:
#   - Azure CLI installed (az --version)
#   - Logged into the correct Entra External ID tenant:
#       az login --tenant <tenant-id> --allow-no-subscriptions
#   - register-entra-apps.ps1 has already been run (API app must exist)
#
# Production is a dry run (reads only) unless -Apply is given, and gets no test administrator:
# an account exempt from MFA must not hold that role there.
#
# Passwords are never printed. A new user's password is stored in Key Vault before the user
# is created; an existing user's password and stored secret are left as they are. With
# -SkipKeyVault, give the password of every user that has to be created. Any failed call
# stops the script.
#
# Usage:
#   .\create-test-users.ps1 -Environment dev -AzureSubscriptionId "<id>"
#   .\create-test-users.ps1 -Environment prod                                    # dry run
#   .\create-test-users.ps1 -Environment prod -Apply -AzureSubscriptionId "<id>"
#   .\create-test-users.ps1 -Environment dev -SkipKeyVault -ClientPassword (Read-Host -AsSecureString) ...
#
# Role Model:
#   - test-client  → App Role: Client (standard user who owns financial data)
#   - test-admin   → App Role: Administrator (platform staff with system-wide access)
#   - test-advisor → App Role: Client (advisors use DataAccessGrant, not app roles)
#
# Idempotent: Safe to run multiple times. Checks for existing resources before
# creating. Re-running will not duplicate users, groups, or role assignments.
# ============================================================================

[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('dev', 'prod')]
    [string]$Environment,

    [Parameter(Mandatory = $false)]
    [securestring]$ClientPassword,

    [Parameter(Mandatory = $false)]
    [securestring]$AdminPassword,

    [Parameter(Mandatory = $false)]
    [securestring]$AdvisorPassword,

    [Parameter(Mandatory = $false)]
    [string]$KeyVaultName,

    [Parameter(Mandatory = $false)]
    [string]$AzureSubscriptionId,

    [Parameter(Mandatory = $false)]
    [switch]$SkipKeyVault,

    [Parameter(Mandatory = $false)]
    [switch]$Apply
)

$ErrorActionPreference = 'Stop'
$applying = $Environment -eq 'dev' -or $Apply

# ============================================================================
# Configuration
# ============================================================================

# Tenant and app role identifiers come from the Bicep parameter files.
. (Join-Path $PSScriptRoot "entra-environment.ps1")
$entra = Get-EntraEnvironment -Environment $Environment

$config = @{
    dev = @{
        TenantId       = $entra.TenantId
        TenantDomain   = "rajfinancialdev.onmicrosoft.com"
        ApiAppName     = "rajfinancial-api-dev"
        RoleGuids      = $entra.RoleGuids
        KeyVaultName   = "kv-rajfinancial-dev"
    }
    prod = @{
        TenantId       = $entra.TenantId
        TenantDomain   = "rajfinancialprod.onmicrosoft.com"
        ApiAppName     = "rajfinancial-api"
        RoleGuids      = $entra.RoleGuids
        KeyVaultName   = "kv-rajfinancial-prod"
    }
}

$envConfig = $config[$Environment]
$securityGroupName = "Test Users - No MFA"

# Test user definitions
# NOTE: test-advisor gets the Client app role because advisor/CPA access
# is handled via DataAccessGrant entities, not via app roles.
$testUsers = @(
    @{
        DisplayName = "Test Client User"
        MailNickname = "test-client"
        UserPrincipalName = "test-client@$($envConfig.TenantDomain)"
        AppRole = "Client"
        AppRoleId = $envConfig.RoleGuids.Client
        PasswordParam = "ClientPassword"
        KeyVaultSecretName = "test-client-password"
        GithubSecretHint = "TEST_CLIENT_PASSWORD"
    },
    @{
        DisplayName = "Test Admin User"
        MailNickname = "test-admin"
        UserPrincipalName = "test-admin@$($envConfig.TenantDomain)"
        AppRole = "Administrator"
        AppRoleId = $envConfig.RoleGuids.Administrator
        PasswordParam = "AdminPassword"
        KeyVaultSecretName = "test-admin-password"
        GithubSecretHint = "TEST_ADMINISTRATOR_PASSWORD"
    },
    @{
        DisplayName = "Test Advisor User"
        MailNickname = "test-advisor"
        UserPrincipalName = "test-advisor@$($envConfig.TenantDomain)"
        AppRole = "Client"
        AppRoleId = $envConfig.RoleGuids.Client
        PasswordParam = "AdvisorPassword"
        KeyVaultSecretName = "test-advisor-password"
        GithubSecretHint = "TEST_ADVISOR_PASSWORD"
    }
)

# ============================================================================
# Helper: Generate Secure Password
# ============================================================================

function New-SecurePassword {
    <#
    .SYNOPSIS
        Generates a cryptographically random password meeting Entra complexity requirements.
    .DESCRIPTION
        Password contains uppercase, lowercase, digits, and special characters.
        Minimum 16 characters for strong security.
    #>
    $length = 24
    $upper = "ABCDEFGHJKLMNPQRSTUVWXYZ"
    $lower = "abcdefghjkmnpqrstuvwxyz"
    $digits = "23456789"
    $special = "!@#$%&*"

    # Ensure at least one of each category using a cryptographically secure RNG
    $password = ""
    $password += $upper[[System.Security.Cryptography.RandomNumberGenerator]::GetInt32($upper.Length)]
    $password += $lower[[System.Security.Cryptography.RandomNumberGenerator]::GetInt32($lower.Length)]
    $password += $digits[[System.Security.Cryptography.RandomNumberGenerator]::GetInt32($digits.Length)]
    $password += $special[[System.Security.Cryptography.RandomNumberGenerator]::GetInt32($special.Length)]

    # Fill remaining with random mix
    $allChars = $upper + $lower + $digits + $special
    for ($i = $password.Length; $i -lt $length; $i++) {
        $password += $allChars[[System.Security.Cryptography.RandomNumberGenerator]::GetInt32($allChars.Length)]
    }

    # Shuffle the password characters using a cryptographically secure Fisher-Yates shuffle
    $charArray = $password.ToCharArray()
    for ($i = $charArray.Length - 1; $i -gt 0; $i--) {
        $j = [System.Security.Cryptography.RandomNumberGenerator]::GetInt32($i + 1)
        $temp = $charArray[$i]
        $charArray[$i] = $charArray[$j]
        $charArray[$j] = $temp
    }
    return -join $charArray
}

if ($Environment -eq 'prod') {
    if ($AdminPassword) { throw 'Production gets no test administrator: leave -AdminPassword out.' }
    $testUsers = @($testUsers | Where-Object { $_.AppRole -ne 'Administrator' })
}

# ============================================================================
# Azure CLI calls. Each one is checked: a failure stops the script.
# ============================================================================

$graph = 'https://graph.microsoft.com/v1.0'

function Invoke-Az {
    $output = & az @args
    if ($LASTEXITCODE -ne 0) {
        throw "Azure CLI call failed (exit $LASTEXITCODE): az $($args -join ' ')"
    }
    $output
}

# Hands text to az in a file only the current user can read, and always removes the file.
function Invoke-WithSecretFile {
    param([string]$Content, [scriptblock]$Call)

    $file = [System.IO.Path]::GetTempFileName()
    try {
        if ($IsWindows) {
            $acl = [System.Security.AccessControl.FileSecurity]::new()
            $acl.SetAccessRuleProtection($true, $false)
            $acl.AddAccessRule([System.Security.AccessControl.FileSystemAccessRule]::new(
                    [System.Security.Principal.WindowsIdentity]::GetCurrent().User, 'FullControl', 'Allow'))
            Set-Acl -LiteralPath $file -AclObject $acl
        }
        else {
            [System.IO.File]::SetUnixFileMode($file, 'UserRead, UserWrite')
        }
        [System.IO.File]::WriteAllText($file, $Content)
        & $Call $file
    }
    finally {
        [System.IO.File]::Delete($file)
    }
}

function Invoke-GraphGet {
    param([string]$Path)
    Invoke-Az rest --method GET --uri "$graph/$Path" | Out-String | ConvertFrom-Json
}

function Invoke-GraphPost {
    param([string]$Path, $Body)
    Invoke-WithSecretFile ($Body | ConvertTo-Json -Depth 10) {
        param($file)
        $output = Invoke-Az rest --method POST --uri "$graph/$Path" --headers Content-Type=application/json --body "@$file" |
            Out-String
        if ($output.Trim()) { $output | ConvertFrom-Json }
    }
}

# ============================================================================
# Banner
# ============================================================================

Write-Host "============================================" -ForegroundColor Cyan
Write-Host " RAJ Financial - Create Test Users" -ForegroundColor Cyan
Write-Host " Environment: $Environment" -ForegroundColor Cyan
Write-Host " Tenant: $($envConfig.TenantDomain)" -ForegroundColor Cyan
Write-Host " Mode: $(if ($applying) { 'apply' } else { 'dry run (reads only)' })" -ForegroundColor Cyan
Write-Host "============================================" -ForegroundColor Cyan
Write-Host ""

# ============================================================================
# Pre-flight Checks
# ============================================================================

$account = Invoke-Az account show | Out-String | ConvertFrom-Json
if ($account.tenantId -ne $envConfig.TenantId) {
    Write-Host "Switching to tenant: $($envConfig.TenantId)" -ForegroundColor Yellow
    Invoke-Az login --tenant $envConfig.TenantId --allow-no-subscriptions --output none
}

# ============================================================================
# Read the current state. Nothing is written before all of it is read and checked.
# ============================================================================

$apiSp = @((Invoke-GraphGet "servicePrincipals?`$filter=appId eq '$($entra.ApiClientId)'").value)[0]
if (-not $apiSp) { throw "The API app has no service principal. Run register-entra-apps.ps1 first." }

$groups = @((Invoke-GraphGet "groups?`$filter=displayName eq '$securityGroupName'").value)
if ($groups.Count -gt 1) { throw "$($groups.Count) groups are named '$securityGroupName'." }
$securityGroup = $groups[0]

$createdUsers = @{}
foreach ($user in $testUsers) {
    $createdUsers[$user.MailNickname] =
        @((Invoke-GraphGet "users?`$filter=userPrincipalName eq '$($user.UserPrincipalName)'").value)[0]
}
$newUsers = @($testUsers | Where-Object { -not $createdUsers[$_.MailNickname] })

Write-Host "Users to create: $(if ($newUsers) { $newUsers.UserPrincipalName -join ', ' } else { 'none' })"
Write-Host "Group '$securityGroupName': $(if ($securityGroup) { 'exists' } else { 'to be created' })"
Write-Host "Users to hold roles and the group's MFA exemption: $($testUsers.UserPrincipalName -join ', ')"
Write-Host ""

if (-not $applying) {
    Write-Host "Dry run: nothing was changed. Run again with -Apply to make these changes." -ForegroundColor Cyan
    return
}

$kvName = if ($KeyVaultName) { $KeyVaultName } else { $envConfig.KeyVaultName }
if ($newUsers -and $SkipKeyVault) {
    $unknown = @($newUsers | Where-Object { -not (Get-Variable -Name $_.PasswordParam -ValueOnly) })
    if ($unknown) {
        throw "With -SkipKeyVault a generated password would be lost. Give -$($unknown.PasswordParam -join ', -')."
    }
}
if ($newUsers -and -not $SkipKeyVault -and -not $AzureSubscriptionId) {
    throw "Give -AzureSubscriptionId (the subscription of Key Vault '$kvName'), or -SkipKeyVault."
}

# ============================================================================
# Apply
# ============================================================================

if (-not $securityGroup) {
    $securityGroup = Invoke-GraphPost 'groups' @{
        displayName     = $securityGroupName
        mailEnabled     = $false
        securityEnabled = $true
        mailNickname    = "test-users-no-mfa"
        description     = "Test users exempt from MFA for ROPC integration testing. See docs/MFA_CONFIGURATION_WITH_TEST_EXCEPTIONS.md"
    }
    if (-not $securityGroup.id) { throw "The group '$securityGroupName' was not created." }
    Write-Host "Created security group: $($securityGroup.id)" -ForegroundColor Green
}
$securityGroupId = $securityGroup.id

foreach ($user in $newUsers) {
    $secure = Get-Variable -Name $user.PasswordParam -ValueOnly
    $password = if ($secure) { [System.Net.NetworkCredential]::new('', $secure).Password } else { New-SecurePassword }

    # Stored first, so a user never exists with a password nobody has.
    if (-not $SkipKeyVault) {
        Invoke-WithSecretFile $password {
            param($file)
            Invoke-Az keyvault secret set --vault-name $kvName --name $user.KeyVaultSecretName `
                --file $file --encoding utf-8 --subscription $AzureSubscriptionId --output none
        }
        Write-Host "  Stored '$($user.KeyVaultSecretName)' in Key Vault $kvName" -ForegroundColor Green
    }

    $created = Invoke-GraphPost 'users' @{
        accountEnabled    = $true
        displayName       = $user.DisplayName
        mailNickname      = $user.MailNickname
        userPrincipalName = $user.UserPrincipalName
        passwordProfile   = @{ password = $password; forceChangePasswordNextSignIn = $false }
    }
    if (-not $created.id) { throw "The user $($user.UserPrincipalName) was not created." }
    $createdUsers[$user.MailNickname] = $created
    Write-Host "  Created user $($user.UserPrincipalName): $($created.id)" -ForegroundColor Green
}

$memberIds = @((Invoke-GraphGet "groups/$securityGroupId/members").value.id)
foreach ($user in $testUsers) {
    $userId = $createdUsers[$user.MailNickname].id
    if ($memberIds -notcontains $userId) {
        $null = Invoke-GraphPost "groups/$securityGroupId/members/`$ref" @{ "@odata.id" = "$graph/directoryObjects/$userId" }
        Write-Host "  $($user.MailNickname): added to '$securityGroupName'" -ForegroundColor Green
    }
}

$assignments = @((Invoke-GraphGet "servicePrincipals/$($apiSp.id)/appRoleAssignedTo").value)
foreach ($user in $testUsers) {
    $userId = $createdUsers[$user.MailNickname].id
    if (-not ($assignments | Where-Object { $_.principalId -eq $userId -and $_.appRoleId -eq $user.AppRoleId })) {
        $null = Invoke-GraphPost "servicePrincipals/$($apiSp.id)/appRoleAssignedTo" @{
            principalId = $userId; resourceId = $apiSp.id; appRoleId = $user.AppRoleId
        }
        Write-Host "  $($user.MailNickname): assigned the '$($user.AppRole)' role" -ForegroundColor Green
    }
}

# Conditional Access: require MFA, except for the test users. Report-only until turned on.
$caPolicyName = "Require MFA - Exclude Test Users"
$policy = @((Invoke-GraphGet 'identity/conditionalAccess/policies').value) |
    Where-Object { $_.displayName -eq $caPolicyName }
if ($policy) {
    Write-Host "  Conditional Access policy already exists, state $($policy.state)" -ForegroundColor Green
}
else {
    # A failure here usually means the Entra ID P1 licence or a permission is missing.
    $policy = Invoke-GraphPost 'identity/conditionalAccess/policies' @{
        displayName   = $caPolicyName
        state         = "enabledForReportingButNotEnforced"
        conditions    = @{
            users          = @{ includeUsers = @("All"); excludeGroups = @($securityGroupId) }
            applications   = @{ includeApplications = @("All") }
            clientAppTypes = @("all")
        }
        grantControls = @{ operator = "OR"; builtInControls = @("mfa") }
    }
    Write-Host "  Created Conditional Access policy in report-only mode: $($policy.id)" -ForegroundColor Yellow
}
Write-Host ""

# ============================================================================
# Summary
# ============================================================================

Write-Host "============================================" -ForegroundColor Cyan
Write-Host " Summary" -ForegroundColor Cyan
Write-Host "============================================" -ForegroundColor Cyan
Write-Host ""

Write-Host "Security Group:" -ForegroundColor Yellow
Write-Host "  Name: $securityGroupName" -ForegroundColor White
Write-Host "  ID:   $securityGroupId" -ForegroundColor White
Write-Host ""

Write-Host "Test Users:" -ForegroundColor Yellow
foreach ($user in $testUsers) {
    $userId = $createdUsers[$user.MailNickname].id
    Write-Host "  $($user.UserPrincipalName)" -ForegroundColor White
    Write-Host "    Object ID: $userId" -ForegroundColor Gray
    Write-Host "    App Role:  $($user.AppRole) ($($user.AppRoleId))" -ForegroundColor Gray
}
Write-Host ""

Write-Host "Passwords are not shown. New ones are in Key Vault $kvName unless -SkipKeyVault was given."
Write-Host "GitHub secrets to configure: $($testUsers.GithubSecretHint -join ', ')" -ForegroundColor Yellow
Write-Host ""

# ============================================================================
# Next Steps
# ============================================================================

Write-Host "============================================" -ForegroundColor Cyan
Write-Host " Next Steps" -ForegroundColor Cyan
Write-Host "============================================" -ForegroundColor Cyan
Write-Host ""
Write-Host "1. Enable Conditional Access policy (if created in report-only mode):" -ForegroundColor White
Write-Host "   - Entra Admin Center > Protection > Conditional Access" -ForegroundColor Gray
Write-Host "   - Select '$caPolicyName'" -ForegroundColor Gray
Write-Host "   - Review report-only insights, then change state to 'On'" -ForegroundColor Gray
Write-Host ""
Write-Host "2. Copy each password from Key Vault to GitHub without displaying it:" -ForegroundColor White
foreach ($user in $testUsers) {
    Write-Host "   az keyvault secret show --vault-name $kvName --name $($user.KeyVaultSecretName) --subscription <id> --query value -o tsv | gh secret set $($user.GithubSecretHint) --env production" -ForegroundColor Gray
}
Write-Host ""
Write-Host "3. Verify ROPC token acquisition:" -ForegroundColor White
Write-Host "   # Test with: curl -X POST https://login.microsoftonline.com/$($envConfig.TenantId)/oauth2/v2.0/token ..." -ForegroundColor Gray
Write-Host ""
Write-Host "Done!" -ForegroundColor Green
