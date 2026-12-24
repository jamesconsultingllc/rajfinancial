// ============================================================================
// Self-test fixture steps for the accessibility scan step
// ============================================================================
// Loaded only by the self-test config. The self-test support already denies
// (and counts) all routed traffic before the page exists; the fixture step
// only fulfills its own in-memory page, on a reserved .invalid host, and
// leaves every other request to those rules.
// ============================================================================

import { Given, Then, When } from "@cucumber/cucumber";
import { expect } from "@playwright/test";
import type { CustomWorld } from "../../support/world";
import { FIXTURE_ORIGIN, FIXTURES, URL_CANARY } from "./fixtures";
import { waitForRefusedTraffic } from "./support";

const HTML_CONTENT_TYPE = "text/html; charset=utf-8";

Given(
  "the accessibility scan self-test fixture {string} is open",
  async function (this: CustomWorld, name: string) {
    const html = FIXTURES[name];
    if (html === undefined) {
      throw new Error("Unknown accessibility scan self-test fixture.");
    }

    const fixtureUrl = `${FIXTURE_ORIGIN}/${name}?ref=${URL_CANARY}`;
    await this.context.route("**/*", (route) =>
      route.request().url() === fixtureUrl
        ? route.fulfill({ status: 200, contentType: HTML_CONTENT_TYPE, body: html })
        : route.fallback()
    );

    // Fixed message: Playwright navigation errors include the URL.
    const response = await this.page.goto(fixtureUrl).catch(() => null);
    if (!response?.ok()) {
      throw new Error("Accessibility scan self-test fixture did not load.");
    }
  }
);

Given(
  "the accessibility scan self-test page has been closed",
  async function (this: CustomWorld) {
    await this.page.close();
  }
);

When("the self-test user presses Tab", async function (this: CustomWorld) {
  await this.page.keyboard.press("Tab");
});

const SERVICE_WORKER_SCRIPT_PATH = "/self-test-service-worker.js";
const SERVICE_WORKER_NOT_BLOCKED_MESSAGE = "Service worker registration was not blocked in the self-test page.";

// The page starts its outbound attempts without waiting for them, so this
// waits (10 s at most) until the isolation has refused them before the scan
// and teardown. The After hook still reports the exact totals.
Then(
  "the self-test isolation has refused {int} request(s) and {int} WebSocket(s)",
  async function (this: CustomWorld, requests: number, webSockets: number) {
    await waitForRefusedTraffic(this, { requests, webSockets });
  }
);

// Proves Playwright's service worker block is in place, which the traffic
// counts cannot: with the block, a page's registration requests nothing, the
// same as no registration at all. The block replaces the page's register
// method so that it resolves without registering anything; a real attempt
// either rejects (its script is unreachable) or returns a registration. It
// is a check on the context's setting, not a network boundary (the host
// resolver rule is).
Then(
  "the self-test page cannot register a service worker",
  async function (this: CustomWorld) {
    const blocked = await this.page.evaluate(async (scriptPath) => {
      const container = navigator.serviceWorker;
      if (!container) {
        return false;
      }
      try {
        const registration: unknown = await container.register(scriptPath);
        return registration === undefined && (await container.getRegistrations()).length === 0;
      } catch {
        return false;
      }
    }, SERVICE_WORKER_SCRIPT_PATH);
    if (!blocked) {
      throw new Error(SERVICE_WORKER_NOT_BLOCKED_MESSAGE);
    }
  }
);

// Proves focus retention: exactly one element matches :focus-visible (the
// browser's keyboard-focus state) and it is the expected control. It does not
// check that a focus indicator is drawn; the suite's own focus steps do.
Then(
  "the self-test keyboard focus is on {string}",
  async function (this: CustomWorld, accessibleName: string) {
    const focused = this.page.locator(":focus-visible");
    await expect(focused).toHaveCount(1);
    await expect(focused).toHaveAccessibleName(accessibleName);
  }
);
