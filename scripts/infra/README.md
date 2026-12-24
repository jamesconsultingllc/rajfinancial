# RAJ Financial - Infrastructure Setup Guide

This guide explains how to deploy the complete RAJ Financial environment including Azure infrastructure and Entra External ID configuration.

## Architecture Overview

```
┌─────────────────────────────────────────────────────────────────────────┐
│                         RAJ Financial Platform                          │
├─────────────────────────────────────────────────────────────────────────┤
│                                                                         │
│  ┌─────────────────┐         ┌─────────────────┐                        │
│  │  Blazor WASM    │  HTTPS  │  Azure          │                        │
│  │  Static Web App │◄───────►│  Functions API  │                        │
│  └────────┬────────┘         └────────┬────────┘                        │
│           │                           │                                 │
│           │ OIDC                      │ Managed Identity                │
│           ▼                           ▼                                 │
│  ┌─────────────────┐         ┌─────────────────┐                        │
│  │  Entra          │         │  Azure SQL      │                        │
│  │  External ID    │         │  (Free Tier)    │                        │
│  └─────────────────┘         └─────────────────┘                        │
│                                       │                                 │
│                              ┌────────┴────────┐                        │
│                              ▼                 ▼                        │
│                     ┌──────────────┐  ┌──────────────┐                  │
│                     │  Key Vault   │  │  Redis Cache │                  │
│                     │  (Secrets)   │  │  (Sessions)  │                  │
│                     └──────────────┘  └──────────────┘                  │
│                                                                         │
└─────────────────────────────────────────────────────────────────────────┘
```

## Prerequisites

1. **Azure CLI** - [Install](https://aka.ms/install-azure-cli)
2. **PowerShell 7+** - [Install](https://aka.ms/install-powershell)
3. **Azure Subscription** - With permissions to create resources
4. **Entra External ID Tenants** - Dev and Prod tenants already created

## Quick Start

### Deploy Development Environment

```powershell
cd scripts/infra

# Full deployment (infrastructure + Entra)
.\deploy-environment.ps1 -Environment dev

# Infrastructure only
.\deploy-environment.ps1 -Environment dev -SkipEntra

# Entra configuration only
.\deploy-environment.ps1 -Environment dev -SkipInfra
```

### Deploy Production Environment

```powershell
# Preview only: an infrastructure what-if. Nothing is changed and no later step runs
.\deploy-environment.ps1 -Environment prod

# Deploy the infrastructure (what-if first), then a dry run of the Entra step
.\deploy-environment.ps1 -Environment prod -Apply

# Make the Entra app registration changes too
.\deploy-environment.ps1 -Environment prod -Apply -ApplyEntra

# Also set up GitHub sign-in (off for prod by default, see below)
.\deploy-environment.ps1 -Environment prod -Apply -ConfigureGitHubSignIn
```

Dev and prod use one Azure subscription on purpose; each has its own resource group. The database step needs
the [Go sqlcmd](https://aka.ms/go-sqlcmd). If it is missing or is the older ODBC one, the script stops
before deploying anything: install it, or pass `-SkipSqlAccess` and grant the access by hand.

The summary reports the Entra and GitHub steps separately, and the script exits with an error if the GitHub
step fails. `-ConfigureGitHubSignIn` can't be combined with `-SkipEntra`.

**GitHub sign-in** (`add-entra-federated-credentials.ps1`) creates one federated credential on the SPA app
(`preview` for dev, `production` for prod), grants it `Application.ReadWrite.OwnedBy` and makes it an owner
of that app. The dev deployment does this on each run; prod does it only with `-ConfigureGitHubSignIn`. See
[README-ENTRA-OIDC.md](../README-ENTRA-OIDC.md) for what the workflows need and how to narrow it.

## What Gets Created

### Azure Infrastructure (per environment)

| Resource | Dev Name | Prod Name | Purpose |
|----------|----------|-----------|---------|
| Resource Group | `raj-financial-dev-rg` | `raj-financial-prod-rg` | Container for all resources |
| SQL Server | `rajfinancial-dev` | `rajfinancial` | Database server (Entra-only auth) |
| SQL Database | `rajfinancial` | `rajfinancial` | Free tier (dev) / Basic (prod) |
| Function App | `func-rajfinancial-dev` | `func-rajfinancial-prod` | API backend |
| Static Web App | `stapp-rajfinancial-dev` | `stapp-rajfinancial-prod` | Blazor WASM frontend |
| Storage Account | `strajfinancialdev` | `strajfinancialprod` | Documents and blobs |
| Key Vault | `kv-rajfinancial-dev` | `kv-rajfinancial-prod` | Test user passwords. Not deployed by `main.bicep`: create it first, or run the test user scripts with `-SkipKeyVault` |
| Redis Cache | `redis-rajfinancial-dev` | `redis-rajfinancial-prod` | Session state |
| App Insights | `appi-rajfinancial-dev` | `appi-rajfinancial-prod` | Monitoring |

### Entra External ID (per tenant)

| Item | Dev Tenant | Prod Tenant |
|------|------------|-------------|
| Tenant Domain | `rajfinancialdev.onmicrosoft.com` | `rajfinancialprod.onmicrosoft.com` |
| SPA App | `rajfinancial-spa-dev` | `rajfinancial-spa` |
| API App | `rajfinancial-api-dev` | `rajfinancial-api` |
| App Roles | Client, Administrator | Client, Administrator |
| OAuth2 Scopes | user_impersonation, Accounts.Read, Accounts.ReadWrite | Same |

## Security Model

### Managed Identity (No Secrets!)

All Azure resources use **Managed Identity** for authentication:

```
Function App ──► Managed Identity ──► SQL Database
                                  ──► Key Vault
                                  ──► Storage Account
                                  ──► Redis Cache
```

**Connection strings contain NO SECRETS:**
```
Server=tcp:rajfinancial-dev.database.windows.net,1433;
Database=rajfinancial;
Authentication=Active Directory Default;
Encrypt=True;
```

### Entra External ID Roles

| Role | Description | Permissions |
|------|-------------|-------------|
| **Client** | Standard user | Own data, grant access to others |
| **Administrator** | Platform staff | System-wide access |

Fine-grained access (spouses, CPAs, attorneys) is handled through **DataAccessGrant** entities, not app roles.

## Individual Scripts

### `register-entra-apps.ps1`

Registers SPA and API applications in Entra External ID:

```powershell
# Basic registration (outputs config)
.\register-entra-apps.ps1 -Environment dev

# Production: list the planned changes without making them
.\register-entra-apps.ps1 -Environment prod

# Production: make them
.\register-entra-apps.ps1 -Environment prod -Apply

# Register apps and update the API client ID in the Bicep parameter file
.\register-entra-apps.ps1 -Environment dev -UpdateBicepParams
```

**Parameters:**
| Parameter | Description |
|-----------|-------------|
| `-Environment` | Required. `dev` or `prod` |
| `-SpaClientId` | Client ID of the SPA app (defaults to the one in `entra-config-{env}.json`) |
| `-CreateRecordedApps` | Create an app whose recorded client ID no app has |
| `-UpdateBicepParams` | Auto-update `infra/parameters/{env}.bicepparam` |
| `-Apply` | Make the changes in `prod`. Without it a `prod` run only reads and lists them. `dev` applies without it |
| `-WhatIf` | Dry run in either environment |
| `-VerifyDelaySeconds` | Pause between attempts to read a change back (default 5) |

**How it changes an existing registration:**
- It merges. App roles, scopes, identifier URIs, redirect URIs and requested permissions that are already
  there are kept, missing ones are added, and only the roles and scopes the script defines are updated.
- It never removes or disables anything. It lists what is live but not in its config.
- It changes an app only when it finds it by its recorded client ID (parameter file for the API,
  `-SpaClientId` or `entra-config-{env}.json` for the SPA), so a renamed app is not duplicated and an app
  that merely has the same name is never taken over. The plan shows each matched app's name and client ID.
- It stops before changing anything if a role or scope matches by value or by ID but not both, if the ID
  and the name point to different apps, if an app has the name but no ID is recorded, if another app holds
  the identifier URI, or if an app is missing and `-CreateRecordedApps` is not given. A brand-new API app gets a new client ID: put it in
  the parameter file (`-UpdateBicepParams` does) before running the script again.
- It reads each app again just before changing it, and after the change checks that nothing listed
  before is missing. Graph has no conditional update, so a change made between that read and the write is
  overwritten: **do not edit these apps in the Entra portal while the script runs.**
- A scope that is admin-only (`type` `Admin`) stays admin-only, and a disabled entry stays disabled. Both
  are reported.
- A consent grant that lacks a scope gets it added, keeping the scopes it has.
- Scope IDs are the ones in the script. If a live scope was created with another ID, the script stops:
  change the script to the live ID, not the registration.
- Any failed Azure CLI call, or a change that doesn't show when read back, ends the script with an error.
**Creates:**
- SPA app with redirect URIs
- API app with OAuth2 scopes
- App roles (Client, Administrator, Advisor)
- Service principals

The script stores nothing in Key Vault: nothing in this repository reads Entra identifiers from there.
The app's settings come from the Bicep parameter files.

### `create-test-users.ps1` and `reset-test-user-passwords.ps1`

Create the ROPC test users, or give them new passwords:

```powershell
.\create-test-users.ps1 -Environment dev -AzureSubscriptionId "<id>"
.\reset-test-user-passwords.ps1 -Environment dev -AzureSubscriptionId "<id>"

# Production only reads and lists unless -Apply is given
.\reset-test-user-passwords.ps1 -Environment prod
.\reset-test-user-passwords.ps1 -Environment prod -Apply -AzureSubscriptionId "<id>"
```

Passwords are never printed: they are stored in Key Vault (or, with `-SkipKeyVault`, you supply them).
Production gets no test administrator, and the reset leaves an existing one alone; creating the users warns
if one exists.

### `configure-sql-access.ps1`

Grants the Function App's Managed Identity access to SQL Database:

```powershell
.\configure-sql-access.ps1 -Environment dev
```

It stops unless the Azure CLI's current account is in the environment's subscription and tenant, both set in `azure-subscription.ps1`. Select it first with `az account set --subscription <id>`.

Executes T-SQL to:
- Create database user from external provider
- Assign db_datareader and db_datawriter roles
- (Dev only) Assign db_ddladmin for EF Core migrations

### `add-entra-federated-credentials.ps1`

Adds GitHub OIDC credentials for passwordless CI/CD:

```powershell
..\add-entra-federated-credentials.ps1 `
    -Environment dev `
    -EntraTenantId "496527a2-41f8-4297-a979-c916e7255a22" `
    -AppClientId "<spa-app-client-id>"
```

## App Role GUIDs

`infra/parameters/<environment>.bicepparam` is the source of truth. The scripts read the tenant and
role identifiers from it through `entra-environment.ps1`. The tables and config files here are
copies, checked by `EntraIdentifierInvariantsTests`.

### Development

| Role | GUID |
|------|------|
| Client | `bc34bd6c-38b8-46a6-9d4c-d338afeea81f` |
| Administrator | `2202014c-e4b9-4ab9-9e6a-4cc53e13598f` |
| Advisor | `4e553302-8f00-43ff-a903-359adb9de807` |

### Production

| Role | GUID |
|------|------|
| Client | `45b703ca-e11c-43b5-bb49-3d8843775793` |
| Administrator | `073dcf8c-01ab-497e-9cf0-7c4422830793` |
| Advisor | `fb5b3be7-e8b3-40df-8160-9ac5099b947b` |

## Post-Deployment Configuration

After running `deploy-environment.ps1`:

1. **Update Client Configuration**
   ```json
   // src/Client/wwwroot/appsettings.Development.json
   {
     "AzureAd": {
       "Authority": "https://rajfinancialdev.ciamlogin.com/",
       "ClientId": "<spa-app-id-from-output>"
     }
   }
   ```

2. **Update API Configuration**
   ```json
   // src/Api/local.settings.json
   {
     "Values": {
       "SqlConnectionString": "Server=tcp:rajfinancial-dev.database.windows.net,1433;Database=rajfinancial;Authentication=Active Directory Default;Encrypt=True;"
     }
   }
   ```

3. **Grant Admin Consent**
   - Go to Entra portal → App registrations → SPA app → API permissions
   - Click "Grant admin consent"

4. **Add GitHub Secrets**
   - `ENTRA_DEV_TENANT_ID`
   - `ENTRA_CLIENT_ID`
   - `AZURE_SUBSCRIPTION_ID`

## Troubleshooting

### "Not logged into correct tenant"

```powershell
az login --tenant <tenant-id> --allow-no-subscriptions
```

### "SQL access denied"

Ensure you're in the SQL Administrators Entra group, then run:
```powershell
.\configure-sql-access.ps1 -Environment dev
```

### "App registration already exists"

The script handles this gracefully - it will update the existing registration.

## Cost Estimates

### Development Environment

| Resource | SKU | Monthly Cost |
|----------|-----|--------------|
| SQL Database | Free | $0 |
| Function App | Consumption | ~$0 (free tier) |
| Static Web App | Free | $0 |
| Redis Cache | Basic C0 | ~$16 |
| Key Vault | Standard | ~$0.03/operation |
| Storage | LRS | ~$0.02/GB |
| **Total** | | **~$20/month** |

### Production Environment

| Resource | SKU | Monthly Cost |
|----------|-----|--------------|
| SQL Database | Basic | ~$5 |
| Function App | EP1 | ~$150 |
| Static Web App | Free | $0 |
| Redis Cache | Standard C0 | ~$40 |
| Key Vault | Standard | ~$1 |
| Storage | LRS | ~$5 |
| **Total** | | **~$200/month** |
