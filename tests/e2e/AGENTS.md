# E2E Tests Agent Instructions (BDD UI Acceptance)

> **Project:** `@rajfinancial/e2e-tests` — Cucumber.js + Playwright (TypeScript) acceptance
> tests against the deployed Static Web App + Functions host.
> The repo-wide rules at the [repo root AGENTS.md](../../AGENTS.md) and the client rules at
> [`src/Client/AGENTS.md`](../../src/Client/AGENTS.md) apply.
> **Test Layer:** E2E Acceptance BDD (root §Testing).

---

## Purpose

User-facing acceptance tests: real browser, real auth (Entra External ID via Playwright
flows or pre-acquired tokens), real network. This layer proves the **whole product** behaves
correctly — the UI, the API, the auth round-trip, and the navigation flow.

This is also the **a11y and mobile gate** (root §Accessibility Requirements). Every UI
flow that ships gets at least one `@accessibility` scenario hitting axe + keyboard nav.

---

## Required Packages (already wired in `package.json`)

The following table lists each npm package the suite uses and what it is for.

| Package | Purpose |
|---------|---------|
| `@cucumber/cucumber` | Gherkin runner |
| `@playwright/test` | Cross-browser driver (Chromium / Firefox / WebKit) |
| `ts-node` | Run TypeScript step definitions without a build step |
| `dotenv` | Load `.env` for local credentials (gitignored) |
| `imapflow` + `mailparser` | Read OTP / signup emails when scenarios need them |
| `cross-env` | Cross-platform environment variable injection |
| `@axe-core/playwright` | axe-core accessibility scans for the reusable scan step (dev-only, MPL-2.0, Node ≥ 22.12) |

For accessibility scans, use the reusable step in
[Automated accessibility scan step](#automated-accessibility-scan-step). Do **not** roll a
custom a11y harness or call axe with custom rules or options.

---

## Layout

`tests/e2e/` holds `features/` (Gherkin `.feature` files, one per top-level UI flow, e.g.
`HomePage.feature`), `step-definitions/` (TypeScript step files), `support/` (World class,
hooks, browser config and Entra auth helpers, with side-effect-free helpers such as
`accessibility-scan.ts` in `support/helpers/`), `self-tests/` (self-tests for reusable steps,
run only through their npm scripts), and the files `cucumber.js`, `tsconfig.json` and
`package.json`. The tree below shows the same layout:

```text
tests/e2e/
├── features/              # Gherkin .feature files (one per top-level UI flow)
│   ├── HomePage.feature
│   ├── Authentication.feature
│   ├── Navigation.feature
│   ├── AdminDashboard.feature
│   └── Entities.feature
├── step-definitions/      # TypeScript step files (one per feature, plus shared.steps.ts)
├── support/               # World class, hooks, browser config, Entra auth helpers
│   └── helpers/           # Side-effect-free helpers (e.g. accessibility-scan.ts)
├── self-tests/            # Self-tests for reusable steps: run only via their npm scripts, never ordinary Cucumber
├── cucumber.js            # Cucumber config (paths, tags, formatters)
├── tsconfig.json
└── package.json
```

`features/` files are top-level (not nested) because flows cross domains. Use **tags**
(below) for grouping, not folders.

---

## Conventions

1. **One feature = one user-visible flow**, not one component or one page. A scenario like
   "advisor invites a client and sees them in the dashboard" can span 4 pages — that's
   correct for E2E.

2. **Tag every scenario.** Standard tags:
   - `@{feature}` — `@authentication`, `@navigation`, `@admin-dashboard`, etc.
   - `@requires-auth` (or `@unauthenticated`) — auth state needed.
   - `@smoke` — fast critical-path subset.
   - `@mobile` — runs in a mobile viewport (Playwright device emulation).
   - `@accessibility` — marks accessibility scenarios (keyboard steps and/or the automated
     scan step). The tag runs nothing by itself.

3. **Test behavior, not markup.** Drive the page through user-visible actions
   (`getByRole`, `getByLabel`, `getByText`) — never `getByTestId` unless no semantic locator
   is available. Asserting on CSS class names or DOM structure is forbidden.

4. **Accessibility is non-negotiable** (root §Accessibility):
   - Every UI scenario family has at least one `@accessibility` companion scenario.
   - When a scenario uses the automated scan step, serious, critical or unknown-impact
     violations, untested frames and rules the scanner could not run fail it (see
     [Automated accessibility scan step](#automated-accessibility-scan-step)).
   - Keyboard-only flow (Tab / Shift-Tab / Enter / Escape) must complete the same task as
     mouse-driven flow for any interactive component shipped.
   - Color contrast is part of axe's default ruleset; do not disable it (or any default
     rule) without an Architecture Decision Record (ADR). axe has no focus-visible rule, so
     visible focus must be checked by keyboard steps or a recorded manual check (see
     [Limits to know](#limits-to-know)), not by the scan.

5. **Localization is exercised, not hardcoded.** When asserting visible text:
   - Prefer `getByRole({ name: /pattern/i })` over exact-string matches when the UI string
     may be localized.
   - For copy that the test owns, look it up via the i18n key, not a literal string. The
     i18n catalog is the contract.

6. **Auth state is not shared across scenarios** unless explicitly tagged. Use Playwright's
   storage state per `@requires-auth` flow, reset between scenarios.

7. **No production-data writes in deployed runs.** Scenarios that mutate state must scope to
   a per-test seeded user/entity created via API at the top of the scenario and torn down at
   the end. The dev environment is shared; tests do not own the database.

8. **Timeouts are explicit.** Do not rely on Cucumber's default — set per-step timeouts in
   `support/hooks.ts`. A flaky scenario gets fixed (locator, wait condition), not retried.

9. **Mobile flows are real**, not just narrow viewports. `@mobile` scenarios use Playwright's
   `devices['iPhone 13']`-style emulation so touch events, viewport, and user agent all
   match.

---

## Running

```bash
# Install Playwright browsers once
cd tests/e2e
npm install
npm run playwright:install

# All scenarios (default browser)
npm test

# One browser
npm run test:chromium
npm run test:firefox
npm run test:webkit

# Headed (see the browser)
npm run test:headed

# By tag
npx cucumber-js --tags "@smoke"
npx cucumber-js --tags "@accessibility"
npx cucumber-js --tags "@mobile and not @flaky"
```

Local runs need the dev SWA + Functions host reachable; remote runs need the deployed dev
environment URL exported via `BASE_URL`.

---

## Automated accessibility scan step

Opt-in, reusable step (`step-definitions/accessibility-scan.steps.ts`, helper
`support/helpers/accessibility-scan.ts`):

```gherkin
Then the automated accessibility scan should report no serious or critical violations
```

It scans the **current page as it is** with axe-core's **default rules** and attaches a
plain-text report to the scenario. The step takes no options: it cannot exempt, disable or
add rules. Changing that needs an ADR and a change to the shared helper, never a
per-scenario workaround.

No scenario uses the step yet, and the `@accessibility` tag runs nothing by itself. Existing
`@accessibility` scenarios adopt the step in their own work items.

### How to use it

- Place it **after a step that asserts the page is ready** (e.g. a heading or the loaded
  data is visible, with the styles it depends on applied). The step does not navigate or
  wait for network idle; it only waits for frames to finish parsing their documents, for
  finite animations and for style sheets that are still loading (see
  [Limits to know](#limits-to-know)). It fails if the
  page navigates while it runs, whether to another document (e.g. a sign-in redirect) or
  within the same document (e.g. a client-side route redirect or history update), and if a
  frame in the page navigates or is added or removed, so assert the final page first. A
  change already reported before the scan starts stops the step without scanning the other
  page state.
- Each UI flow needs at least one `@accessibility` scenario that checks **both** keyboard
  behaviour and the scan (see [Purpose](#purpose) above). In it, put the keyboard steps **before**
  the scan and make the scan the last step: Cucumber skips the remaining steps after a
  failure, so a scan failure (e.g. a known contrast issue) would otherwise hide keyboard
  regressions. Scan-only scenarios for other states are additional coverage, not a
  replacement.
- The step scans only the state the page is in. Scan each state that matters (open dialogs,
  validation errors, dark theme, mobile viewport, reduced motion) in its own scenario.

For example, the existing scenario in `features/HomePage.feature` (tagged `@homepage`, whose
Background already runs `Given I am on the home page`) would add the scan as its last step
when its own work item adopts it:

```gherkin
@accessibility
Scenario: Home page meets accessibility standards
  Then the page should have proper heading hierarchy
  And all buttons should have accessible labels
  And all images should have alt text
  And focus indicators should be visible when tabbing
  And the automated accessibility scan should report no serious or critical violations
```

The example keeps that scenario's existing name, but even with the scan it does not show
that the page meets accessibility standards. Its keyboard step, `focus indicators should be
visible when tabbing`, presses Tab twice and checks only that the element then focused has
an outline or shadow. The keyboard step passes for any of the following, so it does not
prove a visible focus indicator (see **Focus is not checked by the scan** under
[Limits to know](#limits-to-know)):

- an outline or shadow of any colour, even a transparent or thin one;
- an outline or shadow that the element also has when it is not focused.

Because it looks for the text `0px` in the outline, it also mistakes widths such as `10px`
and `20px` for no outline. It does not check focus order, focus traps or that a control
works from the keyboard. The adopting work item should add a keyboard action with an
asserted outcome (for example, activating a link with Enter and checking where it leads)
before the scan.

### What it fails, reports and never claims

The following table lists each result the scan can produce and whether the step fails or
passes.

| Result | Outcome |
|--------|---------|
| `serious`, `critical` or unknown-impact violations | **Fail** (best-practice rules included) |
| A frame the scanner could not test (`frame-tested`, e.g. a sandboxed frame, or one too slow to accept the scanner script) | **Fail** (coverage gap, not a pass) |
| A rule that errored inside axe-core | **Fail**, listed under "Rules the scanner could not run" (coverage gap, never a review item) |
| Scanner error, closed page, page that could not be checked for running animations or loading style sheets (including settle checks that have not replied 12 s after the first started, e.g. in a frame that blocks scripts); a page or frame that could not be checked again once the scan returned (the step's round trip to the page and its frames after the scan failed, and no change had been reported when it failed; e.g. its renderer crashed); results missing a result group, the checked nodes or at least one check result on each of them, listing a rule twice in one group, missing from every group a rule the installed axe-core runs by default, listing as inapplicable a rule with checked nodes or one that also applied, reported by a different axe-core version than the installed one, or in which none of the rules the installed axe-core runs by default applied to the page, even if other rules did | **Fail** with a fixed message |
| The page closes; the page or a frame in it navigates (to another document, or to another route, history entry or fragment in the same document); or a frame is added or removed, between the start of the frame wait and the end of the scan | **Fail** with a fixed message (the results could describe another page state; a navigation to another document reported only after the scanner failed shows as a scanner error, and one reported only after the step's round trip to the page and its frames after the scan failed shows as a page or frame that could not be checked again) |
| A frame that has not received its first document when the scan ends (e.g. a slow embed, or a `loading="lazy"` frame still far from the viewport), that does not finish parsing its document within 10 s, or that shows Chromium's own error page instead of its document (e.g. a blocked or unreachable embed; Chromium only, see **Engines**) | **Fail** with a fixed message (axe would only have scanned its placeholder, part of its document or the error page) |
| Any frame in the page when the step runs on Firefox or WebKit (see **Engines**) | **Fail** with a fixed message (the step can confirm that each frame loaded its document only on Chromium) |
| A document shown through an `<object>` or `<embed>` element, or through an `iframe` inside a closed shadow root (see **Frames** and **Closed shadow roots**) | **Fail** with a fixed message (axe-core scans only the `iframe` and `frame` documents it can reach, and would skip it without reporting it as untested). A PDF or other plugin content shown through `<object>` or `<embed>` is not detected in default headless runs (see **Frames**) |
| Finite animations still running or paused, or style sheets still loading (whatever their media), after 10 s in the page, in an open shadow root or in any frame with a document, or that finished only by the time a check resumed with its time used up (see **Repeated checks** under **Waits**) | **Fail** ("did not settle"; if the page or a frame also changed during that wait, e.g. a client-side route change, the step fails with the "navigated ... or a frame was added or removed" message of the page-closes row above instead) |
| Frame wait, settle wait and scan together not finished within 45 s (step timeout 60 s) | **Fail** (reported instead of any other failure handled once the limit is reached; see **45 s limit** under **Waits**) |
| `moderate` / `minor` violations | The step **passes**. Listed under "Non-blocking violations" and printed with a notice on stderr. They may still be WCAG A/AA failures (see below): fix them or track them in a work item. |
| Incomplete results | The step **passes**. Listed under "Needs manual review" and printed with a notice on stderr. They are unverified, **never counted as passed**, and need a manual check recorded in the adopting work item or PR (rule ID and outcome only, no page content). |

**An axe-core impact is not a WCAG level.** In axe-core 4.14.1, for example, `meta-viewport`
(1.4.4, AA), `form-field-multiple-labels` and `html-xml-lang-mismatch` (level A) are
moderate, and `aria-deprecated-role` and `server-side-image-map` (level A) are minor, so this
step does not fail them.

**Some rules never report violations.** `bypass`, `duplicate-id-aria`,
`frame-title-unique`, `aria-braille-equivalent` and `no-autoplay-audio` always list a
failing element under "Needs manual review" (axe-core's `reviewOnFail`), whatever their
impact (`duplicate-id-aria` is critical; `bypass`, `frame-title-unique` and
`aria-braille-equivalent` are serious), so this step never fails for them. Review those
entries as possible failures.

The report lists only rule IDs, impacts and node counts, plus the installed axe-core version.
axe-core runs inside the page, so its results are untrusted: a rule ID that is not in the
installed axe-core rule catalog is reported as `unrecognized-rule`. The report never
includes page HTML, text, selectors, URLs or raw scanner errors. A failure of the step is
recorded as its fixed message alone, without stack frames, so Cucumber's output and reports
do not show the checkout's absolute path for it. Other steps and hooks keep their frames,
and so does Cucumber's own 60 s step timeout, which the scan's 45 s limit is meant to
pre-empt. When the step passes with findings, it prints a fixed notice and the same report
to stderr so they are not hidden in a green run. The suite's existing failure screenshot is
separate (see **Failure screenshots** below). A clean scan does **not** establish WCAG
conformance, and every report ends by saying so and by naming what the scan skips (frames
hidden from assistive technology, content inside closed shadow roots and plugin content such
as PDFs; see [Limits to know](#limits-to-know)).

### Triaging a finding

- Look up the rule ID in the axe-core rule documentation for the version in the report
  header.
- `unrecognized-rule` means the results named a rule that is not in the installed axe-core.
  Reproduce on a local build with synthetic data (see below) and check whether a page or
  third-party script defines or reconfigures `axe`.
- Reproduce it on a local build with synthetic data (e.g. with a browser axe extension,
  without signing in to, saving to or sharing through any vendor service) to find the
  affected elements. Never paste HTML, selectors, URLs (including frame URLs) or screenshots
  into work items, PRs or chat.
- **Recording a manual check** (incomplete results, focus, hidden frames, closed shadow
  roots): record only which check was done (rule ID or WCAG criterion) and its outcome
  (pass or fail). Never record page or frame URLs, page content, selectors, screenshots or
  account details.
- A "navigated" or "frame had not loaded" failure that happens only sometimes usually means
  the page was still changing (e.g. a background frame for silent token renewal, or a
  late client-side redirect). An occasional "scanner error" can mean the same: a navigation
  to another document removes axe from the page, and if the browser reports it only after
  axe's error, the step reports a scanner error instead. Make the scenario wait for the
  state it means to check before the scan step; never retry the step, catch its failure or
  remove it.
- A "frame had not loaded" failure on every run usually means a `loading="lazy"` frame far
  from the viewport. Scroll it into view and assert its content (e.g. through
  `frameLocator`) before the scan step, or scan that state in its own scenario. Never remove
  `loading="lazy"` just for the test. If instead a frame's document never finishes parsing
  (e.g. a streamed document, or a parser-blocking script from an unreachable host), or the
  frame shows Chromium's error page (its request was blocked or failed, e.g. by the
  embedding policy or a service missing from the test environment), fix the frame or the
  test environment; never raise timeouts, retry, or remove the frame just for the test.
- "Could not be checked for running animations or loading style sheets": a settle check
  failed, or did not reply in time, and no frame change was reported. For example, the page
  or a frame closed or navigated before the browser reported it (see the "navigated" bullet
  above). In another example, a frame that blocks scripts (e.g. a sandboxed frame without
  `allow-scripts`) still had an animation running (see **Settle check replies** under
  **Waits**). axe cannot scan a frame that blocks scripts either (see **Frames**). Scan a
  state without that frame, track the frame in a work item and record a manual check of its
  content (see **Recording a manual check**). Never raise timeouts, retry, or remove the
  frame or the step just for the test.
- "Could not be checked again after the scan": once axe returned, the step's round trip to
  the page and its frames failed, and no frame change or close had been reported when it
  failed. (Once the 45 s limit is reached, the step reports that limit instead.) For
  example, the page's or a frame's renderer crashed, or a navigation was reported only
  after the round trip failed (see the "navigated" bullet above). Find out why the round
  trip could not complete, on a local build with synthetic data. Keep any crash dump or
  browser log local and delete it when done, as with Playwright's debugging output (see
  **Playwright debugging output** below). Never retry the step, catch its failure or
  remove it.
- "Did not settle": the message counts finite animations and style sheets still loading,
  in the page, its open shadow roots and every frame with a document. A check that resumes
  from its wait only once its time is used up (for example in a busy browser) fails too,
  even if everything has finished meanwhile. Both counts are then 0.
  - If both counts are 0, the failure usually means the page's animations or style sheets
    finished close to the 10 s limit, or the browser was busy. Removing a style sheet link
    while it loads, within about 250 ms of that limit (the interval at which the check looks
    again), has the same effect. Make the scenario wait for the page's end state before the
    scan step; never raise timeouts or retry.
  - If a count is above 0 only sometimes, the failure usually means an animation or style
    sheet sometimes finishes after the 10 s limit, or a style sheet's request sometimes
    stays open. Handle it like any other count above 0, as the next bullets describe; never
    raise timeouts or retry.
  - If the app's own markup has none, check its frames (e.g. an embedded widget) and web
    components.
  - For content you own, bring it to its end state before the scan step or fix the page
    (see **Waits** below).
  - A style sheet that never finishes loading, whatever its media (e.g. a print style
    sheet), usually means a request that stays open (e.g. a slow or held response); fix the
    page or the environment.
  - If no request is open, look for any of these:
    - a path-relative style sheet address after a client-side route change (see
      **Relative style sheet addresses** under **Waits**);
    - a circular `@import` the step cannot recognise (see **Circular imports that do hold
      the wait** under **Waits**);
    - a style sheet link whose load event never reaches the check, because a page script
      stops that event or adds an `@import` to the link's style sheet after the link has
      loaded (see **Media** under **Waits**);
    - a style sheet link that the browser left without a style sheet because its
      `integrity` attribute (a Subresource Integrity hash) does not match the style sheet,
      or because the page's Content Security Policy (CSP) blocks it (see **Failed style
      sheets** under **Waits**).
  - For a third-party frame, scan the state with the embed in its end state, or track it in
    a work item.
  - Never raise timeouts, retry, or remove the embed or the step just for the test.
- "Only on Chromium can the step tell whether each frame loaded": the page has a frame and
  the scenario ran on Firefox or WebKit. Run the scenario on Chromium (the suite's
  default); never remove the frame or the step just for the test.
- "Shows a document through an element the scanner skips": the step fails when the page
  shows a document through `<object>` or `<embed>`, or through an `iframe` inside a closed
  shadow root. Examples are an SVG through `<object>` and a PDF in full Chromium (see
  **Frames** and **Closed shadow roots**). The step fails for every page state that shows
  that document, whatever else you check.
  - If you own the page and the content is HTML, show it in an `iframe` whose enclosing
    shadow roots, if any, are all open.
  - Otherwise, scan the page in a state without that document (if it has one), and scan
    the embedded HTML document in a scenario of its own (with synthetic data only, never a
    real account document). In that case, also record a manual check of content axe cannot
    check (PDF, SVG, plugins; see **Recording a manual check**), and track the unscanned
    page state in a work item.
  - Never remove that document or the step just for the test; any change to this gate
    needs an ADR.

### Limits to know

- **Waits:** before scanning, the step waits in two phases, and both count towards the
  scan's 45 s limit.
  - **Frame documents:** it waits up to 10 s for every frame that has a document to finish
    parsing it (`DOMContentLoaded`). It does not wait for images, network idle or frames
    without a document.
  - **Finite animations:** it then waits up to 10 s for finite animations to finish, in the
    page, in its open shadow roots and in every frame that has a document. That covers CSS
    animations, CSS transitions and Web Animations, including paused ones. Animations in
    closed shadow roots are not waited for; axe does not scan those either (see **Closed
    shadow roots**).
  - **Paused animations:** a paused finite animation counts as unfinished. It usually holds
    content at an intermediate keyframe until a script resumes it (e.g. a reveal-on-scroll
    fade paused at opacity 0). axe does not check content at opacity 0 for colour contrast,
    and checks partly faded
    content only in that intermediate state. A "did not settle" failure is therefore safer
    than a clean result for content users will see differently. Bring the page to its end
    state before the scan (e.g. scroll the element into view); never remove the animation
    just for the test.
  - **Animations paused by design:** if the page pauses a finite animation on purpose (e.g.
    `animation-play-state: paused` under `prefers-reduced-motion`), the failure is usually a
    real defect: content held at its starting keyframe (often opacity 0) is hidden from
    those users. Fix the page (e.g. `animation: none`), not the test. If the paused state is
    intentionally visible, track it in a work item (any change to this gate needs an ADR).
  - **Style sheets:** the same wait covers style sheets the page has started loading, in the
    page, its open shadow roots and every frame that has a document. It covers
    `<link rel="stylesheet">` elements (not disabled, with a loadable type and an address),
    including every `@import` in a linked style sheet. Chromium adds a linked style sheet to
    its document's or shadow root's list of style sheets (`styleSheets`) only once all its
    imports have loaded. Other `@import`s (e.g. in a `<style>` element) are covered only in
    style sheets whose rules the page can read. For example, the page cannot read the rules
    of a cross-origin style sheet served without cross-origin resource sharing (CORS). A
    page can look ready before its style sheets apply (e.g. a single-page app adds a route's
    style sheet on navigation, and neither `DOMContentLoaded` nor a visible heading waits
    for it). axe would then check colours that users never see.
  - **Replaced style sheets:** when a script points a link at another style sheet (e.g. a
    theme switch), Chromium and WebKit keep the previous style sheet on the link until the
    new one loads. Chromium may already have stopped applying it. The wait therefore also
    covers a link whose address, ignoring any fragment, differs from its style sheet's. A
    difference only in the fragment is not waited for.
  - **Relative style sheet addresses:** a path-relative address (e.g. `href="theme.css"`)
    resolves against the page's current address. After a client-side route change to
    another directory, it names another file, although nothing loads and the old style
    sheet still applies. The page offers no way to tell that from a replacement still
    loading, so the wait holds and the step fails as "did not settle". Use root-relative or
    absolute style sheet addresses (Vite's default base `/` produces root-relative ones),
    or scan before such a route change.
  - **Media:** a style sheet is waited for whatever its media. Async-CSS loaders start a
    style sheet as print and switch it to all media once it has loaded (e.g.
    `<link rel="stylesheet" media="print" onload="this.media='all'">`), so a style sheet for
    media the page does not match yet can still change what axe checks. A style sheet that
    never finishes loading therefore fails the step as "did not settle", even a print-only
    one: serve it in the test environment, or stub it with a local synthetic response (e.g.
    through Playwright routing), never from a production host.
    - The browser gives a link its style sheet before the link's load event fires. These
      async-CSS loaders switch the media only in that event's handler, so for a moment the
      style sheet has arrived but still applies only to print. A link the check saw loading
      (its own style sheet or an `@import` in it) therefore counts as loading until its load
      or error event has run. A page's own script can stop that load event before the
      check's listener on the link receives it (for example with
      `stopImmediatePropagation()` in a capturing listener). The link then never stops
      counting as loading, and the step fails as "did not settle". The step also fails
      that way when a script adds an `@import` to the link's style sheet after the link has
      loaded and that style sheet already has rules. Chromium then stops applying the whole
      style sheet, even once the import has loaded. It drops the style sheet from the
      page's list of style sheets and fires no further load event (verified by the
      self-test). If the style sheet is empty, Chromium instead fires another load event
      and applies the import (seen in a one-off manual check on Chromium; the self-test
      does not cover it).
  - **What does not hold the wait:**
    - a link whose address is empty or ASCII whitespace alone (spaces, tabs, line feeds,
      form feeds or carriage returns), for which Chromium loads nothing. Other whitespace,
      such as a no-break space, makes a real address that Chromium loads, so that link
      does hold the wait (both verified on Chromium only);
    - an `@import` the browser never loads: its `supports()` condition does not hold, its
      address does not parse, or it is circular with an absolute address. Chromium never
      loads an `@import` whose absolute address (ignoring any fragment) is the address first
      requested for the style sheet that contains it, or for any style sheet that imports
      that one, directly or through other imports;
    - a linked or `@import`ed style sheet whose request fails (for example a host the test
      environment does not serve, or an error status such as 404). Chromium gives the link
      or `@import` an empty style sheet (verified by the self-test; Firefox and WebKit do
      the same for a link, in a one-off manual check), so the failed style sheet does not
      hold the wait. A failed link does not hold it even if its request fails while the
      step is already waiting for it (verified on Chromium; not checked for `@import`). The
      scan then checks the page without that style sheet's rules, so its contrast results
      describe colours users never see, and the step cannot tell that the style sheet
      failed. For style sheets that the browser rejects after a failed integrity check or a
      CSP block, see **Failed style sheets** below. What to do:
      - In the test environment, serve every style sheet the page uses with its real
        content (for example the CSS from a local build of the app), either from the test
        server or through Playwright routing. Never load a style sheet from a production or
        third-party host.
      - Treat a contrast result from a page with a failed, empty or stand-in style sheet as
        saying nothing about the real page, whether it passes or fails: only the real styles
        make it meaningful.
  - **Failed style sheets:** a style sheet that the browser rejects after a failed integrity
    check or a CSP block leaves its link with no style sheet or an empty one, depending on
    the engine. In every case, fix the link's `integrity` attribute or the policy; never
    remove the step just for the test:
    - No style sheet: Chromium (verified by the self-test) and WebKit (a one-off manual
      check) after a failed integrity check, and Firefox and WebKit when a CSP blocks the
      style sheet (a one-off manual check). The step cannot tell such a link from one still
      loading, so the link holds the wait and the step fails as "did not settle".
    - An empty style sheet: Firefox after a failed integrity check, and Chromium when a CSP
      blocks the style sheet (both one-off manual checks). As for a failed request, the step
      does not fail, and the scan checks the page without those styles, so its contrast
      results describe colours users never see.
  - **Circular imports that do hold the wait:** the browser never applies these, but the
    step cannot tell that they are circular, so it fails as "did not settle". Remove them;
    never remove the step just for the test:
    - a circular `@import` with a relative or root-relative address (for example
      `@import "theme.css";` inside `theme.css`): the browser resolves it against its style
      sheet's address after any redirect, which the page cannot see;
    - an `@import` of the address a style sheet was redirected to, inside that style sheet
      or a style sheet it imports;
    - an `@import` of the page's own address in a `<style>` element, or in a style sheet
      that such an element imports: that address can change after the import starts.
  - **Not waited for:** style sheets a script has not added yet, fonts, and a
    `<link rel="preload" as="style">` that a script turns into a style sheet once it has
    loaded (e.g. `onload="this.rel='stylesheet'"`): until then it is not a style sheet.
    A settle check also does not wait for the load event of a `<style>` element. Nor does
    it wait for the load event of a link whose style sheet, imports included, had already
    arrived when the check first saw the link, since the check cannot tell whether that
    event has run. The scan can then run before those load-event handlers do, for example
    before an async-CSS loader switches a style sheet to all media. Assert before the scan
    step that the styles the page depends on are applied (for an async-CSS link, that its
    media is `all`).
  - **Repeated checks:** while one document is waited for, another that had settled can
    start an animation or load a style sheet. The checks therefore repeat in every document
    until one round finds nothing to wait for. Together they get 10 s to wait for
    rendering, measured on the step's monotonic clock (setting the system clock does not
    change it) when each check is sent. Each document times its share from when it runs
    the check, so a slow browser can stretch the wait, but not past the reply limit below.
    A check that resumes from its wait only once its share is used up (for example in a
    busy browser) fails the step as "did not settle", even if what it waited for has
    finished meanwhile. A check sent once those 10 s are used up does not wait: it settles
    only if nothing is pending. A frame added, removed or navigated during the settle wait
    fails the step.
    - Each check also sets a timer to look again on its own after at most 250 ms, or sooner
      when its share runs out. It sets the timer again each time it still has something to
      wait for, and a busy browser may run the timer late. A style sheet link removed while
      it loads fires no event, so the timer lets the check stop waiting for that style sheet
      with time left.
  - **Settle check replies:** each check ends its own wait in time, using the document's
    timers. A document whose timers never run (e.g. a frame that blocks scripts) cannot end
    it. The step therefore waits for replies until 12 s after the first check started: the
    10 s for rendering, plus 2 s shared by every reply and by any check started after the
    10 s. Past that limit, the step sends no further check and fails as a page that could
    not be checked, or as a page change if one was reported.
  - **45 s limit:** once that limit is reached, the step fails and no later phase starts. Any
    failure handled from then on (e.g. after Node stalled) reports the 45 s limit too, even a
    page change or an element axe skips. A scan already running inside
    `@axe-core/playwright` cannot be cancelled: it can keep making browser calls, including
    on its temporary page (see **Temporary page**), until it finishes or the browser context
    closes.
  - **Infinite and script-driven animations:** the settle wait ignores infinite animations
    (spinners), including paused ones, and script-driven (JS timer) animations. It never
    finishes, cancels or restyles them. An infinite animation that changes opacity or colour
    can make contrast results vary between runs. Content an infinite animation holds at
    opacity 0 is not checked for colour contrast and needs a manual check (see **Recording
    a manual check**).
  - **Scroll-driven animations:** the settle wait also ignores scroll-driven animations
    (`animation-timeline: scroll()` or `view()`, or a script's `ScrollTimeline` or
    `ViewTimeline`). They follow the scroll position, not the clock, so waiting cannot
    change them. axe checks their content as the current scroll position leaves it (e.g. a
    reveal below the fold held at opacity 0 is not checked for colour contrast). Scroll such
    content to the state you mean to check and assert it before the scan step, or scan each
    state in a scenario of its own. Content you do not scroll into view before a scan needs
    a manual check (see **Recording a manual check**).
- **WCAG 2.2:** `target-size` is the only WCAG 2.2 rule in axe-core 4.14.1 and it is disabled
  by default. It would check 2.5.8 (24×24 CSS px), not this project's 44×44 px touch-target
  rule. No other criterion new in WCAG 2.2 is checked.
- **Contrast:** `color-contrast` checks text contrast (1.4.3) only, not non-text contrast
  (1.4.11).
- **Focus is not checked by the scan.** The existing keyboard step only checks that the
  focused element has an outline or box-shadow. Focus indicator contrast (1.4.11), focus not
  obscured (2.4.11), focus order (2.4.3) and keyboard traps (2.1.2) need dedicated keyboard
  steps or a recorded manual check (see **Recording a manual check** above).
- **Frames:** `@axe-core/playwright` allows about 1 s to inject axe-core into each frame. A
  frame it cannot inject into (e.g. a sandboxed frame, or one too slow to accept the script)
  is reported as untested and fails the step. A frame that blocks scripts and still has an
  animation running can fail earlier, as a page that could not be checked (verified with
  one that outlasts the reply limit; see **Settle check replies** under **Waits**). A frame
  left on Chromium's own error page (e.g. a blocked or unreachable embed) fails the step
  too. An error or fallback page that a server sends instead of the intended embed is a
  document like any other: it is scanned as it is and can pass. A frame that accepts the
  script but then stalls holds up the whole scan until the 45 s limit, which also fails it.
  axe scans each frame before merging the results, so a frame that navigates, appears or
  disappears during the scan fails the step, including hidden frames that load in the
  background (e.g. silent token renewal). So does a frame that has not received its first
  document by the end of the scan, or that has not finished parsing it within 10 s. Only
  those cases are detected: a frame that shows a blank or earlier document while it loads
  another (e.g. one created empty and then given a `src`) is scanned as it is. The scan
  cannot tell whether a frame shows the document you meant to check, so assert each frame's
  intended content (e.g. through `frameLocator`) before the scan step. axe-core scans only
  documents shown by `iframe` and `frame` elements and skips one shown by `<object>` or
  `<embed>` without reporting it, so on Chromium the step fails any page that shows a
  document that way (verified for HTML and SVG). A PDF or other plugin content shown
  through `<object>` or `<embed>` is a document only where Chromium has a viewer for it.
  Playwright's default headless Chromium (its headless shell) has no PDF viewer: the embed
  shows no document there and the step cannot detect it. Full Chromium, which headed runs
  use, shows a PDF through its viewer, and the step fails as above (verified with
  Playwright's `chromium` channel). Record a manual check of such content (see
  **Recording a manual check**; with synthetic data only, never a real account document)
  whichever way the step ran. An `iframe` inside a closed shadow root fails the step too
  (see **Closed shadow roots**).
- **Closed shadow roots:** axe-core cannot see inside a closed shadow root (one created with
  `attachShadow({ mode: "closed" })` or `shadowrootmode="closed"`). It skips everything there
  without reporting it as untested. Use open shadow roots in components you own; otherwise
  record a manual check of that content (with synthetic data only; see **Recording a manual
  check**) and track it in a work item. The step detects closed shadow roots only for an
  `iframe`:
  - an `iframe` fails the step when any of its enclosing shadow roots is closed (directly
    inside a closed root, or inside an open root within a closed one); one whose enclosing
    shadow roots are all open is scanned;
  - any other content there (for example buttons, form fields, images or text) is neither
    scanned nor reported, so a page can pass with it unchecked.
- **Frames hidden from assistive technology:** axe-core does not scan a frame that is hidden
  from assistive technology and does not report it as untested: e.g. `aria-hidden="true"` or
  `inert` on it or an ancestor, `display: none`, `visibility: hidden`, or inside a closed
  `<details>`. If such a frame is visible on screen, check it manually (see **Recording a
  manual check** above); visible content hidden from assistive technology is often a defect
  in itself.
- **Preloaded assets:** before running the rules that need them, axe-core reads the page's
  style sheets, fetching again every `@import`ed sheet and any sheet whose rules the page
  cannot read (e.g. cross-origin without CORS), and waits up to 10 s for autoplay media
  metadata. If that fails (e.g. an unreachable host, or a fetch the browser
  blocks), it logs a warning and runs those rules without the data, and the step does not
  fail for it. Of the default rules only `no-autoplay-audio` uses these assets, and it judges
  each element itself: autoplay media whose metadata it could not read is listed under
  "Needs manual review", never as passed, except looping media (judged on its controls) and
  media with a `muted` or `paused` attribute or no current source (not applicable). All other results are
  reported as usual. A preload that does not finish (media that never loads, or a style
  sheet host that never responds) adds up to 10 s to the scan.
- **Changes without navigation:** the scan checks the page as axe finds it while it runs.
  Content added, changed or revealed during or after the scan without a navigation (e.g. a
  late render, or a hidden frame shown) may not be checked, and a page that keeps changing
  can give different results between runs. Assert the final state before the scan step.
- **Engines:** verified on Chromium only; run adopting scenarios on Chromium (the suite's
  default). The step recognises only Chromium's error page: on WebKit a frame blocked by
  `X-Frame-Options` keeps its URL and could be scanned as an empty document and pass, and
  Firefox is not verified. On engines other than Chromium (or one Playwright does not
  report), the step therefore fails any page that has a frame. Pages without frames are
  scanned on every engine, but other engines can still treat content differently. For
  example, in a one-off manual check, WebKit and Firefox did not let the step wait for an
  `@import` in a `<style>` element.
- **Temporary page:** while merging results, `@axe-core/playwright` opens a blank page in the
  same browser context and closes it once the merge completes. If the scan fails before
  then, that page can stay open until the context closes. Do not count `context.pages()` or
  wait for `page` events around the scan.
- **Failure screenshots:** under the default profile, the existing `After` hook in
  `support/hooks.ts` still tries to save a full-page PNG to `tests/e2e/reports/screenshots/`
  whenever a scenario fails, including a failing scan, and prints its path (if the page has
  already closed, it prints a warning instead). The picture shows whatever
  the page renders (for signed-in flows, the test user's pages). `reports/` is gitignored, but
  the files persist until you delete them. Run adopting scenarios only with synthetic accounts
  and synthetic data in non-production environments, and delete the screenshots when done.
- **Playwright debugging output:** the report holds only rule IDs, impacts and counts, but
  Playwright's own debugging tools record raw page data, including the full axe results
  (HTML, selectors, text, URLs) before the step reduces them: the protocol log
  (`DEBUG=pw:protocol` or `DEBUG=pw:*`), traces, HAR (HTTP Archive) files, videos and the
  Inspector (`PWDEBUG`). The suite turns none of them on. Keep them off for runs whose
  output is kept or shared; if you need one to investigate, use synthetic data only, never
  attach its output to work items, PRs or chat, and delete it when done.

### Self-test

```bash
cd tests/e2e
npm run test:accessibility-scan-selftest
```

Run it **only** through this npm script. Never pass `self-tests/accessibility-scan/`, its
`.feature` file or its `@accessibility-scan-selftest` tag to ordinary Cucumber (`npm test`,
`npx cucumber-js`), not even with `--dry-run`: the default profile then loads the suite's
support code, which reads `.env` and registers the global hooks (Entra pre-authentication,
failure screenshots). Neither the tag nor the path makes a run safe; only the verifier's own
config does.

The script preloads `self-tests/accessibility-scan/bootstrap.js` and then runs
`self-tests/accessibility-scan/verify.ts` (Node test runner, about four minutes).

The bootstrap first installs the load guard, which stops the suite's support code and dotenv
from loading (see "checks the self-test's load guard" below). It refuses to run if a module
preloaded with `--require` in `NODE_OPTIONS` already loaded either of them. It also refuses
to run when a `SELENIUM_REMOTE_*` variable or one of Playwright's debugging settings
(`DEBUG`, `DEBUG_FILE`, `PWDEBUG` or npm's `pwdebug` config) is set, because the verifier
launches browsers and scans pages in its own process.

Any `TS_NODE_*` setting except `TS_NODE_PROJECT`, in any letter case, also stops the
bootstrap, because ts-node would apply that setting to the verifier (for example,
`TS_NODE_DEBUG` prints local module paths). Each refusal prints only a fixed message, with
no stack trace or local path. The bootstrap then registers TypeScript support with the
self-test's own `tsconfig.json`, so `TS_NODE_PROJECT` cannot select another one. The
verifier refuses to run without the bootstrap.

The guard covers only modules loaded through Node's CommonJS loader. Other `--require`
preloads in `NODE_OPTIONS` (for example `dotenv/config`, which reads `.env`) run before the
bootstrap, and `--import` preloads run after it; neither is under its control. Node's own
debugging output (`NODE_DEBUG`, which can print local module paths) also starts before the
bootstrap. Unset `NODE_OPTIONS` and `NODE_DEBUG` before running the verifier.

If Chromium cannot be launched, the verifier shows only a fixed message with an install
hint (`npx playwright install chromium`), because Playwright's own launch error names local
paths (for example, the expected browser executable). If installing Chromium does not help,
reproduce the launch outside the verifier and keep that output local. The verifier:

- unit-tests the helper's classification, sanitizing and fail-closed paths. These are
  specific shape checks, not proof that a result is complete. They cover:
  - scanner results that fail its shape checks. For example:
    - results without the nodes axe always reports, or without a check result on each of
      them;
    - results without a rule a default scan runs;
    - results in which none of the rules a default scan runs applied to the page, even if
      other rules did;
    - a rule listed twice in one group (axe lists a rule at most once in each group, and
      may list it in several groups);
    - a rule listed as inapplicable that has nodes or also applied;
    - a genuine scan result with one rule removed, moved to inapplicable, also listed as
      inapplicable, or repeated in its own group, or with a node's checks removed;
  - results from another axe-core version, and rule IDs outside the installed catalog. Rule
    IDs are compared as listed, so two different unrecognized rules, one applied and one
    inapplicable, are accepted, and neither ID is shown;
  - settle check results other than an explicit "settled" with both counts exactly 0: they
    fail before axe starts, and the failure message shows only counts that are
    non-negative whole numbers;
  - settle checks repeating until none reports a wait, and one that still claims a wait
    with no time left failing, with the 10 s measured on a monotonic clock that a system
    clock change does not affect;
  - settle checks that have not replied 12 s after the first started failing as a page
    that could not be checked (or as the change, if one was reported meanwhile). One limit
    covers every round, and a reply handled at or after it, before its timer has run, fails
    too. A late reply or failure starts nothing and raises no unhandled rejection. No
    further check is sent once either limit has passed after a reply, including when the
    clock passes it just before the next checks are sent;
  - a frame change or a close already reported stopping the next phase: no scan after the
    settle check, no final round trip after the scan, and no read of the element that
    shows a frame after its lookup. Playwright reports a closed page without a frame event,
    so the step also asks the page. A change reported while an `<object>` element is read
    or released is reported as the change, not as an element axe skips;
  - a frame whose own round trip after the scan fails: the step fails as a page or frame
    that could not be checked again, or as the change if one was reported when it failed,
    and never shows the frame's error;
  - the frame wait's settings and share of the 45 s limit;
  - a settle check or frame wait that fails once the 45 s limit is reached, before its
    timer has run (e.g. after Node stalled), reporting that limit, even after a frame change;
  - a scan that returns once the 45 s limit has already failed the step, with nothing more
    started on the page;
  - a phase, or the helper's check of the scan's results, that ends at or after that limit
    but before its timer has fired: the step fails all the same and accepts no result. No
    later phase starts, not even the two checks that make no browser call: the check that
    every frame has a document and the check of the results. An axe run or final round
    trip that fails or reports a change at that limit reports the limit. So do results
    that fail their checks then, a check that finds a frame without a document then,
    and a read of a frame's element that finds an `<object>` then. Just before the limit,
    each reports its own failure;
- shows, against a test-owned loopback server only, that the isolated browser refuses
  `127.0.0.1` and `localhost` navigations that routing demonstrably continued (the host
  resolver refuses them), while the same launch with only 127.0.0.1 exempted from the
  host-resolver rule does reach the server (two denials and a control, not a general network
  guarantee);
- shows, on synthetic in-memory pages:
  - **changes during the scan:** axe never starts once one of these changes was reported
    during the frame wait or the settle check (reported as the change even when that check
    also timed out), and the scan fails if one happens while it runs:
    - the page navigates to another document (reported as a navigation, not as a scanner
      error, even while axe runs);
    - the page makes a same-document route change, even one back to the same URL or one
      reported only with the reply to the helper's round trip after the scan;
    - a frame navigates, or a frame is added or removed, including after axe collected the
      frames' results: for example, a frame replaced by a failing document, a frame added
      that never loads, or a frame removed. This includes a cross-site frame in its own
      process that changes its address. Chromium reports that change through the frame's
      own debugging connection, so it can arrive after the main document's reply; the
      helper's round trip after the scan therefore waits for the frame's own reply too;
    - the page closes, including a close reported only with the reply to the helper's
      round trip after the scan;
  - **renderer crash:** the page's renderer crashes once axe has returned. Playwright
    reports no frame change or close for a crash, so the scan fails as a page that could
    not be checked again, not as a change;
  - **frames not loaded:** a frame still loading its first document, or a `loading="lazy"`
    frame far from the viewport, when the scan ends fails it. An intentionally blank frame
    does not, and the lazy frame's content is scanned once it is scrolled into view;
  - **error pages:** a frame left on Chromium's error page (its request blocked) fails it,
    while a frame whose server sends a different page instead (in the verifier, an HTTP 404
    page) is scanned like any other document;
  - **engines:** a page with a frame fails before axe starts when the page reports an engine
    other than Chromium, or none (simulated on Chromium), while a page without frames is
    scanned;
  - **`<object>` and `<embed>`:** a document shown through `<object>` or `<embed>` (which
    axe alone skips), including an SVG through `<object>`, fails before axe starts, while
    the same document in an `iframe` is scanned. A frame whose element cannot be read fails
    too, as a change if the frame was removed;
  - **closed shadow roots:** an `iframe` directly inside a closed shadow root, or inside an
    open root within a closed one, fails before axe starts. A direct axe scan shows that axe
    alone skips it without reporting it as untested. The same `iframe` inside an open shadow
    root is scanned and its document's findings reported;
  - **frame parse wait:** a frame still parsing its document (held by a slow script until
    the helper is waiting on it) is scanned only once parsed. One that does not finish
    parsing in time (a simulated stall) fails the scan, and one removed during that wait
    fails it as a change;
  - **frames that block scripts:** an `iframe` with an empty `sandbox` is scanned and
    reported as untested. While it holds a finite animation, its settle check cannot end
    its wait, and the step fails at the 12 s reply limit as a page that could not be
    checked, before axe starts;
  - **asset preload:** an axe-core asset preload failure (an unreachable `@import`ed style
    sheet, or autoplay audio whose source is refused) keeps the other results and lists the
    autoplay media under "Needs manual review";
  - **animations:** the settle wait reports the end state of an animation its settle check
    saw still running, in the page, in an open shadow root and in a frame. The test holds
    the fade-in for 600 s and finishes it only then, so no timing is involved; an immediate
    scan of the pending state reports nothing blocking;
  - **style sheets:** the settle wait reports the page once a style sheet the check saw
    loading has applied. The test holds the style sheet until then; an immediate scan
    reports nothing blocking. It covers:
    - linked style sheets, including ones:
      - with a type parameter or a mixed-case link type;
      - in an open shadow root;
      - loaded as print and switched to all media once loaded (the async-CSS pattern);
      - whose address is a no-break space alone, which the browser resolves and loads;
      - whose absolute or relative address a script replaced once their first style sheet
        loaded. A replaced relative address counts even when it is the end of the previous
        one;
    - `@import`ed style sheets, including ones:
      - under a `supports()` condition that holds;
      - whose address a client-side route change then gave to the page;
      - nested in another `@import`ed style sheet;
      - imported by a linked cross-origin style sheet whose rules the page cannot read,
        in the page and in an open shadow root;
    - a style sheet a frame starts loading after its first check, while the page's check
      still waits (the checks run again), and a frame removed during that check, which
      fails the scan as a change;
  - **style sheets that do not hold the scan, or fail it:** style sheets that failed or are
    never loaded do not hold it. Examples are an aborted request, an unparsable address,
    an address that is empty or ASCII whitespace alone, an unsupported type, and an
    `@import` left without a style sheet because its `supports()` condition does not hold
    or its address does not parse, as Firefox and WebKit leave them. Nor does a style sheet
    whose request is aborted, or answered with a 404 error page, while the check waits for
    it. Nor do circular `@import`s by absolute address, which Chromium never loads: a style
    sheet that imports itself (ignoring any fragment), and one that imports the style sheet
    that imports it; the scan then reports the page's styles as applied. Nor do links whose
    address differs from their style sheet's only by a fragment.
    A circular `@import` by relative address fails it as not settled. So does a link whose
    path-relative address a client-side route change re-resolved, and so does a link that a
    failed integrity check left without a style sheet. Links and `@import`s for media the
    page does not match (print, or a width the viewport does not have) that never finish
    loading fail it the same way;
  - **a settle check that resumes late:** the test holds the style sheet and the page's
    timers, and controls the page's clock. As the style sheet loads, the clock moves to
    the check's deadline (or 1 ms before it) and the timers are released, so only that load
    resumes the check. A check that resumes at its deadline fails the scan as not settled,
    counting nothing pending, since the style sheet has applied. One that resumes 1 ms
    before its deadline settles. The later check, sent with no time left, then finds
    nothing pending and settles, and the scan checks the applied styles;
  - **a style sheet link removed while it loads:** the test gives the check a share of time
    that runs past the step's 12 s reply limit, so the check's own deadline cannot end the
    check's wait in time. The test holds the style sheet until the check has seen it loading
    and still waits, then removes the link and keeps the style sheet held. No load or error
    event fires (the test counts them), so only the check's own 250 ms timer can end the
    check's wait in time (the test records the timer's delay). The check then finds nothing
    pending, with time left, and the scan runs with nothing blocking;
  - **a style sheet that arrives before its link's load handler runs:** a script on the
    page stops the link's load event at the document level, before the link's own handler
    sees it. The style sheet has therefore arrived, but the handler that switches the link
    from print to all media has not run. The page dispatches a new load event on the link
    only when the check sets another 250 ms timer, which it does only while still waiting
    for that link. The scan then checks the style sheet in all media. The test covers a
    link to the held style sheet and a link to a style sheet that `@import`s the held
    style sheet. That second link's own style sheet loads first, and Chromium leaves it
    out of `document.styleSheets` until its imports have loaded, so the check counts the
    link as loading until then;
  - **a link whose load event never reaches the check:** a script on the page stops the
    link's load event permanently (the test counts the events it stops), or adds an
    `@import` to the link's style sheet after the link has loaded. In the `@import` case,
    that style sheet has rules, so Chromium then stops applying the whole style sheet,
    drops it from `document.styleSheets` and fires no further load event. The check
    looks again once the style sheet and its imports have arrived (and, when the script
    stops the load event, once the page has stopped it), but still counts the link as
    loading. The test then moves the page's clock past the check's deadline, so the step
    fails as "did not settle" with one style sheet still loading, without scanning;
  - **scroll-driven animations:** a scroll-driven animation does not hold the scan, whose
    result follows the scroll position (a reveal below the fold is skipped, and checked
    once scrolled into view);
- runs the self-test feature (14 scenarios on synthetic in-memory pages) in a child Cucumber
  process with an allowlisted environment, after a dry run confirms exactly those scenarios
  are selected. Scenarios named `Fails: …` fail by design. The verifier checks:
  - every outcome, report and stderr notice, and that each failing scan step records exactly
    its approved error message, with no stack frames (in the JSON report and the message
    stream);
  - that Cucumber's stdout stays empty. The self-test config gives stdout only Cucumber's
    snippets formatter, which prints nothing while every step is defined, so anything a step
    or hook prints there fails the verifier;
  - that the self-test's own Before and After hooks (which the report marks as hidden)
    passed, that each scenario's own browser context closed, and that the run finished;
  - that the running browser reported all its isolation flags;
  - how many requests and WebSockets the isolation blocked in each scenario (counts only,
    not which ones). The outbound page tries an image, a fetch, a WebSocket, a second page
    it opens and a service worker registration. It must show three requests blocked (the
    image, the fetch and the second page's navigation) and one WebSocket. A step waits
    until those are refused, so teardown cannot close the page first. It waits 10 s at
    most, on a monotonic clock that it reads before each check. No check is made at or
    after the 10 s, so the step then fails, even if the counts were reached just before.
    The blocked registration requests nothing, so another step checks that Playwright's
    service worker block is in place. The hidden After hook passes only if every counted
    request failed with the routing error, not a resolver failure. For WebSockets it only
    reports how many were routed: the route closes each one without connecting it to a
    server, and nothing confirms a routing error for them;
  - the exact keyboard steps around the scan in the focus scenario (it proves focus
    retention, not a drawn focus indicator);
  - that no planted canary value, and no form of the checkout, home or temp directory,
    appears in any output;
- checks discovery in two separate, limited ways, without loading the suite's support code
  (this is not a run of the full default suite or its runtime support):
  - **effective source discovery:** Cucumber's own path resolver (the one its source and
    support loading use), run with the default profile's configured feature paths and again
    with none (Cucumber then falls back to its default glob), lists every feature and support
    file before any tag or name filter. In both, the feature files include at least one of
    the suite's `features/` files (a sentinel against an empty list; which features are
    selected is up to `cucumber.js`), the support files include the step module, and
    neither includes a self-test file. A non-executing source load with the default
    profile also parses without errors and plans at least one of the suite's scenarios and
    none of the self-test's;
  - **isolated registration:** the step module loaded on its own registers exactly one
    matching step and no hooks; and the self-test support never loads `support/hooks.ts`,
    `support/config.ts` or `.env`;
- checks the self-test's load guard:
  - **what it refuses:** before evaluation, anything under `support/` except the World and
    the scan helper, and the `.env` loader (`dotenv`, by name in any letter case, from any
    `node_modules/dotenv`, or from the package the suite would load, e.g. a linked
    install). It also refuses to install for a directory without those two files, or
    after such a module was already loaded;
  - **links:** paths are compared both as Node gives them and resolved through links (e.g.
    junctions). So the guard also holds when the directory or `support/` is a link, when a
    folder or file inside `support/` links elsewhere, and when Node keeps link paths
    (`--preserve-symlinks`). The file case runs only where the account can create file
    symlinks (e.g. not on Windows without Developer Mode);
  - **letter case:** paths are compared case-insensitively on every platform, so a
    differently cased path is refused wherever the disk ignores case. Where the temp
    directory's disk ignores case, the verifier checks this with a child that reports a
    platform other than Windows; otherwise it reports that check as not run;
  - **allowed files:** the World and the scan helper are allowed only where both the
    resolved path and the file's identity on disk match. So a hard link to the World under
    another name is refused, and so is a differently cased file beside it on a disk that
    respects case. The verifier checks each where the temp disk allows it, and otherwise
    reports it as not run;
  - **limit:** Windows 8.3 short names (e.g. `PROGRA~1`) are not expanded, so a path
    written by hand in that form gets past the guard. The guard is there for accidental
    imports, which use long relative paths or package names;
  - **where it runs:** the bootstrap, the self-test config and every discovery child
    install it before loading support code; the verifier also checks that its own process
    runs behind it;
- limits the waits most likely to hang it. It does not limit closing a browser: a browser
  process that ignores Playwright's close request can still hang a verifier test (the
  Cucumber child is ended after 240 s). When one of these limits runs out, it fails with a
  fixed message:
  - a launched browser must report its command line within 10 s; one that does not is
    closed, and the test then fails with the fixed message. In the cross-site test,
    Chromium must also list its targets within 10 s. Both limits are also checked on a
    monotonic clock when the wait resumes, so a wait that resumes at or after the limit
    fails even if the limit's timer has not run yet. When the check succeeds, the wait
    also covers closing its browser connection;
  - a request a test holds back must be made within 30 s;
  - a direct axe scan, run as a control outside the step, has its own 45 s limit, checked
    the same way. If it has not returned by then, or returns or fails at or after it, the
    verifier closes its browser, waits for the close to finish or fail, and then fails with
    a fixed message. A scan's own error in time is passed on as it is, even one with the
    same message;
- checks what it refuses and what it never shows:
  - the self-test config refuses to publish reports or use a remote browser;
  - the bootstrap stops and prints only a fixed message if a module that its load guard
    refuses was already loaded, or if a `SELENIUM_REMOTE_*` variable, one of Playwright's
    debugging settings or a `TS_NODE_*` setting other than `TS_NODE_PROJECT` is set;
  - child output it puts in a failure message never shows the checkout, home or temp
    directory;
  - a browser that cannot launch is reported by a fixed message, and a child that cannot
    start or finish, or a report it did not write, by its error code alone. (A failing
    verifier test still shows the error that failed it. That error can include a synthetic
    page's address or text. The test also shows node:test's own stack frames, which name
    the checkout. An error from Playwright after the browser launched can include the
    browser's own log, which names its install folder and temporary profile.) Keep a
    failing verifier's output local, or replace every local path in it (the checkout, home
    and temp directories and the browser's install folder) before sharing it in a work item,
    PR or chat.

The self-test is **Chromium only** and uses synthetic in-memory pages, with defence-in-depth
network isolation:

- **Launch flags:** Chromium is launched with three isolation flags: a host-resolver rule
  that maps every host (including IP literals and loopback) to "not found", no proxy, and
  no non-proxied WebRTC UDP. Every self-test browser (the Cucumber child's and each one the
  verifier launches, including its control) is refused unless the running browser reports
  every flag it was given within 10 s. One verifier test also passes `--site-per-process`,
  so that a cross-site frame runs in its own process as it does in desktop Chrome.
- **Cucumber child:** every context blocks service workers, and denies and counts all
  HTTP(S) and WebSocket traffic before any page exists. The fixture step serves only its
  own in-memory page.
- **Verifier pages:** the verifier's own in-memory pages block service workers and
  WebSockets and abort every request they do not serve, without counting them. Its
  loopback test deliberately lets its two loopback navigations through routing, so that
  only the host resolver can refuse them.
- **What it shows:** three things, and no more: the host resolver refuses the two loopback
  navigations; each fixture's traffic is counted; and Playwright's service worker block is
  in place (a setting inside the page, not a network boundary). It is not a general network
  or packet-level guarantee.
- **Scope:** it has no mode for real or local app pages, is not part of the default suite
  and needs no credentials.
- **Publishing and remote browsers:** the self-test config refuses to load when
  `CUCUMBER_PUBLISH_TOKEN`, `CUCUMBER_PUBLISH_ENABLED` or a `SELENIUM_REMOTE_*` variable is
  set, or when `--publish` is passed. The verifier never passes those variables to its
  children, and its bootstrap refuses `SELENIUM_REMOTE_*` for the verifier process itself.
- **Playwright debugging:** the bootstrap refuses `DEBUG`, `DEBUG_FILE`, `PWDEBUG` and npm's
  `pwdebug` config (the `npm_config_pwdebug` and `npm_package_config_pwdebug` variables,
  which Playwright also reads). Any of these settings would log the verifier's own scans or
  show its browser in the Playwright Inspector. The verifier never passes them to its
  children.

It needs Node 22.12 or later on a host Playwright supports. It fails, rather than passes, on
any unexpected stderr output from the rendered Cucumber child (e.g. a deprecation warning);
Node's own notices in the verifier process (e.g. the experimental `MockTimers` warning) do
not fail it. Its expected reports are tied to the
installed axe-core version, and some tests count the page calls the installed
`@axe-core/playwright` makes during a scan: install with `npm ci`, and update the
expectations when either is upgraded (a change fails the verifier rather than passing it).
When Playwright is upgraded, also recheck which Chromium build its default headless runs use
(the PDF limit under **Frames** depends on it; the verifier launches only that default).
Type-check it with
`npx tsc --noEmit -p self-tests/accessibility-scan/tsconfig.json` (the shared `tsconfig.json`
does not include `self-tests/`).

---

### Known findings waiting on a decision (AB#441)

A scenario tagged `@ab441-open-colors` runs the same scan step, except that it skips the
`color-contrast` rule on the elements listed in `KNOWN_ELEMENTS` in
`support/helpers/accessibility-scan.ts`, in the light theme only. The report says how
many it skipped. It exists because the gold and light theme colors are an open owner decision.
Do not add rules or elements to it for new findings: fix those. Delete it with the color change.

## What does NOT belong here

| Concern | Goes here |
|---------|-----------|
| API-only behavior (no UI involvement) | `tests/IntegrationTests/` (BDD) |
| React component unit tests | `src/Client/src/**/__tests__/` (Vitest) |
| Service-layer business logic | `tests/Api.Tests/` |
| Layering / dependency rules | `tests/Architecture.Tests/` |
| Cross-browser visual regression | (out of scope; use Playwright snapshots only when justified) |
