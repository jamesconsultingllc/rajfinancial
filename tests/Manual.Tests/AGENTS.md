# Manual.Tests Agent Instructions

> **Project:** `RajFinancial.Manual.Tests` — opt-in tests that hit live external dependencies.
> **NOT** part of the default test sweep. **NOT** included in `src/RajFinancial.sln`.

---

## Purpose

A scratch space for tests that:

- require a live, non-CI service (Ollama daemon, real Azure OpenAI endpoint, etc.),
- validate spikes / proofs-of-concept before turning the design into production code, or
- exercise long-running interactive workflows that would slow down `dotnet test`.

## Hard rules

1. **Every test in this project MUST use `[ManualFact]`** (or a future `[ManualTheory]`),
   never bare `[Fact]`. Bare `[Fact]` would run on any CI sweep that happened to discover this
   assembly.
2. **This csproj MUST NOT be added to `src/RajFinancial.sln`.** Inclusion would pull it into
   `dotnet build src/RajFinancial.sln` and `dotnet test` for the solution.
3. **No tests here block CI.** If a behavior matters in CI, it must be migrated to
   `Api.Tests`, `IntegrationTests`, or a new automated layer — not left here.
4. **No production code dependencies on this project.** It does not ship.

## Running

```bash
RAJFIN_RUN_MANUAL_TESTS=1 dotnet test tests/Manual.Tests/RajFinancial.Manual.Tests.csproj
```

Without the env var, every test reports as `Skipped` with a "Set RAJFIN_RUN_MANUAL_TESTS=1 to
run." message.

## Documenting findings

Spike outcomes (decisions made, package compatibility verified, workarounds discovered) belong
in `docs/` once the spike turns into real code. While the spike is in flight, ad-hoc notes can
live in your session workspace.

## When to delete a manual test

After the behavior it proves has been encoded as:

- a unit test in `Api.Tests` (with mocked dependencies), or
- an integration test in `IntegrationTests` (with the Functions host), or
- an architecture test in `Architecture.Tests` (for invariants).

Once that's done, delete the manual test. Do not let this project accumulate stale spikes.
