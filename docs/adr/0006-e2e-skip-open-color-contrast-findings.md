# ADR 0006 — Skip the known color-contrast findings on Settings until the color decision

- **Status:** Proposed
- **Date:** 2026-12-24
- **Deciders:** Rudy James Jr (sign-off pending)
- **Related:**
  - Work items: AB#441 (Settings accessibility), AB#1427 (light theme colors), AB#1199 (shared accessibility scan step)
  - Rule this is an exception to: [`tests/e2e/AGENTS.md`](../../tests/e2e/AGENTS.md)
    (no default axe rule is disabled without an ADR)
  - Code: `KNOWN_ELEMENTS` in
    [`tests/e2e/support/helpers/accessibility-scan.ts`](../../tests/e2e/support/helpers/accessibility-scan.ts)

## Context

The Settings scenarios run the shared axe scan on every Settings tab. In the dark theme
it finds nothing. In the light theme it reports `color-contrast` violations that come from
the gold accent and the light theme's colors, where WCAG 2.2 AA asks for 4.5:1. New colors
are the owner's decision, which is still open. Without an exception the scenarios would
fail on these findings and could not catch new ones.

## Decision

A scenario tagged `@ab1427-open-colors` runs the same scan step, except that:

- only the `color-contrast` rule is skipped;
- only on the elements listed in `KNOWN_ELEMENTS`, each entry naming one tab, a selector
  and how many elements it must find. A different number, more or fewer, fails the step;
- only in the light theme;
- the attached report says how many elements were skipped.

Every other rule, every other element, the dark theme and every untagged scenario still
fail as before.

### What is open (light theme, measured at 1280 px)

| Where | Elements | Contrast |
|---|---|---|
| Every tab | the subtitle (1), the other side tabs (5, or 6 on Delete Account) | 4.45:1 |
| Every tab | the current side tab (1) | 2.43:1 |
| Every tab but Delete Account | the Delete Account side tab (1) | 4.33:1 |
| Profile | the gold initials (1), Save Changes (1) | 2.29:1, 2.76:1 |
| Subscription | the plan badge (1), the usage figures (5) | 2.76:1, 4.37:1 |
| Sharing | Invite (1), the "Full" badge (1) | 2.76:1 |
| Sharing | each advisor's email and expiry (4), the category chips (7) | 4.37:1, 3.94:1 |
| Sharing | Revoke Access (2) | 4.26:1 |
| Notifications, Export | the gold button (1 each) | 2.76:1 |
| Appearance | the System card's description (1) | 4.45:1 |

Outside Settings, a focused destructive menu item in the light theme is white on gold
(2.77:1). No scan scenario covers it; it waits on the same decision.

## Alternatives considered

- **Disable `color-contrast` for the scan.** Rejected: new contrast failures would pass.
- **Exclude the elements from the whole scan.** Rejected: it would also hide missing
  names, roles and other failures on the same elements.
- **Leave the scan out until the colors change.** Rejected: nothing would guard the rest
  of the two pages.
- **Change the colors now.** Rejected: that decision belongs to the owner.

## Consequences

- The listed elements still fail WCAG 2.2 AA contrast on the light theme. This records
  the gap; it does not accept it.
- A contrast regression on a listed element is not caught while the exception exists. Nor is
  a new failure that a listed selector matches when a listed one is fixed in the same change,
  because the count stays the same.
- **It ends** when the color decision on AB#1427 is made. The change that applies the new
  colors also removes the `@ab1427-open-colors` tags, the hook in
  `tests/e2e/support/hooks.ts`, the list and its filter, their unit tests, and marks this
  record superseded.

## References

- `tests/e2e/features/Settings.feature`
- `tests/e2e/unit/known-accessibility-findings.test.ts`
- `tests/e2e/self-tests/known-findings/verify.test.ts` (runs the list in a browser)
