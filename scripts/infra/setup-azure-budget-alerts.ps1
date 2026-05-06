# ============================================================================
# RAJ Financial - Setup Azure Budget Alerts
# ============================================================================
# Creates idempotent Azure Consumption Budgets at the subscription scope with
# notification thresholds aligned to a $150/month Azure dev credit:
#
#   - 65%  ($97.50)  — informational warning
#   - 85%  ($127.50) — actionable alert (review running resources)
#   - 100% ($150)    — credit-exhausted (forecasted breach)
#   - 110% ($165)    — overage alert (forecast 10% above credit)
#
# Idempotent: re-running updates the existing budget in place (Azure REST PUT
# is upsert-by-name semantics for budgets). Safe to run repeatedly.
#
# Prerequisites:
#   - Azure CLI installed (az --version)
#   - Logged in: az login
#   - Cost Management Reader / Contributor on the subscription
#
# Usage:
#   ./setup-azure-budget-alerts.ps1 -NotificationEmail "you@example.com"
#   ./setup-azure-budget-alerts.ps1 -NotificationEmail "you@example.com" `
#       -MonthlyBudget 200 -BudgetName "rajfinancial-dev-budget"
#
# What it does:
#   1. Resolves current subscription
#   2. Creates / updates a monthly Consumption Budget at subscription scope
#   3. Wires four notification thresholds (65/85/100/110%) to the email
# ============================================================================

[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$NotificationEmail,

    [Parameter(Mandatory = $false)]
    [decimal]$MonthlyBudget = 150,

    [Parameter(Mandatory = $false)]
    [string]$BudgetName = "rajfinancial-monthly-credit",

    [Parameter(Mandatory = $false)]
    [string]$SubscriptionId
)

$ErrorActionPreference = "Stop"

Write-Host "============================================" -ForegroundColor Cyan
Write-Host " Setup Azure Budget Alerts" -ForegroundColor Cyan
Write-Host "============================================" -ForegroundColor Cyan
Write-Host ""

# ---------------------------------------------------------------------------
# Resolve subscription
# ---------------------------------------------------------------------------
if ($SubscriptionId) {
    az account set --subscription $SubscriptionId | Out-Null
}

$subscription = az account show --query "{id:id, name:name}" -o json | ConvertFrom-Json
if (-not $subscription) {
    Write-Error "Not logged in to Azure. Run 'az login' first."
    exit 1
}

Write-Host "Subscription:    $($subscription.name)" -ForegroundColor Yellow
Write-Host "Subscription ID: $($subscription.id)" -ForegroundColor Gray
Write-Host "Budget name:     $BudgetName" -ForegroundColor Yellow
Write-Host "Monthly budget:  `$$MonthlyBudget USD" -ForegroundColor Yellow
Write-Host "Notify email:    $NotificationEmail" -ForegroundColor Yellow
Write-Host ""

# ---------------------------------------------------------------------------
# Validate email format (cheap pre-flight)
# ---------------------------------------------------------------------------
if ($NotificationEmail -notmatch '^[^@\s]+@[^@\s]+\.[^@\s]+$') {
    Write-Error "Notification email '$NotificationEmail' is not a valid email address."
    exit 1
}

# ---------------------------------------------------------------------------
# Build budget payload
# Budgets API: 2024-08-01
# https://learn.microsoft.com/en-us/rest/api/consumption/budgets/create-or-update
# ---------------------------------------------------------------------------

# Budget must start on the 1st of a month (UTC). Use first day of current month.
$now            = (Get-Date).ToUniversalTime()
$startDate      = (Get-Date -Year $now.Year -Month $now.Month -Day 1 `
                    -Hour 0 -Minute 0 -Second 0).ToUniversalTime()
$startIso       = $startDate.ToString("yyyy-MM-ddTHH:mm:ssZ")
# Azure requires expirationDate < 10 years from start; 5y is plenty for dev.
$expirationIso  = $startDate.AddYears(5).ToString("yyyy-MM-ddTHH:mm:ssZ")

$thresholds = @(
    @{ Name = "warning-65"; Threshold = 65;  Type = "Actual"     },
    @{ Name = "alert-85";   Threshold = 85;  Type = "Actual"     },
    @{ Name = "credit-100"; Threshold = 100; Type = "Forecasted" },
    @{ Name = "over-110";   Threshold = 110; Type = "Forecasted" }
)

$notifications = @{}
foreach ($t in $thresholds) {
    $notifications[$t.Name] = @{
        enabled        = $true
        operator       = "GreaterThan"
        threshold      = $t.Threshold
        thresholdType  = $t.Type
        contactEmails  = @($NotificationEmail)
        contactRoles   = @()
        contactGroups  = @()
        locale         = "en-us"
    }
}

$budgetBody = @{
    properties = @{
        category        = "Cost"
        amount          = [decimal]$MonthlyBudget
        timeGrain       = "Monthly"
        timePeriod      = @{
            startDate      = $startIso
            endDate        = $expirationIso
        }
        notifications   = $notifications
    }
} | ConvertTo-Json -Depth 10

# ---------------------------------------------------------------------------
# Use a temp file for the JSON body (per AGENTS.md script conventions —
# avoids inline JSON quoting hell across PowerShell + bash on different OSes)
# ---------------------------------------------------------------------------
$tempBody = New-TemporaryFile
try {
    Set-Content -Path $tempBody.FullName -Value $budgetBody -Encoding utf8

    $apiVersion = "2024-08-01"
    $uri        = "/subscriptions/$($subscription.id)/providers/Microsoft.Consumption/budgets/$($BudgetName)?api-version=$apiVersion"

    Write-Host "Creating / updating budget via Microsoft.Consumption REST API..." -ForegroundColor Yellow
    $result = az rest `
        --method put `
        --url $uri `
        --body "@$($tempBody.FullName)" `
        --headers "Content-Type=application/json" `
        -o json | ConvertFrom-Json

    if (-not $result -or -not $result.id) {
        Write-Error "Budget creation/update failed — empty response from REST API."
        exit 1
    }

    Write-Host "  Budget upserted: $($result.id)" -ForegroundColor Green
} finally {
    Remove-Item $tempBody.FullName -ErrorAction SilentlyContinue
}

# ---------------------------------------------------------------------------
# Verification — read budget back
# ---------------------------------------------------------------------------
Write-Host ""
Write-Host "Verifying budget thresholds..." -ForegroundColor Yellow
$verify = az rest --method get --url $uri -o json | ConvertFrom-Json

if ($verify.properties.amount -ne [decimal]$MonthlyBudget) {
    Write-Warning "Budget amount mismatch — expected $MonthlyBudget, got $($verify.properties.amount)"
}

$verify.properties.notifications.PSObject.Properties | ForEach-Object {
    $n = $_.Value
    $line = "  - {0,-12} threshold={1,3}% type={2,-11} -> {3}" -f `
        $_.Name, $n.threshold, $n.thresholdType, ($n.contactEmails -join ',')
    Write-Host $line -ForegroundColor Gray
}

Write-Host ""
Write-Host "============================================" -ForegroundColor Green
Write-Host " Budget Alerts Configured" -ForegroundColor Green
Write-Host "============================================" -ForegroundColor Green
Write-Host ""
Write-Host "Subscription: $($subscription.name)" -ForegroundColor White
Write-Host "Budget:       $BudgetName ($MonthlyBudget USD/month)" -ForegroundColor White
Write-Host "Notify:       $NotificationEmail" -ForegroundColor White
Write-Host ""
Write-Host "Re-run anytime — the script is idempotent (REST PUT is upsert)." -ForegroundColor Gray
Write-Host ""
Write-Host "Manage in portal:" -ForegroundColor Gray
Write-Host "  https://portal.azure.com/#blade/Microsoft_Azure_CostManagement/Menu/budgets" -ForegroundColor Gray
Write-Host ""
