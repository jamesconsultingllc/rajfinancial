# Avalonia Desktop Migration Plan

> **⛔ SUPERSEDED 2026-12-18 by [ADR 0004](../adr/0004-stay-on-react-archive-avalonia.md).** The React SPA stays the only client; the Avalonia client was removed from `develop` and archived under the `archive/avalonia-2026-12` tag. Kept for the decision record only. Do not implement against this file.

> **⚠️ SUPERSEDED — HISTORICAL ARTIFACT.** This document is the early co-existence-style desktop-migration sketch from 2026-05-03 and is **not** the active Avalonia plan. It is preserved here only as a historical reference for the decision trail (it informed the v2 replacement plan, which in turn informed Plan A). The **active, authoritative plan is `2026-05-11-avalonia-replacement-plan-a.md`** (v9, replacement chosen 2026-05-13). Do not implement against this file. Do not file ADO work items against this file. The "pending stakeholder review" status below refers to its 2026-05-03 state and is no longer accurate.

**Status:** SUPERSEDED 2026-05-13 by `2026-05-11-avalonia-replacement-plan-a.md` (v9). Original 2026-05-03 status: Draft — pending stakeholder review.
**Date:** 2026-05-03
**Owner:** _TBD_
**Related:**
- `src/Client/` (current React + Vite SPA)
- `src/Shared/RajFinancial.Shared.csproj` (MemoryPack DTO contracts — reusable)
- `docs/features/01-platform-infrastructure.md` (canonical stack ref)

---

## 1. Goal & non-goals

### Goal
Stand up an Avalonia 11 / .NET 10 desktop client (`src/Client.Desktop`) that reaches feature parity with the React SPA's authenticated surface (Dashboard, Assets, Contacts, Settings, Admin) while reusing the existing `Shared` MemoryPack contracts and the existing Azure Functions API unchanged.

### Non-goals
- Replacing the React SPA. The two clients **coexist** — the SPA stays the primary surface for casual / mobile users; the desktop app targets power users (advisors, admins, HNW client households who want a richer client).
- Porting the public landing page. Marketing surface stays web-only.
- Mobile (iOS/Android). Avalonia supports it but it's out of scope for v1.
- Offline mode. Current SPA has none; don't introduce it now.
- A new design language. Visual parity is **not** the bar — re-express the same information density using Avalonia idioms (FluentAvalonia / Semi). Pixel-matching Tailwind is a trap.

---

## 2. Why Avalonia (very short)

Cross-platform .NET desktop, mature MVVM story, FluentAvalonia gives WinUI-grade controls on macOS/Linux, and crucially: **the existing `Shared` project's MemoryPack DTOs become a direct `ProjectReference`** — eliminating the TypeScript code-generation pipeline (`gen:dtos`) and an entire class of contract drift. Considered but rejected: WPF (Windows-only), MAUI (immature desktop story), Electron (re-uses the SPA but adds 200MB and forfeits the MemoryPack-direct win).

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
| Mock state | `asset-service.ts` is **still mock-backed** — convenient: real API for assets is not yet a dependency |

Authenticated pages (in-scope):
1. **Dashboard** — net worth, accounts, activity, charts
2. **Admin Dashboard** — admin views (limited surface)
3. **Assets** — 12 asset types, type-specific metadata fields, beneficiary assignment, CRUD (largest screen, 465 LOC)
4. **Contacts** — entities, roles (Owner/Beneficiary/Trustee/PoA/etc.), CRUD (615 LOC)
5. **Settings** — 8 tabs (Profile, Appearance, Sharing, Subscription, Export, Delete Account, AI Keys, Notifications)

---

## 4. Target architecture

```
src/
├── Client.Desktop/                  # Avalonia views, App.axaml, Program.cs
│   ├── Views/                       # *.axaml + *.axaml.cs
│   ├── Controls/                    # custom controls (e.g. SensitiveInput)
│   ├── Assets/                      # icons, fonts
│   └── RajFinancial.Client.Desktop.csproj
├── Client.Core/                     # headless, fully testable
│   ├── ViewModels/
│   ├── Services/                    # IAssetService, IContactService, ...
│   ├── Auth/                        # IAuthTokenProvider + MsalAuthService
│   ├── Http/                        # MemoryPackApiClient
│   ├── Caching/                     # IDataCache<,> over IMemoryCache
│   ├── Validation/                  # FluentValidation rules (shared with API where possible)
│   ├── Localization/
│   └── RajFinancial.Client.Core.csproj
├── Shared/                          # EXISTING — referenced as-is by Client.Core
└── Api/                             # EXISTING — unchanged
```

**Why split Desktop / Core:** Core has zero Avalonia dependency, so ViewModels are testable headlessly with xUnit (matching the existing `Architecture.Tests` discipline) and a future mobile target stays an option without rework.

**Reuse `Shared` directly.** Audit `src/Shared` first: it must not transitively pull anything server-only (HttpClient implementations, EF Core, Azure SDKs). If it does, split out a `Shared.Contracts` sub-project.

---

## 5. Web → Avalonia translation table

| Web concept | Avalonia replacement | Notes |
|---|---|---|
| React + Vite | Avalonia 11.x + .NET 10 | `dotnet new avalonia.mvvm` template |
| shadcn/ui + Radix primitives | **FluentAvalonia** (NavigationView, ContentDialog, InfoBar, TeachingTip, NumberBox) + native Avalonia controls | Closest visual + interaction parity to current Radix design |
| Tailwind tokens | `Styles` + `ThemeDictionaries` in `App.axaml` | Map Tailwind palette → Resource keys (`BrandGold`, `Sidebar*`, `Accent*`) |
| TanStack Query | `IDataCache<TKey,TValue>` over `IMemoryCache` (5min stale / 10min expire), per-VM `IsLoading`/`Error`/`Items` triad | Don't over-engineer — desktop refetch needs are simpler than web |
| react-hook-form + Zod | **FluentValidation** + CommunityToolkit.Mvvm `ObservableValidator` | FluentValidation is already used server-side; reuse rules where shared |
| Recharts | **LiveChartsCore.SkiaSharpView.Avalonia** | MIT, active. ScottPlot is alternative if more analytical |
| react-router-dom | FluentAvalonia `NavigationView` (shell) + custom `RoutedViewHost` for content area; `ViewLocator` for VM→View | Decision in §10 |
| MSAL React | **MSAL.NET** `PublicClientApplication`; WAM broker on Win10+, system browser elsewhere | Token cache via `Microsoft.Identity.Client.Extensions.Msal` (DPAPI / Keychain / libsecret) |
| Sonner toasts | FluentAvalonia `WindowNotificationManager` + `InfoBar` | |
| Sheet / Drawer | `SplitView` pane or `ContentDialog` (FluentAvalonia) | |
| react-helmet-async | n/a | |
| react-i18next | resx + `Tr.Get("key")` markup ext, or `Avalonia.Localization` community lib | en-only today; trivial scaffolding |
| Theme toggle | `Application.Current.RequestedThemeVariant = ThemeVariant.Dark` | |
| `sensitive-input.tsx` | Custom `SensitiveTextBox` control with `RevealMode`, copy-to-clipboard guard, `AutomationProperties.AccessibilityView=Raw` | |
| `ApiErrorBoundary` | Global `IExceptionHandler` + dialog shell wired through DI | 401/403/network → modal interrupt; other errors → inline |
| Generated TS DTOs (`gen:dtos`) | Direct `ProjectReference` to `RajFinancial.Shared.csproj` | **Big win.** Removes a build pipeline. |

---

## 6. Phased plan

Vertical slices, each shippable behind a feature flag for early-adopter testing. Rough order-of-magnitude sizing only — refine in phase 0.

### Phase 0 — Spike & decisions (~3 days)
- Audit `src/Shared` for any server-only transitive deps. If present, split `Shared.Contracts`.
- Spike MSAL.NET against the **dev** Entra External ID tenant. Confirm public-client redirect URI strategy (`http://localhost` listener or platform broker).
- Coordinate with infra owner: register a **new** Entra app registration of type "public client / native" — separate from the SPA registration. Update `infra/` Bicep + `scripts/infra/entra-config-{dev,prod}.json`.
- Decide:
  - Charts library — **recommend LiveChartsCore** (closer to Recharts feel)
  - Dialog approach — **recommend FluentAvalonia ContentDialog** (no extra dep)
  - Navigation — **recommend FluentAvalonia NavigationView**
  - Update mechanism — **recommend Velopack** (Avalonia-friendly, cross-platform)
- Output: a short ADR under `docs/adr/0004-avalonia-desktop-stack.md`.

### Phase 1 — Foundation (~1 week)
- Scaffold `Client.Desktop` and `Client.Core`. Add to `RajFinancial.sln`.
- Wire `Microsoft.Extensions.DependencyInjection` in `App.axaml.cs` per Avalonia DI docs.
- Add `CommunityToolkit.Mvvm`, `FluentAvalonia`, `LiveChartsCore.SkiaSharpView.Avalonia`, `FluentValidation`.
- ProjectReference `src/Shared` from `Client.Core`. Verify MemoryPack contracts resolve and round-trip.
- Implement `MemoryPackApiClient` (parity with `src/Client/src/services/api-client.ts:97`):
  - `IHttpClientFactory` named client
  - `Accept: application/x-memorypack`, JSON fallback
  - Bearer token from `IAuthTokenProvider`
  - `ApiException(code, message, status)` parity with TS `ApiError`
  - Polly retry on transient
- Implement `MsalAuthService`:
  - `PublicClientApplication.Builder`
  - WAM on Windows (`Microsoft.Identity.Client.Broker`), system browser elsewhere
  - Persisted token cache (`Microsoft.Identity.Client.Extensions.Msal`)
  - `IAuthTokenProvider.GetTokenAsync()` mirrors the silent-then-interactive pattern in `api-client.ts:25-47`
- Build `ShellView`: NavigationView (Dashboard / Assets / Contacts / Settings / Admin), theme toggle, profile menu.
- Wire serilog (file sink + console).
- Smoke test: sign in → call `/auth/me` → render profile JSON.

### Phase 2 — Settings (~1 week)
Lowest-risk vertical slice: small, mostly forms, no charts, exercises every cross-cutting concern.
- Port all 8 tabs. Do **ProfileTab** end-to-end first as the reference; document conventions in `docs/patterns/avalonia-vertical-slice.md`.
- Validates: navigation, two-way binding, validation, mutation, toast, error handling, theme persistence.

### Phase 3 — Contacts (~1 week)
- `ContactsViewModel` over a `DataGrid` with sortable columns and filter `TextBox`.
- `ContactFormSheet` → `SplitView` pane (or `ContentDialog`) with Save/Cancel.
- `ContactTypeSelector` → `ItemsControl` with `CommandParameter`.
- Reuse role enums from `Shared`.

### Phase 4 — Assets (~2 weeks)
Largest screen. The interesting piece is `type-specific-fields.ts`.
- Port to `IAssetTypeFieldDescriptor` registry in `Client.Core`. A descriptor declares per-asset-type field name, label, control kind, validation. The form view picks `DataTemplate`s by descriptor — same pattern as the TS metadata table, just as `IDataTemplate`.
- `AssetFormSheet` → flyout / dialog driven by descriptors.
- `BeneficiaryAssignmentDialog` → `ContentDialog` with two-pane (assets ↔ contacts).
- `CoverageWarning` → `InfoBar` above the grid.
- Note: today `asset-service.ts` is mock-backed. Either (a) port mocks for parity then swap to real API when both clients land, or (b) build the real service first and let the SPA also benefit. **Recommend (b).**

### Phase 5 — Dashboard (~1 week)
- Net worth summary, accounts, activity feed.
- LiveChartsCore: `CartesianChart` for trend, `PieChart` for allocation.
- `Grid` layout with responsive breakpoints (`OnPropertyChangedHandler` on `Bounds.Width`).

### Phase 6 — Admin (~3 days)
- AdminDashboard parity. Mostly tables.

### Phase 7 — Hardening & packaging (~2 weeks)
- Localization scaffolding (en only at first; structure ready for additional locales).
- Accessibility pass: keyboard nav, `AutomationProperties` on every interactive element, focus visuals.
- Crash reporting (Sentry.Avalonia or AppCenter).
- Publish profiles: `win-x64`, `osx-arm64`, `osx-x64` single-file self-contained.
- Code signing:
  - Windows: `signtool` + EV cert (or Azure Trusted Signing).
  - macOS: Developer ID Application + notarization (`notarytool submit`).
- **Velopack** packaging + auto-update feed (recommend hosting in Azure Blob Storage alongside existing infra).

### Phase 8 — Rollout (ongoing)
- Internal dogfooding first (1–2 weeks).
- Opt-in beta channel for select clients/advisors.
- GA when crash-free sessions > 99.5% over 2 weeks.
- Telemetry parity check: dashboard load, asset CRUD success rate, sign-in success rate.

**Total rough estimate: 7–8 weeks of focused engineering** (one engineer, no parallelism). Add 2–3 weeks for Entra coordination, signing certs procurement, and beta feedback iteration.

---

## 7. Cross-cutting concerns (details)

### Auth (`Client.Core/Auth/`)
- `MsalAuthService : IAuthTokenProvider`
- `PublicClientApplicationBuilder`
  - `.WithClientId(<new native app reg>)`
  - `.WithAuthority("https://rajfinancialdev.ciamlogin.com/rajfinancialdev.onmicrosoft.com")`
  - `.WithRedirectUri("http://localhost")` (system browser) or `.WithBrokerPreview()` on Win10+
  - Scopes mirror `src/Client/src/auth/authConfig.ts:73-77` — same `api://rajfinancial-api-{env}/user_impersonation`
- Token cache persisted via `Microsoft.Identity.Client.Extensions.Msal` storage builder (DPAPI / Keychain / libsecret).
- Silent-then-interactive policy mirrors current SPA exactly.

### HTTP / MemoryPack (`Client.Core/Http/`)
- `IHttpClientFactory` named client, base URL from settings (`appsettings.json` + per-env override).
- Request: serialize via `MemoryPackSerializer.Serialize(request)`, set `Content-Type: application/x-memorypack`.
- Response: respect `Content-Type` — MemoryPack or JSON fallback (parity with `api-client.ts:160-172`).
- Errors: deserialize `{code, message}` from JSON body even when binary expected (mirrors `api-client.ts:148-156`); throw `ApiException`.
- Polly: 1 retry on 5xx / network, no retry on 4xx (matches React Query's `retry: 1`).

### State / data fetching
- No TanStack Query equivalent. Each ViewModel owns:
  - `[ObservableProperty] bool _isLoading;`
  - `[ObservableProperty] string? _errorMessage;`
  - `ObservableCollection<TItem> Items { get; }`
- Cache shared across VMs via `IDataCache<TKey,TValue>` thin wrapper over `IMemoryCache` with TTL parity (5 min stale / 10 min expire).
- 401/403/network failures bubble through a global `IExceptionHandler` registered on the shell — desktop equivalent of `ApiErrorBoundary` in `src/Client/src/App.tsx:31-36`.

### Validation
- **FluentValidation**, with rules co-located with VMs.
- Where the rule already exists in `src/Shared/Validators/`, reference it directly.
- Bind `INotifyDataErrorInfo` errors to FluentAvalonia validation visuals.

### Theming
- `App.axaml`:
  ```xml
  <Application.Resources>
    <ResourceDictionary>
      <ResourceDictionary.ThemeDictionaries>
        <ResourceDictionary x:Key="Light">…</ResourceDictionary>
        <ResourceDictionary x:Key="Dark">…</ResourceDictionary>
      </ResourceDictionary.ThemeDictionaries>
    </ResourceDictionary>
  </Application.Resources>
  ```
- Theme toggle binds to `Application.Current.RequestedThemeVariant`.
- Persist preference to user settings (LocalApplicationData JSON).
- Map current Tailwind tokens (gold gradient, sidebar palette, etc.) into resource keys — done once during phase 1.

### Localization
- `Resources.en.resx` per feature; `Tr` markup extension for binding.
- Acceptable to do en-only at v1; structure must support adding locales without refactor.

### Navigation
- `FluentAvalonia.UI.Controls.NavigationView` for top-level (Dashboard / Assets / Contacts / Settings / Admin).
- Content area is a `ContentControl` bound to `CurrentViewModel`; `ViewLocator : IDataTemplate` resolves VM → View via DI (per Avalonia ViewLocator-with-DI pattern).
- Modals: `ContentDialog`. Sheets: `SplitView` pane.

### Logging / observability
- Serilog → file sink (rolling daily, in `LocalApplicationData`).
- OpenTelemetry exporter optional v2.
- Crash reporting via Sentry.Avalonia (decide in phase 0).

### Update / distribution
- **Velopack** — single tooling for Windows + macOS + Linux, delta updates, auto-update on launch.
- Update feed in Azure Blob Storage under existing subscription.
- Channels: `stable`, `beta`, `internal`.

---

## 8. Testing strategy

| Layer | Tooling | Notes |
|---|---|---|
| ViewModels (Client.Core) | xUnit + AutoFixture + NSubstitute | Same idioms as existing `Api.Tests` |
| Validation rules | xUnit | |
| Architectural conventions | NetArchTest extension to existing `Architecture.Tests` | Forbid Avalonia refs from `Client.Core` |
| Visual smoke / interaction | Avalonia.Headless + Avalonia.Headless.XUnit | Render shell, click nav, assert VM swap |
| End-to-end | Defer; Playwright doesn't help here. Optional later: Appium with WinAppDriver + Mac driver |
| Performance | Manual baseline: cold start, sign-in latency, asset list render with 1000 items |

---

## 9. Risks & mitigations

| Risk | Likelihood | Impact | Mitigation |
|---|---|---|---|
| `Shared` has server-only transitive deps | Med | Med | Audit in phase 0; split `Shared.Contracts` if needed |
| Entra public-client app reg blocked on infra | Med | High | Coordinate phase 0; can spike against dev tenant in parallel |
| Visual fidelity gap (Tailwind → Avalonia) | High | Low | Reframe: not a goal. Re-design within Avalonia idioms. |
| Code-signing cert procurement delay | High | Med | Start procurement in phase 0; ship unsigned beta channel for dogfooding |
| MemoryPack version drift between Shared and client packages | Low | High | Pin via `Directory.Packages.props` |
| `sensitive-input.tsx` parity (PII redaction in clipboard / a11y tree) | Med | High | Custom `SensitiveTextBox` with explicit a11y + clipboard guard; security review before Asset/Contact phases ship |
| FluentAvalonia API breakage (active project) | Low | Med | Pin versions; review release notes per upgrade |
| Velopack maturity | Med | Med | Backup: Squirrel.Windows + Sparkle for mac; decide in phase 7 if needed |

---

## 10. Open questions (decide before phase 1)

1. **OS targets v1?** Recommend Win11 x64 + macOS 13+ arm64. Linux on demand.
2. **Coexist with SPA, or migrate users off?** Recommend coexist indefinitely.
3. **Distribution channel?** Velopack feed in Azure Blob? Microsoft Store / Mac App Store later?
4. **Owner of Entra public-client app reg + signing certs?** Needs an infra owner named.
5. **Plaid / Anthropic SDKs:** stay server-side only? (Recommend yes — no native SDKs in client.)
6. **Telemetry destination:** existing OTel pipeline or Sentry?
7. **Charts library:** confirm LiveChartsCore vs ScottPlot via 1-day spike in phase 0.
8. **In-scope for "Admin" parity?** What admin features actually exist today? `AdminDashboard.tsx` is small — is more coming?
9. **Branch / repo strategy:** new long-lived `feature/avalonia-desktop` branch with vertical-slice PRs into it, then a single squash to `develop`? Or PR-per-slice direct to `develop` behind a build flag?

---

## 11. Acceptance criteria (v1 GA)

- [ ] All authenticated SPA pages have Avalonia parity (Dashboard, Assets, Contacts, Settings, Admin).
- [ ] Sign-in via Entra External ID works on Windows + macOS.
- [ ] Asset CRUD round-trips MemoryPack against the live API.
- [ ] Theme toggle works and persists across launches.
- [ ] Localization scaffolding in place (en).
- [ ] Crash reporting wired and reporting > 99.5% crash-free sessions over 2 weeks of beta.
- [ ] Signed installers for `win-x64` and `osx-arm64`; auto-update verified.
- [ ] Architecture tests forbid Avalonia refs from `Client.Core`.
- [ ] Headless ViewModel tests cover core flows.

---

## Appendix A — Suggested NuGet baseline

```
Avalonia                                          11.x (latest stable)
Avalonia.Desktop
Avalonia.Themes.Fluent
Avalonia.Diagnostics                              (Debug only)
FluentAvalonia
CommunityToolkit.Mvvm                             8.x
Microsoft.Extensions.DependencyInjection
Microsoft.Extensions.Hosting
Microsoft.Extensions.Http
Microsoft.Extensions.Configuration.Json
Microsoft.Identity.Client
Microsoft.Identity.Client.Broker                  (Windows)
Microsoft.Identity.Client.Extensions.Msal
MemoryPack                                        (transitive via Shared, pin via Directory.Packages.props)
LiveChartsCore.SkiaSharpView.Avalonia
FluentValidation
Polly
Serilog + Serilog.Sinks.File + Serilog.Sinks.Console
Velopack                                          (phase 7)
```

## Appendix B — Files referenced

- Current API client: `src/Client/src/services/api-client.ts:97`
- Current MSAL config: `src/Client/src/auth/authConfig.ts`
- Current routes: `src/Client/src/App.tsx:69`
- Current asset service (mock): `src/Client/src/services/asset-service.ts`
- Shared contracts root: `src/Shared/RajFinancial.Shared.csproj`
- Plan convention example: `docs/plans/2026-03-08-entity-restructure.md`
