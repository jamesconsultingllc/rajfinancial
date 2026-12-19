# Avalonia Full-Replacement Migration Plan (v2)

> **⛔ SUPERSEDED 2026-12-18 by [ADR 0004](../adr/0004-stay-on-react-archive-avalonia.md).** The React SPA stays the only client; the Avalonia client was removed from `develop` and archived under the `archive/avalonia-2026-12` tag. Kept for the decision record only. Do not implement against this file.

> **⚠️ SUPERSEDED — HISTORICAL ARTIFACT.** This document is the v2 full-replacement sketch from 2026-05-03 and is **not** the active Avalonia plan. It is preserved here only as a historical reference for the decision trail — it was the direct input to Plan A but has been entirely superseded by the v3 → v9 iteration captured there. The **active, authoritative plan is `2026-05-11-avalonia-replacement-plan-a.md`** (v9, replacement chosen 2026-05-13). Do not implement against this file. Do not file ADO work items against this file. The "pending stakeholder review" status below refers to its 2026-05-03 state and is no longer accurate.

**Status:** SUPERSEDED 2026-05-13 by `2026-05-11-avalonia-replacement-plan-a.md` (v9). Original 2026-05-03 status: Draft — pending stakeholder review.
**Date:** 2026-05-03
**Owner:** _TBD_
**Supersedes:** the desktop-only co-existence sketch (same date) — this version replaces React entirely.
**Related:**
- `src/Client/` (current React + Vite SPA — to be retired)
- `src/Shared/RajFinancial.Shared.csproj` (MemoryPack DTO contracts — reused directly)
- `src/Api/` (Azure Functions — unchanged)
- `docs/features/01-platform-infrastructure.md` (canonical stack ref)

---

## 1. Goal & non-goals

### Goal
Replace the React/TypeScript SPA with a single Avalonia 11 / .NET 10 codebase that ships to **five targets** from one project: Browser (WASM/PWA), Windows desktop, macOS desktop, Linux desktop, iOS, and Android. Reuse `src/Shared` MemoryPack contracts as a direct `ProjectReference`, eliminating the TS DTO codegen pipeline. Re-architect MVVM with `CommunityToolkit.Mvvm`. Auth via MSAL.NET native flows on desktop/mobile; WASM uses a separate auth path (system browser popup or MSAL.js interop).

### Non-goals
- Pixel-perfect Tailwind/shadcn parity. We re-express the same density/IA in Avalonia + FluentAvalonia idioms.
- Marketing landing page port. Static marketing surface stays out (separate concern).
- Offline mode / local-first sync.
- Any API change. The Azure Functions backend is untouched.
- Big-bang launch. Phased per-screen vertical slices behind a feature flag, web SPA stays live until parity GA.

---

## 2. Why Avalonia (revised rationale)

- **One codebase, six targets.** Browser (WASM PWA) + Win/macOS/Linux desktop + iOS/Android. Reduces total surface vs React+native rewrites.
- **Direct MemoryPack reuse.** `Client.Core` `ProjectReference`s `RajFinancial.Shared.csproj` — kills the `gen:dtos` pipeline and contract drift class entirely.
- **Mature MVVM with `CommunityToolkit.Mvvm`** source-gen `[ObservableProperty]` / `[RelayCommand]`.
- **FluentAvalonia** delivers WinUI-grade controls cross-platform.
- **Avalonia 11 WASM browser target** is now production-viable for line-of-business apps (it's the same SkiaSharp render pipeline, so visual fidelity is identical across targets).

Considered & rejected:
- **MAUI** — desktop story still rough on macOS/Linux; mobile-first design.
- **Blazor WASM** — web-first; loses desktop native UX.
- **Electron** — keeps SPA but adds 200 MB and forfeits the MemoryPack-direct win.
- **Uno Platform** — viable alternative; Avalonia chosen for its tighter MVVM + simpler XAML dialect and lower per-platform tax.

Risks of going single-codebase: WASM bundle size, mobile UX divergence (desktop-density screens cramming on phones). Mitigated by the layout strategy in §7.

---

## 3. Current-state recap

| Area | Today |
|---|---|
| Stack | React 18 + TS + Vite + shadcn/ui (Radix) + Tailwind |
| State | TanStack Query v5 (5min stale / 10min gc) |
| Forms | react-hook-form + Zod |
| Auth | MSAL React → Entra External ID (`rajfinancial{dev,prod}.ciamlogin.com`) |
| Routing | react-router v6 (9 routes) |
| Charts | Recharts |
| i18n | react-i18next (en only today) |
| Wire format | MemoryPack binary (with JSON fallback in dev) |
| Scale | ~22.7K LOC TS/TSX, 9 pages, 87 components, 52 UI primitives |
| Mock state | `asset-service.ts` mock-backed; real API for assets not yet wired |

Authenticated pages in scope (all):
1. **Dashboard** — net worth, accounts, activity, charts
2. **Admin Dashboard** — limited admin surface
3. **Assets** — 12 asset types, type-specific metadata, beneficiary assignment, CRUD (largest screen, 465 LOC) — **POC target**
4. **Contacts** — entities, role assignments, CRUD (615 LOC)
5. **Settings** — 8 tabs (Profile, Appearance, Sharing, Subscription, Export, Delete Account, AI Keys, Notifications)

Out of scope: marketing/landing pages.

---

## 4. Target architecture

```
src/
├── Client.App/                          # Single Avalonia app (XAML + DI bootstrap)
│   ├── App.axaml + App.axaml.cs
│   ├── Views/                           # *.axaml + code-behind
│   ├── Controls/                        # custom controls (e.g. SensitiveTextBox)
│   ├── Assets/                          # icons, fonts, brand
│   ├── Styles/                          # ThemeDictionaries (Light/Dark)
│   └── RajFinancial.Client.App.csproj   # multi-target host? see below
├── Client.Desktop/                      # Win/macOS/Linux head (Program.cs Main)
│   └── RajFinancial.Client.Desktop.csproj
├── Client.Browser/                      # WASM head
│   └── RajFinancial.Client.Browser.csproj
├── Client.iOS/                          # iOS head
│   └── RajFinancial.Client.iOS.csproj
├── Client.Android/                      # Android head
│   └── RajFinancial.Client.Android.csproj
├── Client.Core/                         # headless, fully testable
│   ├── ViewModels/
│   ├── Services/                        # IAssetService, IContactService, ...
│   ├── Auth/                            # IAuthTokenProvider + 2 impls (native + WASM)
│   ├── Http/                            # MemoryPackApiClient
│   ├── Caching/                         # IDataCache<,>
│   ├── Validation/                      # FluentValidation
│   ├── Localization/
│   └── RajFinancial.Client.Core.csproj
├── Shared/                              # EXISTING — referenced as-is by Client.Core
└── Api/                                 # EXISTING — unchanged
```

**Layering rule:** `Client.Core` has zero Avalonia dependency → headless xUnit testable + portable. ViewModels live there. `Client.App` owns XAML/Views and depends on `Client.Core`. Heads (Desktop/Browser/iOS/Android) own only the platform entry point + DI bootstrap + platform services (e.g., file pickers, secure storage).

Architecture-test rule: forbid Avalonia refs from `Client.Core` (NetArchTest, joins the existing `Architecture.Tests` suite).

---

## 5. Web → Avalonia translation table

| Web concept | Avalonia replacement | Notes |
|---|---|---|
| React + Vite + shadcn/ui | Avalonia 11.x + .NET 10 + FluentAvalonia | `dotnet new avalonia.app` template, then add heads |
| Tailwind tokens | `Styles` + `ThemeDictionaries` in `App.axaml` | Map gold palette (`#ebbb10` etc.) → resource keys |
| TanStack Query | `IDataCache<TKey,TValue>` over `IMemoryCache` (5min stale / 10min expire) + per-VM `IsLoading`/`Error`/`Items` | Don't over-engineer |
| react-hook-form + Zod | **FluentValidation** + `CommunityToolkit.Mvvm.ObservableValidator` | Reuse server rules from `src/Api/Validators/` where shared |
| Recharts | **LiveChartsCore.SkiaSharpView.Avalonia** | MIT, active. ScottPlot is alternative |
| react-router-dom | FluentAvalonia `NavigationView` (shell) + `RoutedViewHost` content area; `ViewLocator : IDataTemplate` resolves VM→View via DI | URL deep-linking on WASM via `INavigationService` adapter that reads `window.location.hash` |
| MSAL React | **MSAL.NET** `PublicClientApplication` on desktop/mobile; **WAM broker** on Win10+; **system browser** elsewhere; **MSAL.js interop** on WASM (or `WebAuthenticationBroker` popup) | Token cache via `Microsoft.Identity.Client.Extensions.Msal` (DPAPI/Keychain/libsecret/Keystore/Secure Enclave). Two `IAuthTokenProvider` implementations registered per head. |
| Sonner toasts | FluentAvalonia `WindowNotificationManager` + `InfoBar` | |
| Sheet / Drawer | `SplitView` pane (desktop) / `ContentDialog` (mobile) — switch via adaptive layout | |
| react-i18next | resx + `Tr.Get("key")` markup ext or `Avalonia.Localization` | en-only at first |
| Theme toggle | `Application.Current.RequestedThemeVariant` | Persist to user settings |
| `sensitive-input.tsx` | Custom `SensitiveTextBox` with `RevealMode`, clipboard guard, `AutomationProperties` | |
| `ApiErrorBoundary` | Global `IExceptionHandler` + dialog shell wired through DI | 401/403/network → modal interrupt; other → inline `InfoBar` |
| Generated TS DTOs (`gen:dtos`) | Direct `ProjectReference` to `RajFinancial.Shared.csproj` | **Big win** — removes a build pipeline |

---

## 6. Phased plan

Vertical slices, each shippable behind a feature flag for early-adopter testing. Sizing is order-of-magnitude — refine in phase 0.

### Phase 0 — Feasibility spike & ADRs (~1 week)
**Deliverables: a go/no-go recommendation and an ADR set.**
- Audit `src/Shared` for any server-only transitive deps. If present, split `Shared.Contracts`.
- Spike MSAL.NET against the **dev** Entra External ID tenant (desktop). Spike MSAL.js interop against the same tenant from a stub WASM head.
- Coordinate with infra owner: register **two** new Entra app regs:
  - one **public client / native** (desktop + mobile)
  - one **SPA / WASM** (browser head — separate redirect URIs)
- Spike Avalonia WASM bundle size with FluentAvalonia + LiveCharts and confirm acceptable cold-load (target < 5 MB compressed initial chunk; lazy-load chart deps if needed).
- Spike Avalonia iOS + Android with a Hello-World head; confirm provisioning + signing pipeline.
- Decide:
  - Charts library — recommend **LiveChartsCore** (closer to Recharts feel)
  - Dialog approach — recommend **FluentAvalonia ContentDialog**
  - Navigation — recommend **FluentAvalonia NavigationView** with adaptive collapse on mobile
  - Update mechanism (desktop) — recommend **Velopack**
  - WASM hosting — recommend **Static Web Apps** alongside existing Functions (single domain, simpler auth redirect URIs)
- ADRs:
  - `docs/adr/0004-avalonia-as-single-client.md`
  - `docs/adr/0005-msal-net-native-plus-wasm.md`
  - `docs/adr/0006-avalonia-stack-decisions.md`

**Gate:** stakeholder review before phase 1.

### Phase 1 — Foundation (~2 weeks)
- Scaffold `Client.App`, `Client.Core`, `Client.Desktop`, `Client.Browser`. Add to `RajFinancial.sln`. Defer `Client.iOS`/`Client.Android` heads to phase 7.
- Wire `Microsoft.Extensions.DependencyInjection` in `App.axaml.cs` per Avalonia DI docs.
- Add packages: `Avalonia 11.x`, `Avalonia.Browser`, `FluentAvalonia`, `CommunityToolkit.Mvvm 8.x`, `LiveChartsCore.SkiaSharpView.Avalonia`, `FluentValidation`, `Polly`.
- ProjectReference `src/Shared` from `Client.Core`. Verify MemoryPack contracts resolve and round-trip on each head (esp. WASM — confirm `MemoryPackSerializer` works under AOT/IL trim).
- Implement `MemoryPackApiClient` (parity with `src/Client/src/services/api-client.ts`):
  - `IHttpClientFactory` named client
  - `Accept: application/x-memorypack`, JSON fallback
  - Bearer token from `IAuthTokenProvider`
  - `ApiException(code, message, status)` parity with TS `ApiError`
  - Polly retry on transient (1 retry on 5xx/network, none on 4xx — matches React Query)
- Implement two `IAuthTokenProvider`s:
  - `MsalNetAuthService` (desktop + mobile; `PublicClientApplication`, broker on Win10+, system browser elsewhere, `Microsoft.Identity.Client.Extensions.Msal` cache)
  - `MsalJsAuthService` (WASM; JS interop into MSAL.js via Avalonia.Browser JS bridge)
- Build `ShellView`: NavigationView (Dashboard / Assets / Contacts / Settings / Admin), theme toggle, profile menu, adaptive collapse for narrow viewports.
- Wire Serilog (file sink + console for desktop; console + remote sink for WASM).
- Smoke test: sign in → call `/auth/me` → render profile JSON. **All 4 heads must pass smoke test before phase 2.**

### Phase 2 — POC: Assets vertical slice (~2 weeks) — exit POC gate
**Why Assets first as POC** (per stakeholder choice): forces real API + MemoryPack + auth integration; largest screen exercises type-descriptor pattern; today's mock-backed `asset-service.ts` lets us land the real `IAssetService` against the live API and benefit both clients during the transition.

Deliverables:
- `IAssetTypeFieldDescriptor` registry in `Client.Core`. Each descriptor: per-asset-type field name, label, control kind (`TextBox`/`NumberBox`/`DatePicker`/etc.), validation. Form view picks `DataTemplate`s by descriptor — same pattern as the TS metadata table, just as `IDataTemplate`.
- `AssetsViewModel` over `DataGrid` with sortable columns, filter `TextBox`, type filter chips.
- `AssetFormSheet` → `SplitView` pane on desktop, `ContentDialog` on mobile; same VM, view selected by adaptive trigger.
- `BeneficiaryAssignmentDialog` — `ContentDialog` with two-pane (assets ↔ contacts).
- `CoverageWarning` — `InfoBar` above the grid.
- Real `IAssetService` against live API (replace mock).
- Headless ViewModel tests (Avalonia.Headless.XUnit) covering CRUD round-trip + descriptor selection.
- **Run on all 4 heads** (Desktop Win/macOS, Browser, plus Linux smoke).

**POC gate:** team review of the slice. Decision points:
- Does the descriptor pattern scale to 12 asset types without ceremony?
- Is WASM cold-load acceptable for the Asset list?
- Does adaptive layout feel right on a phone-sized viewport (Browser DevTools)?

If gate passes → proceed. If not → revise architecture before further investment.

### Phase 3 — Settings (~1 week)
Lowest-risk vertical slice after POC: small, mostly forms, no charts, exercises every cross-cutting concern.
- Port all 8 tabs. Do **ProfileTab** end-to-end first as the reference; document conventions in `docs/patterns/avalonia-vertical-slice.md`.
- Validates: navigation, two-way binding, validation, mutation, toast, error handling, theme persistence.

### Phase 4 — Contacts (~1 week)
- `ContactsViewModel` over `DataGrid` with sortable columns and filter `TextBox`.
- `ContactFormSheet` → `SplitView` pane / `ContentDialog`.
- `ContactTypeSelector` → `ItemsControl` with `CommandParameter`.
- Reuse role enums from `Shared`.

### Phase 5 — Dashboard (~1 week)
- Net worth summary, accounts, activity feed.
- LiveChartsCore: `CartesianChart` for trend, `PieChart` for allocation.
- Adaptive `Grid` layout with breakpoints (`OnPropertyChangedHandler` on `Bounds.Width`).

### Phase 6 — Admin (~3 days)
- AdminDashboard parity. Mostly tables.

### Phase 7 — Mobile heads + hardening + packaging (~3 weeks)
- Add `Client.iOS` and `Client.Android` heads. Re-test every flow on both.
- Localization scaffolding (en only at first; structure ready for additional locales).
- Accessibility pass: keyboard nav, `AutomationProperties` on every interactive element, focus visuals, screen reader smoke.
- Crash reporting (Sentry.Avalonia preferred; falls back to AppCenter if Sentry mobile support lags).
- Publish profiles:
  - Desktop: `win-x64`, `osx-arm64`, `osx-x64`, `linux-x64` single-file self-contained
  - Browser: WASM AOT bundle deployed to Static Web Apps
  - iOS: TestFlight build via `dotnet publish -f net10.0-ios`
  - Android: signed AAB → internal testing track
- Code signing:
  - Windows: `signtool` + EV cert (or **Azure Trusted Signing**)
  - macOS: Developer ID Application + notarization (`notarytool submit`)
  - iOS: Apple Developer Program signing
  - Android: Play App Signing
- Velopack (desktop) packaging + auto-update feed (Azure Blob Storage).

### Phase 8 — SPA retirement & rollout (~2-4 weeks of dogfooding)
- Internal dogfooding first (1–2 weeks).
- Opt-in beta: Avalonia browser head served from `/v2/*` route, SPA stays at `/`.
- Telemetry parity check vs React: dashboard load, asset CRUD success rate, sign-in success rate.
- GA: when crash-free sessions > 99.5% over 2 weeks AND telemetry parity ±5%.
- Post-GA: redirect SPA routes to Avalonia browser head; archive `src/Client/` after 30 days observation; finally delete it.

**Total rough estimate: 11–13 weeks of focused engineering** (single owner, no parallelism). Add 2–3 weeks for Entra coordination, signing certs procurement, and beta feedback iteration.

---

## 7. Cross-cutting concerns

### Auth (`Client.Core/Auth/`)
- `IAuthTokenProvider` abstraction — single contract.
- Two implementations registered per head:
  - `MsalNetAuthService` for desktop + iOS + Android
    - `PublicClientApplicationBuilder.Create(<native-app-reg-clientId>)`
    - `.WithAuthority("https://rajfinancialdev.ciamlogin.com/rajfinancialdev.onmicrosoft.com")`
    - `.WithRedirectUri("http://localhost")` (system browser) or `.WithBroker()` on Win10+
    - Scopes mirror `src/Client/src/auth/authConfig.ts` — same `api://rajfinancial-api-{env}/user_impersonation`
    - Token cache persisted via `Microsoft.Identity.Client.Extensions.Msal` (DPAPI / Keychain / libsecret / Android Keystore / iOS Secure Enclave)
  - `MsalJsAuthService` for WASM
    - JS interop into MSAL.js (`@azure/msal-browser`) loaded via `<script>` in the Avalonia.Browser host page
    - Uses **PKCE with redirect** (or popup); session storage cache
    - Same scopes; **separate Entra app registration of type SPA** with `https://app.rajfinancial.com` and `http://localhost:5000` as redirect URIs
- Silent-then-interactive policy mirrors current SPA exactly.
- **Two app registrations.** Native and SPA cannot share a redirect URI strategy; combining them in one reg breaks Entra's public-client/SPA distinction.

### HTTP / MemoryPack (`Client.Core/Http/`)
- `IHttpClientFactory` named client; base URL from settings (`appsettings.json` + per-env override).
- Request: `MemoryPackSerializer.Serialize(request)`, `Content-Type: application/x-memorypack`.
- Response: respect `Content-Type` — MemoryPack or JSON fallback (parity with `api-client.ts:160-172`).
- Errors: deserialize `{code, message}` from JSON body even when binary expected; throw `ApiException`.
- Polly: 1 retry on 5xx / network, no retry on 4xx (matches React Query's `retry: 1`).
- **WASM consideration:** MemoryPack works under AOT but verify in phase 1 with at least one full DTO round-trip (it's a tier-1 supported scenario but trim warnings can hide.)

### State / data fetching
- No TanStack Query equivalent. Each VM owns:
  - `[ObservableProperty] bool _isLoading;`
  - `[ObservableProperty] string? _errorMessage;`
  - `ObservableCollection<TItem> Items { get; }`
- Cache shared across VMs via `IDataCache<TKey,TValue>` thin wrapper over `IMemoryCache` with TTL parity (5 min stale / 10 min expire).
- 401/403/network failures bubble through global `IExceptionHandler` registered on the shell — desktop equivalent of `ApiErrorBoundary`.

### Validation
- **FluentValidation**, with rules co-located with VMs.
- Where the rule already exists in `src/Api/Validators/`, reference it directly from `Client.Core` (validators are server-side today; see if they can be moved to `Shared` or a new `Shared.Validation` to be shared safely without leaking server deps — this is a phase 0 audit item).
- Bind `INotifyDataErrorInfo` errors to FluentAvalonia validation visuals.

### Theming
- `App.axaml` defines `ThemeDictionaries` for Light/Dark.
- Theme toggle binds to `Application.Current.RequestedThemeVariant`.
- Persist preference to platform-appropriate storage (LocalApplicationData JSON on desktop; `localStorage` on WASM; user defaults on mobile).
- Map current Tailwind tokens (gold gradient, sidebar palette, etc.) into resource keys — done once during phase 1.

### Localization
- `Resources.en.resx` per feature; `Tr` markup extension.
- en-only at v1; structure must support adding locales without refactor.

### Navigation
- Top-level: FluentAvalonia `NavigationView` (Dashboard / Assets / Contacts / Settings / Admin).
- Content area: `ContentControl` bound to `CurrentViewModel`; `ViewLocator : IDataTemplate` resolves VM → View via DI.
- Modals: `ContentDialog`. Sheets: `SplitView` pane.
- **WASM URL deep-linking** via `INavigationService` adapter that reads/writes `window.location.hash` (e.g., `#/assets`, `#/assets/<id>`).
- **Mobile** uses the same NavigationView with adaptive `IsPaneOpen` collapse — drawer-style on narrow viewports.

### Adaptive layout
- One XAML per view, adapt via:
  - `Bounds.Width` triggers in code-behind, flipping `Visual States` or swapping `DataTemplate`s
  - Or `OnSizeChanged` event toggling `LayoutMode` enum on the VM
- Breakpoints: `Compact <600`, `Medium 600-1008`, `Wide >1008` — match common Fluent guidance.

### Logging / observability
- Serilog → file sink (rolling daily, in `LocalApplicationData`) on desktop/mobile.
- WASM: console + remote HTTP sink to a future `/api/v1/client-logs` endpoint (out of scope until phase 7).
- OpenTelemetry exporter optional v2.
- Crash reporting via Sentry.Avalonia (decide in phase 0).

### Update / distribution
- **Desktop:** Velopack — single tooling for Win + macOS + Linux, delta updates, auto-update on launch. Feed in Azure Blob Storage. Channels: `stable`, `beta`, `internal`.
- **Browser (WASM):** Static Web Apps deploy from CI; cache-bust via fingerprinted bundle filenames. No "auto-update" — page refresh.
- **Mobile:** TestFlight + Play Store internal track for beta; later App Store + Play Store stable tracks.

---

## 8. Testing strategy

| Layer | Tooling | Notes |
|---|---|---|
| ViewModels (Client.Core) | xUnit + AutoFixture + NSubstitute | Same idioms as existing `Api.Tests` |
| Validation rules | xUnit | |
| Architectural conventions | NetArchTest in `Architecture.Tests` | Forbid Avalonia refs from `Client.Core` |
| Visual smoke / interaction | Avalonia.Headless + Avalonia.Headless.XUnit | Render shell, click nav, assert VM swap |
| End-to-end | Defer until phase 7. Optional: Appium with WinAppDriver / Mac driver / iOS / Android | Web E2E via Playwright still possible against the Avalonia.Browser DOM |
| Performance | Manual baselines: cold start (each head), sign-in latency, asset list render with 1000 items |

---

## 9. Risks & mitigations

| Risk | Likelihood | Impact | Mitigation |
|---|---|---|---|
| `Shared` has server-only transitive deps | Med | Med | Audit in phase 0; split `Shared.Contracts` if needed |
| Validators currently in `src/Api/Validators/` not shareable | High | Low | Phase 0 audit. Move shareable ones to `Shared.Validation`. |
| Two Entra app regs blocked on infra | Med | High | Coordinate phase 0; can spike against dev tenant in parallel |
| WASM cold-load too heavy with FluentAvalonia + LiveCharts | Med | High | Phase 0 spike with realistic content; fallback: ScottPlot or chart-on-demand chunk; AOT trim aggressively |
| MSAL.js interop on WASM brittle (two auth code paths) | Med | High | Extract `IAuthTokenProvider` cleanly; integration tests for both paths in phase 1 |
| Visual fidelity gap (Tailwind → Avalonia) | High | Low | Reframe: not a goal. Re-design within Avalonia idioms. |
| Code-signing cert procurement delay (especially Apple) | High | Med | Start procurement in phase 0; ship unsigned beta channel for desktop dogfooding; iOS/Android only ship via store tracks |
| MemoryPack version drift between Shared and client packages | Low | High | Pin via `Directory.Packages.props` |
| `sensitive-input.tsx` parity (PII redaction in clipboard / a11y tree) | Med | High | Custom `SensitiveTextBox`; security review before Asset/Contact phases ship |
| FluentAvalonia API breakage (active project) | Low | Med | Pin versions; review release notes per upgrade |
| Mobile UX divergence (desktop screens cramped) | High | Med | Adaptive layouts; phase 7 explicit mobile UX pass |
| SPA route handoff during phase 8 (sessions/cookies/auth state) | Med | High | `/v2/*` opt-in route during transition; redirect at GA; share Entra session via SSO so users don't re-login |
| Velopack maturity | Med | Med | Backup: Squirrel.Windows + Sparkle for mac; decide in phase 7 if needed |

---

## 10. Open questions (decide before phase 1)

1. **Branch / PR strategy:** long-lived `feature/avalonia-migration` branch with vertical-slice PRs into it, or PR-per-slice direct to `develop` behind a build flag and a Vite/Avalonia disambiguator on the routes? **Recommend** the long-lived branch — easier to keep React stable.
2. **Hosting for browser head:** new Static Web App alongside existing Functions, or replace the existing SWA's static asset bundle in place? **Recommend** new SWA at `app.rajfinancial.com/v2` until GA, then swap `app.rajfinancial.com`.
3. **OS targets v1 GA:** Win11 x64 + macOS 13+ arm64 + Browser + iOS 17+ + Android 13+. Linux on demand?
4. **Owner of two Entra app regs + signing certs?** Needs a named infra owner.
5. **Plaid / Anthropic SDKs:** stay server-side only? **Recommend yes** — no native SDKs in client.
6. **Telemetry destination:** existing OTel pipeline or Sentry?
7. **Charts library:** confirm LiveChartsCore vs ScottPlot via 1-day spike in phase 0.
8. **In-scope for "Admin" parity?** What admin features actually exist today? `AdminDashboard.tsx` is small.
9. **WASM AOT vs interpreted:** AOT for bundle-size + perf, but longer CI builds and trim warnings. **Recommend** start interpreted, switch to AOT in phase 7 hardening.

---

## 11. Acceptance criteria (v1 GA)

- [ ] All authenticated SPA pages have Avalonia parity (Dashboard, Assets, Contacts, Settings, Admin).
- [ ] Sign-in via Entra External ID works on Browser, Win, macOS, iOS, Android.
- [ ] Asset CRUD round-trips MemoryPack against the live API on every head.
- [ ] Theme toggle works and persists across launches on every head.
- [ ] Localization scaffolding in place (en).
- [ ] Crash reporting wired and reporting > 99.5% crash-free sessions over 2 weeks of beta.
- [ ] Signed installers for `win-x64`, `osx-arm64`; signed mobile builds in store internal tracks; auto-update verified on desktop.
- [ ] WASM cold-load < 5s on a typical broadband connection, < 5 MB compressed initial chunk.
- [ ] Architecture tests forbid Avalonia refs from `Client.Core`.
- [ ] Headless ViewModel tests cover core flows.
- [ ] React SPA archived; routes redirect to Avalonia browser head.

---

## Appendix A — Suggested NuGet baseline

```
Avalonia                                            11.x (latest stable)
Avalonia.Desktop                                    (Client.Desktop)
Avalonia.Browser                                    (Client.Browser)
Avalonia.iOS                                        (Client.iOS)
Avalonia.Android                                    (Client.Android)
Avalonia.Themes.Fluent
Avalonia.Diagnostics                                (Debug only)
FluentAvalonia
CommunityToolkit.Mvvm                               8.x
Microsoft.Extensions.DependencyInjection
Microsoft.Extensions.Hosting
Microsoft.Extensions.Http
Microsoft.Extensions.Configuration.Json
Microsoft.Identity.Client
Microsoft.Identity.Client.Broker                    (Windows desktop)
Microsoft.Identity.Client.Extensions.Msal
MemoryPack                                          (transitive via Shared, pinned in Directory.Packages.props)
LiveChartsCore.SkiaSharpView.Avalonia
FluentValidation
Polly
Serilog + Serilog.Sinks.File + Serilog.Sinks.Console
Velopack                                            (phase 7, desktop)
Sentry.Avalonia                                     (phase 7)
```

## Appendix B — Files referenced

- Current API client: `src/Client/src/services/api-client.ts:97`
- Current MSAL config: `src/Client/src/auth/authConfig.ts`
- Current routes: `src/Client/src/App.tsx:69`
- Current asset service (mock): `src/Client/src/services/asset-service.ts`
- Shared contracts root: `src/Shared/RajFinancial.Shared.csproj`
- Plan convention example: `docs/plans/2026-03-08-entity-restructure.md`

## Appendix C — POC scope (phase 2 detail)

**Goal:** prove the architecture by rebuilding the **Assets** screen end-to-end on every Phase-1 head (Desktop Win + macOS, Browser).

**Deliverables:**
1. `IAssetTypeFieldDescriptor` registry covering all 12 asset types
2. `AssetsViewModel` + `AssetsView.axaml` (DataGrid + filters)
3. `AssetFormSheet` adaptive (`SplitView` pane on wide / `ContentDialog` on narrow)
4. `BeneficiaryAssignmentDialog`
5. `CoverageWarning` `InfoBar`
6. Real `IAssetService` against live API (replace current mock)
7. Headless tests: descriptor selection, CRUD round-trip, validation
8. Smoke run on all Phase-1 heads

**POC pass criteria:**
- All 12 asset types render and submit without code-per-type ceremony
- WASM cold-load + Asset list render < 5s on typical broadband
- Adaptive layout looks reasonable at narrow widths (DevTools mobile emulation)
- MemoryPack round-trip works on WASM (no AOT/trim regressions)
- Headless tests green; arch tests green

If any criterion fails → revise architecture before phase 3.
