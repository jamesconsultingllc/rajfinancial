# RajFinancial Integration Tests

Reqnroll-driven BDD integration tests against a running Azure Functions host (local or deployed). The default base URL is `localhost:7071`; CI overrides it to the deployed `func-rajfinancial-dev` host.

## Running locally

After `pwsh scripts/dev-up.ps1`, leave `Ai__Safety__Multimodal__AllowAttachments` unset.
The launcher defaults to `https://localhost:7071`. For a custom local host, set the same
`FunctionsHost__BaseUrl` in **both** the launcher and test terminals before starting either.
For example, `$env:FunctionsHost__BaseUrl = 'https://127.0.0.1:17071'`. Use a single HTTPS
origin with `localhost` or `127.0.0.1` and an explicit port. The Node launcher reads the
environment, not `appsettings.local.json`.

Run `node tests/IntegrationTests/Support/ask-chat-stub.cjs` from the repository root **instead
of starting a separate host**. This starts `func start --useHttps` on that loopback port with
file watching disabled and Ollama pointed at an ephemeral loopback stub. In the test terminal,
run the `RAJFIN_ASK_STUB_PORT` assignment printed after the host acquires its lease.
With this setting, the fixture sends local HTTPS traffic to `127.0.0.1` even for `localhost`,
so a different IPv6 listener on the same port cannot receive the request.
Every local multimodal Ask scenario requires the ready stub to confirm the configured
Functions port before probing the API. Leave `RAJFIN_ASK_STUB_PORT` unset for deployed runs.
The `@localJwtOnly` text-only scenarios verify the exact answer for the supported question,
a generic JSON error for the rejected question, and a 400 for malformed UTF-8.
Stop the launcher with Ctrl+C after testing.

Provide the required configuration via `appsettings.local.json` (gitignored) or environment variables, then:

```powershell
dotnet test tests/IntegrationTests/RajFinancial.IntegrationTests.csproj
```

Required configuration (see `appsettings.json` for the full shape).

In `appsettings.local.json`, use the JSON keys:

- `ConnectionStrings:SqlConnectionString`
- `Entra:TenantId`, `Entra:RopcClientId`, `Entra:ApiScope`
- `Entra:TestUsers:{Administrator|Client|Advisor}`

When supplying the same values via environment variables, .NET configuration requires the double-underscore (`__`) separator for nested keys:

- `ConnectionStrings__SqlConnectionString`
- `Entra__TenantId`, `Entra__RopcClientId`, `Entra__ApiScope`
- `Entra__TestUsers__Administrator`, `Entra__TestUsers__Client`, `Entra__TestUsers__Advisor`
- `TEST_ADMINISTRATOR_PASSWORD`, `TEST_CLIENT_PASSWORD`, `TEST_ADVISOR_PASSWORD` (consumed directly, not via configuration binding)

## Remote runs

Use `dotnet test tests/IntegrationTests --filter "Category!=localJwtOnly"` against a deployed
host. `Entra__TestUsers__Advisor` must identify a test account with the **Advisor** app role.
The default `test-advisor` entry in `scripts/infra/create-test-users.ps1` assigns only `Client`;
that account cannot demonstrate an authorized refusal. Remote tokens use actual app roles,
not the role named in the scenario. A 403 is not a successful attachment-gate check.

Keep the malformed UTF-8 text-only scenario local until the strict parser is confirmed
deployed. An older parser could forward that synthetic question to a live model.

## MCP endpoint scenarios

`Features/McpEndpoint.feature` covers both states of the endpoint, which is off unless the host
runs with `Mcp:Enabled=true`. The tests read the same setting, so `Mcp__Enabled` in the test
terminal must match the host. Scenarios for the other state are reported as skipped, which is not a
pass for them. CI runs against Dev, where the endpoint is off, so the switched-on scenarios run only
locally (`@localJwtOnly`).

To run them, set these in the launcher terminal (the values are placeholders; no token is issued or
checked), with `Mcp__ResourceUrl` and `Mcp__AllowedHosts__0` on the port the launcher uses:

```powershell
$env:Mcp__Enabled = 'true'
$env:Mcp__ResourceUrl = 'https://localhost:7071/api/mcp'
$env:Mcp__AllowedHosts__0 = '127.0.0.1:7071'
$env:Mcp__AuthorizationServer = 'https://issuer.invalid/oauth'
$env:Mcp__Issuer = 'https://issuer.invalid/v2.0'
$env:Mcp__MetadataAddress = 'https://issuer.invalid/v2.0/.well-known/openid-configuration'
$env:Mcp__Audience = 'mcp-local-audience'
$env:Mcp__AllowedClientIds__0 = 'mcp-local-client'
$env:Ai__Tools__Assets__Enabled = 'true'
$env:EntraExternalId__TenantId = '11111111-1111-1111-1111-111111111111'
```

Then set `$env:Mcp__Enabled = 'true'` in the test terminal and run
`dotnet test tests/IntegrationTests --filter "Category=mcp"`.

## Binary format of a disposal

A local host answers in JSON unless it runs with `Serialization__PreferMemoryPackInDevelopment=true`
(in `src/Api/local.settings.json` or the launcher terminal). The disposal scenario reads the same
setting, as `Serialization__PreferMemoryPackInDevelopment` in the test terminal or as
`Serialization:PreferMemoryPackInDevelopment` in `appsettings.local.json`, so its value there must
match the host, or the scenario fails and names the setting. A deployed host ignores the setting and
must answer in MemoryPack.

## Living Documentation report (Expressium LivingDoc)

The project uses the [Expressium.LivingDoc.ReqnrollPlugin](https://www.nuget.org/packages/Expressium.LivingDoc.ReqnrollPlugin/) formatter, configured in `reqnroll.json`. After every test run the plugin writes:

- `LivingDoc.ndjson` &mdash; raw Cucumber Messages stream
- `LivingDoc.html` &mdash; self-contained HTML report (open in any browser)

Both files land in the test project's output folder, e.g.:

```
tests/IntegrationTests/bin/Debug/net10.0/LivingDoc.html
tests/IntegrationTests/bin/Release/net10.0/LivingDoc.html
```

### CI

The `integration-test-dev` job in [`.github/workflows/azure-functions.yml`](../../.github/workflows/azure-functions.yml) runs the suite against the dev environment, post-processes the HTML (via [`scripts/postprocess-livingdoc.ps1`](../../scripts/postprocess-livingdoc.ps1) — see "Customizing the report" below), and publishes `LivingDoc.html` (plus the `.ndjson`) as a build artifact named **`livingdoc-report`**. The artifact is uploaded with `if: always()` so the report is viewable even when scenarios fail.

To view: open the workflow run summary on GitHub &rarr; **Artifacts** &rarr; download `livingdoc-report` &rarr; open `LivingDoc.html`.

### Customizing the report

The Expressium plugin only supports `outputFileTitle` (in-page heading) and hardcodes `<title>Expressium LivingDoc</title>` in the browser tab with no favicon. After each test run, [`scripts/postprocess-livingdoc.ps1`](../../scripts/postprocess-livingdoc.ps1) rewrites the `<title>` and embeds the client favicon as a base64 data URI so the artifact stays a single self-contained HTML file. To run it locally after `dotnet test`:

```powershell
./scripts/postprocess-livingdoc.ps1 `
  -HtmlPath tests/IntegrationTests/bin/Debug/net10.0/LivingDoc.html `
  -FaviconPath src/Client/public/favicon.ico `
  -Title 'RajFinancial Integration Tests'
```
