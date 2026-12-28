# Api.Tests Agent Instructions (Unit Tests)

> **Project:** `RajFinancial.Api.Tests` — xUnit unit tests for `RajFinancial.Api`.
> The repo-wide rules at the [repo root AGENTS.md](../../AGENTS.md) and the API rules at
> [`src/Api/AGENTS.md`](../../src/Api/AGENTS.md) apply.
> **Test Layer:** Unit (see root §Testing). **No Gherkin here**, except the narrow
> [in-process exception](#in-process-bdd-exception) under `Features/` — see `tests/IntegrationTests/` for BDD.

---

## Purpose

Fast, in-process tests for service logic, validators, mappers, and middleware. Isolated from
HTTP, real auth, and the Functions host. **No `.feature` files outside `Features/`**, and those only
under the [in-process exception](#in-process-bdd-exception).

- Service unit tests use **EF Core InMemory** or **SQLite in-memory** for `ApplicationDbContext`
  fakes; they do **not** spin up a real database.
- HTTP-shape tests live in `tests/IntegrationTests/`; cross-layer architecture rules live in
  `tests/Architecture.Tests/`.

---

## Required Packages (already wired in `RajFinancial.Api.Tests.csproj`)

| Package | Purpose |
|---------|---------|
| `xunit` + `xunit.runner.visualstudio` | Test runner |
| `AwesomeAssertions` | Assertion DSL — **always use this**, not `Assert.*` |
| `Moq` | Mocking framework (project uses Moq today; do not introduce NSubstitute alongside) |
| `Microsoft.EntityFrameworkCore.Sqlite` | In-memory relational fake for `DbContext` |
| `Microsoft.Extensions.Options` | `Options.Create<T>(...)` for `IOptions<T>` test doubles |
| `MemoryPack` | Round-trip tests for binary contracts |
| `coverlet.collector` | Coverage on `dotnet test --collect:"XPlat Code Coverage"` |
| `Reqnroll` + `Reqnroll.xUnit` | The [in-process exception](#in-process-bdd-exception) only |

Do **not** add: Testcontainers, Microsoft.AspNetCore.Mvc.Testing — those belong
in `IntegrationTests`. Reqnroll is here only for the in-process exception; HTTP-level
scenarios still belong in `IntegrationTests`.

---

## Layout

```
tests/Api.Tests/
├── Features/           # In-process Gherkin .feature files (in-process exception only)
├── StepDefinitions/    # Step definitions for those features
├── Middleware/         # Auth, Authorization, Validation, Exception, Telemetry middleware
├── Services/           # Per-service unit tests (mirror src/Api/Services/ structure)
│   ├── AssetService/
│   ├── Authorization/
│   ├── Auth/
│   ├── EntityService/
│   └── UserProfile/
└── (Serialization/)    # MemoryPack contract round-trip tests when added
```

Mirror the source tree: a service at `src/Api/Services/Foo/FooService.cs` gets tests at
`tests/Api.Tests/Services/Foo/FooServiceTests.cs`.

---

## Conventions

1. **One class per SUT.** `XxxTests` in a namespace mirroring the SUT.
2. **AAA layout** with blank lines between Arrange / Act / Assert. No comments naming the
   sections.
3. **AwesomeAssertions** for every assertion:
   ```csharp
   result.Should().NotBeNull();
   result.Items.Should().HaveCount(3).And.BeInAscendingOrder(x => x.Name);
   act.Should().ThrowAsync<UnauthorizedException>();
   ```
4. **Test names** describe the behavior, not the method:
   `GetAssetsAsync_returns_403_when_caller_lacks_advisor_role` — not `Test1` / `Should_return_403`.
5. **OWASP coverage is mandatory** (root AGENTS.md §Security):
   - Every service method that takes a user identity gets at least one **A01 IDOR test** —
     a different user attempting the same operation must be denied (404 or 403, never silent
     pass).
   - Auth-bearing services get a **missing-claim** test.
   - Validators get tests for each `RuleFor` (positive + negative + boundary).
6. **Logging is observable, not asserted by string match.** Inject `ILogger<T>` via `NullLogger<T>`
   (don't assert on log content). EventIds and structured fields are validated by integration
   tests / production telemetry, not unit tests.
7. **No real I/O** — no HTTP, no real DB, no `Thread.Sleep`, no `await Task.Delay` outside of
   explicit cancellation tests.
8. **DbContext fakes:** use SQLite in-memory (`Microsoft.EntityFrameworkCore.Sqlite` with
   `:memory:`) when relational behavior matters (FK cascades, unique constraints). Use the
   InMemory provider only for trivial CRUD shape tests — its semantics differ from SQL Server.
9. **Async tests** return `Task` (never `async void`). No `.Result` / `.Wait()`.
10. **Do not** test private methods directly — exercise them through public seams.

---

## In-process BDD exception

A narrow, owner-approved exception to "no Gherkin here". `Features/` may hold Reqnroll
`.feature` files, with step definitions under `StepDefinitions/`, **only** for behavior that
can't be safely observed over HTTP against the Functions host. Examples are startup
configuration validation, and a credential mode that the host rejects in Development.

- Scenarios run in-process inside `dotnet test tests/Api.Tests`: real DI with synthetic
  doubles, and no Functions host, no network, no real credentials and no token acquisition.
- Tag every feature `@inprocess @{feature}`, plus `@security` where relevant.
- Add `@nonparallel` to a feature that changes process-wide state, such as an environment
  variable. `reqnroll.json` maps that tag to a non-parallel xUnit collection, which runs
  after the parallel collections; restore the state after each scenario.
  `Features/NonParallelFeatureCollectionTests.cs` fails if a `@nonparallel` feature is not in
  such a collection.
- Nothing clears `AZURE_FEDERATED_TOKEN_FILE` for the whole assembly (no module initializer or
  `[BeforeTestRun]` hook), so tests keep the runner's environment. A runner with workload identity
  sets it, and the keyless storage tests would then get the refusal, so the affected tests clear it:
  each test class that has such a test (all of that class's tests) and every keyless scenario.
  Each class instance or scenario holds its own `Services/Storage/TokenExchangeVariableScope.cs`,
  which restores the value it found. The test classes run in the non-parallel
  `TokenExchangeVariableCollection`, and the scenarios in Reqnroll's non-parallel `@nonparallel` collection.
  Only those tests and scenarios set it, while holding the scope; the one other writer is
  `KeylessTableStorageHooks` (below). Hold the scope as a field
  of a disposable test class in that collection, and let
  Reqnroll create the scenario context (or create it only inside that collection):
  `TokenExchangeVariableScopeTests` checks the fields, disposal, the collection's flag and that the
  assembly has no module initializer or test-run hook, but cannot see a scope held in a local or a
  direct `Environment.SetEnvironmentVariable` call. `KeylessTableStorageHooks` holds the variable at
  the runner's value, or an inert one when the runner has none, and checks it after each scenario's
  real teardown. Reqnroll starts the feature on each pooled test runner that runs one of its
  scenarios, so the hooks count the starts: the first records the runner's value and the last end
  restores it. The count isn't atomic; it relies on the feature running alone (`@nonparallel`) and
  on the hook tests running in the serial `TokenExchangeVariableCollection`.
- Binding classes and the context objects they inject are `public` (a Reqnroll requirement);
  keep helper members `internal`.
- Anything observable over HTTP still belongs in `tests/IntegrationTests/`.

Reqnroll.xUnit replaces this assembly's xUnit test framework with its own, which keeps
xUnit's parallel and non-parallel collection behavior.

---

## TDD Sequence (root §Implementation Order)

For new service code, write the unit test first:

```
1. Write failing security test (A01 IDOR / role check)         → red
2. Write failing happy-path test                                → red
3. Implement minimum code to pass                               → green
4. Add edge-case tests (boundary, null, empty, concurrent)     → red → green
5. Refactor                                                    → still green
```

Coverage target: **90% of new code** (root §Test Coverage).

---

## Running

```bash
# All unit tests
dotnet test tests/Api.Tests/RajFinancial.Api.Tests.csproj

# One service
dotnet test tests/Api.Tests --filter "FullyQualifiedName~AssetService"

# One test
dotnet test tests/Api.Tests --filter "FullyQualifiedName~AssetServiceTests.GetAssetsAsync_returns_403_when_caller_lacks_advisor_role"

# In-process BDD scenarios only
dotnet test tests/Api.Tests --filter "Category=inprocess"

# Coverage
dotnet test tests/Api.Tests --collect:"XPlat Code Coverage"
```

Tests must run **without** a Functions host, **without** a SQL Server, **without** network.
A failure to satisfy any of those is a defect in the test.

---

## What does NOT belong here

| Concern | Goes here |
|---------|-----------|
| HTTP request/response shape, status codes, content negotiation | `tests/IntegrationTests/` (BDD) |
| Architecture / layering invariants (e.g., "Functions don't reference DbContext") | `tests/Architecture.Tests/` |
| Real database, real auth tokens, real Functions host | `tests/IntegrationTests/` |
| Browser, navigation, a11y of UI | `tests/e2e/` |
| React component behavior | `src/Client/src/**/__tests__/` (Vitest) |
