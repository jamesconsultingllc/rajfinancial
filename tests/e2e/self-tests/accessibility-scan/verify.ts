// ============================================================================
// Verifier for the accessibility scan step self-test (AB#1199)
// ============================================================================
// Run with `npm run test:accessibility-scan-selftest` only: the script
// preloads bootstrap.js (load guard, remote-browser refusal, fixed TypeScript
// project) and this file refuses to run without it. It:
//   1. unit-checks the pure scan helpers (classification, fail-closed paths,
//      results that fail the shape checks, including a rule repeated in one
//      result group and a genuine result with a whole rule removed, moved to
//      inapplicable, also listed as inapplicable or repeated in its own group,
//      or a node's checks removed, a result in which no rule a default scan
//      runs applied (even if a rule axe does not run by default, or an
//      unrecognized one, did), and rule IDs compared as listed, so two
//      different unrecognized rules are not taken for one,
//      sanitized errors, settle check results other than an explicit
//      "settled" with both counts exactly 0, settle checks repeated until
//      none reports a wait, 10 s together to wait for rendering, measured
//      on a monotonic clock when each check is sent (one claiming a wait
//      with no time left fails),
//      settle checks with no reply 12 s after the first started, the 10 s
//      plus 2 s that every reply and every check started later share (one
//      limit for every round, also when the reply is handled before its
//      timer runs, and no further check sent once a limit passed after a
//      reply), a change or close already reported stopping the next phase
//      (and reported instead of an object element axe skips), the frame
//      wait's settings and share of the 45 s limit, that a wait failing once
//      that limit is reached reports it, that a scan returning after that
//      limit starts nothing more on the page, and that a phase or the results
//      check ending at or after that limit fails even before its timer has
//      run, with neither the frame document check nor the results check
//      started after a late phase, and any failure handled then (an axe run,
//      final round trip, frame document check, results check or a read that
//      finds an object element, or a change reported then) reporting the
//      limit, while a final round trip to the page or a frame that fails
//      just before it reports a page or frame that could not be checked
//      again, or the change if one was reported when it failed, never with
//      the frame's error);
//   2. shows, against a test-owned loopback server only, that the isolated
//      launch refuses 127.0.0.1 and localhost navigations that routing
//      demonstrably continued (host resolver failure), while the same launch
//      with 127.0.0.1 exempted reaches it (two denials and a control, not a
//      general network guarantee); and, on in-memory synthetic pages, that a
//      navigation of the page or of a frame (another document or a
//      same-document route change), a frame added or removed, a frame replaced
//      by a failing document, added without ever loading or removed after axe
//      collected the frames' results (and a cross-site frame in its own
//      process changing its address then, which Chromium reports on that
//      frame's own connection, so it can arrive after the page's reply), or a
//      closed page or a same-document route change during the scan (also one
//      reported only with the reply to the round trip after the scan) fails
//      the scan (and that axe never starts once such a change was reported
//      during the frame wait or the settle check, while a document navigation
//      during the scan is reported as one, not as a scanner error), that a
//      renderer crash once axe has returned, which Playwright reports with no
//      frame event or close, fails it as a page that could not be checked
//      again, not as a change, that a frame still loading its document (or a
//      far-off lazy frame) when the scan ends fails it, that a frame left on
//      Chromium's error page
//      fails it (a page served in its place is scanned as a document), that
//      a page with a frame fails when the page reports another engine or
//      none (simulated on Chromium) before axe starts while a page without
//      frames is scanned, that a document shown through object or embed
//      (which axe skips), an SVG through object included, fails before axe
//      starts while the same document in
//      an iframe is scanned, that an iframe inside a closed shadow root at
//      any depth fails before axe starts while one inside open roots is
//      scanned (a frame whose element cannot be read fails too,
//      as a change if it was removed), that a frame still parsing its document is
//      scanned only once parsed, one that never finishes in time fails it and
//      one removed during that wait fails it as a change, that an iframe with
//      an empty sandbox is reported as untested and, while it holds an
//      animation, fails at the 12 s reply limit before axe starts, that an
//      axe asset preload failure keeps the other results and sends autoplay media it
//      could not read to manual review, and that the settle wait scans the
//      end state of an animation its settle check saw running, in the page,
//      in an open shadow root and in a frame, and the page once a linked
//      (any-case link type, type parameter, open shadow root, one loaded as
//      print and switched to all media once loaded, one whose address is a
//      no-break space alone, which the browser loads, one whose absolute or
//      relative address a script replaced, including with the end of its
//      previous address) or imported style sheet (also once a script gave the
//      page the import's address, or imported by a linked cross-origin style
//      sheet whose rules the page cannot read)
//      it saw loading has applied, including one a frame starts
//      loading after its first check while another document still waits
//      (held, then released by the test, without wall-clock timing), while a
//      frame removed during that check fails it as a change; a check whose
//      waited-for link a script removed while its style sheet was still held
//      (no load or error event fires) looks again on its own after 250 ms and
//      settles with time left, well before the step's reply limit, although
//      given a budget past that limit; a check whose waited-for print-media
//      link (to the style sheet, or to one importing it, whose own style
//      sheet Chromium leaves out of document.styleSheets until its imports
//      load) got its style sheet while the page stopped the link's load event
//      at the document looks again after 250 ms, keeps waiting until the page
//      dispatches a new load event on the link, and then scans the style sheet
//      the link's handler switched to all media; a check whose waited-for link
//      got its style sheet and imports but whose load event never reaches it
//      (the page stops it for good, or a script adds an @import to its style
//      sheet, which has a rule, once the link has loaded) looks again, keeps
//      waiting and fails as not settled once the page's clock is moved past
//      its deadline;
//      a check that resumes from its wait
//      only at its deadline (on a page clock moved as the style sheet loads,
//      with the page's timers held until then) fails as not settled although
//      the style sheet loaded meanwhile (counting nothing pending; one
//      resuming 1 ms before does not, nor does a later check, sent with no
//      time left, that finds nothing pending); style sheets
//      still loading for media the page does not match hold it until it fails
//      as not settled (media is not considered), as do links whose relative
//      address a client-side route change re-resolved (they cannot be told
//      apart from replaced ones), circular @imports by relative address
//      and a link that a failed integrity check left without a style sheet
//      (the page cannot tell it apart from one still loading), and style
//      sheets that failed (one whose request fails while the check waits for
//      it included)
//      or are never loaded (including links whose address is empty once its
//      ASCII whitespace is stripped, and @imports left without a style sheet,
//      circular ones by absolute address among them),
//      and links whose address differs from their style sheet's only by a
//      fragment, do not hold it, nor does a scroll-driven animation (its
//      content is scanned as the scroll position leaves it). Every browser it
//      launches must report the flags it was given within 10 s (one that does
//      not is refused once closed; closing itself has no limit), the
//      cross-site test's target listing has the same 10 s limit, a request
//      the test holds must be made within 30 s so a missing one cannot hang
//      the verifier, and a direct axe control scan that has not returned in
//      45 s closes its browser and fails. The 10 s and 45 s limits are also
//      checked on a monotonic clock when the wait resumes, so a wait that
//      resumes at or after its limit fails too, even before the timer runs;
//   3. dry-runs the self-test config and confirms the exact scenario list
//      before any browser starts, then runs it in a child Cucumber process
//      (synthetic pages, Chromium, deny-by-default network, allowlisted environment
//      without credentials) and asserts that the run and every hook
//      completed (the After hook also confirms that routing, not the host
//      resolver, denied each counted request; WebSockets are only counted as
//      routed and closed), every scenario's outcome and report, how many requests and
//      WebSockets the isolation blocked (a step waits, 10 s at most on a
//      monotonic clock read before each check, until the outbound page's
//      attempts were refused, before the scan and teardown; the wait itself
//      is unit-checked), that
//      Playwright's service worker block is in place, that each failing scan
//      step records exactly its approved error message with no stack frames,
//      that each scenario's own context closed, that Cucumber printed nothing
//      to stdout (the dry run prints nothing at all), and the absence of page
//      content, URLs,
//      selectors and the checkout, home and temp directories in all output;
//   4. checks discovery offline, without loading the suite's support code:
//      effective source discovery (Cucumber's own path resolver, with the
//      default profile's configured feature paths and with its fallback
//      glob, lists the suite's features and the step module and no
//      self-test file before any filter; a non-executing default-profile
//      source load has no parse errors and plans no self-test scenario), and
//      isolated registration (the step module alone registers the step
//      exactly once and no hooks). It is not a run of the default suite.
//      It also checks that the load guard refuses the suite's support code
//      and the .env loader before they run (also through linked directories,
//      folders or files linked from inside support/, a linked dotenv
//      install, and differently cased paths on a disk that ignores case),
//      that the verifier itself runs
//      behind it with its own TypeScript project, that the self-test config
//      and bootstrap refuse to publish reports or use a remote browser, and
//      that the bootstrap refuses Playwright's debugging settings and any
//      TS_NODE_* setting other than TS_NODE_PROJECT.
// Failure messages never repeat child output that carries a planted marker,
// and show the checkout, home and temp directories only as placeholders; a
// browser that cannot launch is reported by a fixed message, and a child that
// cannot start or finish, or a report it did not write, by its error code
// alone. A failing test still shows the error that failed it and node:test's
// own stack frames, which name the checkout; a Playwright error after the
// browser launched can include the browser's own log, which names its install
// folder and temporary profile.
// ============================================================================

import { test } from "node:test";
import assert from "node:assert/strict";
import { spawnSync, SpawnSyncReturns } from "node:child_process";
import { randomUUID } from "node:crypto";
import * as fs from "node:fs";
import * as http from "node:http";
import type { AddressInfo } from "node:net";
import * as os from "node:os";
import * as path from "node:path";
import { pathToFileURL } from "node:url";
import { AxeBuilder } from "@axe-core/playwright";
import type { Browser, Frame, Page, Route } from "playwright";
import {
  ACCESSIBILITY_SCAN_STEP_TEXT,
  formatAccessibilityScanReport,
  hasBlockingFindings,
  runAccessibilityScan,
  summarizeAxeResults,
} from "../../support/helpers/accessibility-scan";
import {
  BROWSER_NOT_LAUNCHED_MESSAGE,
  checkReportedFlags,
  FLAG_CHECK_LIMIT_MS,
  FLAGS_NOT_REPORTED_MESSAGE,
  ISOLATED_CHROMIUM_ARGS,
  launchChromiumReportingFlags,
  pollWithinLimit,
  withinLimit,
} from "./browser-isolation";
import { CANARY_ID, CANARY_TEXT, CANARY_VALUES, FIXTURE_ORIGIN, FIXTURES } from "./fixtures";

// ── Shared setup ────────────────────────────────────────────────────────────

const E2E_ROOT = path.resolve(__dirname, "../..");
const CHECKOUT_ROOT = path.resolve(E2E_ROOT, "../..");
const SELFTEST_CONFIG = "self-tests/accessibility-scan/cucumber.config.js";
const SELFTEST_FEATURE = "self-tests/accessibility-scan/accessibility-scan.feature";
const SELFTEST_SUPPORT = "self-tests/accessibility-scan/support.ts";
const LOAD_GUARD = "self-tests/accessibility-scan/load-guard.js";
const BOOTSTRAP = "self-tests/accessibility-scan/bootstrap.js";
const STEP_MODULE = "step-definitions/accessibility-scan.steps.ts";
const HELPER_MODULE = "support/helpers/accessibility-scan.ts";
const REPORT_ENV = "ACCESSIBILITY_SCAN_SELFTEST_REPORT";
const STEP_TEXT_ENV = "ACCESSIBILITY_SCAN_STEP_TEXT";
const DISCOVERY_MODE_ENV = "ACCESSIBILITY_SCAN_DISCOVERY_MODE";
const NODE_FLAGS = ["--no-experimental-strip-types"];
const CHILD_TIMEOUT_MS = 240_000;
const CHILD_NOT_FINISHED = "A child process did not start or finish";
const JSON_REPORT = "Cucumber JSON report";
const MESSAGE_STREAM = "Cucumber message stream";
const REPORT_NOT_WRITTEN = "was not written";
const LINKING_TREE = "Linking the guard test's synthetic tree";
const REMOVING_TREE = "Removing the guard test's synthetic tree";
// A system error also names the files, executable and arguments involved
// (absolute paths), so only a code of this shape is reported.
const SYSTEM_ERROR_CODE = /^E[A-Z0-9]{1,30}$/;

/** The error's system error code if it has the expected shape; never a path. */
function systemErrorCode(error: unknown): string {
  const code = (error as NodeJS.ErrnoException | undefined)?.code;
  return typeof code === "string" && SYSTEM_ERROR_CODE.test(code) ? code : "unrecognized error";
}

/**
 * Runs a file system step of a test's own setup or cleanup. Node's message
 * for a failure names the temp paths, so it is reported by its code alone.
 */
function onDisk<T>(what: string, step: () => T): T {
  try {
    return step();
  } catch (error) {
    throw new Error(`${what} failed (${systemErrorCode(error)}).`);
  }
}
const CHILD_ENV_ALLOWLIST = new Set([
  "PATH",
  "PATHEXT",
  "SYSTEMROOT",
  "SYSTEMDRIVE",
  "WINDIR",
  "COMSPEC",
  "TEMP",
  "TMP",
  "TMPDIR",
  "HOME",
  "USERPROFILE",
  "LOCALAPPDATA",
  "APPDATA",
  "PLAYWRIGHT_BROWSERS_PATH",
  "XDG_CACHE_HOME",
  "XDG_RUNTIME_DIR",
  "DISPLAY",
  "WAYLAND_DISPLAY",
]);

const ENGINE_VERSION: string = JSON.parse(
  fs.readFileSync(
    require.resolve("axe-core/package.json", {
      paths: [path.dirname(require.resolve("@axe-core/playwright"))],
    }),
    "utf8"
  )
).version;

/** The installed axe-core's rule catalog. */
const AXE_RULES: readonly { ruleId: string; enabled: boolean }[] = (
  require(
    require.resolve("axe-core", { paths: [path.dirname(require.resolve("@axe-core/playwright"))] })
  ) as { getRules(): { ruleId: string; enabled: boolean }[] }
).getRules();

/** Rules the installed axe-core runs by default (those enabled in its catalog). */
const DEFAULT_RULE_IDS: readonly string[] = AXE_RULES.filter((rule) => rule.enabled).map((rule) => rule.ruleId);

/** A rule the installed axe-core defines but does not run by default ("" if it has none). */
const NON_DEFAULT_RULE_ID: string = AXE_RULES.find((rule) => !rule.enabled)?.ruleId ?? "";

const HEADER_PREFIX = "Automated accessibility scan (axe-core ";
const HEADER_SUFFIX = ", default rules)";
const DISCLAIMER =
  "An automated scan does not establish WCAG conformance, and it skips frames hidden from assistive technology, content inside closed shadow roots and plugin content such as PDFs; manual and keyboard checks are still required.";
const FAILURE_PREFIX =
  "Automated accessibility scan failed: serious or critical violations, untested frames or rules the scanner could not run were found.";
const ATTENTION_PREFIX =
  "Automated accessibility scan passed, but it reported findings that still need attention (not failed by this step):";
const SCANNER_ERROR =
  "Automated accessibility scan could not complete (scanner error); no results were produced, so the step fails instead of passing.";
const SETTLE_CHECK_FAILED =
  "Automated accessibility scan did not run: the page could not be checked for running animations or loading style sheets (it may have closed or navigated), so the step fails instead of passing.";
const CLOSED_PAGE =
  "Automated accessibility scan could not run: the page is closed or missing.";
const NOT_SETTLED_PREFIX =
  "Automated accessibility scan did not run: the page did not settle within 10 s";
const MALFORMED =
  "Automated accessibility scan returned results in an unexpected shape, so the step fails instead of passing.";
const SCAN_TIMEOUT =
  "Automated accessibility scan could not complete within 45 s; no results were produced, so the step fails instead of passing.";
const NAVIGATED =
  "Automated accessibility scan failed: the page closed, or the page or one of its frames navigated (to another document, route or history entry) or a frame was added or removed, during the scan, so its results do not describe the page state being checked.";
const FINAL_CHECK_FAILED =
  "Automated accessibility scan failed: the page or one of its frames could not be checked again after the scan (for example, it crashed or had started to navigate), so the results may not describe the page state being checked.";
const FRAME_NOT_LOADED =
  "Automated accessibility scan failed: a frame had not finished loading its document, or showed the browser's error page instead, so its content could not be fully scanned.";
const FRAMES_UNCHECKED_ENGINE =
  "Automated accessibility scan failed: the page has frames, and only on Chromium can the step tell whether each frame loaded its document, so it fails instead of passing on this browser.";
const UNSCANNED_FRAME =
  "Automated accessibility scan failed: the page shows a document through an element the scanner skips (it scans only iframe and frame elements outside closed shadow roots, not e.g. object or embed), so that content would not be scanned.";
const LOAD_GUARD_REFUSAL =
  "The accessibility scan self-test refused to load the suite's support code or the .env loader.";
const SCAN_TIMEOUT_MS = 45_000;
// The helper's 10 s settle limit plus its 2 s reply grace, from the first check.
const SETTLE_REPLY_LIMIT_MS = 12_000;
const HOST_RESOLVER_FLAG = "--host-resolver-rules=";

const LEAK_MARKERS = [
  ...CANARY_VALUES,
  new URL(FIXTURE_ORIGIN).hostname,
  "https://",
  "http://",
  "<img",
  "<button",
  "<input",
  "<iframe",
  "<p",
  "data-canary",
  "data-account",
  "#canary",
  "page.evaluate",
  "Target page",
  "Call log",
  "error-handling.md",
  "dequeuniversity",
];

// Failure messages name the output and the marker's position in this list,
// never the marker or the output itself, so a leak is not repeated here.
function assertNoLeaks(text: string, where: string): void {
  LEAK_MARKERS.forEach((marker, index) => {
    assert.ok(!text.includes(marker), `${where} contains planted leak marker #${index}`);
  });
}

/**
 * Checks a rejection for one of the step's fixed messages. The leak checks
 * run first and the cause is checked as a boolean, so a failing check never
 * prints the raw error; only then is the exact message compared.
 */
const isFixedError =
  (expected: string, what: string) =>
  (error: Error): boolean => {
    assertNoLeaks(error.message, `error message (${what})`);
    assertNoLeaks(String(error.stack), `error stack (${what})`);
    assert.equal((error as Error & { cause?: unknown }).cause === undefined, true, `no cause (${what})`);
    assert.equal(error.message, expected, what);
    return true;
  };

/**
 * The checkout, home and temp directories (which can name the user) as they
 * can appear in child output: as given and resolved (also through 8.3 short
 * names on Windows), with either slash, JSON-escaped and as a file URL,
 * matched in any letter case. Longest first, so no form is left
 * half-replaced and a checkout inside the home directory shows as itself.
 */
const HOME_PLACEHOLDER = "<home>";
const TEMP_PLACEHOLDER = "<tmp>";
const CHECKOUT_PLACEHOLDER = "<checkout>";
const pathForms = (given: string): string[] => {
  const values = new Set([given]);
  for (const resolve of [fs.realpathSync, fs.realpathSync.native]) {
    try {
      values.add(resolve(given));
    } catch {
      // Not resolvable: the given form is still replaced.
    }
  }
  // A filesystem root (e.g. a checkout at a drive root) names no one and
  // would match every path on it.
  return [...values]
    .filter((value) => path.parse(value).root !== value)
    .flatMap((value) => {
      const forward = value.split(path.sep).join("/");
      return [pathToFileURL(value).href, value, forward, JSON.stringify(value).slice(1, -1)];
    });
};
/** Every form of the temp, checkout and home directories with its placeholder, longest first. */
function privatePathForms(directories: { temp: string; checkout: string; home: string }): [string, string][] {
  const forms = new Map<string, string>();
  // Temp first: a form it shares with the home directory (e.g. a temp
  // directory set to the home directory) keeps the temp placeholder.
  for (const form of pathForms(directories.temp)) {
    forms.set(form, TEMP_PLACEHOLDER);
  }
  // A form shared with an earlier directory keeps its placeholder; nesting is
  // handled by replacing the longest forms first.
  const others: [string, string][] = [
    [directories.checkout, CHECKOUT_PLACEHOLDER],
    [directories.home, HOME_PLACEHOLDER],
  ];
  for (const [directory, placeholder] of others) {
    for (const form of pathForms(directory)) {
      if (!forms.has(form)) {
        forms.set(form, placeholder);
      }
    }
  }
  return [...forms]
    .filter(([form]) => form.length > 1)
    .sort(([a], [b]) => b.length - a.length);
}
const PRIVATE_PATH_FORMS = privatePathForms({ temp: os.tmpdir(), checkout: CHECKOUT_ROOT, home: os.homedir() });

/** The text with every form of the checkout, home and temp directories replaced. */
function withoutLocalPaths(text: string, forms: readonly [string, string][] = PRIVATE_PATH_FORMS): string {
  return forms.reduce(
    (result, [form, placeholder]) =>
      result.replace(new RegExp(form.replace(/[.*+?^${}()|[\]\\]/g, "\\$&"), "gi"), placeholder),
    text
  );
}

/**
 * Child output for a failure message: withheld if it carries a leak marker,
 * otherwise without the checkout, home and temp directories.
 */
function shown(text: string): string {
  return LEAK_MARKERS.some((marker) => text.includes(marker))
    ? "[output withheld: it contains a planted leak marker]"
    : withoutLocalPaths(text);
}

/**
 * Every form of the checkout, home and temp directories, which Cucumber would
 * show through a failed step's stack frames.
 */
const LOCAL_PATH_FORMS = [
  ...new Set([...pathForms(E2E_ROOT), ...PRIVATE_PATH_FORMS.map(([form]) => form)].map((form) => form.toLowerCase())),
].filter((form) => form.length > 1);

// Names the form's position only, so the path is not repeated here.
function assertNoLocalPaths(text: string, where: string): void {
  const lower = text.toLowerCase();
  LOCAL_PATH_FORMS.forEach((form, index) => {
    assert.ok(!lower.includes(form), `${where} contains local path form #${index}`);
  });
}

function report(sections: {
  untested?: string[];
  errored?: string[];
  blocking?: string[];
  nonBlocking?: string[];
  review?: string[];
}): string {
  const section = (title: string, lines: string[] = []) =>
    lines.length === 0
      ? `${title}: none`
      : [`${title}:`, ...lines.map((line) => `  - ${line}`)].join("\n");
  return [
    `${HEADER_PREFIX}${ENGINE_VERSION}${HEADER_SUFFIX}`,
    section("Untested frames (scan coverage failure)", sections.untested),
    section("Rules the scanner could not run (scan coverage failure)", sections.errored),
    section("Blocking violations (serious, critical or unknown impact)", sections.blocking),
    section(
      "Non-blocking violations (moderate or minor; not failed by this step, may still be WCAG A/AA failures)",
      sections.nonBlocking
    ),
    section(
      "Needs manual review (incomplete results; unverified, not counted as passed)",
      sections.review
    ),
    DISCLAIMER,
  ].join("\n");
}

/** Child environment: allowlisted system variables only, never credentials. */
function childEnvironment(extra: Record<string, string>): NodeJS.ProcessEnv {
  const env: NodeJS.ProcessEnv = {};
  for (const [key, value] of Object.entries(process.env)) {
    if (CHILD_ENV_ALLOWLIST.has(key.toUpperCase())) env[key] = value;
  }
  return { ...env, NO_COLOR: "1", ...extra };
}

// Playwright launches on a remote grid when these are set in the launching
// process; bootstrap.js refuses them before this file loads.
const REMOTE_BROWSER_ENV = [
  "SELENIUM_REMOTE_URL",
  "SELENIUM_REMOTE_HEADERS",
  "SELENIUM_REMOTE_CAPABILITIES",
];
// Playwright's debugging settings, also as npm config (`npm run` exports it);
// bootstrap.js refuses them too, because the verifier scans pages in its own
// process.
const PLAYWRIGHT_DEBUG_ENV = ["DEBUG", "DEBUG_FILE", "PWDEBUG", "npm_config_pwdebug", "npm_package_config_pwdebug"];
// A sample of ts-node's settings that bootstrap.js refuses (every TS_NODE_*
// name but TS_NODE_PROJECT, in any letter case). The made-up mixed-case name
// is refused only by that prefix rule, not by a list of known settings.
const TS_NODE_REFUSED_ENV = ["TS_NODE_DEBUG", "TS_NODE_LOG_ERROR", "ts_node_transpile_only", "Ts_Node_Synthetic_Setting"];
// The verifier launches browsers and loads the scan helper itself, so it
// runs only behind bootstrap.js (the npm script preloads it).
const { isLoadGuardInstalled } = require("./load-guard") as {
  isLoadGuardInstalled(e2eRoot: string): boolean;
};
if (!isLoadGuardInstalled(E2E_ROOT)) {
  throw new Error(
    "Run the accessibility scan self-test with npm run test:accessibility-scan-selftest, which installs its load guard first."
  );
}

/**
 * Launches Chromium locally with the given flags and an allowlisted
 * environment; fails unless the running browser reports every flag.
 */
function launchLocalChromium(args: readonly string[]): Promise<Browser> {
  return launchChromiumReportingFlags(args, { env: childEnvironment({}) }).then(({ browser }) => browser);
}

type AxeScanResults = Awaited<ReturnType<AxeBuilder["analyze"]>>;

const DIRECT_SCAN_LIMIT_MS = 45_000;
const DIRECT_SCAN_TIMED_OUT = "A direct axe control scan did not return in time, so its browser was closed.";

/**
 * Runs a direct axe scan for a control. It runs outside the step, so without
 * the step's time limit. It uses `withinLimit`: once the limit is reached, by
 * the timer or by the monotonic clock read when the wait resumes, the browser
 * is closed (a scan still waiting on the page then rejects), and once the
 * close attempt has finished or failed, the scan fails with a fixed message.
 * The close has no limit of its own, and a failed close is not reported. A
 * scan's own error in time is returned unchanged, with the browser left open.
 */
async function analyzeWithin(
  browser: Browser,
  page: Page,
  limitMs = DIRECT_SCAN_LIMIT_MS,
  analyze: () => Promise<AxeScanResults> = () => new AxeBuilder({ page }).analyze()
): Promise<AxeScanResults> {
  return withinLimit(analyze, limitMs, DIRECT_SCAN_TIMED_OUT, () => browser.close().catch(() => undefined));
}

function runNode(
  args: string[],
  extraEnv: Record<string, string>,
  cwd: string = E2E_ROOT
): SpawnSyncReturns<string> {
  const child = spawnSync(process.execPath, [...NODE_FLAGS, ...args], {
    cwd,
    env: childEnvironment(extraEnv),
    encoding: "utf8",
    timeout: CHILD_TIMEOUT_MS,
    windowsHide: true,
  });
  if (child.error !== undefined) {
    throw new Error(`${CHILD_NOT_FINISHED} (${systemErrorCode(child.error)}).`);
  }
  return child;
}

/** Parses child output; the failure message never repeats the content. */
function parseChildJson(text: string, what: string): unknown {
  try {
    return JSON.parse(text);
  } catch {
    throw new Error(`${what} is not valid JSON (content withheld).`);
  }
}

const CUCUMBER_BIN = path.join(
  path.dirname(require.resolve("@cucumber/cucumber/package.json")),
  "bin",
  "cucumber.js"
);

interface JsonStep {
  keyword: string;
  name: string;
  hidden?: boolean;
  result: { status: string; error_message?: string };
  embeddings?: { data: string; mime_type: string }[];
}
interface JsonScenario {
  name: string;
  steps: JsonStep[];
}
interface JsonFeature {
  uri: string;
  elements: JsonScenario[];
}

interface RunMessages {
  testRunFinished: { success: boolean; exception?: unknown }[];
  testCasesStarted: number;
  testCasesFinished: { willBeRetried: boolean }[];
  /** The structured error of every failed step, as the message stream records it. */
  failedSteps: { message?: string; stackTrace?: string }[];
}

interface MessageEnvelope {
  testRunFinished?: RunMessages["testRunFinished"][number];
  testCaseStarted?: unknown;
  testCaseFinished?: RunMessages["testCasesFinished"][number];
  testStepFinished?: {
    testStepResult: { status: string; exception?: RunMessages["failedSteps"][number] };
  };
}

function runSelfTest(
  tempDir: string,
  extraArgs: string[]
): {
  child: SpawnSyncReturns<string>;
  features: JsonFeature[];
  rawReport: string;
  rawMessages: string;
  messages: RunMessages;
} {
  const reportPath = path.join(tempDir, `report-${extraArgs.length}.json`);
  const child = runNode([CUCUMBER_BIN, "--config", SELFTEST_CONFIG, ...extraArgs], {
    [REPORT_ENV]: reportPath,
  });
  // Cucumber can exit before writing them (e.g. on a configuration error).
  const readReport = (file: string, what: string): string => {
    try {
      return fs.readFileSync(file, "utf8");
    } catch (error) {
      throw new Error(
        `${what} ${REPORT_NOT_WRITTEN} (${systemErrorCode(error)}; Cucumber exited with status ${child.status}).`
      );
    }
  };
  const rawReport = readReport(reportPath, JSON_REPORT);
  const rawMessages = readReport(`${reportPath}.ndjson`, MESSAGE_STREAM);
  const messages: RunMessages = { testRunFinished: [], testCasesStarted: 0, testCasesFinished: [], failedSteps: [] };
  for (const line of rawMessages.split(/\r?\n/).filter((l) => l.trim() !== "")) {
    const envelope = parseChildJson(line, `${MESSAGE_STREAM} line`) as MessageEnvelope;
    if (envelope.testRunFinished) messages.testRunFinished.push(envelope.testRunFinished);
    if (envelope.testCaseStarted) messages.testCasesStarted += 1;
    if (envelope.testCaseFinished) messages.testCasesFinished.push(envelope.testCaseFinished);
    const stepResult = envelope.testStepFinished?.testStepResult;
    if (stepResult?.status === "FAILED") messages.failedSteps.push(stepResult.exception ?? {});
  }
  return {
    child,
    features: parseChildJson(rawReport, JSON_REPORT) as JsonFeature[],
    rawReport,
    rawMessages,
    messages,
  };
}

function decode(step: JsonStep): string[] {
  return (step.embeddings ?? []).map((embedding) =>
    Buffer.from(embedding.data, "base64").toString("utf8")
  );
}

// ── 1. Pure helpers ─────────────────────────────────────────────────────────

/**
 * The rule a stand-in result reports as passed unless a test overrides the
 * passes; cases listing every other rule as inapplicable leave it out.
 */
const DEFAULT_PASSING_RULE = "document-title";

/** An impact the step reports but does not fail on. */
const NON_BLOCKING_IMPACT = "moderate";

/**
 * The label the report shows for a rule ID outside axe-core's catalog. It is
 * kept apart from the helper's own constant, so a changed label fails here.
 */
const UNRECOGNIZED_RULE_LABEL = "unrecognized-rule";

const node = (extra: Record<string, unknown> = {}) => ({
  html: '<img src="x" data-canary="CANARY-TEXT-7f3a">',
  target: ["#canary-id-91b2"],
  failureSummary: "Fix: CANARY-VALUE-3c1d",
  any: [{ id: "synthetic-check" }],
  all: [],
  none: [],
  ...extra,
});

/** Every default rule, listed as inapplicable (axe lists every rule it ran). */
const allRulesInapplicable = (except: readonly string[] = []) =>
  DEFAULT_RULE_IDS.filter((id) => !except.includes(id)).map((id) => ({ id, impact: null, nodes: [] }));

const ruleIds = (items: unknown): string[] =>
  Array.isArray(items) ? items.map((item: { id?: unknown }) => String(item?.id)) : [];

/**
 * A complete axe result envelope; each test overrides only what it needs.
 * Unless given, inapplicable lists every other default rule, as axe does.
 */
const axeResults = (overrides: Record<string, unknown> = {}) => {
  const base: Record<string, unknown> = {
    testEngine: { name: "axe-core", version: ENGINE_VERSION },
    violations: [],
    incomplete: [],
    passes: [{ id: DEFAULT_PASSING_RULE, impact: null, nodes: [node()] }],
    ...overrides,
  };
  const applied = [...ruleIds(base.violations), ...ruleIds(base.incomplete), ...ruleIds(base.passes)];
  return "inapplicable" in overrides ? base : { ...base, inapplicable: allRulesInapplicable(applied) };
};

test("classifies impacts, keeps only rule IDs, impacts and counts", () => {
  const summary = summarizeAxeResults(axeResults({
    url: `${FIXTURE_ORIGIN}/secret`,
    violations: [
      { id: "image-alt", impact: "critical", nodes: [node(), node()], help: "CANARY-TEXT-7f3a", helpUrl: "https://canary.invalid" },
      { id: "color-contrast", impact: "serious", nodes: [node()] },
      { id: "list", impact: null, nodes: [node()] },
      { id: "region", impact: "moderate", nodes: [node()] },
      { id: "image-redundant-alt", impact: "minor", nodes: [node()] },
    ],
    incomplete: [
      { id: "frame-tested", impact: "critical", nodes: [node()] },
      { id: "color-contrast", impact: "serious", nodes: [node(), node(), node()] },
      { id: "aria-valid-attr-value", impact: undefined, nodes: [node()] },
    ],
  }));

  assert.equal(hasBlockingFindings(summary), true);
  const text = formatAccessibilityScanReport(summary);
  assertNoLeaks(text, "report");
  assert.equal(
    text,
    report({
      untested: ["frame-tested [critical] x1"],
      blocking: ["image-alt [critical] x2", "color-contrast [serious] x1", "list [unknown] x1"],
      nonBlocking: ["region [moderate] x1", "image-redundant-alt [minor] x1"],
      review: ["color-contrast [serious] x3", "aria-valid-attr-value [unknown] x1"],
    })
  );
});

test("a critical, serious or unknown-impact violation blocks on its own", () => {
  // No pass either: the violated rule is the only rule that applied.
  const alone = [
    { violation: { id: "image-alt", impact: "critical" }, line: "image-alt [critical] x1" },
    { violation: { id: "color-contrast", impact: "serious" }, line: "color-contrast [serious] x1" },
    { violation: { id: "list", impact: null }, line: "list [unknown] x1" },
  ];
  for (const { violation, line } of alone) {
    const summary = summarizeAxeResults(axeResults({ violations: [{ ...violation, nodes: [node()] }], passes: [] }));
    assert.equal(hasBlockingFindings(summary), true, `${line} alone blocks`);
    assert.equal(formatAccessibilityScanReport(summary), report({ blocking: [line] }), `${line} alone`);
  }
});

test("moderate, minor and incomplete results alone do not block", () => {
  const summary = summarizeAxeResults(axeResults({
    violations: [{ id: "region", impact: "moderate", nodes: [node()] }],
    incomplete: [{ id: "color-contrast", impact: "serious", nodes: [node()] }],
  }));
  assert.equal(hasBlockingFindings(summary), false);
  assert.equal(
    formatAccessibilityScanReport(summary),
    report({ nonBlocking: ["region [moderate] x1"], review: ["color-contrast [serious] x1"] })
  );
  // An incomplete result is enough for its rule to count as applied, with no
  // pass or violation at all.
  const reviewOnly = summarizeAxeResults(axeResults({
    incomplete: [{ id: "color-contrast", impact: "serious", nodes: [node()] }],
    passes: [],
  }));
  assert.equal(hasBlockingFindings(reviewOnly), false);
  assert.equal(formatAccessibilityScanReport(reviewOnly), report({ review: ["color-contrast [serious] x1"] }));
});

test("an untested frame alone blocks", () => {
  const summary = summarizeAxeResults(axeResults({
    incomplete: [{ id: "frame-tested", impact: "critical", nodes: [node()] }],
  }));
  assert.equal(hasBlockingFindings(summary), true);
});

test("rules that errored inside the scanner block and never pass as review items", () => {
  const erroredNode = node({
    any: [],
    all: [],
    none: [{ id: "error-occurred", data: { message: "CANARY-ERROR-9d2e" } }],
  });
  const summary = summarizeAxeResults(axeResults({
    incomplete: [
      // Errored rule as axe reports it: an `error` payload and the check.
      { id: "color-contrast", impact: "serious", error: { message: "CANARY-ERROR-9d2e" }, nodes: [erroredNode] },
      // Either marker alone is enough.
      { id: "region", impact: "moderate", nodes: [erroredNode] },
      { id: "frame-tested", impact: "critical", error: { stack: "CANARY-TEXT-7f3a" }, nodes: [node()] },
      // axe may list an errored rule without any checked node.
      { id: "label", impact: "critical", error: { message: "CANARY-ERROR-9d2e" }, nodes: [] },
      { id: "aria-valid-attr", impact: "critical", nodes: [node({ any: [{ id: "aria-valid-attr" }] })] },
    ],
  }));
  assert.equal(hasBlockingFindings(summary), true);
  const text = formatAccessibilityScanReport(summary);
  assertNoLeaks(text, "report with errored rules");
  assert.equal(
    text,
    report({
      errored: [
        "frame-tested [critical] x1",
        "label [critical] x0",
        "color-contrast [serious] x1",
        "region [moderate] x1",
      ],
      review: ["aria-valid-attr [critical] x1"],
    })
  );
});

test("rule IDs outside the installed axe-core catalog are replaced", () => {
  // axe runs inside the page, so a hostile page can fabricate results; even
  // a rule-shaped value must not be printed unless axe-core defines it.
  const summary = summarizeAxeResults(axeResults({
    violations: [
      { id: "<img src=canary.person@example.test>", impact: "critical", nodes: [node()] },
      { id: "canary-id-91b2", impact: "serious", nodes: [node()] },
    ],
  }));
  const text = formatAccessibilityScanReport(summary);
  assertNoLeaks(text, "report with untrusted rule IDs");
  assert.equal(
    text,
    report({ blocking: [`${UNRECOGNIZED_RULE_LABEL} [critical] x1`, `${UNRECOGNIZED_RULE_LABEL} [serious] x1`] })
  );
});

test("rule IDs outside the catalog are compared as listed, before they are replaced", () => {
  // Two different unrecognized rules, one applied and one inapplicable, are
  // not one rule that is both; the report shows neither ID.
  const summary = summarizeAxeResults(axeResults({
    violations: [{ id: CANARY_ID, impact: NON_BLOCKING_IMPACT, nodes: [node()] }],
    inapplicable: [...allRulesInapplicable([DEFAULT_PASSING_RULE]), { id: CANARY_TEXT, impact: null, nodes: [] }],
  }));
  // The summary itself, not only the report, keeps no ID as listed.
  assertNoLeaks(JSON.stringify(summary), "summary with different untrusted rule IDs");
  const text = formatAccessibilityScanReport(summary);
  assertNoLeaks(text, "report with different untrusted rule IDs");
  assert.equal(text, report({ nonBlocking: [`${UNRECOGNIZED_RULE_LABEL} [${NON_BLOCKING_IMPACT}] x1`] }));
});

test("results that fail the shape checks fail closed", () => {
  const malformed: unknown[] = [
    null,
    "results",
    {},
    // Missing engine metadata, or results from another axe-core than the
    // installed one (the version is never printed from the page).
    axeResults({ testEngine: undefined }),
    axeResults({ testEngine: {} }),
    axeResults({ testEngine: { version: "<script>CANARY-TEXT-7f3a</script>" } }),
    axeResults({ testEngine: { version: "0.0.1" } }),
    // Missing or malformed result groups.
    { testEngine: { version: ENGINE_VERSION }, violations: [], incomplete: [] },
    axeResults({ passes: undefined }),
    axeResults({ inapplicable: "none" }),
    axeResults({ incomplete: "none" }),
    axeResults({ violations: [{ impact: "minor", nodes: [] }] }),
    axeResults({ violations: [{ id: "region", impact: "moderate", nodes: "1" }] }),
    axeResults({ violations: ["region"] }),
    // Result nodes that are not objects.
    axeResults({ violations: [{ id: "region", impact: "moderate", nodes: ["<div>"] }] }),
    axeResults({ incomplete: [{ id: "color-contrast", impact: "serious", nodes: [null] }] }),
    // axe never lists a violation, pass or (non-errored) incomplete result
    // without the nodes it checked.
    axeResults({ passes: [{ id: DEFAULT_PASSING_RULE, impact: null, nodes: [] }] }),
    axeResults({ violations: [{ id: "image-alt", impact: "critical", nodes: [] }] }),
    axeResults({ incomplete: [{ id: "color-contrast", impact: "serious", nodes: [] }] }),
    // Nodes without the check results used to detect rules that errored.
    axeResults({ incomplete: [{ id: "color-contrast", impact: "serious", nodes: [node({ any: undefined })] }] }),
    axeResults({ incomplete: [{ id: "color-contrast", impact: "serious", nodes: [node({ none: "error-occurred" })] }] }),
    axeResults({ violations: [{ id: "image-alt", impact: "critical", nodes: [node({ all: [null] })] }] }),
    axeResults({ passes: [{ id: DEFAULT_PASSING_RULE, impact: null, nodes: [node({ any: [{}] })] }] }),
    // axe lists every check it ran on a node; a node with none was not checked.
    axeResults({ passes: [{ id: DEFAULT_PASSING_RULE, impact: null, nodes: [node({ any: [] })] }] }),
    axeResults({ violations: [{ id: "image-alt", impact: "critical", nodes: [node({ any: [] })] }] }),
    axeResults({ incomplete: [{ id: "color-contrast", impact: "serious", nodes: [node({ any: [] })] }] }),
    axeResults({
      incomplete: [
        { id: "color-contrast", impact: "serious", error: { message: "CANARY-ERROR-9d2e" }, nodes: [node({ any: [] })] },
      ],
    }),
    // axe lists a rule that errored only under incomplete, so an error marker
    // anywhere else is contradictory (here, an errored pass is the only
    // applied result).
    axeResults({ passes: [{ id: DEFAULT_PASSING_RULE, impact: null, error: { message: "CANARY-ERROR-9d2e" }, nodes: [node()] }] }),
    axeResults({ passes: [{ id: DEFAULT_PASSING_RULE, impact: null, nodes: [node({ none: [{ id: "error-occurred" }] })] }] }),
    axeResults({ violations: [{ id: "image-alt", impact: "critical", error: { message: "CANARY-ERROR-9d2e" }, nodes: [node()] }] }),
    axeResults({ violations: [{ id: "image-alt", impact: "critical", nodes: [node({ any: [{ id: "error-occurred" }] })] }] }),
    axeResults({
      inapplicable: [
        ...allRulesInapplicable([DEFAULT_PASSING_RULE, "audio-caption"]),
        { id: "audio-caption", impact: null, error: { message: "CANARY-ERROR-9d2e" }, nodes: [] },
      ],
    }),
    // A scan in which no rule a default scan runs applied is not a clean scan,
    // also when another rule did: one outside the installed catalog, or one
    // the installed axe-core defines but does not run by default.
    axeResults({ passes: [], inapplicable: [] }),
    axeResults({ passes: [] }),
    axeResults({ passes: [{ id: CANARY_ID, impact: null, nodes: [node()] }], inapplicable: allRulesInapplicable() }),
    axeResults({
      passes: [{ id: NON_DEFAULT_RULE_ID, impact: null, nodes: [node()] }],
      inapplicable: allRulesInapplicable(),
    }),
    // axe lists every rule it runs by default in at least one group; a result
    // without one of them is incomplete.
    axeResults({ inapplicable: allRulesInapplicable([DEFAULT_PASSING_RULE, "color-contrast"]) }),
    axeResults({
      violations: [{ id: "image-alt", impact: "critical", nodes: [node()] }],
      inapplicable: allRulesInapplicable([DEFAULT_PASSING_RULE, "image-alt", "frame-tested"]),
    }),
    // axe lists no checked nodes for an inapplicable rule, and never lists a
    // rule both as inapplicable and as applied.
    axeResults({
      inapplicable: allRulesInapplicable([DEFAULT_PASSING_RULE]).map((rule) =>
        rule.id === "image-alt" ? { ...rule, impact: "critical", nodes: [node()] } : rule
      ),
    }),
    axeResults({ inapplicable: allRulesInapplicable() }),
    // axe merges results by rule ID before grouping them, so it lists a rule at
    // most once in each group (it may list it in several groups).
    axeResults({
      violations: [
        { id: "image-alt", impact: "critical", nodes: [node()] },
        { id: "image-alt", impact: "critical", nodes: [node()] },
      ],
    }),
    axeResults({
      incomplete: [
        { id: "color-contrast", impact: "serious", nodes: [node()] },
        { id: "color-contrast", impact: "serious", nodes: [node()] },
      ],
    }),
    axeResults({
      passes: [
        { id: DEFAULT_PASSING_RULE, impact: null, nodes: [node()] },
        { id: DEFAULT_PASSING_RULE, impact: null, nodes: [node()] },
      ],
    }),
    axeResults({
      inapplicable: [...allRulesInapplicable([DEFAULT_PASSING_RULE]), { id: "image-alt", impact: null, nodes: [] }],
    }),
    // Compared by the ID as listed, also for IDs the report replaces.
    axeResults({
      violations: [
        { id: "canary-id-91b2", impact: "serious", nodes: [node()] },
        { id: "canary-id-91b2", impact: "serious", nodes: [node()] },
      ],
    }),
    axeResults({
      violations: [{ id: CANARY_ID, impact: NON_BLOCKING_IMPACT, nodes: [node()] }],
      inapplicable: [...allRulesInapplicable([DEFAULT_PASSING_RULE]), { id: CANARY_ID, impact: null, nodes: [] }],
    }),
  ];
  assert.ok(DEFAULT_RULE_IDS.includes("color-contrast"), "color-contrast runs by default");
  assert.ok(DEFAULT_RULE_IDS.includes("frame-tested"), "frame-tested runs by default");
  assert.ok(
    NON_DEFAULT_RULE_ID !== "" && !DEFAULT_RULE_IDS.includes(NON_DEFAULT_RULE_ID),
    "the installed axe-core defines a rule it does not run by default"
  );
  for (const value of malformed) {
    assert.throws(() => summarizeAxeResults(value), { message: MALFORMED });
  }
});

test("a rule may be listed in several result groups, as axe does", () => {
  const summary = summarizeAxeResults(axeResults({
    violations: [{ id: "color-contrast", impact: "serious", nodes: [node()] }],
    incomplete: [{ id: "color-contrast", impact: "serious", nodes: [node()] }],
    passes: [
      { id: DEFAULT_PASSING_RULE, impact: null, nodes: [node()] },
      { id: "color-contrast", impact: null, nodes: [node()] },
    ],
  }));
  assert.equal(
    formatAccessibilityScanReport(summary),
    report({ blocking: ["color-contrast [serious] x1"], review: ["color-contrast [serious] x1"] })
  );
});

/** Events the helper watches during a scan (frame changes). */
const FRAME_NAVIGATED = "framenavigated";
const FRAME_ATTACHED = "frameattached";
const FRAME_DETACHED = "framedetached";
const WATCHED_EVENTS = [FRAME_NAVIGATED, FRAME_ATTACHED, FRAME_DETACHED];

/** What a page's settle check returns when it had nothing to wait for. */
const SETTLED = { pending: 0, loadingStyleSheets: 0, timedOut: false, waited: false };

/**
 * Page-level calls on a stand-in page without frames, in order: the settle
 * check, then @axe-core/playwright's three calls (inject axe, ask for
 * runPartial, where false selects its legacy path, and run the analysis),
 * then the round trip that confirms no frame changed.
 */
const SETTLE_CALL = 1;
const ANALYSIS_CALL = 4;
const ROUND_TRIP_CALL = 5;

/**
 * A stand-in page for unit tests: `evaluate` and (optionally) the frames are
 * supplied by the test, and the listeners the helper registers are recorded
 * so tests can check that they are removed again, or call them (`emit`).
 */
function fakePage(
  evaluate: (...args: unknown[]) => unknown,
  frames: unknown[] = []
): {
  page: Page;
  listeners: () => string[];
  emit: (event: string) => void;
} {
  const registered: [string, unknown][] = [];
  const page = {
    isClosed: () => false,
    frames: () => frames,
    evaluate,
    on: (event: string, listener: unknown) => {
      registered.push([event, listener]);
      return page;
    },
    off: (event: string, listener: unknown) => {
      const index = registered.findIndex(([e, l]) => e === event && l === listener);
      if (index >= 0) registered.splice(index, 1);
      return page;
    },
  };
  return {
    page: page as unknown as Page,
    listeners: () => registered.map(([event]) => event).sort(),
    emit: (event) =>
      registered.filter(([e]) => e === event).forEach(([, listener]) => (listener as () => void)()),
  };
}

test("a missing or closed page fails with a fixed reason", async () => {
  await assert.rejects(runAccessibilityScan(undefined as unknown as Page), { message: CLOSED_PAGE });
  const closed = { isClosed: () => true } as unknown as Page;
  await assert.rejects(runAccessibilityScan(closed), { message: CLOSED_PAGE });
});

test("scanner failures are sanitized and never pass", async () => {
  const leakyError = () => {
    const error = new Error(`boom at ${FIXTURE_ORIGIN}/canary #canary-id-91b2 CANARY-TEXT-7f3a`);
    error.name = "CANARY-NAME-41aa";
    return error;
  };
  const throwingToString = {
    toString() {
      throw new Error("CANARY-ERROR-9d2e");
    },
  };
  const thrownValues: (() => unknown)[] = [
    leakyError,
    () => "CANARY-TEXT-7f3a <p>canary.person@example.test</p>",
    () => undefined,
    () => throwingToString,
  ];
  const assertSanitized = (expectedMessage: string) => (error: Error) => {
    assertNoLeaks(String(error.stack), "error stack");
    assertNoLeaks(error.message, "error message");
    assert.equal(error.message, expectedMessage);
    assert.equal(error.name, "Error");
    assert.equal((error as Error & { cause?: unknown }).cause, undefined);
    return true;
  };

  for (const thrown of thrownValues) {
    // Fails while checking whether the page has settled (e.g. it navigated).
    const failsImmediately = fakePage(async () => {
      throw thrown();
    });
    await assert.rejects(runAccessibilityScan(failsImmediately.page), assertSanitized(SETTLE_CHECK_FAILED));
    assert.deepEqual(failsImmediately.listeners(), [], "frame listeners removed after a settle failure");

    // Settles, then fails inside the scanner.
    let calls = 0;
    const failsInScanner = fakePage(async () => {
      calls += 1;
      if (calls === 1) return SETTLED;
      throw thrown();
    });
    await assert.rejects(runAccessibilityScan(failsInScanner.page), assertSanitized(SCANNER_ERROR));
    assert.ok(calls >= 2, "the scanner was reached after the settle check");
    assert.deepEqual(failsInScanner.listeners(), [], "frame listeners removed after a scanner failure");
  }
});

test("a settle check result other than an explicit settled one fails the scan before axe starts", async () => {
  // The settle check runs in the page, so its result is untrusted: only
  // `timedOut: false` with both counts exactly 0 counts as settled, and the
  // counts shown are only ever non-negative whole numbers.
  const malformed: [unknown, number, number][] = [
    [undefined, 0, 0],
    [null, 0, 0],
    [{}, 0, 0],
    [{ pending: 0, loadingStyleSheets: 0 }, 0, 0],
    [{ pending: 0, loadingStyleSheets: 0, timedOut: 0 }, 0, 0],
    [{ pending: "CANARY-TEXT-7f3a", loadingStyleSheets: "CANARY-TEXT-7f3a", timedOut: "CANARY-TEXT-7f3a" }, 0, 0],
    [{ pending: "2", loadingStyleSheets: "2", timedOut: true }, 0, 0],
    [{ pending: -3, loadingStyleSheets: -3, timedOut: true }, 0, 0],
    [{ pending: 1.5, loadingStyleSheets: 1.5, timedOut: true }, 0, 0],
    [{ pending: Number.POSITIVE_INFINITY, loadingStyleSheets: Number.POSITIVE_INFINITY, timedOut: true }, 0, 0],
    [{ pending: 2, timedOut: true }, 2, 0],
    [{ loadingStyleSheets: 3, timedOut: true }, 0, 3],
    [{ pending: 1, loadingStyleSheets: 0, timedOut: false, waited: false }, 1, 0],
    [{ pending: 0, loadingStyleSheets: 1, timedOut: false, waited: true }, 0, 1],
    [{ pending: "1", loadingStyleSheets: 0, timedOut: false, waited: false }, 0, 0],
    [{ loadingStyleSheets: 0, timedOut: false, waited: false }, 0, 0],
  ];
  for (const [index, [result, pending, loadingStyleSheets]] of malformed.entries()) {
    let calls = 0;
    const settles = fakePage(async () => {
      calls += 1;
      if (calls === 1) return result;
      throw new Error("the scanner must not start");
    });
    await assert.rejects(runAccessibilityScan(settles.page), {
      message: `${NOT_SETTLED_PREFIX} (${pending} finite animation(s) still running or paused, ${loadingStyleSheets} style sheet(s) still loading).`,
    });
    assert.equal(calls, 1, `axe never started (case ${index})`);
    assert.deepEqual(settles.listeners(), [], "frame listeners removed after an unsettled result");
  }
});

test("a change during a settle check that timed out is reported as the change", async () => {
  // E.g. a client-side route change while an animation is paused: the
  // timeout is a consequence, so the change is what the scan reports.
  const TIMED_OUT = { pending: 1, loadingStyleSheets: 0, timedOut: true, waited: true };
  for (const [what, changes, expected] of [
    ["no change (control)", false, `${NOT_SETTLED_PREFIX} (1 finite animation(s) still running or paused, 0 style sheet(s) still loading).`],
    ["a frame navigated", true, NAVIGATED],
  ] as const) {
    let calls = 0;
    const settles = fakePage(async () => {
      calls += 1;
      if (calls > 1) throw new Error("the scanner must not start");
      if (changes) settles.emit(FRAME_NAVIGATED);
      return TIMED_OUT;
    });
    await assert.rejects(runAccessibilityScan(settles.page), { message: expected }, what);
    assert.equal(calls, 1, `axe never started (${what})`);
    assert.deepEqual(settles.listeners(), [], `frame listeners removed (${what})`);
  }
});

test("a change or close already reported stops the next phase: no axe, final round trip or frame element read after it", async () => {
  // Playwright reports a closed page without a frame event, so the watch
  // also asks the page. On a stand-in page without frames: the settle check,
  // the three @axe-core/playwright calls (the last runs the analysis), then
  // the round trip that confirms no frame changed. A change reported with
  // the round trip's reply fails the scan too.
  const cases = [
    { what: "a frame navigation during the settle check", at: 1, change: "event", calls: 1 },
    { what: "a close during the settle check", at: 1, change: "close", calls: 1 },
    { what: "a frame navigation during the analysis", at: ANALYSIS_CALL, change: "event", calls: ANALYSIS_CALL },
    { what: "a close during the analysis", at: ANALYSIS_CALL, change: "close", calls: ANALYSIS_CALL },
    { what: "a frame navigation during the round trip", at: ROUND_TRIP_CALL, change: "event", calls: ROUND_TRIP_CALL },
    { what: "a close during the round trip", at: ROUND_TRIP_CALL, change: "close", calls: ROUND_TRIP_CALL },
  ];
  for (const { what, at, change, calls: expectedCalls } of cases) {
    let calls = 0;
    let closed = false;
    const changes = fakePage(async () => {
      calls += 1;
      if (calls === at) {
        if (change === "close") closed = true;
        else changes.emit(FRAME_NAVIGATED);
      }
      if (calls === 1) return SETTLED;
      if (calls === ANALYSIS_CALL) return { results: axeResults() };
      return calls === ROUND_TRIP_CALL;
    });
    Object.assign(changes.page, { isClosed: () => closed });
    await assert.rejects(runAccessibilityScan(changes.page), { message: NAVIGATED }, what);
    assert.equal(calls, expectedCalls, `nothing started after the change (${what})`);
    assert.deepEqual(changes.listeners(), [], `frame listeners removed (${what})`);
  }

  // A change reported while the element that shows a frame was looked up:
  // the element is not read (it is still released).
  for (const change of ["event", "close"]) {
    let closed = false;
    const counts = { ownerReads: 0, ownerDisposals: 0 };
    const owner = {
      evaluate: async () => {
        counts.ownerReads += 1;
        return "iframe";
      },
      dispose: async () => {
        counts.ownerDisposals += 1;
      },
    };
    const frame = {
      url: () => `${FIXTURE_ORIGIN}/changing-frame`,
      parentFrame: () => ({}),
      waitForLoadState: async () => undefined,
      evaluate: async () => SETTLED,
      frameElement: async () => {
        if (change === "close") closed = true;
        else framed.emit(FRAME_NAVIGATED);
        return owner;
      },
    };
    const framed = fakePage(async () => SETTLED, [frame]);
    Object.assign(framed.page, {
      isClosed: () => closed,
      context: () => ({ browser: () => ({ browserType: () => ({ name: () => "chromium" }) }) }),
    });
    await assert.rejects(runAccessibilityScan(framed.page), { message: NAVIGATED }, change);
    assert.deepEqual(counts, { ownerReads: 0, ownerDisposals: 1 }, `the element is released, not read (${change})`);
    assert.deepEqual(framed.listeners(), [], `frame listeners removed (${change})`);
  }

  // An element axe skips (here an object), with a change reported while it
  // was read or released: the change is reported. Without one, the skipped
  // element is.
  for (const [changeAt, expected] of [
    ["read", NAVIGATED],
    ["release", NAVIGATED],
    ["none", UNSCANNED_FRAME],
  ] as const) {
    let axeStarted = false;
    const owner = {
      evaluate: async () => {
        if (changeAt === "read") framed.emit(FRAME_NAVIGATED);
        return "object";
      },
      dispose: async () => {
        if (changeAt === "release") framed.emit(FRAME_NAVIGATED);
      },
    };
    const frame = {
      url: () => `${FIXTURE_ORIGIN}/object-frame`,
      parentFrame: () => ({}),
      waitForLoadState: async () => undefined,
      evaluate: async () => SETTLED,
      frameElement: async () => owner,
    };
    const framed = fakePage(async (script: unknown) => {
      if (typeof script === "string") axeStarted = true;
      return SETTLED;
    }, [frame]);
    Object.assign(framed.page, {
      context: () => ({ browser: () => ({ browserType: () => ({ name: () => "chromium" }) }) }),
    });
    const what = changeAt === "none" ? "an object element, no change reported" : `an object element, change reported during its ${changeAt}`;
    await assert.rejects(runAccessibilityScan(framed.page), { message: expected }, what);
    assert.equal(axeStarted, false, `axe never started (${what})`);
    assert.deepEqual(framed.listeners(), [], `frame listeners removed (${what})`);
  }
});

test("a frame whose final round trip fails fails the scan without its error, as a change only if one was reported", async () => {
  // The frame appears with the analysis's reply, so only the final round
  // trip reaches it, and the page's own round trip succeeds. The frame's
  // error carries canaries that must not reach the step's error.
  for (const [changeFirst, expected] of [
    [false, FINAL_CHECK_FAILED],
    [true, NAVIGATED],
  ] as const) {
    const what = changeFirst ? "a frame change reported before the failure" : "no change reported";
    let calls = 0;
    let frameCalls = 0;
    const frames: unknown[] = [];
    const frame = {
      url: () => `${FIXTURE_ORIGIN}/frame?${CANARY_ID}`,
      parentFrame: () => ({}),
      evaluate: async () => {
        frameCalls += 1;
        if (changeFirst) failing.emit(FRAME_NAVIGATED);
        throw new Error(`Failed at ${FIXTURE_ORIGIN}/frame #${CANARY_ID} ${CANARY_TEXT}`);
      },
    };
    const failing = fakePage(async () => {
      calls += 1;
      if (calls === SETTLE_CALL) return SETTLED;
      if (calls === ANALYSIS_CALL) {
        frames.push(frame);
        return { results: axeResults() };
      }
      return calls === ROUND_TRIP_CALL;
    }, frames);
    await assert.rejects(runAccessibilityScan(failing.page), isFixedError(expected, what));
    assert.equal(calls, ROUND_TRIP_CALL, `the page's own round trip ran (${what})`);
    assert.equal(frameCalls, 1, `the frame's round trip ran once (${what})`);
    assert.deepEqual(failing.listeners(), [], `frame listeners removed (${what})`);
  }
});

test("settle checks run again until none had to wait, and one claiming to wait with no time left fails", async (t) => {
  // A document that waited may have let another one change meanwhile, so the
  // checks run again; only an explicit `waited: false` ends them. The 10 s
  // are measured by the monotonic clock: setting the system clock back does
  // not give the checks more time.
  t.mock.timers.enable({ apis: ["setTimeout", "Date"], now: 1_000_000 });
  let monotonic = 0;
  t.mock.method(performance, "now", () => monotonic);
  const advance = (ms: number) => {
    monotonic += ms;
    t.mock.timers.tick(ms);
  };
  const answers: unknown[] = [{ ...SETTLED, waited: true }, { ...SETTLED, waited: "CANARY-TEXT-7f3a" }, SETTLED];
  const timeouts: unknown[] = [];
  const repeats = fakePage(async (_check: unknown, timeoutMs: unknown) => {
    timeouts.push(timeoutMs);
    if (timeouts.length <= answers.length) {
      advance(3_000);
      t.mock.timers.setTime(Date.now() - 60_000);
      return answers[timeouts.length - 1];
    }
    throw new Error("the scanner started");
  });
  await assert.rejects(runAccessibilityScan(repeats.page), { message: SCANNER_ERROR });
  assert.deepEqual(timeouts.slice(0, answers.length), [10_000, 7_000, 4_000], "each check gets only the time left");
  assert.ok(timeouts.length > answers.length, "the scanner started only after a check that did not wait");

  // A page that claims to have waited every time: once the 10 s are used up,
  // it has not settled.
  const claims: unknown[] = [];
  const keepsWaiting = fakePage(
    (_check: unknown, timeoutMs: unknown) =>
      new Promise((resolve) => {
        claims.push(timeoutMs);
        setTimeout(() => resolve({ ...SETTLED, waited: true }), Number(timeoutMs));
      })
  );
  const flush = () => new Promise((resolve) => setImmediate(resolve));
  let outcome: unknown = "pending";
  runAccessibilityScan(keepsWaiting.page).then(
    () => (outcome = "passed"),
    (error: Error) => (outcome = error.message)
  );
  await flush();
  assert.deepEqual(claims, [10_000], "the first check may use the whole 10 s");
  advance(10_000);
  await flush();
  assert.deepEqual(claims, [10_000, 0], "the next check has no time left");
  advance(0);
  await flush();
  assert.equal(
    outcome,
    `${NOT_SETTLED_PREFIX} (0 finite animation(s) still running or paused, 0 style sheet(s) still loading).`
  );
  assert.equal(claims.length, 2, "axe never started");
  assert.deepEqual(keepsWaiting.listeners(), [], "frame listeners removed");

  // A frame change reported during a check that waited ends the checks.
  let changeCalls = 0;
  const changes = fakePage(async () => {
    changeCalls += 1;
    if (changeCalls > 1) {
      throw new Error("a further check started");
    }
    changes.emit(FRAME_NAVIGATED);
    return { ...SETTLED, waited: true };
  });
  await assert.rejects(runAccessibilityScan(changes.page), { message: NAVIGATED });
  assert.equal(changeCalls, 1, "no further check after a frame change");
});

test("a scan that never finishes fails at its time limit without a late unhandled rejection", async (t) => {
  const unhandled: unknown[] = [];
  const onUnhandled = (reason: unknown) => unhandled.push(reason);
  process.on("unhandledRejection", onUnhandled);
  t.after(() => process.off("unhandledRejection", onUnhandled));
  t.mock.timers.enable({ apis: ["setTimeout"] });

  // On a stand-in page @axe-core/playwright makes three calls after the
  // settle check: inject axe, ask for runPartial (false selects its legacy
  // path) and run the analysis, which never returns here.
  let rejectPending: (reason: unknown) => void = () => undefined;
  let evaluations = 0;
  const hangs = fakePage(() => {
    evaluations += 1;
    if (evaluations === 1) return Promise.resolve(SETTLED);
    if (evaluations < ANALYSIS_CALL) return Promise.resolve(false);
    return new Promise((_, reject) => {
      rejectPending = reject;
    });
  });

  const scan = runAccessibilityScan(hangs.page);
  assert.deepEqual(hangs.listeners(), [...WATCHED_EVENTS].sort(), "frames are watched from the start of the scan");
  // The limit is reached while the analysis is pending (a bounded wait, so
  // an analysis that never starts fails here instead of hanging).
  for (let turn = 0; turn < 100 && evaluations < ANALYSIS_CALL; turn += 1) {
    await new Promise((resolve) => setImmediate(resolve));
  }
  assert.equal(evaluations, ANALYSIS_CALL, "the analysis started before the limit");
  t.mock.timers.tick(SCAN_TIMEOUT_MS);
  await assert.rejects(scan, (error: Error) => {
    assert.equal(error.message, SCAN_TIMEOUT);
    assert.equal(error.name, "Error");
    return true;
  });
  assert.equal(evaluations, ANALYSIS_CALL, "no further page call after the limit");
  assert.deepEqual(hangs.listeners(), [], "frame listeners removed when the time limit is reached");

  // The abandoned evaluation rejects later, e.g. when an After hook closes
  // the page; that must not surface as an unhandled rejection.
  rejectPending(new Error("Target page, context or browser has been closed CANARY-TEXT-7f3a"));
  await new Promise((resolve) => setImmediate(resolve));
  await new Promise((resolve) => setImmediate(resolve));
  assert.deepEqual(unhandled, []);
});

test("the settle wait and the scan share one 45 s limit", async (t) => {
  t.mock.timers.enable({ apis: ["setTimeout"] });
  const SETTLE_TAKES_MS = 9_000;
  let calls = 0;
  const slowSettleThenStall = fakePage(() => {
    calls += 1;
    if (calls === 1) {
      return new Promise((resolve) =>
        setTimeout(() => resolve(SETTLED), SETTLE_TAKES_MS)
      );
    }
    return new Promise(() => undefined);
  });
  const flush = () => new Promise((resolve) => setImmediate(resolve));

  let outcome: unknown = "pending";
  runAccessibilityScan(slowSettleThenStall.page).then(
    () => (outcome = "passed"),
    (error: Error) => (outcome = error.message)
  );
  await flush();
  assert.equal(calls, 1, "the settle check started");
  t.mock.timers.tick(SETTLE_TAKES_MS);
  await flush();
  assert.ok(calls >= 2, "the scanner started after the slow settle check");
  t.mock.timers.tick(SCAN_TIMEOUT_MS - SETTLE_TAKES_MS - 1);
  await flush();
  assert.equal(outcome, "pending", "still running just before 45 s in total");
  t.mock.timers.tick(1);
  await flush();
  assert.equal(outcome, SCAN_TIMEOUT, "failed at 45 s in total, not 45 s after settling");
  assert.deepEqual(slowSettleThenStall.listeners(), [], "frame listeners removed");
});

test("the frame wait uses DOMContentLoaded with a 10 s limit and counts towards the 45 s limit", async (t) => {
  t.mock.timers.enable({ apis: ["setTimeout"] });
  // The stand-in's wait ignores its own 10 s limit (Playwright enforces it),
  // so the frame wait alone uses most of the 45 s and the settle check that
  // never returns is still within its own 12 s when the 45 s are up.
  const FRAME_WAIT_TAKES_MS = 34_000;
  const waitArgs: unknown[][] = [];
  const parsingFrame = {
    url: () => `${FIXTURE_ORIGIN}/parsing-frame`,
    parentFrame: () => ({}),
    waitForLoadState: (...args: unknown[]) => {
      waitArgs.push(args);
      return new Promise((resolve) => setTimeout(resolve, FRAME_WAIT_TAKES_MS));
    },
    // Its settle check, like the page's, never returns.
    evaluate: () => new Promise(() => undefined),
  };
  let calls = 0;
  // After the frame wait, the settle check never returns.
  const slowFrameThenStall = fakePage(() => {
    calls += 1;
    return new Promise(() => undefined);
  }, [parsingFrame]);
  const flush = () => new Promise((resolve) => setImmediate(resolve));

  let outcome: unknown = "pending";
  runAccessibilityScan(slowFrameThenStall.page).then(
    () => (outcome = "passed"),
    (error: Error) => (outcome = error.message)
  );
  await flush();
  assert.deepEqual(waitArgs, [["domcontentloaded", { timeout: 10_000 }]], "waits for DOMContentLoaded, 10 s at most");
  assert.equal(calls, 0, "the settle check waits for the frame");
  t.mock.timers.tick(FRAME_WAIT_TAKES_MS);
  await flush();
  assert.equal(calls, 1, "the settle check started after the frame wait");
  t.mock.timers.tick(SCAN_TIMEOUT_MS - FRAME_WAIT_TAKES_MS - 1);
  await flush();
  assert.equal(outcome, "pending", "still running just before 45 s in total");
  t.mock.timers.tick(1);
  await flush();
  assert.equal(outcome, SCAN_TIMEOUT, "failed at 45 s in total, not 45 s after the frame wait");
  assert.deepEqual(slowFrameThenStall.listeners(), [], "frame listeners removed");
});

test("a settle check that has not replied 2 s after its 10 s fails, and its late reply starts nothing", async (t) => {
  // E.g. in a frame that blocks scripts the check's own timer never runs, so
  // it cannot end its wait; the step stops waiting for its reply.
  const unhandled: unknown[] = [];
  const onUnhandled = (reason: unknown) => unhandled.push(reason);
  process.on("unhandledRejection", onUnhandled);
  t.after(() => process.off("unhandledRejection", onUnhandled));
  t.mock.timers.enable({ apis: ["setTimeout"] });
  t.mock.method(performance, "now", () => 0);
  const flush = () => new Promise((resolve) => setImmediate(resolve));
  const cases = [
    { what: "a settled reply", late: SETTLED, changes: false, expected: SETTLE_CHECK_FAILED },
    { what: "a reply that waited", late: { ...SETTLED, waited: true }, changes: false, expected: SETTLE_CHECK_FAILED },
    { what: "a frame change while it waits", late: SETTLED, changes: true, expected: NAVIGATED },
    { what: "a late failure", late: undefined, changes: false, expected: SETTLE_CHECK_FAILED },
  ];
  for (const { what, late, changes, expected } of cases) {
    let calls = 0;
    let releaseSettle: (result: unknown) => void = () => undefined;
    let rejectSettle: (reason: unknown) => void = () => undefined;
    const stalls = fakePage(() => {
      calls += 1;
      if (calls === 1) {
        return new Promise((resolve, reject) => {
          releaseSettle = resolve;
          rejectSettle = reject;
        });
      }
      return new Promise(() => undefined);
    });
    let outcome: unknown = "pending";
    runAccessibilityScan(stalls.page).then(
      () => (outcome = "passed"),
      (error: Error) => (outcome = error.message)
    );
    await flush();
    assert.equal(calls, 1, `the settle check started (${what})`);
    if (changes) stalls.emit(FRAME_NAVIGATED);
    t.mock.timers.tick(SETTLE_REPLY_LIMIT_MS - 1);
    await flush();
    assert.equal(outcome, "pending", `still waiting just before 12 s (${what})`);
    t.mock.timers.tick(1);
    await flush();
    assert.equal(outcome, expected, what);
    assert.deepEqual(stalls.listeners(), [], `frame listeners removed (${what})`);
    // The check replies, or fails (e.g. once an After hook closes the page),
    // only after the step failed: neither the scanner nor another settle
    // check (each calls evaluate) may start, and nothing goes unhandled.
    if (late === undefined) {
      rejectSettle(new Error("Target page, context or browser has been closed CANARY-TEXT-7f3a"));
    } else {
      releaseSettle(late);
    }
    await flush();
    await flush();
    assert.equal(calls, 1, `nothing started after the failure (${what})`);
  }
  assert.deepEqual(unhandled, []);
});

test("the settle checks of every round share one reply limit, 12 s after the first started", async (t) => {
  const flush = () => new Promise((resolve) => setImmediate(resolve));

  // A first check replies "waited" late, just before the limit; the second
  // never replies. The step fails at 12 s in all, not 2 s after the second
  // check started.
  t.mock.timers.enable({ apis: ["setTimeout", "Date"] });
  const monotonic = t.mock.method(performance, "now", () => Date.now());
  const LATE_REPLY_MS = 11_900;
  let calls = 0;
  let releaseFirst: (result: unknown) => void = () => undefined;
  const lateThenStall = fakePage(() => {
    calls += 1;
    if (calls === 1) return new Promise((resolve) => (releaseFirst = resolve));
    return new Promise(() => undefined);
  });
  let outcome: unknown = "pending";
  runAccessibilityScan(lateThenStall.page).then(
    () => (outcome = "passed"),
    (error: Error) => (outcome = error.message)
  );
  await flush();
  t.mock.timers.tick(LATE_REPLY_MS);
  releaseFirst({ ...SETTLED, waited: true });
  await flush();
  assert.equal(calls, 2, "the late reply that waited started a second check");
  t.mock.timers.tick(SETTLE_REPLY_LIMIT_MS - LATE_REPLY_MS - 1);
  await flush();
  assert.equal(outcome, "pending", "still waiting just before 12 s in all");
  t.mock.timers.tick(1);
  await flush();
  assert.equal(outcome, SETTLE_CHECK_FAILED, "failed at 12 s in all");
  assert.equal(calls, 2, "nothing started after that");
  assert.deepEqual(lateThenStall.listeners(), [], "frame listeners removed");

  // A reply handled once the clock has reached the limit, before the overdue
  // timer has run, is late all the same (reported as the change if one was);
  // one just before it is accepted (the stand-in scanner then fails).
  for (const [at, change, expected] of [
    [SETTLE_REPLY_LIMIT_MS - 1, false, SCANNER_ERROR],
    [SETTLE_REPLY_LIMIT_MS, false, SETTLE_CHECK_FAILED],
    [SETTLE_REPLY_LIMIT_MS, true, NAVIGATED],
  ] as const) {
    let clock = 0;
    monotonic.mock.mockImplementation(() => clock);
    let replies = 0;
    const lateReply = fakePage(async () => {
      replies += 1;
      if (replies === 1) {
        clock = at;
        if (change) lateReply.emit(FRAME_NAVIGATED);
        return SETTLED;
      }
      throw new Error("the scanner started");
    });
    const what = `a reply at ${at} ms${change ? " after a frame change" : ""}`;
    await assert.rejects(runAccessibilityScan(lateReply.page), { message: expected }, what);
    assert.equal(replies, expected === SCANNER_ERROR ? 2 : 1, `the scanner started only after an accepted reply (${what})`);
    assert.deepEqual(lateReply.listeners(), [], `frame listeners removed (${what})`);
  }

  // A reply that waited, accepted before both limits, after which the clock
  // reaches one before the next round's checks are sent (while the reply is
  // read, or while the step asks the page whether it closed, just before the
  // checks are sent): no further check is sent. The settle wait starts at 0,
  // or at 34 s (after a slow frame wait), so that only the 45 s limit has
  // been reached at 45 s.
  for (const { settleStartsAt, moveDuring, moveTo, expected } of [
    { settleStartsAt: 0, moveDuring: "reply read", moveTo: SETTLE_REPLY_LIMIT_MS, expected: SETTLE_CHECK_FAILED },
    { settleStartsAt: 0, moveDuring: "close check", moveTo: SETTLE_REPLY_LIMIT_MS, expected: SETTLE_CHECK_FAILED },
    { settleStartsAt: 0, moveDuring: "reply read", moveTo: SCAN_TIMEOUT_MS, expected: SCAN_TIMEOUT },
    { settleStartsAt: 34_000, moveDuring: "reply read", moveTo: SCAN_TIMEOUT_MS, expected: SCAN_TIMEOUT },
    { settleStartsAt: 34_000, moveDuring: "close check", moveTo: SCAN_TIMEOUT_MS, expected: SCAN_TIMEOUT },
  ] as const) {
    let clock = 0;
    monotonic.mock.mockImplementation(() => clock);
    let checks = 0;
    let replied = false;
    const slowRead = fakePage(async () => {
      checks += 1;
      const waited: Record<string, unknown> = { ...SETTLED, waited: true };
      Object.defineProperty(waited, "pending", {
        enumerable: true,
        get: () => {
          replied = true;
          if (moveDuring === "reply read") clock = moveTo;
          return 0;
        },
      });
      return waited;
    });
    let framesRead = false;
    Object.assign(slowRead.page, {
      // First read by the frame wait, before the settle wait starts.
      frames: () => {
        if (!framesRead) clock = settleStartsAt;
        framesRead = true;
        return [];
      },
      isClosed: () => {
        if (replied && moveDuring === "close check") clock = moveTo;
        return false;
      },
    });
    const what = `settle wait from ${settleStartsAt} ms, clock at ${moveTo} ms during the ${moveDuring}`;
    await assert.rejects(runAccessibilityScan(slowRead.page), { message: expected }, what);
    assert.equal(checks, 1, `no further check sent (${what})`);
    assert.deepEqual(slowRead.listeners(), [], `frame listeners removed (${what})`);
  }
});

test("a wait that fails once the 45 s limit is reached, before its timer has run, reports the limit", async (t) => {
  // Node can stall until both limits have passed and then handle a wait's
  // own earlier limit first (the settle checks' 12 s, or Playwright's 10 s
  // for a frame's document): the step reports the 45 s limit, as it does for
  // a phase that ends late, even when a frame change was also reported.
  t.mock.timers.enable({ apis: ["setTimeout"] });
  let clock = 0;
  t.mock.method(performance, "now", () => clock);
  const flush = () => new Promise((resolve) => setImmediate(resolve));
  for (const change of [false, true]) {
    const after = change ? " after a frame change" : "";

    // The settle check never replies; its 12 s limit is handled at 45 s.
    clock = 0;
    let settleCalls = 0;
    const stalls = fakePage(() => {
      settleCalls += 1;
      return new Promise(() => undefined);
    });
    let outcome: unknown = "pending";
    runAccessibilityScan(stalls.page).then(
      () => (outcome = "passed"),
      (error: Error) => (outcome = error.message)
    );
    await flush();
    assert.equal(settleCalls, 1, `the settle check started${after}`);
    if (change) stalls.emit(FRAME_NAVIGATED);
    clock = SCAN_TIMEOUT_MS;
    t.mock.timers.tick(SETTLE_REPLY_LIMIT_MS);
    await flush();
    assert.equal(outcome, SCAN_TIMEOUT, `the settle checks' limit handled late${after}`);
    assert.deepEqual(stalls.listeners(), [], `frame listeners removed (settle check${after})`);

    // A frame's document wait fails at Playwright's limit, handled at 45 s.
    clock = 0;
    let pageCalls = 0;
    const frame = {
      url: () => `${FIXTURE_ORIGIN}/slow-frame`,
      parentFrame: () => ({}),
      waitForLoadState: async () => {
        clock = SCAN_TIMEOUT_MS;
        if (change) framed.emit(FRAME_NAVIGATED);
        throw new Error(`Timeout at ${FIXTURE_ORIGIN}/canary CANARY-TEXT-7f3a`);
      },
    };
    const framed = fakePage(() => {
      pageCalls += 1;
      return new Promise(() => undefined);
    }, [frame]);
    await assert.rejects(runAccessibilityScan(framed.page), { message: SCAN_TIMEOUT }, `the frame wait's limit handled late${after}`);
    assert.equal(pageCalls, 0, `no settle check started (frame wait${after})`);
    assert.deepEqual(framed.listeners(), [], `frame listeners removed (frame wait${after})`);
  }
});

test("a scan that returns after the 45 s limit makes no further page calls", async (t) => {
  t.mock.timers.enable({ apis: ["setTimeout"] });
  // On a stand-in page @axe-core/playwright makes three calls after the
  // settle check: inject axe, ask for runPartial (false selects its legacy
  // path) and run the analysis, which the test holds.
  let calls = 0;
  let releaseAnalysis: (result: unknown) => void = () => undefined;
  const lateScan = fakePage(() => {
    calls += 1;
    if (calls === 1) return Promise.resolve(SETTLED);
    if (calls === ANALYSIS_CALL) {
      return new Promise((resolve) => {
        releaseAnalysis = resolve;
      });
    }
    return Promise.resolve(false);
  });
  const flush = () => new Promise((resolve) => setImmediate(resolve));

  const scan = runAccessibilityScan(lateScan.page);
  for (let i = 0; i < 20 && calls < ANALYSIS_CALL; i += 1) await flush();
  assert.equal(calls, ANALYSIS_CALL, "the scanner is running its analysis");
  t.mock.timers.tick(SCAN_TIMEOUT_MS);
  await assert.rejects(scan, { message: SCAN_TIMEOUT });
  // The analysis returns only after the step failed; the helper must not
  // check the page (another call) afterwards.
  releaseAnalysis({ results: axeResults() });
  for (let i = 0; i < 5; i += 1) await flush();
  assert.equal(calls, ANALYSIS_CALL, "no page call after the late result");
});

test("a phase or result that ends at or after the 45 s limit, before its timer has run, fails", async (t) => {
  // The page's reply can be handled before the overdue timer runs; the
  // clock check must still stop the next phase and refuse the late result.
  // Timers are mocked and never advanced, so only the clock shows the limit.
  // It starts well above zero, so only the time since the scan started
  // counts, and it moves only when a reply arrives: the calls of one batch
  // are all issued in the same turn, before any reply.
  t.mock.timers.enable({ apis: ["setTimeout"] });
  const CLOCK_START_MS = 1_000_000;
  let now = CLOCK_START_MS;
  let startedLate = 0;
  t.mock.method(performance, "now", () => now);
  const flush = () => new Promise((resolve) => setImmediate(resolve));
  // Every stand-in browser call counts itself if it starts at or after the
  // limit, then replies after `takesMs`.
  const browserCall = async <T>(reply: T, takesMs = 0): Promise<T> => {
    if (now - CLOCK_START_MS >= SCAN_TIMEOUT_MS) startedLate += 1;
    await Promise.resolve();
    now += takesMs;
    return reply;
  };

  // On a stand-in page without frames: the settle check, then the three
  // @axe-core/playwright calls (the last runs the analysis), then the round
  // trip that confirms no frame changed, then the check that every frame has
  // a document, then the helper's check of the results.
  const FRAMES_CHECK = "frames check";
  const RESULTS_CHECK = "results check";
  const cases = [
    { lateAt: SETTLE_CALL, settle: SETTLED, takesMs: SCAN_TIMEOUT_MS, outcome: SCAN_TIMEOUT, calls: SETTLE_CALL, what: "no scan after a late settle check" },
    {
      lateAt: SETTLE_CALL,
      settle: { ...SETTLED, waited: true },
      takesMs: SCAN_TIMEOUT_MS,
      outcome: SCAN_TIMEOUT,
      calls: SETTLE_CALL,
      what: "no further settle check after a late one that waited",
    },
    { lateAt: ANALYSIS_CALL, settle: SETTLED, takesMs: SCAN_TIMEOUT_MS, outcome: SCAN_TIMEOUT, calls: ANALYSIS_CALL, what: "no frame check after a late analysis" },
    { lateAt: ROUND_TRIP_CALL, settle: SETTLED, takesMs: SCAN_TIMEOUT_MS, outcome: SCAN_TIMEOUT, calls: ROUND_TRIP_CALL, what: "a result completed at the limit fails" },
    {
      lateAt: ROUND_TRIP_CALL,
      settle: SETTLED,
      takesMs: SCAN_TIMEOUT_MS,
      malformed: true,
      outcome: SCAN_TIMEOUT,
      calls: ROUND_TRIP_CALL,
      what: "a late result fails as late, whatever its shape",
    },
    {
      lateAt: ROUND_TRIP_CALL,
      settle: SETTLED,
      takesMs: SCAN_TIMEOUT_MS,
      unloadedFrameAppears: true,
      outcome: SCAN_TIMEOUT,
      calls: ROUND_TRIP_CALL,
      what: "a late round trip fails as late, before the frames are checked for a document",
    },
    {
      lateAt: FRAMES_CHECK,
      settle: SETTLED,
      takesMs: SCAN_TIMEOUT_MS,
      malformed: true,
      outcome: SCAN_TIMEOUT,
      calls: ROUND_TRIP_CALL,
      what: "a result whose last frame check ends at the limit fails as late, whatever its shape",
    },
    {
      lateAt: FRAMES_CHECK,
      settle: SETTLED,
      takesMs: SCAN_TIMEOUT_MS,
      outcome: SCAN_TIMEOUT,
      calls: ROUND_TRIP_CALL,
      what: "a valid result whose last frame check ends at the limit fails as late, without being checked",
    },
    {
      lateAt: FRAMES_CHECK,
      settle: SETTLED,
      takesMs: SCAN_TIMEOUT_MS,
      unloadedFrameAppears: true,
      outcome: SCAN_TIMEOUT,
      calls: ROUND_TRIP_CALL,
      what: "a last frame check that finds a frame without a document at the limit fails as late",
    },
    {
      lateAt: FRAMES_CHECK,
      settle: SETTLED,
      takesMs: SCAN_TIMEOUT_MS - 1,
      unloadedFrameAppears: true,
      outcome: FRAME_NOT_LOADED,
      calls: ROUND_TRIP_CALL,
      what: "a last frame check that finds a frame without a document just before the limit fails as not loaded",
    },
    { lateAt: RESULTS_CHECK, settle: SETTLED, takesMs: SCAN_TIMEOUT_MS, outcome: SCAN_TIMEOUT, calls: ROUND_TRIP_CALL, what: "a result whose check ends at the limit fails" },
    { lateAt: ROUND_TRIP_CALL, settle: SETTLED, takesMs: SCAN_TIMEOUT_MS - 1, outcome: "passed", calls: ROUND_TRIP_CALL, what: "a result completed just before the limit passes" },
    // A phase that fails, or reports a change, at the limit reports the limit;
    // just before it, the same phase reports its own failure.
    { lateAt: ANALYSIS_CALL, settle: SETTLED, takesMs: SCAN_TIMEOUT_MS, fails: true, outcome: SCAN_TIMEOUT, calls: ANALYSIS_CALL, what: "an analysis that fails at the limit fails as late, not as a scanner error" },
    {
      lateAt: ANALYSIS_CALL,
      settle: SETTLED,
      takesMs: SCAN_TIMEOUT_MS,
      fails: true,
      changes: true,
      outcome: SCAN_TIMEOUT,
      calls: ANALYSIS_CALL,
      what: "an analysis that fails at the limit after a frame change fails as late",
    },
    { lateAt: ANALYSIS_CALL, settle: SETTLED, takesMs: SCAN_TIMEOUT_MS - 1, fails: true, outcome: SCANNER_ERROR, calls: ANALYSIS_CALL, what: "an analysis that fails just before the limit fails as a scanner error" },
    { lateAt: ROUND_TRIP_CALL, settle: SETTLED, takesMs: SCAN_TIMEOUT_MS, fails: true, outcome: SCAN_TIMEOUT, calls: ROUND_TRIP_CALL, what: "a round trip that fails at the limit fails as late, not as a change" },
    { lateAt: ROUND_TRIP_CALL, settle: SETTLED, takesMs: SCAN_TIMEOUT_MS - 1, fails: true, outcome: FINAL_CHECK_FAILED, calls: ROUND_TRIP_CALL, what: "a round trip that fails just before the limit, with no change reported, fails as a page or frame that could not be checked again" },
    {
      lateAt: ROUND_TRIP_CALL,
      settle: SETTLED,
      takesMs: SCAN_TIMEOUT_MS - 1,
      fails: true,
      changes: true,
      outcome: NAVIGATED,
      calls: ROUND_TRIP_CALL,
      what: "a round trip that fails just before the limit after a frame change fails as the change",
    },
    {
      lateAt: ROUND_TRIP_CALL,
      settle: SETTLED,
      takesMs: SCAN_TIMEOUT_MS,
      changes: true,
      outcome: SCAN_TIMEOUT,
      calls: ROUND_TRIP_CALL,
      what: "a round trip that replies at the limit with a frame change fails as late",
    },
    {
      lateAt: RESULTS_CHECK,
      settle: SETTLED,
      takesMs: SCAN_TIMEOUT_MS,
      invalidOnceRead: true,
      outcome: SCAN_TIMEOUT,
      calls: ROUND_TRIP_CALL,
      what: "a results check that rejects the results at the limit fails as late",
    },
    {
      lateAt: RESULTS_CHECK,
      settle: SETTLED,
      takesMs: SCAN_TIMEOUT_MS - 1,
      invalidOnceRead: true,
      outcome: MALFORMED,
      calls: ROUND_TRIP_CALL,
      what: "a results check that rejects the results just before the limit fails as malformed",
    },
  ];
  for (const { lateAt, settle, takesMs, malformed, unloadedFrameAppears, fails, changes, invalidOnceRead, outcome, calls: expectedCalls, what } of cases) {
    now = CLOCK_START_MS;
    startedLate = 0;
    let calls = 0;
    let roundTripReplied = false;
    // Whether the check that every frame has a document, and the helper's
    // check of the results, started after the round trip.
    let framesChecked = false;
    let resultsChecked = false;
    const results: Record<string, unknown> = malformed ? {} : axeResults();
    // The helper's check of the results reads this first.
    const testEngine = results.testEngine;
    Object.defineProperty(results, "testEngine", {
      enumerable: true,
      get: () => {
        if (roundTripReplied) resultsChecked = true;
        return testEngine;
      },
    });
    if (lateAt === RESULTS_CHECK) {
      // The helper reads this group while it checks the results. Every rule
      // listed as inapplicable, including the one that passed, is invalid.
      const inapplicable = invalidOnceRead ? allRulesInapplicable() : results.inapplicable;
      Object.defineProperty(results, "inapplicable", {
        enumerable: true,
        get: () => {
          now += takesMs;
          return inapplicable;
        },
      });
    }
    const frames: unknown[] = [];
    const scanned = fakePage(() => {
      calls += 1;
      const call = calls;
      const late = call === lateAt;
      const reply = call === SETTLE_CALL ? settle : call === ANALYSIS_CALL ? { results } : call === ROUND_TRIP_CALL;
      return browserCall(reply, late ? takesMs : 0).then((value) => {
        if (call === ROUND_TRIP_CALL) {
          roundTripReplied = true;
          // A frame without a document, there only for the last frame check.
          if (unloadedFrameAppears) frames.push({ url: () => "", parentFrame: () => ({}) });
        }
        if (late && changes) scanned.emit(FRAME_NAVIGATED);
        if (late && fails) throw new Error(`Failed at ${FIXTURE_ORIGIN}/canary CANARY-TEXT-7f3a`);
        return value;
      });
    }, frames);
    // After the round trip, the page's frames are read only by the check that
    // every frame has a document.
    Object.assign(scanned.page, {
      frames: () => {
        if (roundTripReplied) framesChecked = true;
        if (lateAt === FRAMES_CHECK && roundTripReplied) now += takesMs;
        return frames;
      },
    });
    const result = await runAccessibilityScan(scanned.page).then(
      (summary) => (hasBlockingFindings(summary) ? "blocked" : "passed"),
      (error: Error) => error.message
    );
    assert.equal(result, outcome, what);
    assert.equal(calls, expectedCalls, `no page call after the late one (${what})`);
    assert.equal(startedLate, 0, `no browser call started at or after the limit (${what})`);
    // A phase that ends at the limit stops the checks after it from starting,
    // even those that make no browser call.
    const reachesFramesCheck = lateAt === FRAMES_CHECK || lateAt === RESULTS_CHECK || outcome === "passed";
    const reachesResultsCheck = lateAt === RESULTS_CHECK || outcome === "passed";
    assert.equal(framesChecked, reachesFramesCheck, `frame document check ${reachesFramesCheck ? "ran" : "not started"} (${what})`);
    assert.equal(resultsChecked, reachesResultsCheck, `results check ${reachesResultsCheck ? "ran" : "not started"} (${what})`);
    assert.deepEqual(scanned.listeners(), [], `frame listeners removed (${what})`);
  }

  // On a stand-in page with one child frame: its document wait, the settle
  // check (in the page and the frame, each late in turn, so a check missed
  // after either reply is caught), then the lookup and read of the element
  // that shows the frame, after which axe would start.
  const expectedCounts = {
    "frame wait": { pageCalls: 0, frameCalls: 0, ownerLookups: 0, ownerReads: 0, ownerDisposals: 0 },
    "page settle check": { pageCalls: 1, frameCalls: 1, ownerLookups: 0, ownerReads: 0, ownerDisposals: 0 },
    "frame settle check": { pageCalls: 1, frameCalls: 1, ownerLookups: 0, ownerReads: 0, ownerDisposals: 0 },
    "frame element": { pageCalls: 1, frameCalls: 1, ownerLookups: 1, ownerReads: 0, ownerDisposals: 1 },
    "owner read": { pageCalls: 1, frameCalls: 1, ownerLookups: 1, ownerReads: 1, ownerDisposals: 1 },
  } as const;
  for (const [late, expected] of Object.entries(expectedCounts)) {
    now = CLOCK_START_MS;
    startedLate = 0;
    const counts = { pageCalls: 0, frameCalls: 0, ownerLookups: 0, ownerReads: 0, ownerDisposals: 0 };
    const takes = (phase: keyof typeof expectedCounts) => (late === phase ? SCAN_TIMEOUT_MS : 0);
    const owner = {
      evaluate: () => {
        counts.ownerReads += 1;
        return browserCall("iframe", takes("owner read"));
      },
      // Releasing the element is clean-up, allowed after the limit.
      dispose: async () => {
        counts.ownerDisposals += 1;
      },
    };
    const frame = {
      url: () => `${FIXTURE_ORIGIN}/late-frame`,
      parentFrame: () => ({}),
      waitForLoadState: () => browserCall(undefined, takes("frame wait")),
      evaluate: () => {
        counts.frameCalls += 1;
        return browserCall(SETTLED, takes("frame settle check"));
      },
      frameElement: () => {
        counts.ownerLookups += 1;
        return browserCall(owner, takes("frame element"));
      },
    };
    const framed = fakePage(() => {
      counts.pageCalls += 1;
      return browserCall(SETTLED, takes("page settle check"));
    }, [frame]);
    Object.assign(framed.page, {
      context: () => ({ browser: () => ({ browserType: () => ({ name: () => "chromium" }) }) }),
    });
    await assert.rejects(runAccessibilityScan(framed.page), { message: SCAN_TIMEOUT }, late);
    await flush();
    assert.deepEqual(counts, expected, `nothing started after the late ${late}; a found element is still released`);
    assert.equal(startedLate, 0, `no browser call started at or after the limit (${late})`);
    assert.deepEqual(framed.listeners(), [], `frame listeners removed (${late})`);
  }

  // An element axe skips, found by an owner read that ends at the limit,
  // reports the limit; just before it, the skipped element. axe never starts.
  for (const [takesMs, outcome] of [
    [SCAN_TIMEOUT_MS, SCAN_TIMEOUT],
    [SCAN_TIMEOUT_MS - 1, UNSCANNED_FRAME],
  ] as const) {
    now = CLOCK_START_MS;
    startedLate = 0;
    let pageCalls = 0;
    const owner = { evaluate: () => browserCall("object", takesMs), dispose: async () => undefined };
    const frame = {
      url: () => `${FIXTURE_ORIGIN}/late-object`,
      parentFrame: () => ({}),
      waitForLoadState: () => browserCall(undefined),
      evaluate: () => browserCall(SETTLED),
      frameElement: () => browserCall(owner),
    };
    const framed = fakePage(() => {
      pageCalls += 1;
      return browserCall(SETTLED);
    }, [frame]);
    Object.assign(framed.page, {
      context: () => ({ browser: () => ({ browserType: () => ({ name: () => "chromium" }) }) }),
    });
    const what = `an object found by an owner read that ends ${takesMs === SCAN_TIMEOUT_MS ? "at" : "just before"} the limit`;
    await assert.rejects(runAccessibilityScan(framed.page), { message: outcome }, what);
    assert.equal(pageCalls, 1, `only the settle check ran in the page (${what})`);
    assert.equal(startedLate, 0, `no browser call started at or after the limit (${what})`);
    assert.deepEqual(framed.listeners(), [], `frame listeners removed (${what})`);
  }
});

test("findings are ordered by impact, then rule ID, whatever the input order", () => {
  const summary = summarizeAxeResults(axeResults({
    violations: [
      { id: "region", impact: "moderate", nodes: [node()] },
      { id: "label", impact: "critical", nodes: [node()] },
      { id: "color-contrast", impact: "serious", nodes: [node()] },
      { id: "button-name", impact: "critical", nodes: [node()] },
      { id: "list", impact: "bogus", nodes: [node()] },
    ],
  }));
  assert.deepEqual(
    summary.blocking.map((f) => `${f.ruleId}:${f.impact}`),
    ["button-name:critical", "label:critical", "color-contrast:serious", "list:unknown"]
  );
});

// ── 2. Browser network isolation ────────────────────────────────────────────

/**
 * A page in a context that, like every self-test context, blocks service
 * workers and WebSockets and aborts every request except the exact URLs
 * passed in, which are handed to the browser's own network stack and
 * recorded in `continued`.
 */
async function guardedPage(
  browser: Browser,
  allowedUrls: readonly string[],
  continued: string[] = []
): Promise<Page> {
  const context = await browser.newContext({ serviceWorkers: "block" });
  await context.route("**/*", (route) => {
    const url = route.request().url();
    if (!allowedUrls.includes(url)) {
      return route.abort();
    }
    continued.push(url);
    return route.continue();
  });
  await context.routeWebSocket(/.*/, (webSocket) => webSocket.close());
  return context.newPage();
}

/** Chromium's error when the host resolver refuses a host (here: by rule). */
const RESOLVER_FAILURE = "net::ERR_NAME_NOT_RESOLVED";
/** Playwright's own error would repeat the loopback address. */
const CONTROL_NAVIGATION_FAILED = "The control browser could not load the owned loopback server.";
const LOOPBACK_SERVER_FAILED = "The owned loopback server could not start";

test("the isolated browser cannot load an owned loopback server, even when routing allows it", async () => {
  // A test-owned server on loopback only, which never redirects. This shows
  // two specific denials (127.0.0.1 and localhost) against a control; it is
  // not a general network or packet-level guarantee.
  let hits = 0;
  const server = http.createServer((_request, response) => {
    hits += 1;
    response.end("reached");
  });
  // A failed bind is an "error" event, not the listen callback; Node's
  // message for it would repeat the loopback address.
  await new Promise<void>((resolve, reject) => {
    server.once("error", (error) => reject(new Error(`${LOOPBACK_SERVER_FAILED} (${systemErrorCode(error)}).`)));
    server.listen(0, "127.0.0.1", resolve);
  });
  try {
    const { port } = server.address() as AddressInfo;
    const loopbackUrls = [`http://127.0.0.1:${port}/`, `http://localhost:${port}/`];
    // Control: the same isolated launch, except that the host resolver may
    // resolve 127.0.0.1, does reach it.
    const control = await launchLocalChromium(
      ISOLATED_CHROMIUM_ARGS.map((flag) =>
        flag.startsWith(HOST_RESOLVER_FLAG) ? `${flag}, EXCLUDE 127.0.0.1` : flag
      )
    );
    try {
      const continued: string[] = [];
      const page = await guardedPage(control, loopbackUrls.slice(0, 1), continued);
      const response = await page.goto(loopbackUrls[0], { timeout: 15_000 }).catch(() => {
        throw new Error(CONTROL_NAVIGATION_FAILED);
      });
      assert.equal(response?.status(), 200, "control browser reached the loopback server");
      assert.deepEqual(
        continued.map((url) => loopbackUrls.indexOf(url)),
        [0],
        "routing continued the control navigation"
      );
    } finally {
      await control.close();
    }
    const reachedByControl = hits;
    assert.ok(reachedByControl > 0, "control request was received");

    const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
    try {
      const continued: string[] = [];
      const page = await guardedPage(browser, loopbackUrls, continued);
      for (const [index, url] of loopbackUrls.entries()) {
        const failure = await page.goto(url, { timeout: 15_000 }).then(
          () => undefined,
          (error: unknown) => error
        );
        // A route abort or a timeout would also reject; only the resolver
        // rule may refuse these navigations.
        assert.ok(
          failure instanceof Error && failure.message.includes(RESOLVER_FAILURE),
          `loopback navigation #${index} was refused by the host resolver`
        );
      }
      assert.deepEqual(
        continued.map((url) => loopbackUrls.indexOf(url)),
        [0, 1],
        "routing continued both loopback navigations"
      );
      assert.equal(hits, reachedByControl, "no request from the isolated browser reached the server");
    } finally {
      await browser.close();
    }
  } finally {
    server.closeAllConnections();
    await new Promise((resolve) => server.close(resolve));
  }
});

const syntheticPage = (title: string, body = "") =>
  `<!doctype html><html lang="en"><head><title>${title}</title></head><body><main><h1>${title}</h1>${body}</main></body></html>`;

/**
 * A page in a context that, like every self-test context, blocks service
 * workers and WebSockets, fulfils only the given in-memory pages (with status
 * 200 unless `statuses` gives another) and aborts every other request.
 */
async function inMemoryPage(
  browser: Browser,
  pages: Readonly<Record<string, string>>,
  statuses: Readonly<Record<string, number>> = {}
): Promise<Page> {
  const context = await browser.newContext({ serviceWorkers: "block" });
  await context.route("**/*", (route) => {
    const url = route.request().url();
    const body = pages[url];
    return body === undefined
      ? route.abort()
      : route.fulfill({ status: statuses[url] ?? 200, contentType: "text/html", body });
  });
  await context.routeWebSocket(/.*/, (webSocket) => webSocket.close());
  return context.newPage();
}

const HELD_REQUEST_WAIT_MS = 30_000;
const HELD_REQUEST_NOT_MADE = "The synthetic page did not make the request the test holds.";

/**
 * Holds the page's first request for the URL (the caller aborts it). Waiting
 * for it fails after 30 s with a fixed message, so a request that is never
 * made cannot hang the verifier before its cleanup runs.
 */
async function holdFirstRequest(page: Page, url: string): Promise<{ held: Promise<Route> }> {
  let capture: (route: Route) => void = () => undefined;
  const request = new Promise<Route>((resolve) => {
    capture = resolve;
  });
  await page.route(url, (route) => capture(route));
  let timer: NodeJS.Timeout | undefined;
  const timeout = new Promise<never>((_resolve, reject) => {
    timer = setTimeout(() => reject(new Error(HELD_REQUEST_NOT_MADE)), HELD_REQUEST_WAIT_MS);
  });
  const held = Promise.race([request, timeout]).finally(() => clearTimeout(timer));
  // Rejections surface where the test awaits it.
  held.catch(() => undefined);
  return { held };
}

/**
 * Wraps a page or context so the given members replace the real ones and
 * every other method stays bound to the real object. The tests use it to act
 * at exact points of a scan, which a page script could not time reliably.
 */
function intercept<T extends object>(target: T, overrides: Partial<Record<keyof T, unknown>>): T {
  return new Proxy(target, {
    get(real, property) {
      if (Object.prototype.hasOwnProperty.call(overrides, property)) {
        return overrides[property as keyof T];
      }
      const value: unknown = Reflect.get(real, property, real);
      return typeof value === "function" ? value.bind(real) : value;
    },
  });
}

/**
 * What a page-level evaluation made during a scan is, by its argument: the
 * helper's settle check or final check (its in-page functions), or axe-core's
 * own scripts (strings). Recognised by role, not position, so an extra settle
 * pass (e.g. on a slow machine) does not shift a test's trigger point. It
 * relies on the helper's function names `waitForSettledRendering` and
 * `roundTrip`: renaming either makes these tests fail (an `other` evaluation,
 * or a change never made), never pass.
 */
type EvaluationPhase = "settle" | "axe" | "final" | "other";
function evaluationPhase(script: unknown): EvaluationPhase {
  if (typeof script === "string") {
    return "axe";
  }
  if (typeof script === "function") {
    if (script.name === "waitForSettledRendering") {
      return "settle";
    }
    if (script.name === "roundTrip") {
      return "final";
    }
  }
  return "other";
}

type PhaseCounts = Record<EvaluationPhase, number>;

/**
 * Wraps a page to count its page-level evaluations by phase and, if given, to
 * run `act` once, right after evaluation number `nth` of `phase` returns.
 */
function recordsPhases(
  page: Page,
  trigger?: { phase: EvaluationPhase; nth: number; act: () => Promise<unknown> }
): { page: Page; phases: () => PhaseCounts; acted: () => boolean } {
  const counts: PhaseCounts = { settle: 0, axe: 0, final: 0, other: 0 };
  let acted = false;
  const wrapped = intercept(page, {
    evaluate: async (...args: unknown[]) => {
      const phase = evaluationPhase(args[0]);
      counts[phase] += 1;
      const result: unknown = await Reflect.apply(page.evaluate, page, args);
      if (trigger && !acted && phase === trigger.phase && counts[phase] === trigger.nth) {
        acted = true;
        await trigger.act();
      }
      return result;
    },
  });
  return { page: wrapped, phases: () => ({ ...counts }), acted: () => acted };
}

/** axe-core has been injected and has checked for runPartial; it scans the frames next. */
const AXE_SCANNING = { phase: "axe", nth: 2 } as const;

/**
 * Wraps a page to run `act` once, just before the first page-level evaluation
 * after @axe-core/playwright closed the temporary page it merges results on:
 * the helper's final check, once axe has returned.
 */
function actsAfterScan(
  page: Page,
  act: () => Promise<unknown>
): { page: Page; scannerFinished: () => boolean; evaluationsAfterScan: () => number } {
  const context = page.context();
  let temporaryClosed = false;
  let acted = false;
  let evaluationsAfterScan = 0;
  const wrapped = intercept(page, {
    context: () =>
      intercept(context, {
        newPage: async () => {
          const temporary = await context.newPage();
          return intercept(temporary, {
            close: async (...args: unknown[]) => {
              await Reflect.apply(temporary.close, temporary, args);
              temporaryClosed = true;
            },
          });
        },
      }),
    evaluate: async (...args: unknown[]) => {
      if (temporaryClosed) {
        evaluationsAfterScan += 1;
        if (!acted) {
          acted = true;
          await act();
        }
      }
      return Reflect.apply(page.evaluate, page, args);
    },
  });
  return { page: wrapped, scannerFinished: () => temporaryClosed, evaluationsAfterScan: () => evaluationsAfterScan };
}

const FIRST_URL = `${FIXTURE_ORIGIN}/first`;
const SECOND_URL = `${FIXTURE_ORIGIN}/second`;
const FRAMED_URL = `${FIXTURE_ORIGIN}/framed`;
const FRAME_A_URL = `${FIXTURE_ORIGIN}/frame-a`;
const FRAME_B_URL = `${FIXTURE_ORIGIN}/frame-b`;
const FAILING_FRAME_URL = `${FIXTURE_ORIGIN}/failing-frame`;
const FAILING_FRAMED_URL = `${FIXTURE_ORIGIN}/failing-framed`;
const HELD_FRAME_URL = `${FIXTURE_ORIGIN}/held-frame`;
const BLANK_FRAMED_URL = `${FIXTURE_ORIGIN}/blank-framed`;
const LOADING_FRAMED_URL = `${FIXTURE_ORIGIN}/loading-framed`;
const LAZY_FRAMED_URL = `${FIXTURE_ORIGIN}/lazy-framed`;
const PARSING_FRAMED_URL = `${FIXTURE_ORIGIN}/parsing-framed`;
const PARSING_FRAME_URL = `${FIXTURE_ORIGIN}/parsing-frame`;
const HELD_SCRIPT_URL = `${FIXTURE_ORIGIN}/held-script.js`;
const BLOCKED_FRAMED_URL = `${FIXTURE_ORIGIN}/blocked-framed`;
const FADE_FRAMED_URL = `${FIXTURE_ORIGIN}/fade-framed`;
const FADE_FRAME_URL = `${FIXTURE_ORIGIN}/fade-frame`;
const SHADOW_FADE_URL = `${FIXTURE_ORIGIN}/shadow-fade`;
const BLOCKED_FRAME_URL = `${FIXTURE_ORIGIN}/blocked-frame`;
const SERVED_ERROR_FRAMED_URL = `${FIXTURE_ORIGIN}/served-error-framed`;
const SERVED_ERROR_FRAME_URL = `${FIXTURE_ORIGIN}/served-error-frame`;
/** Another site than the fixture origin, so Chromium runs its frame out of process. */
const CROSS_SITE_ORIGIN = "https://cross-site-selftest.invalid";
const CROSS_SITE_FRAMED_URL = `${FIXTURE_ORIGIN}/cross-site-framed`;
const CROSS_SITE_FRAME_URL = `${CROSS_SITE_ORIGIN}/frame`;
/**
 * Runs each site's frames in their own process, as desktop Chrome does by
 * default; the headless browser the verifier launches does not without it.
 */
const SITE_PER_PROCESS_FLAG = "--site-per-process";
const OBJECT_FRAMED_URL = `${FIXTURE_ORIGIN}/object-framed`;
const EMBED_FRAMED_URL = `${FIXTURE_ORIGIN}/embed-framed`;
const SVG_OBJECT_FRAMED_URL = `${FIXTURE_ORIGIN}/svg-object-framed`;
const OPEN_SHADOW_FRAMED_URL = `${FIXTURE_ORIGIN}/open-shadow-framed`;
const CLOSED_SHADOW_FRAMED_URL = `${FIXTURE_ORIGIN}/closed-shadow-framed`;
const CLOSED_OUTER_SHADOW_FRAMED_URL = `${FIXTURE_ORIGIN}/closed-outer-shadow-framed`;
const SYNTHETIC_SVG_URL = `${FIXTURE_ORIGIN}/synthetic.svg`;
const HELD_STYLE_URL = `${FIXTURE_ORIGIN}/held-style`;
const HELD_CSS_URL = `${FIXTURE_ORIGIN}/held-style.css`;
/**
 * Where a link on the held-style page whose address is a no-break space
 * alone points: browsers strip only ASCII whitespace from an address.
 */
const NO_BREAK_SPACE_CSS_URL = `${FIXTURE_ORIGIN}/%C2%A0`;
/**
 * A page with the held style sheet whose link's load handler moves its clock
 * to a time the test gives (see PAGE_CLOCK_SCRIPT).
 */
const LATE_SETTLE_URL = `${FIXTURE_ORIGIN}/late-settle`;
/** A page whose script removes its link to the held style sheet while it loads. */
const REMOVED_LINK_URL = `${FIXTURE_ORIGIN}/removed-link`;
/** A page whose link to the held style sheet the test makes fail while it loads. */
const FAILED_LINK_URL = `${FIXTURE_ORIGIN}/failed-link`;
/** A page whose link to the style sheet has an integrity value that does not match it. */
const INTEGRITY_LINK_URL = `${FIXTURE_ORIGIN}/integrity-link`;
/** A well-formed SHA-256 integrity value that matches no style sheet the tests serve. */
const MISMATCHED_INTEGRITY = `sha256-${"A".repeat(43)}=`;
/**
 * A page whose link's load event a script stops at the document (see
 * HOLD_LINK_LOAD_SCRIPT), or whose link's style sheet a script gives an
 * @import once the link has loaded.
 */
const HELD_LOAD_URL = `${FIXTURE_ORIGIN}/held-load`;
/**
 * A first settle check budget past the step's 12 s reply limit: only the
 * check's own timer can then end its wait before the step stops waiting.
 * Also how far a test moves the page's clock to put a check past its
 * deadline, whatever its budget.
 */
const BEYOND_REPLY_LIMIT_MS = 60_000;
/** The delay of the timer the helper's settle check sets to look again. */
const SETTLE_RECHECK_MS = 250;
const OUTER_CSS_URL = `${FIXTURE_ORIGIN}/outer-style.css`;
/**
 * A style sheet on another origin than the page's, served without CORS
 * headers, so the page cannot read its rules.
 */
const CROSS_ORIGIN_CSS_URL = `${CROSS_SITE_ORIGIN}/outer-style.css`;
const REPLACED_CSS_URL = `${FIXTURE_ORIGIN}/replaced-style.css`;
/** A previous style sheet whose address ends with the held one's path. */
const THEMED_CSS_URL = `${FIXTURE_ORIGIN}/themes/held-style.css`;
const ROUTE_CHANGE_URL = `${FIXTURE_ORIGIN}/app/route-page`;
const RELATIVE_CSS_URL = `${FIXTURE_ORIGIN}/app/relative-style.css`;
const RELATIVE_UP_CSS_URL = `${FIXTURE_ORIGIN}/app/relative-up.css`;
const LATE_STYLE_FRAMED_URL = `${FIXTURE_ORIGIN}/late-style-framed`;
const LATE_STYLE_FRAME_URL = `${FIXTURE_ORIGIN}/late-style-frame`;
const UNLOADED_STYLES_URL = `${FIXTURE_ORIGIN}/unloaded-styles`;
const UNMATCHED_MEDIA_URL = `${FIXTURE_ORIGIN}/unmatched-media`;
const UNMATCHED_MEDIA_CSS = `${FIXTURE_ORIGIN}/unmatched-*.css`;
const SERVED_AS_HTML_CSS_URL = `${FIXTURE_ORIGIN}/served-as-html.css`;
const SKIPPED_IMPORTS_URL = `${FIXTURE_ORIGIN}/skipped-imports`;
const SKIPPED_IMPORT_CSS_URL = `${FIXTURE_ORIGIN}/skipped-import.css`;
const CYCLE_IMPORTS_URL = `${FIXTURE_ORIGIN}/cycle-imports`;
const RELATIVE_CYCLE_URL = `${FIXTURE_ORIGIN}/relative-cycle`;
/** In a directory of its own, so its relative import resolves differently from the page. */
const RELATIVE_CYCLE_CSS_URL = `${FIXTURE_ORIGIN}/styles/cycle-relative.css`;
const CYCLE_A_CSS_URL = `${FIXTURE_ORIGIN}/styles/cycle-a.css`;
const CYCLE_B_CSS_URL = `${FIXTURE_ORIGIN}/styles/cycle-b.css`;
const UNPARSABLE_IMPORT_URL = "http://[unparsable-import";
const SCROLL_REVEAL_URL = `${FIXTURE_ORIGIN}/scroll-reveal`;
const BROWSER_ERROR_PAGE_SCHEME = "chrome-error:";

const framedPage = (title: string, frameUrl: string) =>
  syntheticPage(title, `<iframe title="Synthetic frame" src="${frameUrl}"></iframe>`);

/**
 * A page whose iframe sits inside nested shadow roots of the given modes,
 * outermost first. A classic inline script builds them inside main.
 */
const shadowFramedPage = (title: string, modes: readonly ("open" | "closed")[], frameUrl: string) =>
  syntheticPage(
    title,
    "<script>" +
      "let parent = document.currentScript.parentNode;" +
      `for (const mode of ${JSON.stringify(modes)}) {` +
      ' const host = document.createElement("div"); parent.append(host); parent = host.attachShadow({ mode });' +
      "}" +
      ' const frame = document.createElement("iframe"); frame.title = "Synthetic frame";' +
      ` frame.src = ${JSON.stringify(frameUrl)}; parent.append(frame);` +
      "</script>"
  );

/** A frame document with an unnamed button (`button-name`, critical). */
const FAILING_FRAME =
  '<!doctype html><html lang="en"><head><title>Failing frame</title></head><body><button></button></body></html>';

/** A synthetic SVG image document. */
const SYNTHETIC_SVG =
  '<svg xmlns="http://www.w3.org/2000/svg" width="80" height="40"><text x="4" y="20">Synthetic</text></svg>';

function childFrame(page: Page): Frame {
  const child = page.frames().find((frame) => frame !== page.mainFrame());
  assert.ok(child, "the synthetic page has a child frame");
  return child;
}

/** Playwright pages are event emitters at runtime; the public types omit listenerCount. */
const watchListeners = (page: Page): number =>
  WATCHED_EVENTS.reduce(
    (total, event) =>
      total + (page as unknown as { listenerCount(event: string): number }).listenerCount(event),
    0
  );

test("a navigation of the page or a frame, a frame added or removed, or a closed page during the scan fails it", async () => {
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    const page = await inMemoryPage(browser, {
      [FIRST_URL]: syntheticPage("First"),
      [SECOND_URL]: syntheticPage("Second"),
      [FRAMED_URL]: framedPage("Framed", FRAME_A_URL),
      [FRAME_A_URL]: syntheticPage("Frame A"),
      [FRAME_B_URL]: syntheticPage("Frame B"),
    });
    const baseline = watchListeners(page);
    const assertListenersRemoved = (what: string) =>
      assert.equal(watchListeners(page), baseline, `frame listeners removed (${what})`);

    // Controls: without a change both pages scan cleanly.
    for (const url of [FIRST_URL, FRAMED_URL]) {
      await page.goto(url);
      assert.equal(hasBlockingFindings(await runAccessibilityScan(page)), false, "control scan is clean");
      assertListenersRemoved("control");
    }

    // Each change is made twice: once already reported when the settle check
    // returns, so axe must never start; and once axe is running. Then a
    // document change removes the injected scanner, which fails and is
    // reported as the change; a same-document change in the page is reported
    // before axe returns, so the helper fails the scan without its final
    // check. A frame change can be caught by either, depending on how far
    // axe has got with that frame. Changes reported only with the final
    // check's reply are shown below and by the cross-site frame test.
    type CaughtBy = "scanner" | "helper" | "either";
    const changes: [string, string, () => Promise<unknown>, CaughtBy][] = [
      ["another document", FIRST_URL, () => page.goto(SECOND_URL), "scanner"],
      // A client-side route change (e.g. a router redirect) keeps the document.
      [
        "same-document route change",
        FIRST_URL,
        () => page.evaluate(() => history.pushState(null, "", "/second-view")),
        "helper",
      ],
      [
        "same-document fragment change",
        FIRST_URL,
        () => page.evaluate(() => (location.hash = "details")),
        "helper",
      ],
      [
        "same-document route change back to the same URL",
        FIRST_URL,
        () =>
          page.evaluate(() => {
            history.pushState(null, "", "/second-view");
            history.replaceState(null, "", "/first");
          }),
        "helper",
      ],
      ["a child frame navigates", FRAMED_URL, () => childFrame(page).goto(FRAME_B_URL), "either"],
      [
        "a frame is added",
        FIRST_URL,
        () =>
          page.evaluate(() => {
            const frame = document.createElement("iframe");
            frame.title = "Synthetic added frame";
            document.querySelector("main")?.append(frame);
          }),
        "either",
      ],
      [
        "a frame is removed",
        FRAMED_URL,
        () => page.evaluate(() => document.querySelector("iframe")?.remove()),
        "either",
      ],
    ];
    for (const [what, url, change, caughtBy] of changes) {
      await page.goto(url);
      const before = recordsPhases(page, { phase: "settle", nth: 1, act: change });
      await assert.rejects(runAccessibilityScan(before.page), { message: NAVIGATED }, what);
      assert.equal(before.acted(), true, `the change was made after the settle check (${what})`);
      assert.deepEqual(
        before.phases(),
        { settle: 1, axe: 0, final: 0, other: 0 },
        `the scanner never started after the change (${what})`
      );
      assertListenersRemoved(what);

      await page.goto(url);
      const during = recordsPhases(page, { ...AXE_SCANNING, act: change });
      await assert.rejects(runAccessibilityScan(during.page), { message: NAVIGATED }, `${what} during the scan`);
      assert.equal(during.acted(), true, `the change was made while axe was running (${what})`);
      const { final, other } = during.phases();
      assert.equal(other, 0, `every evaluation is the settle check, axe's or the final check (${what})`);
      if (caughtBy === "scanner") {
        assert.equal(final, 0, `the scanner failed, no final check (${what})`);
      } else if (caughtBy === "helper") {
        assert.equal(final, 0, `the change was reported before axe returned, no final check (${what})`);
      }
      assertListenersRemoved(`${what} during the scan`);
    }

    // A same-document route change reported only with the final check's
    // reply fails the scan too.
    await page.goto(FIRST_URL);
    const atFinalCheck = recordsPhases(page, {
      phase: "final",
      nth: 1,
      act: () => page.evaluate(() => history.pushState(null, "", "/second-view")),
    });
    await assert.rejects(runAccessibilityScan(atFinalCheck.page), { message: NAVIGATED }, "a change at the final check");
    assert.equal(atFinalCheck.acted(), true, "the route changed once the final check returned");
    assert.equal(atFinalCheck.phases().final, 1, "the final check ran and caught the change");
    assertListenersRemoved("a change at the final check");

    // The page closes after the scanner collected its results and closed its
    // temporary page, before the helper's final check: never a pass.
    await page.goto(FIRST_URL);
    const context = page.context();
    const closesAfterScan = actsAfterScan(page, () => page.close());
    await assert.rejects(runAccessibilityScan(closesAfterScan.page), { message: NAVIGATED });
    assert.equal(closesAfterScan.scannerFinished(), true, "the scanner finished and closed its temporary page");
    assert.equal(closesAfterScan.evaluationsAfterScan(), 1, "only the helper's final check ran after that");
    assertListenersRemoved("closed page");

    // The page closes as the helper's final check returns: a close reported
    // with that reply fails the scan too.
    const another = await context.newPage();
    await another.goto(FIRST_URL);
    const closesAtFinalCheck = recordsPhases(another, { phase: "final", nth: 1, act: () => another.close() });
    await assert.rejects(runAccessibilityScan(closesAtFinalCheck.page), { message: NAVIGATED });
    assert.equal(closesAtFinalCheck.acted(), true, "the page closed once the final check returned");
  } finally {
    await browser.close();
  }
});

/**
 * How long the crash test waits to open its debugging session, and then for
 * Playwright to report the renderer crash (both well inside the scan's 45 s).
 */
const CRASH_STEP_WAIT_MS = 10_000;
const CRASH_SESSION_NOT_OPENED = "The crash test could not open its debugging session in time.";

/** How far the crash test's setup got; a failure names its step, never its error. */
const CRASH_STEPS = {
  session: "opening its debugging session",
  report: "waiting for Playwright to report the crash",
  done: "crashed",
} as const;

test("a page whose renderer crashes once axe has returned fails as a page that could not be checked again, not as a change", async () => {
  // Playwright reports a renderer crash with a "crash" event alone: no frame
  // event, and the page is not closed. The helper's final round trip then
  // fails, so the results cannot be confirmed to describe the page state.
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    const page = await inMemoryPage(browser, { [FIRST_URL]: syntheticPage("First") });
    await page.goto(FIRST_URL);
    assert.equal(hasBlockingFindings(await runAccessibilityScan(page)), false, "control: the page scans clean");

    const frameEvents: string[] = [];
    const watched = page as unknown as { on(event: string, listener: () => void): unknown };
    for (const event of WATCHED_EVENTS) watched.on(event, () => frameEvents.push(event));
    const baseline = watchListeners(page);
    let reached: string = CRASH_STEPS.session;
    const crashesAfterScan = actsAfterScan(page, async () => {
      const cdp = await withinLimit(
        () => page.context().newCDPSession(page),
        CRASH_STEP_WAIT_MS,
        CRASH_SESSION_NOT_OPENED
      );
      reached = CRASH_STEPS.report;
      // Registered just before the crash is sent and awaited right after, so
      // it cannot reject with nothing waiting for it.
      const reported = page.waitForEvent("crash", { timeout: CRASH_STEP_WAIT_MS });
      // Chromium may never reply to the command that crashes the page.
      cdp.send("Page.crash").catch(() => undefined);
      await reported;
      reached = CRASH_STEPS.done;
    });
    await assert.rejects(
      runAccessibilityScan(crashesAfterScan.page),
      isFixedError(FINAL_CHECK_FAILED, "a renderer crash after the scan")
    );
    assert.equal(
      reached,
      CRASH_STEPS.done,
      `the page crashed once the scanner closed its temporary page (setup stopped while ${reached})`
    );
    assert.equal(crashesAfterScan.evaluationsAfterScan(), 1, "only the helper's final check ran after that");
    assert.equal(page.isClosed(), false, "the crashed page is not reported as closed");
    assert.deepEqual(frameEvents, [], "the crash produced no frame event");
    assert.equal(watchListeners(page), baseline, "frame listeners removed");
  } finally {
    await browser.close();
  }
});

test("a frame replaced by a failing document, added without loading or removed after axe collected the frames fails the scan", async () => {
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    const page = await inMemoryPage(browser, {
      [FRAMED_URL]: framedPage("Framed", FRAME_A_URL),
      [FAILING_FRAMED_URL]: framedPage("Failing framed", FAILING_FRAME_URL),
      [FRAME_A_URL]: syntheticPage("Frame A"),
      [FAILING_FRAME_URL]: FAILING_FRAME,
    });

    // Controls: the clean frame scans clean; the failing frame blocks.
    await page.goto(FRAMED_URL);
    assert.equal(hasBlockingFindings(await runAccessibilityScan(page)), false, "the clean frame scans clean");
    await page.goto(FAILING_FRAMED_URL);
    assert.equal(hasBlockingFindings(await runAccessibilityScan(page)), true, "the failing frame blocks");

    // axe collects every frame's results, then opens a temporary page to
    // merge them; the frame is replaced just before that page opens.
    await page.goto(FRAMED_URL);
    const child = childFrame(page);
    const context = page.context();
    let replaced = false;
    const replacesBeforeMerge = intercept(page, {
      context: () =>
        intercept(context, {
          newPage: async () => {
            await child.goto(FAILING_FRAME_URL);
            replaced = true;
            return context.newPage();
          },
        }),
    });
    await assert.rejects(runAccessibilityScan(replacesBeforeMerge), { message: NAVIGATED }, "a frame replaced before the merge");
    assert.equal(replaced, true, "the frame was replaced after axe collected the frames' results");
    assert.ok(child.url() === FAILING_FRAME_URL, "the frame now shows the failing document");

    // A frame added at the same point whose document never arrives commits no
    // navigation, so only the frame being attached shows the change.
    await page.goto(FRAMED_URL);
    const { held: heldRequest } = await holdFirstRequest(page, HELD_FRAME_URL);
    let added = false;
    const addsBeforeMerge = intercept(page, {
      context: () =>
        intercept(context, {
          newPage: async () => {
            await page.evaluate((src) => {
              const frame = document.createElement("iframe");
              frame.title = "Synthetic added frame";
              frame.src = src;
              document.querySelector("main")?.append(frame);
            }, HELD_FRAME_URL);
            await heldRequest;
            added = true;
            return context.newPage();
          },
        }),
    });
    await assert.rejects(runAccessibilityScan(addsBeforeMerge), { message: NAVIGATED }, "a frame added before the merge");
    assert.equal(added, true, "the frame was added after axe collected the frames' results");
    assert.equal(page.frames().length, 3, "the page now has the added frame");
    assert.ok(
      page.frames().every((frame) => frame.url() !== HELD_FRAME_URL),
      "the added frame's document never loaded"
    );
    await (await heldRequest).abort();

    // A frame removed at the same point leaves results for a frame that is
    // gone, and axe no longer touches the page: the removal is reported
    // before axe returns, so the helper fails the scan without its final
    // check.
    await page.goto(FRAMED_URL);
    const recorded = recordsPhases(page);
    let removed = false;
    const removesBeforeMerge = intercept(recorded.page, {
      context: () =>
        intercept(context, {
          newPage: async () => {
            await page.evaluate(() => document.querySelector("iframe")?.remove());
            removed = true;
            return context.newPage();
          },
        }),
    });
    await assert.rejects(runAccessibilityScan(removesBeforeMerge), { message: NAVIGATED }, "a frame removed before the merge");
    assert.equal(removed, true, "the frame was removed after axe collected the frames' results");
    assert.equal(page.frames().length, 1, "the page has no frame left");
    assert.equal(recorded.phases().final, 0, "the removal was reported before axe returned, no final check");
  } finally {
    await browser.close();
  }
});

test("a cross-site frame that changes after axe collected the frames fails the scan, though Chromium reports the change on the frame's own connection", async () => {
  const browser = await launchLocalChromium([...ISOLATED_CHROMIUM_ARGS, SITE_PER_PROCESS_FLAG]);
  try {
    const page = await inMemoryPage(browser, {
      [CROSS_SITE_FRAMED_URL]: framedPage("Cross-site framed", CROSS_SITE_FRAME_URL),
      [CROSS_SITE_FRAME_URL]: syntheticPage("Cross-site frame"),
    });
    await page.goto(CROSS_SITE_FRAMED_URL);
    const child = childFrame(page);
    assert.ok(child.url() === CROSS_SITE_FRAME_URL, "the frame shows the cross-site document");
    const { targetInfos } = await withinLimit(
      async () => {
        const cdp = await browser.newBrowserCDPSession();
        try {
          return await cdp.send("Target.getTargets");
        } finally {
          await cdp.detach();
        }
      },
      FLAG_CHECK_LIMIT_MS,
      "Chromium did not list its targets in time."
    );
    assert.ok(
      targetInfos.some((target) => target.type === "iframe" && target.url === CROSS_SITE_FRAME_URL),
      "Chromium runs the cross-site frame out of process"
    );

    // Chromium sends an out-of-process frame's events on that frame's own
    // connection, so they can arrive after the page's reply. To make that
    // order certain, the wrapper holds the frame's navigation events until the
    // frame next replies to the helper.
    const context = page.context();
    const heldEvents: (() => void)[] = [];
    let holding = false;
    let released = 0;
    const listeners = new Map<unknown, (frame: Frame) => void>();
    const holdsFrameEvents = (handler: (frame: Frame) => void) => {
      const listener = (frame: Frame) => {
        if (holding && frame === child) {
          heldEvents.push(() => handler(frame));
        } else {
          handler(frame);
        }
      };
      listeners.set(handler, listener);
      return listener;
    };
    const scanWith = (change: () => Promise<unknown>) => {
      const wrapped: Page = intercept(page, {
        on: (event: string, handler: (frame: Frame) => void) => {
          Reflect.apply(page.on, page, [event, event === FRAME_NAVIGATED ? holdsFrameEvents(handler) : handler]);
          return wrapped;
        },
        off: (event: string, handler: (frame: Frame) => void) => {
          const listener = event === FRAME_NAVIGATED ? (listeners.get(handler) ?? handler) : handler;
          Reflect.apply(page.off, page, [event, listener]);
          return wrapped;
        },
        frames: () =>
          page.frames().map((frame) =>
            frame === child
              ? intercept(frame, {
                  evaluate: async (...args: unknown[]) => {
                    const result: unknown = await Reflect.apply(frame.evaluate, frame, args);
                    holding = false;
                    released += heldEvents.length;
                    heldEvents.splice(0).forEach((deliver) => deliver());
                    return result;
                  },
                })
              : frame
          ),
        context: () =>
          intercept(context, {
            newPage: async () => {
              holding = true;
              await change();
              return context.newPage();
            },
          }),
      });
      return runAccessibilityScan(wrapped);
    };

    // Control: with the frame unchanged the wrapped scan passes.
    const baseline = watchListeners(page);
    assert.equal(hasBlockingFindings(await scanWith(async () => undefined)), false, "control: the unchanged frame scans clean");
    assert.equal(released, 0, "control: no frame event was held");

    // axe collects every frame's results, then opens a temporary page to
    // merge them; the frame changes its address just before that page opens.
    await assert.rejects(
      scanWith(() => child.evaluate(() => history.pushState(null, "", `${location.pathname}?moved`))),
      { message: NAVIGATED },
      "a cross-site frame changed before the merge"
    );
    assert.ok(child.url() === `${CROSS_SITE_FRAME_URL}?moved`, "the frame changed its address");
    assert.ok(released > 0, "the frame's navigation event was held until the frame's own reply");
    assert.equal(watchListeners(page), baseline, "frame listeners removed");
  } finally {
    await browser.close();
  }
});

test("a frame that has not loaded its document when the scan ends fails it", async () => {
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    const page = await inMemoryPage(browser, {
      [BLANK_FRAMED_URL]: syntheticPage("Blank framed", '<iframe title="Synthetic blank frame"></iframe>'),
      [LOADING_FRAMED_URL]: framedPage("Loading framed", HELD_FRAME_URL),
      [LAZY_FRAMED_URL]: syntheticPage(
        "Lazy framed",
        `<div style="height:20000px"></div><iframe title="Synthetic lazy frame" loading="lazy" src="${FAILING_FRAME_URL}"></iframe>`
      ),
      [FAILING_FRAME_URL]: FAILING_FRAME,
    });

    // Control: a frame with no document to load scans cleanly.
    await page.goto(BLANK_FRAMED_URL);
    assert.equal(hasBlockingFindings(await runAccessibilityScan(page)), false, "a blank frame scans clean");

    // The frame's document never arrives, so nothing in it can be scanned.
    const { held: heldRequest } = await holdFirstRequest(page, HELD_FRAME_URL);
    await page.goto(LOADING_FRAMED_URL, { waitUntil: "domcontentloaded" });
    await heldRequest;
    await assert.rejects(runAccessibilityScan(page), { message: FRAME_NOT_LOADED });
    assert.equal(page.frames().length, 2, "the page has its frame");
    assert.ok(
      page.frames().every((frame) => frame.url() !== HELD_FRAME_URL),
      "the frame's document never loaded"
    );
    await (await heldRequest).abort();

    // A lazy frame far below the viewport does not load until it nears it.
    await page.goto(LAZY_FRAMED_URL);
    await assert.rejects(runAccessibilityScan(page), { message: FRAME_NOT_LOADED }, "lazy frame not loaded");
    // Brought into view, it loads and its content is scanned.
    await page.locator("iframe").scrollIntoViewIfNeeded();
    await page.frameLocator("iframe").locator("button").waitFor();
    const lazySummary = await runAccessibilityScan(page);
    assert.ok(
      lazySummary.blocking.some((finding) => finding.ruleId === "button-name"),
      "the lazy frame's content is scanned once loaded"
    );
  } finally {
    await browser.close();
  }
});

test("a direct axe control scan that does not return in time closes its browser and fails with a fixed message", async () => {
  const stubs: { name: string; analyze: (page: Page) => () => Promise<AxeScanResults> }[] = [
    { name: "a scan that ignores the browser closing", analyze: () => () => new Promise<never>(() => undefined) },
    {
      name: "a scan waiting on the page, which closing the browser rejects",
      analyze: (page) => () => page.evaluate(() => new Promise<never>(() => undefined)),
    },
  ];
  for (const { name, analyze } of stubs) {
    const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
    let guard: NodeJS.Timeout | undefined;
    try {
      const page = await inMemoryPage(browser, {});
      const outcome = await Promise.race([
        analyzeWithin(browser, page, 50, analyze(page)).then(
          () => "returned",
          (error: unknown) => (error instanceof Error ? error.message : "rejected without an Error")
        ),
        new Promise<string>((resolve) => {
          guard = setTimeout(() => resolve("still waiting after 10 s"), 10_000);
        }),
      ]);
      assert.equal(outcome, DIRECT_SCAN_TIMED_OUT, `${name}: fails with the fixed message once its limit passes`);
      assert.equal(browser.isConnected(), false, `${name}: the browser was closed`);
    } finally {
      clearTimeout(guard);
      await browser.close();
    }
  }
});

test("a direct axe control scan that returns or fails at or after its limit, before its timer has run, closes its browser and fails with the fixed message", async (t) => {
  // The scan ends at once, so the 1 s timer never runs: only the clock, which
  // the scan moves, shows that the limit has passed.
  let clock = 0;
  t.mock.method(performance, "now", () => clock);
  const results = {} as AxeScanResults;
  const cases = [
    { name: "results just before the limit", at: 999, fails: false, late: false },
    { name: "an error just before the limit", at: 999, fails: true, late: false },
    { name: "results at the limit", at: 1_000, fails: false, late: true },
    { name: "an error at the limit", at: 1_000, fails: true, late: true },
    { name: "results after the limit", at: 1_001, fails: false, late: true },
    { name: "an error after the limit", at: 1_001, fails: true, late: true },
    // Ends just before the limit, but the clock passes it before the outcome is handled.
    { name: "results handled after the limit", at: 999, movesTo: 1_000, fails: false, late: true },
    { name: "an error handled after the limit", at: 999, movesTo: 1_000, fails: true, late: true },
  ];
  const runs = [0, 5_000].flatMap((start) => cases.map((run) => ({ ...run, start })));
  for (const { start, name, at, movesTo, fails, late } of runs) {
    clock = start;
    let closeCalls = 0;
    let closed = false;
    const browser = {
      close: () => {
        closeCalls += 1;
        return new Promise<void>((resolve) =>
          setImmediate(() => {
            closed = true;
            resolve();
          })
        );
      },
    } as unknown as Browser;
    const analyze = async (): Promise<AxeScanResults> => {
      clock = start + at;
      if (movesTo !== undefined) {
        queueMicrotask(() => {
          clock = start + movesTo;
        });
      }
      if (fails) throw new Error("synthetic scanner failure");
      return results;
    };
    const outcome = await analyzeWithin(browser, {} as Page, 1_000, analyze).then(
      (value) => (value === results ? "results" : "other results"),
      (error: unknown) => `${error instanceof Error ? error.message : "rejected without an Error"} (closed: ${closed})`
    );
    const expected = late
      ? `${DIRECT_SCAN_TIMED_OUT} (closed: true)`
      : fails
        ? "synthetic scanner failure (closed: false)"
        : "results";
    const label = `from ${start} ms, ${name}`;
    assert.equal(outcome, expected, `${label}: ${late ? "fails once its browser has closed" : "keeps its own outcome"}`);
    assert.equal(closeCalls, late ? 1 : 0, `${label}: ${late ? "closes the browser once" : "leaves the browser open"}`);
  }

  clock = 0;
  let openCloseCalls = 0;
  const openBrowser = {
    close: async () => {
      openCloseCalls += 1;
    },
  } as unknown as Browser;
  const lookalike = new Error(DIRECT_SCAN_TIMED_OUT);
  await assert.rejects(
    analyzeWithin(openBrowser, {} as Page, 1_000, async () => {
      clock = 999;
      throw lookalike;
    }),
    (error: unknown) => error === lookalike,
    "a scan's own error in time, with the fixed message, is returned as it is"
  );
  assert.equal(openCloseCalls, 0, "and its browser is left open");

  clock = 0;
  let failedCloseCalls = 0;
  const failingBrowser = {
    close: () => {
      failedCloseCalls += 1;
      return new Promise<void>((_, reject) => setImmediate(() => reject(new Error("synthetic close failure"))));
    },
  } as unknown as Browser;
  await assert.rejects(
    analyzeWithin(failingBrowser, {} as Page, 1_000, async () => {
      clock = 1_000;
      return results;
    }),
    { message: DIRECT_SCAN_TIMED_OUT },
    "a late scan whose browser fails to close still fails with the fixed message"
  );
  assert.equal(failedCloseCalls, 1, "after one close attempt");
});

test("the hostile scanner error page makes axe itself fail with the page's text", async () => {
  // Control for the rendered scenario, which passes only if none of this text
  // is reported: it shows the raw error does carry it. Checked by inclusion
  // only, so the text is never printed.
  const fixture = FIXTURES["hostile-scanner-error"];
  const planted = CANARY_VALUES.filter((canary) => fixture.includes(canary));
  // Four in the error's message and one as its name.
  assert.equal(planted.length, 5, "the page plants five canaries in its error");
  assert.ok(planted.includes("CANARY-NAME-41aa"), "the page plants a canary as the error's name");
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    const url = `${FIXTURE_ORIGIN}/hostile-scanner-error`;
    const page = await inMemoryPage(browser, { [url]: fixture });
    await page.goto(url);
    const raw = await analyzeWithin(browser, page).then(
      () => "",
      (error: unknown) => (error instanceof Error ? `${error.name}\n${error.message}\n${error.stack}` : "")
    );
    assert.ok(raw !== "", "the direct scan fails");
    planted.forEach((canary, index) => {
      assert.ok(raw.includes(canary), `the raw scanner error carries planted canary #${index}`);
    });
  } finally {
    await browser.close();
  }
});

test("a genuine scan result with a rule or its checks removed fails closed", async () => {
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    const url = `${FIXTURE_ORIGIN}/blocking`;
    const page = await inMemoryPage(browser, { [url]: FIXTURES.blocking });
    await page.goto(url);
    const genuine = (await analyzeWithin(browser, page)) as unknown as Record<string, unknown>;

    // Control: the genuine result is accepted and blocks on the missing alt text.
    const summary = summarizeAxeResults(genuine);
    assert.ok(summary.blocking.some((finding) => finding.ruleId === "image-alt"), "image-alt blocks");

    const withoutRule = (rule: string) =>
      Object.fromEntries(
        Object.entries(genuine).map(([key, value]) => [
          key,
          Array.isArray(value) ? value.filter((item: { id?: unknown }) => item.id !== rule) : value,
        ])
      );
    assert.throws(() => summarizeAxeResults(withoutRule("image-alt")), { message: MALFORMED });

    // The violation moved to inapplicable with its nodes, or also listed there.
    const imageAlt = (genuine.violations as { id: string }[]).find((item) => item.id === "image-alt");
    assert.ok(imageAlt, "the genuine result has the image-alt violation");
    const without = withoutRule("image-alt");
    const moved = { ...without, inapplicable: [...(without.inapplicable as unknown[]), imageAlt] };
    assert.throws(() => summarizeAxeResults(moved), { message: MALFORMED }, "moved with its nodes");
    const alsoInapplicable = {
      ...genuine,
      inapplicable: [...(genuine.inapplicable as unknown[]), { ...imageAlt, nodes: [] }],
    };
    assert.throws(() => summarizeAxeResults(alsoInapplicable), { message: MALFORMED }, "listed twice");

    // axe merges results by rule ID before grouping them, so each group lists a rule once.
    for (const group of ["violations", "incomplete", "passes", "inapplicable"]) {
      const ids = ruleIds(genuine[group]);
      assert.equal(new Set(ids).size, ids.length, `the genuine ${group} list each rule once`);
    }
    const repeated = { ...genuine, violations: [...(genuine.violations as unknown[]), imageAlt] };
    assert.throws(() => summarizeAxeResults(repeated), { message: MALFORMED }, "repeated in its group");

    // A pass whose nodes keep their place but lost every check result.
    const passes = genuine.passes as { nodes: Record<string, unknown>[] }[];
    assert.ok(passes.length > 0, "the genuine result has passes");
    const stripped = {
      ...genuine,
      passes: passes.map((rule, index) =>
        index === 0
          ? { ...rule, nodes: rule.nodes.map((checked) => ({ ...checked, any: [], all: [], none: [] })) }
          : rule
      ),
    };
    assert.throws(() => summarizeAxeResults(stripped), { message: MALFORMED }, "checks stripped");
  } finally {
    await browser.close();
  }
});

test("a frame left on the browser's error page fails the scan", async () => {
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    // The frame's request is aborted, so Chromium shows its own error page in
    // the frame; axe would scan that page and count the frame as tested.
    const page = await inMemoryPage(
      browser,
      {
        [BLOCKED_FRAMED_URL]: framedPage("Blocked framed", BLOCKED_FRAME_URL),
        [SERVED_ERROR_FRAMED_URL]: framedPage("Served error framed", SERVED_ERROR_FRAME_URL),
        [SERVED_ERROR_FRAME_URL]: syntheticPage("Not found", "<p>Synthetic not found.</p>"),
      },
      { [SERVED_ERROR_FRAME_URL]: 404 }
    );
    await page.goto(BLOCKED_FRAMED_URL);
    await childFrame(page).waitForURL((url) => url.protocol === BROWSER_ERROR_PAGE_SCHEME, { timeout: 10_000 });
    await assert.rejects(runAccessibilityScan(page), { message: FRAME_NOT_LOADED });

    // Limit: an error page the server sends instead of the intended embed (an
    // HTTP 404 with a body here) is a document like any other and is scanned
    // as it is.
    const [servedError] = await Promise.all([
      page.waitForResponse(SERVED_ERROR_FRAME_URL, { timeout: 10_000 }),
      page.goto(SERVED_ERROR_FRAMED_URL),
    ]);
    assert.equal(servedError.status(), 404, "the frame's response is an HTTP error");
    assert.ok(childFrame(page).url() === SERVED_ERROR_FRAME_URL, "the frame shows the served page");
    assert.equal(
      hasBlockingFindings(await runAccessibilityScan(page)),
      false,
      "a served error page is scanned like any other document"
    );
  } finally {
    await browser.close();
  }
});

test("on an engine other than Chromium a page with any frame fails the scan, and a page without frames is scanned", async () => {
  // Other engines keep a blocked frame's URL, so the step cannot tell a
  // blocked frame from a loaded one there. The wrapper reports another engine
  // (or none) for the same isolated Chromium page.
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    const page = await inMemoryPage(browser, {
      [FRAMED_URL]: framedPage("Framed", FRAME_A_URL),
      [FRAME_A_URL]: syntheticPage("Frame A"),
      [FIRST_URL]: syntheticPage("First"),
    });
    let axeEvaluations = 0;
    const onEngine = (engine: string | null) =>
      intercept(page, {
        context: () =>
          intercept(page.context(), {
            browser: () =>
              engine === null ? null : intercept(browser, { browserType: () => ({ name: () => engine }) }),
          }),
        evaluate: async (...args: unknown[]) => {
          if (evaluationPhase(args[0]) === "axe") {
            axeEvaluations += 1;
          }
          return Reflect.apply(page.evaluate, page, args);
        },
      });

    await page.goto(FRAMED_URL);
    assert.equal(
      hasBlockingFindings(await runAccessibilityScan(onEngine("chromium"))),
      false,
      "control: on Chromium the framed page is scanned"
    );
    assert.ok(axeEvaluations > 0, "control: axe's evaluations are counted");
    for (const engine of ["webkit", "firefox", null]) {
      axeEvaluations = 0;
      await assert.rejects(
        runAccessibilityScan(onEngine(engine)),
        { message: FRAMES_UNCHECKED_ENGINE },
        `a framed page fails on ${engine ?? "an engine Playwright does not report"}`
      );
      assert.equal(axeEvaluations, 0, "axe never started");
    }

    await page.goto(FIRST_URL);
    axeEvaluations = 0;
    assert.equal(
      hasBlockingFindings(await runAccessibilityScan(onEngine("webkit"))),
      false,
      "a page without frames is scanned on any engine"
    );
    assert.ok(axeEvaluations > 0, "axe ran for the page without frames");
  } finally {
    await browser.close();
  }
});

test("a document shown through object or embed fails the scan before axe starts, and the same document in an iframe is scanned", async () => {
  // axe scans only iframe and frame documents: it skips one shown by object
  // or embed without reporting it as untested.
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    const page = await inMemoryPage(browser, {
      [OBJECT_FRAMED_URL]: syntheticPage(
        "Object framed",
        `<object title="Synthetic object" type="text/html" data="${FAILING_FRAME_URL}"></object>`
      ),
      [EMBED_FRAMED_URL]: syntheticPage(
        "Embed framed",
        `<embed title="Synthetic embed" type="text/html" src="${FAILING_FRAME_URL}">`
      ),
      [SVG_OBJECT_FRAMED_URL]: syntheticPage(
        "SVG object framed",
        `<object title="Synthetic SVG object" type="image/svg+xml" data="${SYNTHETIC_SVG_URL}"></object>`
      ),
      [FAILING_FRAMED_URL]: framedPage("Failing framed", FAILING_FRAME_URL),
      [FAILING_FRAME_URL]: FAILING_FRAME,
    });
    let axeEvaluations = 0;
    const counted = intercept(page, {
      evaluate: async (...args: unknown[]) => {
        if (evaluationPhase(args[0]) === "axe") {
          axeEvaluations += 1;
        }
        return Reflect.apply(page.evaluate, page, args);
      },
    });

    // The failing document has no main landmark (bypass, manual review).
    await page.goto(FAILING_FRAMED_URL);
    assert.equal(
      formatAccessibilityScanReport(await runAccessibilityScan(counted)),
      report({ blocking: ["button-name [critical] x1"], review: ["bypass [serious] x1"] }),
      "control: in an iframe the failing document blocks"
    );
    assert.ok(axeEvaluations > 0, "control: axe's evaluations are counted");
    for (const url of [OBJECT_FRAMED_URL, EMBED_FRAMED_URL]) {
      await page.goto(url);
      assert.ok(childFrame(page).url() === FAILING_FRAME_URL, "the failing document is shown");
      const direct = formatAccessibilityScanReport(summarizeAxeResults(await analyzeWithin(browser, page)));
      assert.ok(!direct.includes("button-name"), "control: axe alone skips the shown document");
      assert.ok(!direct.includes("frame-tested"), "control: axe does not report it as untested");
      axeEvaluations = 0;
      await assert.rejects(runAccessibilityScan(counted), { message: UNSCANNED_FRAME });
      assert.equal(axeEvaluations, 0, "axe never started");
    }

    // An SVG image shown through object is a document of its own too.
    await page.route(SYNTHETIC_SVG_URL, (route) =>
      route.fulfill({ status: 200, contentType: "image/svg+xml", body: SYNTHETIC_SVG })
    );
    await page.goto(SVG_OBJECT_FRAMED_URL);
    assert.ok(childFrame(page).url() === SYNTHETIC_SVG_URL, "the SVG document is shown");
    axeEvaluations = 0;
    await assert.rejects(runAccessibilityScan(counted), { message: UNSCANNED_FRAME });
    assert.equal(axeEvaluations, 0, "axe never started for the SVG object");
  } finally {
    await browser.close();
  }
});

test("an iframe inside a closed shadow root at any depth fails the scan before axe starts, and one inside an open shadow root is scanned", async () => {
  // axe finds frames by searching the document and its open shadow roots: it
  // never reaches an iframe inside a closed one and skips it without
  // reporting it as untested.
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    const page = await inMemoryPage(browser, {
      [OPEN_SHADOW_FRAMED_URL]: shadowFramedPage("Open shadow framed", ["open"], FAILING_FRAME_URL),
      [CLOSED_SHADOW_FRAMED_URL]: shadowFramedPage("Closed shadow framed", ["closed"], FAILING_FRAME_URL),
      [CLOSED_OUTER_SHADOW_FRAMED_URL]: shadowFramedPage(
        "Closed outer shadow framed",
        ["closed", "open"],
        FAILING_FRAME_URL
      ),
      [FAILING_FRAME_URL]: FAILING_FRAME,
    });
    let axeEvaluations = 0;
    const counted = intercept(page, {
      evaluate: async (...args: unknown[]) => {
        if (evaluationPhase(args[0]) === "axe") {
          axeEvaluations += 1;
        }
        return Reflect.apply(page.evaluate, page, args);
      },
    });

    // The failing document has no main landmark (bypass, manual review).
    await page.goto(OPEN_SHADOW_FRAMED_URL);
    assert.ok(childFrame(page).url() === FAILING_FRAME_URL, "control: the failing document is shown");
    assert.equal(
      formatAccessibilityScanReport(await runAccessibilityScan(counted)),
      report({ blocking: ["button-name [critical] x1"], review: ["bypass [serious] x1"] }),
      "control: inside an open shadow root the failing document blocks"
    );
    assert.ok(axeEvaluations > 0, "control: axe's evaluations are counted");
    // Directly inside a closed root, and inside an open root under a closed one.
    for (const url of [CLOSED_SHADOW_FRAMED_URL, CLOSED_OUTER_SHADOW_FRAMED_URL]) {
      await page.goto(url);
      assert.ok(childFrame(page).url() === FAILING_FRAME_URL, "the failing document is shown");
      const direct = formatAccessibilityScanReport(summarizeAxeResults(await analyzeWithin(browser, page)));
      assert.ok(!direct.includes("button-name"), "control: axe alone skips the shown document");
      assert.ok(!direct.includes("frame-tested"), "control: axe does not report it as untested");
      axeEvaluations = 0;
      await assert.rejects(runAccessibilityScan(counted), { message: UNSCANNED_FRAME });
      assert.equal(axeEvaluations, 0, "axe never started");
    }
  } finally {
    await browser.close();
  }
});

test("a frame whose element cannot be read fails the scan before axe starts, as a change if the frame was removed", async () => {
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    const page = await inMemoryPage(browser, {
      [FRAMED_URL]: framedPage("Framed", FRAME_A_URL),
      [FRAME_A_URL]: syntheticPage("Frame A"),
    });
    let axeEvaluations = 0;
    const countsAxe = async (...args: unknown[]) => {
      if (evaluationPhase(args[0]) === "axe") {
        axeEvaluations += 1;
      }
      return Reflect.apply(page.evaluate, page, args);
    };
    const unreadable = (removeFirst: boolean) => {
      const child = childFrame(page);
      return intercept(page, {
        evaluate: countsAxe,
        frames: () =>
          page.frames().map((frame) =>
            frame === child
              ? intercept(frame, {
                  frameElement: async () => {
                    if (removeFirst) {
                      await page.evaluate(() => document.querySelector("iframe")?.remove());
                    }
                    throw new Error("CANARY-TEXT-7f3a");
                  },
                })
              : frame
          ),
      });
    };

    await page.goto(FRAMED_URL);
    assert.equal(
      hasBlockingFindings(await runAccessibilityScan(intercept(page, { evaluate: countsAxe }))),
      false,
      "control: with its element readable the framed page is scanned"
    );
    assert.ok(axeEvaluations > 0, "control: axe's evaluations are counted");
    for (const [removeFirst, message] of [
      [false, UNSCANNED_FRAME],
      [true, NAVIGATED],
    ] as const) {
      await page.goto(FRAMED_URL);
      axeEvaluations = 0;
      await assert.rejects(runAccessibilityScan(unreadable(removeFirst)), { message });
      assert.equal(axeEvaluations, 0, "axe never started");
    }
  } finally {
    await browser.close();
  }
});

test("a frame still parsing its document is scanned only once parsed", async () => {
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    // The frame stops parsing at a script whose request is held; the failing
    // button after it has not been parsed yet.
    const page = await inMemoryPage(browser, {
      [PARSING_FRAMED_URL]: framedPage("Parsing framed", PARSING_FRAME_URL),
      [PARSING_FRAME_URL]: FAILING_FRAME.replace("<button>", `<script src="${HELD_SCRIPT_URL}"></script><button>`),
    });
    const { held: heldScript } = await holdFirstRequest(page, HELD_SCRIPT_URL);
    await page.goto(PARSING_FRAMED_URL, { waitUntil: "domcontentloaded" });
    const route = await heldScript;
    assert.ok(childFrame(page).url() === PARSING_FRAME_URL, "the frame committed its document");

    // The script is refused only once the helper is waiting on the frame, so
    // a helper that did not wait would scan the frame before the button.
    let waited = false;
    let markWaiting: () => void = () => undefined;
    const waiting = new Promise<void>((resolve) => {
      markWaiting = resolve;
    });
    const observed = intercept(page, {
      frames: () =>
        page.frames().map((frame) =>
          intercept(frame, {
            waitForLoadState: (...args: unknown[]) => {
              const wait = Reflect.apply(frame.waitForLoadState, frame, args) as Promise<void>;
              if (frame !== page.mainFrame()) {
                waited = true;
                markWaiting();
              }
              return wait;
            },
          })
        ),
    });
    try {
      const scan = runAccessibilityScan(observed);
      const settled = scan.then(
        () => undefined,
        () => undefined
      );
      await Promise.race([waiting, settled]);
      assert.ok(waited, "the helper waited for the frame to finish parsing");
      await route.abort();
      const summary = await scan;
      assert.ok(
        summary.blocking.some((finding) => finding.ruleId === "button-name"),
        "the frame's whole document was scanned"
      );
    } finally {
      await route.abort().catch(() => undefined);
    }
  } finally {
    await browser.close();
  }
});

test("a frame that does not finish parsing in time fails the scan", async () => {
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    const page = await inMemoryPage(browser, {
      [FRAMED_URL]: framedPage("Framed", FRAME_A_URL),
      [FRAME_A_URL]: syntheticPage("Frame A"),
    });
    await page.goto(FRAMED_URL);
    // Stands in for a frame whose parsing outlasts the wait (10 s in real time).
    const waitArgs: unknown[][] = [];
    const stalls = intercept(page, {
      frames: () =>
        page.frames().map((frame) =>
          intercept(frame, {
            waitForLoadState: async (...args: unknown[]) => {
              waitArgs.push(args);
              throw new Error(`Timeout waiting for ${FRAME_A_URL} CANARY-TEXT-7f3a`);
            },
          })
        ),
    });
    await assert.rejects(runAccessibilityScan(stalls), { message: FRAME_NOT_LOADED });
    assert.ok(waitArgs.length > 0, "the helper waited on the frames");
    for (const args of waitArgs) {
      assert.deepEqual(args, ["domcontentloaded", { timeout: 10_000 }], "DOMContentLoaded, 10 s at most");
    }
  } finally {
    await browser.close();
  }
});

test("a change while the scan waits for a frame to finish parsing fails it before the settle check", async () => {
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    const changes: [string, (page: Page, release: () => Promise<void>) => Promise<unknown>][] = [
      // The wait on the removed frame fails.
      ["a frame is removed", (page) => page.evaluate(() => document.querySelector("iframe")?.remove())],
      // The wait succeeds once the frame finishes parsing; the change is caught
      // before the settle check runs.
      [
        "a same-document route change, then the frame finishes parsing",
        async (page, release) => {
          await page.evaluate(() => history.pushState(null, "", "/second-view"));
          await release();
        },
      ],
    ];
    for (const [what, change] of changes) {
      const page = await inMemoryPage(browser, {
        [PARSING_FRAMED_URL]: framedPage("Parsing framed", PARSING_FRAME_URL),
        [PARSING_FRAME_URL]: FAILING_FRAME.replace("<button>", `<script src="${HELD_SCRIPT_URL}"></script><button>`),
      });
      const { held: heldScript } = await holdFirstRequest(page, HELD_SCRIPT_URL);
      await page.goto(PARSING_FRAMED_URL, { waitUntil: "domcontentloaded" });
      const route = await heldScript;
      try {
        // Signals once the helper is waiting on the frame (the real wait).
        let waited = false;
        let evaluations = 0;
        let markWaiting: () => void = () => undefined;
        const waiting = new Promise<void>((resolve) => {
          markWaiting = resolve;
        });
        const observed = intercept(page, {
          frames: () =>
            page.frames().map((frame) =>
              intercept(frame, {
                waitForLoadState: (...args: unknown[]) => {
                  const wait = Reflect.apply(frame.waitForLoadState, frame, args) as Promise<void>;
                  waited = true;
                  markWaiting();
                  return wait;
                },
              })
            ),
          evaluate: (...args: unknown[]) => {
            evaluations += 1;
            return Reflect.apply(page.evaluate, page, args);
          },
        });
        const outcome = assert.rejects(runAccessibilityScan(observed), { message: NAVIGATED }, what);
        await Promise.race([waiting, outcome]);
        assert.ok(waited, `the helper waited for the frame to finish parsing (${what})`);
        await change(page, () => route.abort());
        await outcome;
        assert.equal(evaluations, 0, `neither the settle check nor the scanner ran (${what})`);
      } finally {
        await route.abort().catch(() => undefined);
      }
    }
  } finally {
    await browser.close();
  }
});

test("an asset preload failure keeps the other results and sends autoplay media to manual review", async () => {
  // axe-core preloads style sheets and media for its asset-dependent rules.
  // When that fails, it logs a warning and runs the rules without the assets:
  // of the default rules only no-autoplay-audio uses them, and it reports
  // media whose metadata it could not read as incomplete.
  const AXE_PRELOAD_WARNING = "Couldn't load preload assets";
  const styleUrl = `${FIXTURE_ORIGIN}/unreachable-style-sheet`;
  const mediaUrl = `${FIXTURE_ORIGIN}/unreachable-media`;
  const UNNAMED_BUTTON = "<button></button>";
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    const page = await inMemoryPage(browser, {
      // The imported style sheet cannot be fetched again (its request is refused).
      [styleUrl]: syntheticPage(
        "Unreachable style sheet",
        `<style>@import url("https://fonts.invalid/font.css");</style>${UNNAMED_BUTTON}`
      ),
      // The audio's metadata never arrives (its request is refused), so the
      // preload times out after axe's 10 s limit.
      [mediaUrl]: syntheticPage(
        "Unreachable media",
        `<audio autoplay src="${FIXTURE_ORIGIN}/missing-audio"></audio>${UNNAMED_BUTTON}`
      ),
    });
    let preloadWarnings = 0;
    page.on("console", (message) => {
      if (message.text().startsWith(AXE_PRELOAD_WARNING)) preloadWarnings += 1;
    });

    await page.goto(styleUrl);
    const styleSummary = await runAccessibilityScan(page);
    assert.equal(preloadWarnings, 1, "the style sheet preload failed");
    assert.equal(formatAccessibilityScanReport(styleSummary), report({ blocking: ["button-name [critical] x1"] }));

    await page.goto(mediaUrl);
    const mediaSummary = await runAccessibilityScan(page);
    assert.equal(preloadWarnings, 2, "the media preload failed");
    assert.equal(
      formatAccessibilityScanReport(mediaSummary),
      report({ blocking: ["button-name [critical] x1"], review: ["no-autoplay-audio [moderate] x1"] })
    );
  } finally {
    await browser.close();
  }
});

test("the settle wait scans the end state of a finite animation it found pending", async () => {
  // The fade-in fixture shows low-contrast text after a delay. Scanned while
  // the delay runs, the text is invisible and is not checked; the helper must
  // report its end state. Here the delay is 600 s and the test finishes the
  // fade-in only once the helper's settle check has seen it running, so no
  // wall-clock timing is involved.
  const url = `${FIXTURE_ORIGIN}/fade-in`;
  const pendingUrl = `${FIXTURE_ORIGIN}/fade-in-pending`;
  const held = FIXTURES["fade-in"].replace("ease-in 3s both", "ease-in 600s both");
  assert.notEqual(held, FIXTURES["fade-in"], "the page holds the fade-in for 600 s");
  // Resolves window.settleSawAnimation once document.getAnimations() returns
  // a running animation; the test reads the element's own animations instead.
  const observer =
    "<script>window.settleSawAnimation = new Promise((resolve) => {" +
    "const original = Document.prototype.getAnimations;" +
    "Document.prototype.getAnimations = function () {" +
    "const animations = original.call(this);" +
    'if (animations.some((animation) => animation.playState === "running")) resolve(true);' +
    "return animations; }; });</script>";
  const observed = held.replace("</head>", `${observer}</head>`);
  assert.notEqual(observed, held, "the page reports when the settle check sees the fade-in");
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    const page = await inMemoryPage(browser, { [url]: observed, [pendingUrl]: held });
    const animationState = () =>
      page.evaluate(() => {
        const text = document.querySelector("p");
        return {
          running: (text?.getAnimations() ?? []).filter((animation) => animation.playState === "running").length,
          opacity: text ? getComputedStyle(text).opacity : "",
        };
      });
    const PENDING = { running: 1, opacity: "0" };

    // Control: scanned without the settle wait while the fade-in is
    // pending, nothing blocks.
    await page.goto(pendingUrl);
    assert.deepEqual(await animationState(), PENDING, "control scan starts while the fade-in is pending");
    const immediate = summarizeAxeResults(await analyzeWithin(browser, page));
    assert.deepEqual(await animationState(), PENDING, "control scan ended while the fade-in was pending");
    assert.equal(hasBlockingFindings(immediate), false, "scanned before the fade-in, nothing blocks");

    // The helper's first look at the page must be its settle check. The test
    // finishes the fade-in only after that check has seen it running (or the
    // call has returned), then lets the helper continue.
    await page.goto(url);
    let seenByHelper: unknown;
    let settleSawAnimation = false;
    let settleStillWaiting = false;
    const wrapped = intercept(page, {
      evaluate: async (...args: unknown[]) => {
        if (seenByHelper !== undefined) {
          return Reflect.apply(page.evaluate, page, args);
        }
        seenByHelper = await animationState();
        const result = Reflect.apply(page.evaluate, page, args) as Promise<unknown>;
        let settleReturned = false;
        const returned = result.then(
          () => {
            settleReturned = true;
            return false;
          },
          () => {
            settleReturned = true;
            return false;
          }
        );
        const sawAnimation = page.evaluate(
          () => (window as unknown as { settleSawAnimation: Promise<boolean> }).settleSawAnimation
        );
        settleSawAnimation = await Promise.race([sawAnimation, returned]);
        // One more round trip delivers a settle result the page already sent.
        await page.evaluate(() => true);
        settleStillWaiting = !settleReturned;
        await page.evaluate(() =>
          document
            .querySelector("p")
            ?.getAnimations()
            .forEach((animation) => animation.finish())
        );
        return result;
      },
    });
    const summary = await runAccessibilityScan(wrapped);
    assert.deepEqual(seenByHelper, PENDING, "the fade-in was pending when the helper first looked at the page");
    assert.equal(settleSawAnimation, true, "the helper's settle check saw the fade-in running");
    assert.equal(settleStillWaiting, true, "the settle check was still waiting when the test finished the fade-in");
    assert.deepEqual(await animationState(), { running: 0, opacity: "1" }, "the fade-in has finished");
    assert.equal(
      formatAccessibilityScanReport(summary),
      report({ blocking: ["color-contrast [serious] x1"] })
    );
  } finally {
    await browser.close();
  }
});

test("the settle wait also covers open shadow roots: it scans the end state of a finite animation in one", async () => {
  // document.getAnimations() leaves out animations inside shadow trees. The
  // fade-in text lives in an open shadow root, held for 600 s; the test
  // finishes it once the helper's settle check has looked inside that root.
  const shadowContent =
    "<style>@keyframes fade-in{from{opacity:0}to{opacity:1}}</style>" +
    '<p style="color:#777777;background-color:#888888;font-size:16px;animation:fade-in 600ms ease-in 600s both">Synthetic fading text.</p>';
  const observer =
    "<script>window.settleSawAnimation = new Promise((resolve) => {" +
    "const original = ShadowRoot.prototype.getAnimations;" +
    "ShadowRoot.prototype.getAnimations = function () {" +
    "const animations = original.call(this);" +
    'if (animations.some((animation) => animation.playState === "running")) resolve(true);' +
    "return animations; }; });</script>";
  const shadowPage = syntheticPage(
    "Shadow fade",
    `<div id="shadow-host"></div><script>document.getElementById("shadow-host").attachShadow({ mode: "open" }).innerHTML = ${JSON.stringify(shadowContent)};</script>`
  ).replace("</head>", `${observer}</head>`);
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    const page = await inMemoryPage(browser, { [SHADOW_FADE_URL]: shadowPage });
    const animationState = () =>
      page.evaluate(() => {
        const text = document.getElementById("shadow-host")?.shadowRoot?.querySelector("p");
        return {
          inDocument: document.getAnimations().length,
          running: (text?.getAnimations() ?? []).filter((animation) => animation.playState === "running").length,
          opacity: text ? getComputedStyle(text).opacity : "",
        };
      });
    const PENDING = { inDocument: 0, running: 1, opacity: "0" };

    // Control: scanned while the fade-in is pending, nothing blocks.
    await page.goto(SHADOW_FADE_URL);
    assert.deepEqual(await animationState(), PENDING, "control scan starts while the fade-in is pending");
    const immediate = summarizeAxeResults(await analyzeWithin(browser, page));
    assert.deepEqual(await animationState(), PENDING, "control scan ended while the fade-in was pending");
    assert.equal(hasBlockingFindings(immediate), false, "scanned before the fade-in, nothing blocks");

    await page.goto(SHADOW_FADE_URL);
    let checked = false;
    let settleSawAnimation = false;
    let settleStillWaiting = false;
    const wrapped = intercept(page, {
      evaluate: async (...args: unknown[]) => {
        if (checked) {
          return Reflect.apply(page.evaluate, page, args);
        }
        checked = true;
        const result = Reflect.apply(page.evaluate, page, args) as Promise<unknown>;
        let settleReturned = false;
        const returned = result.then(
          () => {
            settleReturned = true;
            return false;
          },
          () => {
            settleReturned = true;
            return false;
          }
        );
        const sawAnimation = page.evaluate(
          () => (window as unknown as { settleSawAnimation: Promise<boolean> }).settleSawAnimation
        );
        settleSawAnimation = await Promise.race([sawAnimation, returned]);
        // One more round trip delivers a settle result the page already sent.
        await page.evaluate(() => true);
        settleStillWaiting = !settleReturned;
        await page.evaluate(() =>
          document
            .getElementById("shadow-host")
            ?.shadowRoot?.querySelector("p")
            ?.getAnimations()
            .forEach((animation) => animation.finish())
        );
        return result;
      },
    });
    const summary = await runAccessibilityScan(wrapped);
    assert.equal(settleSawAnimation, true, "the settle check saw the fade-in inside the shadow root");
    assert.equal(settleStillWaiting, true, "the settle check was still waiting when the test finished the fade-in");
    assert.deepEqual(
      await animationState(),
      { inDocument: 0, running: 0, opacity: "1" },
      "the fade-in has finished"
    );
    assert.equal(
      formatAccessibilityScanReport(summary),
      report({ blocking: ["color-contrast [serious] x1"] })
    );
  } finally {
    await browser.close();
  }
});

/** Styles the held style sheet gives `.faint` text: low contrast (`color-contrast`, serious). */
const LOW_CONTRAST_CSS = ".faint{color:#777777;background-color:#888888}";
const UNSTYLED_TEXT = "rgb(0, 0, 0)";
const STYLED_TEXT = "rgb(119, 119, 119)";
/** A style sheet that changes no colour; a paragraph's top margin shows it applied. */
const NEUTRAL_CSS = "p{margin:0}";
const NEUTRAL_MARGIN = "0px";
/**
 * Replaces the page's `performance.now`, which the helper's settle check
 * reads for its deadline, with a clock the page sets through
 * `window.pageClock` (it starts at 0 and stays put until then); the test
 * gives the time to move it to through `window.pageClockOnLoad`. Until the
 * page sets `window.timersHeld` to false, its `setTimeout` timers are held: a
 * timer set meanwhile (such as the settle check's own) never runs, and
 * `window.heldTimers` counts them.
 */
const PAGE_CLOCK_SCRIPT =
  "<script>window.pageClock = 0; window.pageClockOnLoad = 0; window.timersHeld = true; window.heldTimers = 0;" +
  " performance.now = () => window.pageClock; const pageSetTimeout = window.setTimeout;" +
  " window.setTimeout = (callback, ...rest) => { if (window.timersHeld) { window.heldTimers += 1; return 0; }" +
  " return pageSetTimeout(callback, ...rest); };</script>";

/**
 * A script that resolves window.settleSawLoading the first time a read of
 * the given getter finds a style sheet still loading: none yet, or (with
 * `stillLoading`, an expression of `sheet` and `this`) one about to be
 * replaced.
 */
const loadingObserver = (prototype: string, property: string, stillLoading = "sheet === null") =>
  "<script>window.settleSawLoading = new Promise((resolve) => {" +
  `const descriptor = Object.getOwnPropertyDescriptor(${prototype}.prototype, ${JSON.stringify(property)});` +
  `Object.defineProperty(${prototype}.prototype, ${JSON.stringify(property)}, { configurable: true, get() {` +
  `const sheet = descriptor.get.call(this); if (${stillLoading}) resolve(true); return sheet; } }); });</script>`;

/**
 * For loadingObserver on HTMLLinkElement.sheet: a style sheet that has
 * arrived but is not yet listed in its root's style sheets (Chromium lists a
 * linked one once its imports have loaded).
 */
const UNLISTED_SHEET = "sheet !== null && !Array.from(this.getRootNode().styleSheets).includes(sheet)";

/**
 * Statements that add a link to `href` (by default the held style sheet) to
 * `parent` (an expression); `onLoad` (statements) becomes the link's load
 * handler, attached before the link is added.
 */
const addHeldLink = (parent: string, rel = "stylesheet", type = "", media = "", onLoad = "", href = HELD_CSS_URL) =>
  `const link = document.createElement("link"); link.rel = ${JSON.stringify(rel)};` +
  (type === "" ? "" : ` link.type = ${JSON.stringify(type)};`) +
  (media === "" ? "" : ` link.media = ${JSON.stringify(media)};`) +
  (onLoad === "" ? "" : ` link.onload = () => { ${onLoad} };`) +
  ` link.href = ${JSON.stringify(href)}; ${parent}.append(link);`;

/**
 * Stops every link's load event at the document, before any listener on the
 * link, until the page sets `window.linkLoadReleased`; `window.linkLoadsHeld`
 * counts the events stopped. Load events do not reach the window.
 */
const HOLD_LINK_LOAD_SCRIPT =
  "<script>window.linkLoadsHeld = 0; window.linkLoadReleased = false;" +
  ' document.addEventListener("load", (event) => { if (event.target instanceof HTMLLinkElement && !window.linkLoadReleased) {' +
  " event.stopImmediatePropagation(); window.linkLoadsHeld += 1; } }, true);</script>";

/**
 * Statements that add a link to `from` and, once that has loaded, point it
 * at `to` (as a theme switch does).
 */
const replaceLink = (from: string, to: string) =>
  'const link = document.createElement("link"); link.rel = "stylesheet";' +
  ` link.onload = () => { link.onload = null; link.href = ${JSON.stringify(to)}; };` +
  ` link.href = ${JSON.stringify(from)}; document.head.append(link);`;

/**
 * Routes the page's requests for the held style sheet, at `url` (from any of
 * its frames). The first request after a call to the returned function is
 * held for the caller to release; any other is answered at once (axe fetches
 * imported style sheets again). Waiting fails after 30 s with a fixed
 * message.
 */
async function routeHeldStyleSheet(page: Page, url = HELD_CSS_URL): Promise<() => Promise<Route>> {
  let holdNext: ((route: Route) => void) | undefined;
  await page.route(url, (route) => {
    if (holdNext === undefined) {
      return route.fulfill({ status: 200, contentType: "text/css", body: LOW_CONTRAST_CSS });
    }
    holdNext(route);
    holdNext = undefined;
    return undefined;
  });
  return () => {
    let timer: NodeJS.Timeout | undefined;
    const held = new Promise<Route>((resolve, reject) => {
      holdNext = resolve;
      timer = setTimeout(() => reject(new Error(HELD_REQUEST_NOT_MADE)), HELD_REQUEST_WAIT_MS);
    });
    const done = held.finally(() => clearTimeout(timer));
    // Rejections surface where the test awaits it.
    done.catch(() => undefined);
    return done;
  };
}

/**
 * Wraps `page` so that the helper's first settle check runs with the budget
 * `firstBudget` gives for the helper's (by default the same) but returns only
 * once the test has seen it find the held style sheet loading and still wait,
 * has run `beforeRelease` with that check's time budget, and has released
 * `heldRoute` with the low-contrast style sheet (unless `keepHeld` is set:
 * the style sheet then stays held). Later settle checks get the budget
 * `laterBudget` gives for the helper's (by default the same); every other
 * evaluation passes through.
 */
function releaseWhileSettleWaits(
  page: Page,
  heldRoute: Route,
  hooks: {
    beforeRelease?: (budgetMs: number) => Promise<unknown>;
    firstBudget?: (budgetMs: number) => number;
    laterBudget?: (budgetMs: number) => number;
    keepHeld?: boolean;
  } = {}
): { page: Page; sawLoading: () => boolean; stillWaiting: () => boolean } {
  let settleChecks = 0;
  let sawLoading = false;
  let stillWaiting = false;
  const wrapped = intercept(page, {
    evaluate: async (...args: unknown[]) => {
      if (evaluationPhase(args[0]) !== "settle") {
        return Reflect.apply(page.evaluate, page, args);
      }
      settleChecks += 1;
      if (settleChecks > 1) {
        const budgetMs = hooks.laterBudget?.(Number(args[1])) ?? args[1];
        return Reflect.apply(page.evaluate, page, [args[0], budgetMs]);
      }
      const budgetMs = hooks.firstBudget?.(Number(args[1])) ?? Number(args[1]);
      const result = Reflect.apply(page.evaluate, page, [args[0], budgetMs]) as Promise<unknown>;
      let settleReturned = false;
      const returned = result.then(
        () => {
          settleReturned = true;
          return false;
        },
        () => {
          settleReturned = true;
          return false;
        }
      );
      const seenLoading = page.evaluate(
        () => (window as unknown as { settleSawLoading: Promise<boolean> }).settleSawLoading
      );
      sawLoading = await Promise.race([seenLoading, returned]);
      // One more round trip delivers a settle result the page already sent.
      await page.evaluate(() => true);
      stillWaiting = !settleReturned;
      await hooks.beforeRelease?.(budgetMs);
      if (hooks.keepHeld !== true) {
        await heldRoute.fulfill({ status: 200, contentType: "text/css", body: LOW_CONTRAST_CSS });
      }
      return result;
    },
  });
  return { page: wrapped, sawLoading: () => sawLoading, stillWaiting: () => stillWaiting };
}

test("the settle wait covers style sheets: it scans a page once a linked or imported style sheet still loading has applied", async () => {
  // Script-inserted style sheets (as a single-page app adds them on a route
  // change) do not delay DOMContentLoaded or rendering: the page looks ready
  // while its styles are still loading. The test holds the page's request for
  // the style sheet and releases it once the helper's settle check has seen
  // it loading.
  const text = '<p class="faint">Synthetic styled text.</p>';
  const script = (statements: string) => `<script>${statements}</script>`;
  const imported = (url: string, condition = "") =>
    script(
      `const style = document.createElement("style"); style.textContent = ${JSON.stringify(`@import url("${url}")${condition};`)}; document.head.append(style);`
    );
  const watchLinks = loadingObserver("HTMLLinkElement", "sheet");
  const watchImports = loadingObserver("CSSImportRule", "styleSheet");
  const watchUnlisted = loadingObserver("HTMLLinkElement", "sheet", UNLISTED_SHEET);
  const watchReplaced = loadingObserver("HTMLLinkElement", "sheet", "sheet === null || sheet.href !== this.href");
  const cases: {
    name: string;
    body: string;
    watched: string;
    replaced?: string;
    pageAddress?: string;
    heldUrl?: string;
    unreadable?: boolean;
  }[] = [
    { name: "a linked style sheet", body: text + script(addHeldLink("document.head")), watched: watchLinks },
    {
      name: "a linked style sheet with a type parameter",
      body: text + script(addHeldLink("document.head", "stylesheet", "text/css; charset=utf-8")),
      watched: watchLinks,
    },
    {
      name: "a linked style sheet with a mixed-case link type",
      body: text + script(addHeldLink("document.head", "StyleSheet")),
      watched: watchLinks,
    },
    {
      // Browsers strip only ASCII whitespace from an address, so an address
      // of a no-break space alone is not empty: it resolves and loads.
      name: "a linked style sheet whose address is a no-break space alone",
      body:
        text +
        script(
          'const link = document.createElement("link"); link.rel = "stylesheet"; link.href = "\\u00a0"; document.head.append(link);'
        ),
      watched: watchLinks,
      heldUrl: NO_BREAK_SPACE_CSS_URL,
    },
    {
      // The async-CSS pattern (loadCSS, Critters, Angular's inlined critical
      // CSS): the link starts as print, which the page does not match, and
      // its load handler switches it to all media.
      name: "a style sheet loaded as print and switched to all media once loaded",
      body: text + script(addHeldLink("document.head", "stylesheet", "", "print", 'link.media = "all";')),
      watched: watchLinks,
    },
    {
      name: "a style sheet linked in an open shadow root",
      body:
        '<div id="style-host"></div>' +
        script(
          'const root = document.getElementById("style-host").attachShadow({ mode: "open" });' +
            ` root.innerHTML = ${JSON.stringify(text)}; ${addHeldLink("root")}`
        ),
      watched: watchLinks,
    },
    {
      // A theme switch: the link keeps its previous style sheet (Chromium and
      // WebKit) while the one it now points at loads.
      name: "a linked style sheet whose address a script replaced",
      body: text + script(replaceLink(REPLACED_CSS_URL, HELD_CSS_URL)),
      watched: watchReplaced,
      replaced: new URL(REPLACED_CSS_URL).pathname,
    },
    {
      name: "a linked style sheet whose relative address a script replaced",
      body: text + script(replaceLink("replaced-style.css", "held-style.css")),
      watched: watchReplaced,
      replaced: new URL(REPLACED_CSS_URL).pathname,
    },
    {
      // The previous address ends with the new one's path, as it would after
      // a client-side route change: the scan cannot tell the two apart, so
      // it waits either way.
      name: "a linked style sheet whose relative address a script replaced with the end of its previous one",
      body: text + script(replaceLink("themes/held-style.css", "held-style.css")),
      watched: watchReplaced,
      replaced: new URL(THEMED_CSS_URL).pathname,
    },
    { name: "an imported style sheet", body: text + imported(HELD_CSS_URL), watched: watchImports },
    {
      // A client-side route change gives the page the import's address
      // while it loads; the inline style sheet has no address of its own.
      name: "an imported style sheet whose address the page then took",
      body:
        text +
        imported(HELD_CSS_URL) +
        script(`history.replaceState(null, "", ${JSON.stringify(new URL(HELD_CSS_URL).pathname)});`),
      watched: watchImports,
      pageAddress: new URL(HELD_CSS_URL).pathname,
    },
    {
      name: "a style sheet imported under a supports() condition that holds",
      body: text + imported(HELD_CSS_URL, " supports(display: block)"),
      watched: watchImports,
    },
    { name: "a style sheet imported by an imported one", body: text + imported(OUTER_CSS_URL), watched: watchImports },
    {
      // The page cannot read the rules of a cross-origin style sheet served
      // without CORS, so not its imports either; Chromium leaves the link's
      // style sheet out of document.styleSheets until they have loaded.
      name: "a style sheet imported by a linked cross-origin one whose rules the page cannot read",
      body: text + script(addHeldLink("document.head", "stylesheet", "", "", "", CROSS_ORIGIN_CSS_URL)),
      watched: watchUnlisted,
      unreadable: true,
    },
    {
      // Chromium also leaves the link's style sheet out of its shadow root's
      // styleSheets until its imports have loaded.
      name: "a style sheet imported by a linked cross-origin one in an open shadow root whose rules the page cannot read",
      body:
        '<div id="style-host"></div>' +
        script(
          'const root = document.getElementById("style-host").attachShadow({ mode: "open" });' +
            ` root.innerHTML = ${JSON.stringify(text)}; ${addHeldLink("root", "stylesheet", "", "", "", CROSS_ORIGIN_CSS_URL)}`
        ),
      watched: watchUnlisted,
      unreadable: true,
    },
  ];
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    for (const { name, body, watched, replaced, pageAddress, heldUrl, unreadable } of cases) {
      const page = await inMemoryPage(browser, {
        [HELD_STYLE_URL]: syntheticPage("Held style", body).replace("</head>", `${watched}</head>`),
      });
      for (const outer of [OUTER_CSS_URL, CROSS_ORIGIN_CSS_URL]) {
        await page.route(outer, (route) =>
          route.fulfill({ status: 200, contentType: "text/css", body: `@import url("${HELD_CSS_URL}");` })
        );
      }
      for (const previous of [REPLACED_CSS_URL, THEMED_CSS_URL]) {
        await page.route(previous, (route) =>
          route.fulfill({ status: 200, contentType: "text/css", body: NEUTRAL_CSS })
        );
      }
      const holdStyleSheet = await routeHeldStyleSheet(page, heldUrl);
      const loadHeld = async () => {
        const held = holdStyleSheet();
        await page.goto(HELD_STYLE_URL, { waitUntil: "domcontentloaded" });
        return held;
      };
      const textColor = () =>
        page.evaluate(() => {
          const host = document.getElementById("style-host");
          const styled = (host?.shadowRoot ?? document).querySelector("p");
          return styled ? getComputedStyle(styled).color : "";
        });

      // Control: scanned while the style sheet is held, nothing blocks.
      const controlRoute = await loadHeld();
      assert.equal(await textColor(), UNSTYLED_TEXT, `${name}: control scan starts before the styles apply`);
      if (replaced !== undefined) {
        // The swap ran in the first style sheet's load handler, so that one
        // loaded. Chromium may already have stopped applying it.
        assert.deepEqual(
          await page.evaluate(() => {
            const link = document.querySelector("link");
            const pathOf = (address: string | null | undefined) => (address ? new URL(address).pathname : null);
            return { link: pathOf(link?.href), sheet: pathOf(link?.sheet?.href) };
          }),
          { link: new URL(HELD_CSS_URL).pathname, sheet: replaced },
          `${name}: the link points at the held style sheet and still has the previous one`
        );
      }
      if (pageAddress !== undefined) {
        // A fixed message only, like the other address checks.
        assert.ok(
          (await page.evaluate(() => location.pathname)) === pageAddress,
          `${name}: the page took the import's address before the scan`
        );
      }
      if (unreadable === true) {
        // The import is requested once the link's own style sheet has arrived.
        assert.deepEqual(
          await page.evaluate(() => {
            const link = (document.getElementById("style-host")?.shadowRoot ?? document).querySelector("link");
            const sheet = link?.sheet ?? null;
            let readable: boolean;
            try {
              readable = sheet !== null && sheet.cssRules.length >= 0;
            } catch {
              readable = false;
            }
            return {
              arrived: sheet !== null,
              listed:
                sheet !== null && Array.from((link?.getRootNode() as Document | ShadowRoot).styleSheets).includes(sheet),
              readable,
            };
          }),
          { arrived: true, listed: false, readable: false },
          `${name}: the link's style sheet has arrived, is not listed while its import loads, and its rules cannot be read`
        );
      }
      const immediate = summarizeAxeResults(await analyzeWithin(browser, page));
      assert.equal(await textColor(), UNSTYLED_TEXT, `${name}: control scan ended before the styles applied`);
      assert.equal(hasBlockingFindings(immediate), false, `${name}: scanned before the styles apply, nothing blocks`);
      await controlRoute.abort();

      const heldRoute = await loadHeld();
      const released = releaseWhileSettleWaits(page, heldRoute);
      const summary = await runAccessibilityScan(released.page);
      assert.equal(released.sawLoading(), true, `${name}: the settle check saw the style sheet loading`);
      assert.equal(released.stillWaiting(), true, `${name}: the settle check was still waiting when the test released it`);
      assert.equal(await textColor(), STYLED_TEXT, `${name}: the styles have applied`);
      assert.equal(
        formatAccessibilityScanReport(summary),
        report({ blocking: ["color-contrast [serious] x1"] }),
        name
      );
      await page.context().close();
    }
  } finally {
    await browser.close();
  }
});

test("a settle check that resumes from its wait only at its deadline fails as not settled although nothing is pending any more, while after one that resumes 1 ms before its deadline the scan checks the applied styles", async () => {
  // The page's own clock times its settle check, and the test sets where it
  // goes: it holds the style sheet until the check has seen it loading and
  // still waits, gives the page the check's deadline (or 1 ms before) and
  // only then releases the style sheet. The link's load handler, which runs
  // before the check's own listener, moves the clock there and releases the
  // page's timers. That is what a busy browser does when it resumes the check
  // only at its deadline, after the style sheet finished loading. Until then
  // the check sees no time pass, and its own timer is held, so only the load
  // can resume it. No wall-clock timing is involved. A check resuming at its
  // deadline reports what is still pending: nothing, since the style sheet
  // has applied. Only the 1 ms case makes a later check: sent with no time
  // left, it finds nothing pending and does not wait.
  const body =
    '<p class="faint">Synthetic styled text.</p>' +
    PAGE_CLOCK_SCRIPT +
    `<script>${addHeldLink("document.head", "stylesheet", "", "", "window.pageClock = window.pageClockOnLoad; window.timersHeld = false;")}</script>`;
  const cases = [
    {
      name: "at its deadline",
      beforeDeadlineMs: 0,
      failure: `${NOT_SETTLED_PREFIX} (0 finite animation(s) still running or paused, 0 style sheet(s) still loading).`,
      laterChecks: 0,
    },
    { name: "1 ms before its deadline", beforeDeadlineMs: 1, failure: undefined, laterChecks: 1 },
  ];
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    for (const { name, beforeDeadlineMs, failure, laterChecks } of cases) {
      const page = await inMemoryPage(browser, {
        [LATE_SETTLE_URL]: syntheticPage("Late settle", body).replace(
          "</head>",
          `${loadingObserver("HTMLLinkElement", "sheet")}</head>`
        ),
      });
      const holdStyleSheet = await routeHeldStyleSheet(page);
      const held = holdStyleSheet();
      await page.goto(LATE_SETTLE_URL, { waitUntil: "domcontentloaded" });
      let laterBudgets = 0;
      let clockTarget: number | undefined;
      const released = releaseWhileSettleWaits(page, await held, {
        // The check started at page clock 0, so its deadline is its budget.
        beforeRelease: (budgetMs) => {
          clockTarget = budgetMs - beforeDeadlineMs;
          return page.evaluate((onLoad) => {
            (window as unknown as { pageClockOnLoad: number }).pageClockOnLoad = onLoad;
          }, clockTarget);
        },
        laterBudget: () => {
          laterBudgets += 1;
          return 0;
        },
      });
      const scan = runAccessibilityScan(released.page);
      if (failure === undefined) {
        assert.equal(
          formatAccessibilityScanReport(await scan),
          report({ blocking: ["color-contrast [serious] x1"] }),
          `${name}: the scan checked the applied styles`
        );
      } else {
        await assert.rejects(scan, { message: failure }, `${name}: the scan fails as not settled`);
      }
      assert.equal(released.sawLoading(), true, `${name}: the settle check saw the style sheet loading`);
      assert.equal(released.stillWaiting(), true, `${name}: the settle check was still waiting when the test released it`);
      assert.equal(laterBudgets, laterChecks, `${name}: later settle checks sent with no time left`);
      assert.ok(clockTarget !== undefined && clockTarget > 0, `${name}: the test gave the page a time to move its clock to`);
      assert.equal(
        await page.evaluate(() => (window as unknown as { pageClock: number }).pageClock),
        clockTarget,
        `${name}: the link's load handler moved the page clock`
      );
      assert.equal(
        await page.evaluate(() => (window as unknown as { heldTimers: number }).heldTimers),
        1,
        `${name}: the settle check's own timer was held, so only the load resumed it`
      );
      assert.equal(
        await page.evaluate(() => getComputedStyle(document.querySelector(".faint") ?? document.body).color),
        STYLED_TEXT,
        `${name}: the style sheet had applied`
      );
      await page.context().close();
    }
  } finally {
    await browser.close();
  }
});

test("a settle check whose waited-for style sheet link a script removed while it loaded looks again on its own after 250 ms and settles with time left", async () => {
  // A link removed while its style sheet loads fires neither load nor error
  // (the test counts them), so nothing wakes the check. The test gives the
  // check a budget past the step's reply limit, so a check that only woke at
  // its deadline would fail the scan as a page that could not be checked. It
  // records the page's timer delays (the timers still run), holds the style
  // sheet until the check has seen it loading and still waits, then removes
  // the link and keeps the style sheet held. The check's own 250 ms timer
  // wakes it; it finds nothing pending with time left and settles.
  const body =
    '<p class="faint">Synthetic styled text.</p>' + `<script>${addHeldLink("document.head")}</script>`;
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    const page = await inMemoryPage(browser, {
      [REMOVED_LINK_URL]: syntheticPage("Removed link", body).replace(
        "</head>",
        `${loadingObserver("HTMLLinkElement", "sheet")}</head>`
      ),
    });
    const holdStyleSheet = await routeHeldStyleSheet(page);
    const held = holdStyleSheet();
    await page.goto(REMOVED_LINK_URL, { waitUntil: "domcontentloaded" });
    await page.evaluate(() => {
      const recorded = window as unknown as { timerDelays: unknown[] };
      recorded.timerDelays = [];
      const pageSetTimeout = window.setTimeout;
      window.setTimeout = ((handler: TimerHandler, delay?: number, ...rest: unknown[]) => {
        recorded.timerDelays.push(delay);
        return pageSetTimeout(handler, delay, ...rest);
      }) as typeof window.setTimeout;
    });
    const released = releaseWhileSettleWaits(page, await held, {
      firstBudget: () => BEYOND_REPLY_LIMIT_MS,
      beforeRelease: () =>
        page.evaluate(() => {
          const counted = window as unknown as { linkEvents: number };
          counted.linkEvents = 0;
          const link = document.querySelector("link");
          for (const type of ["load", "error"]) {
            link?.addEventListener(type, () => {
              counted.linkEvents += 1;
            });
          }
          link?.remove();
        }),
      keepHeld: true,
    });
    const summary = await runAccessibilityScan(released.page);
    assert.equal(formatAccessibilityScanReport(summary), report({}), "the scan ran with nothing blocking");
    assert.equal(released.sawLoading(), true, "the settle check saw the style sheet loading");
    assert.equal(released.stillWaiting(), true, "the settle check was still waiting when the test removed the link");
    assert.equal(
      await page.evaluate(() => document.querySelectorAll("link").length),
      0,
      "the link was removed before the scan"
    );
    assert.equal(
      await page.evaluate(() => (window as unknown as { linkEvents: number }).linkEvents),
      0,
      "no load or error event fired for the removed link"
    );
    assert.equal(
      await page.evaluate(() => (window as unknown as { timerDelays: unknown[] }).timerDelays[0]),
      SETTLE_RECHECK_MS,
      "the settle check's first timer was set to look again after 250 ms, not at its deadline"
    );
    assert.equal(
      await page.evaluate(() => getComputedStyle(document.querySelector(".faint") ?? document.body).color),
      UNSTYLED_TEXT,
      "the held style sheet never applied"
    );
    await page.context().close();
  } finally {
    await browser.close();
  }
});

test("a settle check that looks again after a link's style sheet arrived, but before the link's load handler ran, waits for that handler and scans the style sheet it switched to all media", async () => {
  // The browser gives a link its style sheet, then dispatches its load event
  // as a separate task; async-CSS loaders switch print media to all in that
  // event's handler. The page stops the link's load event at the document,
  // before any listener on the link, so the style sheet arrives but the
  // handler does not run. The page dispatches a new load event on the link
  // only when the settle check sets another 250 ms timer (axe sets none with
  // that delay), which the check does only while it still waits for the
  // link. A check that stopped counting the link once its style sheet
  // arrived would settle with the style sheet still for print only, and the
  // scan would report nothing.
  // The test holds the style sheet itself, or an @import of it in the link's
  // own style sheet, which has loaded before the scan starts (Chromium leaves
  // that style sheet out of document.styleSheets until its imports load, and
  // the check counts the link as loading until then).
  const cases = [
    { name: "a link to the style sheet", href: HELD_CSS_URL, watched: loadingObserver("HTMLLinkElement", "sheet") },
    {
      name: "a link to a style sheet that imports it",
      href: OUTER_CSS_URL,
      watched: loadingObserver("HTMLLinkElement", "sheet", UNLISTED_SHEET),
    },
  ];
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    for (const { name, href, watched } of cases) {
      const body =
        '<p class="faint">Synthetic styled text.</p>' +
        HOLD_LINK_LOAD_SCRIPT +
        `<script>${addHeldLink("document.head", "stylesheet", "", "print", 'link.media = "all";', href)}</script>`;
      const page = await inMemoryPage(browser, {
        [HELD_LOAD_URL]: syntheticPage("Held load event", body).replace("</head>", `${watched}</head>`),
      });
      await page.route(OUTER_CSS_URL, (route) =>
        route.fulfill({ status: 200, contentType: "text/css", body: `@import url("${HELD_CSS_URL}");` })
      );
      const holdStyleSheet = await routeHeldStyleSheet(page);
      const held = holdStyleSheet();
      await page.goto(HELD_LOAD_URL, { waitUntil: "domcontentloaded" });
      // For the link to a style sheet that imports it, the held request is
      // the import's, made once the link's own style sheet has arrived (the
      // style sheets test checks this for a cross-origin one), so only the
      // import is then still loading when the check first looks.
      const heldRoute = await held;
      await page.evaluate((recheckMs) => {
        const state = window as unknown as { linkLoadsHeld: number; linkLoadReleased: boolean };
        const pageSetTimeout = window.setTimeout;
        window.setTimeout = ((handler: TimerHandler, delay?: number, ...rest: unknown[]) => {
          if (delay === recheckMs && state.linkLoadsHeld > 0 && !state.linkLoadReleased) {
            state.linkLoadReleased = true;
            pageSetTimeout(() => document.querySelector("link")?.dispatchEvent(new Event("load")), 0);
          }
          return pageSetTimeout(handler, delay, ...rest);
        }) as typeof window.setTimeout;
      }, SETTLE_RECHECK_MS);
      const released = releaseWhileSettleWaits(page, heldRoute);
      const summary = await runAccessibilityScan(released.page);
      assert.equal(released.sawLoading(), true, `${name}: the settle check saw the style sheet loading`);
      assert.equal(released.stillWaiting(), true, `${name}: the settle check was still waiting when the test released it`);
      assert.deepEqual(
        await page.evaluate(() => {
          const state = window as unknown as { linkLoadsHeld: number; linkLoadReleased: boolean };
          return { held: state.linkLoadsHeld, released: state.linkLoadReleased, media: document.querySelector("link")?.media };
        }),
        { held: 1, released: true, media: "all" },
        `${name}: the page stopped the link's load event, the check looked again while still waiting, and the handler then ran`
      );
      assert.equal(
        formatAccessibilityScanReport(summary),
        report({ blocking: ["color-contrast [serious] x1"] }),
        `${name}: the scan checked the style sheet in all media`
      );
      assert.equal(
        await page.evaluate(() => getComputedStyle(document.querySelector(".faint") ?? document.body).color),
        STYLED_TEXT,
        `${name}: the style sheet had applied`
      );
      await page.context().close();
    }
  } finally {
    await browser.close();
  }
});

test("a settle check that saw a link loading fails as not settled once the link's style sheet and imports have arrived if the link's load event never reaches it", async () => {
  // The check keeps a link it saw loading pending until the link's load or
  // error event reaches the check. In the first case the page stops that
  // event for good (and counts it); in the second a script adds an @import
  // to the link's style sheet, which has a rule, after the link has loaded,
  // and Chromium then fires no further load event, stops applying that style
  // sheet and leaves it out of document.styleSheets (for an empty style
  // sheet it fires one and applies the import, as seen in a one-off manual
  // check; this test does not cover that). The page counts each 250 ms timer
  // the check sets once the style sheet and its imports have arrived (and,
  // in the first case, once the page has stopped the load event), which
  // shows that the check looked again and still waited for the link.
  // Setting the first such timer moves the page's clock past the check's
  // deadline, so that timer ends the wait: no wall-clock budget is involved.
  const cases = [
    {
      name: "the page stops the link's load event",
      href: HELD_CSS_URL,
      media: "print",
      script: HOLD_LINK_LOAD_SCRIPT,
      watched: loadingObserver("HTMLLinkElement", "sheet"),
      expected: { linkLoads: 0, stopped: 1, listed: true, media: "print", color: UNSTYLED_TEXT },
    },
    {
      name: "a script adds an @import after the link has loaded",
      href: OUTER_CSS_URL,
      media: "",
      script: "",
      watched: loadingObserver("HTMLLinkElement", "sheet", UNLISTED_SHEET),
      expected: { linkLoads: 1, stopped: 0, listed: false, media: "", color: UNSTYLED_TEXT },
    },
  ];
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    for (const { name, href, media, script, watched, expected } of cases) {
      const body =
        '<p class="faint">Synthetic styled text.</p>' +
        script +
        `<script>window.linkLoads = 0; ${addHeldLink("document.head", "stylesheet", "", media, "window.linkLoads += 1;", href)}</script>`;
      const page = await inMemoryPage(browser, {
        [HELD_LOAD_URL]: syntheticPage("Stopped load event", body).replace("</head>", `${watched}</head>`),
      });
      await page.route(OUTER_CSS_URL, (route) =>
        route.fulfill({ status: 200, contentType: "text/css", body: LOW_CONTRAST_CSS })
      );
      const holdStyleSheet = await routeHeldStyleSheet(page);
      let held: Promise<Route>;
      if (href === OUTER_CSS_URL) {
        await page.goto(HELD_LOAD_URL, { waitUntil: "domcontentloaded" });
        await page.waitForFunction(() => (window as unknown as { linkLoads: number }).linkLoads === 1);
        assert.equal(
          await page.evaluate(() => getComputedStyle(document.querySelector(".faint") ?? document.body).color),
          STYLED_TEXT,
          `${name}: the link's own style sheet applied before the script added the import`
        );
        held = holdStyleSheet();
        await page.evaluate((url) => {
          document.querySelector("link")?.sheet?.insertRule(`@import url("${url}");`, 0);
        }, HELD_CSS_URL);
      } else {
        held = holdStyleSheet();
        await page.goto(HELD_LOAD_URL, { waitUntil: "domcontentloaded" });
      }
      await page.evaluate(
        ({ recheckMs, skipMs }) => {
          const counted = window as unknown as { rechecksAfterArrival: number };
          counted.rechecksAfterArrival = 0;
          const arrived = () => {
            const sheet = document.querySelector("link")?.sheet ?? null;
            return (
              sheet !== null &&
              Array.from(sheet.cssRules).every((rule) => !(rule instanceof CSSImportRule) || rule.styleSheet !== null) &&
              ((window as unknown as { linkLoadsHeld?: number }).linkLoadsHeld ?? 1) > 0
            );
          };
          const realNow = performance.now.bind(performance);
          let skipped = 0;
          performance.now = () => realNow() + skipped;
          const pageSetTimeout = window.setTimeout;
          window.setTimeout = ((handler: TimerHandler, delay?: number, ...rest: unknown[]) => {
            if (delay === recheckMs && arrived()) {
              counted.rechecksAfterArrival += 1;
              skipped = skipMs;
            }
            return pageSetTimeout(handler, delay, ...rest);
          }) as typeof window.setTimeout;
        },
        { recheckMs: SETTLE_RECHECK_MS, skipMs: BEYOND_REPLY_LIMIT_MS }
      );
      const released = releaseWhileSettleWaits(page, await held);
      await assert.rejects(
        runAccessibilityScan(released.page),
        { message: `${NOT_SETTLED_PREFIX} (0 finite animation(s) still running or paused, 1 style sheet(s) still loading).` },
        `${name}: the step failed as not settled, counting the link, without scanning`
      );
      assert.equal(released.sawLoading(), true, `${name}: the settle check saw the style sheet loading`);
      assert.equal(released.stillWaiting(), true, `${name}: the settle check was still waiting when the test released it`);
      assert.equal(
        await page.evaluate(() => (window as unknown as { rechecksAfterArrival: number }).rechecksAfterArrival),
        1,
        `${name}: the settle check looked again after the style sheet and its imports had arrived, and still waited`
      );
      assert.deepEqual(
        await page.evaluate(() => ({
          linkLoads: (window as unknown as { linkLoads: number }).linkLoads,
          stopped: (window as unknown as { linkLoadsHeld?: number }).linkLoadsHeld ?? 0,
          listed: Array.from(document.styleSheets).includes(document.querySelector("link")?.sheet as CSSStyleSheet),
          media: document.querySelector("link")?.media,
          color: getComputedStyle(document.querySelector(".faint") ?? document.body).color,
        })),
        expected,
        `${name}: no load event reached the link after the check first looked (the page stopped the one it fired, if any), and the low-contrast style sheet did not apply on screen afterwards`
      );
      await page.context().close();
    }
  } finally {
    await browser.close();
  }
});

test("settle checks run again after a wait: a style sheet a frame starts loading after its first check is waited for", async () => {
  // The page's fade-in is held for 600 s and its frame has nothing pending,
  // so the frame's first check returns at once. While the page's check still
  // waits, the frame starts loading the held style sheet; the test then
  // finishes the fade-in, and releases the style sheet once the frame's next
  // check has seen it loading.
  const animationObserver =
    "<script>window.settleSawAnimation = new Promise((resolve) => {" +
    "const original = Document.prototype.getAnimations;" +
    "Document.prototype.getAnimations = function () {" +
    "const animations = original.call(this);" +
    'if (animations.some((animation) => animation.playState === "running")) resolve(true);' +
    "return animations; }; });</script>";
  const framed = FIXTURES["fade-in"]
    .replace("ease-in 3s both", "ease-in 600s both")
    .replace("</head>", `${animationObserver}</head>`)
    .replace("</main>", `<iframe title="Synthetic frame" src="${LATE_STYLE_FRAME_URL}"></iframe></main>`);
  assert.ok(framed.includes("600s") && framed.includes(LATE_STYLE_FRAME_URL), "the page holds its fade-in and frames the frame");
  const frameDocument = syntheticPage("Late style frame", '<p class="faint">Synthetic styled text.</p>').replace(
    "</head>",
    `${loadingObserver("HTMLLinkElement", "sheet")}</head>`
  );
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    const page = await inMemoryPage(browser, {
      [LATE_STYLE_FRAMED_URL]: framed,
      [LATE_STYLE_FRAME_URL]: frameDocument,
    });
    const holdStyleSheet = await routeHeldStyleSheet(page);
    await page.goto(LATE_STYLE_FRAMED_URL);
    const child = childFrame(page);
    const frameTextColor = () =>
      child.evaluate(() => {
        const styled = document.querySelector("p");
        return styled ? getComputedStyle(styled).color : "";
      });

    let heldRoute: Route | undefined;
    let firstFrameCheck: Promise<unknown> | undefined;
    let firstFrameResult: unknown;
    let pageSawAnimation = false;
    let frameChecks = 0;
    let frameSawLoading = false;
    let frameStillWaiting = false;
    const checksFrame = intercept(child, {
      evaluate: async (...args: unknown[]) => {
        frameChecks += 1;
        const result = Reflect.apply(child.evaluate, child, args) as Promise<unknown>;
        if (frameChecks === 1) {
          firstFrameCheck = result;
        }
        if (frameChecks !== 2) {
          return result;
        }
        let settleReturned = false;
        const returned = result.then(
          () => {
            settleReturned = true;
            return false;
          },
          () => {
            settleReturned = true;
            return false;
          }
        );
        const sawLoading = child.evaluate(
          () => (window as unknown as { settleSawLoading: Promise<boolean> }).settleSawLoading
        );
        frameSawLoading = await Promise.race([sawLoading, returned]);
        // One more round trip delivers a settle result the frame already sent.
        await child.evaluate(() => true);
        frameStillWaiting = !settleReturned;
        await heldRoute?.fulfill({ status: 200, contentType: "text/css", body: LOW_CONTRAST_CSS });
        return result;
      },
    });
    let pageChecks = 0;
    const wrapped = intercept(page, {
      frames: () => page.frames().map((frame) => (frame === child ? checksFrame : frame)),
      evaluate: async (...args: unknown[]) => {
        pageChecks += 1;
        const result = Reflect.apply(page.evaluate, page, args) as Promise<unknown>;
        if (pageChecks !== 1) {
          return result;
        }
        const returned = result.then(
          () => false,
          () => false
        );
        const sawAnimation = page.evaluate(
          () => (window as unknown as { settleSawAnimation: Promise<boolean> }).settleSawAnimation
        );
        pageSawAnimation = await Promise.race([sawAnimation, returned]);
        firstFrameResult = await firstFrameCheck;
        const held = holdStyleSheet();
        await child.evaluate((href) => {
          const link = document.createElement("link");
          link.rel = "stylesheet";
          link.href = href;
          document.head.append(link);
        }, HELD_CSS_URL);
        heldRoute = await held;
        await page.evaluate(() =>
          document
            .querySelector("p")
            ?.getAnimations()
            .forEach((animation) => animation.finish())
        );
        return result;
      },
    });
    const summary = await runAccessibilityScan(wrapped);
    assert.equal(pageSawAnimation, true, "the page's first check saw its fade-in running");
    assert.deepEqual(firstFrameResult, SETTLED, "the frame's first check had nothing to wait for");
    assert.equal(frameSawLoading, true, "the frame's next check saw the style sheet loading");
    assert.equal(frameStillWaiting, true, "that check was still waiting when the test released the style sheet");
    assert.equal(await frameTextColor(), STYLED_TEXT, "the frame's styles have applied");
    // The fade-in text and the frame's text, now styled; the page and its
    // frame each have a main landmark (landmark-unique).
    assert.equal(
      formatAccessibilityScanReport(summary),
      report({ blocking: ["color-contrast [serious] x2"], nonBlocking: ["landmark-unique [moderate] x1"] })
    );
  } finally {
    await browser.close();
  }
});

test("style sheets that failed or are never loaded do not hold the scan", async () => {
  // None of these holds the wait. An aborted or wrongly typed response, and
  // an aborted @import, end with an empty style sheet. An address that does
  // not parse, a type the browser does not load, a disabled link, links whose
  // address is empty once its ASCII whitespace (spaces, tabs, line feeds,
  // form feeds and carriage returns) is stripped, and an SVG link element end
  // with no style sheet, or never start loading one.
  // Waiting on any of them would fail the scan as not settled.
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    const page = await inMemoryPage(browser, {
      [UNLOADED_STYLES_URL]: syntheticPage(
        "Unloaded styles",
        `<link rel="stylesheet" href="${FIXTURE_ORIGIN}/aborted.css">` +
          `<link rel="stylesheet" href="${SERVED_AS_HTML_CSS_URL}">` +
          '<link rel="stylesheet" href="http://[unparsable">' +
          `<link rel="stylesheet" type="text/plain" href="${FIXTURE_ORIGIN}/plain.css">` +
          `<link rel="stylesheet" disabled href="${FIXTURE_ORIGIN}/disabled.css">` +
          '<link rel="stylesheet" href="  ">' +
          '<link rel="stylesheet" href="&#9;&#10;&#12;&#13; ">' +
          '<svg aria-hidden="true"><link/></svg>' +
          `<style>@import url("${FIXTURE_ORIGIN}/aborted-import.css");</style>`
      ),
      [SERVED_AS_HTML_CSS_URL]: "p{color:#777777}",
    });
    await page.goto(UNLOADED_STYLES_URL);
    assert.deepEqual(
      await page.evaluate(() => ({
        svgLinks: document.querySelectorAll("svg link").length,
        nullSheets: Array.from(document.querySelectorAll("link")).filter(
          (link) => link instanceof HTMLLinkElement && link.sheet === null
        ).length,
      })),
      { svgLinks: 1, nullSheets: 5 },
      "the page has the SVG link and five links that never get a style sheet"
    );
    assert.equal(hasBlockingFindings(await runAccessibilityScan(page)), false, "scanned without waiting on them");
  } finally {
    await browser.close();
  }
});

test("a style sheet whose request fails while the settle check waits does not hold the scan, while a link that a failed integrity check left without a style sheet fails it as not settled", async () => {
  // A failed request still gives a link an empty style sheet in Chromium, so
  // a link the check saw loading stops counting once its error event has
  // run: the test holds the style sheet until the check has seen it loading
  // and still waits, then answers it with status 404, as an HTML page or as
  // CSS (so the status alone fails it), or aborts it. A failed integrity
  // check instead leaves the link without a style sheet, which the page
  // cannot tell apart from one still loading, so it holds the wait until
  // the check fails as not settled; here the link has failed before the
  // scan starts.
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    const failingBody =
      '<p class="faint">Synthetic styled text.</p>' + `<script>${addHeldLink("document.head")}</script>`;
    const notFound = {
      "not found": { status: 404, contentType: "text/html", body: "<p>Not found</p>" },
      "not found as CSS": { status: 404, contentType: "text/css", body: "" },
    } as const;
    for (const failure of ["not found", "not found as CSS", "aborted"] as const) {
      const page = await inMemoryPage(browser, {
        [FAILED_LINK_URL]: syntheticPage("Failed link", failingBody).replace(
          "</head>",
          `${loadingObserver("HTMLLinkElement", "sheet")}</head>`
        ),
      });
      const holdStyleSheet = await routeHeldStyleSheet(page);
      const held = holdStyleSheet();
      await page.goto(FAILED_LINK_URL, { waitUntil: "domcontentloaded" });
      const route = await held;
      const released = releaseWhileSettleWaits(page, route, {
        beforeRelease: async () => {
          await page.evaluate(() => {
            const counted = window as unknown as { linkErrors: number };
            counted.linkErrors = 0;
            document.querySelector("link")?.addEventListener("error", () => {
              counted.linkErrors += 1;
            });
          });
          await (failure === "aborted" ? route.abort() : route.fulfill(notFound[failure]));
        },
        keepHeld: true,
      });
      const summary = await runAccessibilityScan(released.page);
      assert.equal(formatAccessibilityScanReport(summary), report({}), `${failure}: the scan ran with nothing blocking`);
      assert.equal(released.sawLoading(), true, `${failure}: the settle check saw the style sheet loading`);
      assert.equal(released.stillWaiting(), true, `${failure}: the settle check was still waiting when the request failed`);
      assert.deepEqual(
        await page.evaluate(() => {
          const link = document.querySelector("link");
          const sheet = link?.sheet ?? null;
          return {
            errors: (window as unknown as { linkErrors: number }).linkErrors,
            listedSheet: sheet !== null && Array.from(document.styleSheets).includes(sheet),
          };
        }),
        { errors: 1, listedSheet: true },
        `${failure}: the request failed with one error event and left the link a listed style sheet`
      );
      await page.context().close();
    }

    const integrityLink =
      'window.integrityErrors = 0; const link = document.createElement("link"); link.rel = "stylesheet";' +
      ` link.integrity = ${JSON.stringify(MISMATCHED_INTEGRITY)};` +
      ' link.addEventListener("error", () => { window.integrityErrors += 1; });' +
      ` link.href = ${JSON.stringify(HELD_CSS_URL)}; document.head.append(link);`;
    const page = await inMemoryPage(browser, {
      [INTEGRITY_LINK_URL]: syntheticPage(
        "Integrity link",
        '<p class="faint">Synthetic styled text.</p>' + `<script>${integrityLink}</script>`
      ),
    });
    // Answers the style sheet at once, as text/css.
    await routeHeldStyleSheet(page);
    await page.goto(INTEGRITY_LINK_URL, { waitUntil: "domcontentloaded" });
    const failedIntegrity = () =>
      page.evaluate(() => ({
        errors: (window as unknown as { integrityErrors: number }).integrityErrors,
        sheet: document.querySelector("link")?.sheet === null ? "none" : "set",
      }));
    await page.waitForFunction(
      () => (window as unknown as { integrityErrors: number }).integrityErrors > 0,
      undefined,
      { timeout: 10_000 }
    );
    assert.deepEqual(await failedIntegrity(), { errors: 1, sheet: "none" }, "the integrity check failed and left no style sheet");
    await assert.rejects(runAccessibilityScan(page), {
      message: `${NOT_SETTLED_PREFIX} (0 finite animation(s) still running or paused, 1 style sheet(s) still loading).`,
    });
    assert.deepEqual(await failedIntegrity(), { errors: 1, sheet: "none" }, "the link still had no style sheet when the scan failed");
    assert.equal(
      await page.evaluate(() => getComputedStyle(document.querySelector(".faint") ?? document.body).color),
      UNSTYLED_TEXT,
      "the style sheet never applied"
    );
  } finally {
    await browser.close();
  }
});

test("style sheets still loading hold the scan whatever their media: ones that never load fail it as not settled", async () => {
  // Media is not considered: async-CSS loaders start a style sheet as print
  // and switch it to all media once loaded, so skipping one the page does not
  // match yet could scan before its styles apply. A print style sheet, or one
  // for a width the viewport does not have, that never finishes loading
  // therefore fails the scan as not settled rather than letting it pass. The
  // test never answers their requests: a linked one, one imported for such
  // media, and one imported by a print-only sheet.
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    // Inserted by a script, as a single-page app would: parser-inserted ones
    // that are never answered would hold DOMContentLoaded.
    const insert = (tag: string, media: string, attributes: string) =>
      `{ const element = document.createElement(${JSON.stringify(tag)}); ` +
      (media === "" ? "" : `element.media = ${JSON.stringify(media)}; `) +
      `${attributes} document.head.append(element); }`;
    const importing = (url: string, media = "") =>
      `element.textContent = ${JSON.stringify(`@import url("${url}")${media === "" ? "" : ` ${media}`};`)};`;
    const unmatched =
      insert("link", "print", `element.rel = "stylesheet"; element.href = "${FIXTURE_ORIGIN}/unmatched-print.css";`) +
      insert(
        "link",
        "(min-width: 100000px)",
        `element.rel = "stylesheet"; element.href = "${FIXTURE_ORIGIN}/unmatched-wide.css";`
      ) +
      insert("style", "", importing(`${FIXTURE_ORIGIN}/unmatched-import.css`, "print")) +
      insert("style", "print", importing(`${FIXTURE_ORIGIN}/unmatched-owner.css`));
    const page = await inMemoryPage(browser, {
      [UNMATCHED_MEDIA_URL]: syntheticPage("Unmatched media", `<script>${unmatched}</script>`),
    });
    const held: Route[] = [];
    await page.route(UNMATCHED_MEDIA_CSS, (route) => {
      held.push(route);
    });
    await page.goto(UNMATCHED_MEDIA_URL, { waitUntil: "domcontentloaded" });
    const stillLoading = () =>
      page.evaluate(() => ({
        links: Array.from(document.querySelectorAll("link")).filter((link) => link.sheet === null).length,
        imports: Array.from(document.styleSheets)
          .flatMap((sheet) => Array.from(sheet.cssRules))
          .filter((rule) => rule instanceof CSSImportRule && rule.styleSheet === null).length,
      }));
    const loading = { links: 2, imports: 2 };
    assert.deepEqual(await stillLoading(), loading, "the two links and two imports are loading when the scan starts");
    await assert.rejects(runAccessibilityScan(page), {
      message: `${NOT_SETTLED_PREFIX} (0 finite animation(s) still running or paused, 4 style sheet(s) still loading).`,
    });
    assert.deepEqual(await stillLoading(), loading, "they were still loading when the scan failed");
  } finally {
    await browser.close();
  }
});

test("a style sheet address that differs from its sheet's only by a fragment does not hold the scan, while one a client-side route change re-resolved fails it as not settled", async () => {
  // A path-relative href resolves against the document's current address, so
  // a client-side route change to another directory points the link
  // elsewhere without loading anything. The link keeps the style sheet it
  // loaded, which still applies, but the scan cannot tell that apart from a
  // replaced address still loading, so it fails closed. A fragment never
  // changes the style sheet.
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    const page = await inMemoryPage(browser, {
      [ROUTE_CHANGE_URL]: syntheticPage(
        "Route change",
        '<p>Synthetic route text.</p><link rel="stylesheet" href="relative-style.css">' +
          '<link rel="stylesheet" href="../app/relative-up.css">' +
          '<link rel="stylesheet" href="/app/relative-style.css#synthetic-fragment">'
      ),
    });
    for (const url of [RELATIVE_CSS_URL, RELATIVE_UP_CSS_URL]) {
      await page.route(url, (route) => route.fulfill({ status: 200, contentType: "text/css", body: NEUTRAL_CSS }));
    }
    await page.goto(ROUTE_CHANGE_URL);
    const links = () =>
      page.evaluate(() =>
        Array.from(document.querySelectorAll("link")).map((link) => ({
          link: new URL(link.href).pathname + new URL(link.href).hash,
          sheet: link.sheet?.href ? new URL(link.sheet.href).pathname + new URL(link.sheet.href).hash : null,
          rules: link.sheet?.cssRules.length,
        }))
      );
    const margin = () =>
      page.evaluate(() => {
        const paragraph = document.querySelector("p");
        return paragraph ? getComputedStyle(paragraph).marginTop : "";
      });
    assert.deepEqual(
      await links(),
      [
        { link: "/app/relative-style.css", sheet: "/app/relative-style.css", rules: 1 },
        { link: "/app/relative-up.css", sheet: "/app/relative-up.css", rules: 1 },
        { link: "/app/relative-style.css#synthetic-fragment", sheet: "/app/relative-style.css", rules: 1 },
      ],
      "the style sheets loaded (a sheet's address has no fragment)"
    );
    assert.equal(await margin(), NEUTRAL_MARGIN, "the style sheets apply");
    assert.equal(
      formatAccessibilityScanReport(await runAccessibilityScan(page)),
      report({}),
      "scanned without waiting on the link whose address differs only by a fragment"
    );
    await page.evaluate(() => history.pushState(null, "", "/app/deep/route-page"));
    assert.deepEqual(
      await links(),
      [
        { link: "/app/deep/relative-style.css", sheet: "/app/relative-style.css", rules: 1 },
        { link: "/app/app/relative-up.css", sheet: "/app/relative-up.css", rules: 1 },
        { link: "/app/relative-style.css#synthetic-fragment", sheet: "/app/relative-style.css", rules: 1 },
      ],
      "after the route change the relative links point elsewhere and keep their style sheets"
    );
    await assert.rejects(runAccessibilityScan(page), {
      message: `${NOT_SETTLED_PREFIX} (0 finite animation(s) still running or paused, 2 style sheet(s) still loading).`,
    });
    assert.equal(await margin(), NEUTRAL_MARGIN, "the style sheets still apply");
  } finally {
    await browser.close();
  }
});

test("imports the browser never loads keep no style sheet and do not hold the scan", async () => {
  // Firefox leaves an @import whose supports() condition does not hold, and
  // WebKit one whose address does not parse, with a null style sheet for
  // good (Chromium drops or loads them). The page emulates that for exactly
  // these two rules; waiting on either would fail the scan as not settled.
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    const page = await inMemoryPage(browser, {
      [SKIPPED_IMPORTS_URL]: syntheticPage(
        "Skipped imports",
        `<style>@import url("${SKIPPED_IMPORT_CSS_URL}") supports(not (display: block));` +
          `@import url("${UNPARSABLE_IMPORT_URL}");</style>`
      ),
    });
    await page.addInitScript((skipped: string[]) => {
      const sheet = Object.getOwnPropertyDescriptor(CSSImportRule.prototype, "styleSheet");
      Object.defineProperty(CSSImportRule.prototype, "styleSheet", {
        configurable: true,
        get(this: CSSImportRule) {
          return skipped.includes(this.href) ? null : sheet?.get?.call(this);
        },
      });
    }, [SKIPPED_IMPORT_CSS_URL, UNPARSABLE_IMPORT_URL]);
    await page.goto(SKIPPED_IMPORTS_URL);
    assert.deepEqual(
      await page.evaluate(() =>
        Array.from(document.styleSheets).flatMap((sheet) =>
          Array.from(sheet.cssRules)
            .filter((rule): rule is CSSImportRule => rule instanceof CSSImportRule)
            .map((rule) => ({ supports: rule.supportsText, nullSheet: rule.styleSheet === null }))
        )
      ),
      [
        { supports: "not (display: block)", nullSheet: true },
        { supports: null, nullSheet: true },
      ],
      "the page has the two imports, each without a style sheet"
    );
    assert.equal(hasBlockingFindings(await runAccessibilityScan(page)), false, "scanned without waiting on them");
  } finally {
    await browser.close();
  }
});

test("circular imports by absolute address do not hold the scan, which checks the styles they sit in, while one by relative address fails it as not settled", async () => {
  // cycle-a.css imports itself (with a fragment) and cycle-b.css, which
  // imports cycle-a.css again, all by absolute address. Chromium never loads
  // either circular import and leaves both without a style sheet; waiting on
  // them would fail the scan as not settled. A relative address resolves
  // against its style sheet's address after any redirect, which the page
  // cannot see, so cycle-relative.css's import of itself holds the scan.
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    const page = await inMemoryPage(browser, {
      [CYCLE_IMPORTS_URL]: syntheticPage(
        "Cycle imports",
        `<link rel="stylesheet" href="${CYCLE_A_CSS_URL}"><p class="faint">Synthetic faint text.</p>`
      ),
      [RELATIVE_CYCLE_URL]: syntheticPage(
        "Relative cycle import",
        `<link rel="stylesheet" href="${RELATIVE_CYCLE_CSS_URL}"><p class="faint">Synthetic faint text.</p>`
      ),
    });
    const styleSheets: Readonly<Record<string, string>> = {
      [CYCLE_A_CSS_URL]: `@import url("${CYCLE_A_CSS_URL}#again"); @import url("${CYCLE_B_CSS_URL}"); ${LOW_CONTRAST_CSS}`,
      [CYCLE_B_CSS_URL]: `@import url("${CYCLE_A_CSS_URL}");`,
      [RELATIVE_CYCLE_CSS_URL]: `@import "cycle-relative.css"; ${LOW_CONTRAST_CSS}`,
    };
    await page.route(`${FIXTURE_ORIGIN}/styles/*.css`, (route) => {
      const body = styleSheets[route.request().url().split("#")[0]];
      return body === undefined ? route.abort() : route.fulfill({ status: 200, contentType: "text/css", body });
    });
    const faintColour = () => page.evaluate(() => getComputedStyle(document.querySelector(".faint") as Element).color);

    await page.goto(CYCLE_IMPORTS_URL);
    // In document order: cycle-a.css's import of itself, its import of
    // cycle-b.css, and cycle-b.css's import of cycle-a.css.
    const importsLoaded = () =>
      page.evaluate(() => {
        const imports = (sheet: CSSStyleSheet): boolean[] =>
          Array.from(sheet.cssRules).flatMap((rule) =>
            rule instanceof CSSImportRule
              ? [rule.styleSheet !== null, ...(rule.styleSheet === null ? [] : imports(rule.styleSheet))]
              : []
          );
        return Array.from(document.styleSheets).flatMap(imports);
      });
    assert.deepEqual(await importsLoaded(), [false, true, false], "only the import of cycle-b.css has a style sheet");
    assert.equal(await faintColour(), STYLED_TEXT, "the style sheet applies");
    assert.equal(
      formatAccessibilityScanReport(await runAccessibilityScan(page)),
      report({ blocking: ["color-contrast [serious] x1"] }),
      "scanned without waiting on the circular imports, with the styles applied"
    );

    await page.goto(RELATIVE_CYCLE_URL);
    assert.deepEqual(await importsLoaded(), [false], "the relative import of itself has no style sheet");
    assert.equal(await faintColour(), STYLED_TEXT, "the style sheet with the relative import applies");
    await assert.rejects(runAccessibilityScan(page), {
      message: `${NOT_SETTLED_PREFIX} (0 finite animation(s) still running or paused, 1 style sheet(s) still loading).`,
    });
  } finally {
    await browser.close();
  }
});

test("a scroll-driven animation does not hold the scan, which checks its content as the scroll position leaves it", async () => {
  // A reveal driven by the element's view timeline follows the scroll
  // position, not the clock, so waiting cannot change it (and would fail the
  // scan as not settled). Below the fold, the low-contrast text is at opacity
  // 0 and axe skips it; scrolled into view, it is checked.
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    const page = await inMemoryPage(browser, {
      [SCROLL_REVEAL_URL]: syntheticPage(
        "Scroll reveal",
        '<div style="height:3000px"></div>' +
          '<p style="color:#777777;background-color:#888888;font-size:16px;animation:reveal linear both;' +
          'animation-timeline:view();animation-range:entry 0% entry 100%">Synthetic revealed text.</p>' +
          "<style>@keyframes reveal{from{opacity:0}to{opacity:1}}</style>"
      ),
    });
    const revealState = () =>
      page.evaluate(() => {
        const text = document.querySelector("p");
        const animations = text?.getAnimations() ?? [];
        return {
          animations: animations.length,
          playState: animations[0]?.playState,
          clockTimed: typeof animations[0]?.effect?.getComputedTiming().endTime === "number",
          opacity: text ? getComputedStyle(text).opacity : "",
        };
      });
    await page.goto(SCROLL_REVEAL_URL);
    // Playwright would stop each wait after its 30 s default; 10 s is ample.
    const opacityWait = { timeout: 10_000 };
    // The view timeline becomes active at the first rendering update after
    // load; until then the reveal has no effect and the text shows.
    await page.waitForFunction(
      () => getComputedStyle(document.querySelector("p") as Element).opacity === "0",
      undefined,
      opacityWait
    );
    assert.deepEqual(
      await revealState(),
      { animations: 1, playState: "running", clockTimed: false, opacity: "0" },
      "the reveal runs on a scroll timeline and holds the text at opacity 0 below the fold"
    );
    assert.equal(hasBlockingFindings(await runAccessibilityScan(page)), false, "below the fold, nothing blocks");

    await page.evaluate(() => document.querySelector("p")?.scrollIntoView({ block: "center" }));
    await page.waitForFunction(
      () => getComputedStyle(document.querySelector("p") as Element).opacity === "1",
      undefined,
      opacityWait
    );
    assert.equal(
      formatAccessibilityScanReport(await runAccessibilityScan(page)),
      report({ blocking: ["color-contrast [serious] x1"] }),
      "scrolled into view, the text is checked"
    );
  } finally {
    await browser.close();
  }
});

test("the settle wait also covers frames: it scans the end state of a frame's finite animation", async () => {
  // The fade-in fixture as a frame document, held for 600 s. The test
  // finishes it only once the helper's settle check in that frame has seen it
  // running, so no wall-clock timing is involved.
  const held = FIXTURES["fade-in"].replace("ease-in 3s both", "ease-in 600s both");
  assert.notEqual(held, FIXTURES["fade-in"], "the frame holds the fade-in for 600 s");
  const observer =
    "<script>window.settleSawAnimation = new Promise((resolve) => {" +
    "const original = Document.prototype.getAnimations;" +
    "Document.prototype.getAnimations = function () {" +
    "const animations = original.call(this);" +
    'if (animations.some((animation) => animation.playState === "running")) resolve(true);' +
    "return animations; }; });</script>";
  const observed = held.replace("</head>", `${observer}</head>`);
  assert.notEqual(observed, held, "the frame reports when a settle check sees the fade-in");
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    const page = await inMemoryPage(browser, {
      [FADE_FRAMED_URL]: framedPage("Fade framed", FADE_FRAME_URL),
      [FADE_FRAME_URL]: observed,
    });
    const frameAnimationState = () =>
      childFrame(page).evaluate(() => {
        const text = document.querySelector("p");
        return {
          running: (text?.getAnimations() ?? []).filter((animation) => animation.playState === "running").length,
          opacity: text ? getComputedStyle(text).opacity : "",
        };
      });
    const PENDING = { running: 1, opacity: "0" };

    // Control: scanned while the frame's fade-in is pending, nothing blocks.
    await page.goto(FADE_FRAMED_URL);
    assert.deepEqual(await frameAnimationState(), PENDING, "control scan starts while the fade-in is pending");
    const immediate = summarizeAxeResults(await analyzeWithin(browser, page));
    assert.deepEqual(await frameAnimationState(), PENDING, "control scan ended while the fade-in was pending");
    assert.equal(hasBlockingFindings(immediate), false, "scanned before the fade-in, nothing blocks");

    await page.goto(FADE_FRAMED_URL);
    const child = childFrame(page);
    let checkedFrame = false;
    let settleSawAnimation = false;
    let settleStillWaiting = false;
    const finishesAfterFrameCheck = (frame: Frame) =>
      intercept(frame, {
        evaluate: async (...args: unknown[]) => {
          if (checkedFrame) {
            return Reflect.apply(frame.evaluate, frame, args);
          }
          checkedFrame = true;
          const result = Reflect.apply(frame.evaluate, frame, args) as Promise<unknown>;
          let settleReturned = false;
          const returned = result.then(
            () => {
              settleReturned = true;
              return false;
            },
            () => {
              settleReturned = true;
              return false;
            }
          );
          const sawAnimation = frame.evaluate(
            () => (window as unknown as { settleSawAnimation: Promise<boolean> }).settleSawAnimation
          );
          settleSawAnimation = await Promise.race([sawAnimation, returned]);
          // One more round trip delivers a settle result the frame already sent.
          await frame.evaluate(() => true);
          settleStillWaiting = !settleReturned;
          await frame.evaluate(() =>
            document
              .querySelector("p")
              ?.getAnimations()
              .forEach((animation) => animation.finish())
          );
          return result;
        },
      });
    const wrapped = intercept(page, {
      frames: () => page.frames().map((frame) => (frame === child ? finishesAfterFrameCheck(frame) : frame)),
    });
    const summary = await runAccessibilityScan(wrapped);
    assert.equal(checkedFrame, true, "the helper ran its settle check in the frame");
    assert.equal(settleSawAnimation, true, "the frame's settle check saw the fade-in running");
    assert.equal(settleStillWaiting, true, "the settle check was still waiting when the test finished the fade-in");
    assert.deepEqual(await frameAnimationState(), { running: 0, opacity: "1" }, "the fade-in has finished");
    // The page and its frame each have a main landmark (landmark-unique).
    assert.equal(
      formatAccessibilityScanReport(summary),
      report({ blocking: ["color-contrast [serious] x1"], nonBlocking: ["landmark-unique [moderate] x1"] })
    );
  } finally {
    await browser.close();
  }
});

test("a frame removed while the settle check waits on it fails the scan as a change", async () => {
  const held = FIXTURES["fade-in"].replace("ease-in 3s both", "ease-in 600s both");
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    const page = await inMemoryPage(browser, {
      [FADE_FRAMED_URL]: framedPage("Fade framed", FADE_FRAME_URL),
      [FADE_FRAME_URL]: held,
    });
    await page.goto(FADE_FRAMED_URL);
    const child = childFrame(page);
    let removed = false;
    const removedDuringCheck = (frame: Frame) =>
      intercept(frame, {
        evaluate: async (...args: unknown[]) => {
          const result = Reflect.apply(frame.evaluate, frame, args) as Promise<unknown>;
          result.catch(() => undefined);
          if (!removed) {
            removed = true;
            await page.evaluate(() => document.querySelector("iframe")?.remove());
          }
          return result;
        },
      });
    const wrapped = intercept(page, {
      frames: () => page.frames().map((frame) => (frame === child ? removedDuringCheck(frame) : frame)),
    });
    await assert.rejects(runAccessibilityScan(wrapped), { message: NAVIGATED });
    assert.equal(removed, true, "the frame was removed during its settle check");
  } finally {
    await browser.close();
  }
});

test("a frame that blocks scripts fails the scan: as untested, or, while it holds an animation, as a page that could not be checked, before axe starts", async () => {
  // The fade-in fixture as a frame document, held for 600 s, in an iframe
  // whose empty sandbox blocks scripts: the settle check there cannot end its
  // own wait, so the step stops waiting for its reply at the reply limit.
  const held = FIXTURES["fade-in"].replace("ease-in 3s both", "ease-in 600s both");
  const unsandboxed = framedPage("Sandboxed fade", FADE_FRAME_URL);
  const sandboxed = unsandboxed.replace("<iframe ", '<iframe sandbox="" ');
  assert.notEqual(sandboxed, unsandboxed, "the frame blocks scripts");
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    const animated = await inMemoryPage(browser, { [FADE_FRAMED_URL]: sandboxed, [FADE_FRAME_URL]: held });
    await animated.goto(FADE_FRAMED_URL);
    const animatedPhases = recordsPhases(animated);
    const startedAt = performance.now();
    await assert.rejects(runAccessibilityScan(animatedPhases.page), { message: SETTLE_CHECK_FAILED });
    const tookMs = performance.now() - startedAt;
    assert.ok(tookMs >= SETTLE_REPLY_LIMIT_MS - 50, `the step waited for the reply limit, not failing at once (${Math.round(tookMs)} ms)`);
    assert.deepEqual(animatedPhases.phases(), { settle: 1, axe: 0, final: 0, other: 0 }, "one settle check and no axe");

    // Control: with nothing to wait for, the settle check replies and axe
    // reports the frame as untested; the frame's unnamed button is not found.
    const plain = await inMemoryPage(browser, { [FADE_FRAMED_URL]: sandboxed, [FADE_FRAME_URL]: FAILING_FRAME });
    await plain.goto(FADE_FRAMED_URL);
    const summary = await runAccessibilityScan(plain);
    assert.equal(formatAccessibilityScanReport(summary), report({ untested: ["frame-tested [critical] x1"] }));
    assert.equal(hasBlockingFindings(summary), true, "the untested frame fails the step");
  } finally {
    await browser.close();
  }
});

// ── 3. Rendered self-test in a child Cucumber process ───────────────────────

interface Expectation {
  status: "passed" | "failed";
  report?: string;
  error?: string;
  /** Traffic the self-test isolation blocked and counted (default: none). */
  blocked?: { requests: number; webSockets: number };
  /** Exact visible steps (keyword and text), in order, where they matter. */
  steps?: string[];
}

const blockedTraffic = (blocked: Expectation["blocked"]) =>
  `Self-test network isolation (launch flags reported by the browser: ${ISOLATED_CHROMIUM_ARGS.length}/${ISOLATED_CHROMIUM_ARGS.length}): blocked ${blocked?.requests ?? 0} request(s), ${blocked?.webSockets ?? 0} WebSocket(s); scenario context closed: yes`;

const EXPECTATIONS: Record<string, Expectation> = {
  "Passes: clean synthetic page": { status: "passed", report: report({}) },
  "Passes: infinite animations do not block the scan": { status: "passed", report: report({}) },
  "Passes: moderate violations are reported without failing": {
    status: "passed",
    report: report({
      nonBlocking: [
        "landmark-one-main [moderate] x1",
        "page-has-heading-one [moderate] x1",
        "region [moderate] x1",
        "meta-viewport-large [minor] x1",
      ],
    }),
  },
  "Passes: incomplete results are reported for manual review": {
    status: "passed",
    report: report({ review: ["color-contrast [serious] x1"] }),
  },
  "Passes: outbound traffic from the page is blocked and counted": {
    status: "passed",
    report: report({}),
    blocked: { requests: 3, webSockets: 1 },
    // The wait for the page's own attempts and the service worker check are
    // part of what is verified.
    steps: [
      'Given the accessibility scan self-test fixture "outbound-requests" is open',
      "Then the self-test isolation has refused 3 requests and 1 WebSocket",
      "Then the self-test page cannot register a service worker",
      `Then ${ACCESSIBILITY_SCAN_STEP_TEXT}`,
    ],
  },
  "Passes: keyboard focus survives the scan": {
    status: "passed",
    report: report({}),
    // The keyboard assertions around the scan are part of what is verified.
    steps: [
      'Given the accessibility scan self-test fixture "clean" is open',
      "When the self-test user presses Tab",
      'Then the self-test keyboard focus is on "Display name"',
      `Then ${ACCESSIBILITY_SCAN_STEP_TEXT}`,
      'Then the self-test keyboard focus is on "Display name"',
      "When the self-test user presses Tab",
      'Then the self-test keyboard focus is on "Save"',
    ],
  },
  "Fails: critical and serious violations": {
    status: "failed",
    report: report({
      blocking: [
        "button-name [critical] x1",
        "image-alt [critical] x1",
        "label [critical] x1",
        "color-contrast [serious] x1",
      ],
    }),
  },
  "Fails: low-contrast text that fades in is scanned once settled": {
    status: "failed",
    report: report({ blocking: ["color-contrast [serious] x1"] }),
  },
  "Fails: a frame the scanner cannot test": {
    status: "failed",
    report: report({ untested: ["frame-tested [critical] x1"] }),
  },
  "Fails: a page whose animations never settle": {
    status: "failed",
    // One long running and one paused finite animation.
    error: `${NOT_SETTLED_PREFIX} (2 finite animation(s) still running or paused, 0 style sheet(s) still loading).`,
  },
  "Fails: a page that breaks the scanner": {
    status: "failed",
    error: SCANNER_ERROR,
    steps: [
      'Given the accessibility scan self-test fixture "scanner-error" is open',
      `Then ${ACCESSIBILITY_SCAN_STEP_TEXT}`,
    ],
  },
  "Fails: a scanner error carrying page content is not reported": {
    status: "failed",
    error: SCANNER_ERROR,
    // Pinned so the scenario cannot drift to the plain scanner error page,
    // whose error carries no page content to leave out.
    steps: [
      'Given the accessibility scan self-test fixture "hostile-scanner-error" is open',
      `Then ${ACCESSIBILITY_SCAN_STEP_TEXT}`,
    ],
  },
  "Fails: rules that error inside the scanner are a coverage failure": {
    status: "failed",
    report: report({
      errored: ["landmark-one-main [moderate] x1", "page-has-heading-one [moderate] x1"],
    }),
  },
  "Fails: a closed page": { status: "failed", error: CLOSED_PAGE },
};

/** Passing scenarios whose report lists findings must also print it. */
function expectsAttentionNotice(expected: Expectation): boolean {
  return expected.status === "passed" && expected.report !== undefined && expected.report.includes("\n  - ");
}

function assertScenario(scenario: JsonScenario): void {
  const expected = EXPECTATIONS[scenario.name];
  for (const step of scenario.steps) {
    decode(step).forEach((text) => {
      assertNoLeaks(text, `${scenario.name} attachment`);
      assertNoLocalPaths(text, `${scenario.name} attachment`);
    });
  }

  // Hidden steps are the self-test's Before/After hooks (context setup and
  // teardown); a failure there must not hide behind a failing scan step.
  const hooks = scenario.steps.filter((step) => step.hidden);
  for (const hook of hooks) {
    assert.equal(hook.result.status, "passed", `${scenario.name}: ${hook.keyword} hook passed`);
  }
  assert.deepEqual(
    hooks.map((step) => step.keyword.trim()),
    ["Before", "After"],
    `${scenario.name}: exactly the self-test Before and After hooks ran`
  );
  // The After hook reports what the context-wide deny-all rules blocked over
  // the whole scenario, including during the scan.
  assert.deepEqual(decode(hooks[0]), [], `${scenario.name}: Before hook attaches nothing`);
  assert.deepEqual(
    decode(hooks[1]),
    [blockedTraffic(expected.blocked)],
    `${scenario.name}: exactly the expected traffic was blocked`
  );

  const steps = scenario.steps.filter((step) => !step.hidden);
  if (expected.steps !== undefined) {
    assert.deepEqual(
      steps.map((step) => `${step.keyword.trim()} ${step.name}`),
      expected.steps,
      `${scenario.name}: exactly the expected steps ran, in order`
    );
  }
  const scanSteps = steps.filter((step) => step.name === ACCESSIBILITY_SCAN_STEP_TEXT);
  assert.equal(scanSteps.length, 1, `${scenario.name}: one scan step`);
  const scan = scanSteps[0];

  for (const step of steps.filter((s) => s !== scan)) {
    assert.equal(step.result.status, "passed", `${scenario.name}: step "${step.name}" passed`);
    assert.deepEqual(decode(step), [], `${scenario.name}: step "${step.name}" attaches nothing`);
  }

  assert.equal(scan.result.status, expected.status, `${scenario.name}: scan step status`);
  const attachments = decode(scan);
  const message = scan.result.error_message ?? "";
  assertNoLeaks(message, `${scenario.name} error message`);

  if (expected.report !== undefined) {
    assert.deepEqual(attachments, [expected.report], `${scenario.name}: report attachment`);
  } else {
    assert.deepEqual(attachments, [], `${scenario.name}: no report when the scan did not complete`);
  }
  // Exactly the approved text: nothing added from the page, and no stack frames.
  // The report was already screened for leak markers and local paths, so a
  // mismatch prints only screened text.
  assert.equal(
    scan.result.error_message,
    approvedMessage(expected),
    `${scenario.name}: the step records exactly the approved error message`
  );
}

/** The exact error message a scan step must record (none when it passes). */
function approvedMessage(expected: Expectation): string | undefined {
  if (expected.status === "passed") {
    return undefined;
  }
  return expected.error ?? `${FAILURE_PREFIX}\n${expected.report}`;
}

test("rendered synthetic pages produce the expected step outcomes", () => {
  // Network isolation relies on Chromium's host resolver rules, so the
  // self-test never silently substitutes another engine for BROWSER.
  const requested = process.env.BROWSER;
  assert.ok(
    requested === undefined || requested === "" || requested === "chromium",
    "The accessibility scan self-test runs on Chromium only (its network isolation uses Chromium host resolver rules); unset BROWSER."
  );

  const tempDir = fs.mkdtempSync(path.join(os.tmpdir(), "accessibility-scan-selftest-"));
  try {
    // Gate: confirm exactly the expected self-test scenarios, from the
    // self-test feature only, before any browser is launched.
    const dryRun = runSelfTest(tempDir, ["--dry-run"]);
    assert.equal(dryRun.child.status, 0, `dry run succeeded\n${shown(dryRun.child.stderr)}`);
    // Every channel of the dry run, as for the rendered run below: it prints
    // nothing, and its reports are screened first, so the comparisons below
    // print only screened text.
    assert.ok(
      dryRun.child.stdout === "",
      `dry-run stdout is empty (${dryRun.child.stdout.length} characters)`
    );
    assert.ok(dryRun.child.stderr === "", `dry-run stderr is empty\n${shown(dryRun.child.stderr)}`);
    assertNoLeaks(dryRun.rawReport, `dry-run ${JSON_REPORT}`);
    assertNoLocalPaths(dryRun.rawReport, `dry-run ${JSON_REPORT}`);
    assertNoLeaks(dryRun.rawMessages, `dry-run ${MESSAGE_STREAM}`);
    assertNoLocalPaths(dryRun.rawMessages, `dry-run ${MESSAGE_STREAM}`);
    assert.deepEqual(
      dryRun.features.map((feature) => path.normalize(feature.uri)),
      [path.normalize(SELFTEST_FEATURE)],
      "only the self-test feature is selected"
    );
    assert.deepEqual(
      dryRun.features.flatMap((f) => f.elements.map((s) => s.name)).sort(),
      Object.keys(EXPECTATIONS).sort(),
      "exactly the expected scenarios are selected"
    );

    const run = runSelfTest(tempDir, []);
    assert.equal(
      run.child.status,
      1,
      `Cucumber exits 1 because the "Fails:" scenarios fail by design.\n${shown(run.child.stderr)}`
    );
    // stdout gets only the snippets formatter, which prints nothing while
    // every step is defined, so anything a step or hook printed there fails
    // this check (which never repeats it).
    assert.ok(run.child.stdout === "", `Cucumber stdout is empty (${run.child.stdout.length} characters)`);
    assertNoLeaks(run.child.stderr, "Cucumber stderr");
    assertNoLeaks(run.rawReport, JSON_REPORT);
    assertNoLeaks(run.rawMessages, MESSAGE_STREAM);
    // The failing scan steps' errors are recorded without stack frames.
    assertNoLocalPaths(run.child.stderr, "Cucumber stderr");
    assertNoLocalPaths(run.rawReport, JSON_REPORT);
    assertNoLocalPaths(run.rawMessages, MESSAGE_STREAM);

    // Exit code 1 is also what a failing BeforeAll/AfterAll hook produces, so
    // prove the run itself completed: an errored test-run hook aborts the run
    // before Cucumber emits testRunFinished.
    assert.equal(run.messages.testRunFinished.length, 1, "the test run finished exactly once");
    assert.equal(run.messages.testRunFinished[0].success, false, "the run failed only by design");
    assert.equal(run.messages.testRunFinished[0].exception, undefined, "the run raised no exception");
    const scenarioCount = Object.keys(EXPECTATIONS).length;
    assert.equal(run.messages.testCasesStarted, scenarioCount, "every scenario started once");
    assert.equal(run.messages.testCasesFinished.length, scenarioCount, "every scenario finished once");
    assert.ok(
      run.messages.testCasesFinished.every((finished) => !finished.willBeRetried),
      "no scenario was retried"
    );

    const scenarios = run.features.flatMap((feature) => feature.elements);
    assert.deepEqual(
      scenarios.map((scenario) => scenario.name).sort(),
      Object.keys(EXPECTATIONS).sort(),
      "every self-test scenario ran exactly once"
    );
    scenarios.forEach(assertScenario);
    // The message stream keeps each failed step's error in a structured form
    // too: exactly the approved messages, with no stack frames (Cucumber 13
    // repeats the message as the stack trace of a stack without frames). It was
    // screened above, so a mismatch prints only screened text.
    assert.deepEqual(
      run.messages.failedSteps.map((step) => step.message).sort(),
      Object.values(EXPECTATIONS)
        .map(approvedMessage)
        .filter((message) => message !== undefined)
        .sort(),
      "the message stream records exactly the approved error messages"
    );
    assert.ok(
      run.messages.failedSteps.every((step) => ["", step.message].includes(step.stackTrace ?? "")),
      "the message stream records no stack frames for a failed step"
    );

    // stderr holds exactly the attention notices of passing scenarios with
    // findings, in run order, and nothing else (no stray errors or warnings).
    const expectedStderr = scenarios
      .map((scenario) => EXPECTATIONS[scenario.name])
      .filter(expectsAttentionNotice)
      .map((expected) => `${ATTENTION_PREFIX}\n${expected.report}`)
      .join("\n");
    assert.equal(
      run.child.stderr.replace(/\r\n/g, "\n").trimEnd(),
      expectedStderr,
      "stderr contains only the attention notices"
    );
  } finally {
    fs.rmSync(tempDir, { recursive: true, force: true });
  }
});

// ── 4. Discovery and isolation (offline, non-executing) ─────────────────────
// Child processes load configuration or support code without running any
// hook, browser or scenario. The default profile's support code is never
// loaded: support/config.ts reads tests/e2e/.env at import time. Every child
// installs the self-test load guard first, so a stray import is refused
// before it runs rather than detected afterwards.

interface DiscoveryOutput {
  loadedModules: string[];
  dotenvLoaded: boolean;
  resolutions?: { sourceFiles: string[]; supportFiles: string[] }[];
  plannedFiles?: string[];
  sourceErrors?: number;
  stepDefinitions?: { uri: string; matches: boolean }[];
  hookUris?: string[];
}

const DISCOVERY_SCRIPT = `
require("./${LOAD_GUARD}").installLoadGuard(process.cwd());
const path = require("node:path");
const { loadConfiguration, loadSources, loadSupport } = require("@cucumber/cucumber/api");
// The path resolver that loadSources and loadSupport themselves use (an
// exported internal of the locked Cucumber version): it lists every feature
// file and support file before any tag or name filter.
const { resolvePaths } = require("@cucumber/cucumber/lib/paths/paths");
const quietLogger = { debug() {}, info() {}, warn() {}, error() {} };
const cwd = process.cwd();
const environment = { cwd };
const relative = (file) => path.normalize(path.isAbsolute(file) ? path.relative(cwd, file) : file);
const describeSupport = (support) => ({
  stepDefinitions: support.stepDefinitions.map((d) => ({
    uri: relative(d.uri),
    matches: d.matchesStepName(process.env.${STEP_TEXT_ENV}),
  })),
  hookUris: [
    ...support.beforeTestRunHookDefinitions,
    ...support.afterTestRunHookDefinitions,
    ...support.beforeTestCaseHookDefinitions,
    ...support.afterTestCaseHookDefinitions,
    ...support.beforeTestStepHookDefinitions,
    ...support.afterTestStepHookDefinitions,
  ].map((h) => relative(h.uri)),
});
(async () => {
  const mode = process.env.${DISCOVERY_MODE_ENV};
  let output = {};
  if (mode === "default-profile") {
    // Path resolution and feature parsing only; no support code is loaded.
    const { runConfiguration } = await loadConfiguration({}, environment);
    const resolve = async (sources) => {
      const resolved = await resolvePaths(quietLogger, cwd, sources, runConfiguration.support);
      return {
        sourceFiles: resolved.sourcePaths.map(relative).sort(),
        supportFiles: [...resolved.requirePaths, ...resolved.importPaths].map(relative).sort(),
      };
    };
    // As configured, and with no paths (Cucumber then falls back to its
    // default features glob), so the check holds with or without them.
    output.resolutions = [
      await resolve(runConfiguration.sources),
      await resolve({ ...runConfiguration.sources, paths: [] }),
    ];
    const sources = await loadSources(runConfiguration.sources, environment);
    output.plannedFiles = [...new Set(sources.plan.map((pickle) => relative(pickle.uri)))].sort();
    output.sourceErrors = sources.errors.length;
  } else if (mode === "step-module") {
    const { runConfiguration } = await loadConfiguration(
      {
        file: false,
        provided: { requireModule: ["ts-node/register"], require: ["${STEP_MODULE}"] },
      },
      environment
    );
    output = describeSupport(await loadSupport(runConfiguration, environment));
  } else if (mode === "self-test") {
    const { runConfiguration } = await loadConfiguration({ file: "${SELFTEST_CONFIG}" }, environment);
    output = describeSupport(await loadSupport(runConfiguration, environment));
  } else {
    throw new Error("unknown mode");
  }
  const loaded = Object.keys(require.cache);
  // Module filenames are resolved through symlinks and junctions; so is the root here.
  const realCwd = require("node:fs").realpathSync(cwd);
  output.loadedModules = loaded
    .filter((file) => file.startsWith(realCwd + path.sep) && !file.includes("node_modules") && file.endsWith(".ts"))
    .map((file) => path.normalize(path.relative(realCwd, file)))
    .sort();
  output.dotenvLoaded = loaded.some((file) => /[\\\\/]dotenv[\\\\/]/.test(file));
  process.stdout.write("\\nDISCOVERY " + JSON.stringify(output) + "\\n");
})().catch((error) => {
  // Local paths (e.g. the user profile) are replaced before printing: in any
  // letter case, with either slash, and as file URLs.
  const { pathToFileURL } = require("node:url");
  const asciiLower = (text) => text.replace(/[A-Z]/g, (c) => c.toLowerCase());
  const replaceAll = (text, value, label) => {
    const lower = asciiLower(text);
    const needle = asciiLower(value);
    let out = "";
    let from = 0;
    for (let at = lower.indexOf(needle); at !== -1; at = lower.indexOf(needle, from)) {
      out += text.slice(from, at) + label;
      from = at + needle.length;
    }
    return out + text.slice(from);
  };
  const redact = (text, value, label) =>
    value
      ? [pathToFileURL(value).href, value, value.split(path.sep).join("/")].reduce(
          (result, form) => replaceAll(result, form, label),
          text
        )
      : text;
  // Each path both as given and resolved through links (Node reports module
  // paths resolved), the checkout before the home directory that may hold it.
  const resolvedPath = (value) => {
    try { return require("node:fs").realpathSync(value); } catch { return value; }
  };
  const home = require("node:os").homedir();
  const message = [
    [resolvedPath(cwd), "<e2e>"],
    [cwd, "<e2e>"],
    [resolvedPath(home), "<home>"],
    [home, "<home>"],
  ].reduce((text, [value, label]) => redact(text, value, label), String(error && error.message));
  process.stderr.write(message + "\\n");
  process.exitCode = 1;
});
`;

function discover(mode: string, extraEnv: Record<string, string> = {}): DiscoveryOutput {
  const child = runNode(["-e", DISCOVERY_SCRIPT], {
    [DISCOVERY_MODE_ENV]: mode,
    [STEP_TEXT_ENV]: ACCESSIBILITY_SCAN_STEP_TEXT,
    ...extraEnv,
  });
  assert.equal(child.status, 0, `${mode} discovery succeeded\n${shown(child.stderr)}`);
  const line = child.stdout.split(/\r?\n/).find((l) => l.startsWith("DISCOVERY "));
  assert.ok(line, `${mode} discovery printed its result`);
  return parseChildJson(line.slice("DISCOVERY ".length), `${mode} discovery result`) as DiscoveryOutput;
}

const SHARED_SUPPORT = [path.normalize("support/config.ts"), path.normalize("support/hooks.ts")];

test("the default profile would load the step module and no self-test file", () => {
  const output = discover("default-profile");
  assert.deepEqual(output.loadedModules, [], "no support code was loaded");
  assert.equal(output.dotenvLoaded, false, "no .env loader was imported");
  const isSuiteFeature = (file: string) => file.startsWith(`features${path.sep}`);
  // Every file Cucumber would load, before any tag or name filter, with the
  // configured paths and with its fallback glob. The feature checks are
  // sentinels that keep the others from passing on an empty list; which
  // features the profile selects is up to cucumber.js, not this step.
  const resolutions = output.resolutions ?? [];
  assert.equal(resolutions.length, 2, "the configured and the fallback paths were both resolved");
  for (const [index, { sourceFiles, supportFiles }] of resolutions.entries()) {
    const label = index === 0 ? "configured paths" : "fallback glob";
    assert.ok(
      supportFiles.includes(path.normalize(STEP_MODULE)),
      `${label}: the default support patterns include the step module`
    );
    assert.ok(sourceFiles.some(isSuiteFeature), `${label} sentinel: the suite's features are found`);
    for (const file of [...sourceFiles, ...supportFiles]) {
      assert.ok(!file.startsWith("self-tests"), `${label}: default profile does not load ${file}`);
    }
  }
  // The scenarios the default profile would plan, after its filters.
  assert.equal(output.sourceErrors, 0, "the default feature catalog parses without errors");
  const planned = output.plannedFiles ?? [];
  assert.ok(planned.some(isSuiteFeature), "sentinel: the default plan includes the suite's scenarios");
  for (const file of planned) {
    assert.ok(!file.startsWith("self-tests"), `default profile does not plan ${file}`);
  }
});

test("the step module registers exactly one matching step and no hooks", () => {
  const output = discover("step-module");
  assert.deepEqual(output.stepDefinitions, [{ uri: path.normalize(STEP_MODULE), matches: true }]);
  assert.deepEqual(output.hookUris, [], "the step module registers no hooks");
  assert.deepEqual(
    output.loadedModules,
    [path.normalize(STEP_MODULE), path.normalize(HELPER_MODULE)].sort(),
    "only the step module and its helper were loaded"
  );
  assert.equal(output.dotenvLoaded, false, "no .env loader was imported");
});

test("the self-test loads none of the suite's hooks, config or .env", () => {
  const tempDir = fs.mkdtempSync(path.join(os.tmpdir(), "accessibility-scan-discovery-"));
  try {
    const output = discover("self-test", { [REPORT_ENV]: path.join(tempDir, "unused.json") });
    for (const shared of SHARED_SUPPORT) {
      assert.ok(!output.loadedModules.includes(shared), `${shared} is not loaded`);
    }
    assert.equal(output.dotenvLoaded, false, "no .env loader was imported");
    assert.ok(output.hookUris && output.hookUris.length > 0, "self-test hooks are registered");
    for (const uri of output.hookUris ?? []) {
      assert.equal(uri, path.normalize(SELFTEST_SUPPORT), "every hook comes from the self-test support");
    }
    assert.deepEqual(
      output.stepDefinitions?.filter((d) => d.matches).map((d) => d.uri),
      [path.normalize(STEP_MODULE)],
      "the self-test uses the real consumer step"
    );
  } finally {
    fs.rmSync(tempDir, { recursive: true, force: true });
  }
});

test("the self-test config refuses to publish reports or use a remote browser", () => {
  // Loading the config is enough: it refuses before Cucumber could publish
  // anything or Playwright could launch a browser.
  const loadConfig = (env: Record<string, string>, args: string[] = []) =>
    runNode(["-e", `require("./${SELFTEST_CONFIG}")`, "--", ...args], {
      [REPORT_ENV]: path.join(os.tmpdir(), "accessibility-scan-unused.json"),
      ...env,
    });

  const control = loadConfig({});
  assert.equal(control.status, 0, `the config loads without those settings\n${shown(control.stderr)}`);

  const refused: { setting: string; env?: Record<string, string>; args?: string[] }[] = [
    { setting: "CUCUMBER_PUBLISH_ENABLED", env: { CUCUMBER_PUBLISH_ENABLED: "1" } },
    { setting: "CUCUMBER_PUBLISH_TOKEN", env: { CUCUMBER_PUBLISH_TOKEN: "synthetic-publish-token" } },
    { setting: "SELENIUM_REMOTE_URL", env: { SELENIUM_REMOTE_URL: "http://selenium.invalid" } },
    { setting: "SELENIUM_REMOTE_HEADERS", env: { SELENIUM_REMOTE_HEADERS: "synthetic-publish-token" } },
    { setting: "SELENIUM_REMOTE_CAPABILITIES", env: { SELENIUM_REMOTE_CAPABILITIES: "{}" } },
    { setting: "--publish", args: ["--publish"] },
    { setting: "--publish", args: ["--publish=synthetic-publish-token"] },
  ];
  for (const [index, { setting, env = {}, args = [] }] of refused.entries()) {
    // Never echo an argument value into a failure message.
    const label = args.length > 0 ? `${setting} argument (case ${index})` : setting;
    const child = loadConfig(env, args);
    assert.notEqual(child.status, 0, `${label} is refused`);
    assert.ok(
      child.stderr.includes(
        `Remove ${setting}: the accessibility scan self-test never publishes reports or uses a remote browser.`
      ),
      `${label}: fixed refusal message naming only the setting`
    );
    assert.ok(!child.stderr.includes("synthetic-publish-token"), `${label}: no setting value is printed`);
  }
});

test("the load guard refuses the suite's support code and the .env loader before they run", (t) => {
  // Synthetic tree: a probe under support/ records whether it was evaluated.
  // dotenv's main module only defines functions, and the child runs in the
  // temporary directory, so even a broken guard reads no real .env file.
  const tempRoot = fs.mkdtempSync(path.join(os.tmpdir(), "accessibility-scan-load-guard-"));
  const linkRoot = `${tempRoot}-link`;
  const supportLinkRoot = `${tempRoot}-support-link`;
  try {
    const probe = path.join(tempRoot, "support", "nested", "probe.js");
    const early = path.join(tempRoot, "support", "nested", "early.js");
    const outside = path.join(tempRoot, "other", "allowed.js");
    fs.mkdirSync(path.dirname(probe), { recursive: true });
    fs.mkdirSync(path.dirname(outside), { recursive: true });
    fs.mkdirSync(path.join(tempRoot, "support", "helpers"), { recursive: true });
    // The guard only accepts a root that holds the World and the scan helper
    // (never loaded here).
    fs.writeFileSync(path.join(tempRoot, "support", "world.ts"), "");
    fs.writeFileSync(path.join(tempRoot, "support", "helpers", "accessibility-scan.ts"), "");
    fs.writeFileSync(probe, "globalThis.probeRan = true;\n");
    fs.writeFileSync(early, "module.exports = 'early';\n");
    fs.writeFileSync(outside, "module.exports = 'allowed';\n");
    const dotenv = require.resolve("dotenv", { paths: [E2E_ROOT] });
    const script = `
      const { installLoadGuard, LOAD_GUARD_MESSAGE, WRONG_ROOT_MESSAGE } = require(${JSON.stringify(path.join(E2E_ROOT, LOAD_GUARD))});
      const install = (root) => {
        try { installLoadGuard(root); return "installed"; }
        catch (error) {
          return error.message === WRONG_ROOT_MESSAGE ? "wrong root"
            : error.message === LOAD_GUARD_MESSAGE ? "refused" : "other error";
        }
      };
      const attempt = (file) => {
        try { require(file); return "loaded"; }
        catch (error) { return error.message === LOAD_GUARD_MESSAGE ? "refused" : "other error"; }
      };
      const result = { wrongRoot: install(${JSON.stringify(path.dirname(outside))}) };
      // A support module loaded before the guard makes installing it fail.
      require(${JSON.stringify(early)});
      result.afterSupportLoaded = install(${JSON.stringify(tempRoot)});
      // The cache holds it under its resolved path (e.g. /private/var on macOS).
      delete require.cache[require.resolve(${JSON.stringify(early)})];
      result.install = install(${JSON.stringify(tempRoot)});
      Object.assign(result, {
        support: attempt(${JSON.stringify(probe)}),
        dotenv: attempt(${JSON.stringify(dotenv)}),
        outside: attempt(${JSON.stringify(outside)}),
        probeRan: globalThis.probeRan === true,
        dotenvCached: Object.keys(require.cache).some((file) => /[\\\\/]dotenv[\\\\/]/.test(file)),
      });
      process.stdout.write("GUARD " + JSON.stringify(result) + "\\n");
    `;
    const child = runNode(["-e", script], {}, tempRoot);
    assert.equal(child.status, 0, `guard probe ran\n${shown(child.stderr)}`);
    const line = child.stdout.split(/\r?\n/).find((l) => l.startsWith("GUARD "));
    assert.ok(line, "guard probe printed its result");
    assert.deepEqual(parseChildJson(line.slice("GUARD ".length), "guard probe result"), {
      wrongRoot: "wrong root",
      afterSupportLoaded: "refused",
      install: "installed",
      support: "refused",
      dotenv: "refused",
      outside: "loaded",
      probeRan: false,
      dotenvCached: false,
    });

    // Through a link (a junction on Windows): Node resolves module filenames
    // through links, so the guard compares resolved paths.
    onDisk(LINKING_TREE, () => fs.symlinkSync(tempRoot, linkRoot, "junction"));
    const linked = (file: string) => path.join(linkRoot, path.relative(tempRoot, file));
    const linkScript = `
      const { installLoadGuard, isLoadGuardInstalled, LOAD_GUARD_MESSAGE } = require(${JSON.stringify(path.join(E2E_ROOT, LOAD_GUARD))});
      const install = (root) => {
        try { installLoadGuard(root); return "installed"; }
        catch (error) { return error.message === LOAD_GUARD_MESSAGE ? "refused" : "other error"; }
      };
      const attempt = (file) => {
        try { require(file); return "loaded"; }
        catch (error) { return error.message === LOAD_GUARD_MESSAGE ? "refused" : "other error"; }
      };
      // A support module loaded through the link before the guard.
      require(${JSON.stringify(linked(early))});
      const afterSupportLoaded = install(${JSON.stringify(linkRoot)});
      delete require.cache[require.resolve(${JSON.stringify(linked(early))})];
      const result = {
        afterSupportLoaded,
        install: install(${JSON.stringify(linkRoot)}),
        installedForLink: isLoadGuardInstalled(${JSON.stringify(linkRoot)}),
        installedForTarget: isLoadGuardInstalled(${JSON.stringify(tempRoot)}),
        supportViaLink: attempt(${JSON.stringify(linked(probe))}),
        supportViaTarget: attempt(${JSON.stringify(probe)}),
        outsideViaLink: attempt(${JSON.stringify(linked(outside))}),
        probeRan: globalThis.probeRan === true,
      };
      process.stdout.write("LINKED " + JSON.stringify(result) + "\\n");
    `;
    const linkChild = runNode(["-e", linkScript], {}, tempRoot);
    assert.equal(linkChild.status, 0, `linked guard probe ran\n${shown(linkChild.stderr)}`);
    const linkLine = linkChild.stdout.split(/\r?\n/).find((l) => l.startsWith("LINKED "));
    assert.ok(linkLine, "linked guard probe printed its result");
    assert.deepEqual(parseChildJson(linkLine.slice("LINKED ".length), "linked guard probe result"), {
      afterSupportLoaded: "refused",
      install: "installed",
      installedForLink: true,
      installedForTarget: true,
      supportViaLink: "refused",
      supportViaTarget: "refused",
      outsideViaLink: "loaded",
      probeRan: false,
    });

    // A root whose support/ is itself a link; synthetic dotenv packages, each
    // linked into a node_modules (as `npm link` does): one where the guarded
    // root would load it, one only another module would. Like real packages,
    // they do not export package.json and keep the main module in a folder
    // with its own package.json.
    fs.mkdirSync(supportLinkRoot);
    onDisk(LINKING_TREE, () =>
      fs.symlinkSync(path.join(tempRoot, "support"), path.join(supportLinkRoot, "support"), "junction")
    );
    const fakeDotenv = (dir: string) => {
      fs.mkdirSync(path.join(dir, "lib"), { recursive: true });
      fs.writeFileSync(
        path.join(dir, "package.json"),
        '{ "name": "dotenv", "exports": { ".": "./lib/main.js", "./config": "./config.js" } }\n'
      );
      fs.writeFileSync(path.join(dir, "lib", "package.json"), '{ "type": "commonjs" }\n');
      for (const file of ["lib/main.js", "config.js"]) {
        fs.writeFileSync(path.join(dir, file), "globalThis.envRan = true;\n");
      }
    };
    const rootEnv = path.join(tempRoot, "vendored-env");
    const otherEnv = path.join(tempRoot, "vendored-env-other");
    fakeDotenv(rootEnv);
    fakeDotenv(otherEnv);
    fs.mkdirSync(path.join(supportLinkRoot, "node_modules"));
    onDisk(LINKING_TREE, () => fs.symlinkSync(rootEnv, path.join(supportLinkRoot, "node_modules", "dotenv"), "junction"));
    const namedDotenv = path.join(tempRoot, "other", "node_modules", "dotenv");
    fs.mkdirSync(path.dirname(namedDotenv), { recursive: true });
    onDisk(LINKING_TREE, () => fs.symlinkSync(otherEnv, namedDotenv, "junction"));
    const linkedCaseScript = (label: string, from: string, request: string) => `
      const { installLoadGuard, LOAD_GUARD_MESSAGE } = require(${JSON.stringify(path.join(E2E_ROOT, LOAD_GUARD))});
      installLoadGuard(${JSON.stringify(supportLinkRoot)});
      const load = require("node:module").createRequire(${JSON.stringify(from)});
      let outcome;
      try { load(${JSON.stringify(request)}); outcome = "loaded"; }
      catch (error) { outcome = error.message === LOAD_GUARD_MESSAGE ? "refused" : "other error"; }
      const result = { outcome, ran: globalThis.probeRan === true || globalThis.envRan === true };
      process.stdout.write(${JSON.stringify(label)} + " " + JSON.stringify(result) + "\\n");
    `;
    const fromRoot = path.join(tempRoot, "anchor.js");
    const fromOther = path.join(tempRoot, "other", "anchor.js");
    const linkedProbe = path.join(supportLinkRoot, path.relative(tempRoot, probe));
    // A folder, and where the platform allows it a single file, linked from
    // inside support/ to targets outside it: by default Node reports the
    // target path, outside support/.
    const linkedTargets = path.join(tempRoot, "linked-targets");
    fs.mkdirSync(path.join(linkedTargets, "folder"), { recursive: true });
    fs.writeFileSync(path.join(linkedTargets, "folder", "probe.js"), "globalThis.probeRan = true;\n");
    fs.writeFileSync(path.join(linkedTargets, "file.js"), "globalThis.probeRan = true;\n");
    onDisk(LINKING_TREE, () =>
      fs.symlinkSync(path.join(linkedTargets, "folder"), path.join(tempRoot, "support", "linked-folder"), "junction")
    );
    let fileLinked = true;
    try {
      fs.symlinkSync(path.join(linkedTargets, "file.js"), path.join(tempRoot, "support", "linked-file.js"), "file");
    } catch (error) {
      // Windows allows file symlinks only with Developer Mode or elevation.
      if (process.platform !== "win32" || (error as NodeJS.ErrnoException).code !== "EPERM") {
        // Node's message names the temp paths; the code alone is enough.
        throw new Error(`The file symlink for the guard test could not be created (${systemErrorCode(error)}).`);
      }
      fileLinked = false;
      t.diagnostic("SUPPORT-LINKED-FILE not run: this account cannot create file symlinks");
    }
    // A hard link to the World under another name has the World's identity on
    // disk but not its path, so it is refused.
    const worldAlias = path.join(tempRoot, "support", "world-alias.js");
    let worldLinked = true;
    try {
      fs.linkSync(path.join(tempRoot, "support", "world.ts"), worldAlias);
    } catch (error) {
      // File systems without hard links (e.g. FAT) refuse them; anything else
      // is a broken setup, not a reason to skip.
      const code = (error as NodeJS.ErrnoException).code;
      if (!["EPERM", "ENOTSUP", "EOPNOTSUPP", "ENOSYS"].includes(code ?? "")) {
        throw new Error(`The hard link for the guard test could not be created (${systemErrorCode(error)}).`);
      }
      worldLinked = false;
      t.diagnostic("SUPPORT-HARD-LINKED-WORLD not run: this disk cannot create hard links");
    }
    // On a case-sensitive disk, World.ts is another file than world.ts: its
    // path folds to the World's, and only its identity tells them apart.
    const caseInsensitive = fs.existsSync(path.join(tempRoot, "SUPPORT", "WORLD.TS"));
    const otherCaseWorld = path.join(tempRoot, "support", "World.ts");
    if (caseInsensitive) {
      t.diagnostic("SUPPORT-OTHER-CASE-FILE not run: this disk ignores case (LETTER-CASE runs instead)");
    } else {
      fs.writeFileSync(otherCaseWorld, "globalThis.probeRan = true;\n");
    }
    const linkedCases: [string, string[], string, string][] = [
      // Default resolution: the module path is resolved through the support/ link.
      ["SUPPORT-LINKED-DIR", [], fromRoot, linkedProbe],
      // Link paths kept: the same file is refused once resolved.
      ["SUPPORT-LINKED-DIR-KEPT", ["--preserve-symlinks"], fromRoot, linkedProbe],
      // Default resolution: a folder or file linked from inside support/
      // resolves outside it, and is refused all the same.
      ["SUPPORT-LINKED-FOLDER", [], fromRoot, path.join(tempRoot, "support", "linked-folder", "probe.js")],
      ...(fileLinked
        ? [["SUPPORT-LINKED-FILE", [], fromRoot, path.join(tempRoot, "support", "linked-file.js")] as [
            string,
            string[],
            string,
            string,
          ]]
        : []),
      // Link paths kept: the dotenv-named path is refused though its target is not.
      ["DOTENV-NAMED-LINK", ["--preserve-symlinks"], fromRoot, path.join(namedDotenv, "config.js")],
      // Default resolution: a linked dotenv resolves outside node_modules, so
      // it is refused by name, in any letter case...
      ["DOTENV-BY-NAME", [], fromOther, "dotenv/config"],
      ["DOTENV-BY-NAME-CASE", [], fromOther, "DotEnv/config"],
      // ...and, for the copy the guarded root would load, wherever it is.
      ["DOTENV-PACKAGE-TARGET", [], fromRoot, path.join(rootEnv, "config.js")],
      ...(worldLinked
        ? [["SUPPORT-HARD-LINKED-WORLD", [], fromRoot, worldAlias] as [string, string[], string, string]]
        : []),
      ...(caseInsensitive
        ? []
        : [["SUPPORT-OTHER-CASE-FILE", [], fromRoot, otherCaseWorld] as [string, string[], string, string]]),
    ];
    for (const [label, flags, from, request] of linkedCases) {
      const caseChild = runNode([...flags, "-e", linkedCaseScript(label, from, request)], {}, tempRoot);
      assert.equal(caseChild.status, 0, `${label} probe ran\n${shown(caseChild.stderr)}`);
      const caseLine = caseChild.stdout.split(/\r?\n/).find((l) => l.startsWith(`${label} `));
      assert.ok(caseLine, `${label} probe printed its result`);
      assert.deepEqual(
        parseChildJson(caseLine.slice(label.length + 1), `${label} probe result`),
        { outcome: "refused", ran: false },
        `${label}: refused before it runs`
      );
    }

    // A case-insensitive disk (the default on Windows and macOS) loads a
    // differently cased path as the same file. The child reports a platform
    // other than Windows, as macOS would, so the guard cannot rely on
    // Windows' rules: the support probe and a dotenv package's config entry
    // are refused, and the World is still allowed, in any letter case.
    const plainEnv = path.join(tempRoot, "plain", "node_modules", "dotenv");
    fakeDotenv(plainEnv);
    if (caseInsensitive) {
      const cased = (file: string) =>
        file.replace(/support|nested|probe|vendored-env|node_modules|dotenv|world/g, (word) => word.toUpperCase());
      const casedScript = `
        Object.defineProperty(process, "platform", { value: "darwin" });
        const { installLoadGuard, LOAD_GUARD_MESSAGE } = require(${JSON.stringify(path.join(E2E_ROOT, LOAD_GUARD))});
        installLoadGuard(${JSON.stringify(supportLinkRoot)});
        const attempt = (file) => {
          try { require(file); return "loaded"; }
          catch (error) { return error.message === LOAD_GUARD_MESSAGE ? "refused" : "other error"; }
        };
        const result = {
          support: attempt(${JSON.stringify(cased(probe))}),
          dotenvPackage: attempt(${JSON.stringify(cased(path.join(rootEnv, "config.js")))}),
          dotenvPath: attempt(${JSON.stringify(cased(path.join(plainEnv, "config.js")))}),
          world: attempt(${JSON.stringify(cased(path.join(supportLinkRoot, "support", "world.ts")))}),
          ran: globalThis.probeRan === true || globalThis.envRan === true,
        };
        process.stdout.write("CASED " + JSON.stringify(result) + "\\n");
      `;
      const casedChild = runNode(["-e", casedScript], {}, tempRoot);
      assert.equal(casedChild.status, 0, `letter-case probe ran\n${shown(casedChild.stderr)}`);
      const casedLine = casedChild.stdout.split(/\r?\n/).find((l) => l.startsWith("CASED "));
      assert.ok(casedLine, "letter-case probe printed its result");
      assert.deepEqual(parseChildJson(casedLine.slice("CASED ".length), "letter-case probe result"), {
        support: "refused",
        dotenvPackage: "refused",
        dotenvPath: "refused",
        world: "loaded",
        ran: false,
      });
    } else {
      t.diagnostic("LETTER-CASE not run: this disk is case-sensitive (SUPPORT-OTHER-CASE-FILE ran instead)");
    }

    // The self-test config installs the guard before anything else loads.
    const viaConfig = runNode(
      ["-e", `require("./${SELFTEST_CONFIG}"); require(${JSON.stringify(dotenv)});`],
      { [REPORT_ENV]: path.join(tempRoot, "unused.json") }
    );
    assert.notEqual(viaConfig.status, 0, "after the self-test config loads, dotenv is refused");
    assert.ok(
      viaConfig.stderr.includes(LOAD_GUARD_REFUSAL),
      "the refusal uses the guard's fixed message"
    );
  } finally {
    // Links first: removing one never touches the directory it points to.
    // Each removal is tried on its own; one that fails is reported by its
    // code alone, as a diagnostic, so it never hides the test's own result.
    const removals: [string, fs.RmOptions][] = [
      [linkRoot, { recursive: true, force: true }],
      [path.join(supportLinkRoot, "support"), { recursive: true, force: true }],
      [path.join(supportLinkRoot, "node_modules", "dotenv"), { recursive: true, force: true }],
      [supportLinkRoot, { recursive: true, force: true }],
      [path.join(tempRoot, "other", "node_modules", "dotenv"), { recursive: true, force: true }],
      [path.join(tempRoot, "support", "linked-folder"), { recursive: true, force: true }],
      [path.join(tempRoot, "support", "linked-file.js"), { force: true }],
      [tempRoot, { recursive: true, force: true }],
    ];
    for (const [target, options] of removals) {
      try {
        onDisk(REMOVING_TREE, () => fs.rmSync(target, options));
      } catch (error) {
        t.diagnostic((error as Error).message);
      }
    }
  }
});

test("a failed link in the guard test's own setup is reported by its error code alone", () => {
  // Node's message for it names the temp paths, and so can the user.
  const missing = path.join(os.tmpdir(), `accessibility-scan-missing-${randomUUID()}`);
  assert.throws(
    () => onDisk(LINKING_TREE, () => fs.symlinkSync(os.tmpdir(), path.join(missing, "link"), "junction")),
    (error: unknown) => error instanceof Error && error.message === `${LINKING_TREE} failed (ENOENT).`,
    "a fixed message with the error code alone"
  );
  assert.equal(fs.existsSync(missing), false, "nothing was created");
});

test("child output in failure messages never shows the checkout, home or temp directory", () => {
  // They can name the user; the children work in the temporary directory and
  // load code from the checkout.
  const sample = (directories: { temp: string; checkout: string; home: string }) => {
    const { temp, checkout, home } = directories;
    return (
      `at ${home}${path.sep}x, ${pathToFileURL(home).href}/y, ${home.toUpperCase()}, ` +
      `${JSON.stringify(path.join(home, "z"))} and ${path.join(temp, "w")}; ` +
      `${path.join(checkout, "tests", "e2e", "v")} and ${pathToFileURL(checkout).href}/u`
    );
  };
  const count = (text: string, placeholder: string) => text.split(placeholder).length - 1;

  const real = { temp: os.tmpdir(), checkout: CHECKOUT_ROOT, home: os.homedir() };
  const shownPaths = shown(sample(real)).toLowerCase();
  // Checked through the forms that are replaced: a filesystem root (e.g. a
  // home directory set to /) has none and is left as it is.
  for (const directory of [real.home, real.temp, real.checkout]) {
    for (const form of pathForms(directory)) {
      assert.equal(shownPaths.includes(form.toLowerCase()), false, "the directory is not shown");
    }
  }

  // Exact replacements on synthetic directories, so that this machine's
  // layout does not matter: a temp directory inside the home directory (as on
  // Windows) and a separate checkout.
  const root = path.parse(CHECKOUT_ROOT).root;
  const home = path.join(root, "synthetic-home-2b4c");
  const separate = {
    home,
    temp: path.join(home, "AppData", "Local", "Temp"),
    checkout: path.join(root, "synthetic-checkout-2b4c"),
  };
  const separateShown = withoutLocalPaths(sample(separate), privatePathForms(separate));
  assert.equal(count(separateShown, HOME_PLACEHOLDER), 4, "each form of the home directory is replaced");
  assert.equal(count(separateShown, TEMP_PLACEHOLDER), 1, "the temp directory is replaced");
  assert.equal(count(separateShown, CHECKOUT_PLACEHOLDER), 2, "each form of the checkout is replaced");

  // A temp directory set to the home directory: every form is still
  // replaced, with the temp placeholder.
  const shared = { ...separate, temp: home };
  const sharedShown = withoutLocalPaths(sample(shared), privatePathForms(shared));
  assert.equal(sharedShown.toLowerCase().includes(home.toLowerCase()), false, "the shared directory is not shown");
  assert.equal(count(sharedShown, TEMP_PLACEHOLDER), 5, "each form of the shared directory is replaced");
  assert.equal(count(sharedShown, HOME_PLACEHOLDER), 0, "the shared directory keeps the temp placeholder");
  assert.equal(count(sharedShown, CHECKOUT_PLACEHOLDER), 2, "each form of the checkout is replaced");

  // A checkout at a filesystem root would otherwise hide every path on it.
  assert.deepEqual(pathForms(path.parse(CHECKOUT_ROOT).root), [], "a filesystem root has no forms to replace");
});

test("a report attachment carrying a local path, base64-encoded as Cucumber stores it, fails the scenario check", () => {
  const attached = (text: string): JsonScenario => ({
    name: "Fails: a closed page",
    steps: [
      {
        keyword: "Then ",
        name: "the automated accessibility scan should report no serious or critical violations",
        result: { status: "failed" },
        embeddings: [{ data: Buffer.from(text, "utf8").toString("base64"), mime_type: "text/plain" }],
      },
    ],
  });
  // A directory at a filesystem root has no forms to check (see above).
  for (const directory of [E2E_ROOT, os.homedir(), os.tmpdir()].filter((d) => pathForms(d).length > 0)) {
    assert.throws(
      () => assertScenario(attached(`see ${path.join(directory, "x")}`)),
      /attachment contains local path form #\d+/,
      "the decoded attachment is checked for local paths"
    );
  }
});

test("a browser that cannot launch is reported by a fixed message alone", async () => {
  // Playwright's launch error names the missing executable's local path.
  const missing = path.join(os.tmpdir(), `accessibility-scan-missing-${process.pid}-CANARY-PATH-7d3a`, "chrome");
  assert.equal(fs.existsSync(missing), false, "the executable does not exist");
  await assert.rejects(
    launchChromiumReportingFlags(ISOLATED_CHROMIUM_ARGS, { executablePath: missing, env: childEnvironment({}) }),
    (error: unknown) => {
      assert.ok(error instanceof Error, "an error is thrown");
      // Boolean, so a regression cannot print the error with its path.
      assert.ok(error.message === BROWSER_NOT_LAUNCHED_MESSAGE, "only the fixed message");
      return true;
    }
  );
});

test("a limited wait returns the work's result or error in time, and otherwise fails with its own message", async () => {
  const message = "The synthetic work did not finish in time.";
  assert.equal(await withinLimit(async () => "done", 1_000, message), "done", "work that finishes in time");
  await assert.rejects(
    withinLimit(async () => Promise.reject(new Error("synthetic failure")), 1_000, message),
    { message: "synthetic failure" },
    "work that fails in time keeps its own error"
  );
  await assert.rejects(
    withinLimit(() => {
      throw new Error("synchronous failure");
    }, 1_000, message),
    { message: "synchronous failure" },
    "a synchronous throw counts as a rejection"
  );
  let notEnded: NodeJS.Timeout | undefined;
  const outcome = Promise.race([
    withinLimit(() => new Promise<never>(() => undefined), 50, message),
    new Promise<never>((_, reject) => {
      notEnded = setTimeout(() => reject(new Error("The limited wait did not end.")), 10_000);
    }),
  ]).finally(() => clearTimeout(notEnded));
  await assert.rejects(outcome, { message }, "work that never finishes");
});

test("a limited wait fails with its own message when the work ends at or after its limit, before its timer has run", async (t) => {
  // The work ends at once, so the 1 s timer never runs: only the clock,
  // which the work moves, shows that the limit has passed.
  const message = "The synthetic work did not finish in time.";
  let clock = 0;
  t.mock.method(performance, "now", () => clock);
  const endingAt = (at: number, outcome: () => Promise<string>) =>
    withinLimit(async () => {
      clock = at;
      return outcome();
    }, 1_000, message);
  const done = async () => "done";
  const failed = async () => Promise.reject(new Error("synthetic failure"));
  for (const start of [0, 5_000]) {
    clock = start;
    assert.equal(await endingAt(start + 999, done), "done", `from ${start} ms: a result just before the limit`);
    clock = start;
    await assert.rejects(endingAt(start + 999, failed), { message: "synthetic failure" }, `from ${start} ms: an error just before`);
    for (const late of [1_000, 1_001]) {
      clock = start;
      await assert.rejects(endingAt(start + late, done), { message }, `from ${start} ms: a result at +${late} ms`);
      clock = start;
      await assert.rejects(endingAt(start + late, failed), { message }, `from ${start} ms: an error at +${late} ms`);
    }
  }
});

test("a limited wait takes its timer firing as the limit before the clock shows it, runs its cleanup only then, and never takes the work's own error for it", async (t) => {
  // The clock stays at 0 while the mocked timer fires, as when libuv's cached
  // clock lets a timer run just before `performance.now()` reaches it.
  const message = "The synthetic work did not finish in time.";
  t.mock.method(performance, "now", () => 0);
  t.mock.timers.enable({ apis: ["setTimeout"] });
  const scheduled = t.mock.method(globalThis, "setTimeout");
  const cleared = t.mock.method(globalThis, "clearTimeout");
  let cleanups = 0;
  let cleaned = false;
  const onLimit = async () => {
    cleanups += 1;
    await new Promise<void>((resolve) => setImmediate(resolve));
    cleaned = true;
  };
  const stalled = withinLimit(() => new Promise<never>(() => undefined), 1_000, message, onLimit).then(
    () => "returned",
    (error: unknown) => `${error instanceof Error ? error.message : "rejected without an Error"} (cleaned: ${cleaned})`
  );
  // The timers are mocked, so a wait that never ends is caught after a fixed
  // number of event-loop turns instead.
  const notEnded = async () => {
    for (let turn = 0; turn < 20; turn += 1) {
      await new Promise<void>((resolve) => setImmediate(resolve));
    }
    return "the wait did not end";
  };
  t.mock.timers.tick(1_000);
  assert.equal(
    await Promise.race([stalled, notEnded()]),
    `${message} (cleaned: true)`,
    "the timer firing fails the wait once the cleanup has finished"
  );
  assert.equal(cleanups, 1, "the cleanup runs once");

  const cleanupFailure = new Error("synthetic cleanup failure");
  const failedCleanup = withinLimit(() => new Promise<never>(() => undefined), 1_000, message, async () => {
    throw cleanupFailure;
  }).then(
    () => "returned",
    (error: unknown) => error
  );
  t.mock.timers.tick(1_000);
  assert.equal(await Promise.race([failedCleanup, notEnded()]), cleanupFailure, "a failed cleanup's own error is thrown");

  const lookalike = new Error(message);
  await assert.rejects(
    withinLimit(async () => Promise.reject(lookalike), 1_000, message, onLimit),
    (error: unknown) => error === lookalike,
    "the work's own error in time, with the limit's message, is returned as it is"
  );
  assert.equal(await withinLimit(async () => "done", 1_000, message, onLimit), "done", "a result in time");
  assert.equal(cleanups, 1, "no cleanup for work that ends in time");
  const timers = scheduled.mock.calls.map((call) => call.result);
  assert.equal(timers.length, 4, "each wait sets one timer");
  assert.deepEqual(
    timers.map((timer) => cleared.mock.calls.some((call) => call.arguments[0] === timer)),
    [true, true, true, true],
    "and clears it however the wait ends"
  );
});

test("a polled wait returns once its condition holds before its limit, and otherwise fails with its own message, even when a late check would find it holding", async (t) => {
  // The clock and the timer between checks are mocked. The test moves the
  // clock to each listed time in turn, and the timer on by the time since the
  // previous one, so time moves only while the wait sleeps, as when Node
  // resumes it late, and a longer sleep does not end. A check at a time
  // listed without `holds` fails the wait. Nothing happens past the last
  // listed time, so a wait still going on then is reported as not ended.
  const message = "The synthetic condition did not hold in time.";
  const intervalMs = 50;
  let clock = 0;
  t.mock.method(performance, "now", () => clock);
  t.mock.timers.enable({ apis: ["setTimeout"] });
  const turns = async () => {
    for (let turn = 0; turn < 20; turn += 1) {
      await new Promise<void>((resolve) => setImmediate(resolve));
    }
  };
  /** Each time (ms after the start) and, if a check is due then, whether the condition holds. */
  const polled = async (start: number, steps: readonly { at: number; holds?: boolean }[]) => {
    clock = start;
    let made = 0;
    let outcome: string | undefined;
    let endedAt: number | undefined;
    const end = (result: string) => {
      outcome = result;
      endedAt = clock - start;
    };
    void pollWithinLimit(
      () => {
        made += 1;
        const holds = steps.find((step) => start + step.at === clock)?.holds;
        if (holds === undefined) {
          throw new Error("The polled wait checked its condition at a time listed without a check.");
        }
        return holds;
      },
      1_000,
      intervalMs,
      message
    ).then(
      () => end("held"),
      (error: unknown) => end(error instanceof Error ? error.message : "rejected without an Error")
    );
    for (let next = 1; next < steps.length; next += 1) {
      await turns();
      if (outcome !== undefined) {
        break;
      }
      clock = start + steps[next].at;
      t.mock.timers.tick(steps[next].at - steps[next - 1].at);
    }
    await turns();
    return { outcome: outcome ?? "the polled wait did not end", made, endedAt };
  };
  for (const start of [0, 5_000]) {
    assert.deepEqual(
      await polled(start, [{ at: 0, holds: true }]),
      { outcome: "held", made: 1, endedAt: 0 },
      `from ${start} ms: holding at the first check`
    );
    assert.deepEqual(
      await polled(start, [
        { at: 0, holds: false },
        { at: 400, holds: false },
        { at: 999, holds: true },
      ]),
      { outcome: "held", made: 3, endedAt: 999 },
      `from ${start} ms: holding at a check just before the limit`
    );
    for (const late of [1_000, 1_001]) {
      assert.deepEqual(
        await polled(start, [
          { at: 0, holds: false },
          { at: late, holds: true },
        ]),
        { outcome: message, made: 1, endedAt: late },
        `from ${start} ms: no check once the wait resumes at +${late} ms, where the condition would hold`
      );
    }
    assert.deepEqual(
      await polled(start, [
        { at: 0, holds: false },
        { at: 980, holds: false },
        { at: 999 },
        { at: 1_000 },
      ]),
      { outcome: message, made: 2, endedAt: 1_000 },
      `from ${start} ms: after a check 20 ms before the limit the wait sleeps those 20 ms (no check at +999 ms), then fails without checking`
    );
    assert.deepEqual(
      await polled(start, [
        { at: 0, holds: false },
        { at: 300, holds: false },
        { at: 600, holds: false },
        { at: 900, holds: false },
        { at: 1_200, holds: false },
      ]),
      { outcome: message, made: 4, endedAt: 1_200 },
      `from ${start} ms: never holding`
    );
  }
  const failure = new Error("synthetic condition failure");
  await assert.rejects(
    pollWithinLimit(
      () => {
        throw failure;
      },
      1_000,
      1,
      message
    ),
    (error: unknown) => error === failure,
    "the condition's own error is thrown as it is"
  );
});

test("a launched browser that does not report its command line in time is closed and refused with a fixed message", async () => {
  const checkLimitMs = 200;
  const testLimitMs = 10_000;
  const browser = await launchLocalChromium(ISOLATED_CHROMIUM_ARGS);
  try {
    assert.equal(
      await checkReportedFlags(browser, ISOLATED_CHROMIUM_ARGS),
      ISOLATED_CHROMIUM_ARGS.length,
      "control: the running browser reports every flag"
    );
    // Stands in for a browser that has stopped answering.
    const unanswered = intercept(browser, {
      newBrowserCDPSession: async () => ({
        send: () => new Promise<never>(() => undefined),
        detach: async () => undefined,
      }),
    });
    let notEnded: NodeJS.Timeout | undefined;
    const outcome = Promise.race([
      checkReportedFlags(unanswered, ISOLATED_CHROMIUM_ARGS, checkLimitMs),
      new Promise<never>((_, reject) => {
        notEnded = setTimeout(() => reject(new Error("The flag check did not end.")), testLimitMs);
      }),
    ]).finally(() => clearTimeout(notEnded));
    await assert.rejects(outcome, { message: FLAGS_NOT_REPORTED_MESSAGE });
    assert.equal(browser.isConnected(), false, "the browser was closed");
  } finally {
    await browser.close();
  }
});

test("a child process that cannot start is reported by its error code alone", () => {
  // The spawn error names the working folder and the arguments; the failure
  // must be a plain error (no actual value for the reporter to print).
  const missing = path.join(os.tmpdir(), `accessibility-scan-missing-${process.pid}-CANARY-PATH-5e1b`);
  assert.equal(fs.existsSync(missing), false, "the working folder does not exist");
  assert.throws(
    () => runNode(["-e", "", "CANARY-ARG-8c2f"], {}, missing),
    (error: unknown) => {
      assert.ok(error instanceof Error, "an error is thrown");
      assert.equal(error instanceof assert.AssertionError, false, "not an assertion carrying the spawn error");
      assert.ok(error.message === `${CHILD_NOT_FINISHED} (ENOENT).`, "only the fixed message and the code");
      return true;
    }
  );
});

test("a self-test run that writes no reports is reported without their paths", () => {
  // An unknown option stops Cucumber before it loads anything or writes a
  // report; reading the missing report must not show its temporary path.
  const tempDir = fs.mkdtempSync(path.join(os.tmpdir(), "accessibility-scan-unwritten-"));
  try {
    assert.throws(
      () => runSelfTest(tempDir, ["--not-an-option"]),
      (error: unknown) => {
        assert.ok(error instanceof Error, "an error is thrown");
        assert.ok(
          error.message === `${JSON_REPORT} ${REPORT_NOT_WRITTEN} (ENOENT; Cucumber exited with status 1).`,
          "only the report's name, the code and the exit status"
        );
        return true;
      }
    );
    assert.deepEqual(fs.readdirSync(tempDir), [], "Cucumber wrote nothing");
  } finally {
    fs.rmSync(tempDir, { recursive: true, force: true });
  }
});

test("the verifier runs behind its bootstrap: load guard first, fixed TypeScript project and settings, no remote browser or Playwright debugging", () => {
  // This process: the guard is the active loader, and nothing it refuses was
  // loaded before it.
  assert.equal(isLoadGuardInstalled(E2E_ROOT), true, "the verifier runs behind the load guard");
  const supportDir = path.join(E2E_ROOT, "support") + path.sep;
  const allowedSupport = new Set(
    [HELPER_MODULE, "support/world.ts"].map((file) => path.resolve(E2E_ROOT, file))
  );
  const refusedLoaded = Object.keys(require.cache).filter(
    (file) =>
      file.includes(`${path.sep}node_modules${path.sep}dotenv${path.sep}`) ||
      (file.startsWith(supportDir) && !allowedSupport.has(file))
  );
  assert.equal(refusedLoaded.length, 0, "the verifier loaded no suite support code or .env loader");

  // A child with the real bootstrap: a TS_NODE_PROJECT whose ts-node options
  // preload a synthetic probe must not be used.
  const tempDir = fs.mkdtempSync(path.join(os.tmpdir(), "accessibility-scan-bootstrap-"));
  try {
    const probe = path.join(tempDir, "probe.js");
    const project = path.join(tempDir, "tsconfig.json");
    fs.writeFileSync(probe, "globalThis.bootstrapProbeRan = true;\n");
    fs.writeFileSync(project, JSON.stringify({ "ts-node": { require: [probe] } }));
    const bootstrap = path.join(E2E_ROOT, BOOTSTRAP);
    const script = `
      const { isLoadGuardInstalled } = require(${JSON.stringify(path.join(E2E_ROOT, LOAD_GUARD))});
      process.stdout.write("BOOTSTRAP " + JSON.stringify({
        guard: isLoadGuardInstalled(${JSON.stringify(E2E_ROOT)}),
        probeRan: globalThis.bootstrapProbeRan === true,
      }) + "\\n");
    `;
    const child = runNode(["--require", bootstrap, "-e", script], { TS_NODE_PROJECT: project });
    assert.equal(child.status, 0, `bootstrapped child ran\n${shown(child.stderr)}`);
    const line = child.stdout.split(/\r?\n/).find((l) => l.startsWith("BOOTSTRAP "));
    assert.ok(line, "bootstrapped child printed its result");
    assert.deepEqual(parseChildJson(line.slice("BOOTSTRAP ".length), "bootstrap child result"), {
      guard: true,
      probeRan: false,
    });

    // Remote browser settings stop the verifier before any of it runs, with
    // the fixed message alone: no value, and no path or stack of the bootstrap.
    const refusedAlone = (stderr: string, message: string) => stderr.replace(/\r?\n$/, "") === message;
    for (const name of REMOTE_BROWSER_ENV) {
      const refused = runNode(["--require", bootstrap, "-e", `process.stdout.write("RAN")`], {
        [name]: "synthetic-remote-value",
      });
      assert.notEqual(refused.status, 0, `${name} is refused`);
      assert.equal(refused.stdout, "", `${name}: nothing ran after the refusal`);
      assert.ok(
        refusedAlone(
          refused.stderr,
          `Unset ${name}: the accessibility scan self-test never uses a remote browser.`
        ),
        `${name}: the fixed refusal message alone, naming only the setting`
      );
      assert.ok(!refused.stderr.includes("synthetic-remote-value"), `${name}: no value is printed`);
    }

    // So do Playwright's debugging settings: the verifier's own scans would
    // otherwise log or keep raw page data.
    for (const name of PLAYWRIGHT_DEBUG_ENV) {
      const refused = runNode(["--require", bootstrap, "-e", `process.stdout.write("RAN")`], {
        [name]: "synthetic-debug-value",
      });
      assert.notEqual(refused.status, 0, `${name} is refused`);
      assert.equal(refused.stdout, "", `${name}: nothing ran after the refusal`);
      assert.ok(
        refusedAlone(
          refused.stderr,
          `Unset ${name}: the accessibility scan self-test runs without Playwright's debugging output.`
        ),
        `${name}: the fixed refusal message alone, naming only the setting`
      );
      assert.ok(!refused.stderr.includes("synthetic-debug-value"), `${name}: no value is printed`);
    }

    // So do ts-node's own settings, in any letter case: TS_NODE_DEBUG would
    // print local module paths. TS_NODE_PROJECT alone is overridden (above).
    for (const name of TS_NODE_REFUSED_ENV) {
      const refused = runNode(["--require", bootstrap, "-e", `process.stdout.write("RAN")`], {
        [name]: "true",
      });
      assert.notEqual(refused.status, 0, `${name} is refused`);
      assert.equal(refused.stdout, "", `${name}: nothing ran after the refusal`);
      assert.ok(
        refusedAlone(refused.stderr, `Unset ${name}: the accessibility scan self-test uses only its own TypeScript settings.`),
        `${name}: the fixed refusal message alone, naming only the setting`
      );
    }

    // A guarded module loaded before the bootstrap (e.g. through NODE_OPTIONS)
    // stops it too, with the guard's fixed message alone. dotenv's main module
    // only defines functions, and this child runs in the temporary directory.
    const dotenvMain = require.resolve("dotenv", { paths: [E2E_ROOT] });
    const preloaded = runNode(
      ["--require", dotenvMain, "--require", bootstrap, "-e", `process.stdout.write("RAN")`],
      {},
      tempDir
    );
    assert.notEqual(preloaded.status, 0, "a guarded module loaded first is refused");
    assert.equal(preloaded.stdout, "", "nothing ran after the guard refused to install");
    assert.ok(refusedAlone(preloaded.stderr, LOAD_GUARD_REFUSAL), "the guard's fixed message alone");
  } finally {
    fs.rmSync(tempDir, { recursive: true, force: true });
  }
});
