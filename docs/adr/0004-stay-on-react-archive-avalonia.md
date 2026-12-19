# ADR 0004 — Stay on the React SPA; archive the Avalonia client

- **Status:** Accepted
- **Date:** 2026-12-18
- **Deciders:** Rudy James Jr
- **Related:**
  - Plan (superseded): [`docs/plans/2026-05-11-avalonia-replacement-plan-a.md`](../plans/2026-05-11-avalonia-replacement-plan-a.md)
  - Plan (superseded): [`docs/plans/2026-05-25-avalonia-ai-ask-vertical.md`](../plans/2026-05-25-avalonia-ai-ask-vertical.md)
  - Archive tags: `archive/avalonia-2026-12`, `archive/avalonia-mobile-plan-2026-12`

## Context

Plan A (v9, 2026-05-13) chose to replace the React + Vite SPA in `src/Client` with an
Avalonia / .NET 10 desktop client. Phase 1a (walking skeleton, Entra MSAL sign-in,
`/auth/me` round-trip), the AI Ask vertical, and a restyle to the web design system were
built in `src/Client.App` and `src/Client.Core`, with unit tests in
`tests/Client.Core.Tests`.

Running two clients side by side doubles the UI work for every feature, and the reviews
of the replacement plans flagged schedule, accessibility, and multi-target packaging risk
for a single owner. The owner has decided to keep React as the only client.

## Decision

The React SPA in `src/Client` stays the only client. The Avalonia client is removed
from `develop` and kept in Git history under annotated tags:

| Tag | Points at | Contains |
|---|---|---|
| `archive/avalonia-2026-12` | `09fd1a1` (tip of `feature/desktop-app-styling`) | `Client.App`, `Client.Core`, `Client.Core.Tests`, the restyle, and the `ClientLayeringTests` architecture test |
| `archive/avalonia-mobile-plan-2026-12` | `3bbfdf9` | Plan A v10 draft (post-GA mobile companion phase), never merged |

Server-side work done for the Avalonia client stays, because the React client can use it
too: `src/Api` (including `POST /api/ai/ask`) and the `src/Shared` contracts are not
changed by this decision.

## Alternatives considered

- **Keep the projects in `develop` but out of the build.** Rejected: the code would rot
  without anything to catch it, and it would still show up in searches and reviews.
- **Keep a long-lived `avalonia` branch and merge `develop` into it.** Rejected: ongoing
  merge cost for a client nobody is building. A tag is enough to restore from.
- **Continue Plan A in parallel.** Rejected: see Context.

## Consequences

- One client to build, test, and make accessible.
- `RajFinancial.sln` no longer contains the Avalonia projects, so .NET builds and tests
  get smaller.
- To bring Avalonia back: revert the PR that removed it, or restore the folders from
  `archive/avalonia-2026-12`
  (`git checkout archive/avalonia-2026-12 -- src/Client.App src/Client.Core tests/Client.Core.Tests tests/Architecture.Tests/ClientLayeringTests.cs`),
  then re-add the projects to the solution and the `Client.Core` reference to
  `tests/Architecture.Tests`. Expect fixes wherever `src/Api` or `src/Shared` contracts
  have changed since the tag.
- The Avalonia plan docs stay in `docs/plans` as a record of the decision, marked
  superseded by this ADR.
