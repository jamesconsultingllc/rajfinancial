# Setting Up Entra External ID OIDC for GitHub Actions

This guide will help you configure OIDC authentication so GitHub Actions can manage your Entra External ID app registrations without requiring interactive login.

## Prerequisites

- **Azure CLI** installed ([Install guide](https://learn.microsoft.com/cli/azure/install-azure-cli))
- **PowerShell** (Windows built-in or [PowerShell Core](https://github.com/PowerShell/PowerShell))
- **Permissions** in your Entra External ID tenant:
  - Application Administrator, Cloud Application Administrator, or Global Administrator
  - Privileged Role Administrator or Global Administrator, to grant a Microsoft Graph application permission

## Step 1: Get Your Entra External ID Tenant ID

If you don't already have it, get your Entra External ID tenant ID:

1. Go to [Microsoft Entra Admin Center](https://entra.microsoft.com/)
2. Navigate to **Settings > Tenant properties**
3. Copy the **Tenant ID**

## Step 2: Get Your App Registration Client ID

Get the Client ID from your existing `rajfinancial-spa-dev` app registration:

1. Go to [Microsoft Entra Admin Center](https://entra.microsoft.com/)
2. Navigate to **Applications > App registrations**
3. Find **rajfinancial-spa-dev**
4. Copy the **Application (client) ID**

## Step 3: Run the Setup Script

Open PowerShell and run:

```powershell
cd D:\Code\rajfinancial\scripts

.\add-entra-federated-credentials.ps1 -Environment dev -EntraTenantId "YOUR-ENTRA-TENANT-ID" -AppClientId "YOUR-APP-CLIENT-ID"
```

**Example:**
```powershell
.\add-entra-federated-credentials.ps1 `
    -Environment dev `
    -EntraTenantId "12345678-1234-1234-1234-123456789abc" `
    -AppClientId "a1b2c3d4-e5f6-7890-abcd-ef1234567890"
```

### What the Script Does

1. Signs in to your Entra External ID tenant and confirms it is the one asked for
2. Finds your existing app registration (`rajfinancial-spa-dev`)
3. Creates its service principal if needed and makes it an owner of the app
4. Grants it **Application.ReadWrite.OwnedBy**
5. Creates one federated credential: `preview` for dev, `production` for prod
6. Reads all of it back

It stops before changing anything if a credential with that name or subject differs from what it expects,
and any failed step ends it with an error. Fix the cause and run it again.

## Step 4: Add GitHub Secrets

After the script completes, it will output values to add to GitHub.

### Add Secrets to GitHub

1. Go to: [https://github.com/jamesconsultingllc/rajfinancial/settings/secrets/actions](https://github.com/jamesconsultingllc/rajfinancial/settings/secrets/actions)

2. Click **New repository secret**

3. Add the following secrets:

| Secret Name | Value | Notes |
|------------|--------|-------|
| `ENTRA_CLIENT_ID` | *(from script output)* | Application (Client) ID |
| `ENTRA_DEV_TENANT_ID` | *(your Entra tenant ID)* | May already exist |

**Example output from script:**
```
📋 Add these secrets to your GitHub repository:

  Secret Name: ENTRA_CLIENT_ID
  Secret Value: a1b2c3d4-e5f6-7890-abcd-ef1234567890

  Secret Name: ENTRA_DEV_TENANT_ID
  Secret Value: 12345678-1234-1234-1234-123456789abc
  (This may already exist)
```

## Step 5: Verify Setup

The [Static Web Apps workflow](../.github/workflows/azure-static-web-apps-gray-cliff-072f3b510.yml) manages the SPA redirect URIs with OIDC in its **Sync preview sign-in redirects** job:

- After each preview deploy, including `develop`, the job adds the preview URL as a SPA redirect URI.
- It also runs after a failed preview deploy, because the deploy may have evicted another preview before failing.
- When a pull request closes, it removes the pull request preview's redirect URI. A merged branch's preview loses its redirect URI once Azure has deleted the preview.
- Each run also removes redirect URIs for previews that no longer exist, such as evicted ones. The `develop` redirect URI and redirect URIs that aren't this Static Web App's previews are never changed.
- The job runs in the `preview` GitHub environment, so it signs in with the `github-oidc-preview` federated credential in both the Azure and the Entra External ID tenants.
- [The redirect URI planner](../.github/scripts/preview-redirect-uris.cjs) works out the new list. If the current list or the environment list can't be read, the job fails without changing anything.

## Step 6: Test the Workflow

A push deploys only when the client, the Shared project or the workflow changes. To test the sign-in without a code change, push a branch and run the workflow manually from it:

```bash
git checkout develop
git pull
git checkout -b feature/test-oidc-setup
git push -u origin feature/test-oidc-setup
gh workflow run azure-static-web-apps-gray-cliff-072f3b510.yml --ref feature/test-oidc-setup
```

### Expected Behavior

1. The workflow runs without prompting for a device code sign-in
2. The client builds, its unit tests pass, and a preview environment named after the branch is deployed. The name is the branch name in lowercase, without non-alphanumeric characters, cut to 16 characters. For `feature/test-oidc-setup`, the preview URL is `https://gray-cliff-072f3b510-featuretestoidcs.centralus.azurestaticapps.net/`
3. The preview URL is added to the SPA app registration's redirect URIs

### Verify in Azure

Check that the redirect URI was added:

1. Go to [Microsoft Entra Admin Center](https://entra.microsoft.com/)
2. Navigate to **Applications > App registrations**
3. Find your SWA app registration (the one with `ENTRA_SPA_APP_OBJECT_ID`)
4. Click **Authentication**
5. Verify the preview URL was added to redirect URIs

## Troubleshooting

### Error: "AADSTS700016: Application not found in the directory"

**Cause:** The `ENTRA_CLIENT_ID` secret is incorrect or not set.

**Fix:**
1. Verify the secret value matches the output from the setup script
2. Re-run the setup script if needed

### Error: "Insufficient privileges to complete the operation"

**Cause:** The service principal hasn't been granted the permission, or isn't an owner of the SPA app registration.

**Fix:** Run `add-entra-federated-credentials.ps1` again. It adds whichever is missing.

### Error: "Couldn't find 'web' in ''" or the redirect URI sync can't read the app

**Cause:** The `ENTRA_SPA_APP_OBJECT_ID` secret doesn't identify the SPA app registration.

**Fix:** Verify that the `ENTRA_SPA_APP_OBJECT_ID` secret is the **Object ID** (not Client ID) of your app registration.

## Security Considerations

### What is OIDC?

OIDC (OpenID Connect) authentication eliminates the need for storing long-lived secrets. Instead:

- GitHub Actions gets a short-lived token from GitHub's OIDC provider
- Azure validates the token matches the federated credential
- Token expires after the workflow completes

### Federated Credential

The setup script creates one credential per tenant:

| Environment | Credential | Subject Identifier |
|-------------|------------|--------------------|
| `dev` | `github-oidc-preview` | `repo:jamesconsultingllc/rajfinancial:environment:preview` |
| `prod` | `github-oidc-production` | `repo:jamesconsultingllc/rajfinancial:environment:production` |

The Static Web Apps workflow signs in to the dev tenant from the `preview` environment, including for
`develop`. No workflow currently signs in to the prod tenant.

### Permissions

The identity gets **Application.ReadWrite.OwnedBy** and owns the SPA app registration, so it can read and
update that app. No long-lived secret is stored in GitHub. A branch policy on the GitHub environment limits
which branches can use the credential.

An app created by the removed `setup-entra-oidc.ps1`, or set up by an earlier version of the script, may still hold **Application.ReadWrite.All** and the
`production`, `development` and `preview` credentials. The script lists these and leaves them. After the
redirect URI sync has run successfully with the new setup, remove what is unused: the extra credentials
under **Certificates & secrets**, and the permission both on the app registration and under
**Enterprise applications > Permissions**.

## Additional Resources

- [Azure OIDC with GitHub Actions](https://learn.microsoft.com/azure/developer/github/connect-from-azure)
- [Federated Identity Credentials](https://learn.microsoft.com/entra/workload-id/workload-identity-federation)
- [GitHub OIDC with Azure](https://docs.github.com/actions/deployment/security-hardening-your-deployments/configuring-openid-connect-in-azure)

## Support

If you encounter issues:

1. Check the [Troubleshooting](#troubleshooting) section above
2. Review GitHub Actions logs for detailed error messages
3. Verify all secrets are configured correctly
4. Ensure federated credentials were created successfully

---

**Last Updated:** 2026-12-23
**Script Version:** 2.0.0
