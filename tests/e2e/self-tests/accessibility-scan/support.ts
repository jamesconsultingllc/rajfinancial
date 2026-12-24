// ============================================================================
// Self-test support for the accessibility scan step
// ============================================================================
// Loaded ONLY by self-tests/accessibility-scan/cucumber.config.js, which only
// verify.ts passes (never run this feature with the default profile). It
// never imports support/hooks.ts or support/config.ts, so the suite's Entra
// pre-authentication, .env loading and failure screenshots are not loaded.
//
// Defence-in-depth network isolation, applied before any page exists:
//   - Chromium is launched with a host resolver rule that maps every host
//     to "not found", no proxy and no non-proxied WebRTC UDP. The launch
//     fails unless the running browser reports those flags (the same check
//     as every verifier launch, in browser-isolation.ts);
//   - every context denies and counts all HTTP(S) and WebSocket traffic by
//     default and blocks service workers, so auxiliary pages (e.g. axe's
//     temporary blank page) inherit the same rules. The fixture step only
//     fulfills its own in-memory page and leaves everything else to these
//     rules; there are no redirects. The After hook attaches the counts, how
//     many isolation flags the running browser reported and whether the
//     scenario's own context closed, so the verifier can check how many
//     requests and WebSockets were blocked (counts, not which ones), that the
//     flags were in effect and that teardown closed the context. The hook
//     fails unless every counted request itself failed with the routing
//     error (not a resolver failure). WebSockets are only counted as routed
//     and closed.
// What is proven: the verifier shows that this launch refuses two loopback
// navigations (127.0.0.1 and localhost) to a server it owns, which routing
// lets through, and checks the counted traffic of each synthetic fixture.
// That is not a general network or packet-level guarantee.
// ============================================================================

import {
  After,
  AfterAll,
  Before,
  setDefaultTimeout,
  setWorldConstructor,
} from "@cucumber/cucumber";
import type { Browser, Request } from "playwright";
import { CustomWorld } from "../../support/world";
import { ISOLATED_CHROMIUM_ARGS, launchChromiumReportingFlags, pollWithinLimit } from "./browser-isolation";

/** Tag on every self-test scenario; the self-test's Before and After hooks run only for it. */
export const SELFTEST_TAG = "@accessibility-scan-selftest";

const STEP_TIMEOUT_MS = 30_000;
const BROWSER_LAUNCH_TIMEOUT_MS = 60_000;
const VIEWPORT = { width: 1280, height: 720 };
/** Routing aborts with this error, so its denials differ from resolver failures. */
const ROUTING_ABORT_CODE = "blockedbyclient";
/**
 * How Chromium reports that abort: subresource requests carry the
 * ".Inspector" suffix, navigation requests do not (a resolver failure is
 * net::ERR_NAME_NOT_RESOLVED).
 */
const ROUTING_DENIAL_ERROR = "net::ERR_BLOCKED_BY_CLIENT.Inspector";
const ROUTING_NAVIGATION_DENIAL_ERROR = "net::ERR_BLOCKED_BY_CLIENT";
const ISOLATION_UNCONFIRMED_MESSAGE =
  "The accessibility scan self-test could not confirm that routing denied every counted request.";
const TRAFFIC_WAIT_LIMIT_MS = 10_000;
const TRAFFIC_POLL_INTERVAL_MS = 50;
const TRAFFIC_NOT_REFUSED_MESSAGE = `The accessibility scan self-test isolation did not refuse the expected traffic within ${TRAFFIC_WAIT_LIMIT_MS / 1000} s.`;

setWorldConstructor(CustomWorld);
setDefaultTimeout(STEP_TIMEOUT_MS);

let browserLaunch: Promise<Browser> | undefined;
/** Isolation flags each launched browser reported on its own command line. */
const reportedFlags = new WeakMap<Browser, number>();
const blockedTraffic = new WeakMap<
  CustomWorld,
  {
    requests: number;
    deniedByRouting: number;
    webSockets: number;
    flagsFound: number;
    contextClosed: boolean;
  }
>();

// Pinned to Chromium: the isolation flags are Chromium switches, and axe
// results can differ by engine (e.g. sandboxed frames). The launch fails
// unless the running browser reports every isolation flag.
async function launchIsolatedBrowser(): Promise<Browser> {
  const { browser, flagsReported } = await launchChromiumReportingFlags(ISOLATED_CHROMIUM_ARGS);
  reportedFlags.set(browser, flagsReported);
  return browser;
}

Before(
  { tags: SELFTEST_TAG, timeout: BROWSER_LAUNCH_TIMEOUT_MS },
  async function (this: CustomWorld) {
    browserLaunch ??= launchIsolatedBrowser();
    const browser = await browserLaunch;
    const blocked = {
      requests: 0,
      deniedByRouting: 0,
      webSockets: 0,
      flagsFound: reportedFlags.get(browser) ?? 0,
      contextClosed: false,
    };
    blockedTraffic.set(this, blocked);
    this.context = await browser.newContext({
      viewport: VIEWPORT,
      ignoreHTTPSErrors: true,
      serviceWorkers: "block",
    });
    // Teardown evidence: the context this hook created reports its own close,
    // which the browser-wide close in AfterAll would otherwise do for it.
    this.context.once("close", () => {
      blocked.contextClosed = true;
    });
    // Evidence that routing itself denied each counted request: that same
    // request must fail with the routing error, not a resolver failure.
    const routed = new WeakSet<Request>();
    this.context.on("requestfailed", (request) => {
      const errorText = request.failure()?.errorText;
      if (
        routed.has(request) &&
        (errorText === ROUTING_DENIAL_ERROR ||
          (request.isNavigationRequest() && errorText === ROUTING_NAVIGATION_DENIAL_ERROR))
      ) {
        blocked.deniedByRouting += 1;
      }
    });
    await this.context.route("**/*", (route) => {
      blocked.requests += 1;
      routed.add(route.request());
      return route.abort(ROUTING_ABORT_CODE);
    });
    await this.context.routeWebSocket(/.*/, (webSocket) => {
      blocked.webSockets += 1;
      return webSocket.close();
    });
    this.page = await this.context.newPage();
  }
);

After({ tags: SELFTEST_TAG }, async function (this: CustomWorld) {
  // Close first, so the counts include everything routed until the end; a
  // failed close fails the hook.
  await this.context?.close();
  const blocked = blockedTraffic.get(this);
  if (blocked) {
    await this.attach(
      `Self-test network isolation (launch flags reported by the browser: ${blocked.flagsFound}/${ISOLATED_CHROMIUM_ARGS.length}): blocked ${blocked.requests} request(s), ${blocked.webSockets} WebSocket(s); scenario context closed: ${blocked.contextClosed ? "yes" : "no"}`,
      "text/plain"
    );
    if (blocked.deniedByRouting !== blocked.requests) {
      throw new Error(
        `${ISOLATION_UNCONFIRMED_MESSAGE} (routing denied ${blocked.deniedByRouting} of ${blocked.requests} request(s))`
      );
    }
  }
});

AfterAll(async function () {
  const browser = await browserLaunch?.catch(() => undefined);
  await browser?.close();
});

/**
 * Waits until this scenario's isolation has refused at least the given
 * numbers of requests (each confirmed as a routing denial) and WebSockets,
 * so teardown cannot close the context before a page's own attempts reach
 * routing. The After hook still reports the exact totals.
 *
 * @param world - The scenario's world.
 * @param minimum - The requests and WebSockets that must have been refused.
 * @throws Error with TRAFFIC_NOT_REFUSED_MESSAGE when no check made within
 *   TRAFFIC_WAIT_LIMIT_MS has seen that (a monotonic clock is read before
 *   each check, and a check due at or after the limit is not made, even if
 *   the counts were reached just before it; see pollWithinLimit), or when the
 *   scenario has no isolation.
 */
export async function waitForRefusedTraffic(
  world: CustomWorld,
  minimum: { requests: number; webSockets: number }
): Promise<void> {
  const blocked = blockedTraffic.get(world);
  if (blocked === undefined) {
    throw new Error(TRAFFIC_NOT_REFUSED_MESSAGE);
  }
  await pollWithinLimit(
    () => blocked.deniedByRouting >= minimum.requests && blocked.webSockets >= minimum.webSockets,
    TRAFFIC_WAIT_LIMIT_MS,
    TRAFFIC_POLL_INTERVAL_MS,
    TRAFFIC_NOT_REFUSED_MESSAGE
  );
}
