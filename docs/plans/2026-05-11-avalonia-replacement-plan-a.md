# Plan A — Avalonia Desktop Client (replacement)

**Status:** DRAFT SKELETON v9.1 (2026-12-17 addendum below) — replacement-vs-companion strategic decision resolved by owner on 2026-05-13 (**replacement chosen**); §0, §1.3, §6.4, §11, §13 #1 updated accordingly. External package dependency tracked in §1.5: the `Anonymize.Engine.*` NuGet family ([jamesconsultingllc/anonymize](https://github.com/jamesconsultingllc/anonymize)) — license / architecture / API / feed were locked on 2026-05-13 (Apache-2.0, `net8.0;net10.0`, NDJSON sidecar, nuget.org) but **are superseded as of 2026-12-17**: the engine is now `net11.0` only, in process by default, under a proprietary commercial license (since 2026-11-28), and published to a private LAN BaGetter feed (see the drift note in §1.5 and AB#1126); **consuming phase = Phase 4 statement uploads on Assets screens** (owner-decided 2026-05-13); the engine license is not a constraint (owner decision 2026-12-17, see §13 #13); the framework and hosting decision, engine release ETA and 4 sub-gates (protocol negotiation, Ollama deconfliction, installer-size budget, server-side `Statement-Redacted` API implementation of the contract locked in §1.4) remain — see §13 #18.
**Date:** 2026-05-13 (v9 revision — replacement decision recorded; `Anonymize.Engine.*` dependency resolved-pending-release; consuming phase = Phase 4. **Scope of v9 stakeholder-list movement:** §13 #1 RESOLVED, §13 #13 simplified, and §13 #18 updated to mark consuming-phase resolved while retaining 5 remaining sub-gates (ETA, protocol negotiation, Ollama deconfliction, installer-size budget, `Statement-Redacted` API implementation of the §1.4 contract). The other §13 items (#2, #6–#12, #14, #16) are unchanged and remain open — see §13 for the authoritative list.) **Updated:** 2026-12-17 (v9.1 — engine drift, ADO backfill and the owner's license decision; see the v9.1 addendum.)
**Owner:** _TBD (named owner required before approval)_
**Reviewers:** Claude, GPT-5.5 (joint v0 → rejected predecessor; v1 → 10-item list; v2 → 18-item list; v3 → 11-item list; v4 → 8-item must-fix; v5 → 3-item must-fix; v6 → 1-item must-fix; v7 → APPROVE AS DRAFT SKELETON; v8 → ADO IDs filed; **v9 records replacement decision + `anonymize` NuGet blocker**)

### v9.1 addendum (2026-12-17)

1. **ADO backfill.** The two `AB#TBD` placeholders for the `Anonymize.Engine.*` dependency are filed: consumer-side Feature **AB#1124** (statement redaction, Phase 4b) and the `Statement-Redacted` Task **AB#1127** under AB#670. §1.4, §1.5 and §13 #18 now cite them. AB#1124 also has client Tasks **AB#1129** (statement redaction service, fail-closed) and **AB#1130** (OS credential-store salt provider), and spike **AB#1126** (engine contract reconciliation).
2. **Engine drift note** added to §1.5, tracked by spike **AB#1126**. The engine (read at `origin/develop` commit `e742ecc7`, 2026-12-17) targets `net11.0` only, runs in process by default with an optional sidecar, speaks NDJSON protocol v2.0, is published to a private LAN BaGetter feed over plain HTTP (with `JamesConsulting.Facets` from Azure Artifacts), and since **2026-11-28** is under a proprietary commercial license (which the owner will change for RAJ Financial use; see item 3). The Apache-2.0, `net8.0;net10.0`, PyInstaller-sidecar, protocol-v1 and nuget.org statements in this plan describe the 2026-05-13 plan. The places that drive work are marked where they appear (Status line, §1.5, §4.2, the client-license and dependency sections, §7, §8.10, §10, §11 and §13); where any unmarked text disagrees, the drift note in §1.5 wins until AB#1126 resolves it. The replacement decision itself is not changed.
3. **License is not a constraint (owner decision, 2026-12-17).** The engine's current LICENSE (since 2026-11-28) forbids redistribution (section 4(a)) and hosted use (section 4(b)) without a commercial license. The engine's owner, who also owns RAJ Financial, will change the license so RAJ Financial can use the engine in the client and on the server. The only follow-up is housekeeping: land that change in the engine repository before the first release that ships the engine (§4.2, §13 #13 and #18).
4. **AI prompt redaction track.** §1.5 deferred "AI Ask redact-before-send" to a separate AI track. That track is now Feature **AB#1125** under Epic AB#393, with spike AB#1128. It also covers the existing `POST /api/ai/ask/multimodal` attachments. It does not change Plan A scope.
5. Design detail: [Anonymize engine integration](2026-12-17-anonymize-engine-integration.md).

### v8 → v9 change-log

1. **Strategic premise resolved (§1.3).** Owner decided **replacement** on 2026-05-13. The 1-pager that v7→v8 listed as a stakeholder blocker is no longer needed — the data-gathering exercise was an input to *make* the decision, and the decision is now made. SPA retirement timeline now becomes a Phase-5+ deliverable (was "indefinite parallel-run").
2. **§0 scope row** rewritten to drop "decision pending."
3. **§6.4 ADR 0004** still required, but now ratifies replacement (not "leading candidate is companion").
4. **§11 risk row** rewritten: the unresolved-strategic-premise risk is closed; replaced with "SPA retirement timeline slip" (Phase-5+ scope risk).
5. **§13 #1 RESOLVED.** This closes the strategic-premise blocker that v7→v8 had flagged as a fresh kickoff gate; the unrelated, longer-standing §13 items (#2 named owner, #6–#12, #14, #16) are unchanged. §13 remains the authoritative stakeholder list — do not infer a global count from this entry.
6. **New §1.5 "External package dependencies"** added: tracks the **`Anonymize.Engine.Client`** + 4 **`Anonymize.Engine.Runtime.{rid}`** NuGets (repo [jamesconsultingllc/anonymize](https://github.com/jamesconsultingllc/anonymize), rename in progress from `pdf-anonymize`). Per the anonymize repo's own plan dated 2026-05-13: engine **relicensed Apache-2.0** (was AGPL-3.0, sole-author = clean unilateral relicense), targets `net8.0;net10.0`, published to **nuget.org public**, NDJSON-over-PyInstaller-sidecar architecture with typed C# `IAnonymizeEngine` interface. License/architecture/API/feed all **locked** (as of 2026-05-13; superseded in part 2026-12-17, see the v9 addendum above); remaining gates are engine `v1.0.0` release ETA + 4 sub-gates (protocol negotiation, Ollama deconfliction, installer-size budget, server-side `Statement-Redacted` API implementation of the contract locked in §1.4) tracked authoritatively in §13 #18. §11 risk row added (Med/Med — downgraded from initial High/High once the anonymize plan resolved most TBDs). §13 #18 (authoritative) tracks the remaining `Anonymize.Engine.*` sub-gates; this v9 entry intentionally does not enumerate them here — see §13 #18 and change-log entry #9 below for the post-consuming-phase-resolution list.
7. **§13 #13 license question simplified.** The AGPL subprocess-isolation analysis is dropped (the engine was Apache-2.0 at the time; superseded 2026-12-17, it is now a proprietary commercial license). Counsel sign-off on the Avalonia binary's overall posture still required, but the question is materially easier. (Superseded: the engine went proprietary on 2026-11-28, and on 2026-12-17 the owner decided to relicense it for RAJ Financial use; see §13 #13.)
8. **Plan-side scrub of `asset-service.ts` references:** §1.4 / §6.2 / §7 reworded — the SPA's mock asset-service is being discarded along with the SPA, so there is no carryover; AB#672 still required for Phase 4 regardless.
9. **Consuming-phase locked: Phase 4 statement uploads (owner-decided 2026-05-13).** §1.5 expanded with Phase 4 consuming-surface details (original-never-leaves-device redaction guarantee, failure modes, API-contract implications). §7 Phase 4 split into 4a (asset CRUD shell, no engine dependency) + 4b (statement upload with client-side redaction, gated on engine release). §7 Phase 7 packaging notes updated to reflect NuGet-based sidecar distribution (no more manual `pdf-anonymize` bundle fetching; AGPL signing carve-out dropped since engine is Apache-2.0). §11 risk row updated to gate Phase 4b only, not Phase 4 as a whole. §13 #18 marks "consuming phase" gate RESOLVED; remaining gates are engine release ETA + protocol negotiation + Ollama + installer-size + server-side `Statement-Redacted` API implementation (the contract itself is locked in §1.4).
10. **AGPL / pdf-anonymize cleanup pass (2026-05-13, owner-directed: "don't have things we aren't going to do or done elsewhere").** Deleted the entire legacy §6.5 AGPL/PyInstaller/Artifex-fallback analysis (~90 lines) and replaced it with a 4-line pointer to §1.5; deleted the §11 v9 SUPERSEDED-rows banner paragraph and the three superseded risk rows themselves (AGPL §13 mere-aggregation, PyInstaller bundle failure, supply-chain pdf-anonymize tamper); deleted the §10 `pdf-anonymize` pipeline-artifact-fetch bullet (NuGet restore handles it); deleted the §4.3 pdf-anonymize packaging spike row (upstream owns it); deleted the §12 SUPERSEDED AGPL-compliance checklist line; deleted the §4.2 AGPL counsel narrow-scope task (replaced with permissive-deps + EULA + privacy counsel item routed through §13 #13). Renamed §6.1 `Tools/` comment, §8.10 `{ProfileName}` rule, §8.10 stderr-sanitization clause, §11 Apple-notarization row, §13 #13 wording, §3.8 anonymizer integration-test description. Strict rule: in-place historical change-log entries from v1-v8 (§1.2 "v2 → v3 change-log" and similar) are RETAINED as audit trail and NOT modified.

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
2. **§6.3 ID-route stragglers removed.** The `/assets/123` example in the technical-approach section is now non-ID (`rajfinancial://app/assets` — see §6.3 canonical deep-link form below); the deep-link validator's `AssetId` allowlist rule is dropped — validating an ID-typed parameter on a route table that doesn't expose IDs was incoherent. Validator now only enforces "route ∈ `ClientUrls.KnownRoutes`" + structural URI hygiene + fixed `app` authority.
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
6. **#6 §6.3 deep-link test scenarios** corrected — ID-bearing URIs (`rajfinancial://app/assets/123` or earlier authority-form variants) removed. SPA has no `/assets/:id` route; asset/contact detail is intra-app drill-down, not URL-addressable. Test scenarios now use only the 7 SPA-parity destinations from the §4.4 audit, all in the canonical `rajfinancial://app/<route>` form (see §6.3).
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

This desktop client **replaces** the React SPA (decided 2026-05-13 — see §1.3). Both ship in parallel during the migration; SPA retirement is gated on the ≥6-month parallel-run window in §6.6 closing successfully and is a Phase 5+ deliverable, not part of this plan.

### Non-goals (client-driven)

- Browser / WASM target (deferred indefinitely)
- Mobile (iOS/Android — deferred)
- Offline / local-first sync
- **API changes driven by this client** — the client adapts to existing contracts. (Note: four server-side additions are required as unblocking dependencies — three new endpoints plus one request-header / metadata contract; see §1.4.)
- Plugin platform (deferred to future plan B)
- BYOK agent (parked)
- Local AI processing surface beyond what the React SPA already does (deferred to future plan)
- Pixel-perfect parity with React SPA

### 1.3 Strategic premise — replacement (decided 2026-05-13)

**Decision recorded:** The Avalonia desktop client **replaces** the React SPA. Both ship in parallel during the migration; the SPA is retired once Plan A reaches GA and the ≥6-month parallel-run window (§6.6) closes successfully. SPA-retirement scheduling is a Phase-5+ deliverable, not part of this plan.

Rationale captured in ADR 0004 (§6.4). The 1-pager that v7→v8 listed as pending is no longer required — the data-gathering exercise was an input to *make* this decision, and the decision is now made. Risk of "wrong call" is bounded by the parallel-run window: if the desktop client fails to reach GA quality, the SPA is still running and is the rollback path.

This does not change Phase 0–4 phasing or acceptance criteria. It only resolves what comes after Phase 4 GA.

### 1.4 API dependencies (not API changes)

The client does not drive API design. However, four server-side additions are required before specific phases can complete:

| Endpoint | Required by | Status |
|---|---|---|
| `GET /api/version` | §8.9 DTO version handshake | **AB#671** (child of parent Feature **AB#670**). 1-day server change. Returns `{ apiVersion, minClientVersion, dtoSchemaHash }`. |
| Assets CRUD API | Phase 4 | **AB#672** (child of parent Feature **AB#670**). Confirm ETA before Phase 4 starts. Required for the assets UI to load real data instead of stubs. |
| `GET /api/ai/tools` | BYOK un-park (not this plan) | **AB#673** (child of parent Feature **AB#670**). 1-day server change; file-now-execute-on-BYOK-un-park. |
| `Statement-Redacted: true` request-header / metadata contract on the asset-statement upload endpoint(s) | Phase 4b statement uploads (§1.5, §13 #18 sub-gate (e)) | **AB#1127** (child Task of parent Feature **AB#670**, filed 2026-12-17; scheduling of Phase 4b stays gated on the `Anonymize.Engine.*` release ETA). Server contract: accept the header on uploads from the Avalonia client, store the flag on the upload record, surface it in admin/audit views. Detailed design lives with the API track; Plan A only depends on the header being honored. |

Parent Feature **AB#670** — "Avalonia Desktop Client — API Dependencies" — tracks all four (AB#671, AB#672, AB#673 already filed; the `Statement-Redacted` Task is AB#1127, filed 2026-12-17).

These are tracked here because they affect plan sequencing but are owned by the API track. The "no API changes" non-goal means the client does not dictate endpoint design — it doesn't mean these endpoints already exist.

### 1.5 External package dependencies

Beyond the server-side API additions in §1.4, Plan A consumes a first-party SDK authored outside this repo:

| Packages | Source repo | Consumed by | Required by | Status |
|---|---|---|---|---|
| **`Anonymize.Engine.Client`** (pure-managed C# wrapper, multi-targets `net8.0;net10.0`) + **`Anonymize.Engine.Runtime.{rid}`** × 4 (RID-specific NuGets carrying the PyInstaller sidecar + bundled Tesseract, one per `osx-arm64` / `osx-x64` / `win-x64` / `linux-x64`; per-RID builds conditionally reference only the matching `Anonymize.Engine.Runtime.<rid>` package, not all four — see "Sidecar binary distribution" below and §7 Phase 7 — keeping each installer's sidecar payload at ~50 MB. Linux is best-effort per §6.7.) **Superseded in part 2026-12-17:** target frameworks, the PyInstaller sidecar and the ~50 MB figure no longer match the engine; see the drift note below and AB#1126. | [jamesconsultingllc/anonymize](https://github.com/jamesconsultingllc/anonymize) (Python engine + .NET SDK in the same monorepo as of 2026-05-13; the engine is now a .NET engine, see the drift note below; rename from `pdf-anonymize` in progress) | This repo's Avalonia client (third-party consumer pattern — same path the owner's sister "Anonymize Desktop" app takes; "eat our own dogfood" called out in the anonymize plan §H) | **Phase 4 — statement uploads on Assets screens** (owner-decided 2026-05-13). User uploads brokerage / bank / lender PDF/CSV/XLSX statements during Phase 4 asset entry; the client runs each file through `Anonymize.Engine.Client` to **redact PII before upload** so what hits the server is scrubbed. Share-with-Advisor exports (Phase 5+) and AI Ask redact-before-send (separate AI track) are explicit non-goals for Plan A v1 unless requirements expand. | **PENDING — engine not yet released; NuGets not yet published (2026-05-13 status; superseded in part 2026-12-17, see the drift note below).** Architecture, license, public API, and consuming phase were all **locked** on 2026-05-13, but the license, frameworks, architecture and feed have since changed. Remaining gates: a usable, versioned engine release (originally `v1.0.0` tag → `nuget-runtime-publish.yml` workflow → 5 NuGets on nuget.org), plus 4 sub-gates (protocol negotiation, Ollama deconfliction, installer-size budget, server-side `Statement-Redacted` API implementation of the §1.4 contract) and the framework and hosting decision in AB#1126 (the engine license is not a gate: owner decision 2026-12-17, §13 #13) — see §13 #18 for the authoritative list. Phase 4 cannot start its statement-upload surface until the packages ship; rest of Phase 4 (asset CRUD shell, no-upload data entry) is unblocked. Parent Feature **AB#1124** (consumer-side, filed 2026-12-17). |

**Resolved (per `~/repos/anonymize` plan dated 2026-05-13; license, frameworks, architecture, wire protocol and feed are superseded in part 2026-12-17, see the drift note below the table):**

| Item | Resolution |
|---|---|
| License | **Superseded 2026-12-17:** proprietary commercial license, see the drift note below. Original 2026-05-13 entry: **Apache-2.0** (relicensed from AGPL-3.0; sole-author = clean unilateral relicense; old AGPL releases remain AGPL forever but all new releases `v0.x+1` onward are Apache-2.0). Apache patent grant is meaningful for a redaction/security tool. Closes the AGPL-vs-closed-source-Avalonia incompatibility concern outright. |
| Target frameworks | **Superseded 2026-12-17:** the engine and its client packages target `net11.0` only, while this client is `net10.0`; AB#1126 decides how to bridge the gap. Original 2026-05-13 entry: `net8.0` + `net10.0` ✓ (matches Plan A's net10.0 baseline) |
| NuGet feed | **Superseded 2026-12-17:** a private BaGetter feed on the James Consulting LAN over plain HTTP (`allowInsecureConnections`), with the `JamesConsulting.Facets` dependency from the private Azure Artifacts `anonymize` feed; see the engine's `docs/sdk-dotnet.md`. Original 2026-05-13 entry: **nuget.org public** (Apache-2.0, open-core model) |
| Public API shape | **Superseded in part 2026-12-17:** the engine now runs in process by default (`AnonymizeEngine.Create()`, events consumed directly); the sidecar (`SidecarAnonymizeEngine.Auto()`) is optional, and the CLI wire protocol is NDJSON v2.0 negotiated with `--ui-json-version`. Original 2026-05-13 entry: C# `IAnonymizeEngine` interface with `IAsyncEnumerable<EngineEvent>` streaming (`Start/Page/Progress/Rule/Done/Error` typed records), `IAsyncDisposable`, `CancellationToken` honored (SIGTERM → SIGKILL grace period). Engine spawned as PyInstaller sidecar; NDJSON over stdout is the versioned wire protocol (`docs/engine-protocol-v1.schema.json`). No HTTP server, no IPC complexity. |
| Sidecar binary distribution | RID-specific NuGets carry prebuilt sidecar binaries at `runtimes/<rid>/native/`. Consumer csproj conditionally references RIDs it ships. Same release tag drives Client + all 4 Runtime NuGets. (2026-05-13 assumption; the engine now runs in process by default, so re-confirm per AB#1126.) |
| Tesseract bundling | Planned 2026-05-13: bundled in each Runtime NuGet (Apache-2.0, ~50 MB; the size is unverified against the current engine, see AB#1126). Avalonia client's "bundled Tesseract" toggle defaults ON; system-Tesseract opt-in is a feature of the sister Anonymize Desktop app, not required for Plan A. |
| Cross-consumer compatibility | Plan declares rajfinancial as a target consumer ("any .NET app... can use the engine by adding two NuGet refs"). Same NuGets, same NDJSON protocol, same versioning promise. (2026-05-13; the package set and protocol version have changed, see the drift note.) |

> **Drift note (2026-12-17):** the "Resolved" table above records the engine plan as of 2026-05-13. Read against engine `origin/develop` commit `e742ecc7` (2026-12-17), the engine has since moved to a .NET engine that targets `net11.0` only, runs in process by default (the sidecar is optional), and speaks NDJSON protocol v2.0. Stable releases go to a private BaGetter feed on the LAN over plain HTTP, and the `JamesConsulting.Facets` dependency comes from Azure Artifacts; its `develop` branch is documented as not production-ready. Since **2026-11-28** its license is the proprietary Anonymize Engine Commercial License, which requires a separate written commercial license, forbids redistribution (section 4(a)) and forbids hosted or software-as-a-service use (section 4(b)) unless that license allows them, so the "Apache-2.0" and "nuget.org public" rows no longer hold. The owner decided on 2026-12-17 to change the license so RAJ Financial can use the engine in the client and on the server, so the license is not a constraint for this plan. The license, target-framework, architecture, protocol, feed and installer-size rows must be re-confirmed. Tracked in AB#1126; details in [Anonymize engine integration](2026-12-17-anonymize-engine-integration.md).

**Phase 4 consuming-surface (decided 2026-05-13):**

- **What:** statement-upload flow on Assets screens. User picks a file (PDF / CSV / XLSX) for a brokerage / bank / lender account; client invokes the engine (the 2026-05-13 plan named `AnonymizeEngine.Auto()` → `IAnonymizeEngine.RunAsync(input, options, ct)`; the current in-process entry point is `AnonymizeEngine.Create()`, and `SidecarAnonymizeEngine.Auto()` is the optional sidecar. AB#1126 picks the hosting model and updates this step); streams `IAsyncEnumerable<EngineEvent>` to drive a progress UI; uploads the **redacted artifact** (not the original) to the API.
- **Original-never-leaves-device guarantee:** two separate claims. **(a) The original is never uploaded:** the un-redacted source file is redacted client-side, never uploaded and never kept by the client; only the redacted bytes traverse the network. This holds for an unmodified client. **(b) The uploaded redacted file can still contain PII:** redaction covers only what the redaction profile and OCR detect, and the engine license states it does not guarantee all personal data is found. Privacy copy must state (a) and must not imply the opposite of (b). **TODO:** record both claims in §8.10 and the privacy policy (not yet written there).
- **API contract change implied:** the asset-statement upload endpoint accepts redacted artifacts only. Server-side re-redaction is not planned: it cannot enforce the device boundary (the original would already have been transmitted), and the API is `net10.0` while the engine is `net11.0` only. The server should still validate that uploaded content is what we expect (extension allow-list, magic-byte sniff, size cap).
- **Privacy-guarantee threat model — explicit:** the "redacted-only" promise in v1 is **client-attested**, not server-enforced. A modified or buggy client can still upload an un-redacted file; structural validation (extension / magic-byte / size) cannot prove the artifact was actually run through the engine. Server logs the `Statement-Redacted: true` header (see open question §1.5 #5) as user-attested metadata for audit, not as a security boundary. **If any future requirement needs a hard guarantee** (regulatory, share-with-advisor, Phase 5+ enterprise tenants), do not rely on the server: a server-side re-redaction or DLP scan could limit what the server stores or forwards, but it cannot stop an original from being transmitted, so it does not enforce the device boundary. A hard device-boundary guarantee needs a different control and its own decision record (see [Anonymize engine integration](2026-12-17-anonymize-engine-integration.md), section 5). **TODO:** add this audit posture to §8.10 and write Phase 4b acceptance criteria that state the trade-off (AB#1124); neither exists yet.
- **Failure modes to design for:**
  - Engine not installed / NuGet missing on this RID → fail-fast with localized "Statement upload unavailable on {rid}; install the {rid}-flavored build" and let user enter asset manually.
  - Engine crashes / sidecar exits non-zero mid-stream → cancel upload, show error, never fall back to "well, upload the original anyway" (that would defeat the entire feature). **(2026-12-17)** This assumes the engine runs in a separate process. With the now-default in-process engine a native crash ends the client itself, so partial output must be swept at the next start; AB#1126 decides isolation.
  - User cancels → SIGTERM → SIGKILL grace per `IAnonymizeEngine.IAsyncDisposable` (sidecar or CLI hosting only; in process, cancellation is the `CancellationToken`).
- **§7 sequencing impact:** Phase 4 splits cleanly. Phase 4a = asset CRUD shell + no-upload entry path (does **not** depend on the anonymizer). Phase 4b = statement upload UX (depends on a usable, versioned `Anonymize.Engine.*` release; the original `v1.0.0`-on-nuget.org assumption is superseded 2026-12-17, see the drift note). 4a can start the moment Phase 3 lands; 4b waits on the engine release tag.

**Remaining open questions (now narrowed):**

1. **Protocol-version negotiation strategy in our client.** As planned on 2026-05-13, `Anonymize.Engine.Client` exposes `GetProtocolVersionAsync` and throws `IncompatibleProtocolException` if engine is too old/new. **(2026-12-17)** The CLI protocol is now v2.0, negotiated with `--ui-json-version`, and an in-process host has no wire protocol; re-check these APIs against the hosting model AB#1126 picks. Mirror the §8.9 DTO-version-handshake pattern: min/max protocol version pinned per Avalonia client release, fail-fast on mismatch with a localized error.
2. **Ollama optional-AI surface.** The anonymize engine has an optional `--ollama-model` layer for context-dependent PII; it's external (user installs Ollama themselves). Plan A's AI Ask feature also has an opinion on local-LLM use (see §8 BYOK-parked notes). **Do not double-up** — pick one local-LLM story for the Avalonia client or the user will be configuring two model paths in Settings. Phase 4b can punt this (use engine without `--ollama-model`, deterministic-rules-only) and revisit when AI Ask unparks.
3. **Distribution-size budget impact.** The 2026-05-13 plan assumed each Runtime NuGet is ~50 MB (sidecar + Tesseract); the current engine's runtime packages carry OCR and PDF natives and must be re-measured per RID (AB#1126). The Avalonia client's installer-size budget (no hard target set today — open Phase-0 deliverable) must absorb this on every shipped RID. Cross-ref §6.7 for the Linux-bundling decision.
4. **ETA for a usable engine release (originally `v1.0.0`).** Gates Phase 4b only. Track separately from AB#670 (API track) because ownership is the same person but cadence is different.
5. **Server-side acceptance contract — open details only.** The contract itself is **locked in §1.4** (`Statement-Redacted: true` request-header / metadata field on the asset-statement upload endpoint, tracked as **AB#1127**, a child Task of **AB#670**, with server behavior — accept header on uploads, store flag on upload record, surface in admin/audit views — already defined). Two unresolved details remain: **(a) timing** — AB#1127 is filed (2026-12-17); scheduling is gated on the `Anonymize.Engine.*` release ETA; **(b) exact metadata-field name** on the upload record (owned by the API track, not Plan A — Plan A only depends on the header being honored).

**Why this stays a blocker (even with architecture+license+phase resolved):** the Avalonia client cannot ship the statement-upload UI in Phase 4b until a usable, versioned `Anonymize.Engine.Client` release is available (originally planned as a stable `1.x` line on nuget.org; stable releases now go to a private LAN BaGetter feed, see the drift note above). Phase 4a (asset CRUD without upload) is unaffected. The §8.10 log-field/scrub-helper redaction (text-only, no document parsing) is unaffected and remains the only client-side redaction code path in 4a.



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

Each phase ships **one full vertical** end-to-end **starting at Phase 1b** (ProfileTab — see §7). **Phase 1a is explicitly NOT a vertical slice** — it is the Walking-Skeleton technical foundation (DI, auth, HTTP, OTel, CI, E2E harness, crash hook) that subsequent vertical slices reuse without re-doing. The AGENTS.md vertical-slice clock starts at Phase 1b. Phase 1a is named "Walking Skeleton" per Cohn/Freeman to make the distinction explicit.

### 3.5 Accessibility (WCAG 2.1 AA)

- Every interactive element has `AutomationProperties` set.
- Keyboard navigation working before each slice merges.
- Screen reader matrix per phase:
  - **Per slice (Phases 1-6) — tier-1 OSes only:** NVDA (Win) + VoiceOver (macOS) smoke test
  - **Phase 7 hardening only:** Orca (Linux on-demand v1, §6.7) single smoke run. **JAWS (Win — enterprise, commercial license required) deferred to Phase 7 or post-GA** (consistent with §7 Phase 7, §9 a11y matrix, §12 acceptance criteria) — not a v1-GA blocker. JAWS defects, when run, trace back to NVDA parity gaps found earlier; per-slice JAWS sweeps are not cost-effective.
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

**Path A — desktop-only diff** (touches only `src/Client.App/**`, `src/Client.Core/**`, `tests/Client.Core.Tests/**`, `tests/Client.App.Tests/**`, `tests/Client.Tests.Bdd/**`, `tests/Architecture.Tests/**`, and not `src/Api/**`, `src/Shared/**`, or `tests/IntegrationTests/**`):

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

**Anonymize sidecar smoke test** (lands Phase 4b): an additional Path-A test invokes the `Anonymize.Engine.Client` SDK against a fixture PDF, asserts the NDJSON event stream completes with a `Done` event and a non-empty output path, runs in <30s, no network. Added to the Path-A test list above when Phase 4b ships. **Superseded (2026-12-17):** the engine has no `Done` event. Every run ends with `RunCompleteEvent`, including a run that failed, so reaching it proves nothing. The smoke test must use the hosting model AB#1126 picks, and it passes only if the run reports the file as successful with no file or verification errors, and no warnings about skipped or unscanned content.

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

Steps 2-5 can be performed manually by following the canonical runbook in [AGENTS.md § Pull Request Review Workflow](../../AGENTS.md#pull-request-review-workflow) or automated with the optional user-scoped `iterate-pr-review` Copilot/Claude CLI skill. That skill is a per-developer install, not a repo-scoped skill committed under `.claude/skills/`, so this plan must not depend on it. Local pre-commit gate (§3.8) catches common Copilot findings (CA1848 logging violations, magic strings, missing `[LoggerMessage]`) before the loop starts, reducing review iterations.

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
- [ ] **Legal sign-off — overall client licensing posture** (1-2 week lead time). The Avalonia client itself is proprietary; the other bundled dependencies are permissive (Avalonia MIT, CommunityToolkit MIT, MSAL.NET MIT). `Anonymize.Engine.*` was assumed Apache-2.0 but has carried a proprietary license since 2026-11-28. The engine's owner, who also owns RAJ Financial, decided on 2026-12-17 to change that license so RAJ Financial can use the engine in the client and on the server, so no negotiated license is needed; the change only has to land in the engine repository before the first release that ships the engine. Counsel still confirms proprietary-binary + permissive-dependency NOTICES sufficiency, the EULA template, and privacy-policy alignment for client-side OCR. Tracked under §13 #13. Owner: _TODO_.
- [ ] **Entra Admin Center: new native public-client app registration** in dev tenant for spike. Owner: _TODO (infra)_.

### 4.3 Phase-0 technical spikes (1-2 days each — status snapshot 2026-05-12)

Each spike has a target week relative to Phase-0 start (P0+wk_N). Status: NOT STARTED until Phase 0 is formally kicked off (gated on §13 #2 named owner and Phase 0 scheduling — the §1.3 strategic 1-pager is no longer required since the replacement decision was resolved 2026-05-13).

| Spike | Effort | Target | Status | Notes |
|---|---|---|---|---|
| **CIAM native authority URL validation** — MSAL.NET against dev Entra External ID tenant; confirm `https://{tenant}.ciamlogin.com/{tenant}.onmicrosoft.com` for native public clients (URLs have changed twice since GA); loopback `http://localhost` end-to-end; `Microsoft.Identity.Client.Extensions.Msal` cache on Win + macOS | 1-2 days | P0+wk1 | Not started | **Blocking for Phase 1a sign-in deliverable** |
| **Avalonia version selection** — v11 vs v12; Semi.Avalonia at v12 hints upstream on v12; verify controls + themes + XAML compilation | 1 day | P0+wk1 | Not started | Blocks downstream package version pins |
| **MemoryPack round-trip under .NET 10** — verify DTOs round-trip cleanly between client and current API | 0.5 day | P0+wk1 | Not started | Likely a no-op confirmation but cheap insurance |
| **macOS broker (WAM equivalent)** — MSAL.NET 4.62+ Company Portal broker investigation; without it, macOS falls back to system browser (no app-to-app SSO) | 1-2 days | P0+wk2 | Not started | Outcome is decision, not gate — document trade-off |
| **LiveChartsCore vs ScottPlot** | 1 day | P0+wk3 | Not started | Phase 5 dependency |
| **Semi.Avalonia vs FluentAvaloniaUI** | 1 day | P0+wk2 | Not started | Phase 1b dependency (theming requires control lib decision) |
| **E2E tooling decision** (§4.4 / §9: Playwright .NET vs Appium + WinAppDriver/Mac2 vs FlaUI; Avalonia.Headless explicitly ineligible) | 1 day research + 1 day prototype | P0+wk4 | Not started | **Phase 0 exit gate per AGENTS.md** — Phase 1 cannot start without this resolved |

**Phase 0 elapsed window:** spikes overlap, so P0 wall-clock is ~4 weeks even though raw spike effort sums to ~10 days. Procurement (§4.2: code-signing cert 2-6wk, legal sign-off 1-2wk, Apple Developer 1-2wk) runs in parallel and is typically the actual long pole.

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
  | 6 | `/settings/:tab` | RequireAuthenticated | yes (parameterized) | Tab segment must be a member of `ClientUrls.KnownSettingsTabs`: `profile` (Phase 1b), `ai-keys` (Phase 1b placeholder per §7; real impl in BYOK un-park), `sharing`, `subscription`, `export`, `delete-account`, `notifications`, `appearance` (the latter 6 land in Phase 2 — see §7 Phase 2 deliverables). The enum is **defined fully in Phase 1a** (Walking Skeleton's `ClientUrls.cs`) so the validator never has to evolve mid-flight; tabs whose views haven't shipped yet route to a "Coming Soon" placeholder VM that returns `[NotImplemented]` to telemetry but does **not** reject the deep link as malformed. Validator enforces enum membership per §6.3 step 3(d); per-phase view readiness is a separate UX concern, not a security concern.
  | 7 | `/settings` → redirect | RequireAuthenticated | no (internal redirect) | Implement as nav-default |
  | 8 | `/profile` → redirect | RequireAuthenticated | no (legacy alias) | Implement as URI-handler alias |
  | 9 | `/admin/dashboard` | RequireAdministrator | yes | Phase 6 vertical |
  | 10 | `/admin/users` | RequireAdministrator | yes | Phase 6 vertical |
  | 11 | `/admin/*` (SPA wildcard catch-all) | RequireAdministrator | **no** | **Native: REJECTED by URI validator.** Admin sub-paths must be enumerated exactly (`/admin/dashboard`, `/admin/users`) via `ClientUrls.KnownRoutes`; the validator rejects arbitrary `/admin/*` paths with a security telemetry event before any VM is instantiated. See §6.3 step 3(d). Row retained for SPA→native traceability — explains the gap between SPA's 12-route count and native's 7 deep-linkable destinations. |
  | 12 | `*` NotFound | n/a | no | Native: show 404 view |
  **Auth tiers:** public, RequireClient, RequireAuthenticated, RequireAdministrator. Output committed to §6.3.
- [x] **Locale enumeration** (RESOLVED) — `src/Client/src/locales/`: **`en` only**, three namespace files (`common.json`, `settings.json`, `assets.json`). No other locales exist. Plan A v1 ships `en` only — RTL-ready infrastructure stays per §3.6, but no actual RTL or non-en locale ships in v1. Output committed to §3.6.
- [x] **FluentValidation sharing audit** (RESOLVED) — inspected all 9 validators in `src/Api/Validators/` (incl. `Entities/`). **Zero use `MustAsync`, `IServiceProvider`, `GetService`, `HttpContext`, or `DbContext`.** All rules are pure property-checks. **8 of 9 are shareable as-is via namespace rename.** `AiAskRequestValidator.cs` (added 2026-05-13 PR-A3.5) is fully pure — only `FluentValidation` + `Shared.Contracts.Ai` imports, sealed validator with `NotEmpty`/`MaximumLength`/`.WithErrorCode` rules, no `MustAsync`/DI/`HttpContext`/`DbContext`. The exception is `AssignClientRequestValidator.cs`, which imports `RajFinancial.Api.Middleware.Exception` — fix is to move that exception type into `RajFinancial.Shared.Contracts.Auth` (already the request DTO's home) or replace the dependency with a `throw new ValidationException(...)`. ~1 day refactor. **Recommendation:** create `RajFinancial.Shared.Validators` project, move all 9 rule classes into it, ProjectReference from both `Client.Core` and `Api`. Output constrains §8.4.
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
│   ├── Tools/                           # `Anonymize.Engine.Client` consumer (PackageReference — see §1.5)
│   └── RajFinancial.Client.Core.csproj
├── Shared/                              # EXISTING — MemoryPack DTOs (audited clean)
└── Api/                                 # EXISTING — independent track
```

**Layering rule:** `Client.Core` has zero Avalonia dependency. Architecture test enforces.

**Client license:** **Proprietary / closed-source.** All other bundled dependencies (Avalonia MIT, CommunityToolkit.Mvvm MIT, MSAL.NET MIT) are permissive — no copyleft obligations on the client binary. **Superseded 2026-12-17:** `Anonymize.Engine.*` is no longer Apache-2.0. Its current license is proprietary; the engine's owner decided on 2026-12-17 to change it so RAJ Financial can ship the engine in the client and use it on the server (§13 #13). The aggregated NOTICES must reflect whatever license the engine ships under. **Third-party notices** are generated at packaging time by a NOTICES-aggregation step (e.g., `dotnet-project-licenses` or equivalent) and bundled in the installer + accessible from Help → About → Third-Party Notices. Apache-2.0 §4(d) attribution is satisfied by the aggregated NOTICE file. NuGet license-metadata surfacing is the source for the aggregator — not a substitute for shipping the notices file. Counsel sign-off on overall posture tracked in §13 #13.

### 6.2 No plugin host in v1

The plan A binary is single-process, single-DI-graph, no `AssemblyLoadContext` games. If/when plan B is approved, an `IPluginHost` interface is added to `Client.Core` and an `AssemblyLoadContext`-based implementation drops in. Plan A leaves a clean seam (one TODO comment in `App.axaml.cs` marked `// FUTURE: plugin host registration`) but ships no actual plugin code.

### 6.3 Deep-link / route parity

The React SPA has 12 `<Route>` entries that collapse to 7 distinct deep-linkable destinations (per §4.4 audit). The Avalonia shell must preserve URL-style addressability for at least:
- Deep links from email notifications (when those exist) — limited to the 7 SPA-parity destinations
- "Copy link to this view" — share a top-level view (Dashboard, Assets list, Contacts list, Settings tab) by URL. **Detail-level deep links (asset-by-ID, contact-by-ID) are out of scope for v1 — SPA has no `/:id` routes; intra-app drill-down only.** Adding them later requires a corresponding SPA route to maintain symmetry.
- Browser-style back/forward within the app's internal navigation stack

**Per-route requirement** (from §4.4 audit, 2026-05-12): see route table in §4.4 SPA route enumeration. **7 deep-linkable destinations**: `/`, `/dashboard`, `/assets`, `/contacts`, `/settings/:tab`, `/admin/dashboard`, `/admin/users`. **3 internal redirects / aliases** (`/settings` → `/settings/profile`, `/profile` → `/settings/profile`, `/portfolio` → `/dashboard` — `/portfolio` is the SPA's `RequireClient` alias of Dashboard per §4.4 row 3 and is deep-link required, but it routes to the same view as `/dashboard`, so it is implemented as a URI-handler alias rather than a separate destination). **No wildcards** — admin sub-routes are enumerated explicitly (`/admin/dashboard`, `/admin/users`) so the URI validator never forwards arbitrary `/admin/*` paths to the AdminDashboard view; unknown admin sub-paths are rejected with a security telemetry event before any VM is instantiated (R12 review tightening, 2026-05-14).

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

3. **Auth-safe handling** — deep links arriving before sign-in must queue the target route and redirect to sign-in first. **Canonical deep-link form: `rajfinancial://app/<route>`** — RFC 3986 authority-form with the literal authority `app` as a fixed placeholder, and the SPA-parity route as the path. Examples: `rajfinancial://app/assets`, `rajfinancial://app/dashboard`, `rajfinancial://app/settings/profile`. Rationale: bare `rajfinancial://assets` is parsed by RFC-3986-compliant parsers (incl. `System.Uri`) as authority=`assets` / path=empty, which would never match a path-based allowlist like `/assets`; the explicit `app` authority resolves the ambiguity without dropping the visually-familiar `://` form. The validator (a) parses with `System.Uri` in `UriKind.Absolute` mode, (b) requires `Scheme == "rajfinancial"` and `Host == "app"` (case-insensitive, both rejected if absent), (c) extracts `AbsolutePath`, (d) enforces `AbsolutePath` matches the route allowlist defined in `ClientUrls`: either an exact member of `ClientUrls.KnownRoutes` (the 6 fixed SPA-parity destinations: `/`, `/dashboard`, `/assets`, `/contacts`, `/admin/dashboard`, `/admin/users`) **or** the parameterized `/settings/<tab>` pattern where `<tab>` is an exact member of the `ClientUrls.KnownSettingsTabs` enum (`profile`, `ai-keys`, `sharing`, `subscription`, `export`, `delete-account`, `notifications`, `appearance` — `profile` + `ai-keys` ship in Phase 1b, the other 6 in Phase 2; the enum itself is defined fully in Phase 1a so the validator does not evolve per phase. Tabs whose views have not yet shipped route to a "Coming Soon" placeholder VM, but the deep link is **not** rejected as malformed — view-readiness is a UX concern, validator enforces structural validity. Replaces the stale "see §3.6 enum" cross-reference in §4.4 row 6) **or** a redirect-alias (`/settings` → `/settings/profile`, `/profile` → `/settings/profile`, `/portfolio` → `/dashboard`) which is rewritten to its canonical destination before the post-validation navigation, (e) enforces structural URI hygiene (no embedded credentials in `UserInfo`, no fragment, query-string keys allowlisted per route — currently empty for all v1 routes). Anything failing any of (a)–(e) is rejected with a security telemetry event before any VM is instantiated. **No `/admin/*` wildcard:** admin sub-routes are enumerated exactly via `KnownRoutes` (`/admin/dashboard`, `/admin/users`); unknown admin sub-paths fail the route-membership check and are rejected — sub-route validation does not get delegated to the AdminDashboard view (R12 review tightening, 2026-05-14). Because v1 has no ID-bearing routes (§6.3 intent + §4.4 audit), there are no entity-ID parameters to allowlist — the route-membership check (exact + `/settings/<tab>` enum + alias-rewrite) is the entire path allowlist. Server-side authz is still authoritative for the post-navigation API calls each landed view makes. See §11 risk matrix for deep-link injection.

4. **Internal navigation state** — `INavigationService` tracks a route stack (string-based URI-like paths). `ContentControl` + `ViewLocator` resolves routes to VMs. Route definitions live in `ClientUrls.cs` (no magic strings).

5. **Tests** — Reqnroll scenarios required. The SPA has no `/:id` routes; asset/contact detail is intra-app drill-down, not URL-addressable. Deep-link targets are the 7 SPA-parity destinations from §4.4:
   - `Given the app is not running / When the OS opens rajfinancial://app/assets / Then the app launches and navigates to the assets list after sign-in`
   - `Given the app is running and signed in / When the OS opens rajfinancial://app/contacts / Then the existing instance navigates to contacts (no second process spawned)`
   - `Given the app is running / When a malformed URI rajfinancial://app/<script>alert(1)</script> arrives / Then the URI is rejected and a security telemetry event is emitted (route not in ClientUrls.KnownRoutes)`
   - `Given the app is running / When a URI with an unrecognized scheme path arrives (rajfinancial://app/unknown-route) / Then the URI is rejected and the user is shown the current view unchanged`
   - `Given the app is running / When a URI with the wrong authority arrives (rajfinancial://evil/assets) / Then the URI is rejected and a security telemetry event is emitted (host != "app")`
   - `Given the app is not running / When a deep link to rajfinancial://app/admin/users arrives for a non-admin user / Then the user is signed in and redirected to /dashboard with a "Not authorized" toast`
   - `Given the app is running / When the OS opens rajfinancial://app/admin/unknown-page / Then the URI is rejected and a security telemetry event is emitted (route not in ClientUrls.KnownRoutes)`
   - `Given the app is running and signed in / When the OS opens rajfinancial://app/settings/profile / Then the existing instance switches to the Settings shell with the Profile tab active`
   - `Given the app is running and signed in / When the OS opens rajfinancial://app/portfolio / Then the existing instance navigates to Dashboard (alias of /dashboard per §4.4 row 3) and a navigation telemetry event records the alias rewrite`
   - `Given the app is running and signed in / When the OS opens rajfinancial://app/settings/not-a-real-tab / Then the URI is rejected and a security telemetry event is emitted (settings tab not in ClientUrls.KnownSettingsTabs)`

   **Note:** asset detail / contact detail deep links (e.g. `rajfinancial://app/assets/{id}`) are out of scope for v1 — they have no SPA parity. If demand surfaces, add as a follow-up that extends `ClientUrls.KnownRoutes` AND adds a corresponding SPA route to maintain symmetry.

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

### 6.5 PDF anonymizer — see §1.5

The Avalonia client consumes the **`Anonymize.Engine.*` NuGet family** (originally planned as Apache-2.0; now a proprietary commercial license on a private feed, per the 2026-12-17 drift note in §1.5; [jamesconsultingllc/anonymize](https://github.com/jamesconsultingllc/anonymize)) via standard `<PackageReference>` entries. License metadata, sidecar binaries, RID-specific signing, and Tesseract bundling were assumed on 2026-05-13 to be handled upstream by the NuGet packages, so **no client-side packaging work**; re-confirm in AB#1126. Integration mechanics, failure modes, and the Phase 4b consuming surface are documented in §1.5; stderr sanitization rules for the sidecar are in §8.10. The legacy AGPL/PyInstaller/subprocess-isolation analysis that lived here in v0–v8 is removed — engine relicensing to Apache-2.0 (2026-05-13) made it moot (the engine license has since changed; see the drift note in §1.5).

### 6.6 Rollback strategy

If Avalonia GA fails (>0.5% crash rate, parity gaps surfaced, user complaints):

- React SPA stays running at `app.rajfinancial.com` through the parallel-run window below — not "indefinitely". Retirement criteria are explicit; the SPA is not a permanent fallback.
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

**v1 Linux token-cache posture (best-effort libsecret IS in v1 — see clarification below):**
- **When libsecret is available** (gnome-keyring or kwallet5 daemon running with active session — typical on Ubuntu/Fedora desktop installs): use MSAL.NET's `MsalCacheHelper` with the freedesktop **Secret Service API** (`libsecret-1` via P/Invoke). This is the standard secure path on Linux. Tested on Ubuntu LTS / GNOME / Wayland only (per the per-distro testing scope above); other DEs are best-effort.
- **When libsecret is NOT available** (headless installs, sandboxed environments, locked-down servers): fall back to a **plaintext file** at `~/.config/RajFinancial/auth/msal-cache.bin` with mode `0600` (owner-only read/write). On first launch in this state, surface an **in-app toast + Settings notification**: "Secure secret storage unavailable on this Linux session — token cached as plaintext file. Install gnome-keyring (or kwallet5) for at-rest protection. See Settings → Security for details." Also emit telemetry event `security.tokencache.plaintext_fallback`.
- **NO custom crypto.** The v3 plan proposed deriving an `Aes` key from `/etc/machine-id` + user PBKDF2. `/etc/machine-id` is world-readable per the systemd spec — using it as KDF input buys obscurity, not security. v4 drops the pretense entirely: either real OS-managed secret storage via Secret Service, or plaintext file with explicit user warning. Documented as a known limitation in the Linux install guide. Anyone running RAJ Financial on a Linux session without a secret-storage daemon is making an informed tradeoff, not a hidden one.

What is NOT in v1:
- **First-class libsecret integration** (full per-distro QA matrix, KWallet polish, kwallet5 fallback when GNOME Keyring also absent, custom Linux secret-storage UI surface) — the v1 implementation above is best-effort against the standard Secret Service API on Ubuntu LTS / GNOME only; everything beyond that ships under the "first-class Linux follow-up plan" trigger below.
- MSAL broker → there is no Linux broker; users get embedded-browser auth (functional, UX downgrade)
- Per-distro testing → only Ubuntu LTS / GNOME / Wayland is tested. Other distros may work but are best-effort.
- Orca screen-reader testing per slice → single Phase-7 smoke only
- `.deb`, `.rpm`, Snap, Flatpak packaging → AppImage only in v1
- D-Bus single-instance polish → basic implementation in §6.3, but corner cases (no D-Bus session bus, sandboxed Flatpak) left as known issues
- Custom URI scheme `xdg-mime` auto-registration → first-run attempt with **in-app toast + Settings → Security warning card fallback** (matches the Linux deep-link registration fallback in §6.3 — never stderr-only); not bulletproofed across all DEs

**First-class follow-up plan: out of scope for Plan A v1.**

The work required to make Linux first-class (libsecret-backed `ILocalSecretStore`, per-distro QA matrix, Orca per-slice gate, `.deb`/`.rpm`/Snap/Flatpak packaging, AppImage signing + AppImageUpdate, D-Bus single-instance hardening, Wayland quirks, Linux install/troubleshooting docs, and the permanent ~10% per-slice Linux tax going forward) is **explicitly not in Plan A v1**. Per owner directive ("don't have things we aren't going to do or done elsewhere"), that ~3-4 week scoped catalogue is removed from this plan and will be written up as a separate branch plan **only if and when** an activation trigger fires.

**Activation triggers (any one):**
- Linux MAU > 5% of total client MAU for 3 consecutive months
- Enterprise customer signs contract contingent on first-class Linux support
- Regulatory requirement in a target jurisdiction
- Strategic decision (open-source positioning, dev-tool ICP shift)

When any trigger fires, file the follow-up plan and route through the same Phase 0 → Phase 7 cadence as Plan A. Until then, on-demand AppImage publishing is the entire Linux story.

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

**Phase 4b — Statement upload with client-side redaction** (~2-3 wk). Wires up the engine through the hosting model AB#1126 selects (the 2026-05-13 plan named the `AnonymizeEngine.Auto()` factory over `Anonymize.Engine.Client`; the current in-process entry point is `AnonymizeEngine.Create()`), streams `IAsyncEnumerable<EngineEvent>` to a progress UI, uploads the **redacted** artifact only (original never leaves the device). Depends on a usable, versioned `Anonymize.Engine.*` release (originally `v1.0.0` on nuget.org; superseded 2026-12-17, see the drift note in §1.5). Gated by engine release tag. Failure modes documented in §1.5 ("Phase 4 consuming-surface"). Fallback if engine slips: Phase 4 ships as 4a only and 4b lands as a point release.

### Phase 5 — Dashboard vertical (~3-4 weeks)

Net worth summary, accounts, activity feed. LiveChartsCore: trend + allocation. Adaptive grid. a11y-fallback data tables for charts.

### Phase 6 — Admin vertical (~1-2 weeks)

AdminDashboard parity. Mostly tables.

### Phase 7 — Hardening & packaging (~4-6 weeks)

- Cross-platform polish: **Win 11 and macOS 13+ are tier-1.** Linux is on-demand v1 (see §6.7) — published as AppImage best-effort, no a11y gate, no SLA.
- a11y matrix completion per tier-1 OS (NVDA on Win, VoiceOver on macOS). Orca (Linux) is a single Phase-7 smoke run, not per-slice. JAWS deferred.
- Performance baselines: cold start, sign-in latency, 1000-item asset list render
- Velopack packaging + auto-update feed (Azure Blob Storage, channels: stable/beta/internal)
- **`Anonymize.Engine.*` NuGet integration verified across all tier-1 RIDs** — each per-RID build references `Anonymize.Engine.Client` plus **only the matching `Anonymize.Engine.Runtime.<rid>` package** (conditional `<PackageReference>` on the build's target RID, per §1.5 "Sidecar binary distribution"); the other three Runtime packages are NOT pulled into that installer, keeping the sidecar payload at ~50 MB instead of ~200 MB. Sidecar binaries land at `runtimes/<rid>/native/` automatically. NuGet packaging carries Apache-2.0 license metadata (NOTICES/LICENSE inherited from the package), so no manual bundling work needed at this layer — Phase 4b wired this in via standard `<PackageReference>`. Linux (`linux-x64`) follows the same conditional pattern but remains best-effort per §6.7 (no a11y gate, no SLA). Smoke test: redact a sample statement on every tier-1 RID's installer. **Superseded in part 2026-12-17:** the PyInstaller sidecar, the ~50 MB payload and the Apache-2.0 license metadata no longer match the engine. Re-measure and re-confirm in AB#1126.
- Code signing (Win EV / Azure Trusted Signing) + macOS notarization. The Avalonia client is signed with RAJ Financial credentials. The `Anonymize.Engine.Runtime.{rid}` NuGets were assumed on 2026-05-13 to ship pre-signed sidecar binaries (the current engine's packaging and signing must be re-confirmed in AB#1126); macOS notarization runs over the assembled `.app` bundle (Avalonia .app + nested sidecar binaries from the NuGet's `runtimes/` payload). Apple notarization service handles the nested-signed-binary case natively when all binaries have valid signatures.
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
  - **User-supplied free-form names** (e.g., an anonymize-engine profile name or any user-named domain object) are PII-class — log as `{NameHash}` (SHA-256, first 12 hex), never as the raw string.

  **Crash reporting (Sentry or equivalent):**
  - `Sentry.SentryOptions.BeforeSend` hook scrubs known PII fields (allowlist + denylist in `ClientObservabilityDomains.PiiDenylist`). Default policy: drop event if any field matches denylist; never auto-include exception `Message` containing DTO property values.
  - **`BeforeBreadcrumb` hook** mandatory — breadcrumbs (navigation events, HTTP calls, user actions) are a high-PII vector. Strip query strings from URLs, redact path segments matching ID patterns, drop breadcrumbs from `Microsoft.AspNetCore.*` categories that include request bodies.
  - **Trace-tag policy:** `ActivitySource` tags are subject to the same PII rules as logs. Tag keys allowlist lives in `ClientObservabilityDomains.AllowedTraceTags`. Any tag set outside the allowlist is dropped by a `ActivityListener` filter before export. Trace tag values are scrubbed with the same redaction pipeline as logs.
  - **Stderr from the `Anonymize.Engine` sidecar** (and any other spawned subprocess) is sanitized before logging — apply the same `{NameHash}`, `<path>`, `<num>` redaction pipeline used elsewhere in §8.10. Never log raw stderr. **(2026-12-17)** This applies if AB#1126 picks the sidecar or CLI. With the default in-process engine, diagnostics arrive through the host's diagnostic callback (`AnonymizeEngine.Create(diagnostic => ...)`) and follow the same rules: treat every engine diagnostic as potentially sensitive.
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

  **Cross-references:** AGENTS.md Logging section (structured field PII rules), §8.10 stderr-sanitization rules above (subprocess stderr including the `Anonymize.Engine` sidecar), §11 risk matrix (PII leak via crash report).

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
- **`Anonymize.Engine.*` NuGets** restored during `dotnet restore` (planned on 2026-05-13 from nuget.org). **(2026-12-17)** Stable engine releases now come from a private BaGetter feed on the James Consulting LAN over plain HTTP, and `JamesConsulting.Facets` from the private Azure Artifacts `anonymize` feed. GitHub-hosted runners cannot reach the LAN feed, so restore needs a self-hosted runner on that network or a mirrored feed (AB#1126). The Azure Artifacts credential is a pipeline secret, never committed. Plain HTTP gives no transport integrity, so (a) below is the primary integrity control, and (b) applies only if the engine packages are signed (not yet confirmed). Integrity enforced by **(a)** `packages.lock.json` committed + `--locked-mode` restore in CI (no floating versions); **(b)** NuGet package-signature verification configured via `nuget trusted-signers` with the upstream signing identity pinned; **(c)** restore fails the pipeline on any signature or hash mismatch. No per-pipeline artifact-fetch step — see §1.5.
- **Secret rotation:** Apple notarization API key rotated annually; signing cert per cert expiry; ADO PATs rotated quarterly. Procedure documented in `docs/runbooks/desktop-pipeline-secret-rotation.md` (TODO — write before Phase 7).

**Not on the table:** GitHub Actions migration. The cost delta (~10x for macOS) and the operational split with the existing API track make ADO the obvious choice.

---

## 11. Risk Matrix

| Risk | Likelihood | Impact | Mitigation |
|---|---|---|---|
| SPA retirement timeline slip (Phase-5+) — replacement decided (§1.3) but SPA-retirement schedule is unbounded | Med | Low | Out of Plan A scope; tracked separately once Phase 4 GA lands. ≥6-month parallel-run window (§6.6) is the safety net. Plan A is unaffected. |
| Code-signing cert procurement delays GA | High | High | Start procurement Phase 0 (4-8 week lead times). Unsigned beta channel for dogfooding. |
| Apple notarization rejection on first attempt | Med | Med | **Phase 1 notarization spike:** run notarization end-to-end on the Avalonia `.app` shell with our own embedded binaries (`log-purge` helper + any local tooling we own) and a representative nested signed-binary fixture matching the future sidecar layout — fixture is built and signed in CI under `tests/macOS/notarization-fixtures/` (no pre-signed binary checked in), exercises hardened-runtime entitlements, signing identity, and signature inheritance through outer `.app` re-codesign. **Phase 4b / Phase 7 packaging gate:** repeat notarization end-to-end with the real `Anonymize.Engine.Runtime.osx-{arm64,x64}` NuGet payloads in `runtimes/<rid>/native/` — verifies pre-signed upstream sidecar signatures survive our re-codesign of the outer `.app` (signature inheritance, not re-signing of inner binaries). Embedded-binary rejections are otherwise mitigated by signing every embedded binary the Avalonia client ships. Remaining risk is hardened-runtime entitlement mistakes, code-signing identity expiry, Xcode toolchain drift between local builds and CI, or sidecar-signature invalidation by re-codesign. Likelihood downgraded from High → Med. **(2026-12-17)** The "future sidecar layout" and "pre-signed upstream sidecar" assumptions date from 2026-05-13. The current engine runs in process by default, and its `osx` runtime packages carry native OCR and PDF libraries whose signing is not yet confirmed; AB#1126 fixes the real layout before the fixture is built. |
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
| **API dependency slip** — `GET /api/version` (AB#671) or Assets CRUD (AB#672) ETA misses Phase 4 window (§1.4) | Med | High | Tracked under parent Feature **AB#670** with child Tasks AB#671/672/673 (filed 2026-05-12); track in API track standup; **Phase 4 cannot start without AB#672 ETA confirmed — no stubbed-data fallback**. If AB#672 slips, Phase 4 slips; the SPA continues to serve real assets data during the parallel-run window (§6.6) so users are not blocked. A non-shipping local-fixture prototype is permissible behind a `--dev-fixtures` flag for UI iteration, but is explicitly excluded from Phase 4 acceptance gates and never ships to beta or GA channels. AB#673 (`GET /api/ai/tools`) is BYOK-parked and not on Plan A's critical path. |
| **`Anonymize.Engine.*` NuGets not yet released** (§1.5) — `Anonymize.Engine.Client` + 4 `Anonymize.Engine.Runtime.{rid}` packages need a usable engine release (originally the `v1.0.0` tag and a `nuget-runtime-publish.yml` run; the feed and packaging are superseded, see the drift note in §1.5). **Gates Phase 4b only (statement-upload UX); Phase 4a (asset CRUD without upload) unblocked.** | Med | Med | As of 2026-05-13 license, architecture, API and consuming phase were locked (Apache-2.0, `net8.0;net10.0`, NDJSON sidecar, nuget.org, Phase 4b). **Superseded 2026-12-17:** the license, frameworks, architecture and feed changed (see the drift note in §1.5 and AB#1126); the consuming phase (Phase 4b) is unchanged. Gate Phase 4b on a usable, versioned engine release (originally "5 NuGets on nuget.org at `1.0.0`+"); split Phase 4 into 4a (no-upload asset CRUD) + 4b (statement upload) so Phase 4 can start independently of the engine release. Fallback if engine slips past Phase 4a completion: ship Phase 4 without upload UX and add 4b as a point release. The §8.10 log-field/scrub-helper redaction (text-only) is unaffected by this risk. Risk Med/Med because this row scopes only the NuGet-publishing event; the other `Anonymize.Engine.*` gates (protocol negotiation, Ollama deconfliction, installer-size budget, server-side `Statement-Redacted` API implementation of the §1.4 contract) are tracked in §13 #18, not as separate risk rows. |
| **Deep-link injection / protocol-handler hijack** — adversary registers `rajfinancial://` on victim machine or crafts malicious URI to trigger unsafe nav | Low | High | Route restricted to `ClientUrls.KnownRoutes` (no ID-bearing routes in v1 — see §6.3); structural URI hygiene enforced (scheme match, no embedded credentials); payload never deserialized as user input; security telemetry event on rejection. Server-side authz is authoritative for any API call the landed view makes — client deep-link gate is UX, not security. |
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
- [ ] Counsel sign-off on §13 #13 (license posture) recorded in ADR 0004

---

## 13. Open Questions / TODOs for Stakeholders

All require sign-off before plan A leaves DRAFT SKELETON status:

1. **Strategic premise** (§1.3) — RESOLVED 2026-05-13: replacement decided by owner. SPA-retirement timeline = Phase-5+.
2. **Named owner** — currently `_TBD`
3. **Linux OS support** — RESOLVED. **On-demand v1** (§6.7): AppImage published per release, no a11y/QA gate, no SLA. Full first-class Linux work deferred to a separate follow-up plan if §6.7 activation triggers fire.
4. **Locale enumeration** — RESOLVED via §4.4 audit. `en` only. No open question.
5. **SPA routes — deep-link requirement per route** — RESOLVED. 12 entries → 7 deep-linkable destinations (§4.4 audit + §6.3 table). No open question.
6. **Avalonia version baseline** — v11 or v12? Phase 0 spike (§4.3)
7. **macOS broker decision** — Company Portal or system-browser fallback? Phase 0 spike (§4.3)
8. **Crash-reporting destination** — Sentry (base + manual hooks) or existing OTel pipeline? Affects §8.10 consent UX
9. **End-to-end tooling** — Phase 0 exit gate (§4.4 short audit); Playwright .NET / Appium (WinAppDriver + Mac2) / FlaUI. **Not** Avalonia.Headless-only — that's unit/integration, not E2E.
10. **First-run UX** — fresh sign-in (recommended) vs. bridge migration?
11. **Parallel-run cost approval** — minimum 6 months dual hosting; estimate from macOS CI audit §4.4
12. **Code-signing cert path** — Windows EV cert ($300-500/yr) vs. Azure Trusted Signing ($10/mo+); Apple $99/yr — owner + payment
13. **License** — partially resolved. **Superseded in part (2026-12-17):** the engine license is no longer Apache-2.0. Since 2026-11-28 the engine carries a proprietary commercial license that forbids redistribution and hosted use without a commercial license. **Owner decision (2026-12-17):** the engine's owner, who also owns RAJ Financial, will change the license so RAJ Financial can use the engine in the client and on the server, so the engine license is **not a constraint and not a Phase 4b gate**. Housekeeping only: land that change in the engine repository before the first release that ships the engine. Counsel sign-off on the client's overall posture (below) still stands. Original working assumption: Avalonia client ships proprietary/closed-source. All bundled dependencies are permissive (Avalonia MIT, CommunityToolkit MIT, `Anonymize.Engine.*` Apache-2.0 per §1.5, MSAL.NET MIT, Tesseract Apache-2.0 — bundled inside `Anonymize.Engine.Runtime.{rid}`). Open counsel question now narrow: (a) Avalonia binary's overall licensing posture against the permissive-deps stack + NOTICES sufficiency; (b) end-user EULA template; (c) privacy-policy alignment for the client-side OCR + optional local-AI surfaces. Likely uncomplicated, but counsel still owns the sign-off recorded in ADR 0004.
14. **EventId range allocation** — `30000-39999` + `40000-49999` proposed; confirm against current API allocations
15. **macOS CI runner cost** — RESOLVED. Per §4.4 audit: ADO macOS-hosted agents priced flat (~$40/parallel-job/mo, unlimited minutes, any OS). Tier-1 pipeline ~$80/mo for 2 parallel jobs. Existing API track is on ADO; no migration needed. (§10)
16. **Icon library** — Lucide SVGs imported directly vs. FontAwesome via `Projektanker.Icons.Avalonia`; decision unblocks Phase 1a Assets scaffold
17. **`GET /api/version` ADO Task** — RESOLVED. Filed as **AB#671** under parent Feature **AB#670** on 2026-05-12 (§1.4).
18. **`Anonymize.Engine.*` NuGet readiness** (§1.5) — owner-authored. **Superseded in part (2026-12-17):** the license, target-framework, architecture and public-feed statements below describe the 2026-05-13 plan, not the engine today. See the drift note in §1.5 and AB#1126. Original text: **License, target frameworks, public API shape, NuGet feed, AND consuming phase all RESOLVED** per the `~/repos/anonymize` plan dated 2026-05-13 + owner decision 2026-05-13: Apache-2.0 (relicensed from AGPL-3.0), multi-targets `net8.0;net10.0`, NDJSON protocol with typed C# `IAnonymizeEngine` interface, published to nuget.org as `Anonymize.Engine.Client` + 4 `Anonymize.Engine.Runtime.{rid}` packages, consumed by **Phase 4b statement-upload flow on Assets screens** (Phase 4 splits into 4a no-upload CRUD + 4b upload-with-redaction). **Remaining stakeholder gates:** (a) ETA for engine `v1.0.0` release tag + `nuget-runtime-publish.yml` run (gates Phase 4b only); (b) protocol-version negotiation strategy (mirror §8.9 DTO-version-handshake — min/max protocol version pinned per Avalonia client release); (c) Ollama optional-AI surface deconfliction with Plan A's AI Ask feature (Phase 4b can punt to deterministic-rules-only and revisit when AI Ask unparks); (d) installer-size budget impact (~50 MB per shipped RID for sidecar + bundled Tesseract — Phase-0 deliverable to set the hard budget); (e) server-side `Statement-Redacted: true` API implementation — the request-header / metadata contract is **locked in §1.4**; only the implementation task remains, filed as AB#1127 (child Task of AB#670, API track). Parent Feature **AB#1124** (consumer-side) filed 2026-12-17; engine contract drift tracked in AB#1126. **Current gates (2026-12-17), replacing (a) and (d) above and adding (g) to (i):** (a) a usable, versioned engine release on the private feed, not a `v1.0.0` nuget.org publish; (b), (c) and (e) as above; (d) installer size re-measured per RID against the current runtime packages, not the ~50 MB estimate; (f) not a gate: the engine license change the owner decided on 2026-12-17 (§13 #13); (g) the framework and hosting decision, including process isolation (`net11.0` client, CLI, or hybrid; AB#1126); (h) the OS credential-store salt provider (AB#1130), including a fail-closed rule where no store exists; (i) the client statement redaction service (AB#1129).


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
