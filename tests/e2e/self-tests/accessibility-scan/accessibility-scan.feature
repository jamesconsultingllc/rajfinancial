# Self-test for the reusable automated accessibility scan step (AB#1199).
#
# Run ONLY through `npm run test:accessibility-scan-selftest`, whose verifier
# (verify.ts) uses its own config and asserts the expected outcome of every
# scenario. Never pass this file, its folder or its tag to ordinary Cucumber
# (`npm test`, `npx cucumber-js`), not even with --dry-run: the default
# profile then loads the suite's support code, which reads .env and registers
# the global hooks (Entra pre-authentication, screenshots). Neither the tag
# nor the path makes a run safe. Scenarios whose names start with "Fails:"
# fail by design to prove the gate. All pages are synthetic and served from
# memory; the self-test support denies and counts other traffic (see
# support.ts for what that does and does not prove).

@accessibility-scan-selftest
Feature: Automated accessibility scan step self-test

  Scenario: Passes: clean synthetic page
    Given the accessibility scan self-test fixture "clean" is open
    Then the automated accessibility scan should report no serious or critical violations

  Scenario: Passes: infinite animations do not block the scan
    Given the accessibility scan self-test fixture "clean-with-spinner" is open
    Then the automated accessibility scan should report no serious or critical violations

  Scenario: Passes: moderate violations are reported without failing
    Given the accessibility scan self-test fixture "non-blocking" is open
    Then the automated accessibility scan should report no serious or critical violations

  Scenario: Passes: incomplete results are reported for manual review
    Given the accessibility scan self-test fixture "needs-review" is open
    Then the automated accessibility scan should report no serious or critical violations

  Scenario: Fails: critical and serious violations
    Given the accessibility scan self-test fixture "blocking" is open
    Then the automated accessibility scan should report no serious or critical violations

  Scenario: Fails: low-contrast text that fades in is scanned once settled
    Given the accessibility scan self-test fixture "fade-in" is open
    Then the automated accessibility scan should report no serious or critical violations

  Scenario: Fails: a frame the scanner cannot test
    Given the accessibility scan self-test fixture "untested-frame" is open
    Then the automated accessibility scan should report no serious or critical violations

  Scenario: Fails: a page whose animations never settle
    Given the accessibility scan self-test fixture "never-settles" is open
    Then the automated accessibility scan should report no serious or critical violations

  Scenario: Fails: a page that breaks the scanner
    Given the accessibility scan self-test fixture "scanner-error" is open
    Then the automated accessibility scan should report no serious or critical violations

  Scenario: Fails: a scanner error carrying page content is not reported
    Given the accessibility scan self-test fixture "hostile-scanner-error" is open
    Then the automated accessibility scan should report no serious or critical violations

  Scenario: Fails: rules that error inside the scanner are a coverage failure
    Given the accessibility scan self-test fixture "rule-error" is open
    Then the automated accessibility scan should report no serious or critical violations

  Scenario: Fails: a closed page
    Given the accessibility scan self-test fixture "clean" is open
    And the accessibility scan self-test page has been closed
    Then the automated accessibility scan should report no serious or critical violations

  Scenario: Passes: outbound traffic from the page is blocked and counted
    Given the accessibility scan self-test fixture "outbound-requests" is open
    Then the self-test isolation has refused 3 requests and 1 WebSocket
    Then the self-test page cannot register a service worker
    Then the automated accessibility scan should report no serious or critical violations

  Scenario: Passes: keyboard focus survives the scan
    Given the accessibility scan self-test fixture "clean" is open
    When the self-test user presses Tab
    Then the self-test keyboard focus is on "Display name"
    Then the automated accessibility scan should report no serious or critical violations
    Then the self-test keyboard focus is on "Display name"
    When the self-test user presses Tab
    Then the self-test keyboard focus is on "Save"
