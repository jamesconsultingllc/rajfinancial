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
# Infrastructure, then a dry run of the Entra step: it lists changes and makes none
.\deploy-environment.ps1 -Environment prod

# Make the Entra app registration changes too
.\deploy-environment.ps1 -Environment prod -ApplyEntra

# Also set up GitHub sign-in (off for prod by default, see below)
.\deploy-environment.ps1 -Environment prod -ConfigureGitHubSignIn
```

**GitHub sign-in** (`add-entra-federated-credentials.ps1`) creates federated credentials for the
`production`, `development` and `preview` GitHub environments on the SPA app and grants it
`Application.ReadWrite.All`, which covers every app registration in the tenant. The dev deployment does
this on each run; prod does it only with `-ConfigureGitHubSignIn`. See
[README-ENTRA-OIDC.md](../README-ENTRA-OIDC.md) for what the workflows need and how to narrow it.

## What Gets Created

### Azure Infrastructure (per environment)

| Resource | Dev Name | Prod Name | Purpose |
|----------|----------|-----------|---------|
| Resource Group | `rg-rajfinancial-dev` | `rg-rajfinancial-prod` | Container for all resources |
| SQL Server | `sql-rajfinancial-dev` | `sql-rajfinancial-prod` | Database server (Entra-only auth) |
| SQL Database | `sqldb-rajfinancial-dev` | `sqldb-rajfinancial-prod` | Free tier (dev) / Basic (prod) |
| Function App | `func-rajfinancial-dev` | `func-rajfinancial-prod` | API backend |
| Static Web App | `stapp-rajfinancial-dev` | `stapp-rajfinancial-prod` | Blazor WASM frontend |
| Storage Account | `strajfinancialdev` | `strajfinancialprod` | Documents and blobs |
| Key Vault | `kv-rajfinancial-dev` | `kv-rajfinancial-prod` | Secrets management |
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
Server=tcp:sql-rajfinancial-dev.database.windows.net,1433;
Database=sqldb-rajfinancial-dev;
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

Registers SPA and API applications in Entra External ID and optionally stores IDs in Key Vault:

```powershell
# Basic registration (outputs config, stores in Key Vault)
.\register-entra-apps.ps1 -Environment dev

# Production: list the planned changes without making them
.\register-entra-apps.ps1 -Environment prod

# Production: make them
.\register-entra-apps.ps1 -Environment prod -Apply -AzureSubscriptionId "your-subscription-id"

# Full automation: register apps, store in Key Vault, update Bicep params
.\register-entra-apps.ps1 -Environment dev `
    -KeyVaultName "kv-rajfinancial-dev" `
    -AzureSubscriptionId "your-subscription-id" `
    -UpdateBicepParams

# Skip Key Vault storage (just register apps)
.\register-entra-apps.ps1 -Environment dev -SkipKeyVault
```

**Parameters:**
| Parameter | Description |
|-----------|-------------|
| `-Environment` | Required. `dev` or `prod` |
| `-KeyVaultName` | Key Vault to store secrets (defaults to `kv-rajfinancial-{env}`) |
| `-AzureSubscriptionId` | Azure subscription for Key Vault access |
| `-UpdateBicepParams` | Auto-update `infra/parameters/{env}.bicepparam` |
| `-SkipKeyVault` | Skip storing secrets in Key Vault |
| `-Apply` | Make the changes in `prod`. Without it a `prod` run only reads and lists them. `dev` applies without it |
| `-WhatIf` | Dry run in either environment |
| `-VerifyDelaySeconds` | Pause between attempts to read a change back (default 5) |

**How it changes an existing registration:**
- It merges. App roles, scopes, identifier URIs, redirect URIs and requested permissions that are already
  there are kept, missing ones are added, and only the roles and scopes the script defines are updated.
- It never removes or disables anything. It lists what is live but not in its config.
- It stops before changing anything if a role or scope matches by value or by ID but not both, or if the
  API app of that name doesn't have the client ID in the parameter file. A brand-new API app gets a new
  client ID: put it in the parameter file (`-UpdateBicepParams` does) before running the script again.
- Scope IDs are the ones in the script. If a live scope was created with another ID, the script stops:
  change the script to the live ID, not the registration.
- Any failed Azure CLI call, or a change that doesn't show when read back, ends the script with an error.
- Key Vault secrets are written on every applying run, unless `-SkipKeyVault` is given.

**Creates:**
- SPA app with redirect URIs
- API app with OAuth2 scopes
- App roles (Client, Administrator, Advisor)
- Service principals

**Stores in Key Vault:**
- `EntraExternalId-TenantId`
- `EntraExternalId-ClientId`
- `EntraExternalId-ServicePrincipalId`
- `EntraExternalId-SpaClientId`
- `AppRoles-Client`
- `AppRoles-Administrator`

### `configure-sql-access.ps1`

Grants the Function App's Managed Identity access to SQL Database:

```powershell
.\configure-sql-access.ps1 -Environment dev
```

Executes T-SQL to:
- Create database user from external provider
- Assign db_datareader and db_datawriter roles
- (Dev only) Assign db_ddladmin for EF Core migrations

### `add-entra-federated-credentials.ps1`

Adds GitHub OIDC credentials for passwordless CI/CD:

```powershell
..\add-entra-federated-credentials.ps1 `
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
       "SqlConnectionString": "Server=tcp:sql-rajfinancial-dev.database.windows.net,1433;Database=sqldb-rajfinancial-dev;Authentication=Active Directory Default;Encrypt=True;"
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
