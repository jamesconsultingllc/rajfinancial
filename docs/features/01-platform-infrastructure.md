# 01 — Platform Infrastructure

> [!WARNING]
> **BYOK references are deprecated as of AB#682 (May 2026).** Any row in the
> tier matrix below that mentions "BYOK" (Free-tier AI / Statement parsing /
> Bring Your Own Key) is superseded. The platform is moving to single-tier,
> platform-managed AI; see [`09-ai-insights.md`](09-ai-insights.md) for the
> current banner and AB#683 (Foundry) / AB#684 (Anthropic removal) for the
> rewrite tracking.

> Tech stack, Azure resources, project structure, middleware, error handling, CI/CD, environments.

**ADO Tracking:** [Epic #265 — 01 - Platform Infrastructure](https://dev.azure.com/jamesconsulting/c21b4869-5c21-461b-9a0b-ab984e08a088/_workitems/edit/265)

| # | Feature | State |
|---|---------|-------|
| [268](https://dev.azure.com/jamesconsulting/c21b4869-5c21-461b-9a0b-ab984e08a088/_workitems/edit/268) | Managed Identity & Azure Service Auth | In Progress |
| [434](https://dev.azure.com/jamesconsulting/c21b4869-5c21-461b-9a0b-ab984e08a088/_workitems/edit/434) | Performance Optimization | New |
| [436](https://dev.azure.com/jamesconsulting/c21b4869-5c21-461b-9a0b-ab984e08a088/_workitems/edit/436) | Accessibility & UX Polish | New |
| [453](https://dev.azure.com/jamesconsulting/c21b4869-5c21-461b-9a0b-ab984e08a088/_workitems/edit/453) | Production Infrastructure | New |
| [454](https://dev.azure.com/jamesconsulting/c21b4869-5c21-461b-9a0b-ab984e08a088/_workitems/edit/454) | Monitoring & Observability | New |
| [455](https://dev.azure.com/jamesconsulting/c21b4869-5c21-461b-9a0b-ab984e08a088/_workitems/edit/455) | User Documentation | New |

---

## Technology Stack

### Runtime & Frameworks

| Component | Technology | Version |
|-----------|-----------|---------|
| **API Runtime** | .NET (Isolated Worker) | net10.0 |
| **Client Runtime** | React + TypeScript | React 18, TS 5.x |
| **Build Tool** | Vite | 6.4.x |
| **CSS** | Tailwind CSS | 3.x |
| **UI Components** | shadcn/ui + Radix | Latest |
| **State/Data** | TanStack Query | v5 |
| **Auth (Client)** | MSAL React | @azure/msal-react |
| **Auth (API)** | Microsoft.Identity.Web | Latest |
| **Database** | Azure SQL + EF Core | EF Core 10.x |
| **Caching** | Azure Redis Cache | AAD Auth |
| **Secrets** | Azure Key Vault | Managed Identity |
| **Hosting (Client)** | Azure Static Web Apps | Free tier |
| **Hosting (API)** | Azure Functions (Standalone) | Consumption plan |
| **Serialization** | System.Text.Json + MemoryPack | Built-in + source-generated |
| **AI** | Claude API (Anthropic) | claude-sonnet-4-5-20250929 |
| **Account Linking** | Plaid | Premium tier only |
| **IaC** | Bicep | Latest |
| **Observability** | Application Insights | WorkerService SDK |

> **Architecture**: Standalone Azure Functions (not SWA-linked) for Managed Identity support.  
> **Serialization**: System.Text.Json for HTTP APIs; MemoryPack for binary DTO generation.  
> **UI Framework**: React + Vite + Tailwind. No Blazor, Syncfusion, or Fluxor.

### Key NuGet Packages (API)

| Package | Purpose |
|---------|---------|
| `Microsoft.Azure.Functions.Worker` | Isolated worker model |
| `Microsoft.Azure.Functions.Worker.Extensions.Http.AspNetCore` | HTTP triggers |
| `Microsoft.EntityFrameworkCore.SqlServer` | SQL Server provider |
| `FluentValidation` | Request validation |
| `Azure.Identity` | Azure AD / Managed Identity |
| `Azure.Security.KeyVault.Secrets` | Key Vault access |
| `Going.Plaid` | Plaid account aggregation |
| `Anthropic.SDK` | Claude AI integration |
| `Microsoft.ApplicationInsights.WorkerService` | Telemetry |
| `Microsoft.Extensions.Caching.StackExchangeRedis` | Redis caching |

### Key npm Packages (Client)

| Package | Purpose |
|---------|---------|
| `react`, `react-dom` | UI framework |
| `@azure/msal-browser`, `@azure/msal-react` | Entra auth |
| `@tanstack/react-query` | Server state management |
| `tailwindcss` | Utility-first CSS |
| `react-i18next`, `i18next` | Localization |
| `react-router-dom` | Client-side routing |
| `lucide-react` | Icons |
| `recharts` | Charts and data visualization |

---

## Solution Structure

> **Architecture**: Simplified 2-layer structure (`Api` + `Shared`) — no separate Core or Infrastructure projects.

```
src/
├── Api/                        # Azure Functions API (net10.0)
│   ├── Configuration/          # App configuration helpers
│   ├── Data/                   # EF Core DbContext, migrations, interceptors
│   │   └── Migrations/         # Database migrations
│   ├── Functions/              # HTTP trigger functions (one folder per feature)
│   │   └── Assets/             # Asset CRUD endpoints
│   ├── Middleware/              # Auth, validation, error handling
│   │   ├── Authorization/      # RequireAuthentication, RequireRole attributes
│   │   ├── Content/            # Content negotiation & serialization
│   │   └── Exception/          # Custom exception types
│   ├── Services/               # Business logic (interface + impl per feature)
│   │   ├── AssetService/
│   │   ├── Authorization/
│   │   ├── ClientManagement/
│   │   └── UserProfile/
│   ├── Validators/             # FluentValidation validators
│   └── Program.cs              # Host configuration
├── Shared/                     # Shared entities, DTOs, contracts (multi-target net9.0;net10.0)
│   ├── Entities/               # EF Core entities & domain enums
│   └── Contracts/              # Request/response DTOs & error codes (per feature)
│       ├── Assets/
│       └── Auth/
├── Client/                     # React + Vite + TypeScript
│   ├── src/
│   │   ├── assets/             # Static assets (images, fonts)
│   │   ├── auth/               # MSAL auth config, AuthProvider, ProtectedRoute
│   │   ├── components/         # Reusable UI components
│   │   │   ├── dashboard/      # Dashboard-specific components
│   │   │   └── ui/             # shadcn/ui primitives
│   │   ├── data/               # Mock data (temporary, pre-API integration)
│   │   ├── generated/          # Auto-generated code (MemoryPack readers/writers)
│   │   ├── hooks/              # Custom React hooks
│   │   ├── lib/                # Utilities
│   │   ├── pages/              # Route-level page components
│   │   ├── services/           # API client services
│   │   ├── test/               # Test setup & utilities
│   │   └── types/              # TypeScript interfaces
│   └── public/                 # Static assets & staticwebapp.config.json
tests/
├── Api.Tests/                  # API unit tests (xUnit, net10.0)
│   ├── Configuration/
│   ├── Contracts/
│   ├── Functions/
│   ├── Middleware/
│   ├── Services/
│   └── Validators/
├── IntegrationTests/           # BDD integration tests (Reqnroll, net10.0)
│   ├── Features/               # Gherkin feature files
│   ├── StepDefinitions/
│   └── Support/
└── AcceptanceTests/            # E2E acceptance tests (Reqnroll + Playwright)
    ├── Features/               # Gherkin feature files
    ├── StepDefinitions/
    ├── Pages/                  # Page object models
    ├── Helpers/
    ├── Hooks/
    └── Accessibility/
docs/
├── features/                   # Feature documentation (this folder)
├── ASSET_TYPE_SPECIFICATIONS.md # Master asset type reference
├── TRANSACTION_STORAGE_SPECIFICATION.md # Master transaction reference
└── archive/                    # Archived specs (integrated into feature docs)
infra/
├── main.bicep                  # Orchestrator
├── parameters/
│   ├── dev.bicepparam          # Dev environment
│   └── prod.bicepparam         # Prod environment
└── modules/                    # Individual resource modules
scripts/
└── infra/                      # Infrastructure automation scripts (PowerShell)
```

---

## Tier Model

RAJ Financial uses a **freemium** model with two tiers:

| Limit | Free | Premium |
|-------|------|---------|
| Assets tracked | 10 | Unlimited |
| Document uploads | 5/month | Unlimited |
| Accounts (manual) | 3 | Unlimited |
| Accounts (Plaid live-linked) | — | ✅ Unlimited |
| AI insights | BYOK, 3/month | Platform key, Unlimited |
| Statement parsing | BYOK, 5/month | Platform key, Unlimited |
| Storage | 100 MB | 5 GB |
| Contacts | 5 | Unlimited |
| Data sharing | — | ✅ |
| Historical snapshots | Last 3 months | Full history |

> **BYOK** = Bring Your Own Key. Free-tier users supply their own Claude API key for AI features. Premium users use the platform's key. See [09-ai-insights.md](09-ai-insights.md) for architecture.

---

## Error Handling

### Exception Middleware

All API functions use centralized exception handling via `ExceptionMiddleware`:

```csharp
// RAJFinancial.Api/Middleware/ExceptionMiddleware.cs
namespace RAJFinancial.Api.Middleware;

/// <summary>
/// Catches unhandled exceptions and returns structured ApiError responses.
/// Logs detailed errors internally while returning safe messages externally.
/// </summary>
public class ExceptionMiddleware : IFunctionsWorkerMiddleware
{
    private readonly ILogger<ExceptionMiddleware> _logger;

    public ExceptionMiddleware(ILogger<ExceptionMiddleware> logger)
    {
        _logger = logger;
    }

    public async Task Invoke(FunctionContext context, FunctionExecutionDelegate next)
    {
        try
        {
            await next(context);
        }
        catch (ValidationException ex)
        {
            _logger.LogWarning(ex, "Validation failed for {Function}", context.FunctionDefinition.Name);
            await WriteErrorResponse(context, 400, ErrorCodes.VALIDATION_FAILED, ex.Message);
        }
        catch (NotFoundException ex)
        {
            await WriteErrorResponse(context, 404, ErrorCodes.RESOURCE_NOT_FOUND, ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.LogWarning(ex, "Unauthorized access in {Function}", context.FunctionDefinition.Name);
            await WriteErrorResponse(context, 403, ErrorCodes.AUTH_FORBIDDEN, "Insufficient permissions");
        }
        catch (ConflictException ex)
        {
            await WriteErrorResponse(context, 409, ErrorCodes.RESOURCE_CONFLICT, ex.Message);
        }
        catch (RateLimitException ex)
        {
            _logger.LogWarning("Rate limit exceeded for user in {Function}", context.FunctionDefinition.Name);
            await WriteErrorResponse(context, 429, ErrorCodes.RATE_LIMITED, ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled exception in {Function}", context.FunctionDefinition.Name);
            await WriteErrorResponse(context, 500, ErrorCodes.SERVER_ERROR, "An unexpected error occurred");
        }
    }
}
```

### Custom Exception Types

```csharp
namespace RAJFinancial.Core.Exceptions;

public class NotFoundException : Exception
{
    public string ResourceType { get; }
    public object ResourceId { get; }

    public NotFoundException(string resourceType, object resourceId)
        : base($"{resourceType} with ID '{resourceId}' was not found.")
    {
        ResourceType = resourceType;
        ResourceId = resourceId;
    }
}

public class ConflictException : Exception
{
    public ConflictException(string message) : base(message) { }
}

public class RateLimitException : Exception
{
    public RateLimitException(string message) : base(message) { }
}
```

### Error Codes

```csharp
namespace RAJFinancial.Core.Constants;

/// <summary>
/// Machine-readable error codes for API responses.
/// Frontend maps these to localized messages.
/// </summary>
public static class ErrorCodes
{
    // Auth
    public const string AUTH_REQUIRED = "AUTH_REQUIRED";
    public const string AUTH_FORBIDDEN = "AUTH_FORBIDDEN";
    public const string AUTH_TOKEN_EXPIRED = "AUTH_TOKEN_EXPIRED";
    public const string AUTH_INVALID_TOKEN = "AUTH_INVALID_TOKEN";

    // Validation
    public const string VALIDATION_FAILED = "VALIDATION_FAILED";
    public const string VALIDATION_REQUIRED_FIELD = "VALIDATION_REQUIRED_FIELD";
    public const string VALIDATION_INVALID_FORMAT = "VALIDATION_INVALID_FORMAT";

    // Resources
    public const string RESOURCE_NOT_FOUND = "RESOURCE_NOT_FOUND";
    public const string RESOURCE_CONFLICT = "RESOURCE_CONFLICT";
    public const string RESOURCE_DELETED = "RESOURCE_DELETED";

    // Rate limiting
    public const string RATE_LIMITED = "RATE_LIMITED";

    // Plaid
    public const string PLAID_LINK_FAILED = "PLAID_LINK_FAILED";
    public const string PLAID_SYNC_FAILED = "PLAID_SYNC_FAILED";
    public const string PLAID_ITEM_ERROR = "PLAID_ITEM_ERROR";
    public const string PLAID_REAUTH_REQUIRED = "PLAID_REAUTH_REQUIRED";

    // AI
    public const string AI_SERVICE_UNAVAILABLE = "AI_SERVICE_UNAVAILABLE";
    public const string AI_RATE_LIMITED = "AI_RATE_LIMITED";
    public const string AI_INVALID_KEY = "AI_INVALID_KEY";

    // Tier
    public const string TIER_LIMIT_REACHED = "TIER_LIMIT_REACHED";
    public const string TIER_UPGRADE_REQUIRED = "TIER_UPGRADE_REQUIRED";

    // Server
    public const string SERVER_ERROR = "SERVER_ERROR";
}
```

### API Error Response

```csharp
namespace RAJFinancial.Core.Models;

/// <summary>
/// Structured error response returned by all API endpoints.
/// </summary>
public class ApiErrorResponse
{
    public required string Code { get; set; }
    public required string Message { get; set; }
    public object? Details { get; set; }
    public string? TraceId { get; set; }
}
```

### HTTP Status Code Usage

| Code | Usage |
|------|-------|
| `200` | Successful GET, PUT, PATCH |
| `201` | Successful POST creating a resource |
| `204` | Successful DELETE |
| `400` | Validation errors, malformed request |
| `401` | Missing/invalid authentication |
| `403` | Authenticated but insufficient permissions |
| `404` | Resource not found |
| `409` | Conflict (duplicate, concurrent modification) |
| `422` | Business logic validation failure |
| `429` | Rate limited / tier limit exceeded |
| `500` | Unexpected server error |

---

## Azure Resources

### Resource Naming Convention

| Resource Type | Dev Name | Prod Name |
|---------------|----------|-----------|
| Resource Group | `rg-rajfinancial-dev` | `rg-rajfinancial-prod` |
| Azure SQL Server | `sql-rajfinancial-dev` | `sql-rajfinancial-prod` |
| Azure SQL Database | `sqldb-rajfinancial-dev` | `sqldb-rajfinancial-prod` |
| Azure Functions | `func-rajfinancial-dev` | `func-rajfinancial-prod` |
| Static Web App | `stapp-rajfinancial-dev` | `stapp-rajfinancial-prod` |
| Key Vault | `kv-rajfinancial-dev` | `kv-rajfinancial-prod` |
| Redis Cache | `redis-rajfinancial-dev` | `redis-rajfinancial-prod` |
| Storage Account | `strajfinancialdev` | `strajfinancialprod` |
| App Insights | `appi-rajfinancial-dev` | `appi-rajfinancial-prod` |
| Log Analytics | `log-rajfinancial-dev` | `log-rajfinancial-prod` |

### Managed Identity

All Azure-to-Azure authentication uses **System-Assigned Managed Identity** with `DefaultAzureCredential`:

```csharp
var credential = new DefaultAzureCredential();

// Key Vault
var secretClient = new SecretClient(
    new Uri("https://kv-rajfinancial-dev.vault.azure.net/"),
    credential);

// Azure SQL (connection string)
"Server=sql-rajfinancial-dev.database.windows.net;Database=sqldb-rajfinancial-dev;Authentication=Active Directory Default;"

// Redis with AAD
var configOptions = await ConfigurationOptions.Parse(redisConnectionString)
    .ConfigureForAzureWithTokenCredentialAsync(credential);
```

| Service | Target Resource | Role Assignment |
|---------|-----------------|-----------------|
| Azure Functions | Key Vault | Key Vault Secrets User |
| Azure Functions | Azure SQL | db_datareader, db_datawriter |
| Azure Functions | Redis | Redis Data Contributor |
| Azure Functions | Blob Storage | Storage Blob Data Contributor |

### Key Vault Secrets

| Secret Name | Source | Notes |
|-------------|--------|-------|
| `Plaid--ClientId` | Plaid Dashboard | Per environment |
| `Plaid--Secret` | Plaid Dashboard | Per environment |
| `Claude--ApiKey` | Anthropic Console | Platform key for premium users |
| `AzureAd--TenantId` | Entra Portal | Per environment tenant |
| `AzureAd--ClientId` | Entra Portal | SPA app registration |
| `AzureAd--ApiClientId` | Entra Portal | API app registration |

> SQL and Redis use Managed Identity authentication — no connection string secrets needed.

### Bicep Infrastructure

```
infra/
├── main.bicep                    # Orchestrator
├── parameters/
│   ├── dev.bicepparam            # Dev: tenant 496527a2-...
│   └── prod.bicepparam           # Prod: tenant cc4d96fb-...
└── modules/
    ├── keyvault.bicep            # Key Vault + secrets
    ├── sql.bicep                 # Azure SQL Server + Database
    ├── functions.bicep           # Azure Functions + App Service Plan
    ├── staticwebapp.bicep        # Static Web Apps
    ├── redis.bicep               # Azure Redis Cache
    ├── storage.bicep             # Blob Storage (documents, strategy sources)
    ├── monitoring.bicep          # App Insights + Log Analytics
    └── identity.bicep            # Managed Identities + RBAC assignments
```

Deploy commands:

```powershell
# Deploy to Development
az deployment sub create `
  --location southcentralus `
  --template-file infra/main.bicep `
  --parameters infra/parameters/dev.bicepparam

# Deploy to Production
az deployment sub create `
  --location southcentralus `
  --template-file infra/main.bicep `
  --parameters infra/parameters/prod.bicepparam
```

---

## CI/CD Pipeline

The table lists the GitHub Actions workflows that build and deploy the web client, API and infrastructure.

| Workflow | Trigger | Purpose |
|----------|---------|---------|
| [Static Web Apps CI/CD](../../.github/workflows/azure-static-web-apps-gray-cliff-072f3b510.yml) | Client changes pushed to `main`, `develop`, `feature/**`, `bugfix/**`, `hotfix/**` or `release/**`; pull requests to `main`, `develop` or `release/**`; manual runs | Build and test the client, then deploy it through the reusable [swa-workflows](https://github.com/jamesconsultingllc/swa-workflows) Standard-plan workflow |
| [Infra Release Deploy](../../.github/workflows/infra-release.yml) | Changes to `infra/` pushed to `main`; manual runs | Deploy the Bicep templates. Prod deploys run only from `main` |
| [Azure Functions CI/CD](../../.github/workflows/azure-functions.yml) | Every push to `main`, relevant changes on `develop` and pull requests, manual runs | Build and test the API, migrate the database, deploy and check readiness. Pull requests never migrate or deploy. |

### Production API release order

For every push to `main` and every manual `prod` run, the build generates a full idempotent SQL script. The release does not depend on a diff against `develop`. Dev still uses changed migration paths. Runs queue by target environment so a new push does not replace a waiting migration. GitHub allows [up to 100 pending runs per group](https://docs.github.com/en/actions/how-tos/write-workflows/choose-when-workflows-run/control-workflow-concurrency).

1. **Apply infrastructure.** Infra Release Deploy can run in parallel with the build. Before changing SQL, *Migrate Prod DB* checks that the production Function app has the setting names from [the Functions module](../../infra/modules/functions.bicep), including each [production audience](../../infra/parameters/prod.bicepparam) but not the dev-only seed flag.
2. **Migrate the database.** Run the script even if the release contains no new migrations. EF migration history determines what to apply. A failed, cancelled or skipped migration blocks deployment.
3. **Deploy the API.** *Deploy to Prod* rechecks the settings, deploys the package, then runs the health and warm-up checks. Verify readiness and a signed-in request before the web cutover.

Each settings check makes up to 12 attempts, 10 seconds apart, with a four-minute step limit. It checks names, not values or the outcome of unrelated infrastructure changes. If settings are missing or cannot be listed, check the production infrastructure run and deployment identity. Finish the infrastructure apply, then run Azure Functions CI/CD from `main` with `prod` selected. Do not bypass the migration job.

Outside Development, a missing or blank SQL connection string stops startup instead of selecting in-memory storage. `/api/health/live` reports only that the process is running. `/api/health/ready` checks connectivity on every request and returns HTTP 503 for pending migrations without listing them. Each worker reuses a successful schema check for up to 15 seconds. A new worker checks immediately. If readiness fails, check the migration job and database access before retrying. The probe never applies migrations.

### Static Web Apps deployment

- A push to `main` deploys production. A push to `develop` deploys the `develop` preview environment (`https://gray-cliff-072f3b510-develop.centralus.azurestaticapps.net`). Pushes to other listed branches deploy branch previews.
- A same-repository pull request gets its own preview only when its branch doesn't deploy on push. Fork and Dependabot pull requests never deploy. If a branch has no preview, for example because it was evicted or no listed path changed, run the workflow manually from the branch.
- Closing a pull request closes its preview, and merging it deletes its branch preview. A `release/**` or `hotfix/**` branch loses its preview at its first merge. The `develop` preview is never deleted. When all 10 Standard-plan preview environments are in use, the least recently updated one is deleted.
- After the one-time cutover below, production links `func-rajfinancial-prod` as its API backend, and `develop` links `func-rajfinancial-dev`. Branch previews and pull request previews link no backend, so their `/api` calls don't reach a Function app. Azure links a Function app to only one Static Web App environment and refuses a second link with "Cannot link backend with a preexisting Azure Static Web Apps configuration".
- Linking a Function app that has no App Service authentication gives the Static Web App exclusive access to it. Direct calls, such as the Functions workflow's health checks, then get 401. So before each deploy that links a backend, the workflow checks the Function app's App Service authentication. The deploy stops unless that authentication is on and lets unauthenticated requests through to the API's own token validation.
  - `func-rajfinancial-dev` passes: it uses the Entra External ID provider and allows unauthenticated requests.
  - Set up `func-rajfinancial-prod` the same way before the one-time cutover below, with the Entra External ID tenant and API app registration in `infra/parameters/prod.bicepparam`. Don't link it by hand except in that cutover.
  - "Re-run failed jobs", or re-running one job, keeps a check that passed in an earlier attempt. For production and `develop` deploys, the deploy is then skipped and the run fails. Use "Re-run all jobs" to check again and deploy.
  - Unlinking a backend leaves its *Azure Static Web Apps (Linked)* identity provider on the Function app unless you pass `--remove-backend-auth` to `az staticwebapp backends unlink`. Remove it before linking that app to another environment, or Azure refuses the link.
  - The same check stops the deploy before anything is uploaded when Azure would refuse the link: when the target environment already links another Function app, or when the Function app is still linked elsewhere or keeps that provider.
- Until production links `func-rajfinancial-prod`, `func-rajfinancial-dev` stays linked to production. `develop` deploys stop at that check, and so do production deploys, which leave production as it is. The owner does the one-time cutover by hand with the Azure CLI, in this order. The commands use the Static Web App `rajfinancial` in the `rajfinancial` resource group; without `--environment-name` they act on production. `unlink` removes whatever production links, so before every `unlink`, check that `az staticwebapp backends show -n rajfinancial -g rajfinancial` lists the Function app you mean to unlink.
  1. Check that `func-rajfinancial-prod` is ready, and don't change any link until it is. Step 3 takes production `/api` down, and only a ready app brings it back. It's ready when all of these are true:
     - Its infrastructure is applied, so it has the app settings in `infra/modules/functions.bicep`. A push to `main` runs [Infra Release Deploy](../../.github/workflows/infra-release.yml) only when files under `infra/` changed. Otherwise run it by hand from `main`, for `prod`, with `apply`.
     - It runs the current API: `develop` has been released to `main`, and the [production API release](#production-api-release-order) has succeeded. Start a fresh run if the build artifact has expired after a day.
     - Its App Service authentication is set up as described above.
     - Called directly, `https://func-rajfinancial-prod.azurewebsites.net/api/health/live` and `/api/health/ready` return 200.
     - The production site signs in with the tenant in `infra/parameters/prod.bicepparam`, and asks for one of the API audiences there, which `func-rajfinancial-prod` accepts. The `production` GitHub environment's `AZURE_AD_AUTHORITY`, `AZURE_AD_CLIENT_ID` and `ENTRA_API_SCOPE` secrets set these when the site is built. To check, sign in to the production site and decode the access token's payload on your own machine, for example with PowerShell. Compare its `iss` and `aud` claims with that file. The token grants access to your production account, so never paste it into an online decoder, a ticket or a chat, and sign out afterwards.
  2. Hold deploys to `develop` and `main` until step 5 passes. Tell everyone who can push that `develop` and `main` are frozen, and push to either branch only as step 5 says until it passes. Then disable the workflow: `gh workflow disable "Azure Static Web Apps CI/CD"`. After that, list its `develop` and `main` runs that haven't completed: `gh run list --all --workflow "Azure Static Web Apps CI/CD" --limit 1000 --json databaseId,headBranch,status --jq '.[] | select(.status != "completed" and (.headBranch == "develop" or .headBranch == "main"))'`. Without `--all`, `gh` skips a disabled workflow, and without `--limit` it fetches only the 20 newest runs. Cancel any run that hasn't started with `gh run cancel <run ID>`, wait for any running one to finish, and list again until nothing is left. While production links `func-rajfinancial-dev`, their deploys stop at the backend check. Enable the workflow again with `gh workflow enable "Azure Static Web Apps CI/CD"` just before step 5. While it's disabled it doesn't run for any branch or pull request, so don't close or merge pull requests: their preview cleanup wouldn't run. After step 3, a `develop` run would link `func-rajfinancial-dev` to `develop`, which ends the rollback below, and a `main` run would race step 4.
  3. Check what production links. If it links `func-rajfinancial-prod`, an earlier attempt got past this step: go to the checks in step 4. If it links nothing, go to step 4. If it links `func-rajfinancial-dev`, unlink it and remove the provider that linking added: `az staticwebapp backends unlink -n rajfinancial -g rajfinancial --remove-backend-auth`. Check that its App Service authentication still passes the workflow's backend authentication check, with its Entra External ID provider. If it doesn't, set it up again before step 6. Production `/api` calls fail until the next step, so do steps 3 and 4 back to back, at a quiet time.
  4. Link `func-rajfinancial-prod`: `az staticwebapp backends link -n rajfinancial -g rajfinancial --backend-resource-id <its resource ID> --backend-region centralus`. Check that `/api/health/ready` on the production hostname returns 200. If it doesn't, roll back as described below. Also check that a direct call to `https://func-rajfinancial-prod.azurewebsites.net/api/health/live` still returns 200. If it gets 401, set up its App Service authentication again as described above; production `/api` keeps working meanwhile.
  5. Deploy production: re-run the latest *Azure Static Web Apps CI/CD* run on `main` with "Re-run all jobs". GitHub allows a re-run for 30 days; after that, push a client change to `main` instead. Check that `/api/health/ready` on the production hostname returns 200, and that a signed-in page loads its data from the API.
  6. Push to `develop`. The workflow links `func-rajfinancial-dev` to the `develop` environment.
- If the link in step 4 fails, or `/api/health/ready` on the production hostname doesn't return 200 in step 4 or 5, roll production back before anything else. A Git revert doesn't restore a backend link. This rollback works only before step 6. Once `develop` links `func-rajfinancial-dev`, Azure refuses to link it to production, so leave production as it is and fix `func-rajfinancial-prod` instead.
  1. If the workflow is enabled, as it is from step 5 on, disable it again with `gh workflow disable "Azure Static Web Apps CI/CD"`. List its `develop` and `main` runs that haven't completed with the `gh run list` command in cutover step 2. Cancel any that hasn't started with `gh run cancel <run ID>`, wait for any running one to finish, and list again until nothing is left.
  2. If `backends show` lists `func-rajfinancial-prod`, unlink it with `--remove-backend-auth`.
  3. Link `func-rajfinancial-dev` to production again with the same `link` command and its own resource ID, and check that `/api/health/ready` returns 200.
  4. Once `/api/health/ready` returns 200 after the relink above, enable the workflow again: `gh workflow enable "Azure Static Web Apps CI/CD"`. While production links `func-rajfinancial-dev`, `develop` and `main` deploys still stop at the backend check.
  5. Fix the cause, then start again at step 1.
- If only the signed-in check in step 5 fails, don't roll back. `func-rajfinancial-dev` accepts only the dev tenant's tokens, so linking it again doesn't bring signed-in calls back. While production links it, production deploys also stop at the backend check. Check the tenant and audiences on the site and on `func-rajfinancial-prod`, and fix forward.
- Azure sign-in uses OpenID Connect (OIDC) federated credentials. The Static Web Apps deployment token is the only stored deployment credential.
- Entra redirect URIs are added for each preview URL. They are removed when the preview is closed, deleted or evicted. The `develop` redirect URI is never removed.
- Runs for the same branch queue in order. Deploys, cleanups and redirect URI updates from all runs take turns, so they never overlap.
- Production deploys only from a push to `main`; a manual run on `main` is rejected. To roll back, push a revert to `main`.
- Re-running a run repeats its original event. Re-running an older deploy redeploys that run's build, kept for 7 days, over anything newer. Re-running a closed pull request's run after it is reopened deletes its new preview. Re-run only the latest run for a branch or pull request.
- Preview names keep only the first 16 letters and digits of the branch name, in lowercase. Branches whose names match up to that point share one preview, and merging either one deletes it.

---

## Configuration Files

### API — `local.settings.json`

```json
{
  "IsEncrypted": false,
  "Values": {
    "AzureWebJobsStorage": "UseDevelopmentStorage=true",
    "FUNCTIONS_WORKER_RUNTIME": "dotnet-isolated",
    "AZURE_FUNCTIONS_ENVIRONMENT": "Development",
    "SqlConnection": "Server=localhost;Database=RAJFinancial;Trusted_Connection=True;TrustServerCertificate=True;",
    "Plaid:ClientId": "your_client_id",
    "Plaid:Secret": "your_secret",
    "Plaid:Environment": "sandbox",
    "Claude:ApiKey": "your_api_key",
    "Claude:Model": "claude-sonnet-4-5-20250929"
  },
  "Host": {
    "CORS": "*",
    "CORSCredentials": false
  }
}
```

### API — `host.json`

```json
{
  "version": "2.0",
  "logging": {
    "applicationInsights": {
      "samplingSettings": {
        "isEnabled": true,
        "excludedTypes": "Request"
      },
      "enableLiveMetricsFilters": true
    },
    "logLevel": {
      "default": "Information",
      "Host.Results": "Error",
      "Function": "Information",
      "Host.Aggregator": "Trace"
    }
  },
  "extensions": {
    "http": {
      "routePrefix": "api"
    }
  }
}
```

---

## Observability

### Structured Logging

```csharp
// Named parameters — never string interpolation
_logger.LogInformation("Account {AccountId} created for user {UserId}", accountId, userId);
_logger.LogWarning("Authorization denied: {UserId} attempted {Action} on {Resource}", userId, action, resourceId);
```

### Application Insights

- All API functions emit structured telemetry
- Custom metrics for business events (account created, asset added)
- Exception tracking with correlation IDs
- Dependency tracking (SQL, Redis, Plaid, Claude)

---

## Brand Identity

| Element | Value |
|---------|-------|
| **Name** | RAJ Financial Software |
| **Logo** | RF monogram with wing motif (gold gradient) |
| **Display Font** | Nexa XBold |
| **Body Font** | Inter |
| **Primary Color** | Spanish Yellow `#ebbb10` |
| **Hover** | Rich Gold `#d4a80e` |
| **Accent** | UC Gold `#c3922e` |
| **Dark Accent** | Deep Gold `#a67c26` |

---

## Security Headers

```json
{
  "globalHeaders": {
    "Content-Security-Policy": "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: https:; font-src 'self'; connect-src 'self' https://*.azure.com; frame-ancestors 'none'",
    "X-Content-Type-Options": "nosniff",
    "X-Frame-Options": "DENY",
    "Strict-Transport-Security": "max-age=31536000; includeSubDomains",
    "Referrer-Policy": "strict-origin-when-cross-origin",
    "Permissions-Policy": "accelerometer=(), camera=(), geolocation=(), gyroscope=(), magnetometer=(), microphone=(), payment=(), usb=()"
  }
}
```

---

## Cross-References

- Auth setup: [02-identity-authentication.md](02-identity-authentication.md)
- Role-based access: [03-authorization-data-access.md](03-authorization-data-access.md)
- Contacts & beneficiaries: [04-contacts-beneficiaries.md](04-contacts-beneficiaries.md)
- Assets & portfolio: [05-assets-portfolio.md](05-assets-portfolio.md)
- AI/BYOK architecture: [09-ai-insights.md](09-ai-insights.md)
- Tier management UI: [10-user-profile-settings.md](10-user-profile-settings.md)
- Asset type master reference: [../ASSET_TYPE_SPECIFICATIONS.md](../ASSET_TYPE_SPECIFICATIONS.md)
- Transaction storage reference: [../TRANSACTION_STORAGE_SPECIFICATION.md](../TRANSACTION_STORAGE_SPECIFICATION.md)
- Contact model (archived — integrated into 04): [../archive/CONTACT_MODEL_SPECIFICATION.md](../archive/CONTACT_MODEL_SPECIFICATION.md)

---

*Last Updated: February 2026*
