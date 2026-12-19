---
applyTo: "tests/**,src/Client/src/**/__tests__/**"
---

# Testing Instructions

- Read the root `AGENTS.md` and the applicable test-project `AGENTS.md`.
- Follow the repository's red/green/refactor and BDD-before-implementation requirements for new behavior.
- Choose the smallest tests that cover the behavior and relevant failure/security paths: xUnit unit tests, architecture tests, Reqnroll API integration, Vitest components, or Cucumber.js/Playwright E2E.
- Keep test data isolated and deterministic; do not use real customer data or secrets.
- Integration tests need a running HTTPS Functions host and local SQL/Azurite stack; state this prerequisite and do not imply those tests ran when they did not.
- Use existing commands: `dotnet test tests/Api.Tests`; `dotnet test tests/Architecture.Tests`; `dotnet test tests/IntegrationTests`; `cd src/Client; npm test`; `cd tests/e2e; npm test`.
