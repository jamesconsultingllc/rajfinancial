# Plan A — Avalonia Desktop Client (replacement)

**Status:** DRAFT SKELETON v9 — replacement-vs-companion strategic decision resolved by owner on 2026-05-13 (**replacement chosen**); §1.3, §1.2, §6.4, §11, §13 #1 updated accordingly. External package dependency tracked in §1.5: the `Anonymize.Engine.*` NuGet family ([jamesconsultingllc/anonymize](https://github.com/jamesconsultingllc/anonymize)) — license / architecture / API / feed all locked (Apache-2.0, `net8.0;net10.0`, NDJSON sidecar, nuget.org); **consuming phase = Phase 4 statement uploads on Assets screens** (owner-decided 2026-05-13); only engine `v1.0.0` release ETA remains.
**Date:** 2026-05-13 (v9 revision — replacement decision recorded; `Anonymize.Engine.*` dependency resolved-pending-release; consuming phase = Phase 4; §13 stakeholder list now 4 items, not 5)
**Owner:** _TBD (named owner required before approval)_
**Reviewers:** Claude, GPT-5.5 (joint v0 → rejected predecessor; v1 → 10-item list; v2 → 18-item list; v3 → 11-item list; v4 → 8-item must-fix; v5 → 3-item must-fix; v6 → 1-item must-fix; v7 → APPROVE AS DRAFT SKELETON; v8 → ADO IDs filed; **v9 records replacement decision + `anonymize` NuGet blocker**)

### v8 → v9 change-log

1. **Strategic premise resolved (§1.3).** Owner decided **replacement** on 2026-05-13. The 1-pager that v7→v8 listed as a stakeholder blocker is no longer needed — the data-gathering exercise was an input to *make* the decision, and the decision is now made. SPA retirement timeline now becomes a Phase-5+ deliverable (was "indefinite parallel-run").
2. **§1.2 scope row** rewritten to drop "decision pending."
3. **§6.4 ADR 0004** still required, but now ratifies replacement (not "leading candidate is companion").
4. **§11 risk row** rewritten: the unresolved-strategic-premise risk is closed; replaced with "SPA retirement timeline slip" (Phase-5+ scope risk).
5. **§13 #1 RESOLVED.** Remaining stakeholder items drop from 5 to 4 (named owner, ADR 0004, counsel sign-off, Phase-0 calendar dates).
6. **New §1.5 "External package dependencies"** added: tracks the **`Anonymize.Engine.Client`** + 4 **`Anonymize.Engine.Runtime.{rid}`** NuGets (repo [jamesconsultingllc/anonymize](https://github.com/jamesconsultingllc/anonymize), rename in progress from `pdf-anonymize`). Per the anonymize repo's own plan dated 2026-05-13: engine **relicensed Apache-2.0** (was AGPL-3.0, sole-author = clean unilateral relicense), targets `net8.0;net10.0`, published to **nuget.org public**, NDJSON-over-PyInstaller-sidecar architecture with typed C# `IAnonymizeEngine` interface. License/architecture/API/feed all **locked**; remaining gate is engine `v1.0.0` release ETA. §11 risk row added (Med/Med — downgraded from initial High/High once the anonymize plan resolved most TBDs). §13 #18 captures the 5 remaining stakeholder gates (ETA, consuming-phase, protocol negotiation, Ollama deconfliction, installer-size budget).
7. **§13 #13 license question simplified.** The AGPL subprocess-isolation analysis is dropped (engine is now Apache-2.0). Counsel sign-off on the Avalonia binary's overall posture still required, but the question is materially easier.
8. **Plan-side scrub of `asset-service.ts` references:** §1.4 / §6.2 / §7 reworded — the SPA's mock asset-service is being discarded along with the SPA, so there is no carryover; AB#672 still required for Phase 4 regardless.
9. **Consuming-phase locked: Phase 4 statement uploads (owner-decided 2026-05-13).** §1.5 expanded with Phase 4 consuming-surface details (original-never-leaves-device redaction guarantee, failure modes, API-contract implications). §7 Phase 4 split into 4a (asset CRUD shell, no engine dependency) + 4b (statement upload with client-side redaction, gated on engine release). §7 Phase 7 packaging notes updated to reflect NuGet-based sidecar distribution (no more manual `pdf-anonymize` bundle fetching; AGPL signing carve-out dropped since engine is Apache-2.0). §11 risk row updated to gate Phase 4b only, not Phase 4 as a whole. §13 #18 marks "consuming phase" gate RESOLVED; remaining gates are engine release ETA + protocol negotiation + Ollama + installer-size + server-side `Statement-Redacted` contract.

### v5 → v6 status table (added in v7 per the v3→v4 / v4→v5 pattern)

| # | v6 item | v6 status | Where |
|---|---|---|---|
| 1 | Header line 6 honest + v4→v5 status table | ✅ Resolved (v4→v5 table landed; header sentence was the v6 lone holdout, fixed in v7) | header, §0 |
| 2 | §6.3 ID-route stragglers removed | ✅ Resolved | §6.3, §11 |
| 3 | §3.8 multi-project `dotnet test` / `dotnet format` syntax | ✅ Resolved | §3.8 |

### v6 → v7 change-log (what changed since v6)

1. **v5→v6 status table added** (above) — mirrors the v3→v4 and v4→v5 tables for revision-history consistency. Both v6 substantive fixes (#2, #3) shipped clean in v6; the lone v6 partial was #1, where header line 6 referenced a "v5→v6 status table" that did not yet exist. v7 adds the table and rewrites the header sentence to point at the table that now exists. Closes the v3→v7 sequence of "honest revision history" tables.
2. **Header line 6 rewritten** to point at the actual artifact: the v5→v6 status table plus the v6→v7 change-log. No claim outruns evidence.

### v4 → v5 status table (mirrors the v3→v4 table; v5 items audited honestly)

| # | v5 item | v5 status | Where |
|---|---|---|---|
| 1 | Header overclaim corrected + status table | 🟡 v5 partial (status table landed, but the header sentence itself still claimed "applies all 8" — fixed in v6) | header line 6 |
| 2 | §6.7 stderr → in-app toast | ✅ Resolved | §6.7 |
| 3 | Phase 1b per-slice a11y drops Orca | ✅ Resolved | Phase 1b |
| 4 | `/assets/:id` route coherence | 🟡 v5 partial (intent text + test scenarios clean; one `/assets/123` example + one `AssetId` validator rule still leaked — fixed in v6) | §6.3 |
| 5 | §11 risk row "API dependency slip" cleaned | ✅ Resolved | §11 |
| 6 | Phase 1a vs §9 E2E timing reconciled | ✅ Resolved | §7, §9 |
| 7 | AppImage purge gap acknowledged | ✅ Resolved | §8.10 |
| 8 | §3.8 pre-commit gate reconciled + bash fixed | 🟡 v5 partial (Path A/B split clean; multi-project `dotnet test` / `dotnet format` syntax invalid — split into per-project invocations in v6) | §3.8 |

### v5 → v6 change-log (what changed since v5)

1. **Header overclaim closed.** v5's line-6 sentence "applies all 8" contradicted v5's own honest status table. v6 fixes the sentence to match the table pattern; both this v5→v6 entry and the v4→v5 table above are explicit about which items v5 actually shipped clean vs partial.
2. **§6.3 ID-route stragglers removed.** The `/assets/123` example in the technical-approach section is now non-ID (`rajfinancial://assets`); the deep-link validator's `AssetId` allowlist rule is dropped — validating an ID-typed parameter on a route table that doesn't expose IDs was incoherent. Validator now only enforces "route ∈ `ClientUrls.KnownRoutes`" + structural URI hygiene.
3. **§3.8 command syntax fixed.** `dotnet test` and `dotnet format` accept only one project/solution argument; v5's space-separated multi-arg invocations would have failed. v6 splits Path A into per-project test runs and per-project format checks. Optional `dotnet sln filter` consolidation noted as a future cleanup but not required.

### v3 → v4 status table (corrects the prior "all 11 applied" header overclaim)

| # | v3 item | v4 status | Where |
|---|---|---|---|
| 1 | ADO IDs marked `AB#TBD` | ✅ Resolved | §1.4 |
| 2 | Log purge install at install-time | 🟡 v4 partial (Win/macOS clean; Linux AppImage gap acknowledged in v5 — see §8.10 + §6.7) | §8.10, §6.7 |
| 3 | Linux on-demand propagation | 🟡 v4 partial (Phase 1b deliverables still had Orca — fixed in v5) | §3.5, §7, §12 |
| 4 | Stale locale TODOs deleted | ✅ Resolved | §3.6, §5, §13 #4 |
| 5 | Phase 2 AI Keys wording | ✅ Resolved | Phase 2 |
| 6 | `/assets/:id` route contradiction | 🟡 v4 partial (intent text + test scenarios still leaked ID-bearing URIs — fixed in v5) | §6.3 |
| 7 | Linux token-cache crypto | ✅ Resolved | §6.7 |
| 8 | xdg-mime in-app fallback | 🟡 v4 partial (main §6.3 fixed; §6.7 still said stderr — fixed in v5) | §6.3, §6.7 |
| 9 | §11 notarization risk row | ✅ Resolved | §11 |
| 10 | §4.3 spike status block | 🟡 v4 partial (relative `P0+wkN` markers, not calendar dates — held in v5 because Phase 0 hasn't started; calendar dates land when §13 #2 named owner + §1.3 1-pager unblock kick-off) | §4.3 |
| 11 | Three AGENTS-compliance sections | 🟡 v4 partial (§3.8 pre-commit bash broken + bypassed AGENTS.md gate — fully rewritten in v5; §3.9 + §3.10 clean) | §3.8, §3.9, §3.10 |

### v4 → v5 change-log (what changed since v4)

1. **Header overclaim corrected.** v4 said "all 11 applied"; reality was 5 clean + 6 partial. Status table above replaces the prior claim. Inline change-logs continue per revision, but each one calls out partials honestly.
2. **§6.7 Linux line 533 (stderr fallback):** replaced with in-app toast + Settings notification + telemetry event, matching §6.3 line 376. No more divergent fallback paths.
3. **Phase 1b deliverables:** dropped Orca from per-slice a11y smoke (was contradicting §3.5's tier-1-OSes-only decision). Per-slice = NVDA + VoiceOver only; Orca is a single Phase-7 smoke run.
4. **§6.3 route contradiction:** "share an asset detail by URL within the team" deleted from the intent text; remaining language consistent with §4.4 audit (no `/:id` deep-link surface in v1). Test scenarios in §6.3 already used non-ID URIs (v4 #6 work) — the intent paragraph was the lone holdout.
5. **§11 risk row "API dependency slip":** struck "File ADO Tasks in v3 commit" (v4 chose `AB#TBD`); removed `GET /api/ai/tools` from this row (BYOK-parked; doesn't belong on Plan A risk register).
6. **Phase 1a vs §9 E2E timing reconciled:** Phase 1a integrates the E2E harness + first launch-to-sign-in smoke (Phase 0 tooling decision wired in CI); Phase 1b is when E2E starts exercising real UI surface (ProfileTab interactions). §9 row "Per-slice E2E from Phase 1b" stays; Phase 1a gate language updated to say "harness wired, smoke green" not "first real E2E."
7. **AppImage purge gap acknowledged:** AppImage has no reliable post-install hook (it's a single executable file, no installer process). v5 documents the limitation explicitly in §8.10 — Linux purge runs only on app launch (in-process), so a user who downloads the AppImage but never opens it accumulates no logs (which is what we want), but a user who opens it once then never again accumulates logs until the 7-day in-process check runs. User-visible warning surfaced in `Settings → Security → Log retention (Linux)`. .deb/.rpm packaging — when Linux first-class follow-up activates per §6.7 — gains the proper systemd-user timer install hook.
8. **§3.8 pre-commit gate fully rewritten:** v4's gate bypassed AGENTS.md (omitted API tier + `func start`) and had broken `dotnet` invocations. v5 reconciles with AGENTS.md lines 1346-1381 rather than overriding: split into desktop-only-diff path (Client + Architecture + Headless, no `func start`) vs mixed/API-diff path (full AGENTS gate). Fixed `dotnet build` syntax; removed broken `--no-build` flags.
**Supersedes:** `2026-05-11-avalonia-native-implementation-plan-v0-archived.md`
**Companion docs (parked / separate):**
- `2026-05-11-byok-client-agent-parked.md` — BYOK design, parked
- Plan B (plugin platform) — not written; deferred indefinitely

### v3 → v4 change-log (what changed since v3)

1. **#1 ADO IDs:** v3 change-log entry corrected from "applied" to **"marked `AB#TBD` for user fill-in"**. The IDs are placeholders in §1.4 / §13 #17 awaiting user-driven filing (ADO MCP auth was not granted in v4 session). Backfill once filed.
2. **#2 Log purge install path:** moved from app first-run to **installer post-install hook** (§8.10). Closes the gap where a user who installed but never opened the app could accumulate install-time logs indefinitely.
3. **#3 Linux on-demand propagated** to remaining sections: §3.5 a11y matrix (Orca demoted from per-slice to Phase-7 smoke only), §7 Phase 1b gate ("Win + macOS" not "all three desktop OSes"), §12 acceptance criteria.
4. **#4 Stale locale TODOs deleted** in §3.6 and §5 — §4.4 audit resolved to `en` only; TODO markers removed.
5. **#5 Phase 2 AI Keys wording:** "AI Keys done in Phase 1" replaced with "AI Keys placeholder ships in Phase 1b; real implementation deferred to BYOK un-park."
6. **#6 §6.3 deep-link test scenarios** corrected — ID-bearing URIs (`rajfinancial://assets/123`) removed. SPA has no `/assets/:id` route; asset/contact detail is intra-app drill-down, not URL-addressable. Test scenarios now use only the 7 SPA-parity destinations from the §4.4 audit.
7. **#7 Linux token cache:** custom-crypto pretense (`/etc/machine-id`-derived KDF) dropped. v4 uses **libsecret when available (Secret Service API), plaintext file with `0600` permissions + clearly logged warning when not.** No security theater.
8. **#8 xdg-mime fallback** now surfaces as an **in-app toast + Settings notification**, not stderr. GUI users will see the registration-failure message.
9. **#9 §11 risk row** for embedded-binary notarization rejection reworded to credit v3's mitigation (all embedded binaries signed) — was leaving an implication of unmitigated risk.
10. **#10 §4.3 spike status block** updated to show in-progress / target-week status with named target weeks, not open checkboxes.
11. **#11 Three AGENTS-compliance sections added** (new §3.8 / §3.9 / §3.10): pre-commit local test gate, GitFlow target-branch policy, Copilot PR review loop.

### v2 → v3 change-log (retained from prior revision)

1. **§4.5 ADR:** "(chosen)" removed — Avalonia is candidate, not chosen, until ADR 0004 is written
2. **§13 #13 License:** reverted to TBD pending counsel — proprietary client + AGPL bundled tool both need counsel confirmation
3. **§1.4 + §13 #17:** ADO Task IDs marked _AB#TBD_ for user to fill on file (see v4 #1)
4. **§6.5 + §7:** `pdf-anonymize` re-sign path documented; binary IS signed by RAJ Financial Developer ID; AGPL substitution preserved via documented user re-sign instructions, not by shipping unsigned
5. **§6.5 packaging:** "PyInstaller recommended" replaced with Phase-0 packaging spike (PyInstaller onefile vs onedir vs Nuitka vs platform-native bundles)
6. **§6.5 copyleft:** rephrased — `pdf-anonymize` source itself is AGPL-3.0, with PyMuPDF as the underlying copyleft cause
7. **§6.5 source archive:** "GitHub availability satisfies offer" replaced with pinned source archive per release, hosted at stable URL, 3-year retention guarantee
8. **§6.5 + §8.10 observability privacy:** stderr sanitization, `{ProfileName}` reclassified as PII, Sentry breadcrumb scrubbing (`BeforeBreadcrumb`), trace-tag privacy rules, size-cap purge that works when app never re-launches
9. **§6.3 single-instance:** rewritten cross-platform — Win (named mutex), macOS (`NSApplicationDelegate.application(_:open:)`), Linux (D-Bus / xdg-portal)
10. **§9:** Avalonia.Headless-only removed from E2E options list — Phase 7 gates require real-OS E2E (Appium / FlaUI / WinAppDriver / Playwright .NET)
11. **Linux scope decision: on-demand v1.** Propagated to §7, §12, §13. New **§6.7 Linux first-class follow-up** catalogs deferred Linux work as if required, so upgrade path is ready
12. **§7 Phase 1a:** renamed "Walking Skeleton (technical foundation)" — AGENTS.md vertical-slice clock starts at Phase 1b (ProfileTab)
13. **§4.4 short audits:** four ≤2h audits resolved inline (route enumeration, validator-sharing, locale enumeration, macOS CI cost) — results replace TODOs in §6.3, §3.6, §8.4, §10
14. **§11 risk matrix:** four new rows (API dep slip, deep-link injection, supply-chain bundle hash, E2E coverage gap)
15. **§16 BYOK doc reconciled in same commit:** Plan A wins — AI Keys ships as placeholder, no `ILocalSecretStore` wiring. BYOK doc §7 updated accordingly.
16. **§7 Phase 1a crash-hook gate vs §8.10 consent:** reconciled via test-only consent override env var (`RAJ_CLIENT_CRASH_REPORT_FORCED=1`) for the Phase-1a gate; production stays default-off / first-run-consent
17. **§12 Client.App coverage:** held at 90% per AGENTS.md (no 80% waiver) — Avalonia.Headless integration tests carry the XAML coverage

---

## 0. Scope Reframe vs. v0

| Aspect | v0 (archived) | Plan A |
|---|---|---|
| Scope | Avalonia + plugin platform + BYOK agent bundled | **Avalonia desktop client.** Plugins parked. BYOK parked. **Replacement of the React SPA** (decision 2026-05-13; SPA retirement timeline = Phase-5+). |
| AOT | Native AOT pillar | **Self-contained .NET 10, single-file. No AOT.** |
| Plugin host | First-class via McMaster | **No plugin host in v1.** Single binary. |
| Premium features | Server-gated + client plugins | **Server-gated only.** Anything that must run on-device defers to future plan B. |
| Estimate | 10-12 weeks single owner | **9-12 months minimum** with small team (see §11) |
| Look-and-feel goal | "Pixel-perfect with screenshot gates" | **"Consistent brand identity"** — colors, type, density, dark/light. No pixel-parity. |
| BDD / testing | Mentioned, not mandated | **AGENTS.md mandate: Reqnroll feature files per slice, 90% coverage gate, headless XAML smoke** |
| Observability | "Optional v2" | **AGENTS.md mandate: born instrumented. Source-gen `[LoggerMessage]`, reserved EventId ranges, ActivitySource/Meter per module from Phase 1.** |
| Localization | "en only at v1" | **Preserve current i18n surface** — no locale regression. RTL ready. |
| Magic strings | Hardcoded URLs, paths, scopes | **Constants classes from Phase 1: `EntraConstants`, `ApiPaths`, `ClientUrls`, `ClientObservabilityDomains`** |

---

## 1. Goal & Non-Goals

### Goal

Deliver an Avalonia 11 (or 12 — see §4 audit) / .NET 10 desktop application that reaches **functional parity** with all authenticated SPA pages (Dashboard, Admin, Assets, Contacts, Settings), reuses `RajFinancial.Shared.csproj` MemoryPack DTOs as a direct `ProjectReference`, and meets AGENTS.md standards (BDD-first, born-instrumented, no magic strings, vertical-slice delivery, WCAG 2.1 AA).

Whether this desktop client **replaces** or **runs alongside** the React SPA is a pending strategic decision (see §1.3). The plan is designed for either outcome; the difference is only the SPA retirement timeline in §6.6.

### Non-goals (client-driven)

- Browser / WASM target (deferred indefinitely)
- Mobile (iOS/Android — deferred)
- Offline / local-first sync
- **API changes driven by this client** — the client adapts to existing contracts. (Note: three new API endpoints are required as unblocking dependencies; see §1.4.)
- Plugin platform (deferred to future plan B)
- BYOK agent (parked)
- Local AI processing surface beyond what the React SPA already does (deferred to future plan)
- Pixel-perfect parity with React SPA

### 1.3 Strategic premise — replacement (decided 2026-05-13)

**Decision recorded:** The Avalonia desktop client **replaces** the React SPA. Both ship in parallel during the migration; the SPA is retired once Plan A reaches GA and the ≥6-month parallel-run window (§6.6) closes successfully. SPA-retirement scheduling is a Phase-5+ deliverable, not part of this plan.

Rationale captured in ADR 0004 (§6.4). The 1-pager that v7→v8 listed as pending is no longer required — the data-gathering exercise was an input to *make* this decision, and the decision is now made. Risk of "wrong call" is bounded by the parallel-run window: if the desktop client fails to reach GA quality, the SPA is still running and is the rollback path.

This does not change Phase 0–4 phasing or acceptance criteria. It only resolves what comes after Phase 4 GA.

### 1.4 API dependencies (not API changes)

The client does not drive API design. However, three server-side additions are required before specific phases can complete:

| Endpoint | Required by | Status |
|---|---|---|
| `GET /api/version` | §8.9 DTO version handshake | **AB#671** (child of parent Feature **AB#670**). 1-day server change. Returns `{ apiVersion, minClientVersion, dtoSchemaHash }`. |
| Assets CRUD API | Phase 4 | **AB#672** (child of parent Feature **AB#670**). Confirm ETA before Phase 4 starts. Required for the assets UI to load real data instead of stubs. |
| `GET /api/ai/tools` | BYOK un-park (not this plan) | **AB#673** (child of parent Feature **AB#670**). 1-day server change; file-now-execute-on-BYOK-un-park. |

Parent Feature **AB#670** — "Avalonia Desktop Client — API Dependencies" — tracks all three. Filed 2026-05-12.

These are tracked here because they affect plan sequencing but are owned by the API track. The "no API changes" non-goal means the client does not dictate endpoint design — it doesn't mean these endpoints already exist.

### 1.5 External package dependencies

Beyond the server-side API additions in §1.4, Plan A consumes a first-party SDK authored outside this repo:

| Packages | Source repo | Consumed by | Required by | Status |
|---|---|---|---|---|
| **`Anonymize.Engine.Client`** (pure-managed C# wrapper, multi-targets `net8.0;net10.0`) + **`Anonymize.Engine.Runtime.{rid}`** × 4 (RID-specific NuGets carrying the PyInstaller sidecar + bundled Tesseract, one per `osx-arm64` / `osx-x64` / `win-x64` / `linux-x64`) | [jamesconsultingllc/anonymize](https://github.com/jamesconsultingllc/anonymize) (Python engine + .NET SDK in the same monorepo; rename from `pdf-anonymize` in progress) | This repo's Avalonia client (third-party consumer pattern — same path the owner's sister "Anonymize Desktop" app takes; "eat our own dogfood" called out in the anonymize plan §H) | **Phase 4 — statement uploads on Assets screens** (owner-decided 2026-05-13). User uploads brokerage / bank / lender PDF/CSV/XLSX statements during Phase 4 asset entry; the client runs each file through `Anonymize.Engine.Client` to **redact PII before upload** so what hits the server is scrubbed. Share-with-Advisor exports (Phase 5+) and AI Ask redact-before-send (separate AI track) are explicit non-goals for Plan A v1 unless requirements expand. | **PENDING — engine not yet released; NuGets not yet published.** Architecture, license, public API, and consuming phase are all **locked**. Remaining gate: engine `v1.0.0` release tag → `nuget-runtime-publish.yml` workflow → 5 NuGets on nuget.org. Phase 4 cannot start its statement-upload surface until the packages ship; rest of Phase 4 (asset CRUD shell, no-upload data entry) is unblocked. Parent Feature **AB#TBD** to file once a release ETA exists. |

**Resolved (per `~/repos/anonymize` plan dated 2026-05-13):**

| Item | Resolution |
|---|---|
| License | **Apache-2.0** (relicensed from AGPL-3.0; sole-author = clean unilateral relicense; old AGPL releases remain AGPL forever but all new releases `v0.x+1` onward are Apache-2.0). Apache patent grant is meaningful for a redaction/security tool. Closes the AGPL-vs-closed-source-Avalonia incompatibility concern outright. |
| Target frameworks | `net8.0` + `net10.0` ✓ (matches Plan A's net10.0 baseline) |
| NuGet feed | **nuget.org public** (Apache-2.0, open-core model) |
| Public API shape | C# `IAnonymizeEngine` interface with `IAsyncEnumerable<EngineEvent>` streaming (`Start/Page/Progress/Rule/Done/Error` typed records), `IAsyncDisposable`, `CancellationToken` honored (SIGTERM → SIGKILL grace period). Engine spawned as PyInstaller sidecar; NDJSON over stdout is the versioned wire protocol (`docs/engine-protocol-v1.schema.json`). No HTTP server, no IPC complexity. |
| Sidecar binary distribution | RID-specific NuGets carry prebuilt sidecar binaries at `runtimes/<rid>/native/`. Consumer csproj conditionally references RIDs it ships. Same release tag drives Client + all 4 Runtime NuGets. |
| Tesseract bundling | Bundled in each Runtime NuGet (Apache-2.0, ~50 MB). Avalonia client's "bundled Tesseract" toggle defaults ON; system-Tesseract opt-in is a feature of the sister Anonymize Desktop app, not required for Plan A. |
| Cross-consumer compatibility | Plan declares rajfinancial as a target consumer ("any .NET app... can use the engine by adding two NuGet refs"). Same NuGets, same NDJSON protocol, same versioning promise. |

**Phase 4 consuming-surface (decided 2026-05-13):**

- **What:** statement-upload flow on Assets screens. User picks a file (PDF / CSV / XLSX) for a brokerage / bank / lender account; client invokes `AnonymizeEngine.Auto()` → `IAnonymizeEngine.RunAsync(input, options, ct)`; streams `IAsyncEnumerable<EngineEvent>` to drive a progress UI; uploads the **redacted artifact** (not the original) to the API.
- **Original-never-leaves-device guarantee:** the un-redacted source file is read once, redacted client-side, and discarded. Only the redacted bytes traverse the network. This becomes a documented privacy claim in §8.10 / privacy policy.
- **API contract change implied:** the asset-statement upload endpoint accepts redacted artifacts only; server-side re-redaction is not required (saves an Azure Functions cold-start tax) but server should still validate that uploaded content is what we expect (extension allow-list, magic-byte sniff, size cap).
- **Failure modes to design for:**
  - Engine not installed / NuGet missing on this RID → fail-fast with localized "Statement upload unavailable on {rid}; install the {rid}-flavored build" and let user enter asset manually.
  - Engine crashes / sidecar exits non-zero mid-stream → cancel upload, show error, never fall back to "well, upload the original anyway" (that would defeat the entire feature).
  - User cancels → SIGTERM → SIGKILL grace per `IAnonymizeEngine.IAsyncDisposable`.
- **§7 sequencing impact:** Phase 4 splits cleanly. Phase 4a = asset CRUD shell + no-upload entry path (does **not** depend on the anonymizer). Phase 4b = statement upload UX (depends on `Anonymize.Engine.*` v1.0.0 NuGets on nuget.org). 4a can start the moment Phase 3 lands; 4b waits on the engine release tag.

**Remaining open questions (now narrowed):**

1. **Protocol-version negotiation strategy in our client.** `Anonymize.Engine.Client` exposes `GetProtocolVersionAsync` and throws `IncompatibleProtocolException` if engine is too old/new. Mirror the §8.9 DTO-version-handshake pattern: min/max protocol version pinned per Avalonia client release, fail-fast on mismatch with a localized error.
2. **Ollama optional-AI surface.** The anonymize engine has an optional `--ollama-model` layer for context-dependent PII; it's external (user installs Ollama themselves). Plan A's AI Ask feature also has an opinion on local-LLM use (see §8 BYOK-parked notes). **Do not double-up** — pick one local-LLM story for the Avalonia client or the user will be configuring two model paths in Settings. Phase 4b can punt this (use engine without `--ollama-model`, deterministic-rules-only) and revisit when AI Ask unparks.
3. **Distribution-size budget impact.** Each Runtime NuGet is ~50 MB (sidecar + Tesseract). Plan A §6.7 / §10 installer-size targets must absorb this for the RIDs we ship (~50 MB on Win+macOS tier-1, +50 MB on Linux if we bundle there).
4. **ETA for engine `v1.0.0`.** Gates Phase 4b only. Track separately from AB#670 (API track) because ownership is the same person but cadence is different.
5. **Server-side acceptance contract.** Does the API need a `Statement-Redacted: true` header / metadata field so logging / audit can flag "this artifact arrived already-redacted"? Likely yes for §8.10 audit posture. Affects §1.4 (new API addition) — file as a child Task of AB#670 once Phase 4b is scheduled.

**Why this stays a blocker (even with architecture+license+phase resolved):** the Avalonia client cannot ship the statement-upload UI in Phase 4b until `Anonymize.Engine.Client` is on nuget.org with a stable `1.x` line. Phase 4a (asset CRUD without upload) is unaffected. The §8.10 log-field/scrub-helper redaction (text-only, no document parsing) is unaffected and remains the only client-side redaction code path in 4a.



---

## 2. Why Avalonia

- Single Avalonia 11/12 + .NET 10 codebase for Win/macOS/Linux desktop targets
- Direct `ProjectReference` to `RajFinancial.Shared.csproj` — **AUDITED CLEAN (Phase 0, 2026-05-11):** only depends on `MemoryPack 1.21.4`, targets `net9.0;net10.0`, no server-only transitive deps. The "kills `gen:dtos` codegen" win is real.
- `CommunityToolkit.Mvvm` source-generated `[ObservableProperty]` / `[RelayCommand]`
- `Microsoft.Extensions.DependencyInjection` matches server-side conventions in `src/Api`
- `Microsoft.Extensions.Logging` source-gen `[LoggerMessage]` is the same pattern AGENTS.md mandates server-side — direct compatibility

**Alternatives rejected:** WPF (Windows-only), MAUI (immature desktop on macOS/Linux), Electron (200MB + forfeits MemoryPack-direct), Uno Platform (tighter MVVM in Avalonia, simpler XAML). **TODO (ADR):** record in `docs/adr/0004-client-framework-choice.md` with a Keep-SPA / Electron / Tauri / Avalonia comparison; ratifies replacement decision (§1.3).

---

## 3. AGENTS.md Compliance — Non-Negotiables

Plan A is bound by repo-wide standards from `AGENTS.md`. Each must be wired from Phase 1, not deferred.

### 3.1 BDD-first (NO CODE WITHOUT TESTS FIRST)

- Every vertical slice has Gherkin `.feature` files **before** implementation.
- Acceptance scenarios per slice in `tests/Client.Tests.Bdd/Features/`.
- **TODO:** confirm Reqnroll for client UI/VM tests (server uses Reqnroll). Alternative: Cucumber for .NET via SpecFlow successors. Decide in Phase 0.
- xUnit + Avalonia.Headless.XUnit for ViewModel + view-interaction unit tests.
- NetArchTest in `Architecture.Tests` to forbid Avalonia refs from `Client.Core`.

### 3.2 Born-instrumented (observability from day one)

- Source-gen `[LoggerMessage]` partial methods on partial classes. CA1848 + CA1873 enforced. No `ILogger.LogInformation(...)` calls.
- Reserved EventId ranges for `RajFinancial.Client.*` registered in `ObservabilityDomains`:
  - **TODO:** allocate ranges. Suggested: `30000-39999` for `Client.Core.*`, `40000-49999` for `Client.App.*`. Confirm against existing API allocations.
- `ActivitySource` + `Meter` per module from Phase 1.
- Crash reporting strategy: base `Sentry` package + manual `AppDomain.UnhandledException` + `Dispatcher.UnhandledException` hooks (no `Sentry.Avalonia` package exists — Phase 0 audit). **TODO:** decide Sentry vs. existing OTel pipeline.

### 3.3 No magic strings

Constants classes defined in Phase 1:

```
Client.Core/
  Configuration/
    EntraConstants.cs           // tenant URLs, authority format, scopes, redirect URIs
    ApiPaths.cs                  // /api/auth/me, /api/assets, /api/contacts, ...
    ClientUrls.cs                // any client-only URLs (release notes, support, etc.)
    ClientObservabilityDomains.cs // EventId ranges, ActivitySource names, Meter names
    ClientCacheKeys.cs           // IDataCache key prefixes
```

No string literals in service code for URLs, paths, scopes, claim names, or telemetry identifiers.

### 3.4 Vertical-slice delivery (UI → DB)

Each phase ships **one full vertical** end-to-end. Phase 1 is **NOT "build all infra first."** Phase 1 is "Settings/ProfileTab vertical slice ships, with all foundational infra it requires." Subsequent slices reuse infra without re-doing it. Aligns with AGENTS.md vertical-slice rule.

### 3.5 Accessibility (WCAG 2.1 AA)

- Every interactive element has `AutomationProperties` set.
- Keyboard navigation working before each slice merges.
- Screen reader matrix per phase:
  - **Per slice (Phases 1-6) — tier-1 OSes only:** NVDA (Win) + VoiceOver (macOS) smoke test
  - **Phase 7 hardening only:** Orca (Linux on-demand v1, §6.7) single smoke run; JAWS (Win — enterprise, commercial license required) full sweep. Both are expensive to run per-slice. JAWS defects trace back to NVDA parity gaps found earlier.
- Contrast audit equivalent to axe — color tokens vetted against WCAG AA at design-token port time.
- Charts (LiveChartsCore Skia-rendered) have known a11y-tree gaps — data-table fallback per chart required before Phase 5 merges.

### 3.6 Localization

- **No locale regression.** Per §4.4 audit (2026-05-12): SPA ships `en` only via `react-i18next` with three namespace files (`common.json`, `settings.json`, `assets.json`). Plan A v1 ships `en` only.
- RTL layout ready (Avalonia supports `FlowDirection`) — infrastructure in place, no actual RTL or non-`en` locale shipped in v1.
- ICU pluralization library: **TODO Phase 0** — evaluate `Microsoft.Extensions.Localization` + an ICU plug-in vs. `Avalonia.Localization`. (Locale enumeration question is resolved; only the i18n library decision remains.)

### 3.7 Script everything (Infrastructure & Environment)

- Entra app reg, redirect URIs, scopes scripted via **Microsoft Graph (`az rest` / `az ad app create`)** — not Bicep. Bicep manages Azure resources; Entra app registrations are Graph objects. Script path: `scripts/infra/entra-native-client-{dev,prod}.ps1`. Output: JSON manifest committed for review.
- Code-signing cert provisioning + Apple Developer enrollment **TODO Phase 0** documented as procurement runbook.
- Velopack feed setup scripted.

### 3.8 Pre-commit local test gate (AGENTS.md lines 1346-1381)

**This section reconciles with AGENTS.md's existing pre-commit gate; it does not override it.** AGENTS.md mandates unit + architecture + live-integration tier (Functions host via `func start` + `tests/IntegrationTests`) for every commit/merge touching API code. Plan A introduces desktop-only test projects — `tests/Client.Core.Tests`, `tests/Client.App.Tests`, `tests/Architecture.Tests` (client-side), `tests/Client.Tests.Bdd` — that don't need `func start` to run. The gate is **split by diff scope, not replaced wholesale.**

**Path A — desktop-only diff** (touches only `src/Client.App/**`, `src/Client.Core/**`, `tests/Client.*.Tests/**`, and not `src/Api/**`, `src/Shared/**`, or `tests/IntegrationTests/**`):

```bash
# ~5-10 min on a developer machine
dotnet build src/Client.App/RajFinancial.Client.App.csproj
dotnet build src/Client.Core/RajFinancial.Client.Core.csproj
dotnet build tests/Client.Core.Tests/Client.Core.Tests.csproj
dotnet build tests/Client.App.Tests/Client.App.Tests.csproj
dotnet build tests/Architecture.Tests/Architecture.Tests.csproj
dotnet build tests/Client.Tests.Bdd/Client.Tests.Bdd.csproj

dotnet test tests/Client.Core.Tests --no-build --nologo -v:q
dotnet test tests/Client.App.Tests --no-build --nologo -v:q   # Avalonia.Headless integration
dotnet test tests/Architecture.Tests --no-build --nologo -v:q  # NetArchTest: no Avalonia in Core
dotnet test tests/Client.Tests.Bdd --no-build --nologo -v:q    # Reqnroll desktop scenarios

dotnet format --verify-no-changes src/Client.App/RajFinancial.Client.App.csproj
dotnet format --verify-no-changes src/Client.Core/RajFinancial.Client.Core.csproj
# Roslyn analyzers (CA1848, CA1873, IDE0060, …) run as part of dotnet build via .editorconfig
# Future cleanup: a `dotnet sln` filter (e.g. `RajFinancial.Client.slnf`) can collapse the per-project
# build/test/format invocations above into a single `dotnet build|test|format <filter>.slnf` call.
```

`func start` is **not** required for Path A because no test in any of those projects calls `https://localhost:7071`. Avalonia.Headless tests render the view tree in-memory; Architecture tests are static-analysis only; BDD scenarios for desktop use the in-process HTTP mock from `tests/Client.Tests.Bdd/Mocks/`. If a test in this set is found to require a live API host, it is misclassified and should move to `tests/IntegrationTests` — that triggers Path B.

**Path B — API or shared diff** (touches `src/Api/**`, `src/Shared/**`, `tests/Api.Tests/**`, `tests/IntegrationTests/**`, OR mixed Client + API):

Full AGENTS.md sequence applies, unchanged:

```bash
pwsh scripts/dev-up.ps1                                       # SQL Server + Azurite + EF migrations
dotnet test tests/Api.Tests --nologo -v:q                     # API unit
dotnet test tests/Architecture.Tests --nologo -v:q            # server arch tests
# In a second shell:
cd src/Api && func start --useHttps
# Back in the first shell, after `Host lock lease acquired`:
dotnet test tests/IntegrationTests --nologo -v:q              # live BDD integration
# Then if the diff also touched Client (one invocation per project — `dotnet test` accepts a single project/solution):
dotnet test tests/Client.Core.Tests --nologo -v:q
dotnet test tests/Client.App.Tests --nologo -v:q
dotnet test tests/Architecture.Tests --nologo -v:q   # client+server arch tests share this project
dotnet test tests/Client.Tests.Bdd --nologo -v:q
```

Mixed diffs run **both** halves. Never use Path A as a shortcut on a mixed diff.

**E2E (real-OS) tests are NOT in the pre-commit gate** for either path — they run in CI on the appropriate runner (Windows agent for FlaUI/WinAppDriver, macOS agent for Mac2 driver). E2E is a PR-gate, not a commit-gate, because driving a real OS UI is slow and brittle for per-commit cadence.

**`pdf-anonymize` subprocess integration test** (lands Phase 7): an additional Path-A test invokes the bundled binary against a fixture PDF, asserts hash-deterministic output, runs in <30s, no network. Added to the Path-A test list above when it ships.

**Documentation-only exception** (from AGENTS.md): if the diff touches only `*.md`, `docs/`, `.github/copilot-instructions.md`, `CLAUDE.md`, or `AGENTS.md`, integration tier may be skipped. Unit + architecture tests still required. Path A or B selection unchanged.

### 3.9 GitFlow target branch policy

All feature/bugfix branches for Plan A work target `develop`, not `main`. `main` is reserved for tagged GA releases per the existing GitFlow convention. Branch naming follows the existing pattern: `feature/avalonia-{phase}-{slice}` (e.g., `feature/avalonia-phase1b-profile-tab`), `bugfix/avalonia-{description}`. Hotfix branches off `main` are reserved for shipped client builds.

Avalonia client and React SPA share `develop`; PRs touching only `src/Client.App/` or `src/Client.Core/` follow the same merge gates as PRs touching the existing React SPA. CI matrix differentiates by changed paths (build only what changed) but the merge target is uniform.

### 3.10 Copilot PR review loop

Every PR for Plan A work — including phase-deliverable PRs, scaffolding PRs, and refactor PRs — passes through the automated Copilot review loop before merge:

1. PR opened with `develop` as target (§3.9)
2. Copilot review requested via PR comment or auto-trigger
3. Each unresolved Copilot comment is addressed:
   - If valid: implement fix; if the same pattern appears elsewhere in the codebase, fix all instances in the same PR (Copilot review is "fix the pattern, not the instance")
   - If invalid: reply explaining why; resolve the thread
4. Repo lint + typecheck + test suite re-run after each batch
5. Copilot review re-requested; loop until zero unresolved comments
6. Human reviewer (named owner per §13 #2) does final pass
7. Merge

The `iterate-pr-review` skill (in repo plugin set) automates steps 2-5. Local pre-commit gate (§3.8) catches the common Copilot findings (CA1848 logging violations, magic strings, missing `[LoggerMessage]`) before the loop starts — reduces loop iterations.
- CI/CD scripted (4 RID publishes, sign, notarize, Velopack publish) — see §10.

---

## 4. Phase 0 — Preconditions (run in parallel with planning)

These are blocking gates. Estimated lead times in parens.

### 4.1 Cheap audits (done — results captured here)

- [x] **`Shared.csproj` transitive-deps audit** (1h, done 2026-05-11) — Result: CLEAN. Depends only on `MemoryPack 1.21.4`. No Shared.Contracts split needed.
- [x] **NuGet existence + version verification for every cited package** (1h, done 2026-05-11) — Results:
  - `LiveChartsCore.SkiaSharpView.Avalonia` v2.0.2 ✓ stable
  - `Semi.Avalonia` v12.0.1 ✓ — **tracks Avalonia v12; need to confirm Avalonia version baseline**
  - `FluentAvaloniaUI` v2.5.1 ✓ (note correct id)
  - `McMaster.NETCore.Plugins` v2.0.0 ✓ (not needed v1 — parked)
  - `Projektanker.Icons.Avalonia` v9.6.2 ✓ — **but no Lucide pack.** Decision: import Lucide SVG paths directly OR switch to FontAwesome.
  - `Sentry.Avalonia` — **does not exist.** Use base `Sentry` + manual handlers, or skip Sentry entirely.

### 4.2 Long lead-time procurement (must start NOW)

- [ ] **Code-signing cert procurement — Windows EV cert** (2-6 weeks). Owner: _TODO_. Cost: ~$300-500/yr.
- [ ] **Azure Trusted Signing setup** (alternative to EV cert; identity validation required). Cost: ~$10/mo + identity verification. Owner: _TODO_.
- [ ] **Apple Developer Program enrollment** (1-2 weeks). Cost: $99/yr. Owner: _TODO_.
- [ ] **Apple notarization pipeline** (separate config + secrets). Owner: _TODO_.
- [ ] **AGPL counsel review — narrow scope** (1-2 week lead time). The Avalonia client itself is proprietary; AGPL exposure is limited to the bundled `pdf-anonymize` tool (see §6.5). Counsel must confirm: (a) subprocess invocation + sibling-binary packaging qualifies as "mere aggregation" under GPL FAQ guidance, not a "combined work"; (b) AGPL §13 network-use clause does not apply to a locally-invoked CLI not exposed over network; (c) NOTICES/LICENSE bundling pattern in §6.5 satisfies AGPL §4-§6 distribution obligations. Owner: _TODO_. This is a much smaller question than the v0 plan's "is the entire client AGPL" — should be a quick read for any software-licensing attorney.
- [ ] **Entra Admin Center: new native public-client app registration** in dev tenant for spike. Owner: _TODO (infra)_.

### 4.3 Phase-0 technical spikes (1-2 days each — status snapshot 2026-05-12)

Each spike has a target week relative to Phase-0 start (P0+wk_N). Status: NOT STARTED until Phase 0 is formally kicked off (gated on §1.3 strategic 1-pager and §13 #2 named owner).

| Spike | Effort | Target | Status | Notes |
|---|---|---|---|---|
| **CIAM native authority URL validation** — MSAL.NET against dev Entra External ID tenant; confirm `https://{tenant}.ciamlogin.com/{tenant}.onmicrosoft.com` for native public clients (URLs have changed twice since GA); loopback `http://localhost` end-to-end; `Microsoft.Identity.Client.Extensions.Msal` cache on Win + macOS | 1-2 days | P0+wk1 | Not started | **Blocking for Phase 1a sign-in deliverable** |
| **Avalonia version selection** — v11 vs v12; Semi.Avalonia at v12 hints upstream on v12; verify controls + themes + XAML compilation | 1 day | P0+wk1 | Not started | Blocks downstream package version pins |
| **MemoryPack round-trip under .NET 10** — verify DTOs round-trip cleanly between client and current API | 0.5 day | P0+wk1 | Not started | Likely a no-op confirmation but cheap insurance |
| **macOS broker (WAM equivalent)** — MSAL.NET 4.62+ Company Portal broker investigation; without it, macOS falls back to system browser (no app-to-app SSO) | 1-2 days | P0+wk2 | Not started | Outcome is decision, not gate — document trade-off |
| **LiveChartsCore vs ScottPlot** | 1 day | P0+wk3 | Not started | Phase 5 dependency |
| **Semi.Avalonia vs FluentAvaloniaUI** | 1 day | P0+wk2 | Not started | Phase 1b dependency (theming requires control lib decision) |
| **`pdf-anonymize` packaging spike** (§6.5: PyInstaller onefile/onedir vs Nuitka vs platform-native) | 2-3 days | P0+wk3 | Not started | Phase 7 dependency; output ADR-recorded |
| **E2E tooling decision** (§4.4 / §9: Playwright .NET vs Appium + WinAppDriver/Mac2 vs FlaUI; Avalonia.Headless explicitly ineligible) | 1 day research + 1 day prototype | P0+wk4 | Not started | **Phase 0 exit gate per AGENTS.md** — Phase 1 cannot start without this resolved |

**Phase 0 elapsed window:** spikes overlap, so P0 wall-clock is ~4 weeks even though raw spike effort sums to ~10 days. Procurement (§4.2: code-signing cert 2-6wk, AGPL counsel 1-2wk, Apple Developer 1-2wk) runs in parallel and is typically the actual long pole.

### 4.4 Phase-0 short audits (≤2 hours each — RESOLVED INLINE 2026-05-12)

These were routinely deferred as "TODO" but take under half a day and their results change architecture. v3 resolved them inline:

- [x] **SPA route enumeration + deep-link requirement per route** (RESOLVED) — `src/Client/src/App.tsx` inspected. **12 `<Route>` entries → 7 distinct deep-linkable destinations after collapsing aliases:**
  | # | Path | Auth gate | Deep-link required? | Native handling |
  |---|---|---|---|---|
  | 1 | `/` | public | yes (landing) | Native: launch → sign-in. Not navigated to mid-session. |
  | 2 | `/dashboard` | RequireClient | yes | Standard nav target |
  | 3 | `/portfolio` | RequireClient (alias of Dashboard) | yes | Same view as `/dashboard`; alias preserved |
  | 4 | `/assets` | RequireClient | yes | Phase 4 vertical |
  | 5 | `/contacts` | RequireClient | yes | Phase 3 vertical |
  | 6 | `/settings/:tab` | RequireAuthenticated | yes (parameterized) | Tabs: profile, ai-keys (placeholder), … (see §3.6 enum) |
  | 7 | `/settings` → redirect | RequireAuthenticated | no (internal redirect) | Implement as nav-default |
  | 8 | `/profile` → redirect | RequireAuthenticated | no (legacy alias) | Implement as URI-handler alias |
  | 9 | `/admin/dashboard` | RequireAdministrator | yes | Phase 6 vertical |
  | 10 | `/admin/users` | RequireAdministrator | yes | Phase 6 vertical |
  | 11 | `/admin/*` wildcard | RequireAdministrator | partial | Route → AdminDashboard with sub-path |
  | 12 | `*` NotFound | n/a | no | Native: show 404 view |
  **Auth tiers:** public, RequireClient, RequireAuthenticated, RequireAdministrator. Output committed to §6.3.
- [x] **Locale enumeration** (RESOLVED) — `src/Client/src/locales/`: **`en` only**, three namespace files (`common.json`, `settings.json`, `assets.json`). No other locales exist. Plan A v1 ships `en` only — RTL-ready infrastructure stays per §3.6, but no actual RTL or non-en locale ships in v1. Output committed to §3.6.
- [x] **FluentValidation sharing audit** (RESOLVED) — inspected all 8 validators in `src/Api/Validators/` (incl. `Entities/`). **Zero use `MustAsync`, `IServiceProvider`, `GetService`, `HttpContext`, or `DbContext`.** All rules are pure property-checks. **7 of 8 are shareable as-is via namespace rename.** The exception is `AssignClientRequestValidator.cs`, which imports `RajFinancial.Api.Middleware.Exception` — fix is to move that exception type into `RajFinancial.Shared.Contracts.Auth` (already the request DTO's home) or replace the dependency with a `throw new ValidationException(...)`. ~1 day refactor. **Recommendation:** create `RajFinancial.Shared.Validators` project, move all 8 rule classes into it, ProjectReference from both `Client.Core` and `Api`. Output constrains §8.4.
- [x] **macOS CI runner cost on Azure DevOps** (RESOLVED) — ADO uses flat parallel-job pricing, NOT GitHub's 10x macOS multiplier. **$40/parallel-job/month gives unlimited minutes on Linux/Windows/macOS.** For 4-RID release pipeline (sign on Win + notarize on macOS + 4 publishes), 2 parallel jobs (~$80/mo) covers it comfortably. Free tier (1,800 min/mo, 1 parallel job) likely sufficient until release cadence exceeds 1/week. Output committed to §10.
- [ ] **E2E tooling decision** (~1 day research spike) — evaluate Playwright .NET (desktop support: Chromium-only), Appium with WinAppDriver + Mac2 driver, FlaUI (Win only). Decide single tool with cross-platform path. **Avalonia.Headless is NOT a Phase-7 candidate** — it is unit/integration only, not real-OS E2E. **This remains a Phase 0 exit gate** — AGENTS.md does not allow E2E tooling to remain TBD when Phase 1 starts. Output goes into §9.

### 4.5 Decisions captured (output: ADR)

`docs/adr/0004-client-framework-choice.md`:
- Decision matrix: Keep-SPA / Electron / Tauri / Avalonia
- Trade-offs documented per option (cost, parity, mobile path, team skill, supply-chain surface)
- Rollback plan referenced
- Ratifies the replacement decision recorded in §1.3 (2026-05-13). ADR still needs to be written; placeholder until then.

**Phase 0 exit gate:** all §4.1, §4.3, and §4.4 items checked (spikes documented, short audits complete, results committed), ADR merged, procurement initiated, E2E tooling decided. Stakeholder sign-off required.

---

## 5. Current-State Recap

| Area | Today (SPA) | Notes |
|---|---|---|
| Stack | React 18 + TS + Vite + shadcn/ui (Radix) + Tailwind | |
| State | TanStack Query v5 (5min stale / 10min gc) | |
| Forms | react-hook-form + Zod (schema-inferred types) | **Zod inference has no direct equivalent in FluentValidation** — plan accordingly |
| Auth | MSAL React → Entra External ID | |
| Routing | react-router v6, 12 `<Route>` entries → 7 deep-linkable destinations | **Deep-link parity required** for 7 destinations — see §4.4 audit + §6.3 |
| Charts | Recharts | |
| i18n | react-i18next, `en` only (§4.4 audit) | Match in v1; RTL-ready infrastructure for future |
| Tests | Vitest (unit/component), Cucumber.js + Playwright (E2E) | **All discarded.** Coverage must be rebuilt in Reqnroll/xUnit/Headless. |
| Scale | ~22.7K LOC TS/TSX, 9 pages, 87 components, 52 UI primitives | |
| Mock state | SPA had `asset-service.ts` mock-backed (no real assets API) | Avalonia client requires real API (AB#672); no mock-shape carryover |

---

## 6. Target Architecture (skeleton)

### 6.1 Project topology

```
src/
├── Client.App/                          # Avalonia entry — proprietary (closed source)
│   ├── App.axaml + App.axaml.cs
│   ├── Views/                           # *.axaml + code-behind
│   ├── Controls/                        # SensitiveTextBox etc.
│   ├── Styles/                          # Tokens.axaml + theme dictionaries
│   ├── Assets/                          # Icons, fonts
│   └── RajFinancial.Client.App.csproj
├── Client.Core/                         # Headless — proprietary, zero Avalonia deps
│   ├── ViewModels/
│   ├── Services/                        # IAssetService, IContactService, ...
│   ├── Auth/                            # IAuthTokenProvider + EntraAuthService
│   ├── Http/                            # MemoryPackApiClient
│   ├── Caching/                         # IDataCache<,> over IMemoryCache
│   ├── Validation/                      # FluentValidation rules
│   ├── Localization/
│   ├── Configuration/                   # EntraConstants, ApiPaths, ClientUrls, ClientObservabilityDomains
│   ├── Observability/                   # Source-gen log methods, ActivitySource, Meter
│   ├── Tools/                           # IPdfAnonymizerService (subprocess wrapper — see §6.5)
│   └── RajFinancial.Client.Core.csproj
├── Shared/                              # EXISTING — MemoryPack DTOs (audited clean)
└── Api/                                 # EXISTING — independent track
```

**Layering rule:** `Client.Core` has zero Avalonia dependency. Architecture test enforces.

**Client license:** **Proprietary / closed-source.** The earlier AGPL concern was driven by integration with the `pdf-anonymize` tool (AGPL-3.0 via PyMuPDF). That tool is now isolated as a bundled-but-separate process — see §6.5. The Avalonia client itself ships under the standard proprietary RAJ Financial product license.

### 6.2 No plugin host in v1

The plan A binary is single-process, single-DI-graph, no `AssemblyLoadContext` games. If/when plan B is approved, an `IPluginHost` interface is added to `Client.Core` and an `AssemblyLoadContext`-based implementation drops in. Plan A leaves a clean seam (one TODO comment in `App.axaml.cs` marked `// FUTURE: plugin host registration`) but ships no actual plugin code.

### 6.3 Deep-link / route parity

The React SPA has 12 `<Route>` entries that collapse to 7 distinct deep-linkable destinations (per §4.4 audit). The Avalonia shell must preserve URL-style addressability for at least:
- Deep links from email notifications (when those exist) — limited to the 7 SPA-parity destinations
- "Copy link to this view" — share a top-level view (Dashboard, Assets list, Contacts list, Settings tab) by URL. **Detail-level deep links (asset-by-ID, contact-by-ID) are out of scope for v1 — SPA has no `/:id` routes; intra-app drill-down only.** Adding them later requires a corresponding SPA route to maintain symmetry.
- Browser-style back/forward within the app's internal navigation stack

**Per-route requirement** (from §4.4 audit, 2026-05-12): see route table in §4.4 SPA route enumeration. **7 deep-linkable destinations**: `/`, `/dashboard`, `/assets`, `/contacts`, `/settings/:tab`, `/admin/dashboard`, `/admin/users`. **2 internal redirects** (`/settings`→profile, `/profile`→profile/settings/profile) — implement as URI-handler aliases, not deep-link targets. **1 wildcard** (`/admin/*`) — forward sub-path to AdminDashboard view.

#### Technical approach

Avalonia has no built-in URL-bar, so deep-link support requires:

1. **Custom URI scheme registration** — e.g. `rajfinancial://` — registered per OS:
   - **Windows:** Velopack installer writes `HKCU\Software\Classes\rajfinancial\shell\open\command` at install time (per-user, no admin needed). System-wide `HKCR` only if the installer is elevated.
   - **macOS:** `CFBundleURLTypes` + `CFBundleURLSchemes` in `Info.plist`. Must be notarized for the scheme to activate. App must be launched once before scheme is registered with LaunchServices.
   - **Linux:** `.desktop` file with `MimeType=x-scheme-handler/rajfinancial;`, registered via `xdg-mime default rajfinancial.desktop x-scheme-handler/rajfinancial`. AppImage embeds the `.desktop` file. First run attempts self-registration via `xdg-mime`; on failure (no `xdg-mime` binary, no writable `~/.local/share/applications`, no XDG-compliant desktop env), the app **surfaces an in-app toast + a persistent Settings → Security warning card**: "Deep-link registration failed — you can still use the app, but `rajfinancial://` links from email or other apps will not open RAJ Financial automatically. See [Settings → Security] for manual setup instructions." A GUI app writing only to stderr is invisible to end users; failures must reach the user via the UI. Also emit telemetry event `deeplink.registration.linux_failed` with the specific reason.

2. **Single-instance handling — cross-platform, three implementations:**
   - **Windows:** named mutex (`Global\RajFinancial.{userSid}`) + named pipe IPC. Second launch acquires the mutex; if held, forwards command-line args (incl. deep-link URI) to the running instance via pipe and exits with code 0. Existing instance receives via background thread, dispatches to UI thread, executes navigation.
   - **macOS:** macOS handles single-instance natively for `.app` bundles. A second launch of an already-running `.app` triggers `NSApplicationDelegate.application(_:open:)` (URLs) or `application(_:openURLs:)` on the existing instance. The Avalonia entry point hooks `AppDelegate.application(_:openURLs:)` via `NSApplication.shared.setDelegate(_:)` in `Program.cs` (using `Avalonia.AppKit` interop or P/Invoke). No mutex needed.
   - **Linux:** D-Bus session bus. App registers a well-known name `com.rajfinancial.Client` on the session bus at startup. Second launch checks `dbus-send` for that name; if present, calls `OpenUri` method with the deep-link URI as arg and exits. Existing instance handles via `IDBusConnection` subscription. Fallback when D-Bus is unavailable (rare on modern Linux desktops): use abstract-namespace Unix domain socket `\0com.rajfinancial.client.{uid}`. xdg-portal `org.freedesktop.portal.OpenURI` is the system-side complement but not a single-instance mechanism.

3. **Auth-safe handling** — deep links arriving before sign-in must queue the target route and redirect to sign-in first. Deep-link payload is **never** trusted: the validator enforces `route ∈ ClientUrls.KnownRoutes` (the 7 SPA-parity destinations from §4.4) and structural URI hygiene (scheme = `rajfinancial`, no embedded credentials, no fragment overflow); reject anything else with a telemetry event before instantiating any VM. Because v1 has no ID-bearing routes (§6.3 intent + §4.4 audit), there are no entity-ID parameters to allowlist — the route-membership check is the entire allowlist. Server-side authz is still authoritative for the post-navigation API calls each landed view makes. See §11 risk matrix for deep-link injection.

4. **Internal navigation state** — `INavigationService` tracks a route stack (string-based URI-like paths). `ContentControl` + `ViewLocator` resolves routes to VMs. Route definitions live in `ClientUrls.cs` (no magic strings).

5. **Tests** — Reqnroll scenarios required. The SPA has no `/:id` routes; asset/contact detail is intra-app drill-down, not URL-addressable. Deep-link targets are the 7 SPA-parity destinations from §4.4:
   - `Given the app is not running / When the OS opens rajfinancial://assets / Then the app launches and navigates to the assets list after sign-in`
   - `Given the app is running and signed in / When the OS opens rajfinancial://contacts / Then the existing instance navigates to contacts (no second process spawned)`
   - `Given the app is running / When a malformed URI rajfinancial://<script>alert(1)</script> arrives / Then the URI is rejected and a security telemetry event is emitted (route not in ClientUrls.KnownRoutes)`
   - `Given the app is running / When a URI with an unrecognized scheme path arrives (rajfinancial://unknown-route) / Then the URI is rejected and the user is shown the current view unchanged`
   - `Given the app is not running / When a deep link to /admin/users arrives for a non-admin user / Then the user is signed in and redirected to /dashboard with a "Not authorized" toast`
   - `Given the app is running and signed in / When the OS opens rajfinancial://settings/profile / Then the existing instance switches to the Settings shell with the Profile tab active`

   **Note:** asset detail / contact detail deep links (e.g. `rajfinancial://assets/{id}`) are out of scope for v1 — they have no SPA parity. If demand surfaces, add as a follow-up that extends `ClientUrls.KnownRoutes` AND adds a corresponding SPA route to maintain symmetry.

**Phase 0 exit gate for §6.3:** custom URI scheme registration tested end-to-end on Win + macOS dev builds before Phase 1 starts. Not deferrable — the installer must know which schemes to register from day one.

### 6.4 Data migration / first-run

SPA users have:
- Theme preference (localStorage)
- AI keys (in localStorage — moves to BYOK plan when un-parked)
- Cached profile / tokens (MSAL.js cache)

**TODO:** decide first-run UX:
- (a) Force fresh sign-in, no carry-over (simplest; users re-set preferences)
- (b) Best-effort migration via a one-time browser→desktop bridge (complex)
- (c) Document the reset behavior in release notes

Recommend (a) with clear release-note copy.

### 6.5 Bundled third-party tool: `pdf-anonymize` (AGPL — subprocess-isolated) — **SUPERSEDED by §1.5 as of 2026-05-13**

> **⚠️ HISTORICAL — DO NOT IMPLEMENT.** The entire §6.5 analysis below was written when the anonymizer was Python AGPL-3.0 and would have to be bundled as a sibling binary with NOTICES / LICENSE / pinned source archive / re-sign instructions. **As of 2026-05-13 that is no longer the plan.** The engine has relicensed to **Apache-2.0** and is being distributed as the `Anonymize.Engine.Client` + 4 `Anonymize.Engine.Runtime.{rid}` NuGet family on nuget.org — see §1.5. The NuGets carry their own license metadata, signed sidecar binaries, and Tesseract bundle; consumer-side packaging is `<PackageReference>` not artifact-fetching. The packaging spike (§4.2), AGPL counsel review (§4.2), NOTICES bundling, pinned source archives, hash-verification, re-sign instructions, and Artifex commercial-PyMuPDF fallback are **all moot**. §7 Phase 7 packaging notes were updated to reflect the NuGet path. The content below is retained for revision history and to make the v9 simplification auditable; it must not drive any implementation decision. Counsel review (§13 #13) remains required for the Avalonia binary's overall licensing posture, but the question is now "client + permissively-licensed dependencies" not "client + AGPL bundled tool".

---

The PDF anonymization feature uses `pdf-anonymize` (https://github.com/jamesconsultingllc/pdf-anonymize). **The `pdf-anonymize` package itself is licensed AGPL-3.0-or-later**, with PyMuPDF (also AGPL-3.0) as the underlying copyleft cause; all other Python dependencies (python-docx, openpyxl, pyyaml) are MIT. Either way, the `pdf-anonymize` artifact RAJ Financial bundles carries an AGPL-3.0 obligation independent of how it got there.

**Why subprocess isolation, not in-process linking:** AGPL §0 / §5 propagation applies to "combined works" — programs sharing an address space, linked at build/load time, or sharing state via in-process APIs. Programs that communicate at arms-length (separate processes, stdin/stdout, pipes, files, sockets) constitute "mere aggregation" under the GPL FAQ and FSF guidance, and do not require the calling program to be AGPL-licensed. This is the same legal mechanism used by every commercial installer that ships GPL tools (7-Zip, ffmpeg, Ghostscript) alongside proprietary applications. **Counsel sign-off (§4.2) is still required before this argument is committed in writing.**

**Packaging approach — Phase-0 spike required, no default:**

The upstream `pdf-anonymize` repo currently has no published binaries; it ships as a Python package. RAJ Financial's installer needs a bundled artifact, which requires a packaging decision. **This is not a "PyInstaller, done" decision** — each option has tradeoffs that change cold-start UX, binary size, signing surface, and supply-chain complexity. Phase 0 spike must evaluate:

| Option | Pros | Cons |
|---|---|---|
| **PyInstaller onefile** | Single binary, simple | Self-extracts to temp on every launch → slow cold start, AV false positives, tricky on macOS sealed bundles |
| **PyInstaller onedir** | Faster cold start, no temp extraction | Many files; must wrap dir in macOS `.app` bundle for notarization |
| **Nuitka standalone** | Compiled C-extension, faster runtime, smaller binary than PyInstaller | Build time 5-10x PyInstaller; less battle-tested for PyMuPDF |
| **Platform-native bundles** | macOS `.app` + Win MSIX + Linux AppImage; clean OS integration | 3 build pipelines instead of 1 |

**Phase-0 deliverable:** prototype each option, measure cold-start time + binary size + notarization viability on macOS, pick one with rationale recorded in ADR. **Default fallback if spike runs out of time:** PyInstaller **onedir** wrapped in a macOS `.app` bundle on macOS; onedir flat on Win + Linux. Reason: avoids the onefile-extraction pathology and macOS notarization requires a proper `.app` anyway.

**Installer layout (RID-conditional):**

```
Windows %LOCALAPPDATA%\Programs\RajFinancial\
├── RajFinancial.exe              (proprietary Avalonia client, signed)
├── tools\
│   ├── pdf-anonymize\
│   │   ├── pdf-anonymize.exe     (PyInstaller onedir entry, signed)
│   │   └── …                      (interpreter + PyMuPDF + script files)
│   ├── NOTICES-pdf-anonymize.txt
│   ├── LICENSE-pdf-anonymize.txt
│   └── SOURCE-pdf-anonymize-v{X.Y.Z}.tar.gz  (pinned upstream source archive)

macOS /Applications/RajFinancial.app/Contents/
├── MacOS/RajFinancial             (signed, notarized)
└── Resources/tools/pdf-anonymize.app/  (signed, notarized as embedded bundle)
    ├── Contents/MacOS/pdf-anonymize
    ├── NOTICES-pdf-anonymize.txt
    ├── LICENSE-pdf-anonymize.txt
    └── SOURCE-pdf-anonymize-v{X.Y.Z}.tar.gz

Linux AppImage: pdf-anonymize embedded as a sibling binary in the AppImage root (Linux is on-demand v1 — see §6.7)
```

**Signing posture — SIGN, with documented re-sign path:**

The v2 plan proposed shipping `pdf-anonymize` unsigned to preserve AGPL substitutability. **This is wrong on macOS** — macOS notarization rejects bundles containing unsigned executables, breaking the entire installer for all users. v3 corrects:

- **`pdf-anonymize` IS signed** with RAJ Financial's Developer ID (macOS) and code-signing cert (Win), same as the main client. Required for notarization, SmartScreen reputation, and EV-cert chain validity.
- **AGPL substitution preserved via documented re-sign instructions**, not by shipping unsigned. NOTICES file includes a section: "Replacing the bundled pdf-anonymize binary":
  1. Build your own `pdf-anonymize` from source (link to upstream + pinned-version tag)
  2. Sign it with your own Apple Developer ID / Authenticode cert (instructions for `codesign` and `signtool`)
  3. Replace `tools/pdf-anonymize{.exe,.app}` in the install directory
  4. If on macOS, re-sign the parent bundle or accept that the outer notarization seal is invalidated (acceptable per AGPL — user keeps the right to modify, even if it breaks notarization UX)
- **The installer does not enforce signature-pinning on the sibling binary at runtime** (no Authenticode strict-mode check that would reject a user re-sign). The Avalonia client checks the sibling binary's bundled-hash against an expected value (for supply-chain attestation) but treats hash mismatch as a warning + log, not a hard-fail — so user re-signs work.

**`IPdfAnonymizerService` design (`Client.Core/Tools/`):**

- Strongly-typed wrapper over `Process.Start()` invocation; never shell-invoked (`UseShellExecute = false`)
- Inputs passed as separate `ArgumentList` entries (not concatenated `Arguments` string) — prevents argument injection
- Input: source PDF path, output PDF path, profile name (YAML), OCR options
- Output: success / error result with **sanitized stderr** capture (see below)
- Times out after configurable threshold (default 5 min for large PDFs); cancellation via `CancellationToken` → `Process.Kill(entireProcessTree: true)`
- Tool path resolution via `IToolPathResolver` (looks up `tools/pdf-anonymize` relative to `AppContext.BaseDirectory`; validates path is inside install dir to prevent path-traversal)
- Bundled-hash verification on first invocation per session; mismatch → warn log + telemetry event, do not block

**Privacy & observability (cross-ref §8.10):**

- **`{ProfileName}` is PII-class** — YAML profiles encode user-defined patterns that may include account-number formats, names, or other client-identifying tokens. Logged only as `{ProfileHash}` (SHA-256 of profile contents, first 12 hex chars). Never log the literal name.
- **stderr is sanitized before logging** — `pdf-anonymize` may emit file paths, PyMuPDF error contexts containing PDF object snippets, or OCR-text fragments. The wrapper applies a redaction pass before any log/breadcrumb: file paths → `<path>`, all-digit runs ≥4 → `<num>`, anything matching SSN/EIN/credit-card patterns → `<redacted>`. Only the redacted form ever leaves the wrapper.
- Structured log keys: `{ProfileHash}`, `{InputBytes}`, `{OutputBytes}`, `{DurationMs}`, `{ExitCode}`. No paths, no profile names, no PDF content.
- `ActivitySource` span tag policy follows §8.10 trace-tag rules — same redaction.

**AGPL compliance checklist (v3):**

- [ ] `NOTICES-pdf-anonymize.txt` shipped in installer with:
  - AGPL-3.0 notice
  - Source URLs: upstream `pdf-anonymize` repo + upstream PyMuPDF repo
  - **Pinned source archive** of the exact `pdf-anonymize` version bundled (`SOURCE-pdf-anonymize-v{X.Y.Z}.tar.gz`) — hosted in the installer alongside the binary AND at a stable URL on RAJ Financial infrastructure (e.g., `releases.rajfinancial.com/oss/pdf-anonymize/v{X.Y.Z}/source.tar.gz`) with **a 3-year retention guarantee** in the release ops runbook. GitHub URL is a courtesy pointer, not the compliance mechanism — repos can disappear.
  - Re-sign instructions (see Signing posture above)
- [ ] Full `LICENSE-pdf-anonymize.txt` (AGPL-3.0 text) shipped in installer
- [ ] `pdf-anonymize` binary signed with RAJ Financial Developer ID; signature does not prevent end-user substitution; bundled-hash verification is advisory, not enforced
- [ ] If `pdf-anonymize` is modified for the bundle (e.g., custom build flags), modifications are pushed back upstream OR a public fork is maintained. Plan: ship vanilla upstream builds, no modifications.
- [ ] AGPL §13 (network-use clause) confirmed not-applicable by counsel — `pdf-anonymize` runs locally on the user's machine, is not exposed over network. Counsel review (§4.2) confirms this narrow point.

**Distribution scoping:** The bundled `pdf-anonymize` binary is "distributed" by RAJ Financial under AGPL terms. The Avalonia client is "merely aggregated" alongside it, not derived from it. Two independent license obligations live in the same installer manifest. **This argument is the load-bearing claim of §6.5 and gates §13 #13 — must be confirmed by counsel before plan goes executable.**

**Why not commercial PyMuPDF (Artifex license):** Considered. Artifex commercial license eliminates AGPL on the script itself, which would let `pdf-anonymize` ship under any license. Cost: ~few hundred to low thousands per year. Decision: stick with AGPL + subprocess isolation. The compliance burden is one `NOTICES` file + pinned source archive. Re-evaluate if subprocess invocation becomes a UX bottleneck, if counsel rejects the aggregation argument, or if Artifex pricing is trivial relative to support burden.

**Why not port to C#:** Considered (using Artifex's MuPDF .NET SDK commercially licensed, or iText 7 Commercial). Decision: defer. The Python script is already production-quality, OCR-capable, and supports DOCX/XLSX (which a C# port would need to redo). Port becomes attractive only if the subprocess boundary impedes feature work — not the case in Phase 1.

### 6.6 Rollback strategy

If Avalonia GA fails (>0.5% crash rate, parity gaps surfaced, user complaints):

- React SPA stays running at `app.rajfinancial.com` indefinitely.
- Native client is opt-in via download — no forced migration.
- **Parallel-run window: minimum 6 months from native GA.** SPA is not retired until: (a) >X% of MAU are on native AND (b) crash-free sessions >99.5% for 8 consecutive weeks. _TODO_: set X.
- Dual-deploy cost (hosting both clients, dual build pipelines): _TODO estimate_.

### 6.7 Linux scope: on-demand v1 + first-class follow-up plan

**v1 posture (decided 2026-05-12):** Linux is **on-demand v1, not first-class.**

What ships in v1:
- `linux-x64` AppImage published every release alongside Win/macOS artifacts (cheap — Avalonia builds it from the same source tree, ~5% extra CI minutes)
- Best-effort QA — internal smoke before publish, but no formal a11y matrix, no per-slice gate, no SLA
- Documented as "Linux build provided as-is; please file issues but we make no support commitment"
- Beta program is Win + macOS only
- Release does NOT block on Linux breakage; broken Linux build is a P3

What is NOT in v1:
- `libsecret` / GNOME Keyring / KWallet integration → **v1 token-cache posture on Linux is honest about the limitation:**
  - **When libsecret is available** (gnome-keyring or kwallet5 daemon running with active session — typical on Ubuntu/Fedora desktop installs): use MSAL.NET's `MsalCacheHelper` with the freedesktop **Secret Service API** (`libsecret-1` via P/Invoke). This is the standard secure path on Linux.
  - **When libsecret is NOT available** (headless installs, sandboxed environments, locked-down servers): fall back to a **plaintext file** at `~/.config/RajFinancial/auth/msal-cache.bin` with mode `0600` (owner-only read/write). On first launch in this state, surface an **in-app toast + Settings notification**: "Secure secret storage unavailable on this Linux session — token cached as plaintext file. Install gnome-keyring (or kwallet5) for at-rest protection. See Settings → Security for details." Also emit telemetry event `security.tokencache.plaintext_fallback`.
  - **NO custom crypto.** The v3 plan proposed deriving an `Aes` key from `/etc/machine-id` + user PBKDF2. `/etc/machine-id` is world-readable per the systemd spec — using it as KDF input buys obscurity, not security. v4 drops the pretense entirely: either real OS-managed secret storage via Secret Service, or plaintext file with explicit user warning. Documented as a known limitation in the Linux install guide. Anyone running RAJ Financial on a Linux session without a secret-storage daemon is making an informed tradeoff, not a hidden one.
- MSAL broker → there is no Linux broker; users get embedded-browser auth (functional, UX downgrade)
- Per-distro testing → only Ubuntu LTS / GNOME / Wayland is tested. Other distros may work but are best-effort.
- Orca screen-reader testing per slice → single Phase-7 smoke only
- `.deb`, `.rpm`, Snap, Flatpak packaging → AppImage only in v1
- D-Bus single-instance polish → basic implementation in §6.3, but corner cases (no D-Bus session bus, sandboxed Flatpak) left as known issues
- Custom URI scheme `xdg-mime` auto-registration → first-run attempt with **in-app toast + Settings → Security warning card fallback** (matches the Linux deep-link registration fallback in §6.3 — never stderr-only); not bulletproofed across all DEs

**First-class follow-up plan (activated when demand signal materializes):**

The threshold for activation is intentionally not set here — it's a business decision (Linux MAU %, enterprise customer ask, regulatory pull, etc.). When activated, the follow-up is a ~3-4 week scoped initiative:

| Item | Effort | Notes |
|---|---|---|
| `libsecret`-backed `ILocalSecretStore` Linux implementation | 3-4 days | Wrap `Gnome.Keyring` or `libsecret-1` via P/Invoke; fall back to file-encrypted store if not available |
| Per-distro QA matrix (Ubuntu, Fedora, Arch, Debian) | 1 week | At minimum: smoke on each. Pick one as supported, others best-effort. |
| Orca screen-reader testing per slice | 1 week | Catch-up pass for all shipped slices; integrate into per-slice gate going forward |
| AppImage signature + AppImageUpdate integration | 2-3 days | GPG-sign AppImages; embed zsync delta-update info |
| `.deb` package | 2-3 days | Debian/Ubuntu official distribution path; needs maintainer or via JFrog/Cloudsmith |
| `.rpm` package | 2-3 days | Fedora/RHEL; similar to .deb |
| Flatpak (Flathub) | 1 week | Sandboxed runtime; portal-based file access; full manifest review |
| Snap (Snapcraft) | 3-5 days | Ubuntu's preferred path; confinement model needs review for keychain access |
| D-Bus single-instance edge-case hardening | 2-3 days | Headless servers, sandboxed Flatpak (different D-Bus session), abstract-socket fallback |
| Wayland-specific input/clipboard quirks | 2-3 days | Avalonia 11/12 Wayland support varies; verify clipboard, IME, drag-drop |
| Documentation: Linux install + troubleshooting guide | 2-3 days | Distro-specific install commands, common error → fix mapping |
| Permanent ~10% tax on per-feature work going forward | ongoing | Once Linux is first-class, every slice gets a Linux QA pass — cost is not one-time |

**Activation trigger options (pick one when the time comes):**
- Linux MAU > 5% of total client MAU for 3 consecutive months
- Enterprise customer signs contract contingent on first-class Linux support
- Regulatory requirement (rare, but possible in some jurisdictions)
- Strategic decision (e.g., open-source positioning, dev-tool ICP shift)

**Why catalogue the work now if we're not doing it:** the v3 review explicitly asked to plan as if Linux were required, with on-demand as the actual v1 deliverable. Two reasons: (1) the on-demand AppImage cannot regress into "Linux required" by accident — keeping the gap explicit prevents scope creep mid-Phase-7; (2) when activation happens, the upgrade plan is ready to lift into a follow-up branch plan without re-deriving scope.

---

## 7. Phasing (vertical-slice, AGENTS.md compliant)

Each phase ships **one user-facing vertical** with all infra it requires. Each phase has Reqnroll `.feature` files **first**, then implementation, then tests green, then merge.

### Phase 0 — Preconditions (4-8 weeks, runs in parallel)

See §4. **Gate before Phase 1.**

### Phase 1a — Walking Skeleton (technical foundation) (~2-3 weeks)

**Phase 1a is explicitly NOT a vertical slice** — it is the technical foundation that all subsequent vertical slices depend on. The AGENTS.md vertical-slice clock starts at Phase 1b (ProfileTab). Phase 1a is named "Walking Skeleton" per the standard Cohn/Freeman terminology to make the distinction explicit and prevent reviewers from re-flagging it as "Phase 1 bundles too much."

Deliverables (foundation only — no user-visible feature):
- `Client.App` + `Client.Core` scaffolded, in `RajFinancial.sln`
- DI bootstrap, observability registrations (ActivitySource, Meter, source-gen loggers — CA1848/CA1873 analyzer enabled)
- `Configuration/` constants classes seeded (`EntraConstants`, `ApiPaths`, `ClientUrls`, `ClientObservabilityDomains`)
- `EntraAuthService` + persisted token cache (`Microsoft.Identity.Client.Extensions.Msal`)
- `MemoryPackApiClient` — GET `/api/auth/me` only; proof-of-round-trip
- Shell view: NavigationView with all nav entries disabled ("coming soon")
- One no-op "Home" placeholder view that renders the authenticated user's name — proves DI → auth → HTTP → VM → view pipeline works end-to-end. **NOT a vertical slice; gets replaced wholesale by Phase 1b nav.**
- Crash-reporting hooks (base `Sentry` + `AppDomain.UnhandledException` + `Dispatcher.UnhandledException`)
- Architecture tests — `NetArchTest` forbids Avalonia refs from `Client.Core`
- BDD harness wired: one Reqnroll feature file for the sign-in scenario; green on Win + macOS (Linux best-effort per §6.7)
- E2E tooling from Phase 0 decision **integrated in CI as a harness only** — no per-slice E2E assertions yet; one launch-to-sign-in smoke test proves the harness can drive a real-OS Avalonia binary and report results back to ADO Pipelines. Per-slice E2E coverage begins in Phase 1b when there is real UI surface to exercise (per §9)

**Phase 1a gate:** CI green on Win + macOS (Linux best-effort, non-blocking); BDD scenario green; OTel emitting; arch tests passing; **E2E harness wired in CI with launch-to-sign-in smoke green (no per-slice UI assertions yet — that's Phase 1b per §9)**; **crash hook fires and reports on a synthetic test exception, verified via the test-only consent override `RAJ_CLIENT_CRASH_REPORT_FORCED=1` (§8.10) — production builds default to consent-off; the gate uses the mock transport, not a real Sentry endpoint.**

### Phase 1b — Settings / ProfileTab vertical (~2-3 weeks)

**Why first real slice:** smallest meaningful vertical after the skeleton; no charts; well-defined API surface; exercises validation, theming, and navigation.

Deliverables:
- Shell: Settings nav entry enabled; NavigationView routes to Settings shell
- ProfileTab view + VM + FluentValidation rules + Reqnroll feature file + headless tests
- Theme toggle + theme persistence (`LocalApplicationData` JSON)
- Localization scaffolding with `en` (per §4.4 audit); RTL-ready infrastructure
- AI Keys tab — **placeholder only**: shows label "AI features coming soon — this tab will be enabled in a future update." No key-storage code, no `ILocalSecretStore` wiring. Avoids the security surface (key storage with no consumer) and the audit obligation. When BYOK un-parks, the tab gains its real implementation.
- a11y: keyboard nav, `AutomationProperties` on every Settings element, NVDA + VoiceOver smoke (tier-1 OSes per §3.5; Orca is a Phase-7 single smoke run, not per-slice)

**Phase 1b gate:** ProfileTab green on tier-1 OSes (Win + macOS); Linux AppImage builds and basic launch succeeds (best-effort, non-blocking per §6.7); BDD scenarios green; coverage ≥90% on Client.Core; observability emitting; a11y smoke passes on NVDA + VoiceOver; AI Keys tab renders placeholder copy with no storage code present.

### Phase 2 — Remaining Settings tabs (~2-3 weeks)

Sharing, Subscription, Export, Delete Account, Notifications, Appearance. (AI Keys placeholder ships in Phase 1b; real implementation deferred to BYOK un-park — see `2026-05-11-byok-client-agent-parked.md`.) Each tab is a vertical sub-slice with its own `.feature` file.

### Phase 3 — Contacts vertical (~3-4 weeks)

Full CRUD, role assignments, beneficiary types. DataGrid with sortable columns + filter. ContactFormSheet adaptive layout.

### Phase 4 — Assets vertical (~5-7 weeks, splits 4a + 4b)

Largest screen. The SPA's `type-specific-fields.ts` metadata table ports to an `IAssetTypeFieldDescriptor` registry. 12 asset types, beneficiary assignment, CoverageWarning, full CRUD. Requires real Assets CRUD API (AB#672) — no carryover from the SPA's mock `asset-service.ts` shape, which is being discarded along with the SPA.

**Phase 4a — Asset CRUD shell (no upload)** (~3-4 wk). Type registry, all 12 types, beneficiary assignment, CoverageWarning, validation, save/edit/delete. **Does not depend on `Anonymize.Engine.*` NuGets.** Gated only by AB#672 ETA. Statement attachment field is shown but disabled with "Statement upload available in v0.x.y" placeholder.

**Phase 4b — Statement upload with client-side redaction** (~2-3 wk). Wires up `Anonymize.Engine.Client` via `AnonymizeEngine.Auto()` factory, streams `IAsyncEnumerable<EngineEvent>` to a progress UI, uploads the **redacted** artifact only (original never leaves the device). Depends on `Anonymize.Engine.*` v1.0.0 NuGets on nuget.org (§1.5). Gated by engine release tag. Failure modes documented in §1.5 ("Phase 4 consuming-surface"). Fallback if engine slips: Phase 4 ships as 4a only and 4b lands as a point release.

### Phase 5 — Dashboard vertical (~3-4 weeks)

Net worth summary, accounts, activity feed. LiveChartsCore: trend + allocation. Adaptive grid. a11y-fallback data tables for charts.

### Phase 6 — Admin vertical (~1-2 weeks)

AdminDashboard parity. Mostly tables.

### Phase 7 — Hardening & packaging (~4-6 weeks)

- Cross-platform polish: **Win 11 and macOS 13+ are tier-1.** Linux is on-demand v1 (see §6.7) — published as AppImage best-effort, no a11y gate, no SLA.
- a11y matrix completion per tier-1 OS (NVDA on Win, VoiceOver on macOS). Orca (Linux) is a single Phase-7 smoke run, not per-slice. JAWS deferred.
- Performance baselines: cold start, sign-in latency, 1000-item asset list render
- Velopack packaging + auto-update feed (Azure Blob Storage, channels: stable/beta/internal)
- **`Anonymize.Engine.*` NuGet integration verified across all tier-1 RIDs** — `Anonymize.Engine.Client` + 4 `Anonymize.Engine.Runtime.{rid}` packages referenced per shipped RID; sidecar binaries land at `runtimes/<rid>/native/` automatically. NuGet packaging carries Apache-2.0 license metadata (NOTICES/LICENSE inherited from the package), so no manual bundling work needed at this layer — Phase 4b wired this in via standard `<PackageReference>`. Smoke test: redact a sample statement on every tier-1 RID's installer.
- Code signing (Win EV / Azure Trusted Signing) + macOS notarization. The Avalonia client is signed with RAJ Financial credentials. The `Anonymize.Engine.Runtime.{rid}` NuGets ship pre-signed sidecar binaries; macOS notarization runs over the assembled `.app` bundle (Avalonia .app + nested sidecar binaries from the NuGet's `runtimes/` payload). Apple notarization service handles the nested-signed-binary case natively when all binaries have valid signatures.
- CI/CD pipeline for tier-1 RIDs (Win + macOS) on ADO; Linux RID published best-effort (§10)
- Sentry / observability pipeline finalized; consent flow live
- Release notes + first-run UX

### Phase 8 — Beta dogfooding (~4-6 weeks)

Internal first. Then opt-in external beta. Telemetry parity check vs React: dashboard load, asset CRUD success rate, sign-in success rate.

### Phase 9 — Rollout (ongoing)

Native client released as opt-in download. SPA continues. **Minimum 6-month parallel-run.** No forced migration. SPA retired only when criteria in §6.6 are met.

### Total estimate

**9-12 months minimum** with a small team (1 senior engineer + 1 mid + part-time design + part-time QA). Single-owner estimate is **18+ months** if done seriously. Phase 1 is now split: 1a (walking skeleton, ~2-3 wk) + 1b (ProfileTab, ~2-3 wk) = same elapsed time, cleaner gate.

---

## 8. Cross-Cutting Concerns

**TODO sections — flesh out before approval:**

- **8.1 Auth (`Client.Core/Auth/`)** — `EntraAuthService` design; broker on Win (WAM), system browser elsewhere; macOS broker decision; token cache; silent-then-interactive policy.
- **8.2 HTTP / MemoryPack (`Client.Core/Http/`)** — `MemoryPackApiClient` design; Polly retry (1 retry on 5xx/network, no retry on 4xx); error mapping to `ApiException`; JSON fallback; correlation IDs propagated; auth interceptor.
- **8.3 State / data fetching** — per-VM `IsLoading`/`ErrorMessage`/`Items` triad; `IDataCache<,>` over `IMemoryCache` with TTL parity (5 min stale / 10 min expire); global `IExceptionHandler`.
- **8.4 Validation** — FluentValidation; INotifyDataErrorInfo binding; shareable rules with `src/Api/Validators/` only where rules are pure property-checks (no `IServiceProvider`, no async DB resolution). **Sharing audit is a Phase 0 exit gate (§4.4)** — results constrain what can be shared before Phase 1 starts, not during.
- **8.5 Theming** — `ThemeDictionaries`; brand-token port (no pixel-parity goal); RequestedThemeVariant persistence.
- **8.6 Navigation** — Shell `NavigationView`; `ContentControl` + `ViewLocator : IDataTemplate`; URL-state for deep-linking.
- **8.7 Logging** — source-gen `[LoggerMessage]`; reserved EventId ranges in `ClientObservabilityDomains`; file sink (rolling daily, `LocalApplicationData`) + console.
- **8.8 Observability** — `ActivitySource` + `Meter` per module; OTel exporter (decide endpoint in Phase 0); crash reporting.
- **8.9 DTO version handshake** — desktop apps update independently of API. Define min-API-version negotiation: client reads `/api/version` at startup; rejects start if API < min required; warns if API > max known. Wire-version evolution policy: additive-only on the API side; client tolerates unknown fields. Requires `GET /api/version` (see §1.4 API dependencies).
- **8.10 Observability privacy (required by AGENTS.md)** — desktop file logs, crash payloads, and trace tags can contain PII if structured fields are logged unredacted (names, email addresses, account numbers, file paths, profile names). Required from Phase 1a:

  **Structured log field policy (AGENTS.md):**
  - All log message templates use `{UserId}` (opaque ID) not `{UserEmail}` / `{UserName}` / `{DisplayName}`.
  - Path-bearing values (`{InputPath}`, `{OutputPath}`, `{ToolPath}`) logged as `<path>` placeholder OR as their final path segment only.
  - Numeric runs ≥4 digits in any free-form string are redacted to `<num>` before logging.
  - **`{ProfileName}` (pdf-anonymize) is PII-class** — replaced with `{ProfileHash}` (SHA-256, first 12 hex). Same rule applies to any user-named domain object whose name may encode PII.

  **Crash reporting (Sentry or equivalent):**
  - `Sentry.SentryOptions.BeforeSend` hook scrubs known PII fields (allowlist + denylist in `ClientObservabilityDomains.PiiDenylist`). Default policy: drop event if any field matches denylist; never auto-include exception `Message` containing DTO property values.
  - **`BeforeBreadcrumb` hook** mandatory — breadcrumbs (navigation events, HTTP calls, user actions) are a high-PII vector. Strip query strings from URLs, redact path segments matching ID patterns, drop breadcrumbs from `Microsoft.AspNetCore.*` categories that include request bodies.
  - **Trace-tag policy:** `ActivitySource` tags are subject to the same PII rules as logs. Tag keys allowlist lives in `ClientObservabilityDomains.AllowedTraceTags`. Any tag set outside the allowlist is dropped by a `ActivityListener` filter before export. Trace tag values are scrubbed with the same redaction pipeline as logs.
  - **Stderr from subprocesses** (esp. `pdf-anonymize`) is sanitized before logging — see §6.5 sanitization rules. Never log raw stderr.
  - Crash reporting opt-in: first-run dialog asks user consent before Sentry is initialized. Consent stored in `LocalApplicationData/RajFinancial/consent.json`. `appSettings.json` key: `Telemetry:CrashReportingEnabled` (default `false`).
  - **Test-only override for the Phase 1a crash-hook gate:** environment variable `RAJ_CLIENT_CRASH_REPORT_FORCED=1` bypasses the consent dialog and initializes the crash sink with an in-memory mock transport. Used ONLY by the Phase 1a Reqnroll scenario verifying "crash hook fires and reports on test exception." Production code paths refuse to honor the env var in `Release` builds (compile-time `#if DEBUG` guard or check assembly attribute).

  **File logs:**
  - Rolling daily, max 7 days, `LocalApplicationData/RajFinancial/logs/`. No sync to any remote without user opt-in.
  - **Size-cap purge that works when app never re-launches (tier-1 OSes only):** purge logic runs in two places — (a) on app startup (in-process), AND (b) via a daily-cadence OS scheduler entry **installed by the platform installer's post-install hook**, NOT by the app's first-run flow. Specifically:
    - **Windows (MSI / Velopack):** post-install creates a Task Scheduler entry `RajFinancialLogPurge` running `tools/log-purge.exe --max-age-days 7 --max-bytes 104857600` daily at user login + every 24h thereafter; survives uninstall via the installer's uninstall hook removing it
    - **macOS (.pkg / Velopack):** post-install drops a `~/Library/LaunchAgents/com.rajfinancial.client.logpurge.plist` (StartCalendarInterval daily) executing the same purge binary
    - **Linux AppImage (on-demand v1 — see §6.7): NO RELIABLE POST-INSTALL HOOK.** AppImage is a single executable file with no installer process; nothing runs at "install time" because there is no install step beyond `chmod +x`. **Known limitation, explicitly accepted in v1:**
      - Purge runs only on app launch (in-process path (a) above)
      - A user who downloads the AppImage but never opens it accumulates **zero** logs (no app code ever ran) — benign by accident, but worth noting
      - A user who opens it once then never re-launches accumulates logs only from that single session; in-process purge on next launch (if it ever happens) catches them
      - **User-visible warning surfaced in-app on Linux first launch:** Settings → Security → "Log retention on Linux: logs are purged when the app is launched. If you stop using the app, residual logs may persist in `~/.local/share/RajFinancial/logs/` until manually deleted." Also documented in the Linux install guide.
      - .deb / .rpm packaging — when Linux first-class follow-up activates per §6.7 — gains the proper `postinst` / `%post` hook installing a `systemd --user` timer. Until then, this gap is accepted.
    - **Rationale:** installing the scheduler from first-run leaks logs from anyone who installs but never opens the app. The installer is the only point at which we are guaranteed to run, so it owns the lifecycle. AppImage doesn't have that point on Linux, so v1 accepts the gap rather than papering over it with a first-run install that has the original bug.
  - Hard cap: 100MB across all log files; oldest-first deletion if exceeded.
  - `tools/log-purge.{exe,binary}` is a tiny standalone executable shipped in the installer — no .NET runtime requirement, no Avalonia dependency. Decouples log hygiene from app lifecycle.

  **Telemetry data residency:** Sentry retention per Sentry project config (target: 30 days, default Sentry minimum). File logs purged after 7 days. Document the retention policy in user-facing privacy notice; refresh annually.

  **Cross-references:** AGENTS.md Logging section (structured field PII rules), §6.5 (subprocess stderr sanitization), §11 risk matrix (PII leak via crash report).

---

## 9. Testing Strategy (AGENTS.md compliant)

| Layer | Tooling | Mandate |
|---|---|---|
| BDD per slice | Reqnroll `.feature` files in `tests/Client.Tests.Bdd/Features/` | **REQUIRED first** before implementation |
| ViewModels (`Client.Core`) | xUnit + AutoFixture + NSubstitute | 90% coverage gate |
| Validation rules | xUnit | Per slice |
| Architectural conventions | NetArchTest in `Architecture.Tests` | Forbid Avalonia refs from `Client.Core` |
| Visual smoke / interaction | Avalonia.Headless + Avalonia.Headless.XUnit | Per slice |
| End-to-end | **Phase 0 exit gate** — tool selected from: Playwright .NET (desktop/Chromium-only path, limited), Appium (WinAppDriver + Mac2 driver), FlaUI (Win only). **Avalonia.Headless is explicitly NOT eligible** — it runs in-process with a fake windowing layer, exercises no real OS integration (single-instance, URI scheme, MSAL broker, keychain), and cannot satisfy Phase 7 cross-platform gates. Use Headless for integration tests of the ViewModel↔View binding layer; use a real-OS driver for E2E. Decision required before Phase 1a starts. | Per-slice E2E from Phase 1b (Walking Skeleton in Phase 1a has no UI surface to E2E); cannot defer past Phase 1b per AGENTS.md |
| a11y matrix | Manual + AccessKit (when stable) | NVDA + VoiceOver per slice. **Orca (Linux) is on-demand v1** (§6.7) — no per-slice gate; smoke run at Phase 7 only. JAWS deferred to Phase 7 or post-GA. |
| Performance | Manual baselines from Phase 5 onward | Cold start, sign-in latency, 1000-item asset list |

---

## 10. CI/CD

**Platform: Azure DevOps Pipelines.** The existing API track is already on ADO; Plan A keeps the desktop build on the same platform. The cost model is materially different from GitHub Actions — ADO uses flat parallel-job pricing (~$40/parallel-job/month, unlimited minutes, any OS), not GitHub's 10x macOS multiplier. **Estimated cost for tier-1 release pipeline: ~$80/mo** (2 parallel jobs cover Win signing + macOS notarization + 4-RID publish comfortably).

Plan A adds these capabilities on top of the existing API pipeline:

- **Windows Microsoft-hosted agent** for `signtool` / Azure Trusted Signing API call
- **macOS Microsoft-hosted agent** for `codesign` + `notarytool submit` (Apple notarization)
- Tier-1 RID publishes per release: `win-x64`, `osx-arm64`, `osx-x64`
- Tier-2 (best-effort, see §6.7): `linux-x64` AppImage; non-blocking on release
- Velopack publish step (delta updates) → Azure Blob Storage feed
- Apple credentials in ADO secure files (App Store Connect API key)
- Trusted Signing identity in ADO service connections
- **`pdf-anonymize` bundle fetched as pipeline artifact** from upstream repo's published release; integrity verified against pinned hash (§6.5)
- **Secret rotation:** Apple notarization API key rotated annually; signing cert per cert expiry; ADO PATs rotated quarterly. Procedure documented in `docs/runbooks/desktop-pipeline-secret-rotation.md` (TODO — write before Phase 7).

**Not on the table:** GitHub Actions migration. The cost delta (~10x for macOS) and the operational split with the existing API track make ADO the obvious choice.

---

## 11. Risk Matrix

> **v9 note (2026-05-13):** Rows below that reference `pdf-anonymize` / AGPL / PyInstaller bundle integrity / Artifex commercial PyMuPDF fallback / sibling-binary signing concerns are **superseded** by the §1.5 NuGet integration path. Anonymizer distribution is `Anonymize.Engine.*` NuGets on nuget.org; sidecar binaries are pre-signed upstream and carried inside the RID-specific NuGet's `runtimes/<rid>/native/` payload. Specifically: **rows "AGPL §13 / mere-aggregation challenge", "`pdf-anonymize` PyInstaller bundle fails on a target platform", and "Supply-chain: `pdf-anonymize` bundle tampered between upstream build and our installer" are dissolved or replaced by the §11 "`Anonymize.Engine.*` NuGets not yet released" row.** The Apple-notarization row's "embedded-binary rejection" concern still applies but is now handled by the NuGet upstream pre-signing the sidecar binaries, not by the Avalonia client's own signing pipeline. Retained below verbatim for revision history.

| Risk | Likelihood | Impact | Mitigation |
|---|---|---|---|
| SPA retirement timeline slip (Phase-5+) — replacement decided (§1.3) but SPA-retirement schedule is unbounded | Med | Low | Out of Plan A scope; tracked separately once Phase 4 GA lands. ≥6-month parallel-run window (§6.6) is the safety net. Plan A is unaffected. |
| AGPL §13 / mere-aggregation challenge for bundled `pdf-anonymize` | Low | Med | Scope narrowed: client is proprietary; AGPL exposure is sibling-binary only (§6.5). Counsel review focused only on (a) subprocess isolation = mere aggregation, (b) §13 inapplicable to local CLI, (c) NOTICES sufficient. Fallback: license commercial PyMuPDF from Artifex (~low-$k/yr) and re-license `pdf-anonymize` permissively. **SUPERSEDED by §1.5 NuGet path; engine is Apache-2.0; this row is dissolved.** |
| `pdf-anonymize` PyInstaller bundle fails on a target platform (macOS notarization, Linux glibc drift) | Med | Med | Build the bundle in CI on all 4 target RIDs in Phase 0; verify each runs in a clean VM. Fallback: ship `pdf-anonymize` as separate optional download for the affected platform. **SUPERSEDED — Anonymize.Engine.Runtime.{rid} NuGets carry pre-built sidecars; upstream owns RID validation.** |
| Code-signing cert procurement delays GA | High | High | Start procurement Phase 0 (4-8 week lead times). Unsigned beta channel for dogfooding. |
| Apple notarization rejection on first attempt | Med | Med | Run notarization end-to-end on a Phase-1 build. **v4 mitigates embedded-binary rejections by signing all embedded binaries** (including `pdf-anonymize` and `log-purge` — see §6.5 Signing posture and §8.10 log purge); remaining risk is hardened-runtime entitlement mistakes, code-signing identity expiry, or Xcode toolchain drift between local builds and CI. Likelihood downgraded from High → Med. |
| CIAM authority URL changed since GA | Med | Med | Phase 0 spike confirms current pattern. |
| macOS WAM broker absent (no app SSO) | Med | Low | System browser fallback documented; users sign in per-app session. |
| Visual identity gap (Tailwind → Avalonia) | High | Med | "Consistent brand identity" goal, not pixel parity. No screenshot gates. |
| LiveChartsCore a11y gaps on screen readers | High | Med | Data-table fallback per chart. |
| FluentAvalonia / Semi.Avalonia breaking releases | Med | Med | Pin versions; review release notes per upgrade. Avalonia 12 transition watched. |
| MemoryPack version drift between Shared and client | Low | High | Pin via `Directory.Packages.props`. |
| Wire-version mismatch (client updates independently of API) | High | Med | Min-API-version handshake at startup (§8.9). |
| BDD harness adoption slow | Med | Med | First Reqnroll feature file in Phase 1; reference template for subsequent slices. |
| 9-12 month estimate slips | High | Med | Phase gates with stakeholder review; cut scope (defer Admin, Linux) before extending. |
| macOS Gatekeeper blocks beta builds | High | Low | Notarize beta builds (cheap). Document "right-click → Open" fallback. |
| Windows SmartScreen reputation low for first weeks | High | Low | EV cert mitigates; warm reputation with internal builds; document user click-through. |
| MSAL token cache corruption recovery | Med | Med | Catch + clear + force re-sign-in; telemetry. |
| Parallel-run cost (SPA + native) exceeds budget | Med | High | Phase 0 cost estimate; budget approval before commit. |
| `Sentry.Avalonia` doesn't exist; manual hookup miss | Low | Low | Done — base `Sentry` + explicit handlers; or OTel pipeline. |
| `Projektanker.Icons.Avalonia.Lucide` doesn't exist | Done | — | Switch to direct Lucide SVG imports OR FontAwesome. Decision pending. |
| **API dependency slip** — `GET /api/version` (AB#671) or Assets CRUD (AB#672) ETA misses Phase 4 window (§1.4) | Med | High | Tracked under parent Feature **AB#670** with child Tasks AB#671/672/673 (filed 2026-05-12); track in API track standup; **Phase 4 cannot start without AB#672 ETA confirmed**. Fallback: ship Phase 4 assets UI against stubbed local data, then swap to real API in a follow-up. AB#673 (`GET /api/ai/tools`) is BYOK-parked and not on Plan A's critical path. |
| **`Anonymize.Engine.*` NuGets not yet released** (§1.5) — `Anonymize.Engine.Client` + 4 `Anonymize.Engine.Runtime.{rid}` packages need engine `v1.0.0` tag and `nuget-runtime-publish.yml` run. **Gates Phase 4b only (statement-upload UX); Phase 4a (asset CRUD without upload) unblocked.** | Med | Med | License + architecture + API + consuming-phase all locked (Apache-2.0, `net8.0;net10.0`, NDJSON sidecar, nuget.org, Phase 4b). Gate Phase 4b on "5 NuGets on nuget.org at `1.0.0`+"; split Phase 4 into 4a (no-upload asset CRUD) + 4b (statement upload) so Phase 4 can start independently of the engine release. Fallback if engine slips past Phase 4a completion: ship Phase 4 without upload UX and add 4b as a point release. The §8.10 log-field/scrub-helper redaction (text-only) is unaffected by this risk. Risk Med/Med because only engine release ETA remains unknown. |
| **Deep-link injection / protocol-handler hijack** — adversary registers `rajfinancial://` on victim machine or crafts malicious URI to trigger unsafe nav | Low | High | Route restricted to `ClientUrls.KnownRoutes` (no ID-bearing routes in v1 — see §6.3); structural URI hygiene enforced (scheme match, no embedded credentials); payload never deserialized as user input; security telemetry event on rejection. Server-side authz is authoritative for any API call the landed view makes — client deep-link gate is UX, not security. |
| **Supply-chain: `pdf-anonymize` bundle tampered between upstream build and our installer** | Low | High | CI pins upstream release version + SHA-256 of the binary; pipeline rejects fetch on hash mismatch. Client runtime computes bundle hash on first invocation per session and emits telemetry mismatch event (warn, not block — required for AGPL substitution). Documented in §6.5. **SUPERSEDED — NuGet supply-chain (Anonymize.Engine.* on nuget.org) is the new attack surface; standard NuGet package-signature + `<PackageReference>` version pinning + `packages.lock.json` apply; AGPL substitution carve-out no longer required.** |
| **E2E coverage gap** — Phase 0 E2E tool decision punted or chosen tool can't drive real OS integration (URI scheme, MSAL broker, keychain) | High | Med | E2E tool is a Phase 0 EXIT gate, not a Phase 1 task (§4.4, §9). **Avalonia.Headless is explicitly disqualified for E2E** — too in-process to exercise the integration surfaces Phase 7 needs. If no real-OS driver works on macOS, that is itself a Phase 0 escalation; the plan cannot proceed to executable status with no E2E path. |

---

## 12. Acceptance Criteria (v1 GA)

- [ ] All authenticated SPA pages have Avalonia parity on tier-1 OSes (Dashboard, Admin, Assets, Contacts, Settings + all subtabs)
- [ ] Deep-link parity preserved for the 7 deep-linkable SPA destinations (per §4.4 audit / §6.3 table)
- [ ] Sign-in via Entra External ID works on Windows + macOS (tier-1); Linux published as AppImage best-effort (§6.7)
- [ ] All current SPA locales supported, no regression (per §4.4 audit: `en` only in v1)
- [ ] WCAG 2.1 AA smoke pass per slice on tier-1 OSes (NVDA on Win, VoiceOver on macOS); Orca (Linux) is a single Phase-7 smoke, not per-slice; JAWS deferred
- [ ] Crash-free sessions >99.5% over 8 weeks of beta
- [ ] Signed installers for `win-x64` and `osx-arm64` (incl. `osx-x64`); auto-update via Velopack verified; Linux AppImage published best-effort
- [ ] Source-gen `[LoggerMessage]` everywhere; CA1848/CA1873 clean; no magic strings (verified by Roslyn analyzers / arch tests)
- [ ] BDD `.feature` files cover every shipped slice
- [ ] **Coverage ≥90% on `Client.Core` AND ≥90% on `Client.App`** per AGENTS.md. `Client.App` coverage is achieved via `Avalonia.Headless` + `Avalonia.Headless.XUnit` integration tests for XAML bindings, `ViewLocator`, code-behind, and `DataTemplates` — not unit tests on `.axaml.cs`. **No 80% waiver.** If the chosen Headless test setup cannot reach 90% on `Client.App`, the gap is filled by real-OS E2E tests from the Phase 0 tooling decision counting toward coverage via coverlet's process-attach mode, OR by raising the Phase 7 effort budget. The number does not move; the means of hitting it is the engineering question.
- [ ] Architecture tests forbid Avalonia refs from `Client.Core`
- [ ] DTO version handshake working; wire-version negotiation tested
- [ ] React SPA continues running; rollback plan tested; 6-month parallel-run window honored
- [ ] First-run data-reset behavior documented in release notes
- [ ] ~~`pdf-anonymize` AGPL compliance items in §6.5 all checked: NOTICES, LICENSE, pinned source archive at stable URL, re-sign instructions, signed binary, advisory hash check~~ **SUPERSEDED by §1.5**: `Anonymize.Engine.*` NuGet license metadata (Apache-2.0) auto-surfaces via NuGet ecosystem; sidecar signing handled upstream; no per-RID re-sign or source-archive bundling required on consumer side
- [ ] Counsel sign-off on §13 #13 (license posture) recorded in ADR 0004

---

## 13. Open Questions / TODOs for Stakeholders

All require sign-off before plan A leaves DRAFT SKELETON status:

1. **Strategic premise** (§1.3) — RESOLVED 2026-05-13: replacement decided by owner. SPA-retirement timeline = Phase-5+.
2. **Named owner** — currently `_TBD`
3. **Linux OS support** — RESOLVED. **On-demand v1** (§6.7): AppImage published per release, no a11y/QA gate, no SLA. Full first-class Linux work catalogued as a follow-up plan in §6.7 for activation when demand signal materializes.
4. **Locale enumeration** — RESOLVED via §4.4 audit. `en` only. No open question.
5. **SPA routes — deep-link requirement per route** — RESOLVED. 12 entries → 7 deep-linkable destinations (§4.4 audit + §6.3 table). No open question.
6. **Avalonia version baseline** — v11 or v12? Phase 0 spike (§4.3)
7. **macOS broker decision** — Company Portal or system-browser fallback? Phase 0 spike (§4.3)
8. **Crash-reporting destination** — Sentry (base + manual hooks) or existing OTel pipeline? Affects §8.10 consent UX
9. **End-to-end tooling** — Phase 0 exit gate (§4.4 short audit); Playwright .NET / Appium (WinAppDriver + Mac2) / FlaUI. **Not** Avalonia.Headless-only — that's unit/integration, not E2E.
10. **First-run UX** — fresh sign-in (recommended) vs. bridge migration?
11. **Parallel-run cost approval** — minimum 6 months dual hosting; estimate from macOS CI audit §4.4
12. **Code-signing cert path** — Windows EV cert ($300-500/yr) vs. Azure Trusted Signing ($10/mo+); Apple $99/yr — owner + payment
13. **License** — partially resolved. Working assumption: Avalonia client ships proprietary/closed-source. The previous AGPL-bundling concern for the anonymizer is **dissolved** (the engine relicenses to Apache-2.0 per §1.5; subprocess-isolation-as-aggregation legal cover is no longer required). Open counsel question: (a) Avalonia binary's overall licensing posture against bundled dependencies (Avalonia framework MIT, CommunityToolkit MIT, Tesseract Apache-2.0 — all permissive). (b) End-user EULA template. (c) Privacy policy alignment for the client-side OCR + optional local-AI surfaces. Likely uncomplicated given all bundled deps are now permissive, but counsel still owns the sign-off. (Was: AGPL `pdf-anonymize` subprocess isolation analysis.)
14. **EventId range allocation** — `30000-39999` + `40000-49999` proposed; confirm against current API allocations
15. **macOS CI runner cost** — RESOLVED. Per §4.4 audit: ADO macOS-hosted agents priced flat (~$40/parallel-job/mo, unlimited minutes, any OS). Tier-1 pipeline ~$80/mo for 2 parallel jobs. Existing API track is on ADO; no migration needed. (§10)
16. **Icon library** — Lucide SVGs imported directly vs. FontAwesome via `Projektanker.Icons.Avalonia`; decision unblocks Phase 1a Assets scaffold
17. **`GET /api/version` ADO Task** — RESOLVED. Filed as **AB#671** under parent Feature **AB#670** on 2026-05-12 (§1.4).
18. **`Anonymize.Engine.*` NuGet readiness** (§1.5) — owner-authored. **License, target frameworks, public API shape, NuGet feed, AND consuming phase all RESOLVED** per the `~/repos/anonymize` plan dated 2026-05-13 + owner decision 2026-05-13: Apache-2.0 (relicensed from AGPL-3.0), multi-targets `net8.0;net10.0`, NDJSON protocol with typed C# `IAnonymizeEngine` interface, published to nuget.org as `Anonymize.Engine.Client` + 4 `Anonymize.Engine.Runtime.{rid}` packages, consumed by **Phase 4b statement-upload flow on Assets screens** (Phase 4 splits into 4a no-upload CRUD + 4b upload-with-redaction). **Remaining stakeholder gates:** (a) ETA for engine `v1.0.0` release tag + `nuget-runtime-publish.yml` run (gates Phase 4b only); (b) protocol-version negotiation strategy (mirror §8.9 DTO-version-handshake — min/max protocol version pinned per Avalonia client release); (c) Ollama optional-AI surface deconfliction with Plan A's AI Ask feature (Phase 4b can punt to deterministic-rules-only and revisit when AI Ask unparks); (d) installer-size budget impact in §6.7 / §10 (~50 MB per shipped RID for sidecar + bundled Tesseract); (e) server-side `Statement-Redacted: true` metadata / acceptance contract — file as a child Task of AB#670 (API track) once Phase 4b is scheduled. Parent Feature **AB#TBD** (consumer-side) to be filed once engine release ETA exists.


**Note:** AI Keys tab Phase 1 question is resolved — tab ships as placeholder in Phase 1b with no key-storage code (§7 Phase 1b). Removed from open questions.

---

## 14. References

- v0 (archived, do not execute): `docs/plans/2026-05-11-avalonia-native-implementation-plan-v0-archived.md`
- BYOK design (parked): `docs/plans/2026-05-11-byok-client-agent-parked.md`
- Umbrella AI Platform plan: `docs/plans/2026-04-26-ado-restructure-ai-platform.md`
- Active B2 work (independent): `docs/plans/2026-05-11-b2-pr-e-ac7-synthetic-tests.md`
- Repo standards: `AGENTS.md`
- Shared contracts: `src/Shared/RajFinancial.Shared.csproj` (audited clean)
- React SPA pages (parity targets): `src/Client/src/pages/`
- React SPA API client (parity for `MemoryPackApiClient`): `src/Client/src/services/api-client.ts`
- React SPA MSAL config (port reference): `src/Client/src/auth/authConfig.ts`
