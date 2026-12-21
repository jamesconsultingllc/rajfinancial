# RajFinancial Integration Tests

Reqnroll-driven BDD integration tests against a running Azure Functions host (local or deployed). The default base URL is `localhost:7071`; CI overrides it to the deployed `func-rajfinancial-dev` host.

## Running locally

### Isolate Entity and Entity Role tests before running

Use a disposable SQL Server instance, Azurite and a matching local Functions host on separate loopback ports for each run. Keep exclusive use of this stack and its synthetic identities until the run ends. Never point the tests at a shared database. A loopback address or database name alone does not prove that the data is disposable.

Set `FunctionsHost__BaseUrl` to the local origin, for example `https://localhost:7071`. Point both the host and the tests at the same `RajFinancial_Dev` database on `localhost` or `127.0.0.1`. The fixture checks readiness and the unsigned local validator before cleanup. It refuses redirects and conflicting profile IDs or emails. If ownership is ambiguous, stop and recreate the disposable stack rather than deleting conflicting profiles.

Cleanup commits before authenticated requests reset or seed contacts. Those requests can update profile claims by ID, so no other writer may use the same identity after cleanup. Reserve exclusive use of the entire stack for the run (the test lease). The fixture cannot enforce exclusivity outside its transaction.

In deployed dev, the [Functions workflow](../../.github/workflows/azure-functions.yml) uses dedicated test accounts, an explicit `INTEGRATION_TEST_ALLOWED_SQL_HOSTS` list, the `Category!=localJwtOnly` filter and a concurrency group per ref. Different refs are not serialized with each other; do not run them against the same identities concurrently.

### Configure and run the suite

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
