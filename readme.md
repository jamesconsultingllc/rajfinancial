# RAJ Financial

Personal financial planning platform for high-net-worth households. The
platform tracks assets, accounts, transactions, and beneficiaries; generates
AI-powered insights via Azure AI Foundry (default in Staging/Prod; Ollama
for local dev; Anthropic remains as a fallback); and links real-world
accounts via Plaid (premium).

## Stack at a glance

- **Client:** React 18 + TypeScript + Vite + Tailwind + shadcn/ui + Radix
  + TanStack Query v5 + MSAL React
- **API:** .NET 10 Azure Functions (isolated worker)
- **Data:** Azure SQL + EF Core 10, Azure Redis, Key Vault, Blob Storage
- **AI:** Azure AI Foundry (`gpt-5-mini` chat / `gpt-5` vision) is the
  default in non-Development environments (`Ai:DefaultProvider=Foundry`
  in `appsettings.json`; the Foundry account and model deployments are
  provisioned by `infra/modules/foundry.bicep` and their endpoint +
  deployment name flow through `infra/main.bicep` outputs into the
  `Ai__Providers__Foundry__BaseUrl` / `Ai__Providers__Foundry__Model`
  Function App settings emitted by `infra/modules/functions.bicep`, per
  AB#683 + AB#687). Ollama (`llama3.1:8b`) is the local-dev default.
  The Anthropic provider remains available as a fallback option but is
  no longer the platform default. No per-user API keys.
- **Account linking:** Plaid (premium tier only)
- **Infra:** Bicep → Azure Static Web Apps + Functions Consumption
- **Tests:** xUnit (Api.Tests, Architecture.Tests) + Reqnroll BDD
  (IntegrationTests) + Cucumber.js + Playwright (e2e)

For the deep stack reference, see
[`docs/features/01-platform-infrastructure.md`](docs/features/01-platform-infrastructure.md).

## Get started locally

See **[`docs/local-development.md`](docs/local-development.md)** for the
authoritative setup runbook (prerequisites, Docker stack, `appsettings.local.json`,
running tests, troubleshooting). Goal is `git clone` → green integration
tests in under 10 minutes.

Quick version once your toolchain is installed:

```pwsh
pwsh ./scripts/check-prereqs.ps1
pwsh ./scripts/dev-up.ps1
cd src/Api; func start --useHttps      # in one terminal
cd src/Client; npm run dev             # in another
```

For [local integration tests](tests/IntegrationTests/README.md#running-locally),
stop the standalone API and run the test launcher from the repository root instead:

```pwsh
node tests/IntegrationTests/Support/ask-chat-stub.cjs
# In another terminal, run the printed RAJFIN_ASK_STUB_PORT assignment, then:
dotnet test tests/IntegrationTests
```

## Repository layout

```
rajfinancial/
├── docker-compose.dev.yml      # Local SQL Server + Azurite stack
├── docs/
│   ├── local-development.md    # ← Start here for local setup
│   ├── features/               # Feature specs (source of truth for stack)
│   ├── adr/                    # Architecture decision records
│   ├── plans/                  # Active and archived design plans
│   └── archive/                # Legacy (Blazor-era) docs
├── infra/                      # Bicep IaC (modules + parameters)
├── scripts/                    # Operational + dev scripts
│   ├── check-prereqs.ps1        # Toolchain validator (pwsh, cross-platform)
│   ├── dev-up.ps1               # Bring up local stack
│   └── dev-down.ps1             # Tear down local stack
├── src/
│   ├── RajFinancial.sln        # Solution file (used by `dotnet restore`/`dotnet build`)
│   ├── Api/                    # .NET 10 Azure Functions (isolated)
│   ├── Client/                 # React + Vite SPA
│   └── Shared/                 # Shared contracts & DTOs
├── tests/
│   ├── Api.Tests/              # xUnit unit tests
│   ├── Architecture.Tests/     # Architectural conventions
│   ├── IntegrationTests/       # Reqnroll BDD against live stack
│   └── e2e/                    # Playwright acceptance tests
└── tools/insomnia/             # Insomnia API collections
```

## Contributing

Agent workflows are documented in [`AGENTS.md`](AGENTS.md) and
[`CLAUDE.md`](CLAUDE.md). Per-task implementation plans land under
`docs/plans/tasks/<work-item-id>-<slug>.md` and are attached to their
ADO work item.

## License

Proprietary — © James Consulting LLC. All rights reserved.
