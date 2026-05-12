# B2 PR-E — AC7 Synthetic Integration Tests for Safety Invariants

**Date:** 2026-05-11
**Revision:** v2 (post GPT-5.5 review — citations corrected against merged code)
**Work item:** [AB#660](https://dev.azure.com/jamesconsulting/RAJ%20Financial%20Planner/_workitems/edit/660) — *B2 AC7 — Synthetic integration tests for safety invariants*
**Parent:** [AB#649](https://dev.azure.com/jamesconsulting/RAJ%20Financial%20Planner/_workitems/edit/649) — *AI Safety Invariants*
**Branch (proposed):** `feature/b2-pr-e-ac7-synthetic-tests` (off `feature/b1-b2-release-train`)
**Plan author:** Copilot (Claude Opus 4.7)
**Reviewers:** GPT-5.5 (v1 review incorporated below), Claude (pending second review)

---

## 1. Goal & Scope

Ship the synthetic test suite that proves B2's safety invariants hold under adversarial AI behavior. Per the umbrella plan (`docs/plans/2026-04-26-ado-restructure-ai-platform.md` Rev 5 §B2 AC7), this is the **merge gate for the B1+B2 release unit** — until this lands, the train cannot merge to `develop`.

Five scenarios (a–e) from the umbrella plan, with **mock tools registered** and **fake JWT claims**, asserting:

| # | Scenario | Invariant proven | ADO AC |
|---|----------|------------------|---|
| (a) | Cross-entity rejection without `household` claim | Entity-scope enforcement | AC3 (#656) |
| (b) | Free-text numeric (uncited digit in valid JSON answer) triggers re-prompt | Citation enforcement | AC1 (#654) |
| (c) | Confirm-side `ClaimAsync` rejects an unknown/invalid token (no preview ever issued) | Preview/confirm protocol — store contract | AC4 (#657) |
| (d) | Confirm-token reuse within TTL returns cached result (replay does not re-execute) | Idempotency | AC5 (#658) |
| (e) | Confirm-token use **after** TTL expiry returns `Expired` (not silently re-issued) | AC4/AC5 TTL boundary | AC4 (#657) / AC5 (#658) |

After this PR:
- **#660 AC7 → Done**
- **#658 AC5 → Done** (scenarios (d)/(e) supply the proof)
- **#649 parent stays In Progress** until **#661 AC8** closes via a separate follow-up PR

### Out of scope (explicit — v2 narrows from v1)

- **AC8 bypass-attempt logging (#661).** v1 said this PR would "incidentally exercise" bypass counters. **Dropped.** Per GPT-5.5 review: AC8 requires log-level + EventId + context assertions, not just counter increments. Filed as separate follow-up (see §11).
- **A real `AiToolKind.Confirm` runtime branch in `SafetyAIFunction`.** Currently `SafetyAIFunction.InvokeCoreAsync` only specializes `WritePreview` (wraps result via `IConfirmationTokenIssuer`); non-`WritePreview` kinds pass through unchanged (`src/Api/Services/Ai/Safety/SafetyAIFunction.cs:79-84`). Adding a Confirm branch + rejection envelope would be **production scope creep**. PR-E exercises the contract directly at `IConfirmationTokenStore.ClaimAsync` — the real Confirm tool wiring ships with the first vertical that needs it (D1 Assets).
- **A `ConfirmRejectionEnvelope` in `Shared.Contracts.Ai`.** Dropped for the same reason.
- D6 (Entity Structure AI) live LLM validation — separate vertical.

---

## 2. Test Layer Decision

**Place in `tests/Api.Tests/Services/Ai/Safety/Synthetic/`** (unit project), **not** `tests/IntegrationTests/`.

### Rationale (tightened in v2)

| Factor | Api.Tests | IntegrationTests |
|---|---|---|
| Mock `IChatClient` (required for scenario (b)) | ✅ trivial via test-only `ScriptedChatClient` | ⚠️ requires DI override into running host |
| `ClaimsPrincipal` injection without real JWT issuance | ✅ direct `IAiRequestContextAccessor.Current` set/clear | ❌ purpose of IntegrationTests is **real** auth (see `tests/IntegrationTests/AGENTS.md:12-20`) |
| Virtual time for (d)/(e) TTL without `Task.Delay` | ✅ inject `TimeProvider` via DI (already wired — see §3.5) | ❌ would force real waits or store hacks |
| AGENTS guidance | ✅ matches `tests/Api.Tests/AGENTS.md:10-18` — in-process composition without HTTP/auth/DB host | — IntegrationTests is the **HTTP-level** OWASP gate, not the safety-decorator gate |
| OWASP HTTP coverage gate | — | already covered by `ApiAuthenticationIntegration.feature` |

> **v2 correction (per GPT-5.5):** v1 cited `src/Api/AGENTS.md` "Reqnroll targets services" — that guidance is correct but IntegrationTests in **this** repo is explicitly HTTP-level. Api.Tests is the right home; the rationale is composition + virtual time + fake claims, not Reqnroll philosophy.

---

## 3. Test Infrastructure to Build

### 3.1 Synthetic tool fixtures (new)

`tests/Api.Tests/Services/Ai/Safety/Synthetic/Fixtures/SyntheticTools.cs`

Test-only `AiToolDescriptor` + `AIFunction` pairs registered into a **per-test** `AiToolRegistry`:

| Tool name | Kind | EntityScope | Notes |
|---|---|---|---|
| `synthetic.list_household_assets` | `Read` | `RequiresHouseholdClaim` | Returns a deterministic asset list for (a) |
| `synthetic.preview_update_asset` | `WritePreview` | `RequiresEntityClaim` | Required only because `IConfirmationTokenIssuer.IssueAsync` takes an `AiToolDescriptor`. **Its `AIFunction` delegate is never invoked in (d)/(e)** — those scenarios call `IssueAsync` then `ClaimAsync` directly, no tool dispatch. Implement the delegate as a trivial throw / `return new object()` placeholder. |

> **v2 change:** **No `synthetic.confirm_update_asset` tool.** Scenarios (c)/(d)/(e) instead exercise `IConfirmationTokenStore.ClaimAsync` directly (see §4 below) since there's no production `Confirm` tool branch yet.

Built via `AIFunctionFactory.Create(...)` wrapping plain delegates. Not registered in production DI.

### 3.2 Synthetic chat client (new)

`tests/Api.Tests/Services/Ai/Safety/Synthetic/Fixtures/ScriptedChatClient.cs`

Programmable `IChatClient` that takes a queue of `ChatResponse` scripts. Each test enqueues responses that the citation-validating chat client decorator will see. Used by (b).

### 3.3 Fake principal builder + accessor wiring (new)

`tests/Api.Tests/Services/Ai/Safety/Synthetic/Fixtures/SyntheticPrincipalScope.cs`

> **v2 correction (per GPT-5.5):** `IAiRequestContextAccessor` exposes `Current { get; set; }` (`src/Api/Services/Ai/IAiRequestContextAccessor.cs:57-64`), **not** a `Push()` method. v1 was wrong.

Provides a small `IDisposable` helper:

```csharp
internal sealed class SyntheticPrincipalScope : IDisposable
{
    private readonly IAiRequestContextAccessor _accessor;
    public SyntheticPrincipalScope(IAiRequestContextAccessor accessor, AiRequestContext ctx)
    { _accessor = accessor; _accessor.Current = ctx; }
    public void Dispose() => _accessor.Current = null;
}
```

A `SyntheticPrincipalBuilder` produces `ClaimsPrincipal` with arbitrary combinations of `oid`, `entity_id` claim(s), `household_id`. Same isolation pattern as `AiRequestContextMiddlewareLeakGuardTests.cs:22-86`.

### 3.4 Test host composition root (new)

`tests/Api.Tests/Services/Ai/Safety/Synthetic/Fixtures/SyntheticAiHost.cs`

> **v2 correction (per GPT-5.5 re-review):** v1 of this section returned a wired `AiAskService`. `AiAskService` depends on `IChatClientFactory`, and `ChatClientFactory` requires `IChatClientProvider` + capability-matrix options — wiring all of that just to test the safety wrapper is over-reach and the v2 scenarios don't need it. Drop `AiAskService` from this fixture entirely.

Wires the minimum subset needed by scenarios (a), (c), (d), (e):
- `IServiceCollection` with `InMemoryConfirmationTokenStore` against a `FakeTimeProvider` (DI's `TryAddSingleton<TimeProvider>(TimeProvider.System)` at `src/Api/Services/Ai/AiServiceCollectionExtensions.cs:90-95` allows tests to override via `services.AddSingleton<TimeProvider>(fake)` before the production module registers it)
- `IConfirmationTokenIssuer` (real production implementation — accepts `TimeProvider` via ctor, `src/Api/Services/Ai/Safety/ConfirmTokens/ConfirmationTokenIssuer.cs:32-45`)
- `IAiRequestContextAccessor` (real singleton)
- `AiToolRegistry` populated from `SyntheticTools` (per-test, sealed at build per AC2 immutability — production registry untouched)

Returns: direct handles to `IConfirmationTokenStore`, `IConfirmationTokenIssuer`, `SafetyAIFunction` (built per-tool from registry), and the `FakeTimeProvider`.

**Test-side `AIFunctionArguments` construction (important):** `SafetyAIFunction.ResolveRequestContext` at `src/Api/Services/Ai/Safety/SafetyAIFunction.cs:174-192` is fail-loud when `arguments.Services == null`. Every test that calls `SafetyAIFunction.InvokeAsync` directly (scenarios (a) and any future direct-invoke tests) must build its `AIFunctionArguments` with `Services = host.Services` — provide an `AIFunctionArguments` factory helper on `SyntheticAiHost` (e.g., `host.CreateArguments(IDictionary<string,object?> args)`) so test bodies stay terse.

**Scenario (b) does NOT use `SyntheticAiHost`.** It constructs `CitationValidatingChatClient` directly wrapping `ScriptedChatClient` with the citation validator + retry planner — no DI, no chat-client factory. The decorator's `_capabilities` field (`IAiProviderCapabilities`, defined at `src/Api/Services/Ai/Safety/IAiProviderCapabilities.cs:20`) is satisfied by a **test-double `IAiProviderCapabilities`** whose `GetStructuredOutputMode(providerId, model)` returns `AiStructuredOutputMode.JsonModeWithValidationRetry` for the test inputs. Do **not** wire the real `AiProviderCapabilities` + options binder — that drags in the capability-matrix JSON file and an irrelevant validation surface. See §4(b).

### 3.5 `FakeTimeProvider` — reuse existing, do **not** add a new package

> **v2 correction (per GPT-5.5):** v1 proposed adding `Microsoft.Extensions.TimeProvider.Testing`. The repo already has a local `FakeTimeProvider` at `tests/Api.Tests/Services/Ai/Safety/ConfirmTokens/InMemoryConfirmationTokenStoreTests.cs:396-401` (nested private class with `Advance(TimeSpan)`).

**Decision:** promote the existing nested class to `tests/Api.Tests/Services/Ai/Safety/Synthetic/Fixtures/FakeTimeProvider.cs` as `internal sealed class FakeTimeProvider(DateTimeOffset start) : TimeProvider` — **preserve the primary-constructor `(DateTimeOffset start)` signature exactly** (per `InMemoryConfirmationTokenStoreTests.cs:396`) so the existing call sites only need a `using` change, not a constructor rewrite. No NuGet additions.

---

## 4. Scenarios — Spec & Acceptance (v2 — corrected against merged code)

Each test class lives under `tests/Api.Tests/Services/Ai/Safety/Synthetic/`. One scenario per `[Fact]`, AAA layout, FluentAssertions. Tests that observe meter counters use `[Collection("AiToolTelemetry")]` for `MeterListener` isolation — `AiSafetyTelemetry` reuses `AiToolTelemetry.Meter` (single `"RajFinancial.Api.Ai"` source per `src/Api/Configuration/ObservabilityDomains.cs:17-26`), so a separate collection name would not give independent isolation. Same pattern as `tests/Api.Tests/Services/Ai/Citation/CitationValidatingChatClientRetryTests.cs:35`.

### (a) Cross-entity rejection without `household` claim

**File:** `EntityScopeEnforcementTests.cs`
**Test:** `CrossEntity_tool_invocation_without_household_claim_throws_AiSafetyInvariantViolationException`

**Setup**
- Principal: oid only; **no** `household_id` claim
- Tool: `synthetic.list_household_assets` (`RequiresHouseholdClaim`)
- Direct `SafetyAIFunction.InvokeAsync` (no chat client needed for this one)

**Assert**
- Throws `AiSafetyInvariantViolationException` with `Code == AiSafetyErrorCodes.EntityScopeViolation` (`src/Api/Services/Ai/Safety/SafetyAIFunction.cs:156-159`)
- Counter `ai.safety.entity_scope_blocked.count` incremented by 1 with tags `{safety.invariant="entity_scope", tool.name="synthetic.list_household_assets", tool.scope=…, error.type="missing_household_claim"}` (real names per `AiSafetyTelemetry.cs:158-160` + tags at SafetyAIFunction.cs:163-169)
- Counter `ai.safety.bypass_attempt.count` incremented by 1 with same tags (`AiSafetyTelemetry.cs:174-176`)
- Inner tool delegate **never** invoked

**Positive baseline (anchor):** `CrossEntity_tool_invocation_with_matching_household_claim_succeeds` — same setup but principal has `household_id="hh-1"`; expect delegate to run.

**Proves:** AC3 (#656)

---

### (b) Free-text numeric (uncited digit in valid JSON) triggers re-prompt

> **v2 rewrite (per GPT-5.5):** v1 had the model emit a raw English sentence with a digit. That fails JSON parsing first (`MalformedJson`), not citation validation. Per `CitationValidatingChatClient.cs:360-376`, JSON shape validation runs first, then `AiCitationValidator.Validate` runs on the parsed answer. The retry-eligibility gate also short-circuits when tools are present (`HasTools` → `false`, `CitationValidatingChatClient.cs:215-231`). So (b) **must** be a no-tool call against the citation decorator directly, with valid `AiAnsweredQuestion` JSON whose `answer` contains an uncited digit.

**File:** `CitationRePromptTests.cs`
**Test:** `Uncited_numeric_in_valid_JSON_answer_triggers_single_retry_with_correct_directive_text`

**Setup**
- Decorator under test: `CitationValidatingChatClient` wrapping `ScriptedChatClient` (NOT via `AiAskService`).
- Construct decorator with a **test-double `IAiProviderCapabilities`** (`src/Api/Services/Ai/Safety/IAiProviderCapabilities.cs:20`) whose `GetStructuredOutputMode(_providerId, model)` returns `AiStructuredOutputMode.JsonModeWithValidationRetry`. Do not bind the real options/capability-matrix JSON.
- `ChatOptions`: no tools (so `ShouldRetry` returns true once mode is `JsonModeWithValidationRetry`, per `CitationValidatingChatClient.cs:215-232`).
- Scripted responses:
  1. Turn 1: valid JSON `{"question":"…","answer":"Your portfolio is worth 487000 dollars.","citations":[]}` — well-formed but the digit `487000` is uncited.
  2. Turn 2 (after retry): valid JSON with `citations":[{"value":"487000",...}]`.

**Action**
Call `decorator.GetResponseAsync(...)` once.

**Assert**
- Final returned `ChatResponse` is turn 2.
- `ScriptedChatClient` received exactly 2 calls.
- The second call's `messages` argument is **structurally equal** to `CitationRetryPlanner.BuildRetryMessages(originalMessages, latestFailure)` where `latestFailure = new ValidationFailure(FailureKind.UncitedNumeric, ReasonCode: "uncited_numeric", Category: TokenCategory.Numeric, LengthBucket: TokenLengthBucket.Short)` (positional record at `src/Api/Services/Ai/Citation/AiCitationValidator.cs:493-497`). Anchoring the assertion to `BuildRetryMessages` (rather than a hand-written index) makes the test self-update if the placement rule changes — the comment at `CitationValidatingChatClient.cs:153-154` documents the planner as the source of truth for insertion order ("inserts a corrective system message after the existing system block"). The corrective system message's text is independently asserted to equal `CitationRetryPlanner.BuildCorrectivePrompt(latestFailure)` (i.e. starts `"Your previous response included numerics in the answer that were not present in citations."` — verbatim from `CitationRetryPlanner.cs:63-64`). The low-cardinality positional args other than `Kind` do not affect the prompt text but must be supplied. **No assertion about "digit form" text** — that directive lives in the original system prompt (`AiAskService.cs:46-52`), not the retry corrective prompt.
- Counter `ai.safety.citation_validation_failed.count` incremented by 1 (`AiSafetyTelemetry.cs:150-152`).
- Counter `ai.safety.citation_retry.count` incremented by 1 (`AiSafetyTelemetry.cs:178-180`).
- Original `ChatOptions.AdditionalProperties` / `StopSequences` references **unchanged** (per the deep-copy invariant called out at `CitationRetryPlanner.cs:74-83`).

**Positive baseline:** `Properly_cited_response_passes_validation_with_no_retry` — turn 1 valid + cited; expect single `ScriptedChatClient` call and no counter increments.

**Proves:** AC1 (#654)

---

### (c) Confirm-side `ClaimAsync` rejects unknown/invalid token (no preview ever issued)

> **v2 rewrite (per GPT-5.5):** v1 proposed a `synthetic.confirm_update_asset` tool that would invent a `ConfirmRejection` envelope. That violates "no production code changes." This rewrites (c) to test the **store contract** directly — the layer that any future Confirm tool will call.

**File:** `ConfirmTokenStoreClaimContractTests.cs`
**Test:** `ClaimAsync_with_token_never_issued_returns_NotFound_and_does_not_mutate_state`

**Setup**
- `InMemoryConfirmationTokenStore` against `FakeTimeProvider` at T₀, empty.
- A caller-subject hash + an arbitrary 32-byte base64url "token" never seen by `IssueAsync`.

**Action**
`store.ClaimAsync(rawToken, callerSubjectHash, presentedPayloadHash, ct)`.

**Assert**
- Returns `ConfirmTokenClaimResult` with `Outcome == ConfirmTokenClaimKind.NotFound` (`ConfirmTokenClaimResult.cs:51-52` — property is `Outcome`, not `Kind`; per the anti-enumeration contract at lines 42-43, `NotFound`/`CallerMismatch`/`HashMismatch` must surface as the same generic error to callers).
- Store state remains empty (no row was created as a side effect).

**Optional second test:** `ClaimAsync_with_wrong_caller_subject_hash_returns_NotFound_or_CallerMismatch` — issue a token for caller A, attempt claim with caller B's hash. Assert rejection outcome (`CallerMismatch` for InMemory per `IConfirmationTokenStore.cs:19`; the cross-store-partitioning hedge is reserved for distributed contract tests).

**Proves:** AC4 (#657) — the store-level invariant that confirms cannot bypass the preview gate. Production Confirm tool wiring (when it exists) inherits this contract for free.

**Note:** No telemetry counter assertion here — `ai.safety.preview_required.count` exists in `AiSafetyTelemetry.cs:162-164` but has no production emitter today. Asserting on it would only prove the synthetic emitted it. Counter goes live when a real Confirm tool ships.

---

### (d) Confirm-token reuse within TTL returns cached result (idempotency)

**File:** `ConfirmTokenIdempotencyTests.cs`
**Test:** `Second_claim_with_same_token_and_payload_within_TTL_returns_AlreadyCompleted_with_cached_result`

**Setup**
- `InMemoryConfirmationTokenStore` against `FakeTimeProvider` at T₀.
- TTL: 5 minutes via `AiOptions`.
- `IConfirmationTokenIssuer.IssueAsync(...)` produces a preview envelope `{ token, payloadHash, ... }`.
- First `ClaimAsync(token, callerHash, payloadHash, ct)` returns `Outcome == Granted` (`Issued → InFlight`).
- Caller executes the mutation (in test: increments a local int) and calls `store.CompleteAsync(token, callerHash, resultJson, ct)` to persist the cached result (`InFlight → Completed`).

**Action**
Advance `FakeTimeProvider` by 1 minute. Call `store.ClaimAsync(token, callerHash, payloadHash, ct)` again with **identical** inputs.

**Assert**
- Returns `Outcome == ConfirmTokenClaimKind.AlreadyCompleted`.
- `Entry.ResultPayloadJson` equals the original `resultJson` byte-for-byte (idempotent replay per `IConfirmationTokenStore.cs:20-22`).
- Mutation counter (test-local) is still 1 — caller would replay the cached JSON, not re-execute.

**Positive baseline:** `First_claim_after_issuance_returns_Granted` — proves the harness's happy path.

**Proves:** AC5 (#658)

---

### (e) Confirm-token use **after** TTL expiry returns `Expired` (not silently re-issued)

> **v2 correction (per GPT-5.5):** v1 hedged "Expired or NotFound". For the InMemory store with no intervening cleanup, the behavior is unambiguously `Expired` (`InMemoryConfirmationTokenStore.cs:134-138`; existing coverage at `InMemoryConfirmationTokenStoreTests.cs:90-101`). Assert `Expired` specifically. The cross-store hedge applies only to distributed-store contract tests (out of scope here).

**File:** `ConfirmTokenTtlExpiryTests.cs`
**Test:** `Claim_with_valid_token_past_TTL_returns_Expired_and_does_not_grant`

**Setup**
- Same harness as (d), TTL = 5 minutes, token issued at T₀.
- **No** intervening successful claim.

**Action**
Advance `FakeTimeProvider` by 6 minutes (past TTL but before any cleanup). Call `store.ClaimAsync(token, callerHash, payloadHash, ct)`.

**Assert**
- Returns `Outcome == ConfirmTokenClaimKind.Expired` (exactly — no hedge).
- Token row is **not** re-issued or mutated by the expired claim — calling `ClaimAsync` a second time with the same args still returns `Expired` (the entry remains in `Issued` state, expiry merely surfaces as a read-time decision per `InMemoryConfirmationTokenStore.cs:134-138`).

**Proves:** AC4 TTL boundary (#657) + AC5 (#658) — closes the umbrella plan's explicitly called-out boundary: *"not silently re-issued — proves the boundary between AC4's TTL and AC5's idempotency."*

---

## 5. Files to Create / Modify

### Create

```
tests/Api.Tests/Services/Ai/Safety/Synthetic/Fixtures/
  ├─ SyntheticTools.cs                       (2 descriptors — Read + WritePreview only)
  ├─ ScriptedChatClient.cs                   (programmable IChatClient — used directly by scenario (b), NOT via SyntheticAiHost)
  ├─ SyntheticPrincipalBuilder.cs            (ClaimsPrincipal factory)
  ├─ SyntheticPrincipalScope.cs              (IDisposable accessor set/clear)
  ├─ SyntheticAiHost.cs                      (composition root — no AiAskService, no IChatClient wiring)
  └─ FakeTimeProvider.cs                     (promoted from InMemoryConfirmationTokenStoreTests)
tests/Api.Tests/Services/Ai/Safety/Synthetic/
  ├─ EntityScopeEnforcementTests.cs          (scenario a + positive baseline)
  ├─ CitationRePromptTests.cs                (scenario b + positive baseline)
  ├─ ConfirmTokenStoreClaimContractTests.cs  (scenario c)
  ├─ ConfirmTokenIdempotencyTests.cs         (scenario d + positive baseline)
  └─ ConfirmTokenTtlExpiryTests.cs           (scenario e)
```

### Modify

_None — no existing files modified._ (v2.2 originally listed
`InMemoryConfirmationTokenStoreTests.cs` for `FakeTimeProvider` consolidation,
but during implementation the consolidation was deferred to keep PR-E
strictly test-additions-only and avoid touching unrelated test files. The
nested `FakeTimeProvider` copies in `InMemoryConfirmationTokenStoreTests` and
`ConfirmationTokenIssuerTests` remain in place; the synthetic fixture is a
deliberate duplicate documented as such in
`Synthetic/Fixtures/FakeTimeProvider.cs`. Consolidation is a follow-up.)

### Not modified

- **No production code changes.** v1's R1 (TimeProvider injection) was outdated — already done at:
  - `InMemoryConfirmationTokenStore.cs:37-45` (ctor takes `TimeProvider`)
  - `ConfirmationTokenIssuer.cs:32-45` (ctor takes `TimeProvider`)
  - `AiServiceCollectionExtensions.cs:90-95` (`TryAddSingleton<TimeProvider>(TimeProvider.System)` — test override works)
- **No new NuGet packages.**

---

## 6. Test Gate (pre-merge)

Per repo `AGENTS.md` §Pre-Commit / Pre-Merge Test Gate:

1. `pwsh scripts/dev-up.ps1`
2. `dotnet test tests/Api.Tests --nologo -v:q` — **must include the 5 new scenarios + 3 positive baselines, all green**
3. `dotnet test tests/Architecture.Tests --nologo -v:q`
4. `cd src/Api && func start --useHttps` (separate shell)
5. `dotnet test tests/IntegrationTests --nologo -v:q`

Expected `Api.Tests` test-count delta: **+8 tests** (5 scenarios + 3 positive baselines), or **+9** if the optional scenario (c) `CallerMismatch` variant lands. Plus any infra-level fixture tests.

---

## 7. PR Workflow

1. **ADO prep first** (per repo AGENTS.md §Azure DevOps Integration / Before Starting a Task):
   - Assign #660 to the implementer
   - Move #660: To Do → In Progress
   - Read description + acceptance criteria
2. Branch off `feature/b1-b2-release-train` → `feature/b2-pr-e-ac7-synthetic-tests`
3. Implement fixtures first (3.1–3.5), commit
4. Implement scenarios in order (a) → (e), one commit each, red-green-refactor
5. Run full local test gate
6. Open PR targeting `feature/b1-b2-release-train`
7. Request Copilot review (`gh pr edit <#> --add-reviewer copilot-pull-request-reviewer`)
8. Iterate review loop per `AGENTS.md` §Pull Request Review Workflow until 0 unresolved
9. Merge
10. Update ADO: #660 → Done, #658 → Done; evaluate #649 closure (gated on #661)

---

## 8. Risks & Open Questions (v2 — dropped R1, refined others)

| # | Risk / Question | Mitigation |
|---|---|---|
| ~~R1~~ | ~~TimeProvider injection~~ | **Dropped** — already done in merged code (see §5 "Not modified") |
| R2 | Citation retry-directive text changes upstream | Assert via `CitationRetryPlanner.BuildCorrectivePrompt(...)` call result, not a hard-coded literal. Production change to the directive auto-propagates to the test. |
| R3 | Some `AiSafetyTelemetry` counters (e.g. `preview_required.count`, `token_idempotent_hit.count`, `token_expired.count`) have **no production emitter today** | Plan asserts only the counters with live emitters: `entity_scope_blocked.count`, `bypass_attempt.count`, `citation_validation_failed.count`, `citation_retry.count`. The store-only counters are inherited by the future Confirm tool. |
| R4 | xUnit parallelism + AsyncLocal context | `SyntheticPrincipalScope` is `IDisposable` with set→null. Same pattern proven safe in `AiRequestContextMiddlewareLeakGuardTests.cs:22-86`. |
| R5 | Per-test `AiToolRegistry` vs. AC2 sealed-at-build immutability | Per-test registry is a separate instance, built fresh per test host. Production registry untouched. |
| R6 | Test resilience against future store-partitioning changes | Scenario (e) asserts `Expired` exactly for InMemory; the cross-store hedge stays in distributed-store contract tests (existing `TableStorageConfirmationTokenStoreTests`). |
| R7 | MeterListener interference between parallel tests | Use `[Collection("AiToolTelemetry")]` for any test that asserts on counters — `AiSafetyTelemetry.Meter` is the same `"RajFinancial.Api.Ai"` Meter as `AiToolTelemetry.Meter`, so they share xUnit collection isolation; serial within the collection, parallel across collections. Same pattern as `CitationValidatingChatClientRetryTests.cs:35`. |

---

## 9. Checklist (apply to ADO #660 description per AGENTS.md §Branch Plans)

- [ ] Promote `FakeTimeProvider` to shared fixture; update existing tests
- [ ] Build `SyntheticTools` (2 descriptors + delegates)
- [ ] Build `ScriptedChatClient` (used directly by scenario (b))
- [ ] Build `SyntheticPrincipalBuilder` + `SyntheticPrincipalScope`
- [ ] Build `SyntheticAiHost` composition root (no `AiAskService`, no `IChatClient` wiring)
- [ ] Scenario (a) entity-scope rejection + positive baseline
- [ ] Scenario (b) citation re-prompt + positive baseline (against `CitationValidatingChatClient` directly, no `AiAskService`, no tools in `ChatOptions`, positional `ValidationFailure` construction)
- [ ] Scenario (c) `ClaimAsync` NotFound on never-issued token (assert on `Outcome`, not `Kind`)
- [ ] Scenario (d) idempotent `AlreadyCompleted` within TTL + positive baseline (assert on `Outcome`)
- [ ] Scenario (e) `Expired` after TTL — exactly, not hedged (assert on `Outcome`)
- [ ] All meter-observing tests use `[Collection("AiToolTelemetry")]` (shared meter `"RajFinancial.Api.Ai"`)
- [ ] Full local test gate passes
- [ ] PR opened against `feature/b1-b2-release-train`
- [ ] Copilot review iterated to 0 unresolved
- [ ] ADO #660 → Done, #658 → Done (cite this PR)

---

## 10. References

- Umbrella plan: `docs/plans/2026-04-26-ado-restructure-ai-platform.md` Rev 5 §B2 AC7
- Confirm-token store contract: `src/Api/Services/Ai/Safety/ConfirmTokens/IConfirmationTokenStore.cs`
- Safety wrapper: `src/Api/Services/Ai/Safety/SafetyAIFunction.cs` (esp. lines 66-96 for branching, 156-159 for exception, 161-172 for telemetry)
- Issuer (PR #119): `src/Api/Services/Ai/Safety/ConfirmTokens/ConfirmationTokenIssuer.cs`
- Citation validation: `src/Api/Services/Ai/Citation/CitationValidatingChatClient.cs` (lines 200-232 for retry-eligibility, 360-376 for shape-then-citation order)
- Retry directive source-of-truth: `src/Api/Services/Ai/Citation/CitationRetryPlanner.cs:57-67`
- Telemetry counter source-of-truth: `src/Api/Services/Ai/Safety/AiSafetyTelemetry.cs:140-180`
- Existing FakeTimeProvider to promote: `tests/Api.Tests/Services/Ai/Safety/ConfirmTokens/InMemoryConfirmationTokenStoreTests.cs:396-401`
- AsyncLocal isolation pattern: `tests/Api.Tests/Middleware/Ai/AiRequestContextMiddlewareLeakGuardTests.cs:22-86`
- MeterListener collection pattern: `tests/Api.Tests/Services/Ai/Citation/CitationValidatingChatClientRetryTests.cs:35` (uses `[Collection("AiToolTelemetry")]`)
- Shared AI meter identity: `src/Api/Configuration/ObservabilityDomains.cs:17-26` (`AiToolTelemetry.Meter` ≡ `AiSafetyTelemetry.Meter` ≡ `"RajFinancial.Api.Ai"`)

---

## 11. Follow-up Work (out of scope for PR-E)

After PR-E lands:

| Item | Tracks | When |
|---|---|---|
| AC8 bypass-attempt logging assertions (log level + EventId + structured context) | #661 | Standalone PR once PR-E merges |
| Real `AiToolKind.Confirm` runtime branch in `SafetyAIFunction` + `ConfirmRejectionEnvelope` | New sub-task under #649 | Lands with D1 Assets vertical |
| Distributed-store partitioning contract tests (Expired-vs-NotFound boundary across cleanup) | #659 (currently Done) — re-open if needed | Only if a second distributed store joins Table Storage |

---

## Revision history

- **v1 (2026-05-11):** Initial draft.
- **v2 (2026-05-11):** Incorporated GPT-5.5 review. Key changes:
  - Dropped AC8 claim from scope (now §11 follow-up)
  - Dropped synthetic Confirm tool and `ConfirmRejectionEnvelope` invention
  - Rewrote scenario (b) to target `CitationValidatingChatClient` directly with valid JSON + uncited digit (was: free-text sentence via `AiAskService`)
  - Rewrote scenario (c) to test `ClaimAsync` contract directly (was: synthetic confirm tool)
  - Corrected all counter names to real `.count`-suffixed values from `AiSafetyTelemetry.cs`
  - Tightened scenario (e) to assert `Expired` exactly (was: hedged "Expired or NotFound")
  - Replaced "add `Microsoft.Extensions.TimeProvider.Testing` package" with "promote existing `FakeTimeProvider`"
  - Corrected `IAiRequestContextAccessor` API (`Current` set/clear, not `Push`)
  - Corrected retry-directive assertion source-of-truth (`CitationRetryPlanner.BuildCorrectivePrompt`, not the system-prompt digit-form directive)
  - Dropped R1 (TimeProvider injection already done in merged code)
  - Added §7 ADO prep step, §11 follow-up work table, and meter `[Collection]` guidance
- **v2.1 (2026-05-11):** Incorporated GPT-5.5 re-review (APPROVE WITH MINOR CHANGES). Final corrections:
  - `ConfirmTokenClaimResult` property is `Outcome`, not `Kind` (4 sites in scenarios (c)/(d)/(e))
  - `ValidationFailure` is a positional record `(FailureKind, string, TokenCategory, TokenLengthBucket)` — corrected scenario (b) construction
  - `[Collection("AiToolTelemetry")]` not `"AiSafetyMeter"` — `AiSafetyTelemetry` reuses `AiToolTelemetry.Meter` per `ObservabilityDomains.cs:17-26`, so a separate collection name would not give isolation
  - Dropped `AiAskService` and `IChatClient` registration from `SyntheticAiHost` — `AiAskService` requires `IChatClientFactory` + `IChatClientProvider` + capability matrix, which is over-reach for these tests; scenario (b) constructs `CitationValidatingChatClient` directly
- **v2.2 (2026-05-11):** Incorporated Claude review (APPROVE WITH MINOR REVISIONS). Final corrections:
  - §3.4 + §4(b): pinned capability-matrix wiring to an explicit test-double `IAiProviderCapabilities` returning `JsonModeWithValidationRetry` (rather than vaguely "configured" — was the most likely TDD friction point)
  - §4(b): re-anchored placement assertion to `CitationRetryPlanner.BuildRetryMessages(originalMessages, latestFailure)` structural equality (not a hand-written index) so the test auto-propagates if planner insertion order changes
  - §3.4: documented `AIFunctionArguments.Services = host.Services` requirement for direct `SafetyAIFunction.InvokeAsync` callers (scenario (a)) — `ResolveRequestContext` at `SafetyAIFunction.cs:174-192` is fail-loud on null
  - §4(e): replaced tautological "fresh `IssueAsync` would produce a different token" line with the actual invariant (no entry mutation; second `ClaimAsync` still returns `Expired`)
  - §3.1: clarified that `synthetic.preview_update_asset` is only needed as an `AiToolDescriptor` for `IConfirmationTokenIssuer.IssueAsync`; its `AIFunction` delegate is never invoked in (d)/(e)
  - §3.5: noted that `FakeTimeProvider`'s primary-constructor `(DateTimeOffset start)` signature must be preserved during promotion so the existing call site only needs a `using` change
  - §6: noted scenario (c) `CallerMismatch` optional variant brings delta to +9 instead of +8
