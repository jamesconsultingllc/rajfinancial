---
applyTo: "src/Client/**"
---

# Client-Side Instructions

- Read the applicable subproject `AGENTS.md` and the shared root `AGENTS.md`.
- The React/TypeScript/Vite SPA in `src/Client` is the [only supported client](../../docs/TEAM.md#project-profile). Follow its existing patterns in `src/Client/src`.
- Meet WCAG 2.2 AA, support keyboard and screen-reader use, preserve visible focus, and use the established RAJ Financial design system.
- Externalize user-facing text and format dates, numbers, and currency with locale-aware APIs. Do not invent a translation framework where one is not configured.
- Keep server authorization authoritative. Never rely on hidden UI as access control or expose sensitive financial data in markup, logs, or diagnostics.
- Add focused tests in the existing client test layer, and run `cd src/Client; npm test` and `npm run lint`.
