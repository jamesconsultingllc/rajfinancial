# Plan R — React Web + React Native Mobile on Shared Packages

**Status:** DRAFT v1.1 (2026-12-18). v1.1 records the answer to §9 Q1 (server-side statement redaction) and its effects on the R3 exit criteria, §6–§8 and §10.
**Builds on:** [ADR 0004 — Stay on the React SPA; archive the Avalonia client](../adr/0004-stay-on-react-archive-avalonia.md). That ADR settled the client choice and removed Avalonia from `develop`. This plan covers what comes next: shared packages and a React Native mobile app.
**Owner:** _TBD_
**Carries forward from the archived Avalonia plans:** in-context Ask, written out in full in §6 (it was drafted for Plan A §8.11 but never merged), the ids-not-data privacy rule, observability privacy rules ([Plan A](2026-05-11-avalonia-replacement-plan-a.md) §8.10), API dependencies under AB#670, and the mobile scope from the Plan A v10 draft (tag `archive/avalonia-mobile-plan-2026-12`, §6.8 and §7 Phase 10), retargeted from Avalonia to Expo.

---

## 0. Decision summary

| Question | Decision |
|---|---|
| Primary client | The existing **React SPA** (`src/Client`, Vite + shadcn/Radix + Tailwind) stays the product and is no longer retired. |
| Mobile | **Expo / React Native** app (`src/Mobile`), post-web-GA phone companion. |
| Code sharing | **One npm workspace** with shared, platform-free packages for data, logic, i18n and design tokens. **UI components are not shared.** |
| Universal UI (React Native Web / Tamagui / gluestack for both) | **Rejected.** It would replace shadcn/Radix on the web, costing web a11y maturity and the data-dense desktop layouts a finance dashboard needs, in exchange for reusing components that look different per platform anyway. |
| Avalonia (`src/Client.App`, `src/Client.Core`) | **Done:** removed from `develop` by ADR 0004 and tagged `archive/avalonia-2026-12`. Its useful *designs* (Ask contract, platform-service seams, privacy rules) are ported here as TypeScript; its code is not. |
| Lovable prototype (`jamesconsultingllc/raj-financial-mobile`) | Stays throwaway. Port the Ask design and the `lib/ask.ts` store *logic* into `packages/core`; do not copy screens. |

[ADR 0005 (proposed)](../adr/0005-shared-packages-and-expo-mobile.md) records the workspace and shared packages, the rejection of a universal UI kit, and Expo for mobile.

## 1. Goals and non-goals

### Goals

1. Maximize **logic** reuse between web and mobile: DTOs, API client, query hooks, validation, domain rules, Ask state, i18n, design tokens.
2. Keep each app's UI **native to its platform**: DOM + Radix on web, React Native on mobile.
3. Keep both apps feeling like one product through a single token source.
4. Make "shareable by construction" enforceable (lint and type rules), not a review-time hope.

### Non-goals

- Sharing UI components or screens.
- Offline / local-first sync.
- A desktop installer (the web app is the desktop experience; a PWA install is a later option).
- Client-driven API changes, except the dependencies listed in §8.

## 2. Target repository layout

```
package.json              # npm workspaces root: ["packages/*", "src/Client", "src/Mobile"]
tsconfig.base.json        # strict, shared compiler options
packages/
  api/        @raj/api     generated MemoryPack DTOs, transport, services, TanStack Query hooks, zod schemas
  core/       @raj/core    domain logic + headless state (Ask store, allocation rules, formatters)
  i18n/       @raj/i18n    locale JSON + i18next init helper (no detector; each app injects one)
  tokens/     @raj/tokens  design tokens → Tailwind preset (web) + NativeWind preset (mobile) + TS constants
src/
  Client/     web app (Vite)       consumes @raj/*; owns shadcn/Radix UI, MSAL browser, router
  Mobile/     Expo app (Phase R5)  consumes @raj/*; owns RN UI, native auth, expo-router
  Shared/     C# DTOs → MemoryPack TS generator output retargeted to packages/api/src/generated
  Api/        unchanged
```

**Package manager:** npm workspaces (the web client already uses npm and `package-lock.json`; Expo SDK 52+ auto-configures Metro for npm monorepos). The prototype's bun usage does not carry over.

## 3. What each shared package holds

| Package | Contents (source today) | Platform seams it takes as input |
|---|---|---|
| `@raj/api` | `src/Client/src/generated/memorypack/*` (generator output moves here); `services/api-client.ts` transport minus MSAL; `asset-`, `beneficiary-`, `contact-service.ts`; `types/api.ts` (`ApiError`); TanStack Query keys + hooks (`useAssets`, `useContacts`, `useAuthProfile`, …) | `TokenProvider` (`getToken(): Promise<string>`, `onAuthRequired()`), `baseUrl`, optional `fetch` |
| `@raj/core` | `lib/allocationValidator.ts`; money/date/percent formatters (`Intl`-based); Ask store + chip/mention logic (ported from prototype `lib/ask.ts`, shaped to the contract in §6); client-access rules from `use-client-access.ts` that are pure | `Clock`, `Logger` (redacting), `Navigator` (for answer → item links) |
| `@raj/i18n` | `src/Client/src/locales/en/*.json` (`common`, `assets`, `settings`, + new `ask`, `mobile`); a `createI18n(lang, detector?)` helper | Language detector (browser vs. `expo-localization`) |
| `@raj/tokens` | Colors (light/dark), spacing, radii, type scale, motion durations, extracted from `src/Client/tailwind.config.ts` + `index.css` CSS variables | none; outputs `tailwind-preset.cjs` used by both Tailwind (web) and NativeWind (mobile) |

**Stays per app:** components, layouts, navigation, auth SDK wiring, charts (Recharts on web; an SVG chart library on mobile, both fed by `@raj/core` series shaping), toasts, theme provider, file/photo pickers, push.

## 4. Shareability guardrails (enforced)

1. **No platform imports in `packages/*`.** ESLint `no-restricted-imports` blocks `react-dom`, `react-native`, `expo-*`, `@azure/msal-*`, `react-router*`, `@radix-ui/*`. CI fails on violation.
2. **No DOM or Node globals; only a small portable set.** `packages/*/tsconfig.json` sets `"lib": ["ES2023"]` (no `DOM`) and `"types": []` (no ambient `@types/node`), so `window`, `document`, `localStorage`, `process` and `Buffer` don't type-check. The few runtime globals the packages genuinely need, and that exist on browsers and Hermes alike, are declared in one hand-written `packages/platform-globals.d.ts`: `fetch` / `Request` / `Response` / `Headers`, `AbortController` / `AbortSignal`, `URL` / `URLSearchParams`, and `TextEncoder` / `TextDecoder` (for the MemoryPack codec). Anything beyond that list arrives through the injected seams in §3; `@raj/api` also accepts an injected `fetch` so tests and platforms can swap transports. ESLint `import/no-nodejs-modules` and `no-restricted-globals` reject `node:*` built-ins and Node globals, and a typecheck fixture that uses `window`, `process` or `Buffer` must fail in CI (proving the guardrail works). The R5.0 spike confirms every declared global exists on Hermes.
3. **No `import.meta.env` / `process.env` in packages.** Config is passed in by each app's composition root.
4. **React is a peer dependency, one version.** Packages that ship hooks declare `react` as a peer. **Web must upgrade to React 19** (R1) to match Expo's React 19.x.
5. **Tokens are the only styling export.** No className strings or components leave `@raj/tokens`.
6. **Tests live with the code.** Vitest for `packages/*` runs in a non-DOM environment (`environment: "node"`), which proves the code doesn't need a browser. Coverage gate ≥ 90 % on `@raj/api` and `@raj/core`.
7. **Every data screen provides Ask context** (§6). This is part of each vertical's definition of done on both apps.

## 5. Phasing

Same AGENTS.md rules as before: BDD-first, born-instrumented, no magic strings, vertical slices, WCAG 2.2 AA, GitFlow from `develop`.

### R0 — Decision record (~1 wk)
- Avalonia removal, archive tags and superseded banners: **done** in ADR 0004 / #151.
- [ADR 0005 — Shared packages and Expo mobile](../adr/0005-shared-packages-and-expo-mobile.md).
- Close or re-parent the Avalonia ADO items under the new Feature. Retire any Avalonia-only CI jobs left after #151.
- Re-scope AB#670 children: `GET /api/version` (still useful for the mobile app), Assets CRUD (still needed), `/api/ai/ask` context resolution (still needed).
- **Exit:** ADR merged; ADO Feature for Plan R filed with R1–R5 as children.

### R1 — Workspace + React 19 (~1–2 wk)
- Root `package.json` workspaces + `tsconfig.base.json`; move `src/Client` to workspace-aware scripts.
- Upgrade web to **React 19** (plus `react-dom`, `@types/react`, Radix and react-query versions that support it). Run the full Vitest + Playwright suites.
- Retarget `MemoryPackGenerator_TypeScriptOutputDirectory` in `src/Shared/RajFinancial.Shared.csproj` to `packages/api/src/generated/memorypack`; keep `gen:dtos` as a workspace script.
- Extend [Client CI](../../.github/workflows/client-ci.yml) on GitHub-hosted Linux to install, lint, typecheck and test across all workspaces.
- **Exit:** web app builds and passes all tests from the workspace root; no behavior change.

### R2 — Extract shared packages (~2–3 wk)
Move code without changing behavior, one package per PR, in dependency order:
1. `@raj/tokens`: web `tailwind.config.ts` consumes the preset. Visual-regression check on key pages.
2. `@raj/i18n`: web `lib/i18n.ts` becomes a thin wrapper.
3. `@raj/api`: split `api-client.ts` into a transport (in the package) and `MsalTokenProvider` (stays in web `auth/`). Services and query hooks move. `ApiError` moves.
4. `@raj/core`: allocation validator, formatters, pure access rules.
- **Exit:** guardrails §4.1–§4.3 enforced in CI; `src/Client` imports `@raj/*` for all of the above; coverage gates met.

### R3 — In-context Ask on web (~3–4 wk)
Implement the §6 contract in TypeScript:
- **`@raj/core/ask`**: `AskContext` (entity scope, screen id, item refs, date range), `AskRef` union (`account | asset | contact | transaction | receipt | chart`), chips (picked items first, newest first; then entity, screen, range), thread state, suggestions, highlight registry. Store logic ported from the prototype's `lib/ask.ts`. Platform-free, built on `useSyncExternalStore`.
- **`@raj/api`**: `useAskMutation` → `/api/ai/ask` sending **ids only**. Answers return typed mentions.
- **Web UI**: docked Ask pane (side on wide screens, bottom drawer below `md`) so the data stays visible; "Ask about this" via context menu + keyboard shortcut on cards, rows and chart points; mention links scroll to and highlight items; focus management and an `aria-live` answer region.
- Every existing data page (Dashboard, Assets, Contacts) registers its Ask context.
- **Exit:** BDD scenarios for chips, ask-about-this, mention navigation, and the ids-only request shape (asserted in an API contract test); axe + keyboard pass.
- **Exit (server side):** Reqnroll API integration tests for `/api/ai/ask` context resolution gate R3 unconditionally:
  - With only an authorized, in-scope item, assert that the fake chat client receives its amount (chosen not to match a protected identifier) and that the response includes the permitted mention from the fake reply.
  - Test unreadable ids, a mix of permitted and forbidden ids, and ids outside the selected household/entity even when the caller can read both scopes. For example, an advisor selects household A and submits an item id from household B. Reject both unreadable and out-of-scope ids. Assert that the captured prompt and the returned mentions exclude every rejected id and its values. The response must treat each rejected id like an unknown id.
- **Exit (redaction):** AB#1138 tests that permitted protected fields such as names and account numbers are withheld while permitted noncolliding amounts pass. These tests gate R3 only if AB#1128 decides that R3 waits for AB#1138.

- **Exit (provider disclosure):** Record owner approval of residual exposure and implement the required notice and consent under [Anonymize engine integration](2026-12-17-anonymize-engine-integration.md) section 6.1. If AB#1128 proposes shipping R3 before AB#1138, explicitly cover unredacted resolved values in the approval and disclosure.

### R4 — Web verticals continue (ongoing)
The existing SPA roadmap resumes (Assets CRUD on AB#672, Dashboard, Admin, statement uploads, see §7). Each vertical's data, hooks and validation land in `@raj/api` / `@raj/core` first, then its web UI, so mobile inherits it.

### R5 — Mobile companion (`src/Mobile`, ~10–14 wk, after web GA)
**R5.0 Spike gate (~1–2 wk):**
- `@raj/api` running on Hermes: MemoryPack TS runtime (`DataView`, `TextEncoder`/`TextDecoder`) round-trips real DTOs on iOS and Android.
- Entra External ID sign-in via `expo-auth-session` (PKCE, system browser); token storage in `expo-secure-store`; implement `TokenProvider`.
- VoiceOver + TalkBack pass on a Dashboard screen and the Ask sheet.
- App size and cold-start budget.
- **Exit:** ADR `00xx-mobile-expo.md` with go/no-go.

**R5a Shell (~2–3 wk):** expo-router tabs **Home · Accounts · (+) Capture · Alerts · More** (no Ask tab); NativeWind on `@raj/tokens`; `@raj/i18n` with `expo-localization`; deep links `rajfinancial://` mirroring web routes; native redirect URIs added via `scripts/infra/register-entra-apps.ps1`.

**R5b Phone verticals (~4–6 wk):**
- Dashboard (read-only) and Accounts → transactions.
- **Ask bottom sheet** on the shared `@raj/core/ask` store: pill above the tab bar; half-height (non-modal) and full-height (modal, focus-trapped) detents; long-press plus a screen-reader action for "Ask about this"; mention → highlight or navigate. The prototype's interaction design is the reference.
- **Receipt capture** (mobile-first; web gets a file/drag-drop variant later): camera → crop → server extraction → editable fields → match transaction → Receipts list. Needs the receipt data-handling policy signed off (§9 Q4).
- Alerts via push (Notification Hubs → APNs/FCM). Payload carries an event type + deep link only.
- Settings subset; Contacts and Assets read-only.

**R5c Store release (~2–3 wk):** TestFlight + Play closed testing (organization Play account); privacy labels / Data safety form; VoiceOver/TalkBack smoke per vertical; crash-free sessions > 99.5 %.

### Rough estimate
R0–R3: ~7–10 weeks (single owner, part-time review). R4: per existing SPA roadmap. R5: ~10–14 weeks after web GA. About half of the non-UI code is expected to be shared by the time R5 starts.

## 6. In-context Ask contract (drafted for Plan A §8.11, never merged; this is now the record)

- Ask is **never a separate destination**. Web: docked pane. Mobile: bottom sheet. One thread per session that persists across navigation.
- **Ids, not data.** Requests carry `AskContext` ids + scope + date range only. The API verifies the selected scope and resolves only items that belong to it and that the caller may read. Context ids are hashed in logs.
- Chips are removable. Each turn snapshots the context it was asked with.
- Answers carry typed item refs; activating one highlights the item in place if it's on screen, otherwise navigates first.
- **`AskContext`** = entity scope (Household / Personal / Business / Trust id) + screen id (from the shared route table) + selected item refs (`AccountId`, `AssetId`, `ContactId`, `TransactionId`, `ReceiptId`, chart id) + date range. Each data screen publishes it and updates it as selection and navigation change.
- **Suggested prompts** come from the screen id and the pinned item types.
- **"Ask about this"** on every card, list row and chart point. Web: context menu + keyboard shortcut. Mobile: long-press **and** an accessibility action / "…" menu, so it never depends on a gesture.
- **Accessibility:** the pane/sheet has an accessible name and a close button; full-height mobile sheet is modal and traps focus; closing returns focus to the invoking element; new answers are announced.
- **API dependency:** `/api/ai/ask` accepts an `AskContext` and resolves it server-side (the endpoint exists from the Avalonia work; context resolution is the addition).
- **Resolved values are server-added prompt content.** Redaction in the client cannot reach them. Server-side PII tokenization covers them before the model provider ([Anonymize engine integration](2026-12-17-anonymize-engine-integration.md) section 6, AB#1125). Until it ships, resolved values reach the provider as they are; AB#1128 decides whether R3 waits for it.

## 7. Consequences of leaving Avalonia

| Avalonia-era item | Status under Plan R |
|---|---|
| `Anonymize.Engine.*` client-side statement redaction (Plan A §1.5, Phase 4b) | **Breaks on the client.** The engine is a `net11.0` .NET library with native PDF and OCR code (in-process by default, with an optional sidecar, a CLI and a hosted HTTP API), so it can't run in a browser or on a phone. The "original never leaves the device" guarantee is lost. Resolved in §9 Q1: redaction moves to the server. |
| MSAL.NET + WAM broker | Replaced by `@azure/msal-browser` (web, unchanged) and `expo-auth-session` (mobile). |
| Installer, signing, log-purge scheduler, file logs (Plan A §6.7, §8.10 file-log rules) | Dropped (no desktop binary). Browser/telemetry privacy rules still apply. |
| Observability privacy (Plan A §8.10 field policy, breadcrumb scrubbing, trace-tag allowlist) | **Kept.** It becomes a shared redacting `Logger` seam in `@raj/core`, with Sentry `beforeSend` / `beforeBreadcrumb` hooks per app. |
| `GET /api/version` handshake | Kept for mobile (store builds lag the API). Optional for web. |
| Deep-link route parity (Plan A §6.3) | Kept: web routes are canonical; mobile mirrors a subset. |

## 8. API dependencies (re-scoped under AB#670 or its successor)

| Dependency | Needed by |
|---|---|
| Assets CRUD (AB#672) | R4 |
| `/api/ai/ask` accepts `AskContext` ids and resolves context server-side; returns typed mentions | R3 |
| `GET /api/version` (AB#671) | R5 |
| Receipt upload + extraction + transaction match | R5b |
| Device registration + notification fan-out | R5b |
| Statement upload with server-side redaction (§9 Q1; [Anonymize engine integration](2026-12-17-anonymize-engine-integration.md), AB#1124) | R4 statement uploads |
| Server-side PII tokenization of AI prompts, including resolved `AskContext` values ([Anonymize engine integration](2026-12-17-anonymize-engine-integration.md) section 6, AB#1125) | R3 (sequencing open in AB#1128) |

## 9. Open questions

1. **Statement redaction without a desktop client. Answered 2026-12-18 (owner decision): (a), server-side**, rather than browser-side redaction or deferral. Call the hosted engine synchronously over HTTPS, not through a queued job. The original is staged temporarily: the spool is normally cleared when the request ends, but a crash can leave files until a startup sweep or replica replacement. Refuse zero-redaction results. Use both disclosures in [Anonymize engine integration](2026-12-17-anonymize-engine-integration.md) §5.4: we process the original on our servers and save only the redacted copy, which may still contain personal information.
2. **iOS build runner.** Linux CI does not cover iOS builds. iOS builds need macOS: a self-hosted Mac runner, or EAS Build (a hosted service). **Needs an owner decision. Do not default to EAS.**
3. **React 19 upgrade blast radius.** Audit Radix, react-hook-form, react-helmet-async (replace with React 19 metadata support), react-day-picker and vaul before R1.
4. **Receipt data-handling policy** (retention, extraction provider, PII) before R5b.
5. **Push provider** (Notification Hubs vs. Expo push) and store accounts (Apple org enrollment, organization Play account).
6. **PWA install for desktop users:** in scope after web GA, or not?

## 10. Acceptance criteria (Plan R through R3)

- [ ] [ADR 0005](../adr/0005-shared-packages-and-expo-mobile.md) merged.
- [ ] npm workspace builds, lints, typechecks and tests from the root on GitHub-hosted Linux.
- [ ] Web on React 19 with all existing tests green.
- [ ] `@raj/api`, `@raj/core`, `@raj/i18n` and `@raj/tokens` published inside the workspace; the web app consumes them; guardrails §4.1–§4.3 fail CI on violation.
- [ ] Coverage ≥ 90 % on `@raj/api` and `@raj/core`, tested in a non-DOM environment.
- [ ] In-context Ask live on Dashboard, Assets and Contacts; ids-only request verified by a contract test; unauthorized and mixed-scope context ids proven not to reach the model or returned mentions (API integration tests); axe + keyboard pass.
- [ ] Owner approval of residual provider exposure is recorded and required notice and consent are implemented, explicitly covering unredacted resolved values if R3 ships before AB#1138 (R3 provider disclosure exit).
- [ ] AB#1128 sequencing decision recorded; if R3 waits for AB#1138, its provider-bound redaction tests pass.

## 11. References

- [ADR 0004](../adr/0004-stay-on-react-archive-avalonia.md): stay on React, archive Avalonia
- [Plan A (superseded)](2026-05-11-avalonia-replacement-plan-a.md): §8.10 observability privacy
- [Anonymize engine integration (server-side)](2026-12-17-anonymize-engine-integration.md): answer to §9 Q1, AB#1124 and AB#1125
- Tag `archive/avalonia-mobile-plan-2026-12`: Plan A v10 draft, §6.8 mobile guardrails and §7 Phase 10 mobile scope
- Prototype: `jamesconsultingllc/raj-financial-mobile`, branch `feature/ask-sheet` (commit `7d5a274`), `expo/lib/ask.ts` and `expo/components/ask/`
- [AGENTS.md](../../AGENTS.md)
