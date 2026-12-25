// ============================================================================
// Reusable automated accessibility scan step (AB#1199)
// ============================================================================
// Opt-in: add this step to a scenario after a step that asserts the page is
// in the state to check. It scans the current page with axe-core's default
// rules and attaches a sanitized report (rule IDs, impacts and counts only).
//
//   Then the automated accessibility scan should report no serious or critical violations
//
// Fails on serious, critical or unknown-impact violations, on frames or rules
// the scanner could not test, and when the scan cannot complete. When it
// passes with moderate/minor violations or incomplete results, it also prints
// the same sanitized report so those findings are not hidden in a green run.
// See tests/e2e/AGENTS.md ("Automated accessibility scan step").
// ============================================================================

import { Then } from "@cucumber/cucumber";
import type { CustomWorld } from "../support/world";
import {
  ACCESSIBILITY_SCAN_ATTENTION_MESSAGE,
  ACCESSIBILITY_SCAN_FAILURE_MESSAGE,
  ACCESSIBILITY_SCAN_STEP_TEXT,
  ACCESSIBILITY_SCAN_STEP_TIMEOUT_MS,
  formatAccessibilityScanReport,
  hasBlockingFindings,
  hasFindingsNeedingAttention,
  KNOWN_RULE_ID,
  runAccessibilityScan,
  SKIP_KNOWN_FINDINGS_KEY,
} from "../support/helpers/accessibility-scan";

Then(
  ACCESSIBILITY_SCAN_STEP_TEXT,
  { timeout: ACCESSIBILITY_SCAN_STEP_TIMEOUT_MS },
  async function (this: CustomWorld) {
    try {
      // Set only by the hook for the AB#1427 tag (support/hooks.ts).
      const skipKnownFindings = this.has(SKIP_KNOWN_FINDINGS_KEY);
      let skipped = 0;
      const summary = await runAccessibilityScan(this.page, {
        skipKnownFindings,
        onSkipped: (count) => (skipped = count),
      });
      const report =
        formatAccessibilityScanReport(summary) +
        (skipKnownFindings
          ? `\nSkipped as open AB#1427 color decisions: ${KNOWN_RULE_ID} on ${skipped} listed elements`
          : "");
      await this.attach(report, "text/plain");
      if (hasBlockingFindings(summary)) {
        throw new Error(`${ACCESSIBILITY_SCAN_FAILURE_MESSAGE}\n${report}`);
      }
      if (hasFindingsNeedingAttention(summary)) {
        console.warn(`${ACCESSIBILITY_SCAN_ATTENTION_MESSAGE}\n${report}`);
      }
    } catch (error) {
      throw withoutStackFrames(error);
    }
  }
);

/**
 * Cucumber records a failed step's stack frames in its reports, and they hold
 * the checkout's absolute path (often with the user name). The scan's
 * failures have fixed messages, so they are recorded as the message alone.
 */
function withoutStackFrames(error: unknown): unknown {
  if (!(error instanceof Error)) {
    return error;
  }
  const recorded = new Error(error.message);
  recorded.stack = "";
  return recorded;
}
