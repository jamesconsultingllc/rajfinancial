// ============================================================================
// Chromium launch for the accessibility scan self-test
// ============================================================================
// Shared by the self-test support and the verifier: every self-test browser
// is launched through launchChromiumReportingFlags, which refuses a browser
// that does not report the flags it was given. The verifier checks only that
// the isolated launch refuses 127.0.0.1 and localhost navigations to a
// loopback server it owns. Defence in depth, not a general network guarantee.
// The limited waits both use are here too.
// ============================================================================

import { chromium, type Browser, type LaunchOptions } from "playwright";

/**
 * Chromium flags that keep the self-test browser off the network: defence in
 * depth next to the routing in every context (see the header for what is
 * verified).
 */
export const ISOLATED_CHROMIUM_ARGS: readonly string[] = [
  // Map every host, including IP literals and loopback, to "not found".
  "--host-resolver-rules=MAP * ~NOTFOUND",
  // Never use a system/PAC proxy (a loopback proxy would resolve hosts itself).
  "--no-proxy-server",
  // Send WebRTC UDP only through a proxy, and there is none (not exercised
  // by the verifier).
  "--force-webrtc-ip-handling-policy=disable_non_proxied_udp",
];

/** Thrown when the launched browser does not report every flag it was given. */
export const FLAGS_NOT_REPORTED_MESSAGE =
  "The accessibility scan self-test browser did not report all of its launch flags.";

/**
 * Thrown when Chromium does not start. Playwright's own error names local
 * paths (e.g. the expected browser executable), so it is not kept.
 */
export const BROWSER_NOT_LAUNCHED_MESSAGE =
  "The accessibility scan self-test browser could not be launched. " +
  "If Playwright's Chromium is not installed, run npx playwright install chromium.";

/** How long a launched browser has to report its command line. */
export const FLAG_CHECK_LIMIT_MS = 10_000;

/**
 * Launches headless Chromium with the given flags and returns it only once
 * the running browser reports every one of them on its own command line,
 * with the number of flags it found there. Otherwise it closes the browser
 * and throws FLAGS_NOT_REPORTED_MESSAGE.
 *
 * @param args - Chromium flags, each expected verbatim on the command line.
 * @param options - Launch options other than `headless` and `args`.
 * @returns The running browser and the number of flags it reported.
 * @throws Error with BROWSER_NOT_LAUNCHED_MESSAGE when Chromium does not
 *   start (the launch error is dropped), or with FLAGS_NOT_REPORTED_MESSAGE
 *   when a flag is missing or the command line cannot be read within
 *   FLAG_CHECK_LIMIT_MS (the browser is closed first; see checkReportedFlags).
 */
export async function launchChromiumReportingFlags(
  args: readonly string[],
  options: Omit<LaunchOptions, "headless" | "args"> = {}
): Promise<{ browser: Browser; flagsReported: number }> {
  let browser: Browser;
  try {
    browser = await chromium.launch({ ...options, headless: true, args: [...args] });
  } catch {
    throw new Error(BROWSER_NOT_LAUNCHED_MESSAGE);
  }
  return { browser, flagsReported: await checkReportedFlags(browser, args) };
}

/**
 * Runs `work` and returns its result, unless the limit is reached first: when
 * the timer fires, for work that stalls, or when a monotonic clock read as
 * the race resumes is at or past the deadline `limitMs` after the start, since
 * Node can handle a late reply before the overdue timer. The work is not
 * stopped; once the limit is reached, its outcome is ignored, `onLimit` is
 * awaited and the limit's error is thrown. The work's own errors are never
 * mistaken for the limit, even one with the same message.
 *
 * @param work - The work to wait for; a synchronous throw counts as a rejection.
 * @param limitMs - How long to wait for it.
 * @param message - The message of the error thrown when the limit is reached.
 * @param onLimit - Cleanup awaited before that error is thrown, e.g. closing
 *   the browser the work is waiting on. It is not called when the work ends
 *   in time, and has no limit of its own.
 * @returns The work's result.
 * @throws The work's own error when it fails in time; otherwise Error with
 *   `message`, or `onLimit`'s own error if the cleanup fails.
 */
export async function withinLimit<T>(
  work: () => Promise<T>,
  limitMs: number,
  message: string,
  onLimit: () => Promise<unknown> = async () => undefined
): Promise<T> {
  const deadline = performance.now() + limitMs;
  const timerFired = new Error(message);
  let timer: NodeJS.Timeout | undefined;
  const expired = new Promise<never>((_, reject) => {
    timer = setTimeout(() => reject(timerFired), limitMs);
  });
  let outcome: { result: T } | { error: unknown };
  try {
    outcome = { result: await Promise.race([Promise.resolve().then(work), expired]) };
  } catch (error) {
    outcome = { error };
  } finally {
    clearTimeout(timer);
  }
  if (("error" in outcome && outcome.error === timerFired) || performance.now() >= deadline) {
    await onLimit();
    throw new Error(message);
  }
  if ("error" in outcome) {
    throw outcome.error;
  }
  return outcome.result;
}

/**
 * Checks `reached` every `intervalMs` until it returns true. A monotonic
 * clock is read before each check, and once it is at or past the deadline
 * `limitMs` after the start, the wait fails without checking again: a check
 * that runs late, after Node stalled, cannot accept a state reached only
 * after the limit. Each sleep between checks is set to end no later than the
 * deadline, so the wait fails as soon as Node resumes it there.
 *
 * @param reached - Whether the awaited state has been reached.
 * @param limitMs - How long to wait for it.
 * @param intervalMs - How long to wait between checks.
 * @param message - The message of the error thrown when the limit is reached.
 * @throws Error with `message` once the limit is reached, or `reached`'s own
 *   error.
 */
export async function pollWithinLimit(
  reached: () => boolean,
  limitMs: number,
  intervalMs: number,
  message: string
): Promise<void> {
  const deadline = performance.now() + limitMs;
  for (;;) {
    if (performance.now() >= deadline) {
      throw new Error(message);
    }
    if (reached()) {
      return;
    }
    const sleepMs = Math.min(intervalMs, deadline - performance.now());
    await new Promise((resolve) => setTimeout(resolve, sleepMs));
  }
}

/**
 * Checks that the running browser reports every given flag on its own
 * command line, read over a new browser connection within `limitMs` (so a
 * browser that has stopped answering cannot hang the check).
 *
 * @param browser - The launched browser.
 * @param args - Chromium flags, each expected verbatim on the command line.
 * @param limitMs - How long the browser has to report its command line.
 * @returns The number of flags reported, which is then all of them.
 * @throws Error with FLAGS_NOT_REPORTED_MESSAGE when a flag is missing, the
 *   command line cannot be read, or the time runs out. The browser is closed
 *   first; closing has no time limit of its own, so a browser process that
 *   ignores Playwright's close request can still hold the caller.
 */
export async function checkReportedFlags(
  browser: Browser,
  args: readonly string[],
  limitMs = FLAG_CHECK_LIMIT_MS
): Promise<number> {
  try {
    const flagsReported = await withinLimit(
      async () => {
        const session = await browser.newBrowserCDPSession();
        const { arguments: commandLine } = await session.send("Browser.getBrowserCommandLine");
        await session.detach();
        return args.filter((flag) => commandLine.includes(flag)).length;
      },
      limitMs,
      FLAGS_NOT_REPORTED_MESSAGE
    );
    if (flagsReported !== args.length) {
      throw new Error(FLAGS_NOT_REPORTED_MESSAGE);
    }
    return flagsReported;
  } catch {
    await browser.close().catch(() => undefined);
    throw new Error(FLAGS_NOT_REPORTED_MESSAGE);
  }
}
