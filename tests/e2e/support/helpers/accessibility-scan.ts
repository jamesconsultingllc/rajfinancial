// ============================================================================
// Automated accessibility scan helper (AB#1199)
// ============================================================================
// Runs axe-core (via @axe-core/playwright) with its default rules against the
// page as it is, and reduces the results to rule IDs, impacts and counts.
//
// Gate: serious, critical or unknown-impact violations fail, and so do a
// frame the scanner could not test, a frame that had not finished loading
// its document or shows Chromium's error page instead, a document shown by an
// element axe skips (e.g. object or embed, or an iframe inside a closed
// shadow root), any frame on another engine
// (where a failed frame load is not recognised), and a rule that errored
// inside axe (all coverage gaps).
// Moderate and minor violations and incomplete ("needs manual review")
// results are reported but never counted as passed.
// Scanner errors, results that fail the shape checks, closed pages, pages
// that do not settle and pages that navigate, have a frame navigate, added
// or removed, or close during the scan fail instead of passing.
//
// Diagnostics are built only from rule IDs found in the installed axe-core
// rule catalog, impacts, counts and the installed engine version: never page
// HTML, text, selectors, URLs or raw errors (axe runs inside the page, so its
// results are untrusted).
//
// Side-effect free: no Cucumber hooks, configuration, navigation or waits on
// network state (it waits only for frames to finish parsing, for finite
// animations and for style sheets to load). The step lives in
// step-definitions/accessibility-scan.steps.ts.
// ============================================================================

import * as path from "node:path";
import { AxeBuilder } from "@axe-core/playwright";
import type { Frame, Page } from "playwright";

/** The parts of axe-core's Node API used to check results against the catalog. */
interface AxeCatalog {
  readonly version: string;
  getRules(): readonly { ruleId: string; enabled: boolean }[];
}

// The same axe-core copy that @axe-core/playwright injects into the page.
const INSTALLED_AXE = require(
  require.resolve("axe-core", { paths: [path.dirname(require.resolve("@axe-core/playwright"))] })
) as AxeCatalog;
const INSTALLED_ENGINE_VERSION = INSTALLED_AXE.version;
const KNOWN_RULE_IDS: ReadonlySet<string> = new Set(
  INSTALLED_AXE.getRules().map((rule) => rule.ruleId)
);
/** Rules a default scan runs (axe lists each in at least one result group). */
const DEFAULT_RULE_IDS: readonly string[] = INSTALLED_AXE.getRules()
  .filter((rule) => rule.enabled === true)
  .map((rule) => rule.ruleId);

/** Exact consumer step text (without the Gherkin keyword `Then`). */
export const ACCESSIBILITY_SCAN_STEP_TEXT =
  "the automated accessibility scan should report no serious or critical violations";

/** Upper bound for the step: the waits plus scan plus margin. */
export const ACCESSIBILITY_SCAN_STEP_TIMEOUT_MS = 60_000;

const SETTLE_TIMEOUT_MS = 10_000;
/**
 * How long past the settle limit the settle checks, all rounds together, may
 * take to reply. A document whose timers never run (e.g. a frame that blocks
 * scripts) cannot end its own wait, so the step stops waiting for it here.
 */
const SETTLE_REPLY_GRACE_MS = 2_000;
const FRAME_LOAD_TIMEOUT_MS = 10_000;
const SCAN_TIMEOUT_MS = 45_000;
const MS_PER_SECOND = 1_000;

/** URL scheme of the error page Chromium shows in place of a document that failed to load. */
const BROWSER_ERROR_PAGE_SCHEME = "chrome-error:";
/** The only engine whose error page the step recognises (Playwright's browser type name). */
const FRAME_CHECKED_ENGINE = "chromium";
/** Elements whose documents axe scans (`localName`). */
const SCANNED_FRAME_OWNERS: ReadonlySet<string> = new Set(["iframe", "frame"]);
const FRAME_TESTED_RULE = "frame-tested";
const ERROR_OCCURRED_CHECK = "error-occurred";
const UNKNOWN_IMPACT = "unknown";
const UNRECOGNIZED_RULE = "unrecognized-rule";
const CHECK_GROUPS = ["any", "all", "none"] as const;

type ResultGroup = "violations" | "incomplete" | "passes" | "inapplicable";

const IMPACT_RANK: Readonly<Record<AccessibilityImpact, number>> = {
  critical: 0,
  serious: 1,
  unknown: 2,
  moderate: 3,
  minor: 4,
};
const BLOCKING_IMPACTS: ReadonlySet<AccessibilityImpact> = new Set([
  "critical",
  "serious",
  "unknown",
]);

/** Thrown by the step (followed by the sanitized report) when the summary has blocking findings. */
export const ACCESSIBILITY_SCAN_FAILURE_MESSAGE =
  "Automated accessibility scan failed: serious or critical violations, untested frames or rules the scanner could not run were found.";
/** Printed (with the sanitized report) when the step passes with findings. */
export const ACCESSIBILITY_SCAN_ATTENTION_MESSAGE =
  "Automated accessibility scan passed, but it reported findings that still need attention (not failed by this step):";
const SCANNER_ERROR_MESSAGE =
  "Automated accessibility scan could not complete (scanner error); no results were produced, so the step fails instead of passing.";
const SETTLE_CHECK_FAILED_MESSAGE =
  "Automated accessibility scan did not run: the page could not be checked for running animations or loading style sheets (it may have closed or navigated), so the step fails instead of passing.";
const CLOSED_PAGE_MESSAGE =
  "Automated accessibility scan could not run: the page is closed or missing.";
const NOT_SETTLED_MESSAGE =
  `Automated accessibility scan did not run: the page did not settle within ${SETTLE_TIMEOUT_MS / MS_PER_SECOND} s`;
const SCAN_TIMEOUT_MESSAGE =
  `Automated accessibility scan could not complete within ${SCAN_TIMEOUT_MS / MS_PER_SECOND} s; no results were produced, so the step fails instead of passing.`;
const MALFORMED_MESSAGE =
  "Automated accessibility scan returned results in an unexpected shape, so the step fails instead of passing.";
const NAVIGATED_MESSAGE =
  "Automated accessibility scan failed: the page closed, or the page or one of its frames navigated (to another document, route or history entry) or a frame was added or removed, during the scan, so its results do not describe the page state being checked.";
const FINAL_CHECK_FAILED_MESSAGE =
  "Automated accessibility scan failed: the page or one of its frames could not be checked again after the scan (for example, it crashed or had started to navigate), so the results may not describe the page state being checked.";
const FRAME_NOT_LOADED_MESSAGE =
  "Automated accessibility scan failed: a frame had not finished loading its document, or showed the browser's error page instead, so its content could not be fully scanned.";
const FRAMES_UNCHECKED_ENGINE_MESSAGE =
  "Automated accessibility scan failed: the page has frames, and only on Chromium can the step tell whether each frame loaded its document, so it fails instead of passing on this browser.";
const UNSCANNED_FRAME_MESSAGE =
  "Automated accessibility scan failed: the page shows a document through an element the scanner skips (it scans only iframe and frame elements outside closed shadow roots, not e.g. object or embed), so that content would not be scanned.";
const DISCLAIMER =
  "An automated scan does not establish WCAG conformance, and it skips frames hidden from assistive technology, content inside closed shadow roots and plugin content such as PDFs; manual and keyboard checks are still required.";

/** axe-core's impact levels, plus `unknown` for a missing or unrecognised impact (blocking). */
export type AccessibilityImpact = "critical" | "serious" | "moderate" | "minor" | "unknown";

/** One rule's sanitized result: no page content, only ID, impact and count. */
export interface AccessibilityFinding {
  readonly ruleId: string;
  readonly impact: AccessibilityImpact;
  readonly count: number;
}

/** A scan's results grouped by how the step treats them, holding only sanitized findings. */
export interface AccessibilityScanSummary {
  /** The installed axe-core version that produced the results. */
  readonly engineVersion: string;
  /** Frames the scanner could not test: a coverage failure, never a pass. */
  readonly untestedFrames: readonly AccessibilityFinding[];
  /** Rules that errored inside the scanner: a coverage failure, never a pass. */
  readonly erroredRules: readonly AccessibilityFinding[];
  /** Serious, critical or unknown-impact violations. */
  readonly blocking: readonly AccessibilityFinding[];
  /** Moderate or minor violations: reported, not failed. */
  readonly nonBlocking: readonly AccessibilityFinding[];
  /** Incomplete results that need manual review: not counted as passed. */
  readonly needsReview: readonly AccessibilityFinding[];
  /** Entries of the known findings list that found another number of elements: a failure. */
  readonly knownMismatches?: readonly string[];
}

interface SettleResult {
  pending: number;
  loadingStyleSheets: number;
  timedOut: boolean;
  /** Whether the document had anything to wait for. */
  waited: boolean;
}

/** Records whether any frame of the page navigated or was added or removed, or the page closed. */
interface FrameWatch {
  readonly changed: () => boolean;
  readonly stop: () => void;
}

// ============================================================================
// Accessibility findings that are known and waiting on a decision (AB#441)
// ============================================================================
// The gold accent and the light theme fail text contrast (for example Save at
// 2.76:1 and the active Settings tab at 2.43:1). New colors are the owner's
// decision, open on AB#441. Until then, exactly the color-contrast rule is
// skipped on exactly the elements below, and only in the light theme. Each entry
// names its Settings tab and how many elements it must find: more (a new failure
// behind an old selector) and fewer (a stale entry) both fail the step. Delete
// this section with the color change. (Kept in this file: the self-test's load
// guard allows no other helper.)
// ============================================================================

// An exception to a default axe rule: docs/adr/0006-e2e-skip-open-color-contrast-findings.md.
export const KNOWN_RULE_ID = "color-contrast";

/** World flag set for scenarios tagged `@ab441-open-colors`. */
export const SKIP_KNOWN_FINDINGS_KEY = "SkipKnownAccessibilityFindings";

export const SETTINGS_TABS = [
  "profile",
  "subscription",
  "sharing",
  "notifications",
  "appearance",
  "export",
  "delete",
] as const;

export type SettingsTab = (typeof SETTINGS_TABS)[number];

export interface KnownElement {
  readonly tab: SettingsTab;
  readonly selector: string;
  readonly count: number;
}

const SIDE_TAB = 'nav[aria-label="Settings"] > button';
const GOLD_BUTTON = "button.hover\\:shadow-gold-sm";
const GOLD_BADGE = "div.bg-primary.text-primary-foreground";

/** The heading's subtitle and the side list, on every tab. */
function onEveryTab(tab: SettingsTab): KnownElement[] {
  const onDelete = tab === "delete";
  return [
    { tab, selector: "h1 + p.text-muted-foreground", count: 1 },
    { tab, selector: `${SIDE_TAB}[aria-current="page"]`, count: 1 },
    { tab, selector: `${SIDE_TAB}.text-muted-foreground`, count: onDelete ? 6 : 5 },
    // The "Delete Account" tab, while another tab is open.
    ...(onDelete ? [] : [{ tab, selector: `${SIDE_TAB}.text-destructive`, count: 1 }]),
  ];
}

export const KNOWN_ELEMENTS: readonly KnownElement[] = [
  ...SETTINGS_TABS.flatMap(onEveryTab),
  // The gold initials on the Profile card, and Save Changes.
  { tab: "profile", selector: "span.bg-primary\\/20.text-primary.text-xl", count: 1 },
  { tab: "profile", selector: GOLD_BUTTON, count: 1 },
  // The plan badge and the five usage figures.
  { tab: "subscription", selector: GOLD_BADGE, count: 1 },
  { tab: "subscription", selector: "div.justify-between > span.text-muted-foreground", count: 5 },
  // Invite, the "Full" badge, each advisor's email and expiry, the category chips
  // and the two Revoke Access buttons.
  { tab: "sharing", selector: GOLD_BUTTON, count: 1 },
  { tab: "sharing", selector: GOLD_BADGE, count: 1 },
  { tab: "sharing", selector: "div.space-y-1 > p.text-xs.text-muted-foreground", count: 4 },
  { tab: "sharing", selector: "span.rounded-full.bg-muted.text-muted-foreground", count: 7 },
  { tab: "sharing", selector: "button.text-destructive.border-destructive\\/30", count: 2 },
  { tab: "notifications", selector: GOLD_BUTTON, count: 1 },
  // The description on the System theme card.
  { tab: "appearance", selector: '[role="radiogroup"] label > span.text-xs.text-muted-foreground', count: 1 },
  { tab: "export", selector: GOLD_BUTTON, count: 1 },
];

/**
 * Drops the known findings from raw axe results. A node is only considered
 * when its target is a single selector in the top document.
 *
 * @param results - Raw results from axe; returned as they are if malformed.
 * @param entryFor - The index of the list entry the element at a selector
 *   belongs to, or undefined if it is not a known one.
 * @returns The filtered results and the entry index of each element dropped.
 */
export async function withoutKnownFindings(
  results: unknown,
  entryFor: (target: string) => Promise<number | undefined>
): Promise<{ results: unknown; excluded: number[] }> {
  const all = results as
    | { violations?: unknown; inapplicable?: unknown; passes?: { id?: unknown }[]; incomplete?: { id?: unknown }[] }
    | null;
  if (!all || !Array.isArray(all.violations) || !Array.isArray(all.inapplicable)) {
    return { results, excluded: [] };
  }

  const excluded: number[] = [];
  const violations: unknown[] = [];
  const emptied: unknown[] = [];
  for (const violation of all.violations as { id?: unknown; nodes?: unknown }[]) {
    if (violation?.id !== KNOWN_RULE_ID || !Array.isArray(violation.nodes)) {
      violations.push(violation);
      continue;
    }
    const left: unknown[] = [];
    for (const node of violation.nodes as { target?: unknown }[]) {
      const target = Array.isArray(node?.target) && node.target.length === 1 ? node.target[0] : undefined;
      const entry = typeof target === "string" ? await entryFor(target) : undefined;
      if (entry === undefined) left.push(node);
      else excluded.push(entry);
    }
    if (left.length > 0) violations.push({ ...violation, nodes: left });
    // The scan requires every default rule to be reported, and never as both run and inapplicable.
    else if (![...(all.passes ?? []), ...(all.incomplete ?? [])].some((rule) => rule?.id === violation.id)) {
      emptied.push({ ...violation, nodes: [] });
    }
  }

  return { results: { ...all, violations, inapplicable: [...all.inapplicable, ...emptied] }, excluded };
}

/**
 * The entries that did not find exactly their number of elements. The text holds
 * only this file's own tab names, selectors and counts.
 *
 * @param entries - The entries that apply to the page.
 * @param matched - The entry index of each element dropped.
 */
export function knownMismatches(entries: readonly KnownElement[], matched: readonly number[]): string[] {
  return entries.flatMap(({ tab, selector, count }, index) => {
    const found = matched.filter((entry) => entry === index).length;
    return found === count ? [] : [`${tab} ${selector}: expected ${count}, found ${found}`];
  });
}

/** The list entries for the page as it is: none outside Settings or in the dark theme. */
async function knownElementsFor(page: Page): Promise<readonly KnownElement[]> {
  const route = /^\/settings(?:\/([a-z]+))?\/?$/.exec(new URL(page.url()).pathname);
  if (!route || (await page.evaluate(() => document.documentElement.classList.contains("dark")))) {
    return [];
  }
  const tab = route[1] ?? "profile";
  return KNOWN_ELEMENTS.filter((entry) => entry.tab === tab);
}

export interface ScanOptions {
  /** Skip the findings listed in known-accessibility-findings.ts (AB#441). */
  skipKnownFindings?: boolean;
  /** Told how many elements were skipped, so that the report can say so. */
  onSkipped?: (count: number) => void;
}

/**
 * Waits for the page's frames to finish parsing, its finite CSS and Web
 * Animations to finish and its style sheets to load, then scans it.
 *
 * @param page - The Playwright page to scan, already in the state to check.
 * @returns The sanitized summary of the scan.
 * @throws Error with a fixed message when the page is closed, has a frame
 *   that does not finish parsing its document within 10 s, has not
 *   received one when the scan ends or shows Chromium's error page instead,
 *   shows a document through an element axe skips, has any frame on an
 *   engine other than Chromium, cannot be checked for running animations or
 *   loading style sheets (including settle checks that have not replied
 *   12 s after the first started, e.g. in a frame that blocks scripts), does
 *   not settle within 10 s, navigates, has a frame that navigates or is
 *   added or removed, or closes before the scan's results are collected,
 *   cannot be checked again, or has a frame that cannot, once the scan has
 *   returned (e.g. a renderer crashed), the waits and scan together take
 *   longer than 45 s, the scanner fails, or its results are malformed. No
 *   page content or raw error is included. Once the 45 s limit is reached
 *   (even before its timer has run) no later phase starts, a result returned
 *   or checked from then on fails, and any failure handled from then on
 *   reports the limit; a scan already inside @axe-core/playwright cannot be
 *   cancelled and can keep making browser calls (including on the blank page
 *   it opens to merge results) until it finishes or the browser context
 *   closes.
 */
export async function runAccessibilityScan(
  page: Page,
  { skipKnownFindings = false, onSkipped }: ScanOptions = {}
): Promise<AccessibilityScanSummary> {
  if (typeof page?.isClosed !== "function" || page.isClosed()) {
    throw new Error(CLOSED_PAGE_MESSAGE);
  }

  const watch = watchFrames(page);
  const startedAt = performance.now();
  let timer: NodeJS.Timeout | undefined;
  let timerFired = false;
  // One limit for the waits and the scan together. The timer fails a wait
  // that stalls; the monotonic clock catches a limit that has been reached
  // before the overdue timer has run (a phase's reply can be handled first).
  const expired = () => timerFired || performance.now() - startedAt >= SCAN_TIMEOUT_MS;
  const deadline = new Promise<never>((_, reject) => {
    timer = setTimeout(() => {
      timerFired = true;
      reject(new Error(SCAN_TIMEOUT_MESSAGE));
    }, SCAN_TIMEOUT_MS);
  });
  const scan = settleAndAnalyze(page, watch, expired);
  // Promise.race subscribes to the scan, so if the deadline wins, the
  // abandoned scan cannot surface later as an unhandled rejection (e.g. once
  // an After hook closes the page).
  try {
    const results = await Promise.race([scan, deadline]);
    // A result that arrives at or after the limit fails without being
    // checked, even if it won the race, and so does one whose checks end
    // there, valid or not.
    stopIfExpired(expired);
    let checked: unknown = results;
    let mismatches: string[] = [];
    if (skipKnownFindings) {
      const entries = await knownElementsFor(page);
      const filtered = await withoutKnownFindings(results, async (target) => {
        const index = await page.evaluate(
          ([selector, known]) => {
            const element = document.querySelector(selector);
            return element ? known.findIndex((entry) => element.matches(entry)) : -1;
          },
          [target, entries.map((entry) => entry.selector)] as const
        );
        return index < 0 ? undefined : index;
      });
      onSkipped?.(filtered.excluded.length);
      checked = filtered.results;
      mismatches = knownMismatches(entries, filtered.excluded);
    }
    const summary = {
      ...summarizeAxeResults(checked),
      ...(mismatches.length > 0 && { knownMismatches: mismatches }),
    };
    stopIfExpired(expired);
    return summary;
  } catch (error) {
    // Whatever failed, a failure handled at or after the limit reports the
    // limit: Node can stall and then handle a phase's own failure, a page
    // change or an earlier timer before the 45 s timer has run.
    stopIfExpired(expired);
    throw error;
  } finally {
    clearTimeout(timer);
    watch.stop();
  }
}

/**
 * Records any navigation of the main frame or a child frame (including
 * same-document route, history and fragment changes) and any frame added or
 * removed: axe collects each frame's results before merging them, so any of
 * these can leave the results describing another page state. A page that
 * Playwright already reports as closed counts too: it emits no frame event
 * for that.
 */
function watchFrames(page: Page): FrameWatch {
  let changed = false;
  const onChange = () => {
    changed = true;
  };
  page.on("framenavigated", onChange);
  page.on("frameattached", onChange);
  page.on("framedetached", onChange);
  return {
    changed: () => changed || page.isClosed(),
    stop: () => {
      page.off("framenavigated", onChange);
      page.off("frameattached", onChange);
      page.off("framedetached", onChange);
    },
  };
}

/**
 * Runs the frame wait, the settle check and the scan in turn. `expired`
 * reports whether the 45 s limit has been reached (by the clock, even before
 * the timer has run): the step then fails, so a phase that ends late must not
 * start the next one (e.g. a scan running during an After hook).
 */
async function settleAndAnalyze(page: Page, watch: FrameWatch, expired: () => boolean): Promise<unknown> {
  await waitForFrameDocuments(page, watch);
  stopIfExpired(expired);
  stopIfFramesChanged(watch);
  const settle = await settleFrames(page, watch, expired);
  stopIfExpired(expired);
  // A change during the settle check (e.g. a client-side route change while
  // an animation is paused) explains a timeout better than the animation.
  stopIfFramesChanged(watch);
  if (settle.timedOut) {
    throw new Error(
      `${NOT_SETTLED_MESSAGE} (${settle.pending} finite animation(s) still running or paused, ${settle.loadingStyleSheets} style sheet(s) still loading).`
    );
  }
  await assertFramesScannable(page, watch, expired);
  stopIfExpired(expired);
  stopIfFramesChanged(watch);

  let results: unknown;
  try {
    results = await new AxeBuilder({ page }).analyze();
  } catch {
    // Raw scanner errors can carry page-controlled text, selectors and URLs.
    // A document navigation while axe runs removes the injected scanner, so
    // report a change seen by then as one.
    throw new Error(watch.changed() ? NAVIGATED_MESSAGE : SCANNER_ERROR_MESSAGE);
  }
  stopIfExpired(expired);
  // A change already reported during the scan fails it now; the round trips
  // below deliver any frame event sent before their replies.
  stopIfFramesChanged(watch);
  // The settle check, each frame's scan and the merge are separate steps, so
  // a navigation or frame change in between would otherwise produce a clean
  // result for another page state.
  await assertFramesUnchanged(page, watch);
  stopIfExpired(expired);
  assertFramesLoaded(page);
  return results;
}

/** Fails the step, and so stops the remaining phases, once the 45 s limit is reached. */
function stopIfExpired(expired: () => boolean): void {
  if (expired()) {
    throw new Error(SCAN_TIMEOUT_MESSAGE);
  }
}

/**
 * Stops before the next phase once a frame is known to have changed: the step
 * fails anyway, and starting axe would scan, and fetch stylesheets for,
 * another page state (e.g. a sign-in redirect). The page's reply to the
 * previous phase delivered any frame event it sent before that reply.
 */
function stopIfFramesChanged(watch: FrameWatch): void {
  if (watch.changed()) {
    throw new Error(NAVIGATED_MESSAGE);
  }
}

/**
 * The time left until the settle checks' shared reply limit, measured by the
 * monotonic clock; fails the step once the limit has been reached.
 */
function replyTimeLeft(replyBy: number, watch: FrameWatch): number {
  const left = replyBy - performance.now();
  if (left <= 0) {
    throw new Error(watch.changed() ? NAVIGATED_MESSAGE : SETTLE_CHECK_FAILED_MESSAGE);
  }
  return left;
}

/**
 * Runs settle checks until one finds nothing to wait for in any document: a
 * document that settled early can start an animation or load a style sheet
 * while another is still waited for. Together they get 10 s to wait for
 * rendering, measured by the monotonic clock when each check is sent (each
 * document times its share from when it runs the check, so a slow browser
 * can stretch the wait, but not the reply limit); checks sent once those are
 * used up do not wait, and every reply must arrive within one grace after
 * them. The results come from the pages, so anything but an explicit
 * "settled" with both counts exactly 0 counts as not settled, and anything
 * but an explicit "did not wait" as a wait.
 */
async function settleFrames(page: Page, watch: FrameWatch, expired: () => boolean): Promise<SettleResult> {
  const startedAt = performance.now();
  const replyBy = startedAt + SETTLE_TIMEOUT_MS + SETTLE_REPLY_GRACE_MS;
  for (let pass = 0; ; pass++) {
    if (pass > 0) {
      stopIfFramesChanged(watch);
    }
    const remaining = Math.max(0, SETTLE_TIMEOUT_MS - (performance.now() - startedAt));
    const reported = await checkSettled(page, watch, expired, remaining, replyBy);
    // A reply handled once the reply limit has been reached, before the
    // overdue timer has run, is late all the same.
    replyTimeLeft(replyBy, watch);
    const settle: SettleResult = {
      pending: reported.reduce((total, result) => total + reportedCount(result.pending), 0),
      loadingStyleSheets: reported.reduce((total, result) => total + reportedCount(result.loadingStyleSheets), 0),
      timedOut: reported.some(
        (result) => result.timedOut !== false || result.pending !== 0 || result.loadingStyleSheets !== 0
      ),
      waited: reported.some((result) => result.waited !== false),
    };
    if (settle.timedOut || !settle.waited) {
      return settle;
    }
    if (remaining === 0) {
      return { ...settle, timedOut: true };
    }
  }
}

/**
 * Runs one settle check in the main document and, in parallel so that all
 * share the time left, in every child frame showing a document: axe scans
 * those frames too. Each check ends its own wait in time, unless its
 * document's timers never run; the step stops waiting for the replies at
 * `replyBy` (monotonic clock), shared by every round, and fails as unable to
 * check the page. No check is sent once the 45 s limit or that reply limit
 * has been reached; the reply limit is judged by the same clock reading that
 * sets the timer.
 */
async function checkSettled(
  page: Page,
  watch: FrameWatch,
  expired: () => boolean,
  timeoutMs: number,
  replyBy: number
): Promise<Partial<SettleResult>[]> {
  stopIfExpired(expired);
  const replyIn = replyTimeLeft(replyBy, watch);
  let timer: NodeJS.Timeout | undefined;
  try {
    const replyLimit = new Promise<never>((_, reject) => {
      timer = setTimeout(() => reject(new Error(SETTLE_CHECK_FAILED_MESSAGE)), replyIn);
    });
    // Promise.race subscribes to the checks, so one abandoned here cannot
    // surface later as an unhandled rejection.
    const results: unknown[] = await Promise.race([
      Promise.all([
        page.evaluate(waitForSettledRendering, timeoutMs),
        ...childDocumentFrames(page).map((frame) => frame.evaluate(waitForSettledRendering, timeoutMs)),
      ]),
      replyLimit,
    ]);
    return results.map((result) => (result ?? {}) as Partial<SettleResult>);
  } catch {
    // A frame removed during the check makes its evaluation fail.
    throw new Error(watch.changed() ? NAVIGATED_MESSAGE : SETTLE_CHECK_FAILED_MESSAGE);
  } finally {
    clearTimeout(timer);
  }
}

/** A count reported by a page, kept only if it is a plausible count. */
function reportedCount(reported: unknown): number {
  return typeof reported === "number" && Number.isSafeInteger(reported) && reported > 0 ? reported : 0;
}

/**
 * Waits up to 10 s for every frame with a document to finish parsing it
 * (DOMContentLoaded): axe scans a frame's document as far as it has been
 * parsed and counts the frame as tested. Frames still waiting for their first
 * document fail later, in assertFramesLoaded.
 */
async function waitForFrameDocuments(page: Page, watch: FrameWatch): Promise<void> {
  try {
    await Promise.all(
      page
        .frames()
        .filter((frame) => frame.url() !== "")
        .map((frame) => frame.waitForLoadState("domcontentloaded", { timeout: FRAME_LOAD_TIMEOUT_MS }))
    );
  } catch {
    throw new Error(watch.changed() ? NAVIGATED_MESSAGE : FRAME_NOT_LOADED_MESSAGE);
  }
}

/**
 * Fails if a frame has not committed any document yet, or shows Chromium's
 * error page instead of its document (e.g. a blocked or unreachable frame).
 * axe scans the empty placeholder or the error page and counts the frame as
 * tested, although its content was never scanned.
 */
function assertFramesLoaded(page: Page): void {
  if (!page.frames().every(showsDocument)) {
    throw new Error(FRAME_NOT_LOADED_MESSAGE);
  }
}

/**
 * Fails before axe starts if a frame's content would be skipped or its
 * coverage could not be confirmed. axe scans only documents shown by iframe
 * and frame elements that it can reach: one shown by an object or embed
 * element, or by any element inside a closed shadow root, is skipped without
 * being reported as untested. And only on Chromium is a frame that
 * failed to load recognised (WebKit, for one, keeps a blocked frame's URL),
 * so on any other engine a page with a frame fails. A frame added later
 * fails the scan as a change.
 */
async function assertFramesScannable(page: Page, watch: FrameWatch, expired: () => boolean): Promise<void> {
  const childFrames = page.frames().filter((frame) => frame.parentFrame() !== null);
  if (childFrames.length === 0) {
    return;
  }
  if (browserEngine(page) !== FRAME_CHECKED_ENGINE) {
    throw new Error(FRAMES_UNCHECKED_ENGINE_MESSAGE);
  }
  let owners: unknown[];
  try {
    owners = await Promise.all(childFrames.map((frame) => frameOwnerName(frame, watch, expired)));
  } catch {
    throw new Error(watch.changed() ? NAVIGATED_MESSAGE : UNSCANNED_FRAME_MESSAGE);
  }
  // A change reported while the elements were read or released explains the
  // scan's failure better than an element axe skips.
  stopIfFramesChanged(watch);
  if (!owners.every((owner) => typeof owner === "string" && SCANNED_FRAME_OWNERS.has(owner))) {
    throw new Error(UNSCANNED_FRAME_MESSAGE);
  }
}

/**
 * The tag name of the element that shows the frame, read in its parent
 * document, or undefined when that element is inside a closed shadow root at
 * any depth: axe finds frames by searching documents and open shadow roots,
 * so it would never reach that frame. If the 45 s limit is reached, or a
 * frame change is reported, while the element is being looked up, it is not
 * read (it is still released).
 */
async function frameOwnerName(frame: Frame, watch: FrameWatch, expired: () => boolean): Promise<unknown> {
  const owner = await frame.frameElement();
  try {
    stopIfExpired(expired);
    stopIfFramesChanged(watch);
    return await owner.evaluate((element) => {
      if (!(element instanceof Element)) {
        return undefined;
      }
      for (let root = element.getRootNode(); root instanceof ShadowRoot; root = root.host.getRootNode()) {
        if (root.mode !== "open") {
          return undefined;
        }
      }
      return element.localName;
    });
  } finally {
    await owner.dispose();
  }
}

/** The page's browser engine, or undefined if Playwright does not report one. */
function browserEngine(page: Page): string | undefined {
  return page.context().browser()?.browserType().name();
}

/** Whether a frame has committed a document that is not Chromium's error page. */
function showsDocument(frame: Frame): boolean {
  const url = frame.url();
  return url !== "" && !url.startsWith(BROWSER_ERROR_PAGE_SCHEME);
}

/** The page's child frames (at any depth) that show a document. */
function childDocumentFrames(page: Page): Frame[] {
  return page.frames().filter((frame) => frame.parentFrame() !== null && showsDocument(frame));
}

/**
 * Fails if any frame changed since the scan began or the page closed. A
 * round trip to each document first delivers any frame event it sent before
 * its reply: Chromium reports a cross-site frame's navigations through that
 * frame's own connection, so the main document's reply alone would not. A
 * round trip that fails fails the scan: as the change, if a frame change or
 * close has been reported when the round trips fail, and otherwise as a page
 * or frame that could not be checked again (a renderer crash reports
 * neither, and a navigation can reject the round trip before its event
 * arrives). A close reported with a reply fails it too.
 */
async function assertFramesUnchanged(page: Page, watch: FrameWatch): Promise<void> {
  try {
    await Promise.all([
      page.evaluate(roundTrip),
      ...childDocumentFrames(page).map((frame) => frame.evaluate(roundTrip)),
    ]);
  } catch {
    throw new Error(watch.changed() ? NAVIGATED_MESSAGE : FINAL_CHECK_FAILED_MESSAGE);
  }
  stopIfFramesChanged(watch);
}

/** Runs in each document; only the completed round trip matters. */
function roundTrip(): boolean {
  return true;
}

/**
 * Runs in a document (the main one or a frame's). Waits (without finishing,
 * cancelling, restyling or loading anything) until its finite running or
 * paused animations have ended and its style sheets have loaded (whatever
 * their media, and including a link whose address, fragments aside, no longer
 * matches its style sheet's: a replacement it is loading, or a relative
 * address a client-side route change re-resolved, which never loads and so
 * fails as not settled), re-checking for any started meanwhile, within one
 * deadline, timed from when the document runs it (the step's reply limit
 * bounds the delay before that). Each time it waits, it also sets a timer to
 * check again on its own after at most 250 ms (a busy browser can run it
 * later), as what it waits for can stop being pending without an event (a
 * style sheet link removed while it loads fires none). A link it saw loading
 * stays pending until its own load or error event has run, as the page may
 * still act on that event (an async-CSS loader switches it to all media), so
 * a page that stops that event before it reaches the check's listener fails
 * as not settled. A check that resumes from a wait only at or after the
 * deadline does not settle, even if everything finished meanwhile; it
 * reports what is still pending (nothing, in that case).
 * It covers open shadow roots (closed ones are out of reach, for axe too).
 * Infinite animations and
 * scroll-driven ones (timed by the scroll position, not the clock) are
 * ignored. A link counts as loading until its style sheet is listed in its
 * root's style sheets, which Chromium does only once all its @imports have
 * loaded; other @imports are checked only in style sheets whose rules the
 * page can read (not e.g. cross-origin ones). Reports whether it had to wait,
 * so the caller can check the other documents again.
 */
async function waitForSettledRendering(timeoutMs: number): Promise<SettleResult> {
  const deadline = performance.now() + timeoutMs;
  // This runs in the page, so it cannot read the module's constants.
  const recheckMs = 250;
  // document.getAnimations() and document.styleSheets leave out shadow trees,
  // and axe scans open ones.
  const scopes = () => {
    const roots: (Document | ShadowRoot)[] = [document];
    for (let index = 0; index < roots.length; index++) {
      for (const element of Array.from(roots[index].querySelectorAll("*"))) {
        if (element.shadowRoot) {
          roots.push(element.shadowRoot);
        }
      }
    }
    return roots;
  };
  const pendingAnimations = (roots: (Document | ShadowRoot)[]) =>
    [...new Set(roots.flatMap((root) => root.getAnimations()))].filter((animation) => {
      if (animation.playState !== "running" && animation.playState !== "paused") {
        return false;
      }
      const endTime = animation.effect?.getComputedTiming().endTime;
      return typeof endTime === "number" && Number.isFinite(endTime);
    });
  // An @import still loading has no style sheet yet (a failed one gets an
  // empty sheet), and its owner element fires "load" only once it has.
  // Imports the browser never loads keep a null sheet too, so they are left
  // out: one whose supports() condition does not hold (e.g. Firefox), one
  // whose address does not parse (e.g. WebKit), and a circular one that
  // Chromium and WebKit skip: an absolute address that, fragments aside, is
  // the address first requested for the style sheet containing it or for
  // one above it. The browser compares those addresses too. An inline
  // sheet has none (the page's own address can change after its imports
  // started), and a relative import is resolved against its sheet's address
  // after any redirect, which the page cannot see: both keep holding the
  // scan.
  const withoutFragment = (address: string) => address.split("#")[0];
  const loadsImport = (rule: CSSImportRule, sheet: CSSStyleSheet, chain: readonly string[]) => {
    const condition = rule.supportsText;
    return (
      (condition === null || condition === undefined || CSS.supports(condition)) &&
      URL.canParse(rule.href, sheet.href ?? document.baseURI) &&
      !(URL.canParse(rule.href) && chain.includes(withoutFragment(new URL(rule.href).href)))
    );
  };
  const hasLoadingImport = (sheet: CSSStyleSheet, ancestors: readonly string[] = []): boolean => {
    let rules: CSSRuleList;
    try {
      rules = sheet.cssRules;
    } catch {
      return false;
    }
    const chain = sheet.href === null ? ancestors : [...ancestors, withoutFragment(sheet.href)];
    return Array.from(rules).some(
      (rule) =>
        rule instanceof CSSImportRule &&
        (rule.styleSheet === null ? loadsImport(rule, sheet, chain) : hasLoadingImport(rule.styleSheet, chain))
    );
  };
  // A linked style sheet still loading has no sheet yet. A failed one gets
  // an empty sheet, except in Chromium and WebKit after a failed integrity
  // check, and in Firefox and WebKit when a Content Security Policy blocks
  // it. Such a link cannot be told apart from one still loading, so it holds
  // the wait until the check fails as not settled. Links it never loads
  // (another type, or an address that does not parse) never get one, so
  // they are left out.
  // Link types match case-insensitively (rel="StyleSheet" loads too). Media
  // is not considered: async-CSS loaders start a sheet as media="print" and
  // switch it to "all" once it has loaded. An address is empty only when it
  // is ASCII whitespace alone, which is all browsers strip from it
  // (String.prototype.trim also strips others, such as a no-break space,
  // which the browser resolves to %C2%A0 and loads). The URL parser strips
  // the same ASCII whitespace, so the address is passed to it as it is.
  const asciiWhitespaceOnly = /^[\t\n\f\r ]*$/;
  const loadsStyleSheet = (link: HTMLLinkElement) => {
    const href = link.getAttribute("href") ?? "";
    const type = link.type.split(";")[0].trim().toLowerCase();
    return (
      Array.from(link.relList).some((token) => token.toLowerCase() === "stylesheet") &&
      !link.disabled &&
      !asciiWhitespaceOnly.test(href) &&
      (type === "" || type === "text/css") &&
      URL.canParse(href, link.baseURI)
    );
  };
  // A link whose href a script changed keeps its previous sheet until the new
  // one loads (Chromium and WebKit; Firefox has none meanwhile). A sheet keeps
  // the address first requested for it, even after a redirect, so a link
  // whose address (fragments aside) differs from its sheet's counts as
  // loading a replacement. That includes a path-relative href a client-side
  // route change resolved elsewhere without loading anything: nothing in the
  // page tells it apart from a script loading a replacement, so it holds the
  // scan until it fails as not settled.
  const loadsReplacement = (link: HTMLLinkElement, sheet: CSSStyleSheet) =>
    sheet.href !== null && withoutFragment(sheet.href) !== withoutFragment(link.href);
  // A link gets its style sheet before its load event, which the browser
  // dispatches as a separate task, and async-CSS loaders switch print media
  // to all only in that event's handler. A link this check saw loading (its
  // own style sheet or an @import) therefore stays pending, while it still
  // loads a style sheet, until its load or error event has reached the
  // check's listener; one the page removed is no longer found. A link whose
  // style sheet arrived before the check first looked cannot be told apart
  // from one whose event has run. Only links are held, as async-CSS loaders
  // use them: a <style> element's load handler is not waited for. If a
  // script gives a loaded link's style sheet an @import and that style sheet
  // already has rules, Chromium stops applying it, leaves it out of
  // styleSheets for good and fires no further load event, so such a link
  // fails as not settled, as a stopped event does.
  const awaitingEvent = new WeakSet<Element>();
  // Chromium (and WebKit) leaves a linked style sheet out of its root's
  // styleSheets until all its @imports have loaded, even ones in style
  // sheets whose rules the page cannot read (Firefox gives the link no sheet
  // until then), so a link whose sheet is not listed counts as loading.
  // Listed style sheets are checked for @imports still loading below.
  const loadingStyleSheets = (roots: (Document | ShadowRoot)[]) => {
    const loading = new Set<Element>();
    for (const root of roots) {
      const listed = new Set(Array.from(root.styleSheets));
      for (const link of Array.from(root.querySelectorAll("link"))) {
        // An SVG <link> also matches, but has no sheet property.
        const sheet: CSSStyleSheet | null | undefined = link.sheet;
        if (
          sheet !== undefined &&
          loadsStyleSheet(link) &&
          (sheet === null || !listed.has(sheet) || loadsReplacement(link, sheet) || awaitingEvent.has(link))
        ) {
          loading.add(link);
        }
      }
      for (const sheet of listed) {
        if (sheet.ownerNode instanceof Element && hasLoadingImport(sheet)) {
          loading.add(sheet.ownerNode);
        }
      }
    }
    for (const element of loading) {
      if (element instanceof HTMLLinkElement) {
        awaitingEvent.add(element);
      }
    }
    return [...loading];
  };
  const loaded = (element: Element) =>
    new Promise((resolve) => {
      const fired = () => {
        awaitingEvent.delete(element);
        resolve(undefined);
      };
      element.addEventListener("load", fired, { once: true });
      element.addEventListener("error", fired, { once: true });
    });

  let waited = false;
  for (;;) {
    const roots = scopes();
    const animations = pendingAnimations(roots);
    const styleSheets = loadingStyleSheets(roots);
    const settled = animations.length === 0 && styleSheets.length === 0;
    // Read before a settled state is accepted after a wait: a check that
    // resumes only at or after its deadline (e.g. in a busy browser) cannot
    // accept rendering that finished only by then. It reports what is still
    // pending (nothing, if all of it finished meanwhile).
    const remaining = deadline - performance.now();
    if (settled && (!waited || remaining > 0)) {
      return { pending: 0, loadingStyleSheets: 0, timedOut: false, waited };
    }
    if (remaining <= 0) {
      return { pending: animations.length, loadingStyleSheets: styleSheets.length, timedOut: true, waited: true };
    }
    waited = true;
    await Promise.race([
      Promise.all([Promise.allSettled(animations.map((animation) => animation.finished)), ...styleSheets.map(loaded)]),
      new Promise((resolve) => setTimeout(resolve, Math.min(remaining, recheckMs))),
    ]);
  }
}

/**
 * Reduces raw axe results to rule IDs, impacts and node counts.
 *
 * @param results - Raw `AxeResults` (treated as untrusted).
 * @returns The findings grouped as untested frames, errored rules, blocking
 *   and non-blocking violations and results needing manual review, each
 *   sorted by impact, then rule ID.
 * @throws Error with a fixed message when the results fail these shape
 *   checks (they detect specific malformed shapes, not every possible
 *   tampering): all four result groups are required; violations, passes and
 *   (unless the rule errored) incomplete results must list the nodes axe
 *   checked, each with its any/all/none check results (at least one check);
 *   no group lists a rule twice (a rule may appear in several groups);
 *   inapplicable results
 *   list no nodes, and no rule is both inapplicable and applied (rules are
 *   compared by their IDs as listed, so two different unrecognized rules are
 *   not taken for one); only
 *   incomplete results may carry an error (axe lists errored rules nowhere
 *   else); the engine version must be the installed axe-core's; every rule a
 *   default scan runs must be listed in at least one group; and a scan in
 *   which none of those rules applied (no violation, incomplete or pass of
 *   one) is not a clean scan, whatever other rules the results list.
 */
export function summarizeAxeResults(results: unknown): AccessibilityScanSummary {
  if (!isRecord(results) || !isRecord(results.testEngine)) {
    throw new Error(MALFORMED_MESSAGE);
  }
  const violations = toFindings(results.violations, "violations");
  const incomplete = toFindings(results.incomplete, "incomplete");
  const passes = toFindings(results.passes, "passes");
  // Inapplicable rules did not apply to the page; the group is only checked for shape.
  const inapplicable = toFindings(results.inapplicable, "inapplicable");
  const appliedRules = new Set([...violations, ...incomplete, ...passes].map((f) => f.listedId));
  const reported = new Set([...appliedRules, ...inapplicable.map((f) => f.listedId)]);
  if (
    results.testEngine.version !== INSTALLED_ENGINE_VERSION ||
    !DEFAULT_RULE_IDS.some((ruleId) => appliedRules.has(ruleId)) ||
    inapplicable.some((f) => appliedRules.has(f.listedId)) ||
    !DEFAULT_RULE_IDS.every((ruleId) => reported.has(ruleId))
  ) {
    throw new Error(MALFORMED_MESSAGE);
  }
  const ran = incomplete.filter((f) => !f.errored);
  const strip = (findings: ClassifiedFinding[]): AccessibilityFinding[] =>
    findings.map(({ ruleId, impact, count }) => ({ ruleId, impact, count }));

  return {
    engineVersion: INSTALLED_ENGINE_VERSION,
    untestedFrames: strip(ran.filter((f) => f.ruleId === FRAME_TESTED_RULE)),
    erroredRules: strip(incomplete.filter((f) => f.errored)),
    blocking: strip(violations.filter((f) => BLOCKING_IMPACTS.has(f.impact))),
    nonBlocking: strip(violations.filter((f) => !BLOCKING_IMPACTS.has(f.impact))),
    needsReview: strip(ran.filter((f) => f.ruleId !== FRAME_TESTED_RULE)),
  };
}

interface ClassifiedFinding extends AccessibilityFinding {
  /** axe caught an error while running the rule, so the rule did not run (incomplete only). */
  readonly errored: boolean;
  /** The rule ID as listed (untrusted): only compared, never reported. */
  readonly listedId: string;
}

function toFindings(items: unknown, group: ResultGroup): ClassifiedFinding[] {
  if (!Array.isArray(items)) {
    throw new Error(MALFORMED_MESSAGE);
  }
  // axe merges results by rule ID before grouping them, so it lists a rule at
  // most once in each group; compared by the ID as listed, before replacement.
  const listed = new Set<string>();
  return items
    .map((item: unknown): ClassifiedFinding => {
      if (
        !isRecord(item) ||
        typeof item.id !== "string" ||
        listed.has(item.id) ||
        !Array.isArray(item.nodes) ||
        !hasValidNodes(item.nodes, group, Boolean(item.error))
      ) {
        throw new Error(MALFORMED_MESSAGE);
      }
      listed.add(item.id);
      const errored = Boolean(item.error) || item.nodes.some(hasErrorCheck);
      // axe lists a rule that errored only under incomplete; an error marker
      // in any other group contradicts the group (e.g. an errored "pass").
      if (errored && group !== "incomplete") {
        throw new Error(MALFORMED_MESSAGE);
      }
      return {
        ruleId: KNOWN_RULE_IDS.has(item.id) ? item.id : UNRECOGNIZED_RULE,
        impact: toImpact(item.impact),
        count: item.nodes.length,
        errored,
        listedId: item.id,
      };
    })
    .sort(byImpactThenRule);
}

/**
 * axe lists a rule under violations, passes or incomplete only together with
 * the nodes it checked, each carrying its any/all/none check results (at
 * least one check, since every rule has checks); a rule that errored is
 * listed under incomplete and may have no nodes. Inapplicable rules list no
 * nodes.
 */
function hasValidNodes(nodes: unknown[], group: ResultGroup, errored: boolean): boolean {
  if (group === "inapplicable") {
    return nodes.length === 0;
  }
  const mayBeEmpty = group === "incomplete" && errored;
  return (nodes.length > 0 || mayBeEmpty) && nodes.every(isCheckedNode);
}

function isCheckedNode(node: unknown): boolean {
  if (!isRecord(node)) {
    return false;
  }
  let checkCount = 0;
  for (const checkGroup of CHECK_GROUPS) {
    const checks = node[checkGroup];
    if (
      !Array.isArray(checks) ||
      !checks.every((check: unknown) => isRecord(check) && typeof check.id === "string")
    ) {
      return false;
    }
    checkCount += checks.length;
  }
  return checkCount > 0;
}

/** axe marks rules that threw with an "error-occurred" check on their node. */
function hasErrorCheck(node: unknown): boolean {
  if (!isRecord(node)) {
    return false;
  }
  return CHECK_GROUPS.some((checkGroup) => {
    const checks = node[checkGroup];
    return (
      Array.isArray(checks) &&
      checks.some((check: unknown) => isRecord(check) && check.id === ERROR_OCCURRED_CHECK)
    );
  });
}

function byImpactThenRule(a: AccessibilityFinding, b: AccessibilityFinding): number {
  return (
    IMPACT_RANK[a.impact] - IMPACT_RANK[b.impact] ||
    (a.ruleId < b.ruleId ? -1 : a.ruleId > b.ruleId ? 1 : 0)
  );
}

function toImpact(value: unknown): AccessibilityImpact {
  return value === "critical" || value === "serious" || value === "moderate" || value === "minor"
    ? value
    : UNKNOWN_IMPACT;
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null;
}

/**
 * True when the summary must fail the step: blocking violations, untested
 * frames or rules the scanner could not run.
 *
 * @param summary - A summary from {@link summarizeAxeResults}.
 * @returns Whether the step must fail.
 */
export function hasBlockingFindings(summary: AccessibilityScanSummary): boolean {
  return (
    summary.blocking.length > 0 ||
    summary.untestedFrames.length > 0 ||
    summary.erroredRules.length > 0 ||
    (summary.knownMismatches?.length ?? 0) > 0
  );
}

/**
 * True when the summary has reported-only findings that still need attention.
 *
 * @param summary - A summary from {@link summarizeAxeResults}.
 * @returns Whether moderate or minor violations or results needing manual
 *   review were found.
 */
export function hasFindingsNeedingAttention(summary: AccessibilityScanSummary): boolean {
  return summary.nonBlocking.length > 0 || summary.needsReview.length > 0;
}

/**
 * Plain-text report of the summary, safe to attach and to print.
 *
 * @param summary - A summary from {@link summarizeAxeResults}.
 * @returns The report: the axe-core version, then each group's rule IDs,
 *   impacts and counts (or "none"), then a note that the scan does not
 *   establish WCAG conformance.
 */
export function formatAccessibilityScanReport(summary: AccessibilityScanSummary): string {
  const section = (title: string, findings: readonly AccessibilityFinding[]) =>
    findings.length === 0
      ? `${title}: none`
      : [
          `${title}:`,
          ...findings.map((f) => `  - ${f.ruleId} [${f.impact}] x${f.count}`),
        ].join("\n");

  return [
    `Automated accessibility scan (axe-core ${summary.engineVersion}, default rules)`,
    section("Untested frames (scan coverage failure)", summary.untestedFrames),
    section("Rules the scanner could not run (scan coverage failure)", summary.erroredRules),
    section("Blocking violations (serious, critical or unknown impact)", summary.blocking),
    section(
      "Non-blocking violations (moderate or minor; not failed by this step, may still be WCAG A/AA failures)",
      summary.nonBlocking
    ),
    section(
      "Needs manual review (incomplete results; unverified, not counted as passed)",
      summary.needsReview
    ),
    ...(summary.knownMismatches
      ? ["Known findings that changed (update the list):", ...summary.knownMismatches.map((line) => `  - ${line}`)]
      : []),
    DISCLAIMER,
  ].join("\n");
}
