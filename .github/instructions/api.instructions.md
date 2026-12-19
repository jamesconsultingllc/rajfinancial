---
applyTo: "src/Api/**/*.cs,src/Shared/**/*.cs"
---

# API and Shared Contract Instructions

- Read the applicable `AGENTS.md` in the API or Shared project plus the root `AGENTS.md`.
- Keep Azure Functions, service, validation, data, and shared-contract responsibilities within existing dependency boundaries.
- Authenticate and authorize server-side; scope every financial-data query to validated claims or an explicit access grant. Validate input at the API boundary.
- Use parameterized EF Core operations, structured safe errors, and avoid PII/secrets in logs and telemetry.
- Follow MemoryPack/JSON conventions and add round-trip tests for changed MemoryPack DTOs. Keep wire contracts compatible and entity-independent.
- Use source-generated logging, registered observability instruments, and domain telemetry conventions when adding instrumentation.
- Add focused unit and BDD integration coverage. Commands: `dotnet test tests/Api.Tests --nologo -v:q`; run `dotnet test tests/IntegrationTests --nologo -v:q` only with the documented Functions host and local dependencies available.
