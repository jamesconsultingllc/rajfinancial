# Avalonia AI Ask Vertical (Route A — via API)

> **⛔ SUPERSEDED 2026-12-18 by [ADR 0004](../adr/0004-stay-on-react-archive-avalonia.md).** The React SPA stays the only client; the Avalonia client was removed from `develop` and archived under the `archive/avalonia-2026-12` tag. Kept for the decision record only. Do not implement against this file.

**Date:** 2026-05-25
**Branch:** `feature/avalonia-ai-ask-vertical`
**Parent plan:** [`2026-05-11-avalonia-replacement-plan-a.md`](2026-05-11-avalonia-replacement-plan-a.md)

## Decision

Local Ollama can power the desktop client's AI features today, without waiting for
BYOK to un-park. The server-side `OllamaChatClientProvider` is already the default
dev provider; the client only needs to call the standard `POST /api/ai/ask`
endpoint, and the API picks the right provider per environment (Ollama in dev,
Foundry/Anthropic in prod). Provider selection is purely a server concern.

This downgrades plan A §13 #18(c) "Ollama deconfliction" from a Phase 4b gate to
**resolved-by-policy**: the server owns the local-LLM path; the client just
consumes the standard ask endpoint.

## Scope (one PR, one vertical slice)

### `src/Client.Core`
- `IApiClient.AskAsync(AiAskRequest, CancellationToken) → Task<AiAnsweredQuestion>`
- `MemoryPackApiClient.AskAsync` + private `SendJsonAsync<TReq, TResp>` helper.
  AI endpoint is JSON-only (per `AiAnsweredQuestion` remarks); reuses existing
  bearer-token plumbing.
- EventIds 30200–30209 reserved for AI ask client-side log events
  (Client.Core range 30000–39999 per `ClientObservabilityDomains`).

### `src/Client.App`
- `ViewModels/AiAskViewModel.cs` + `AiAskViewModel.Logging.cs` —
  `ObservableObject` with `Question`/`Answer`/`EchoedQuestion`/`Citations`
  /`IsBusy`/`HasError`/`ErrorMessage`/`HasAnswer`; `AskCommand` via
  `[RelayCommand]`; `MapErrorMessage` maps HTTP status → user-visible string.
  EventIds 40300–40302 (Client.App range 40000–49999).
- `Views/AskView.axaml` (+ code-behind) — multi-line question box (max 2000),
  Submit button, busy indicator, error banner with `LiveSetting="Assertive"`,
  answer panel with citations `ItemsControl`. `AutomationProperties` on every
  interactive element.
- `MainWindowViewModel` — new `AiAsk` property + nav entry inserted between
  Dashboard and Profile.
- `App.axaml` — DataTemplate `AiAskViewModel → AskView`.
- `Program.cs` — `services.AddTransient<AiAskViewModel>();`

### Tests
- `tests/Client.Core.Tests/Services/Api/MemoryPackApiClientAskTests.cs` — 13
  tests: null guard, unauthenticated short-circuit, headers/POST/Content-Type
  wiring, JSON body, citations deserialization, all error codes (400/401/403/
  422/429/500), `InteractionRequiredException` → 401 translation, cancellation.
- `tests/Client.Core.Tests/ViewModels/AiAskViewModelTests.cs` — 15 VM tests via
  `NSubstitute` on `IApiClient`: blank-question guard, happy path, trim,
  citations reset, all 6 status-code error mappings, unexpected exception,
  cancellation, clear-on-retry.
- Test project gains a `ProjectReference` to `Client.App` and a `PackageReference`
  to `NSubstitute 5.3.0`. The architecture rule (`ClientCore_ShouldNotDependOn_Avalonia`)
  is unaffected — it scans the `Client.Core` source assembly, not the test project.

## Acceptance criteria

- [x] `dotnet build src/Client.App/...` clean (0 warnings, 0 errors).
- [x] `dotnet test tests/Client.Core.Tests` — 57 passed (15 new VM tests + 13
      new API client tests + 29 pre-existing).
- [x] `dotnet test tests/Architecture.Tests` — 66 passed (no Avalonia leak into
      `Client.Core`).
- [x] `dotnet test tests/Api.Tests` — 1243 passed (no regressions).
- [x] `AutomationProperties.Name` (and `HelpText`/`LiveSetting` where appropriate)
      on every interactive element in `AskView.axaml`.
- [x] Source-gen `[LoggerMessage]` for every log site; no `logger.LogX(...)` calls.
- [ ] Manual smoke (deferred to PR review): `ollama serve` + `llama3.1:8b` →
      `func start --useHttps` → launch Client.App → sign in → submit
      "What is compound interest?" → answer renders.

## Out of scope (deferred)

- Headless Avalonia integration test for `AskView` — Phase 1c hardening pass.
- Streaming responses (endpoint is request/response, not SSE).
- Conversation history / multi-turn.
- Multimodal Ask (`POST /api/ai/ask/multimodal`) — separate endpoint, separate
  vertical.

## Mechanics

- Feature branch off `develop`. PR targets `develop`.
- After PR open: invoke `iterate-pr-review` skill — request Copilot review,
  address comments, resolve, iterate to zero unresolved before merge.
- Per AGENTS.md the integration tier (`tests/IntegrationTests`) only needs to
  be re-run if the API surface changed; this vertical is client-only and reuses
  the existing `POST /api/ai/ask` endpoint, so unit + architecture tests are
  the relevant pre-merge gate.
