# ADR 0005 — Share TypeScript packages, not UI, with an Expo mobile companion

- **Status:** Proposed
- **Date:** Pending acceptance
- **Deciders:** Pending owner approval
- **Related:**
  - [ADR 0004 — Stay on the React SPA; archive the Avalonia client](0004-stay-on-react-archive-avalonia.md)
  - [Plan R — React web and React Native mobile on shared packages](../plans/2026-12-18-react-web-mobile-shared-packages-plan.md)
  - [AB#1161 — Plan R R0 decision record](https://dev.azure.com/jamesconsulting/RAJ%20Financial%20Planner/_workitems/edit/1161)

## Context

The React SPA in `src/Client` is the only supported client today. Avalonia remains
archived under ADR 0004. A phone companion needs the same financial rules, API
contracts and translations as the web app, but a dense desktop dashboard and a
touch-first phone screen need different layouts, navigation and accessibility controls.

ADR 0004 settled web versus Avalonia, and this ADR neither reopens that decision nor
reinstates Avalonia. The proposed post-web-GA companion is additive: it knowingly adds
a second UI codebase, which ADR 0004 named as a cost of two clients. Sharing logic
instead of UI, and the web GA gate, limit that cost. Whether to amend ADR 0004's "only
client" wording is decided when this ADR is accepted.

## Decision

Use one npm workspace rooted at the repository. Keep the Vite SPA in `src/Client`,
extract `packages/*` for the web app first, and add `src/Mobile` only after web
general availability (GA). These are planned changes, not capabilities shipped by R0.

| Package | Shared responsibility | Supplied by each app |
|---|---|---|
| `@raj/api` | Generated MemoryPack DTOs from `src/Shared`, transport, services, schemas and query hooks | `TokenProvider`, base URL and optional `fetch` |
| `@raj/core` | Domain rules, validation, formatters and headless Ask state | Clock, redacting logger and navigation |
| `@raj/i18n` | Locale resources and i18next initialization | Language detection |
| `@raj/tokens` | Design values, TypeScript constants and Tailwind/NativeWind presets | None; each app consumes the presets |

### Package boundaries

Enforce [Plan R §4](../plans/2026-12-18-react-web-mobile-shared-packages-plan.md#4-shareability-guardrails-enforced)
as the packages are extracted:

- Reject platform imports, Node built-ins and direct environment reads in CI. Apps
  inject configuration and platform services; packages never import either app.
- Compile with `lib: ["ES2023"]` and `types: []`, without ambient DOM or Node types.
  Declare only the portable globals listed in §4 in `packages/platform-globals.d.ts`.
  CI must verify that fixtures using `window`, `process` or `Buffer` fail type checking.
- Hoist one copy of React. Upgrade web to React 19 in R1, and declare React as a peer
  dependency in packages that export hooks. React Native expects a matching React version,
  so R5.0 re-aligns the pin with the Expo SDK chosen then.
- Share styling only through tokens, never class strings, components or screens.
  Run colocated Vitest tests without a DOM and require at least 90% coverage for
  `@raj/api` and `@raj/core`.
- Every data screen supplies Ask context. Send identifiers, scope and date range,
  not financial values. The API checks access before resolving references; forbidden
  items must reach neither the model nor returned mentions, and a forbidden id must get
  the same result as an unknown id ([ADR 0001](0001-idor-returns-404.md)).

### Platform ownership

Keep shadcn/Radix, Tailwind, routing and browser MSAL in the SPA. Use Expo with
React Native for the proposed iOS and Android companion so it can consume the same
TypeScript packages while using native controls. The mobile prototype is a reference
for Ask interactions and store logic only; do not copy its screens, configuration or
lockfile.

Each app owns its UI and localizes labels, errors and formatting. Both apps must meet
WCAG 2.2 AA. On the web that includes keyboard access; on mobile it includes text
scaling, VoiceOver, TalkBack and alternatives to gesture-only actions.

Mobile owns Entra External ID sign-in via the system browser with PKCE
(`expo-auth-session`). Persist tokens only in `expo-secure-store`. Keep secrets,
personal data and financial values out of logs and push payloads. Push carries only
an event type and a deep link; opening a link never grants access.

## Alternatives considered

- **One universal UI kit.** Replacing the web's accessible Radix controls and dense
  layouts would cost more than sharing components that still need platform adaptations.
- **Separate implementations of all client logic.** Independent API clients, validation
  and translations would drift as financial features evolve.
- **A progressive web app instead of a native companion.** Plan R keeps each app's UI
  native to its platform, and the mobile scope relies on native sign-in, secure token
  storage and receipt capture. A PWA install stays a later option for desktop users
  (Plan R §9 Q6).

## Consequences

- The web app can validate each extraction before mobile depends on it. This requires
  retargeting the DTO generator output (`MemoryPackGenerator_TypeScriptOutputDirectory`
  in `src/Shared/RajFinancial.Shared.csproj`) to `packages/api/src/generated/memorypack`,
  coordinating React upgrades and extending CI.
- Both apps need their own UI tests and accessibility checks. A shared package passing
  in Node does not prove that it works on a phone.
- The shared Tailwind/NativeWind preset must work in both toolchains. A new Tailwind
  major version on the web may break it, so validate NativeWind compatibility before
  moving the web to one, and treat that upgrade as a separate decision.
- Before building the mobile shell, R5.0 must verify the portable globals and MemoryPack
  round trips on Hermes on both platforms, including `TextDecoder` with `utf-16` and
  `fatal` decoding, which the generated `MemoryPackReader.ts` uses (today in
  `src/Client/src/generated/memorypack/`). It must also confirm that the NativeWind
  release supports the web's Tailwind major version (`tailwindcss` ^3.4 today), and
  verify native sign-in and secure storage, screen reader flows, app size and cold
  start. Record the go/no-go in a separate ADR. This proposal does not select a build
  host, push provider or receipt retention policy.
- Merging this document does not accept the decision. Acceptance is a separate owner
  decision, recorded by changing Status, Date and Deciders. Plan R's later phases (R1
  onward) build on this proposal, so until it is accepted that work rests on a Proposed
  decision, and the owner decides whether to amend it or gate those phases on acceptance.
