# AI Testing Pattern

> **Status:** Convention (2026-05-05) — documents the `Category=AiLive` / `@ai-live` tag-gate and the wire-mocked default for AI tests.
> **Scope:** Every new or refactored test that exercises any `IChatClient` pipeline, AI provider, or feature backed by `Microsoft.Extensions.AI`.
> **Owner:** `RajFinancial.Api.Services.Ai.*`

This document is the single written standard for how AI features are tested across the three test layers in this codebase. It exists so the AI work in Epic #393 can grow without burning Azure OpenAI credits on every PR push.

If something in this doc contradicts [`AGENTS.md`](../../AGENTS.md), **AGENTS.md wins** — file a PR to update this doc.

---

## 1. Why this matters

Real LLM API calls cost real money — typical Azure OpenAI GPT-4o pricing is ~$2.50/M input + $10/M output tokens. A naive integration-test suite that hits the live API on every PR push at moderate AI feature surface (~10 BDD scenarios × 2 calls × ~3K input + 300 output tokens) costs ~$0.30/CI run on GPT-4o, ~$0.02 on GPT-4o-mini. At 100 CI runs/month that's $2–$30 in real spend, but the *real* risk is not the steady-state cost — it's the failure modes:

- **Flaky test retries** triple cost on every retry
- **Multi-turn agent loops** that don't bound iterations can burn $1+ per stuck test
- **Local `dotnet test` runs** during dev accidentally trigger live calls
- **Re-embedding seed data** on every CI run creeps up $5–$20/month
- **Snapshot drift loops** (test runs → snapshot updates → test runs) compound

The pattern below fences these failure modes off so the steady-state cost is bounded and predictable.

---

## 2. Three test layers — what's allowed where

| Layer | Path | Live API allowed? | Default behavior |
|---|---|---|---|
| **Unit tests** | `tests/Api.Tests/` | ❌ Never | Mock at `IChatClient` boundary |
| **API BDD integration** | `tests/IntegrationTests/` | ❌ By default | Wire-mocked or fake `IChatClientProvider`. `@ai-live` tag opts in to real API |
| **E2E acceptance** | `tests/e2e/` | ❌ By default | Wire-mocked at the API layer. `@ai-live` tag opts in (rare — only for full-stack drift detection) |

**The default is wire-mocked** because:
- AI features can be tested deterministically only with mocks (real LLMs are non-deterministic by design)
- CI must be free / negligible-cost on every PR
- Live tests catch a different class of issue (provider drift, schema changes) and belong on a separate cadence

---

## 3. The `Category=AiLive` / `@ai-live` tag-gate

### 3.1 .NET (xUnit + Reqnroll)

Live-API tests carry an xUnit trait:

```csharp
[Fact]
[Trait("Category", "AiLive")]
public async Task Asset_creation_via_real_AzureOpenAI_returns_valid_tool_call()
{
    // Hits the real API. Skipped by default.
}
```

For Reqnroll/Gherkin scenarios, tag the scenario:

```gherkin
@ai-live
Scenario: AI suggests asset categorization from real statement text
  Given an authenticated advisor
  When they upload a brokerage statement
  Then the response contains a structured asset list
```

### 3.2 E2E (Cucumber.js + Playwright)

Same `@ai-live` tag convention:

```gherkin
@ai-live @smoke
Scenario: Real AI flow on staging
```

### 3.3 Run filters

```bash
# DEFAULT — what every PR check, dev `dotnet test`, and Action workflow uses.
# Free, fast, deterministic. Excludes any tagged live-API tests.
dotnet test --filter "Category!=AiLive"

# NIGHTLY job ONLY — runs the live-API tests against staging Azure OpenAI.
# Budget impact ~$5–$10/month at typical surface size.
dotnet test --filter "Category=AiLive"

# Cucumber.js E2E
npm test -- --tags 'not @ai-live'    # default
npm test -- --tags '@ai-live'         # nightly
```

### 3.4 CI workflow expectations

- **Per-PR workflow** runs `--filter "Category!=AiLive"` only. Never hits live API.
- **Nightly `develop` workflow** runs `--filter "Category=AiLive"` against the staging Azure OpenAI deployment. Failures alert the team, do not block merges.
- **Pre-release workflow** (manual dispatch) runs the full `Category=AiLive` suite against the prod-like deployment for go/no-go.

---

## 4. The default model for live tests is `gpt-5-mini` (or provider-equivalent cheapest)

Even live tests should default to the cheapest competent model unless the test is *specifically* validating frontier-model capability. The capability-matrix architecture (PR-A2) makes this trivial:

```csharp
// Default for AiLive tests — overridden only when the test asserts behavior
// that requires a frontier model (e.g., capability-matrix validation,
// structured-output schema fidelity on long contexts).
[Trait("Category", "AiLive")]
[Trait("Model", "gpt-5-mini")]
public async Task ...
```

Why mini-by-default: the "mini" tier of any provider's current frontier family is roughly an order of magnitude cheaper than the full-size sibling on both input and output, with no behavioral difference for tool-call routing, JSON-schema responses, or function selection — the *primary* AI capabilities under test.

Use the frontier model only for tests asserting reasoning quality (e.g., capability-matrix validation, structured-output schema fidelity on long contexts).

---

## 5. Required guardrails on `@ai-live` tests

Any test carrying the `AiLive` trait or `@ai-live` tag MUST:

1. **Bound the iteration count** for any agentic / multi-turn flow. Hard cap at 5 turns. Test fails if exceeded — don't let a stuck loop drain credits.

2. **Bound input token budget per test.** Recommend 20K input + 2K output cap per test method. Test fails if approaching the cap. Implementation: use the existing usage telemetry (`Activity.Current.GetTagItem("ai.usage.input_tokens")`) — already populated by the AI pipeline.

3. **Use a content-hash embedding cache.** Don't re-embed the same seed-data document on every CI run. Cache key = `SHA-256(content) + model_id`. Saves $5–$20/month at trivial implementation cost.

4. **Skip on missing credentials.** Use `Skip.IfNull(Environment.GetEnvironmentVariable("AZURE_OPENAI_KEY"))` (or equivalent) rather than failing. Local dev without an API key should not break the build when running `--filter "Category=AiLive"` accidentally.

5. **Use a dedicated test resource group** with strict spending caps. The cleanup script should delete any test-only deployments after the nightly job completes.

---

## 6. Pattern summary by failure mode

| Failure mode | Mitigation |
|---|---|
| **PR push burns credits** | Default filter `Category!=AiLive`; live tests tagged |
| **Flaky test triple-billing** | Cap retries at 2; alert on retry rate >5% |
| **Stuck agent loop** | Hard cap at 5 turns + per-test token budget |
| **Re-embedding seed data** | Content-hash embedding cache |
| **Local `dotnet test` accidental hit** | Default-skip via trait; doc this prominently |
| **Forgetting `--filter`** | CI uses explicit `--filter`; no implicit defaults |
| **Snapshot loop on AI output** | Snapshots only on deterministic structured fields; never raw LLM text |

---

## 7. Cost ceiling expectation (informational)

With the pattern above:

| Activity | Monthly cost (at our scale) |
|---|---|
| Per-PR CI runs (wire-mocked) | $0 |
| Nightly `Category=AiLive` job (mini) | ~$2–$5 |
| Pre-release validation runs | ~$5/release |
| Manual dev exploration | ~$10–$30 |
| **Total dev+test AI burn** | **~$30–$60/month** |

This fits comfortably inside the $150/month Azure dev credit allocation, leaving headroom for the existing infra (~$40) and unexpected investigation spikes.

---

## 8. Anti-patterns (do not do)

- ❌ A test that hits the real API without the `AiLive` trait / `@ai-live` tag.
- ❌ Defaulting to GPT-4o (or any frontier model) for tests that don't specifically validate frontier capability.
- ❌ Multi-turn agent tests without an iteration cap.
- ❌ Tests that run a full RAG pipeline (re-embed + re-index) instead of using fixture data.
- ❌ Hardcoding `api.anthropic.com` / `api.openai.com` / `cognitiveservices.azure.com` URLs in any non-`AiLive` test file.
- ❌ Skipping the cache on prompt-cacheable system prompts in tests — defeats the 50–90% discount.

---

## 9. See also

- [`AGENTS.md`](../../AGENTS.md) — root project standards
- [`docs/patterns/service-function-pattern.md`](service-function-pattern.md) — function/service responsibility split
- [`docs/plans/2026-04-26-ado-restructure-ai-platform.md`](../plans/2026-04-26-ado-restructure-ai-platform.md) — AI platform architecture (B1/B2/B3)
- [`scripts/infra/setup-azure-budget-alerts.ps1`](../../scripts/infra/setup-azure-budget-alerts.ps1) — Azure budget alert script
