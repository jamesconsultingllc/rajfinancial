> **⛔ SUPERSEDED 2026-12-18 by [ADR 0004](../adr/0004-stay-on-react-archive-avalonia.md).** The React SPA stays the only client; the Avalonia client was removed from `develop` and archived under the `archive/avalonia-2026-12` tag. Kept for the decision record only. Do not implement against this file.

> **ARCHIVED — DO NOT EXECUTE.** This v0 draft was rejected in joint review (user + GPT-5.5, 2026-05-11). Failure modes: AGENTS.md non-compliance (BDD missing, observability deferred, magic strings, en-only locale regression, source-gen logging absent), unrealistic 10-12 week estimate, plugin/BYOK scope bundled with port, AGPL §13 risk under-claimed (network-interaction provision), plugin security overstated (`AssemblyLoadContext` is dependency isolation, not a sandbox), unverified package claims (`Projektanker.Icons.Avalonia.Lucide` does not exist; `Sentry.Avalonia` does not exist), unsafe code in snippets, no rollback plan, no CI/CD plan, no data migration story, no a11y matrix.
>
> Superseded by:
> - `2026-05-11-avalonia-replacement-plan-a.md` — Avalonia port, no plugins, no BYOK, AGENTS.md-compliant.
> - `2026-05-11-byok-client-agent-parked.md` — BYOK design, parked until plan A is approved.
> - Future plan B (plugin platform) — not written; deferred until the business case for client-side plugins is established.
>
> Retained for context and to anchor review findings against the original draft.

---

# Raj Financial: 100% Native Avalonia Desktop Implementation Plan

**Status:** ARCHIVED 2026-05-11 — superseded by `2026-05-11-avalonia-replacement-plan-a.md` (current Plan A) and `2026-05-11-byok-client-agent-parked.md` (parked BYOK design). See banner above for rejection rationale. Original v0 status was "Draft — pending stakeholder review".
**Date:** 2026-05-11
**Owner:** _TBD_
**Supersedes:** `2026-05-03-avalonia-desktop-migration-plan.md` (co-existence sketch), `2026-05-03-avalonia-full-replacement-plan.md` (six-target full replacement)
**Related:**
- `src/Shared/RajFinancial.Shared.csproj` (MemoryPack DTO contracts — reused directly)
- `src/Api/` (Azure Functions — developed on a separate track; contracts shared via `Shared`)
- `src/Client/` (React + Vite SPA — to be retired)
- `docs/features/01-platform-infrastructure.md` (canonical stack ref)

---

## 1. Vision

Build a **cross-platform desktop application** using Avalonia 11 / .NET 10 (self-contained, single-file) with an **extensible plugin architecture** so paid features ship as proprietary plugins on top of an open-source core. The native client replaces the React SPA entirely and becomes the sole client surface.

Key pillars:

- **Composable plugin architecture** — open-source core; commercial features ship as signed plugins downloaded per subscription entitlement (`McMaster.NETCore.Plugins` + isolated `AssemblyLoadContext`).
- **Privacy-preserving local AI** — PII scrubbing and document analysis happen on-device before anything leaves the machine; BYOK keys stay on the device.
- **Direct contract reuse** — `ProjectReference` to `RajFinancial.Shared.csproj` eliminates the TS codegen pipeline and all contract drift.
- **AGPL-3.0 open-source client** — the core ships open-source; proprietary plugins remain commercial; the backend stays proprietary.

**Deferred:** Native AOT. AOT is incompatible with `AssemblyLoadContext`-based plugin loading, which is core to the business model. Re-evaluate in v2 when WASM-on-.NET plugin tooling matures (estimated .NET 12+ timeframe). The cost of going JIT/self-contained is ~450ms cold start and ~67MB binary size — acceptable for a desktop app users open daily.

### Goals (visual)

**Preserve the look and feel of the React client.** The gold palette, shadcn-flavored component shapes, typography, density, dark/light theming, and overall visual identity carry over to Avalonia. This is achieved via:

1. Direct port of Tailwind / shadcn design tokens to an Avalonia `ResourceDictionary`.
2. Re-templated control styles (custom `ControlTemplate`s) for the ~10 core primitives to match shadcn's flat, minimal aesthetic.
3. Same icon set (Lucide) via `Projektanker.Icons.Avalonia` or direct SVG path import.
4. Same fonts loaded via Avalonia font loading.

Pixel-perfect match to every shadcn nuance isn't realistic, but the user-facing impression — colors, shapes, spacing, type, motion — is preserved.

### Non-goals

- Browser / WASM target. Desktop only for v1.
- Mobile (iOS / Android). Avalonia supports it; out of scope for v1.
- Offline mode / local-first sync.
- Any API change. The backend is developed independently; we consume shared contracts.

---

## 2. Why Avalonia

- **One codebase, three desktop targets** (Windows, macOS, Linux) from a single project.
- **Direct MemoryPack reuse.** `Client.Core` references `RajFinancial.Shared.csproj` — kills the `gen:dtos` pipeline and an entire class of contract drift.
- **Mature MVVM** with `CommunityToolkit.Mvvm` source-generated `[ObservableProperty]` / `[RelayCommand]`.
- **FluentAvalonia / Semi.Avalonia** delivers WinUI-grade controls cross-platform.
- **Plugin host friendly.** `AssemblyLoadContext` with isolation is a first-class .NET 10 primitive; `McMaster.NETCore.Plugins` provides a battle-tested wrapper. This is the linchpin for the commercial plugin model.
- **Local process execution** for privacy tools (uv, Ollama) — impossible in a browser sandbox.

Considered & rejected:

| Alternative | Why not |
|---|---|
| WPF | Windows-only |
| MAUI | Immature desktop story on macOS/Linux |
| Electron | Keeps SPA but adds 200 MB, forfeits MemoryPack-direct win, no AOT |
| Uno Platform | Viable; Avalonia chosen for tighter MVVM + simpler XAML dialect |
| Blazor Desktop | Web-first rendering; loses native UX and AOT |

---

## 3. AGPL-3.0 Compliance, Privacy & Plugin Licensing

### Licensing matrix

| Component | License | Rationale |
|---|---|---|
| `RajFinancial.Client.App` | **AGPL-3.0** | Open-source desktop client |
| `RajFinancial.Client.Core` | **AGPL-3.0** | Headless business logic — open-source |
| `RajFinancial.Client.Plugins.Sdk` | **MIT** | Plugin contract — permissive so plugins of any license can implement it; the structural piece that makes the AGPL/commercial boundary defensible |
| Proprietary plugins (RajFinancial.Plugins.\*.dll) | **Commercial / closed** | Distributed only to paid subscribers via signed packages |
| Third-party / community plugins | Author's choice | Open or closed; the SDK doesn't constrain this |
| `src/Shared/` | MIT (or dual) | DTO contracts shared by client + server |
| `src/Api/` | Proprietary | Azure Functions backend — unchanged |

### AGPL linking exception (on `Client.Core` and `Client.App`)

To make the plugin boundary legally explicit, add to `LICENSE` on `Client.Core` and `Client.App`:

> *As a special exception, the copyright holders give permission to link this program with independent modules that communicate solely through the interfaces defined in `RajFinancial.Client.Plugins.Sdk`, and to copy and distribute the resulting executable under terms of your choice, provided that you also meet the terms and conditions of the license of those independent modules.*

Same pattern as GNU Classpath's exception. Removes ambiguity about runtime-linked plugins being derivative works.

### Two isolation patterns in use

The client uses **two distinct isolation mechanisms** depending on the trust boundary:

1. **Subprocess isolation** (process boundary) — for AGPL-3.0 third-party tools like `pdf-anonymize`. Invoked via `uv` / `Process.Start`. Strongest isolation; trivially defensible licensing boundary.
2. **AssemblyLoadContext isolation** (process-internal) — for first-party proprietary plugins. Same process, isolated load contexts, communication strictly through `Plugins.Sdk` interfaces. Lighter overhead; legally clean because of the MIT SDK + linking exception.

Both isolation patterns ensure no AGPL contamination of the proprietary backend or commercial plugins.

---

## 3b. Composability & Plugin Architecture

The client is **composable**: the open-source core ships a baseline experience; paid tiers unlock additional capabilities via proprietary plugins. Subscription enforcement happens server-side; client just loads what the user is entitled to.

### Two-axis composability

| Capability lives where | Gating mechanism | Examples |
|---|---|---|
| **Server-side tool** | Server checks entitlement on each REST/AI-tool call; `GET /api/ai/tools` returns only entitled tools | Statement parsing, AI assistants for verticals, advanced reports computed server-side, the AI Platform itself |
| **Client-side plugin** | Client downloads signed plugin DLLs per entitlement, loads via `AssemblyLoadContext` | PDF OCR engine, local AI summarization, offline analytics, document generation, premium chart packs, vertical-specific UI flows |

Most premium features live server-side (no plugin needed — instant updates, no client release). The plugin model only handles capabilities that *must* run on-device.

### Plugin host stack

```
Client.Plugins.Sdk          (MIT — interfaces only, the plugin contract)
   IRajPlugin
   IToolContribution
   IUiContribution
   IPluginManifest
   PluginCapability flags
   ...
Client.Core (AGPL)
   PluginHost                (uses McMaster.NETCore.Plugins)
      ├─ EntitlementChecker  (calls /api/subscription/entitlements at startup)
      ├─ SignatureVerifier   (validates signed plugin packages before load)
      ├─ PluginLoader        (one isolated AssemblyLoadContext per plugin)
      └─ PluginRegistry      (tracks loaded plugins, exposes contributions to host DI)
%LocalAppData%/RajFinancial/Plugins/           (Windows)
~/Library/Application Support/RajFinancial/Plugins/   (macOS)
~/.local/share/RajFinancial/Plugins/                  (Linux)
   ├─ RajFinancial.Plugins.StatementParser/
   │     ├─ manifest.json
   │     ├─ signature.sig
   │     └─ RajFinancial.Plugins.StatementParser.dll
   ├─ RajFinancial.Plugins.AdvancedReports/
   └─ ...
```

### Plugin SDK contract (sketch — finalized in phase 1)

```csharp
namespace RajFinancial.Client.Plugins.Sdk;

/// <summary>Entry point implemented by every plugin assembly.</summary>
public interface IRajPlugin
{
    PluginManifest Manifest { get; }

    /// <summary>Plugin contributes its services to the host DI container.</summary>
    void Register(IServiceCollection services, IPluginHostContext context);
}

public sealed record PluginManifest(
    string Id,                             // e.g. "com.rajfinancial.statement-parser"
    string Name,
    Version Version,
    Version MinHostVersion,                // plugin won't load on older hosts
    string[] EntitlementIds,               // server-side subscription flag names
    PluginCapability Capabilities,         // flags: Tools, UiViews, BackgroundServices, ...
    string PublisherKeyThumbprint);        // for signature verification

[Flags]
public enum PluginCapability
{
    None              = 0,
    ContributesTools  = 1 << 0,   // adds AI tool implementations
    ContributesViews  = 1 << 1,   // adds Avalonia views/navigation entries
    ContributesServices = 1 << 2, // adds long-running services
    ContributesReports  = 1 << 3, // adds report generators
}

/// <summary>Tools a plugin can contribute to the BYOK agent's tool registry.</summary>
public interface IToolContribution
{
    string ToolName { get; }
    JsonElement Schema { get; }
    Task<JsonElement> InvokeAsync(JsonElement args, IToolInvocationContext ctx, CancellationToken ct);
}

/// <summary>Views a plugin can contribute to the shell's navigation.</summary>
public interface IUiContribution
{
    string NavigationId { get; }
    string DisplayName { get; }
    Type ViewModelType { get; }            // host instantiates via DI
}

/// <summary>Services the host exposes to plugins. Intentionally narrow.</summary>
public interface IPluginHostContext
{
    IAuthTokenProvider AuthTokens { get; } // so plugins can call the REST API
    ILogger Logger { get; }
    IConfiguration Configuration { get; }
    string PluginDataDirectory { get; }    // plugin-private storage
}
```

The SDK ships exactly this surface — nothing from `Client.Core`. Plugins compile against the SDK NuGet alone, never against AGPL code.

### Distribution & entitlement flow

1. User signs in → client calls `GET /api/subscription/entitlements` → returns `["statement-parser-v1", "advanced-reports-v1", ...]`.
2. For each entitlement, client checks the plugins directory; if missing, downloads the signed package from your CDN.
3. **Signature verification** before load: each plugin package is signed with your publisher key; client verifies against the thumbprint pinned in `Client.Core`. Reject and quarantine on failure.
4. Plugin DLLs load via `McMaster.NETCore.Plugins.PluginLoader.CreateFromAssemblyFile(...)` with shared types declared (`IRajPlugin`, SDK types, key host DI abstractions).
5. Plugin's `Register(IServiceCollection, IPluginHostContext)` runs — plugin contributes its tools, views, services.
6. Host's DI container builds with the combined registrations; views appear in `NavigationView`; tools appear in BYOK agent's tool list.
7. If subscription lapses, server returns reduced entitlements next sign-in; client unloads plugins (collectible `AssemblyLoadContext`) or marks them inactive until next launch.

### Free vs Pro experience

**Free (open source, AGPL):**
- Asset/contact tracking, manual entry
- Dashboard (net worth, accounts, activity)
- Settings, theme, basic localization
- BYOK chat (chat-only; tools available only for the user's entitled set)
- Managed-AI access subject to server-side rate limit + free tier feature flag

**Pro (free client + entitled plugins):**
- Statement parsing (plugin: local PDF parser + OCR)
- Advanced analytics, premium charts (plugin)
- Document generation, exports (plugin)
- Vertical-specific premium workflows (Estate Planning AI, Trust Advisory) — plugin or server-side, by feature
- Higher server-side AI quotas

This means **the same binary** serves both tiers. Differentiation is plugins + server-side entitlements. No two-SKU complexity.

### Why this matters for the AOT decision (recap)

`AssemblyLoadContext` requires a JIT. Native AOT can't load arbitrary DLLs at runtime. Since the plugin model is core to the business, AOT is deferred to v2 in favor of self-contained .NET 10 publishing. See §2 and §13 for trade-off detail.

---

## 3a. Relationship to the AI Platform Roadmap

This Avalonia client is the **consumer** of the AI Platform being built under Epic #393 per the umbrella plan (`docs/plans/2026-04-26-ado-restructure-ai-platform.md` Rev 5). The platform ships server-side; the client renders its UX and inherits its safety guarantees for free.

### Hard sequencing dependencies

Avalonia work must respect this ordering from §F of the umbrella plan:

```
Foundation PR (#396 — IChatClient factory, no tools attached)
    ↓
B1 — AI Tool Calling Host
    ↓
B2 — AI Safety Invariants  ← merge gate = B2 PR-E (current active work, AB#660)
    ↓
D1 — AI in Assets (first vertical to consume B1+B2)
    ↓
D2 — AI in Accounts & Transactions
    ↓
B3 — MCP Server (Streamable HTTP, last)
```

- **Avalonia phase 0 (spike) can run anytime** — it's pure client architecture and doesn't touch the AI surface.
- **Avalonia phases 1-2 (foundation + Assets POC)** can run in parallel with D1 (AI in Assets) **after B1+B2 ship as one release unit**. The Assets POC is the natural place to integrate the first AI tool surface (`create_asset_from_vin`, `identify_asset_from_photo`, etc. per umbrella plan §D.1) because both efforts target the same screen.
- **Avalonia phases 3-6 (Settings, Contacts, Dashboard, Admin)** can proceed independently; they don't gate on further AI platform work beyond B1+B2.
- **MCP client integration (consuming `/mcp`)** is out of scope for Avalonia v1 — the desktop client speaks the existing REST/MemoryPack API. B3 MCP Server is for external clients (Claude.ai, Codex web).

### Client surface that maps to the AI Platform

| AI Platform capability (server-side) | Avalonia client surface | Phase |
|---|---|---|
| `IChatClient` pipeline (Foundation #396) | Not directly visible — consumed via tool-bearing endpoints | — |
| Tool registry + telemetry (B1) | Telemetry view in Admin? (TBD — not in original SPA) | Phase 6 (Admin) |
| Citation enforcement (B2 AC1) | **Citation rendering UI** — typed `citations[]` block expanded inline next to each numeric in AI responses; click-to-jump to source tool result | New work, phases 5-7 (wherever AI chat lands) |
| Entity-scope enforcement (B2 AC3) | Transparent to user — 403 surfaces as friendly "ask your admin for household access" InfoBar | Phase 1 (global error handler) |
| Preview / confirm protocol (B2 AC4) | **Preview dialog UX** — `ContentDialog` showing the proposed write with diff/highlights; Confirm button issues the `confirm_*` tool call | New work, lands with first write-tool consuming vertical (D1 Assets) |
| Confirm token TTL / idempotency (B2 AC5) | Idle-timeout warning on preview dialog ("This preview expires in 1:23"); retry handling silent | Same as above |
| Bypass-attempt logging (B2 AC8) | Not user-facing — admin telemetry only | — |
| `find_assets_without_beneficiaries` (D1 Assets) | Inline AI suggestion above Assets grid: "3 assets have no beneficiary — review?" | Phase 2 (Assets POC) |
| `create_asset_from_vin`, `identify_asset_from_photo` (D1 Assets) | "Add asset via AI" entry point on AssetFormSheet; conversational capture flow | Phase 2 (Assets POC) |
| `parse_statement`, `categorize_transaction` (D2 Accounts) | Statement upload flow in Accounts; bulk-categorize review UI | Out of scope for Avalonia v1 (Accounts page not in current SPA scope per §4) |
| **BYOK client agent — full CRUD via tools** (new — see BYOK section below) | Conversational panel that dispatches AI tool calls to existing REST endpoints with user's Entra token; user's BYOK key never leaves device | **Phase 9 (post-GA, fast-follower)** |

### Re-templated controls the AI surface needs (added to §6a Layer 2 list)

When AI features land, the design system needs these additional re-templated primitives — fold into phase 1's primitive list if AI integration starts in phase 2:

11. **`ChatBubble`** — assistant vs. user vs. tool-call rendering, citation expansion
12. **`PreviewConfirmDialog`** — write-tool preview with diff highlight + countdown timer
13. **`CitationChip`** — inline-rendered citation badge with hover-to-expand source
14. **`AISuggestionBanner`** — dismissible InfoBar variant for `find_*_gaps` style tools

### BYOK (Bring Your Own Key) — first-class agent on the client

BYOK is a **first-class AI surface** with the same capability as a user: it can create, update, and (with user confirmation) delete any domain object the user can. Two distinct AI surfaces coexist:

| Surface | Where chat runs | Where tools run | Keys | Safety enforcement |
|---|---|---|---|---|
| **Server-side AI Platform** (managed chat, MCP) | Server (`IChatClient` pipeline) | Server (in-process tool registry) | Platform-managed | Server-enforced via B1+B2 middleware |
| **Client-side BYOK agent** | **Client** (user's chosen LLM, key on device) | **Server** (tool calls dispatch as REST API requests) | User-supplied, stored on device | Client-side citation + preview/confirm; server-side authz/scope/validation |

#### How BYOK dispatch works

1. User chats with the BYOK agent inside the Avalonia client.
2. Client sends conversation to the user's chosen provider (Anthropic / OpenAI) using the user's stored API key. **Key never leaves the device.**
3. Provider responds with either a text answer or a tool-call request.
4. **For tool calls:** the client translates the tool call into the existing REST API endpoint (e.g., `create_asset_from_vin` → `POST /api/assets`), attaches the user's Entra token, fires the HTTP request.
5. Server processes via existing endpoints — Entra auth, entity-scope check, FluentValidation, business rules, all unchanged.
6. Response goes back to the BYOK agent, conversation continues.

The trust boundary: **the server is still the gatekeeper.** A malicious or hallucinating BYOK call can only do what the user is already authorized to do. No new authz surface.

#### Tool registry — single source of truth

The same tool schema the server's `IAiToolRegistry` declares (per umbrella plan B1) is consumed by the BYOK client. To avoid drift:

- Server exposes `GET /api/ai/tools` returning the registry shape (tool names, JSON Schemas, scope requirements, write/read kind). This endpoint inherits Entra auth — only authenticated users see their available tools.
- Client fetches at sign-in, caches with TTL, refreshes on chat session start.
- Client passes those tool schemas to the BYOK provider as the `tools` argument on each chat call.
- A single tool registry; two consumers (server pipeline + client BYOK dispatcher).

#### Client-side safety — thinner than B2 because the server still gatekeepers

| B2 invariant | How BYOK client honors it |
|---|---|
| **Citation enforcement (B2 AC1)** | Client-side `IAiCitationValidator` validates the LLM response JSON before rendering. Same JSON-Schema-bound structured-output approach as server B2. If validation fails, client re-prompts (max 1 retry, mirroring `CitationValidatingChatClient`). |
| **Preview/confirm protocol (B2 AC4)** | When LLM emits a `WritePreview`-kind tool call, client renders `PreviewConfirmDialog` with the proposed change. **No HTTP request fires until the user clicks Confirm.** Confirm-token concept is unnecessary in the client model because the client controls the sequence — the dialog *is* the gate. |
| **Confirm idempotency (B2 AC5)** | Inherent: client only fires HTTP once on Confirm click; the button disables after. Network retry handled by the HTTP layer's Polly policy on the read side (the API itself is what the server already exposes). |
| **Entity-scope (B2 AC3)** | Enforced server-side on each REST call. Client may pre-validate scope (from JWT claims) for better UX but the server is authoritative. |
| **Bypass-attempt logging (B2 AC8)** | Client emits client-side telemetry (Serilog → remote sink) for BYOK tool dispatches; server emits its own on the REST endpoint. Two records per call; correlate via request id. |

This avoids a parallel safety middleware stack. The citation validator is a pure function over `AiAnsweredQuestion` JSON; can be duplicated in `Client.Core/AI/Safety/` (~200 LOC) or extracted to `Shared.Ai.Safety` if reuse is worth the refactor.

**Decision on shared safety code:** start with **duplication** in `Client.Core/AI/Safety/AiCitationValidator.cs` (small, stable surface). If a third consumer appears (e.g., a third-party MCP client wanting the same validator), extract to `Shared.Ai.Safety` then. Don't pre-extract — the rules in §B2 are still settling and shared code in `Shared` creates rebuild churn across the API and client.

#### Provider capability matrix — client-side analog

The server's B2 capability matrix exists to prevent the platform routing to a provider that can't enforce structured output. The BYOK client needs the same concept:

- Anthropic Claude 3.5+ — supports tool use + structured output ✅
- OpenAI / Azure OpenAI — supports tools + JSON mode ✅
- Gemini — supports schema mode ✅
- Ollama (local) — for the BYOK agent, tool-call mode is unsupported on most local models; **prevent tool-bearing chats from routing to Ollama in the client UI**, fall back to no-tool conversational mode only.
- DeepSeek — explicit warn in Settings: "Tool calling not supported; this provider will be used for chat only."

Client capability matrix lives in `Client.Core/AI/Capabilities.cs` as a small enum-keyed dictionary. User-visible in the AI Keys tab as a per-provider feature badge.

#### Privacy considerations

- **What goes to the user's BYOK provider:** conversation history, tool-call results returned by the server (which the model needs as context). This includes the user's own financial data, since the model can't reason about it otherwise. The user accepts this when they enable BYOK — make it **explicit** in the AI Keys tab: "Your conversations and account data shown to the AI will be sent to [Provider]. Read their data-retention policy."
- **What stays local:** the BYOK API key itself, the local Ollama instance, the AGPL anonymization pipeline outputs (when used as a preprocessing step before sending to BYOK).
- **What stays server-side:** the user's data at rest; the tool implementations themselves; safety middleware for managed-AI users.

#### Implications for this plan

- **AI Keys tab in Settings (phase 3)** ports `AIKeysTab.tsx` and expands it:
  - Provider picker (Anthropic / OpenAI / Gemini / Ollama / DeepSeek)
  - API key entry, stored via `ILocalSecretStore` (DPAPI / Keychain / libsecret)
  - Capability badges per provider (tools ✅ / chat-only ⚠ / unsupported ✗)
  - Privacy disclosure (what is sent to the provider)
  - "Test connection" button
- **`Client.Core/AI/` grows to:**
  - `IBYOKAgentService` — the chat loop driver
  - `IBYOKProviderAdapter` with concrete `AnthropicAdapter`, `OpenAIAdapter`, `GeminiAdapter`, `OllamaAdapter` (latter for chat-only)
  - `IToolRegistryClient` — fetches `/api/ai/tools` schemas
  - `IToolDispatcher` — translates LLM tool calls into REST API calls with Entra token
  - `IAiCitationValidator` — client-side citation enforcement (mirror of server)
  - `IPreviewConfirmCoordinator` — surfaces `WritePreview` tool calls to UI before dispatch
- **`Client.App/Views/Ai/` adds:**
  - `BYOKChatPanel.axaml` — the conversational surface (Phase 5+ after vertical slices are stable)
  - `PreviewConfirmDialog.axaml` — the write/delete gate (Phase 2 if Assets POC integrates BYOK; otherwise Phase 5+)
  - `CitationChip` control — inline rendering of citations in AI response text
- **Sequencing impact:**
  - BYOK first-class agent requires **B1 (tool registry) + B2 (safety contract) shipped first** — same gate as managed-AI client work.
  - It also requires `GET /api/ai/tools` to exist server-side. **Not currently in B1 ACs** — needs to be filed as a B1 sub-task: "Expose tool registry over HTTP for client consumption."
  - Recommended new phase ordering:
    - **Phase 9 (new) — BYOK agent (~2-3 weeks):** lands after all vertical slices (Phases 2-6) are stable. The vertical slices establish the REST API surface BYOK will call; doing it after means BYOK ships against a stable, tested API.
    - Or, alternatively, fold BYOK into **Phase 2 (Assets POC)** as a stretch goal — the AI capture flow (`create_asset_from_vin`, `identify_asset_from_photo`) is a natural BYOK demo. Risk: bloats POC scope.
    - **Recommendation: Phase 9 (post-GA).** Don't gate v1 GA on BYOK. Ship the native client first, BYOK is a fast-follower.

#### Implications for the umbrella plan

Rev 5 of the umbrella plan still implies BYOK is just a key-management feature. With BYOK now a first-class agent, several umbrella ACs need additions:

- **B1 — Tool Calling Host:** add AC: *"Expose the tool registry as `GET /api/ai/tools` for client consumption. Endpoint requires Entra auth and returns the same `AiToolDescriptor` shape the server pipeline uses."*
- **B2 — Safety Invariants:** add a note: *"Client-side BYOK agents are expected to honor the same citation enforcement and preview/confirm contracts. Server is authoritative for authz/scope; client is responsible for output quality + UX gating."* No new server-side AC.
- **§A epic description:** keep "BYOK key management" but reframe: BYOK is a *client* feature; the platform exposes its tool registry to BYOK clients. No BYOK keys ever touch the server.
- **New Feature filed under #393:** *"BYOK Client Agent"* — Pri 3, parent #393. ACs cover provider adapters, capability matrix, tool dispatch, citation validation, preview/confirm UI, privacy disclosure. Sequenced after D1/D2 verticals so it consumes a stable API surface.

File these umbrella-plan updates as a separate cleanup task **after B2 PR-E lands** (don't disturb the active PR train).

### Local AI services (§8C) — narrower role

With BYOK now a first-class agent, `IOllamaService` in §8C is narrower:

- **Privacy-pipeline summarization** (PDF anonymization → optional local summary → upload) — Ollama only, no BYOK. The point is to keep pre-anonymized content off-device.
- **General chat fallback** when user picks Ollama as their BYOK provider — chat-only (no tool calling) due to local model limitations.

`IBYOKAgentService` and `IOllamaService` are sibling concerns under `Client.Core/AI/`. Both consume `ILocalSecretStore` for provider configuration (Ollama URL / API keys).

---

## 4. Current-State Recap

| Area | Today |
|---|---|
| Stack | React 18 + TS + Vite + shadcn/ui (Radix) + Tailwind |
| State | TanStack Query v5 (5 min stale / 10 min gc) |
| Forms | react-hook-form + Zod |
| Auth | MSAL React → Entra External ID (`rajfinancial{dev,prod}.ciamlogin.com`) |
| Routing | react-router v6 (9 routes) |
| Charts | Recharts |
| i18n | react-i18next (en only today) |
| Wire format | MemoryPack binary (with JSON fallback in dev) |
| Scale | ~22.7K LOC TS/TSX, 9 pages, 87 components, 52 UI primitives |
| Mock state | `asset-service.ts` mock-backed; real API for assets on separate track |

Authenticated pages (all in scope):

1. **Dashboard** — net worth, accounts, activity, charts
2. **Admin Dashboard** — limited admin surface
3. **Assets** — 12 asset types, type-specific metadata, beneficiary assignment, CRUD (largest screen, 465 LOC) — **POC target**
4. **Contacts** — entities, role assignments, CRUD (615 LOC)
5. **Settings** — 8 tabs (Profile, Appearance, Sharing, Subscription, Export, Delete Account, AI Keys, Notifications)

---

## 5. Target Architecture

### Project Topology

```
src/
├── Client.App/                          # Avalonia UI entry point — AGPL-3.0
│   ├── App.axaml + App.axaml.cs         # DI bootstrap, theme, shell, plugin host wiring
│   ├── Views/                           # *.axaml + code-behind
│   ├── Controls/                        # Custom controls (SensitiveTextBox, etc.)
│   ├── Assets/                          # Icons, fonts, brand
│   ├── Styles/                          # Tokens.axaml + ShadcnLike.axaml + ThemeDictionaries
│   └── RajFinancial.Client.App.csproj
├── Client.Core/                         # Headless, fully testable — AGPL-3.0, zero Avalonia deps
│   ├── ViewModels/
│   ├── Services/                        # IAssetService, IContactService, ...
│   ├── Auth/                            # IAuthTokenProvider + EntraAuthService
│   ├── Http/                            # MemoryPackApiClient
│   ├── Caching/                         # IDataCache<,> over IMemoryCache
│   ├── Skills/                          # CrossPlatformSkillRunner (uv subprocess)
│   ├── AI/                              # IOllamaService, IBYOKAgentService, citation validator
│   ├── Plugins/                         # PluginHost, EntitlementChecker, SignatureVerifier
│   ├── Validation/                      # FluentValidation rules
│   ├── Localization/
│   └── RajFinancial.Client.Core.csproj
├── Client.Plugins.Sdk/                  # MIT — plugin contracts only, NO implementation
│   ├── IRajPlugin.cs
│   ├── PluginManifest.cs
│   ├── PluginCapability.cs
│   ├── IToolContribution.cs
│   ├── IUiContribution.cs
│   ├── IPluginHostContext.cs
│   └── RajFinancial.Client.Plugins.Sdk.csproj   # Published as standalone NuGet
├── Shared/                              # EXISTING — MemoryPack DTOs, referenced as-is
└── Api/                                 # EXISTING — developed on separate track

plugins/                                 # Out-of-tree — proprietary, separate repo(s)
├── RajFinancial.Plugins.StatementParser/
├── RajFinancial.Plugins.AdvancedReports/
├── RajFinancial.Plugins.DocumentGen/
└── ...
```

**Layering rule:** `Client.Core` has zero Avalonia dependency — headless xUnit testable and portable. ViewModels live there. `Client.App` owns XAML/Views and depends on `Client.Core`.

**Architecture-test rule:** forbid Avalonia refs from `Client.Core` (NetArchTest, joins the existing `Architecture.Tests` suite).

---

## 6. Web → Avalonia Translation Table

| Web concept | Avalonia replacement | Notes |
|---|---|---|
| React + Vite + shadcn/ui | Avalonia 11.x + .NET 10 + **Semi.Avalonia** (or FluentAvalonia re-templated) | Semi.Avalonia's flat aesthetic is closer to shadcn out of the box; phase 0 spike to confirm |
| Tailwind tokens (colors, spacing, radii, typography) | `Styles/Tokens.axaml` generated from `docs/design/tokens.json` | One-time codegen script; re-runnable if Tailwind config changes |
| shadcn component shapes (Button, Input, Card, Dialog, etc.) | Re-templated `ControlTemplate`s in `Styles/ShadcnLike.axaml` | ~10 primitives, ~50 lines XAML each |
| Lucide icons | `Projektanker.Icons.Avalonia.Lucide` or direct SVG path import | Same icon set, same names |
| Inter / brand fonts | Loaded via `Avalonia.FontManager` in `App.axaml` | Same font files |
| Tailwind animations (`transition-*`, `animate-*`) | Avalonia `Transitions` + `Animation` | Direct mapping for ease/duration/delay |
| TanStack Query | `IDataCache<TKey,TValue>` over `IMemoryCache` (5 min stale / 10 min expire) + per-VM `IsLoading`/`Error`/`Items` | Desktop refetch is simpler than web |
| react-hook-form + Zod | **FluentValidation** + `CommunityToolkit.Mvvm.ObservableValidator` | Reuse server rules from `src/Api/Validators/` where shared |
| Recharts | **LiveChartsCore.SkiaSharpView.Avalonia** | MIT, active. ScottPlot is alternative |
| react-router-dom | FluentAvalonia `NavigationView` (shell) + `ViewLocator : IDataTemplate` resolves VM→View via DI | |
| MSAL React | **MSAL.NET** `PublicClientApplication`; WAM broker on Win10+, system browser elsewhere | Token cache via `Microsoft.Identity.Client.Extensions.Msal` (DPAPI/Keychain/libsecret) |
| Sonner toasts | FluentAvalonia `WindowNotificationManager` + `InfoBar` | |
| Sheet / Drawer | `SplitView` pane or `ContentDialog` | |
| react-i18next | resx + `Tr.Get("key")` markup ext | en-only at first |
| Theme toggle | `Application.Current.RequestedThemeVariant` | Persist to LocalApplicationData JSON |
| `sensitive-input.tsx` | Custom `SensitiveTextBox` with `RevealMode`, clipboard guard, `AutomationProperties` | |
| `ApiErrorBoundary` | Global `IExceptionHandler` + dialog shell via DI | 401/403/network → modal; other → inline `InfoBar` |
| Generated TS DTOs (`gen:dtos`) | Direct `ProjectReference` to `RajFinancial.Shared.csproj` | **Big win** — removes build pipeline |

---

## 6a. Design System Port (preserve React look & feel)

The visual identity of the React client carries over to Avalonia via a three-layer strategy:

### Layer 1 — Design tokens (`docs/design/tokens.json` + `Styles/Tokens.axaml`)

Extract every Tailwind / shadcn token from `src/Client/tailwind.config.js` and `src/Client/src/index.css` into a canonical JSON spec:

```json
{
  "colors": {
    "brand": { "gold": "#ebbb10", "gold-soft": "#f5d055", "gold-muted": "#8a6d0a" },
    "sidebar": { "bg": "#0f0f10", "fg": "#e7e7ea", "border": "#27272a", "accent": "#ebbb10" },
    "background": { "light": "#ffffff", "dark": "#09090b" },
    "foreground": { "light": "#09090b", "dark": "#fafafa" },
    "muted": { "light": "#f4f4f5", "dark": "#27272a" },
    "border": { "light": "#e4e4e7", "dark": "#27272a" },
    "destructive": { "light": "#ef4444", "dark": "#7f1d1d" }
  },
  "radius": { "sm": 4, "md": 6, "lg": 8, "xl": 12 },
  "spacing": { "1": 4, "2": 8, "3": 12, "4": 16, "6": 24, "8": 32 },
  "typography": {
    "fontFamily": "Inter",
    "sizes": { "xs": 12, "sm": 14, "base": 16, "lg": 18, "xl": 20, "2xl": 24 },
    "weights": { "normal": 400, "medium": 500, "semibold": 600, "bold": 700 }
  }
}
```

A one-time codegen script (`scripts/design/generate-tokens.ts` or `.csx`) reads this JSON and emits `Styles/Tokens.axaml`:

```xml
<ResourceDictionary xmlns="https://github.com/avaloniaui">
  <ResourceDictionary.ThemeDictionaries>
    <ResourceDictionary x:Key="Light">
      <SolidColorBrush x:Key="BrandGold" Color="#ebbb10"/>
      <SolidColorBrush x:Key="Background" Color="#ffffff"/>
      <SolidColorBrush x:Key="Foreground" Color="#09090b"/>
      <SolidColorBrush x:Key="Muted" Color="#f4f4f5"/>
      <SolidColorBrush x:Key="Border" Color="#e4e4e7"/>
      <!-- ... -->
    </ResourceDictionary>
    <ResourceDictionary x:Key="Dark">
      <SolidColorBrush x:Key="BrandGold" Color="#ebbb10"/>
      <SolidColorBrush x:Key="Background" Color="#09090b"/>
      <!-- ... -->
    </ResourceDictionary>
  </ResourceDictionary.ThemeDictionaries>

  <CornerRadius x:Key="RadiusSm">4</CornerRadius>
  <CornerRadius x:Key="RadiusMd">6</CornerRadius>
  <CornerRadius x:Key="RadiusLg">8</CornerRadius>

  <x:Double x:Key="Spacing1">4</x:Double>
  <x:Double x:Key="Spacing2">8</x:Double>
  <!-- ... -->

  <FontFamily x:Key="BrandFont">avares://RajFinancial.Client.App/Assets/Fonts#Inter</FontFamily>
</ResourceDictionary>
```

### Layer 2 — Re-templated control styles (`Styles/ShadcnLike.axaml`)

shadcn primitives don't match WinUI / FluentAvalonia defaults out of the box (shadcn is flatter, has tighter radii, different focus rings). For each core primitive, define a `Style` with a custom `ControlTemplate` that matches the shadcn shape.

Primitives to re-template (order of priority):

1. `Button` — primary/secondary/ghost/destructive variants, matching shadcn padding + radius
2. `TextBox` (Input) — flat border, focus ring with `BrandGold`
3. `ComboBox` (Select) — dropdown panel matching shadcn shape
4. `CheckBox`, `RadioButton`, `ToggleSwitch`
5. `ContentDialog` — match shadcn `<Dialog>` chrome
6. `Flyout` (Popover) — match shadcn `<Popover>` and `<DropdownMenu>`
7. `Card` (Border with shadow + radius) — usage style
8. `DataGrid` — column header, row hover, selection states
9. `TabControl` — match shadcn `<Tabs>` underline style
10. `InfoBar` (Toast / Sonner) — match shadcn `<Toast>` shape

Each re-template is ~30-80 lines of XAML. Total cost: ~1.5 weeks for an engineer with XAML experience.

### Layer 3 — Library choice

Two viable starting points; **pick in phase 0 via 1-day spike**:

| Option | Pros | Cons |
|---|---|---|
| **Semi.Avalonia** | Flat, Tailwind-flavored default styles; closer to shadcn out of the box; reduces re-templating effort | Smaller community than FluentAvalonia; control surface is narrower |
| **FluentAvalonia + heavy re-templating** | Most mature, richest control set, best documentation | Default WinUI aesthetic — needs more re-templating to look like shadcn |

**Recommendation:** Start with Semi.Avalonia. If it's missing a control we need, fall back to a re-templated FluentAvalonia control for that specific primitive. The two can coexist.

### Layer 4 — Icons & fonts

- **Icons:** Use `Projektanker.Icons.Avalonia` with the Lucide pack (`Projektanker.Icons.Avalonia.Lucide`). Icon names match the React client's Lucide imports 1:1 — minimal mental remapping.
- **Fonts:** Ship Inter (and any brand fonts) as embedded resources under `Assets/Fonts/`. Reference via `avares://` URI in `Tokens.axaml`.

### Acceptance for the design port

- Side-by-side screenshot comparison (React SPA vs Avalonia) of: Dashboard, Assets list, Asset form, Settings — same screen, same data, same dark/light theme. Visual diff should feel like "same product, native shell," not "different product."
- Color tokens, radii, spacing, typography: 1:1 numeric match to `tokens.json`.
- Dark/light toggle preserves every token.

---

## 7. Microsoft Entra External ID (CIAM)

Transitioning from SPA to native requires moving from `msal-browser` to MSAL.NET with a Public Client configuration.

### Entra Configuration

1. **Platform:** Add "Mobile and desktop applications" in the Entra Admin Center.
2. **Redirect URI:** Enable `http://localhost` (system browser flow).
3. **Broker:** Enable WAM (Web Account Manager) on Windows 10+ for SSO.
4. **Scopes:** `openid`, `profile`, `offline_access`, `api://rajfinancial-api-{env}/user_impersonation`.
5. **App Registration:** New public client / native registration — separate from the existing SPA registration. Script via `scripts/infra/entra-config-{dev,prod}.json`.

### Auth Implementation (`Client.Core/Auth/EntraAuthService.cs`)

```csharp
public class EntraAuthService : IAuthTokenProvider
{
    private readonly IPublicClientApplication _pca;
    private readonly string[] _scopes;

    public EntraAuthService(AuthOptions options)
    {
        _scopes = options.Scopes;
        _pca = PublicClientApplicationBuilder.Create(options.ClientId)
            .WithAuthority($"https://{options.TenantSubdomain}.ciamlogin.com/{options.TenantSubdomain}.onmicrosoft.com")
            .WithDefaultRedirectUri()
            .Build();

        // Persisted token cache (DPAPI / Keychain / libsecret)
        TokenCacheHelper.EnableSerialization(_pca.UserTokenCache);
    }

    public async Task<string?> GetTokenAsync(CancellationToken ct = default)
    {
        var accounts = await _pca.GetAccountsAsync();
        try
        {
            var result = await _pca.AcquireTokenSilent(_scopes, accounts.FirstOrDefault())
                .ExecuteAsync(ct);
            return result.AccessToken;
        }
        catch (MsalUiRequiredException)
        {
            var result = await _pca.AcquireTokenInteractive(_scopes)
                .ExecuteAsync(ct);
            return result.AccessToken;
        }
    }
}
```

---

## 8. Core Implementation Modules

### A. MemoryPack API Client (`Client.Core/Http/MemoryPackApiClient.cs`)

Parity with `src/Client/src/services/api-client.ts`:

- `IHttpClientFactory` named client; base URL from `appsettings.json` + per-env override.
- Request: `MemoryPackSerializer.Serialize(request)`, `Content-Type: application/x-memorypack`.
- Response: respect `Content-Type` — MemoryPack or JSON fallback.
- Errors: deserialize `{code, message}` from JSON body; throw `ApiException(code, message, status)`.
- Polly: 1 retry on 5xx / network, no retry on 4xx (matches React Query's `retry: 1`).
- Bearer token from `IAuthTokenProvider`.

### B. Local Skill Runner (`Client.Core/Skills/CrossPlatformSkillRunner.cs`)

Uses `uv` to manage the Python environment and execute AGPL-licensed anonymization scripts as external subprocesses:

```csharp
public class CrossPlatformSkillRunner : ISkillRunner
{
    public async Task<string> RunAnonymizerAsync(string inputPath, string outputPath, CancellationToken ct = default)
    {
        string baseDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".agentskills");
        string scriptPath = Path.Combine(baseDir, "pdf-anonymize-skill", "scripts", "anonymize.py");

        var startInfo = new ProcessStartInfo
        {
            FileName = "uv",
            Arguments = $"run python \"{scriptPath}\" --input \"{inputPath}\" --output \"{outputPath}\"",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = Process.Start(startInfo)
            ?? throw new SkillRunnerException("Failed to start uv process.");

        string output = await process.StandardOutput.ReadToEndAsync(ct);
        string error = await process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);

        if (process.ExitCode != 0)
            throw new SkillRunnerException($"Local script error (exit {process.ExitCode}): {error}");

        return output;
    }
}
```

### C. Local AI Service (`Client.Core/AI/OllamaService.cs`)

Optional local inference via OllamaSharp for document summarization and analysis — all processing stays on-device:

```csharp
public class OllamaService : IOllamaService
{
    private readonly OllamaApiClient _client;

    public OllamaService(OllamaOptions options)
    {
        _client = new OllamaApiClient(options.Endpoint); // default: http://localhost:11434
    }

    public async Task<string> SummarizeAsync(string text, CancellationToken ct = default)
    {
        var response = await _client.GetResponseAsync(
            $"Summarize this financial document concisely:\n\n{text}", ct);
        return response;
    }
}
```

### D. Data Cache (`Client.Core/Caching/IDataCache.cs`)

Thin wrapper over `IMemoryCache` with TTL parity to the React SPA's TanStack Query config:

- **Stale time:** 5 minutes
- **Expiry time:** 10 minutes
- Shared across ViewModels via DI (singleton)

### E. State Pattern (per ViewModel)

Each ViewModel owns its loading/error/data triad:

```csharp
public partial class AssetsViewModel : ObservableObject
{
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string? _errorMessage;
    public ObservableCollection<AssetDto> Items { get; } = [];
}
```

Global error handling: 401/403/network failures bubble through `IExceptionHandler` registered on the shell — desktop equivalent of `ApiErrorBoundary`.

---

## 9. Assets POC (View & ViewModel)

**Why Assets first:** forces real API + MemoryPack + auth integration; largest screen exercises the type-descriptor pattern; demonstrates the local privacy pipeline (scrub → summarize → upload).

### Type Descriptor Pattern

`IAssetTypeFieldDescriptor` registry in `Client.Core`. Each descriptor declares: per-asset-type field name, label, control kind (`TextBox`/`NumberBox`/`DatePicker`/etc.), validation. The form view picks `DataTemplate`s by descriptor — same pattern as the TS metadata table.

### ViewModel with Privacy Pipeline

```csharp
[RelayCommand]
private async Task RegisterAssetAsync()
{
    if (string.IsNullOrEmpty(SelectedFilePath) || IsLoading) return;
    IsLoading = true;
    StatusMessage = "Scrubbing PII locally...";
    try
    {
        string sanitizedPath = Path.Combine(Path.GetTempPath(), "sanitized_upload.pdf");

        // 1. Local anonymization (AGPL tool via subprocess)
        await _skillRunner.RunAnonymizerAsync(SelectedFilePath, sanitizedPath);

        // 2. Optional local AI analysis (Ollama)
        // var summary = await _ollamaService.SummarizeAsync(extractedText);

        StatusMessage = "Privacy filter complete. Uploading to secure vault...";

        // 3. API upload (authorized via Entra token, MemoryPack wire format)
        await _assetService.UploadDocumentAsync(AssetId, sanitizedPath);

        StatusMessage = "Upload complete.";
    }
    catch (Exception ex)
    {
        StatusMessage = $"Error: {ex.Message}";
    }
    finally { IsLoading = false; }
}
```

### POC Deliverables

1. `IAssetTypeFieldDescriptor` registry covering all 12 asset types
2. `AssetsViewModel` + `AssetsView.axaml` (DataGrid + filters)
3. `AssetFormSheet` — `SplitView` pane on wide / `ContentDialog` on narrow
4. `BeneficiaryAssignmentDialog` — `ContentDialog` with two-pane (assets ↔ contacts)
5. `CoverageWarning` — `InfoBar` above grid
6. Privacy pipeline: local anonymization → optional Ollama summary → API upload
7. Real `IAssetService` against live API (or contract stubs until API track delivers)
8. Headless tests: descriptor selection, CRUD round-trip, validation, skill runner mock

### POC Pass Criteria

- All 12 asset types render and submit without code-per-type ceremony
- MemoryPack round-trip works against API (or contract stubs)
- Privacy pipeline completes end-to-end (file in → scrubbed file → upload)
- Headless tests green; architecture tests green

---

## 10. Phased Plan

Vertical slices, each shippable. Sizing is order-of-magnitude — refine in phase 0.

### Phase 0 — Spike & Decisions (~1 week)

- Audit `src/Shared` for server-only transitive deps. If present, split `Shared.Contracts`.
- Spike MSAL.NET against the **dev** Entra External ID tenant. Confirm public-client redirect URI + WAM broker.
- Coordinate with infra owner: register a new Entra app registration of type "public client / native" — separate from SPA registration. Script in `scripts/infra/`.
- Spike Native AOT publish for an Avalonia Hello World on Win + macOS. Identify trim warnings, blocked APIs.
- Spike `uv` subprocess execution from .NET — confirm the skill runner pattern works on Win + macOS + Linux.
- Spike OllamaSharp against a local Ollama instance — confirm inference round-trip.
- **Design-system spike (1-2 days):** Extract `docs/design/tokens.json` from Tailwind config + `src/Client/src/index.css`. Generate `Styles/Tokens.axaml`. Build a 1-page demo (Dashboard hero) using Semi.Avalonia vs FluentAvalonia side-by-side. Compare to React SPA screenshot. Pick the library.
- Decide:
  - Charts library — **recommend LiveChartsCore** (1-day spike)
  - Control library — Semi.Avalonia vs FluentAvalonia (design-system spike output)
  - Dialog approach — `ContentDialog` from chosen library
  - Navigation — `NavigationView` from chosen library
  - Update mechanism — **recommend Velopack**
  - Crash reporting — **recommend Sentry.Avalonia**
- Output: ADR under `docs/adr/0004-avalonia-native-stack.md`.
- **Gate:** stakeholder review before phase 1.

### Phase 1 — Foundation (~2 weeks)

- Scaffold `Client.App`, `Client.Core`, **`Client.Plugins.Sdk`**. Add to `RajFinancial.sln`.
- Wire `Microsoft.Extensions.DependencyInjection` in `App.axaml.cs`.
- Add packages: Avalonia 11.x, Semi.Avalonia (or FluentAvalonia per phase-0 decision), CommunityToolkit.Mvvm 8.x, LiveChartsCore, FluentValidation, Polly, OllamaSharp, Projektanker.Icons.Avalonia + Lucide pack, **McMaster.NETCore.Plugins**.
- **Plugin SDK v0 (~3 days within phase 1):**
  - Define `IRajPlugin`, `PluginManifest`, `PluginCapability`, `IToolContribution`, `IUiContribution`, `IPluginHostContext`.
  - Mark SDK as `<Nullable>enable</Nullable>`, `<LangVersion>latest</LangVersion>`, target `netstandard2.1` so plugins can be authored against the broadest .NET surface.
  - Set up the NuGet package metadata (id: `RajFinancial.Client.Plugins.Sdk`, MIT license).
- **Plugin host skeleton:**
  - `PluginHost` service in `Client.Core/Plugins/` using `McMaster.NETCore.Plugins.PluginLoader`.
  - Shared types declaration so `IRajPlugin` + SDK types unify across host and plugin contexts.
  - `EntitlementChecker` calling stub `/api/subscription/entitlements` (returns empty until B1+B2 ship server-side).
  - `SignatureVerifier` skeleton with publisher key thumbprint pinned in `Client.Core`.
  - No real plugins yet — host loads zero plugins. The host exists, is testable, and is exercised by a `tests/Client.Tests/Plugins/` test fixture loading a `TestPlugin` from the test project.
- **Design system port (~3 days within phase 1):**
  - Generate `Styles/Tokens.axaml` from `docs/design/tokens.json` (codegen script).
  - Embed Inter (and any brand fonts) under `Assets/Fonts/`.
  - Build `Styles/ShadcnLike.axaml` with re-templated styles for the top-priority primitives: Button, TextBox, ComboBox, ContentDialog, Flyout (the rest land incrementally as needed per slice).
  - Side-by-side screenshot check on a sample screen vs React SPA — gate before moving on.
- `ProjectReference` `src/Shared` from `Client.Core`. Verify MemoryPack contracts resolve and round-trip.
- Implement `MemoryPackApiClient` (§8A).
- Implement `EntraAuthService` (§7) with persisted token cache.
- Implement `CrossPlatformSkillRunner` (§8B).
- Implement `OllamaService` (§8C) — optional, graceful degradation when Ollama not running.
- Build `ShellView`: NavigationView (Dashboard / Assets / Contacts / Settings / Admin), theme toggle, profile menu.
- Wire Serilog (file sink rolling daily + console).
- Smoke test: sign in → call `/auth/me` → render profile JSON.
- Smoke test: skill runner → anonymize a test PDF.

### Phase 2 — Assets POC (~2 weeks) — exit POC gate

Full details in §9. This is the proving ground for the architecture.

- **Gate:** team review. Does the descriptor pattern scale? Does the privacy pipeline work end-to-end? Does AOT trimming break anything?

### Phase 3 — Settings (~1 week)

Lowest-risk vertical slice after POC: small, mostly forms, no charts, exercises every cross-cutting concern.

- Port all 8 tabs. Do **ProfileTab** end-to-end first as the reference.
- Validates: navigation, two-way binding, validation, mutation, toast, error handling, theme persistence.

### Phase 4 — Contacts (~1 week)

- `ContactsViewModel` over `DataGrid` with sortable columns and filter `TextBox`.
- `ContactFormSheet` → `SplitView` pane / `ContentDialog`.
- `ContactTypeSelector` → `ItemsControl` with `CommandParameter`.
- Reuse role enums from `Shared`.

### Phase 5 — Dashboard (~1 week)

- Net worth summary, accounts, activity feed.
- LiveChartsCore: `CartesianChart` for trend, `PieChart` for allocation.
- Responsive `Grid` layout with breakpoints (`OnPropertyChangedHandler` on `Bounds.Width`).

### Phase 6 — Admin (~3 days)

- AdminDashboard parity. Mostly tables.

### Phase 7 — Hardening, Plugin SDK Freeze & Packaging (~3 weeks)

- Localization scaffolding (en only at first; structure ready for additional locales).
- Accessibility pass: keyboard nav, `AutomationProperties` on every interactive element, focus visuals, screen reader smoke.
- Crash reporting (Sentry.Avalonia).
- **Plugin SDK v1.0 freeze:**
  - Final API review — once published to NuGet, breaking changes cost dearly.
  - Cut `RajFinancial.Client.Plugins.Sdk` v1.0.0 to public NuGet (or private feed if you prefer staged rollout).
  - Document the SDK in `docs/plugins/sdk-reference.md` — sample plugin, manifest schema, capability flags, host context guarantees.
  - Publisher key generation and pinning — generate code-signing cert for plugin packages; embed thumbprint constant in `Client.Core/Plugins/SignatureVerifier.cs`.
  - Plugin signing pipeline: build → sign with publisher key → produce `.rajplug` package (zip of DLL + manifest + signature).
- **Self-contained publish profiles (NOT AOT):**

| Platform | Command |
|---|---|
| Windows x64 | `dotnet publish -r win-x64 -c Release --self-contained -p:PublishSingleFile=true` |
| macOS Apple Silicon | `dotnet publish -r osx-arm64 -c Release --self-contained -p:PublishSingleFile=true` |
| macOS Intel | `dotnet publish -r osx-x64 -c Release --self-contained -p:PublishSingleFile=true` |
| Linux x64 | `dotnet publish -r linux-x64 -c Release --self-contained -p:PublishSingleFile=true` |

  - `PublishTrimmed` deliberately **off**: trimming and reflection-based plugin loading conflict. Accept the ~85MB binary; Velopack delta updates make subsequent updates tiny.
- Code signing for the host binary:
  - Windows: `signtool` + EV cert (or **Azure Trusted Signing**)
  - macOS: Developer ID Application + notarization (`notarytool submit`)
- Velopack packaging + auto-update feed (Azure Blob Storage). Channels: `stable`, `beta`, `internal`.

### Phase 10 — First Proprietary Plugins (~3-4 weeks, post-GA fast-follower)

After v1 GA on the open-source core, deliver the first commercial plugins to validate the SDK + entitlement + signing end-to-end.

- **Reference plugin: `RajFinancial.Plugins.StatementParser`** (lives in a separate proprietary repo)
  - Local PDF parsing + OCR (using Tesseract or proprietary engine)
  - Contributes `parse_statement` tool to the BYOK agent
  - Contributes a "Bulk Import" navigation view
  - Manifest declares `EntitlementIds = ["statement-parser-v1"]`
- **Server-side entitlement endpoint `GET /api/subscription/entitlements`** ships in parallel (separate API track — coordinate via Shared contracts).
- **Plugin distribution feed:** Azure Blob Storage container with per-plugin folder structure; CDN-fronted; signed package downloads.
- **Plugin update channel:** Velopack's plugin support, or a dedicated `IPluginUpdateService` polling for new versions. Decide in phase 7 based on Velopack maturity.
- **Pricing/billing wired** (separate concern; this plan doesn't cover Stripe/billing integration).

**Gate:** end-to-end purchase → entitlement → download → signature verify → load → use. If this works, the plugin model is validated and additional plugins (advanced-reports, document-gen, vertical AI) are mechanical follow-ups.

### Phase 9 — BYOK Client Agent (~2-3 weeks, post-GA fast-follower)

See §3a "BYOK" subsection for full rationale. Summary:

- `IBYOKAgentService` + provider adapters (Anthropic, OpenAI, Gemini, Ollama, DeepSeek with appropriate capability flags).
- `IToolRegistryClient` fetching `/api/ai/tools` (requires B1 sub-task — see umbrella-plan implications).
- `IToolDispatcher` translating LLM tool calls into REST API requests with the user's Entra token.
- Client-side `AiCitationValidator` (port of server's, ~200 LOC).
- `BYOKChatPanel.axaml` conversational surface.
- `PreviewConfirmDialog.axaml` write/delete gate.
- `CitationChip` inline citation rendering.
- AI Keys tab in Settings already shipped in Phase 3 — minimal updates here for provider-specific capability badges.

**Sequencing gates:**
- B1 (Tool Calling Host) + B2 (Safety Invariants) shipped on server.
- B1 sub-task `GET /api/ai/tools` endpoint live.
- All vertical slices (Phases 2-6) GA — provides stable REST API surface for BYOK to call.
- v1 native client at GA — BYOK does not gate v1.

### Phase 8 — SPA Retirement & Rollout (~2-4 weeks dogfooding)

- Internal dogfooding first (1-2 weeks).
- Opt-in beta channel for select clients/advisors.
- Telemetry parity check vs React: dashboard load, asset CRUD success rate, sign-in success rate.
- GA when crash-free sessions > 99.5% over 2 weeks AND telemetry parity ±5%.
- Post-GA: archive `src/Client/` after 30-day observation window; delete.

**Total rough estimate: 10-12 weeks of focused engineering** (single owner, no parallelism). Add 2-3 weeks for Entra coordination, signing cert procurement, and beta feedback iteration.

---

## 11. Cross-Cutting Concerns

### Auth (`Client.Core/Auth/`)

- `IAuthTokenProvider` abstraction — single contract.
- `EntraAuthService` implementation:
  - `PublicClientApplicationBuilder.Create(<native-app-reg-clientId>)`
  - `.WithAuthority("https://rajfinancialdev.ciamlogin.com/rajfinancialdev.onmicrosoft.com")`
  - `.WithDefaultRedirectUri()` (system browser) or `.WithBroker()` on Win10+
  - Scopes mirror `src/Client/src/auth/authConfig.ts`
  - Token cache persisted via `Microsoft.Identity.Client.Extensions.Msal` (DPAPI / Keychain / libsecret)
- Silent-then-interactive policy mirrors current SPA exactly.

### HTTP / MemoryPack (`Client.Core/Http/`)

- `IHttpClientFactory` named client; base URL from `appsettings.json` + per-env override.
- Request: `MemoryPackSerializer.Serialize(request)`, `Content-Type: application/x-memorypack`.
- Response: respect `Content-Type` — MemoryPack or JSON fallback.
- Errors: deserialize `{code, message}` from JSON body; throw `ApiException`.
- Polly: 1 retry on 5xx / network, no retry on 4xx.

### Local Privacy Pipeline (`Client.Core/Skills/`)

- `ISkillRunner` abstraction with `CrossPlatformSkillRunner` implementation.
- `uv` manages the Python environment; AGPL tools run as subprocesses.
- `ISkillRunner.RunAnonymizerAsync(input, output)` — scrubs PII from PDFs before upload.
- Graceful degradation: if `uv` is not installed, prompt user to install or skip anonymization with warning.

### Local AI (`Client.Core/AI/`)

- `IOllamaService` abstraction with `OllamaService` implementation.
- OllamaSharp client against `http://localhost:11434`.
- Graceful degradation: if Ollama is not running, AI features are disabled (not errored).
- Use cases: document summarization, financial statement analysis — all local, never transmitted.

### State / Data Fetching

- Each ViewModel owns `IsLoading` / `ErrorMessage` / `Items` triad.
- `IDataCache<TKey,TValue>` over `IMemoryCache` (5 min stale / 10 min expire) shared via DI.
- 401/403/network failures bubble through global `IExceptionHandler`.

### Validation

- **FluentValidation** with rules co-located with VMs.
- Where the rule already exists in `src/Api/Validators/`, reference directly (or move shareable rules to `Shared.Validation`; phase 0 audit item).
- Bind `INotifyDataErrorInfo` errors to FluentAvalonia validation visuals.

### Theming

- `App.axaml` defines `ThemeDictionaries` for Light/Dark.
- Theme toggle binds to `Application.Current.RequestedThemeVariant`.
- Persist preference to `LocalApplicationData` JSON.
- Map current Tailwind tokens (gold gradient, sidebar palette) into resource keys — done once during phase 1.

### Navigation

- Top-level: FluentAvalonia `NavigationView` (Dashboard / Assets / Contacts / Settings / Admin).
- Content area: `ContentControl` bound to `CurrentViewModel`; `ViewLocator : IDataTemplate` resolves VM → View via DI.
- Modals: `ContentDialog`. Sheets: `SplitView` pane.

### Localization

- `Resources.en.resx` per feature; `Tr` markup extension.
- en-only at v1; structure supports adding locales without refactor.

### Logging / Observability

- Serilog → file sink (rolling daily, `LocalApplicationData`) + console.
- OpenTelemetry exporter optional v2.
- Crash reporting: Sentry.Avalonia.

### Update / Distribution

- **Velopack** — Win + macOS + Linux, delta updates, auto-update on launch.
- Update feed in Azure Blob Storage. Channels: `stable`, `beta`, `internal`.

---

## 12. Testing Strategy

| Layer | Tooling | Notes |
|---|---|---|
| ViewModels (`Client.Core`) | xUnit + AutoFixture + NSubstitute | Same idioms as existing `Api.Tests` |
| Validation rules | xUnit | |
| Skill runner | xUnit + mock `ISkillRunner` + integration test with real `uv` | |
| AI service | xUnit + mock `IOllamaService` | Integration test optional (requires Ollama running) |
| Architectural conventions | NetArchTest in `Architecture.Tests` | Forbid Avalonia refs from `Client.Core` |
| Visual smoke / interaction | Avalonia.Headless + Avalonia.Headless.XUnit | Render shell, click nav, assert VM swap |
| End-to-end | Defer until phase 7. Optional: Appium with WinAppDriver / Mac driver |
| Performance | Manual baselines: cold start (AOT vs non-AOT), sign-in latency, asset list with 1000 items |

---

## 13. Risks & Mitigations

| Risk | Likelihood | Impact | Mitigation |
|---|---|---|---|
| `Shared` has server-only transitive deps | Med | Med | Audit in phase 0; split `Shared.Contracts` if needed |
| Validators in `src/Api/Validators/` not shareable | High | Low | Phase 0 audit. Move shareable ones to `Shared.Validation` |
| Entra public-client app reg blocked on infra | Med | High | Coordinate phase 0; spike against dev tenant in parallel |
| ~~Native AOT trim warnings break functionality~~ | — | — | **AOT deferred to v2 (§1, §2).** Plugin model incompatible with AOT. Self-contained publish accepted in lieu. |
| Plugin SDK v1.0 surface needs breaking changes after launch | Med | High | API review gate in Phase 7 before NuGet publish. Once shipped, additive-only changes for the life of v1. Major bumps wait for v2.0. |
| Proprietary plugin signature key compromise | Low | Critical | HSM-stored publisher key; rotation procedure documented; revocation list checked at plugin load time. |
| Plugin assembly load context type-unification bugs | Med | Med | `McMaster.NETCore.Plugins` shared-types declaration must list every type plugins and host both touch. Integration test fixture with a `TestPlugin` exercises this on every CI run. |
| Trimming inadvertently enabled in CI breaks plugin load | Low | High | CI publish script asserts `PublishTrimmed` is not set; integration test verifies a plugin loads from the published binary. |
| `uv` not installed on user machines | High | Med | First-run setup wizard; bundled install script; skip with warning |
| Ollama not running / not installed | High | Low | Graceful degradation — AI features disabled, not errored |
| Visual fidelity gap (Tailwind → Avalonia) | Med | Med | Design-token port + re-templated control styles (§6a); side-by-side screenshot gates per slice |
| Re-templating effort balloons beyond ~10 primitives | Med | Med | Cap scope: re-template only the top 10. Anything below 80% of usage gets default Semi.Avalonia styling |
| Code-signing cert procurement delay | High | Med | Start in phase 0; ship unsigned beta for dogfooding |
| MemoryPack version drift between Shared and client | Low | High | Pin via `Directory.Packages.props` |
| `sensitive-input.tsx` parity (PII in clipboard / a11y tree) | Med | High | Custom `SensitiveTextBox`; security review before Assets ships |
| FluentAvalonia API breakage (active project) | Low | Med | Pin versions; review release notes per upgrade |
| Velopack maturity | Med | Med | Backup: Squirrel.Windows + Sparkle for mac |
| AGPL compliance misunderstanding | Low | High | Legal review of subprocess isolation pattern in phase 0 |
| API contracts not ready when client phase needs them | Med | Med | Contract stubs from `Shared`; mock `IAssetService` until API delivers |

---

## 14. Open Questions (Decide Before Phase 1)

1. **OS targets v1 GA?** Recommend Win11 x64 + macOS 13+ arm64. Linux on demand.
2. **Owner of Entra public-client app reg + signing certs?** Needs a named infra owner.
3. **Plaid / Anthropic SDKs:** stay server-side only? **Recommend yes.**
4. **Telemetry destination:** existing OTel pipeline or Sentry?
5. **Charts library:** confirm LiveChartsCore vs ScottPlot via 1-day spike in phase 0.
6. **Branch strategy:** long-lived `feature/avalonia-native` with vertical-slice PRs into it? **Recommend yes.**
7. **API contract readiness:** which Shared DTOs does the API track deliver first? Sequence client phases to match.
8. **AGPL legal review:** confirm subprocess isolation satisfies AGPL-3.0 for `pdf-anonymize`. Schedule before phase 2.
9. **Ollama model selection:** which model(s) to recommend for local inference? (e.g., `llama3.2`, `phi-3`).
10. **First-run UX:** how do we handle `uv` / Ollama not being installed? Wizard? Banner? Silent skip?

---

## 15. Acceptance Criteria (v1 GA)

- [ ] All authenticated SPA pages have Avalonia parity (Dashboard, Assets, Contacts, Settings, Admin).
- [ ] Visual identity preserved: side-by-side screenshot comparison shows same colors, type, density, dark/light theming, and component shapes as the React SPA.
- [ ] Sign-in via Entra External ID works on Windows + macOS.
- [ ] Asset CRUD round-trips MemoryPack against the live API.
- [ ] Local privacy pipeline: PDF anonymization works end-to-end on Win + macOS.
- [ ] Local AI: Ollama summarization works when available; graceful degradation when not.
- [ ] Theme toggle works and persists across launches.
- [ ] Localization scaffolding in place (en).
- [ ] Crash reporting wired and reporting > 99.5% crash-free sessions over 2 weeks of beta.
- [ ] Self-contained single-file binaries for `win-x64` and `osx-arm64` — signed, auto-updating via Velopack. (Native AOT deferred to v2.)
- [ ] `Client.Plugins.Sdk` v1.0 published to NuGet (or private feed) under MIT.
- [ ] Plugin host loads test plugin from disk; signature verification, entitlement check, and `AssemblyLoadContext` isolation all working.
- [ ] AGPL linking exception present on `Client.Core` and `Client.App` LICENSE files.
- [ ] Architecture tests forbid Avalonia refs from `Client.Core`.
- [ ] Headless ViewModel tests cover core flows.
- [ ] React SPA archived; client surface is 100% native Avalonia.

---

## Appendix A — NuGet Baseline

```
Avalonia                                            11.x (latest stable)
Avalonia.Desktop
Avalonia.Themes.Fluent
Avalonia.Diagnostics                                (Debug only)
FluentAvalonia
CommunityToolkit.Mvvm                               8.x
Microsoft.Extensions.DependencyInjection
Microsoft.Extensions.Hosting
Microsoft.Extensions.Http
Microsoft.Extensions.Configuration.Json
Microsoft.Extensions.Caching.Memory
Microsoft.Identity.Client
Microsoft.Identity.Client.Broker                    (Windows)
Microsoft.Identity.Client.Extensions.Msal
MemoryPack                                          (transitive via Shared, pin in Directory.Packages.props)
LiveChartsCore.SkiaSharpView.Avalonia
FluentValidation
Polly
OllamaSharp
McMaster.NETCore.Plugins                            (Apache 2.0 — plugin host)
Projektanker.Icons.Avalonia + .Lucide
Semi.Avalonia                                       (if chosen over FluentAvalonia)
FluentAvalonia
Serilog + Serilog.Sinks.File + Serilog.Sinks.Console
Velopack                                            (phase 7)
Sentry.Avalonia                                     (phase 7)
```

### Plugin SDK NuGet (separate package)

```
RajFinancial.Client.Plugins.Sdk                     MIT — published to NuGet/private feed
   Targets: netstandard2.1
   Dependencies: System.Text.Json, Microsoft.Extensions.DependencyInjection.Abstractions,
                 Microsoft.Extensions.Logging.Abstractions, Microsoft.Extensions.Configuration.Abstractions
   Public surface: IRajPlugin, PluginManifest, PluginCapability, IToolContribution,
                   IUiContribution, IPluginHostContext, IToolInvocationContext
```

## Appendix B — Files Referenced

- Current API client: `src/Client/src/services/api-client.ts:97`
- Current MSAL config: `src/Client/src/auth/authConfig.ts`
- Current routes: `src/Client/src/App.tsx:69`
- Current asset service (mock): `src/Client/src/services/asset-service.ts`
- Shared contracts root: `src/Shared/RajFinancial.Shared.csproj`
- Prior plans (superseded): `docs/plans/2026-05-03-avalonia-desktop-migration-plan.md`, `docs/plans/2026-05-03-avalonia-full-replacement-plan.md`

## Appendix C — Build Targets (Self-Contained, plugin-capable)

| Platform | RID | Command |
|---|---|---|
| Windows x64 | `win-x64` | `dotnet publish -r win-x64 -c Release --self-contained -p:PublishSingleFile=true` |
| macOS Apple Silicon | `osx-arm64` | `dotnet publish -r osx-arm64 -c Release --self-contained -p:PublishSingleFile=true` |
| macOS Intel | `osx-x64` | `dotnet publish -r osx-x64 -c Release --self-contained -p:PublishSingleFile=true` |
| Linux x64 | `linux-x64` | `dotnet publish -r linux-x64 -c Release --self-contained -p:PublishSingleFile=true` |

Notes:
- `PublishTrimmed` deliberately **off** — incompatible with `AssemblyLoadContext`-based plugin loading.
- `PublishAot` **off** — deferred to v2 (see §1, §13).
- Approximate sizes: ~85MB per platform single-file. Velopack delta updates after install are <5MB typical.
