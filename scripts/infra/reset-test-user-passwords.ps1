#!/usr/bin/env pwsh
# ============================================================================
# RAJ Financial - Reset Test User Passwords
# ============================================================================
# Resets the passwords of the three ROPC test users (test-client, test-admin,
# test-advisor) in the target environment's Entra External ID tenant and sets
# `passwordPolicies = DisablePasswordExpiration` so they never silently expire
# again. New passwords are printed ONCE to the terminal — copy them straight
# into the matching GitHub environment secrets and clear your terminal.
#
# Background: the default Entra password lifetime is 90 days. The ROPC flow
# returns AADSTS50126 ("invalid username or password") for expired passwords
# rather than 50055 ("password expired"), so an expired test-user password
# looks exactly like a wrong one in the integration-test LivingDoc. This
# script eliminates that failure mode for the three accounts ROPC depends on.
#
# Usage:
#   .\reset-test-user-passwords.ps1 -Environment dev
#   .\reset-test-user-passwords.ps1 -Environment prod
#
# Prerequisites:
#   - pwsh 7+ and Azure CLI installed
#   - Logged into the Entra TENANT (NOT the Azure subscription):
#       az login --tenant <EntraTenantId> --allow-no-subscriptions
#     The signed-in user must hold User Administrator (or stronger) on the
#     target Entra External ID tenant — Graph PATCH /users/{id} requires it.
#
# What this script does NOT do:
#   - It does NOT create users (use create-test-users.ps1 for that)
#   - It does NOT push passwords to Key Vault or GitHub secrets
#   - It does NOT touch any user other than the three ROPC test accounts
# ============================================================================

[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('dev', 'prod')]
    [string]$Environment
)

$ErrorActionPreference = "Stop"

# ============================================================================
# Configuration
# ============================================================================

$config = @{
    dev = @{
        TenantId     = "496527a2-41f8-4297-a979-c916e7255a22"
        TenantDomain = "rajfinancialdev.onmicrosoft.com"
    }
    prod = @{
        TenantId     = "cc4d96fb-ebb5-4aef-8ac3-1d4f947dd2b6"
        TenantDomain = "rajfinancialprod.onmicrosoft.com"
    }
}

$envConfig = $config[$Environment]

# Mirrors create-test-users.ps1 line 97-128. Keep in sync if you add a user there.
$testUsers = @(
    @{
        UserPrincipalName = "test-client@$($envConfig.TenantDomain)"
        GithubSecretName  = "TEST_CLIENT_PASSWORD"
    },
    @{
        UserPrincipalName = "test-admin@$($envConfig.TenantDomain)"
        GithubSecretName  = "TEST_ADMINISTRATOR_PASSWORD"
    },
    @{
        UserPrincipalName = "test-advisor@$($envConfig.TenantDomain)"
        GithubSecretName  = "TEST_ADVISOR_PASSWORD"
    }
)

# ============================================================================
# Helper: cryptographically random password meeting Entra complexity rules
# (Copy of create-test-users.ps1's New-SecurePassword — kept here so this
#  script has no dependency on the other file's load order. If the policy
#  in that file changes, sync this copy too.)
# ============================================================================

function New-SecurePassword {
    $length = 24
    $upper = "ABCDEFGHJKLMNPQRSTUVWXYZ"
    $lower = "abcdefghjkmnpqrstuvwxyz"
    $digits = "23456789"
    $special = "!@#$%&*"

    $password = ""
    $password += $upper[[System.Security.Cryptography.RandomNumberGenerator]::GetInt32($upper.Length)]
    $password += $lower[[System.Security.Cryptography.RandomNumberGenerator]::GetInt32($lower.Length)]
    $password += $digits[[System.Security.Cryptography.RandomNumberGenerator]::GetInt32($digits.Length)]
    $password += $special[[System.Security.Cryptography.RandomNumberGenerator]::GetInt32($special.Length)]

    $allChars = $upper + $lower + $digits + $special
    for ($i = $password.Length; $i -lt $length; $i++) {
        $password += $allChars[[System.Security.Cryptography.RandomNumberGenerator]::GetInt32($allChars.Length)]
    }

    # Fisher-Yates shuffle with cryptographic RNG so the first four
    # category-guaranteed characters aren't always at positions 0..3.
    $charArray = $password.ToCharArray()
    for ($i = $charArray.Length - 1; $i -gt 0; $i--) {
        $j = [System.Security.Cryptography.RandomNumberGenerator]::GetInt32($i + 1)
        $temp = $charArray[$i]
        $charArray[$i] = $charArray[$j]
        $charArray[$j] = $temp
    }
    return -join $charArray
}

# ============================================================================
# Banner
# ============================================================================

Write-Host ""
Write-Host "╔════════════════════════════════════════════════════════════════╗" -ForegroundColor Cyan
Write-Host "║  RAJ Financial - Reset ROPC Test User Passwords                ║" -ForegroundColor Cyan
Write-Host "║  Environment: $Environment                                              ║" -ForegroundColor Cyan
Write-Host "║  Tenant:      $($envConfig.TenantDomain)                  ║" -ForegroundColor Cyan
Write-Host "╚════════════════════════════════════════════════════════════════╝" -ForegroundColor Cyan
Write-Host ""

# ============================================================================
# Preflight: confirm signed in to the RIGHT tenant
# ============================================================================

$signedInTenant = az account show --query tenantId -o tsv 2>$null
if ([string]::IsNullOrWhiteSpace($signedInTenant)) {
    Write-Error "Not logged into Azure CLI. Run: az login --tenant $($envConfig.TenantId) --allow-no-subscriptions"
    exit 1
}
if ($signedInTenant -ne $envConfig.TenantId) {
    Write-Error ("az CLI is signed in to tenant $signedInTenant but this script targets $($envConfig.TenantId) " +
        "($($envConfig.TenantDomain)). Run: az login --tenant $($envConfig.TenantId) --allow-no-subscriptions")
    exit 1
}
Write-Host "✓ Signed in to Entra tenant $($envConfig.TenantDomain)" -ForegroundColor Green
Write-Host ""

# ============================================================================
# Reset each user, then disable expiration on the password
# ============================================================================

$results = @()

foreach ($user in $testUsers) {
    Write-Host "→ $($user.UserPrincipalName)" -ForegroundColor Yellow

    # 1) Confirm user exists; refusing to silently create one. Create-test-users.ps1 owns creation.
    # Capture stderr alongside stdout and inspect $LASTEXITCODE so we can
    # distinguish "user not found" (404) from "you're not allowed to read
    # this tenant" (401/403) or transient Graph errors. Suppressing stderr
    # and treating empty stdout as "not found" — as the previous version
    # did — would silently misreport a permissions failure as a missing
    # user, sending the operator on a wild goose chase through
    # create-test-users.ps1.
    $upn = $user.UserPrincipalName
    $lookup = az rest --method GET `
        --uri "https://graph.microsoft.com/v1.0/users/$upn`?`$select=id,userPrincipalName,passwordPolicies" `
        2>&1
    if ($LASTEXITCODE -ne 0) {
        if ($lookup -match '"code"\s*:\s*"Request_ResourceNotFound"' -or $lookup -match '\b404\b') {
            Write-Error "User $upn not found. Create it first with scripts/infra/create-test-users.ps1 -Environment $Environment"
        } else {
            Write-Error "Graph GET for $upn failed (az rest exit $LASTEXITCODE):`n$lookup"
        }
        exit 1
    }
    try {
        $existing = $lookup | ConvertFrom-Json -ErrorAction Stop
    } catch {
        Write-Error "Graph returned a non-JSON response for $upn (az rest exit 0):`n$lookup"
        exit 1
    }
    Write-Host "  id=$($existing.id)" -ForegroundColor Gray

    # 2) Generate a fresh password client-side and PATCH it onto the user.
    $newPassword = New-SecurePassword

    # Use a temp file for the request body — az rest --body inline can mangle
    # special characters ($, &, !) under PowerShell quoting, which would
    # silently produce a password the script printed but never set on the
    # user. The bug would only surface later as a failed ROPC sign-in.
    $patchBody = @{
        passwordProfile = @{
            password                      = $newPassword
            forceChangePasswordNextSignIn = $false
        }
        # DisablePasswordExpiration: per
        # https://learn.microsoft.com/graph/api/resources/passwordpolicies
        # this opts the account out of the tenant's password-lifetime policy
        # so the password we just set never silently expires on us mid-month.
        # DisableStrongPassword is intentionally NOT set — our generated
        # password already satisfies complexity rules and we want defense
        # in depth against a future operator picking a weak override.
        passwordPolicies = "DisablePasswordExpiration"
    } | ConvertTo-Json -Depth 5

    $tempFile = [System.IO.Path]::GetTempFileName()
    try {
        # Force UTF-8 without BOM. Windows PowerShell 5.1 defaults
        # Set-Content to the OS ANSI code page, and pwsh 7's default
        # `utf8NoBOM` is not guaranteed across hosts. `az rest --body
        # @file` reads the file as bytes — a stray BOM or CP-1252 byte
        # in our JSON would produce a Graph 400 that is painful to
        # diagnose. Bypass Set-Content's encoding machinery entirely by
        # writing bytes through .NET.
        [System.IO.File]::WriteAllText($tempFile, $patchBody, [System.Text.UTF8Encoding]::new($false))
        az rest --method PATCH `
            --uri "https://graph.microsoft.com/v1.0/users/$($existing.id)" `
            --body "@$tempFile" `
            --headers "Content-Type=application/json" `
            --output none
        if ($LASTEXITCODE -ne 0) {
            Write-Error "  Failed to PATCH user $upn (az rest exit $LASTEXITCODE)"
            exit 1
        }
    } finally {
        Remove-Item -Path $tempFile -Force -ErrorAction SilentlyContinue
    }

    # 3) Verify the policy stuck before we hand the password to the operator.
    $verifyRaw = az rest --method GET `
        --uri "https://graph.microsoft.com/v1.0/users/$($existing.id)`?`$select=passwordPolicies,lastPasswordChangeDateTime" `
        2>&1
    if ($LASTEXITCODE -ne 0) {
        Write-Error "Graph GET (verify) for $upn failed (az rest exit $LASTEXITCODE):`n$verifyRaw"
        exit 1
    }
    try {
        $verify = $verifyRaw | ConvertFrom-Json -ErrorAction Stop
    } catch {
        Write-Error "Graph returned a non-JSON verify response for $upn:`n$verifyRaw"
        exit 1
    }
    if ($verify.passwordPolicies -notlike "*DisablePasswordExpiration*") {
        Write-Error ("  passwordPolicies on $upn is '$($verify.passwordPolicies)'; expected DisablePasswordExpiration. " +
            "Graph accepted the PATCH but did not persist the policy — refusing to advertise this password as long-lived. " +
            "Re-run after confirming the signed-in account has User Administrator (or stronger) on the tenant.")
        exit 1
    }

    Write-Host "  ✓ Password reset; expiration disabled (last change now: $($verify.lastPasswordChangeDateTime))" -ForegroundColor Green

    $results += [PSCustomObject]@{
        Upn          = $upn
        SecretName   = $user.GithubSecretName
        NewPassword  = $newPassword
    }
}

# ============================================================================
# Emit the new passwords ONCE. Operator must copy them now.
# ============================================================================

Write-Host ""
Write-Host "╔════════════════════════════════════════════════════════════════╗" -ForegroundColor Magenta
Write-Host "║  NEW PASSWORDS — copy now, then clear your terminal            ║" -ForegroundColor Magenta
Write-Host "║  These are printed ONCE and not stored anywhere by this script ║" -ForegroundColor Magenta
Write-Host "╚════════════════════════════════════════════════════════════════╝" -ForegroundColor Magenta
Write-Host ""

foreach ($r in $results) {
    Write-Host "GitHub secret: $($r.SecretName)" -ForegroundColor Yellow
    Write-Host "User:          $($r.Upn)" -ForegroundColor Gray
    Write-Host "Password:      $($r.NewPassword)" -ForegroundColor White
    Write-Host ""
}

Write-Host "Next steps:" -ForegroundColor Cyan
Write-Host "  1. Open https://github.com/jamesconsultingllc/rajfinancial/settings/environments/$( if ($Environment -eq 'dev') { 'development' } else { 'production' } )" -ForegroundColor Gray
Write-Host "  2. Update each TEST_*_PASSWORD secret above" -ForegroundColor Gray
Write-Host "  3. Re-run the failed 'Azure Functions CI/CD' workflow on the most recent develop commit" -ForegroundColor Gray
Write-Host "  4. Clear PowerShell history so the printed passwords don't linger:" -ForegroundColor Gray
Write-Host "       Clear-Host                                            # blank the visible buffer" -ForegroundColor Gray
Write-Host "       Clear-History                                         # current-session history" -ForegroundColor Gray
Write-Host "       Remove-Item (Get-PSReadlineOption).HistorySavePath -Force -ErrorAction SilentlyContinue  # PSReadLine on-disk history" -ForegroundColor Gray
Write-Host "       # On macOS/Linux pwsh, also clear the shell that launched pwsh:" -ForegroundColor Gray
Write-Host "       # zsh:  fc -p; history -c          bash:  history -c && history -w" -ForegroundColor Gray
Write-Host ""
