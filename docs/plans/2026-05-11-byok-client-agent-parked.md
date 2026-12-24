# BYOK Client Agent — Design Doc (PARKED)

> **⛔ SUPERSEDED 2026-12-18 by [ADR 0004](../adr/0004-stay-on-react-archive-avalonia.md).** The React SPA stays the only client; the Avalonia client was removed from `develop` and archived under the `archive/avalonia-2026-12` tag. Kept for the decision record only. Do not implement against this file.

**Status:** PARKED — design intent captured; not approved, not scheduled.
**Date:** 2026-05-11
**Owner:** _TBD_
**Parent plan:** `2026-05-11-avalonia-replacement-plan-a.md` (does not depend on this)
**Reason parked:** BYOK as a first-class agent is a separate strategic bet from the Avalonia replacement. Bundling them into one plan obscured both. This doc captures the design intent so it can be picked up later without re-deriving it.

---

## 1. The Idea (one paragraph)

The desktop client lets users plug in their own AI provider key (Anthropic / OpenAI / Gemini / Ollama / DeepSeek) and converse with an in-app agent that can **create, update, and (with confirmation) delete** any domain object the user has access to. The user's key never leaves their device. The agent dispatches tool calls as HTTP requests to the existing REST API with the user's Entra token — the server stays the authoritative gatekeeper for authz, scope, validation, and (per umbrella plan B2) preview/confirm. The client adds an additional UX gate (preview dialog) and output-quality enforcement (citation validation) but does not replace server-side safety.

---

## 2. What this is NOT

- A replacement for the managed-AI Platform (umbrella plan B1/B2). Managed-AI runs server-side, no BYOK.
- A way to bypass server-side authz. Tools = REST API calls with Entra token.
- A new authz model. The server still validates every action.
- A plugin platform. Tool implementations are server endpoints; the client just dispatches.
- A local-AI processing pipeline. That's the PDF anonymization / Ollama summarization concern from plan A. BYOK chat is distinct.

---

## 3. Open Questions to Resolve Before Un-Parking

These need answers before BYOK leaves the parking lot:

1. **Business case.** Why does RAJ Financial offer BYOK at all? Cost reduction (users pay their own inference)? Privacy differentiator? Power-user feature? The answer drives the UX investment level.
2. **Server-side B2 requirement.** Per the v0 review, even with client-side preview UI, the server **must** issue and enforce confirm-tokens for write tools — the client cannot be trusted to gate writes. This means `IConfirmationTokenStore` + `confirm_*` endpoints exist server-side regardless. Confirm the umbrella plan B2 work covers this end-to-end before BYOK consumes it.
3. **DLP / redaction for outbound traffic.** When the BYOK agent sends conversation context to the user's chosen provider, what gets sent? Account numbers? Transaction descriptions? Names? Need an explicit redaction policy and a consent record per provider.
4. **Per-provider retention controls.** Anthropic, OpenAI, Gemini each have different data-use policies. UX needs to surface them. Need a curated provider list with vetted retention summaries (legal review).
5. **Provider capability matrix.** Anthropic Claude 3.5+ supports tool use + structured output; OpenAI/Azure OpenAI same; Gemini schema mode; Ollama tool-call support varies by model; DeepSeek limited. The client needs a capability matrix to know which providers can do tool calling vs. chat-only.
6. **Tool registry exposure.** Umbrella plan B1 does **not** currently expose `GET /api/ai/tools`. That endpoint needs to be added as a B1 sub-task before BYOK can fetch its tool list.
7. **Auth boundary for plugins.** If BYOK ever loads plugins (it won't in v1), how do tools authored by 3rd parties get a token without seeing the raw `IAuthTokenProvider`? Out of scope for now.
8. **Cost containment / abuse.** User keys mean user costs, but the client downloads tool schemas from your server and dispatches API calls. Need a rate limit on tool-dispatch RPS per user (server-side, separate from B1's general rate limit).

---

## 4. Sketch Architecture (not normative)

```
Client.App
   AI/
      BYOKChatPanel.axaml          (the conversational surface)
      PreviewConfirmDialog.axaml   (write-tool gate)
      CitationChip.axaml           (inline citation rendering)

Client.Core
   AI/
      IBYOKAgentService            (chat loop driver)
      IBYOKProviderAdapter         (provider abstraction)
         AnthropicAdapter
         OpenAIAdapter
         GeminiAdapter
         OllamaAdapter             (chat-only)
         DeepSeekAdapter           (chat-only)
      ProviderCapabilities         (matrix)
      IToolRegistryClient          (fetches GET /api/ai/tools)
      IToolDispatcher              (translates LLM tool calls → REST requests)
      Safety/
         IAiCitationValidator      (port of server's, ~200 LOC)
         IPreviewConfirmCoordinator (surfaces WritePreview tool calls to UI)
      DLP/
         IOutboundRedactor         (redacts PII before sending to provider)
      Consent/
         IProviderConsentStore     (per-provider consent records)
   Security/
      ILocalSecretStore            (DPAPI / Keychain / libsecret — same primitive used elsewhere)

Server (new endpoints required)
   GET /api/ai/tools                (B1 sub-task — exposes tool registry)
   POST /api/ai/confirm-tokens      (B2 work — issues/claims confirm tokens, already in scope)
   POST /api/ai/tool-dispatch-log   (telemetry for BYOK tool dispatches — abuse detection)
```

---

## 5. Sequencing Dependencies

Must be true before this plan can leave PARKED status:

- [ ] Plan A (Avalonia replacement) at GA — provides the host
- [ ] Umbrella plan B1 (Tool Calling Host) shipped — provides server-side tool registry
- [ ] Umbrella plan B1 sub-task: `GET /api/ai/tools` endpoint shipped
- [ ] Umbrella plan B2 (Safety Invariants) shipped — provides confirm-token contract
- [ ] Umbrella plan D1 (AI in Assets) shipped — first vertical exercising managed-AI tools end-to-end
- [ ] Legal review: DLP/redaction policy approved; provider data-use disclosures reviewed
- [ ] Business case approved (see Open Question #1)

Estimated work once un-parked: 4-6 weeks for a single engineer for v1 (Anthropic + OpenAI providers, tool dispatch, citation validator, preview/confirm UI, AI Keys settings tab port from React SPA). Multi-provider rollout adds incremental work per provider.

---

## 6. v0 Review Findings to Address When Un-Parked

Captured from the joint review of `2026-05-11-avalonia-native-implementation-plan-v0-archived.md`:

1. **"No new authz surface" was wrong.** Client preview is UX only; server must enforce confirm-tokens. Adjust the v1 design to reflect this.
2. **Plugin security oversold.** Don't hand plugins `IAuthTokenProvider` directly; broker auth via a permissions-scoped wrapper. (Only relevant if BYOK ever loads plugins; not v1.)
3. **No DLP/redaction policy.** Add `IOutboundRedactor` + consent records to v1.
4. **No per-provider retention controls.** Surface provider data-use policy in the AI Keys tab with last-reviewed date.
5. **Unsafe code in snippets** (`ProcessStartInfo.Arguments` string concat, predictable temp filenames, exception text leak, underscore-prefix fields). Fix during implementation per AGENTS.md conventions.

---

## 7. What Lives in Plan A (Avalonia Port) Regardless

**Updated 2026-05-12 to align with Plan A v3 decision:** Plan A ships an `AIKeysTab` **placeholder** in Settings — port of `src/Client/src/components/settings/AIKeysTab.tsx` retained for navigation/UX parity, but **no secret storage code, no `ILocalSecretStore` wiring, no provider list rendering**. Tab content is a single info card: "AI features coming soon. When local AI features ship, this is where you'll connect your provider keys." This avoids shipping a real security surface (DPAPI/Keychain/libsecret-backed key store) months before any consumer exists.

When this plan un-parks, the AI Keys tab gains both its storage backend AND its consumer in the same release. Plan A does not pre-build the storage seam.

---

## 8. References

- v0 (archived): `docs/plans/2026-05-11-avalonia-native-implementation-plan-v0-archived.md`
- Plan A (active): `docs/plans/2026-05-11-avalonia-replacement-plan-a.md`
- Umbrella AI Platform plan: `docs/plans/2026-04-26-ado-restructure-ai-platform.md`
- Active B2 work: `docs/plans/2026-05-11-b2-pr-e-ac7-synthetic-tests.md`
- React BYOK UI (parity target): `src/Client/src/components/settings/AIKeysTab.tsx`
