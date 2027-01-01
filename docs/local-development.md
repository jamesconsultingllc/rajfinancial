# Local Development

This is the authoritative setup runbook for running the RAJ Financial
stack on a developer workstation. If you can `git clone` and follow this
doc top-to-bottom, you should reach a green
`dotnet test tests/IntegrationTests` in well under 10 minutes (after
toolchain install).

> **Stack reference:** `docs/features/01-platform-infrastructure.md`
> is the source-of-truth document for what the platform _is_. This doc
> is the source-of-truth for how to _run it locally_.

---

## 1. Prerequisites

Install once per machine. Versions are minimums; newer is generally fine.

| Tool                              | Min version | Windows                                | macOS                              | Linux                                                       |
| --------------------------------- | ----------- | -------------------------------------- | ---------------------------------- | ----------------------------------------------------------- |
| **Docker Desktop**                | 24.0        | `winget install Docker.DockerDesktop`  | `brew install --cask docker`       | follow [docs.docker.com](https://docs.docker.com/engine/install/) |
| **.NET SDK**                      | 10.0        | `winget install Microsoft.DotNet.SDK.10` | `brew install --cask dotnet-sdk`   | `apt install dotnet-sdk-10.0`                               |
| **Node.js**                       | 22.13+ or 24+ (not 23 or prereleases) | `winget install OpenJS.NodeJS.LTS`     | `brew install node@22`             | `nvm install 22`                                            |
| **Azure Functions Core Tools v4** _(auto-installed by `dev-up.ps1`)_ | 4.0.5413 | `winget install Microsoft.Azure.FunctionsCoreTools` | `brew tap azure/functions && brew install azure-functions-core-tools@4` | `npm i -g azure-functions-core-tools@4` |
| **PowerShell 7+**                 | 7.4         | `winget install Microsoft.PowerShell` (Windows ships PowerShell 5.1; this script requires `pwsh`) | `brew install --cask powershell` | follow [aka.ms/powershell](https://aka.ms/powershell)       |
| **EF Core CLI** _(auto-installed by `dev-up.ps1`)_ | 10.0 | `dotnet tool install -g dotnet-ef` | same                               | same                                                        |

### Optional (not required for `dev-up.ps1` / local stack)

These are handy for day-to-day workflows (Azure portal, PR review, ad-hoc SQL access, etc.) but are **not** invoked by the local bring-up scripts. `check-prereqs.ps1` validates them as optional tools and prints warnings, not failures, when they are missing.

| Tool                              | Min version | Windows                                | macOS                              | Linux                                                       |
| --------------------------------- | ----------- | -------------------------------------- | ---------------------------------- | ----------------------------------------------------------- |
| **Azure CLI**                     | 2.60        | `winget install Microsoft.AzureCLI`    | `brew install azure-cli`           | `curl -sL https://aka.ms/InstallAzureCLIDeb | bash`         |
| **GitHub CLI**                    | 2.50        | `winget install GitHub.cli`            | `brew install gh`                  | follow [cli.github.com](https://cli.github.com)             |
| **sqlcmd**                        | 18.0        | `winget install Microsoft.Sqlcmd`      | `brew install sqlcmd`              | follow [SQL Server tools docs](https://learn.microsoft.com/sql/tools/sqlcmd/sqlcmd-utility) |

Run the bundled validator any time:

```pwsh
pwsh ./scripts/check-prereqs.ps1
```

It prints a green/red matrix and exits non-zero on any required miss.

---

## 2. First-time setup

```bash
git clone https://github.com/jamesconsultingllc/rajfinancial
cd rajfinancial
dotnet restore src/RajFinancial.sln
cd src/Client && npm ci && cd ../..
```

### 2a. Generate and store a dev SA password

The local SQL Server runs in Docker with a strong dev SA password.
Generate one and stash it in a supported secrets store so future sessions
can pick it up automatically. `dev-up.ps1` checks **Bitwarden CLI first**
(works on all platforms), then falls back to the OS-native store.

**Bitwarden CLI (cross-platform, recommended):**

```bash
# One-time setup (any platform):
bw login                            # interactive
export BW_SESSION=$(bw unlock --raw)   # bash / zsh
# pwsh:    $env:BW_SESSION = bw unlock --raw

# Generate a SQL-complexity-compliant password and store it.
PW=$(bw generate --passphrase --words 4 --separator '-')
PW="${PW}#A1z"   # guarantees ≥ 3 of 4 SQL complexity classes

# Create the item (login type, name = rajfinancial-dev-mssql-sa).
echo '{"type":1,"name":"rajfinancial-dev-mssql-sa","login":{"username":"sa","password":"'"$PW"'"}}' \
  | bw encode | bw create item
```

Each new shell only needs `BW_SESSION` re-set (`bw unlock --raw`).
`dev-up.ps1` reads the password via `bw get password rajfinancial-dev-mssql-sa`.

**macOS (Keychain):**

```bash
PW=$(LC_ALL=C tr -dc 'A-HJ-NP-Za-km-z2-9' </dev/urandom | head -c 28)
PW="${PW}#A1z"   # guarantees ≥ 3 of 4 SQL complexity classes
security add-generic-password \
  -a "$USER" -s rajfinancial-dev-mssql-sa -w "$PW" -U \
  -D "RAJ Financial dev SQL Server SA password (local docker-compose)"
```

**Windows (Credential Manager via PowerShell module):**

```powershell
Install-Module CredentialManager -Scope CurrentUser
$pw = -join ((48..57) + (65..90) + (97..122) + (33,35,36,37,42,43,45) |
  Get-Random -Count 28 | ForEach-Object { [char]$_ })
$pw = "${pw}#A1z"
New-StoredCredential -Target 'rajfinancial-dev-mssql-sa' `
  -UserName 'sa' -Password $pw -Persist LocalMachine
Write-Host "Stored. Length: $($pw.Length)"
```

**Linux:** use Bitwarden CLI (above), `pass`, or `secret-tool` (libsecret).
If you keep the secret in a manager `dev-up.ps1` doesn't natively support,
just export `RAJFIN_DEV_MSSQL_SA_PASSWORD` in your shell init.

### 2b. Configure `appsettings.local.json`

```bash
cp tests/IntegrationTests/appsettings.local.json.example \
   tests/IntegrationTests/appsettings.local.json
```

Open the new file and fill in:

- `ConnectionStrings:SqlConnectionString` — paste your dev SA password into
  the placeholder spot.
- `Entra:*` values — only required when running integration tests against a
  remote/deployed Functions host (i.e. `FunctionsHost:BaseUrl` is non-local).
  For localhost runs the suite uses unsigned JWTs and these can stay as
  placeholders. When you do need them, pull from the Entra portal or ask
  your team lead.

The real `appsettings.local.json` is gitignored.

---

## 3. Bring up the local services

Single command, idempotent, prints what it did:

```pwsh
pwsh ./scripts/dev-up.ps1
```

Behind the scenes this:

1. Runs `check-prereqs` — bails fast if your toolchain is wrong.
2. Loads the dev SA password from the OS secret store.
3. `docker compose -f docker-compose.dev.yml up -d --wait` — waits on
   container healthchecks before returning.
4. `dotnet ef database update` — applies migrations to the dev DB.
5. Prints a "you're ready, here's what to start next" summary.

The compose file defines two containers:

| Container         | Image                                                            | Ports         | Volume                  |
| ----------------- | ---------------------------------------------------------------- | ------------- | ----------------------- |
| `rajfin-sql`      | `mcr.microsoft.com/mssql/server:2022-CU24-GDR1-ubuntu-22.04`     | `1433`        | `rajfin-sqlserver-data` |
| `rajfin-azurite`  | `mcr.microsoft.com/azure-storage/azurite:3.35.0`                 | `10000-10002` | `rajfin-azurite-data`   |

Both have active healthchecks (SQL runs `SELECT 1` via `sqlcmd`, Azurite
TCP-probes its blob port) so `--wait` actually means "ready", not just
"started".

To stop:

```pwsh
pwsh ./scripts/dev-down.ps1            # keeps volumes (data persists)
pwsh ./scripts/dev-down.ps1 -Volumes   # also wipes volumes (clean slate)
```

---

## 4. Run the API

For the **local integration suite**, use the [Ask test launcher](../tests/IntegrationTests/README.md#running-locally)
from the repository root instead of a standalone host:

```pwsh
node tests/IntegrationTests/Support/ask-chat-stub.cjs
```

It starts the HTTPS Functions host with a loopback-only chat stub. To override
`https://localhost:7071`, set `FunctionsHost__BaseUrl` to the same local HTTPS origin with
an explicit port in **both** terminals before starting (for example `https://127.0.0.1:17071`).
The stub must confirm that port before any local multimodal Ask scenario probes the API. Run the printed
`RAJFIN_ASK_STUB_PORT` assignment in the test terminal before `dotnet test`. Stop the launcher
with Ctrl+C when finished.

**Keep `Ai__Safety__Multimodal__AllowAttachments` unset in every environment.** The server
refuses attachments by default. Explicit `true` emits startup warning 8245 and would send
allowed files unredacted to the vision provider. Do not enable it until the handling chosen in AB#1128 is implemented and
verified with a direct request from an authorized caller. This is an operational prerequisite,
not a second runtime check.

For regular development without the test stub:

```bash
cd src/Api
func start --useHttps
```

The `--useHttps` flag is **important**: the integration tests in
`tests/IntegrationTests` default `FunctionsHost:BaseUrl` to
`https://localhost:7071`. Running plain `func start` (HTTP only) will
break those tests until you override the BaseUrl in your
`appsettings.local.json`.

With HTTPS the host listens on `https://localhost:7071`. The
function app exposes two health endpoints:

- `https://localhost:7071/api/health/live`  — liveness probe
- `https://localhost:7071/api/health/ready` — readiness (checks DB,
  Redis, etc.)

The first time you run `func start --useHttps`, the Functions host
generates a self-signed dev cert; accept it / trust it as needed for
your platform. `curl -k` is fine for spot-checks.

Environment variables come from `local.settings.json` (under `src/Api/`).
On a fresh checkout `pwsh ./scripts/dev-up.ps1` seeds it for you from the
checked-in template at `src/Api/local.settings.json.example` (it never
overwrites an existing file). The seeded file contains placeholder values
— most importantly `<dev-sa-password>` in the SQL connection string(s) —
so before `func start --useHttps` can connect to the local SQL container
you must replace those placeholders with the real SA password (the same
one stored under `rajfinancial-dev-mssql-sa` in your Bitwarden vault or
OS keychain; see §2a). Update both `ConnectionStrings__SqlConnectionString`
and the `SqlConnectionString` duplicate so design-time `dotnet ef` and
the runtime stay in sync. If you edit `local.settings.json` while
`func start --useHttps` is already running, stop and restart the host so
the new settings load.

### MemoryPack responses locally

By default the API answers in JSON in Development, whatever the
`Accept` header says. Core Tools always sets
`AZURE_FUNCTIONS_ENVIRONMENT=Development`, and
[`local.settings.json` can't override it](https://learn.microsoft.com/azure/azure-functions/functions-app-settings#azure_functions_environment),
so to get `application/x-memorypack` responses from `func start`, opt in
with:

```json
"Serialization__PreferMemoryPackInDevelopment": "true"
```

in the `Values` of `src/Api/local.settings.json`, then restart the host.
With the switch on, a request gets MemoryPack only when its `Accept`
header contains `application/x-memorypack` and doesn't contain
`application/json`. Every other request, including one with no `Accept`
header or `*/*`, still gets JSON. The switch is ignored unless the
environment is `Development` and the host isn't Azure App Service
(`WEBSITE_SITE_NAME` unset), so it never changes a deployed app.

Error responses are always JSON, with their `code` and `message`,
whatever the switch and the `Accept` header say.

The React client sends `Accept: application/x-memorypack` on every call,
so while the switch is on its successful responses become MemoryPack too.
The client decodes them, but browser devtools show binary bodies, so turn
the switch off when you want to read responses there.

### Environment names

Only `Development` (any letter case) turns on Development behaviour. An
unset or unrecognised `AZURE_FUNCTIONS_ENVIRONMENT` behaves as
`Production`. Bicep sets it on every deployed Function App through the
`functionsEnvironment` parameter, which allows `Production` and `Dev`
only. `Dev` is the deployed development app: it behaves like Production,
except that contact test seeding is allowed there.

`DOTNET_ENVIRONMENT` overrides `AZURE_FUNCTIONS_ENVIRONMENT`, so don't set
it on a deployed app. The API refuses to start if the environment is
`Development` on Azure App Service (`WEBSITE_SITE_NAME` set).

---

## 5. Run the client

```bash
cd src/Client
npm run dev
```

Vite serves on `http://localhost:5173` by default. MSAL is configured to
authenticate against the Entra External ID tenant defined in
`src/Client/.env.local`.

If MSAL gets stuck in a redirect loop, see
`docs/plans/2026-03-02-msal-redirect-loop-fix-design.md`.

---

## 6. Run tests

| Suite             | Command                                    | What it needs            |
| ----------------- | ------------------------------------------ | ------------------------ |
| Unit              | `dotnet test tests/Api.Tests`              | nothing external         |
| Architecture      | `dotnet test tests/Architecture.Tests`     | nothing external         |
| **Integration**   | `dotnet test tests/IntegrationTests`       | localhost: Docker stack, local settings and [test launcher](#4-run-the-api) (unsigned local JWTs); remote/deployed endpoint also requires Entra ROPC test users |
| Acceptance (e2e)  | `cd tests/e2e && npm ci && npm run playwright:install && npm test` | running API + client + Node deps + Playwright browsers |

For a deployed endpoint, run `dotnet test tests/IntegrationTests --filter "Category!=localJwtOnly"`
to exclude scenarios that require local authentication or the loopback chat stub. The remote
Advisor fixture must actually have the `Advisor` app role; see [test account requirements](../tests/IntegrationTests/README.md#remote-runs).

**First-time Playwright setup:**

```bash
cd tests/e2e
npm ci
npm run playwright:install
```

---

## 7. Entra ROPC test users

For localhost runs, the integration test harness mints unsigned JWTs
(it asserts `auth.validator='unsigned_local'` against `https://localhost:7071`),
so **Entra ROPC setup is not required for local dev**.

ROPC is only needed when integration tests target a **remote or deployed
host** (e.g., the Functions Host in dev). In that case, the Entra
External ID tenant must have a public-client app registration with the
ROPC flow enabled, and three test users (Administrator / Client /
Advisor) created and password-set.

The provisioning is one-time, and the existing PowerShell scripts in
`scripts/` handle it:

- `scripts/add-entra-federated-credentials.ps1` — GitHub Actions sign-in to the SPA app registration.
- `scripts/configure-user-flows.ps1` — user-flow configuration.
- `scripts/infra/register-entra-apps.ps1` — app registrations and app roles.
- `scripts/check-user-flows.ps1` — verify a tenant is wired up correctly.
- `scripts/README-ENTRA-OIDC.md` — narrative walkthrough of the above.

If you don't already have access to the dev tenant, ask Rudy.

---

## 8. Troubleshooting

### Integration tests all fail with "Login failed for user 'sa'"

`RAJFIN_DEV_MSSQL_SA_PASSWORD` isn't set in your shell, or doesn't match
what's stored in the SQL container's volume. Either:

- Re-run `pwsh ./scripts/dev-up.ps1` (it re-loads the env var); or
- `pwsh ./scripts/dev-down.ps1 -Volumes` to wipe the volume, then `pwsh ./scripts/dev-up.ps1`
  again — the new password takes effect on a fresh init.

### `rajfin-sql` is `unhealthy`

Check the container logs:

```bash
docker logs rajfin-sql --tail 100
```

The most common causes are:

- Apple Silicon: first boot under emulation can take 60s+. The healthcheck
  has a `start_period: 60s`; if your hardware is slower, raise it.
- Password rejected for not meeting SQL Server complexity rules
  (≥8 chars, 3 of 4 of upper/lower/digit/non-alnum). The
  `2a` recipe satisfies this.

### `rajfin-azurite` is `unhealthy`

The Azurite TCP healthcheck uses a Node-based `net.connect` probe (Node
is always present in the official Azurite image). If your Azurite image
diverges (custom build, non-standard distro), update the healthcheck in
`docker-compose.dev.yml` accordingly.

### "Cannot resolve database 'RajFinancial_Dev'"

Migrations haven't run. From repo root:

```bash
cd src/Api
dotnet ef database update
```

### `func start` complains about `local.settings.json`

`src/Api/local.settings.json` is gitignored. On a fresh checkout
`pwsh ./scripts/dev-up.ps1` seeds it from
`src/Api/local.settings.json.example`; it does **not** overwrite an
existing file. If you ran `dev-up.ps1` and the file is still missing,
copy the template manually:

```bash
cp src/Api/local.settings.json.example src/Api/local.settings.json
```

Then replace the placeholder password / Entra GUIDs with real values
(at minimum: `ConnectionStrings__SqlConnectionString` and
`SqlConnectionString` should both contain your dev SA password).

---

## 9. CI parity

CI lives in `.github/workflows/azure-functions.yml`, which has two
relevant jobs:

- The **build/unit-test job** runs Unit tests only
  (`dotnet test tests/Api.Tests/...`) — it does **not** run the
  `tests/Architecture.Tests` suite or the `tests/IntegrationTests`
  suite. Architecture tests are local-only today.
- The **`integration-test-dev` job** runs
  `dotnet test tests/IntegrationTests/...` against the **deployed dev
  Functions host** (not a local stack), uploading the LivingDoc
  HTML/NDJSON as the `livingdoc-report` artifact.

So integration tests *are* exercised in CI, but only post-deploy against
dev — local runs are still the fastest way to validate a branch before
pushing, and the only way to run Architecture tests + catch integration
regressions before they reach the dev environment. AB#662 doesn't change
either job; a future work item would be needed to wire Architecture.Tests
into the unit-test job and to bring up SQL + Azurite as GHA service
containers so the integration suite can run pre-deploy.
