# ADR 0006 — Skip the known color-contrast findings on Settings until the color decision

- **Status:** Proposed
- **Date:** 2026-12-24
- **Deciders:** Rudy James Jr (sign-off pending)
- **Related:**
  - Work items: AB#441 (Settings accessibility), AB#1199 (shared accessibility scan step)
  - Rule this is an exception to: [`tests/e2e/AGENTS.md`](../../tests/e2e/AGENTS.md)
    (no default axe rule is disabled without an ADR)
  - Code: `KNOWN_ELEMENTS` in
    [`tests/e2e/support/helpers/accessibility-scan.ts`](../../tests/e2e/support/helpers/accessibility-scan.ts)

## Context

The Settings scenarios now run the shared axe scan on the real Profile and Appearance
pages. On the light theme it reports `color-contrast` violations that come from the gold
accent and the light theme's colors, for example Save Changes at 2.76:1 and the active
Settings tab at 2.43:1, where WCAG 2.2 AA asks for 4.5:1. New colors are the owner's
decision, which is still open. Without an exception the scenarios would fail on these
findings and could not catch new ones.

## Decision

A scenario tagged `@ab441-open-colors` runs the same scan step, except that:

- only the `color-contrast` rule is skipped;
- only on the elements listed in `KNOWN_ELEMENTS`: the Settings tabs in the side list
  (not Delete Account), the subtitle under the heading, the gold initials, the gold
  button, "Log out", and the description on the System theme card;
- only in the light theme;
- the attached report says how many elements were skipped.

Every other rule, every other element, the dark theme and every untagged scenario still
fail as before.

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
- A contrast regression on a listed element is not caught while the exception exists.
- **It ends** when the color decision on AB#441 is made. The change that applies the new
  colors also removes the `@ab441-open-colors` tags, the hook in
  `tests/e2e/support/hooks.ts`, the list and its filter, their unit tests, and marks this
  record superseded.

## References

- `tests/e2e/features/Settings.feature`
- `tests/e2e/unit/known-accessibility-findings.test.ts`
