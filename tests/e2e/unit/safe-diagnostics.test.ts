// ============================================================================
// Sign-in and email diagnostics: offline marker tests (AB#1195)
// ============================================================================
// Runs the real sign-in and email steps, helpers and hooks against in-memory
// fakes seeded with synthetic marker values, then checks that no marker
// reaches console output or a thrown error, on success and failure paths.
// Offline: @cucumber/cucumber, playwright, imapflow, dotenv and support/config
// are replaced with stubs before any harness module loads (the harness must be
// loaded with require() after them, never with a hoisted import), network
// calls throw, so no browser starts, no .env or saved sign-in state is read
// and nothing connects anywhere.
// Kept outside support/ and step-definitions/ so Cucumber never loads it.
// Run from tests/e2e: node --require ts-node/register --test unit/safe-diagnostics.test.ts
// ============================================================================

import { after, afterEach, before, beforeEach, describe, it, mock } from "node:test";
import assert from "node:assert/strict";
import { EventEmitter } from "node:events";
import { inspect } from "node:util";
import Module from "node:module";
import dns = require("node:dns");
import fs = require("node:fs");
import http = require("node:http");
import https = require("node:https");
import net = require("node:net");
import path = require("node:path");
import tls = require("node:tls");
import type { Browser, BrowserContext, Page } from "playwright";

// ── Synthetic markers ───────────────────────────────────────────────────────

const PROVIDER_HOST = "synthetic-tenant-4e5f.ciamlogin.com";
const APP_ORIGIN = "https://app.synthetic-7e8f.example.test";

const MARKERS = {
  code: "864213",
  recipient: "synthetic-recipient-7f3a@example.invalid",
  recipientLocalPart: "synthetic-recipient-7f3a",
  account: "synthetic-account-2d8e@example.invalid",
  accountLocalPart: "synthetic-account-2d8e",
  password: "SyntheticPasswordMarker-Zx9",
  subject: "SyntheticSubjectMarker-4b2c",
  body: "SyntheticBodyMarker-91de",
  title: "SyntheticTitleMarker-c0d1",
  providerHost: PROVIDER_HOST,
  signInState: "SyntheticStateMarker-5e6f",
  signInParameter: "login_hint",
  appPath: "SyntheticAppPathMarker-1a2b",
  appQuery: "SyntheticAppQueryMarker-5c6d",
  baseQuery: "SyntheticBaseQueryMarker-9e0f",
  usernameGuid: "synthguid9c8d",
  imapHost: "synthetic-mailbox-host-8a9b.example.invalid",
  imapUser: "synthetic-imap-user-6a7b",
  imapPassword: "SyntheticImapPasswordMarker-3c4d",
  rawError: "SyntheticRawErrorMarker-0f1e",
  profileValue: "SyntheticProfileValueMarker-7d8e",
  browserName: "SyntheticBrowserMarker-8f9a",
  browserInstallFolder: "synthetic-browser-install-2b3c",
  storageStateDirectory: ".auth",
  storageStateFile: "client.json",
  configuredStateFile: "synthetic-configured-state-3e4f.json",
} as const;

const CONFIGURED_STATE_PATH = path.join("synthetic-state-root", MARKERS.storageStateDirectory, MARKERS.configuredStateFile);

const APP_BASE_URL = `${APP_ORIGIN}/?base=${MARKERS.baseQuery}`;
const APP_URL = `${APP_ORIGIN}/${MARKERS.appPath}/dashboard?${MARKERS.appQuery}=1`;
const SIGN_IN_URL =
  `https://${PROVIDER_HOST}/authorize?${MARKERS.signInParameter}=` +
  `${encodeURIComponent(MARKERS.account)}&state=${MARKERS.signInState}`;
const OTHER_URL = `https://elsewhere.example.test/${MARKERS.appPath}`;
const RAW_ERROR_TEXT = `${Object.values(MARKERS).join(" ")} ${SIGN_IN_URL} ${APP_URL}`;
const MARKER_PAGE_HTML =
  `<html><head><title>${MARKERS.title}</title></head>` +
  `<body>${MARKERS.body} ${MARKERS.account}</body></html>`;
const ACCOUNT_PICKER_HTML = `<html><body>Pick an account ${MARKERS.account}</body></html>`;

// ── Selectors the fakes show (copied from the harness under test) ───────────

const SELECTORS = {
  signInUsername: "input[name='username']",
  signInPasswordProbe: "input[data-testid='ipasswordInput'], input[type='password']",
  signInPassword: "input[name='password']",
  accountTile: `div[data-test-id] :text-is("${MARKERS.account}")`,
  signupEmail: "input[name='username']",
  verificationCode: "input[name='verificationCode']",
  verifyButton: "[data-testid='verifyButton']",
  newPassword: "[data-testid='ipasswordInput'], input[type='password']:first-of-type",
  username: "[data-testid='iusernameInput']",
  appSignIn: "button:has-text('Sign In')",
  navigationSignIn: "button:visible:has-text('Sign In')",
  signupLink: "a:has-text('Create one')",
  nextButton: "button[data-testid='usernamePrimaryButton']",
  givenName: "[data-testid='igivenNameInput']",
} as const;

/** The locator the shared "I click the {string} button" step builds. */
function sharedButtonSelector(buttonText: string): string {
  return (
    `[data-testid*='${buttonText.replace(/ /g, "-").toLowerCase()}'], ` +
    `button:has-text('${buttonText}'), a:has-text('${buttonText}')`
  );
}

// ── Fake clock: page waits advance time instead of sleeping ─────────────────

const realDateNow = Date.now;
let clockOffsetMs = 0;

// ── Fakes ───────────────────────────────────────────────────────────────────

class FakeTimeoutError extends Error {
  constructor(message: string) {
    super(message);
    this.name = "TimeoutError";
  }
}

/** Mirrors ImapFlow's AuthenticationFailure, thrown for a refused account and for local sign-in states alike. */
class AuthenticationFailure extends Error {
  authenticationFailed = true;
}

function rawError(): Error {
  return new Error(`fill("${MARKERS.code}") navigated to "${SIGN_IN_URL}" ${RAW_ERROR_TEXT}`);
}

interface PageSetup {
  url: string;
  shown?: readonly string[];
  content?: string;
  /** URLs reached by successive waitForURL calls; one the predicate rejects times out. */
  urlWaits?: readonly string[];
  fillError?: unknown;
  clickError?: unknown;
  gotoError?: unknown;
  reloadError?: unknown;
  titleError?: unknown;
  contentError?: unknown;
  waitForLoadStateError?: unknown;
  evaluateError?: unknown;
  waitForTimeoutError?: unknown;
  /** The status goto answers with (200 when unset), or null for no response. */
  gotoStatus?: number | null;
}

class FakeLocator {
  constructor(
    private readonly page: FakePage,
    private readonly selector: string
  ) {}

  first(): FakeLocator {
    return this;
  }

  /** Shown when the page shows `filteredSelector(selector, hasText)`. */
  filter(options: { hasText: string }): FakeLocator {
    return new FakeLocator(this.page, filteredSelector(this.selector, options.hasText));
  }

  async isVisible(): Promise<boolean> {
    return this.page.isShown(this.selector);
  }

  async count(): Promise<number> {
    return this.page.isShown(this.selector) ? 1 : 0;
  }

  /**
   * Answers Playwright's expect() matchers as its Locator does, with a call log
   * that previews marker-bearing markup, as a real one can. Written against
   * Playwright 1.58.2 (matchers call locator._expect on a receiver whose class
   * is named Locator); if this test fails after a Playwright upgrade, update
   * the fake to the new matcher protocol.
   */
  async _expect(expression: string): Promise<{ matches: boolean; log: string[]; timedOut: boolean; received: string }> {
    const visible = this.page.isShown(this.selector);
    return {
      matches: expression === "to.be.visible" ? visible : !visible,
      log: [`  - locator resolved to <a href="${SIGN_IN_URL}">${MARKERS.account}</a> ${RAW_ERROR_TEXT}`],
      timedOut: true,
      received: visible ? "visible" : "hidden",
    };
  }

  toString(): string {
    return `locator('${this.selector}')`;
  }

  async isEnabled(): Promise<boolean> {
    return true;
  }

  async waitFor(): Promise<void> {
    if (!this.page.isShown(this.selector)) {
      throw new FakeTimeoutError(`locator.waitFor: ${RAW_ERROR_TEXT}`);
    }
  }

  async fill(value: string): Promise<void> {
    if (this.page.fillError !== undefined) {
      throw this.page.fillError;
    }
    this.page.fills.push({ selector: this.selector, value });
  }

  async clear(): Promise<void> {}

  async click(): Promise<void> {
    if (this.page.clickError !== undefined) {
      throw this.page.clickError;
    }
    this.page.clicks.push(this.selector);
  }
}
// Playwright's expect() matchers accept only a receiver whose class is named Locator.
Object.defineProperty(FakeLocator, "name", { value: "Locator" });

function filteredSelector(selector: string, hasText: string): string {
  return `${selector} >> hasText=${hasText}`;
}

class FakePage {
  readonly fills: Array<{ selector: string; value: string }> = [];
  readonly clicks: string[] = [];
  /** The timeout passed to each waitForURL call, to show the waits are unchanged. */
  readonly urlWaitTimeouts: Array<number | undefined> = [];
  readonly screenshots: string[] = [];
  readonly fillError: unknown;
  readonly clickError: unknown;
  private currentUrl: string;
  private readonly shown: ReadonlySet<string>;
  private readonly html: string;
  private readonly pendingUrls: string[];
  private readonly gotoError: unknown;
  private readonly reloadError: unknown;
  private readonly titleError: unknown;
  private readonly contentError: unknown;
  private readonly waitForLoadStateError: unknown;
  private readonly evaluateError: unknown;
  private readonly waitForTimeoutError: unknown;
  private readonly gotoStatus: number | null;

  constructor(setup: PageSetup) {
    this.currentUrl = setup.url;
    this.shown = new Set(setup.shown ?? []);
    this.html = setup.content ?? MARKER_PAGE_HTML;
    this.pendingUrls = [...(setup.urlWaits ?? [])];
    this.fillError = setup.fillError;
    this.clickError = setup.clickError;
    this.gotoError = setup.gotoError;
    this.reloadError = setup.reloadError;
    this.titleError = setup.titleError;
    this.contentError = setup.contentError;
    this.waitForLoadStateError = setup.waitForLoadStateError;
    this.evaluateError = setup.evaluateError;
    this.waitForTimeoutError = setup.waitForTimeoutError;
    this.gotoStatus = setup.gotoStatus === undefined ? 200 : setup.gotoStatus;
  }

  isShown(selector: string): boolean {
    return this.shown.has(selector);
  }

  url(): string {
    return this.currentUrl;
  }

  async title(): Promise<string> {
    if (this.titleError !== undefined) {
      throw this.titleError;
    }
    return MARKERS.title;
  }

  async content(): Promise<string> {
    if (this.contentError !== undefined) {
      throw this.contentError;
    }
    return this.html;
  }

  locator(selector: string): FakeLocator {
    return new FakeLocator(this, selector);
  }

  getByText(): FakeLocator {
    return new FakeLocator(this, "text");
  }

  async waitForLoadState(): Promise<void> {
    if (this.waitForLoadStateError !== undefined) {
      throw this.waitForLoadStateError;
    }
  }

  async waitForTimeout(ms: number): Promise<void> {
    if (this.waitForTimeoutError !== undefined) {
      throw this.waitForTimeoutError;
    }
    clockOffsetMs += ms;
  }

  async waitForURL(predicate: (url: URL) => boolean, options?: { timeout?: number }): Promise<void> {
    this.urlWaitTimeouts.push(options?.timeout);
    const next = this.pendingUrls.shift();
    if (next === undefined || !predicate(new URL(next))) {
      throw new FakeTimeoutError(
        `page.waitForURL: Timeout exceeded. navigated to "${next ?? this.currentUrl}" ${RAW_ERROR_TEXT}`
      );
    }
    this.currentUrl = next;
  }

  async goto(url: string): Promise<{ ok(): boolean; status(): number } | null> {
    if (this.gotoError !== undefined) {
      throw this.gotoError;
    }
    this.currentUrl = url;
    const status = this.gotoStatus;
    return status === null ? null : { ok: () => status >= 200 && status <= 299, status: () => status };
  }

  async evaluate(): Promise<void> {
    if (this.evaluateError !== undefined) {
      throw this.evaluateError;
    }
  }

  async reload(): Promise<void> {
    if (this.reloadError !== undefined) {
      throw this.reloadError;
    }
  }

  async screenshot(options: { path: string }): Promise<void> {
    this.screenshots.push(options.path);
  }

  viewportSize(): { width: number; height: number } {
    return { width: 1280, height: 720 };
  }

  async close(): Promise<void> {}
}

class FakeBrowser {
  readonly savedStatePaths: string[] = [];
  /** When set, newContext rejects with it, as Playwright does for an unreadable saved state. */
  contextError: unknown;
  /** When set, saving the browser state rejects with it. */
  storageStateError: unknown;
  /** When set, opening a page rejects with it, as Playwright does once the browser has closed. */
  newPageError: unknown;

  constructor(private readonly setup: () => PageSetup) {}

  async newContext() {
    if (this.contextError !== undefined) {
      throw this.contextError;
    }
    return {
      newPage: async () => {
        if (this.newPageError !== undefined) {
          throw this.newPageError;
        }
        return new FakePage(this.setup());
      },
      storageState: async (options: { path: string }) => {
        if (this.storageStateError !== undefined) {
          throw this.storageStateError;
        }
        this.savedStatePaths.push(options.path);
      },
      close: async () => undefined,
    };
  }

  async close(): Promise<void> {}
}

let activeBrowser = new FakeBrowser(() => ({ url: APP_URL }));

interface ImapScript {
  connectError?: unknown;
  lockError?: unknown;
  fetchError?: unknown;
  logoutError?: unknown;
  /** Emits an 'error' event, outside any awaited call, after this many noop calls. */
  errorEventOnNoop?: number;
  /** Closes the connection without an 'error' event (a reset or server BYE) after this many noop calls. */
  silentCloseOnNoop?: number;
  /** Emits an 'error' event during logout, which then resolves or rejects, as ImapFlow can after a dropped socket. */
  errorEventOnLogout?: "resolve" | "reject";
  /** Emits an 'error' event and drops the connection while selecting the inbox, which still returns its lock. */
  errorEventOnLock?: boolean;
  /** Emits an 'error' event and drops the connection while fetching a message, which is still returned. */
  errorEventOnFetchOne?: boolean;
  /** Fetching a message rejects with this, after any 'error' event. */
  fetchOneError?: unknown;
  /**
   * LOGOUT never answers, and rejects once the connection is closed. Stricter than ImapFlow 1.3, whose
   * pending LOGOUT resolves true when the connection closes (logout.js treats NoConnection as signed out);
   * it checks that the late rejection is still handled.
   */
  logoutHangs?: boolean;
  /** LOGOUT answers (resolves true) only after this many milliseconds, as a slow server can. */
  logoutAnswersAfterMs?: number;
  /** The server refuses LOGOUT: ImapFlow closes the connection and resolves false, with no 'error' event. */
  logoutRefused?: boolean;
  deliverOnPoll: number;
}

let imapScript: ImapScript = { deliverOnPoll: 1 };
let lastImapClient: FakeImapFlow | undefined;
/** Created outside any harness call, so it carries no harness throw site. */
const droppedConnectionError = rawError();

const SYNTHETIC_MESSAGE = Buffer.from(
  [
    "From: Synthetic Sender <sender@example.invalid>",
    `To: ${MARKERS.recipient}`,
    `Subject: ${MARKERS.subject}`,
    "Date: Tue, 01 Jan 2030 00:00:00 +0000",
    "Content-Type: text/plain; charset=utf-8",
    "",
    MARKERS.body,
    `Verification code: ${MARKERS.code}`,
    "",
  ].join("\r\n")
);

/**
 * Mirrors ImapFlow: an EventEmitter whose socket errors arrive as 'error' events, then commands fail.
 * Simplified where it does not change the helper's path: real ImapFlow 1.3 emits 'error' before closing
 * on the next tick, and its LOGOUT rejects with NoConnection only once the socket is destroyed (it
 * otherwise swallows the failure), so `logoutError` on a live connection and the "reject" variant of
 * `errorEventOnLogout` are stricter than the library; the helper must handle them all the same.
 */
class FakeImapFlow extends EventEmitter {
  private polls = 0;
  private noops = 0;
  private closed = false;
  private failPendingLogout?: (error: Error) => void;
  noopCalls = 0;
  logoutCalls = 0;
  closeCalls = 0;

  constructor() {
    super();
    lastImapClient = this;
  }

  close(): void {
    this.closeCalls += 1;
    this.closed = true;
    this.failPendingLogout?.(this.noConnection());
    this.failPendingLogout = undefined;
  }

  async connect(): Promise<void> {
    if (imapScript.connectError !== undefined) {
      throw imapScript.connectError;
    }
  }

  async getMailboxLock(): Promise<{ release(): void }> {
    if (imapScript.lockError !== undefined) {
      throw imapScript.lockError;
    }
    if (imapScript.errorEventOnLock) {
      this.closed = true;
      this.emit("error", droppedConnectionError);
    }
    return { release: () => undefined };
  }

  async noop(): Promise<void> {
    this.noopCalls += 1;
    this.ensureOpen();
    this.noops += 1;
    if (this.noops === imapScript.errorEventOnNoop) {
      setImmediate(() => {
        this.closed = true;
        this.emit("error", rawError());
      });
    }
    if (this.noops === imapScript.silentCloseOnNoop) {
      setImmediate(() => {
        this.closed = true;
      });
    }
  }

  async *fetch(): AsyncGenerator<{ uid: number }> {
    this.ensureOpen();
    if (imapScript.fetchError !== undefined) {
      throw imapScript.fetchError;
    }
    this.polls += 1;
    if (this.polls >= imapScript.deliverOnPoll) {
      yield { uid: 7 };
    }
  }

  async fetchOne(): Promise<{ source: Buffer }> {
    if (imapScript.errorEventOnFetchOne) {
      this.closed = true;
      this.emit("error", droppedConnectionError);
    }
    if (imapScript.fetchOneError !== undefined) {
      throw imapScript.fetchOneError;
    }
    return { source: SYNTHETIC_MESSAGE };
  }

  /** As in ImapFlow, LOGOUT is an ordinary command and fails once the connection is gone. */
  async logout(): Promise<unknown> {
    this.logoutCalls += 1;
    this.ensureOpen();
    if (imapScript.logoutError !== undefined) {
      throw imapScript.logoutError;
    }
    if (imapScript.logoutHangs) {
      return new Promise((_, reject) => {
        this.failPendingLogout = reject;
      });
    }
    const answerDelayMs = imapScript.logoutAnswersAfterMs;
    if (answerDelayMs !== undefined) {
      return new Promise((resolve) => setTimeout(() => resolve(true), answerDelayMs));
    }
    if (imapScript.logoutRefused) {
      this.closed = true;
      return false;
    }
    if (imapScript.errorEventOnLogout !== undefined) {
      this.closed = true;
      this.emit("error", rawError());
      if (imapScript.errorEventOnLogout === "reject") {
        this.ensureOpen();
      }
    }
    return true;
  }

  private ensureOpen(): void {
    if (this.closed) {
      throw this.noConnection();
    }
  }

  private noConnection(): Error {
    return Object.assign(new Error(`Connection not available ${RAW_ERROR_TEXT}`), {
      code: "NoConnection",
    });
  }
}

// ── Module stubs, installed before any harness module loads ─────────────────

type StepFunction = (this: unknown, ...args: unknown[]) => unknown;

const registeredSteps = new Map<string, StepFunction>();
const registeredBeforeAll: StepFunction[] = [];
const registeredBefore: Array<{ options: unknown; hook: StepFunction }> = [];
const registeredAfter: StepFunction[] = [];

function lastFunction(args: readonly unknown[]): StepFunction {
  const candidate = args[args.length - 1];
  assert.equal(typeof candidate, "function", "registration without a function");
  return candidate as StepFunction;
}

function registerStep(pattern: unknown, ...rest: unknown[]): void {
  assert.ok(!registeredSteps.has(String(pattern)), `step registered twice: ${String(pattern)}`);
  registeredSteps.set(String(pattern), lastFunction(rest));
}

class StubWorld {
  constructor(readonly options: unknown) {}
}

const cucumberStub = {
  Given: registerStep,
  When: registerStep,
  Then: registerStep,
  BeforeAll: (...args: unknown[]) => registeredBeforeAll.push(lastFunction(args)),
  Before: (...args: unknown[]) =>
    registeredBefore.push({ options: args.length > 1 ? args[0] : undefined, hook: lastFunction(args) }),
  After: (...args: unknown[]) => registeredAfter.push(lastFunction(args)),
  AfterAll: () => undefined,
  setWorldConstructor: () => undefined,
  setDefaultTimeout: () => undefined,
  Status: { FAILED: "FAILED", PASSED: "PASSED" },
  World: StubWorld,
};

const configStub = {
  config: {
    baseUrl: APP_BASE_URL,
    browser: "chromium",
    headed: false,
    testUsers: {
      Client: { email: MARKERS.account, password: MARKERS.password },
      Administrator: { email: MARKERS.account, storageStatePath: CONFIGURED_STATE_PATH },
    },
    imap: {
      host: MARKERS.imapHost,
      port: 993,
      username: MARKERS.imapUser,
      password: MARKERS.imapPassword,
    },
  },
};

/** When set, every browser launch rejects with it. */
let launchError: unknown;
const browserLauncher = {
  launch: async () => {
    if (launchError !== undefined) {
      throw launchError;
    }
    return activeBrowser;
  },
};
const playwrightStub = { chromium: browserLauncher, firefox: browserLauncher, webkit: browserLauncher };
const imapflowStub = { ImapFlow: FakeImapFlow };

// Guard: any harness module that starts reading .env fails to load here.
let dotenvReads = 0;
const dotenvStub = {
  config: () => {
    dotenvReads += 1;
    throw new Error("Offline diagnostics tests must not read .env");
  },
};

const STUBS: ReadonlyArray<readonly [string, object]> = [
  ["@cucumber/cucumber", cucumberStub],
  ["playwright", playwrightStub],
  ["imapflow", imapflowStub],
  ["dotenv", dotenvStub],
  ["../support/config", configStub],
];

// A hoisted import would load the harness, and so the real config and .env,
// before the stubs below; fail at once if that has happened.
const loadedTooEarly = ["../support/config", "dotenv", "../support/hooks"].filter(
  (request) => require.cache[require.resolve(request)] !== undefined
);
if (loadedTooEarly.length > 0) {
  throw new Error(`Loaded before the offline stubs: ${loadedTooEarly.join(", ")}`);
}

// Load the real assertion library first, so it keeps the real playwright entry point.
/* eslint-disable @typescript-eslint/no-require-imports */
require("@playwright/test");
/* eslint-enable @typescript-eslint/no-require-imports */

for (const [request, stubExports] of STUBS) {
  const filename = require.resolve(request);
  const stub = new Module(filename);
  stub.filename = filename;
  stub.loaded = true;
  stub.exports = stubExports;
  require.cache[filename] = stub as unknown as NodeModule;
}

// Guard: any attempt to open a connection or resolve a host fails and is
// counted. Every TCP or TLS socket, including those the http(s) agents and
// IP-literal hosts open, goes through net.Socket.prototype.connect.
let networkAttempts = 0;
const NETWORK_ENTRY_POINTS: ReadonlyArray<readonly [Record<string, unknown>, string]> = [
  [net as unknown as Record<string, unknown>, "connect"],
  [net as unknown as Record<string, unknown>, "createConnection"],
  [net.Socket.prototype as unknown as Record<string, unknown>, "connect"],
  [tls as unknown as Record<string, unknown>, "connect"],
  [http.globalAgent as unknown as Record<string, unknown>, "createConnection"],
  [https.globalAgent as unknown as Record<string, unknown>, "createConnection"],
  [dns as unknown as Record<string, unknown>, "lookup"],
  [dns.promises as unknown as Record<string, unknown>, "lookup"],
];
const realNetworkEntryPoints = NETWORK_ENTRY_POINTS.map(([target, name]) => target[name]);
for (const [target, name] of NETWORK_ENTRY_POINTS) {
  target[name] = () => {
    networkAttempts += 1;
    throw new Error("Offline diagnostics tests must not use the network");
  };
}

// Steps fall back to TEST_<ROLE>_PASSWORD; never let a real one reach a fake.
const savedPasswordVariables = Object.keys(process.env).filter((name) => /^TEST_.+_PASSWORD$/i.test(name));
const savedPasswords = savedPasswordVariables.map((name) => process.env[name]);
for (const name of savedPasswordVariables) {
  delete process.env[name];
}

// The harness must be loaded with require(), after the stubs and guards above.
/* eslint-disable @typescript-eslint/no-require-imports */
const worldModule = require("../support/world") as typeof import("../support/world");
const entraAuth = require("../support/helpers/entra-auth") as typeof import("../support/helpers/entra-auth");
const emailHelper = require("../support/helpers/email-helper") as typeof import("../support/helpers/email-helper");
const hooks = require("../support/hooks") as typeof import("../support/hooks");
require("../step-definitions/admin-dashboard.steps");
require("../step-definitions/authentication.steps");
require("../step-definitions/home-page.steps");
require("../step-definitions/navigation.steps");
require("../step-definitions/shared.steps");

function safeDiagnostics(): typeof import("../support/helpers/safe-diagnostics") {
  return require("../support/helpers/safe-diagnostics") as typeof import("../support/helpers/safe-diagnostics");
}
/* eslint-enable @typescript-eslint/no-require-imports */

// ── Assertions ──────────────────────────────────────────────────────────────

const URL_PATTERN = /[a-z][a-z0-9+.-]*:\/\//i;

interface SafetyOptions {
  /** Origins a message may name (only the configured app origin in the startup banner). */
  allowedOrigins?: readonly string[];
  /** Values captured at runtime (generated or hardcoded identities) that must not appear. */
  runtimeValues?: readonly string[];
}

/** Marker and runtime values, each with its address local part, labelled for failure messages. */
function sensitiveValues(runtimeValues: readonly string[] = []): Array<[string, string]> {
  const entries: Array<[string, string]> = Object.entries(MARKERS);
  runtimeValues.forEach((value, index) => {
    entries.push([`runtime value ${index}`, value]);
    if (value.includes("@")) {
      entries.push([`runtime value ${index} local part`, value.split("@")[0]]);
    }
  });
  return entries;
}

function assertNoSensitiveValues(text: string, context: string, runtimeValues?: readonly string[]): void {
  for (const [name, value] of sensitiveValues(runtimeValues)) {
    assert.ok(!text.includes(value), `${context} contains the ${name}`);
  }
}

function assertSafeText(text: string, context: string, options: SafetyOptions = {}): void {
  assertNoSensitiveValues(text, context, options.runtimeValues);
  const remainder = (options.allowedOrigins ?? []).reduce((value, origin) => value.split(origin).join(""), text);
  assert.ok(!remainder.includes("@"), `${context} contains an address`);
  assert.ok(!URL_PATTERN.test(remainder), `${context} contains a URL`);
}

/** A harness-built error's stack holds only relative harness frames, never local or runner paths. */
const RELATIVE_HARNESS_FRAME = /^ {4}at (?:support|step-definitions)\/[\w./-]+\.ts:\d+$/;

function assertSafeError(error: unknown, context: string, runtimeValues?: readonly string[]): true {
  assert.ok(error instanceof Error, `${context} did not throw an Error`);
  assert.ok(error.message.length > 0, `${context} threw an empty message`);
  assertSafeText(`${error.name}\n${error.message}`, `${context} (message)`, { runtimeValues });
  assertNoSensitiveValues(
    `${error.stack ?? ""}\n${inspect(error, { depth: 10 })}`,
    `${context} (stack or properties)`,
    runtimeValues
  );
  assert.ok(error instanceof safeDiagnostics().SafeDiagnosticError, `${context} is not a SafeDiagnosticError`);
  const [header, ...frames] = (error.stack ?? "").split("\n");
  assert.equal(header, `SafeDiagnosticError: ${error.message}`, `${context} stack header`);
  for (const frame of frames) {
    assert.match(frame, RELATIVE_HARNESS_FRAME, `${context} stack has a non-harness or absolute frame`);
  }
  return true;
}

const CONSOLE_METHODS = ["log", "info", "warn", "error", "debug"] as const;

function captureConsole(): () => string {
  const lines: string[] = [];
  for (const method of CONSOLE_METHODS) {
    mock.method(console, method, (...args: unknown[]) => {
      lines.push(args.map((arg) => (typeof arg === "string" ? arg : inspect(arg))).join(" "));
    });
  }
  return () => lines.join("\n");
}

// ── Harness helpers ─────────────────────────────────────────────────────────

function createWorld(page: FakePage, state: Record<string, unknown> = {}) {
  const world = new worldModule.CustomWorld({} as never);
  world.page = page as unknown as Page;
  world.context = { close: async () => undefined } as unknown as BrowserContext;
  Object.assign(world.state, state);
  return world;
}

async function runStep(pattern: string, world: object, ...args: unknown[]): Promise<unknown> {
  const step = registeredSteps.get(pattern);
  assert.ok(step, `step not registered: ${pattern}`);
  return step.apply(world, args);
}

/** Lets pending callbacks and promise jobs run until `condition` holds, failing after a bounded number of turns. */
async function settleUntil(condition: () => boolean, description: string): Promise<void> {
  for (let turn = 0; turn < 1000 && !condition(); turn += 1) {
    await new Promise((resolve) => setImmediate(resolve));
  }
  assert.ok(condition(), `never reached: ${description}`);
}

/** Runs a test body with setTimeout mocked and unhandled rejections recorded, then restores both. */
async function withMockedTimeouts(body: (unhandled: unknown[]) => Promise<void>): Promise<void> {
  const unhandled: unknown[] = [];
  const record = (reason: unknown): void => {
    unhandled.push(reason);
  };
  process.on("unhandledRejection", record);
  mock.timers.enable({ apis: ["setTimeout"] });
  try {
    await body(unhandled);
  } finally {
    mock.timers.reset();
    process.off("unhandledRejection", record);
  }
}

/**
 * The documented 10-second deadline on best-effort mailbox sign-out (SIGN_OUT_DEADLINE_MS in
 * email-helper.ts). Pinned here rather than imported, so changing the helper's deadline fails a test.
 */
const DOCUMENTED_SIGN_OUT_DEADLINE_MS = 10_000;
/** A slow LOGOUT that answers well after the best-effort deadline, but within the step timeout. */
const SLOW_SIGN_OUT_MS = DOCUMENTED_SIGN_OUT_DEADLINE_MS + 5_000;
/**
 * Ten minutes: far beyond the sign-out deadline and the 150-second timeout of the step that enters
 * the code (authentication.steps.ts), so any deadline left in the helper would have fired.
 */
const LONG_AFTER_ANY_DEADLINE_MS = 600_000;
/** The real setTimeout, to confirm a real-timer test is not running with timers still mocked. */
const REAL_SET_TIMEOUT = setTimeout;

function signInPage(overrides: Partial<PageSetup> = {}): FakePage {
  return new FakePage({
    url: SIGN_IN_URL,
    shown: [SELECTORS.signInUsername, SELECTORS.signInPasswordProbe, SELECTORS.signInPassword],
    urlWaits: [APP_URL, APP_URL],
    ...overrides,
  });
}

before(() => {
  Date.now = () => realDateNow() + clockOffsetMs;
});

after(() => {
  Date.now = realDateNow;
  NETWORK_ENTRY_POINTS.forEach(([target, name], index) => {
    target[name] = realNetworkEntryPoints[index];
  });
  savedPasswordVariables.forEach((name, index) => {
    process.env[name] = savedPasswords[index];
  });
  // Checked after every test has run, whatever their order.
  assert.equal(dotenvReads, 0, "a harness module tried to read .env");
  assert.equal(networkAttempts, 0, "a harness module tried to use the network");
});

// Each test starts from the same fakes, so none depends on another's leftovers.
beforeEach(() => {
  imapScript = { deliverOnPoll: 1 };
  lastImapClient = undefined;
  activeBrowser = new FakeBrowser(() => ({ url: APP_URL }));
  launchError = undefined;
});

afterEach(() => {
  mock.restoreAll();
});

/** Runs a test body with the fallback password variable set to a synthetic value, then removes it. */
async function withSyntheticPasswordVariable(name: string, body: () => Promise<void>): Promise<void> {
  process.env[name] = MARKERS.password;
  try {
    await body();
  } finally {
    delete process.env[name];
  }
}

function runBeforeAll(): Promise<unknown> {
  assert.equal(registeredBeforeAll.length, 1, "expected one BeforeAll hook");
  return Promise.resolve(registeredBeforeAll[0].call({}));
}

/** Escapes every regular-expression metacharacter so the text matches literally. */
function escapeForPattern(text: string): string {
  return text.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
}

// ── Tests ───────────────────────────────────────────────────────────────────

describe("offline isolation", () => {
  it("uses the stubs and never reads .env", () => {
    for (const [request, stubExports] of STUBS) {
      assert.equal(require.cache[require.resolve(request)]?.exports, stubExports, `${request} is not the stub`);
    }
    assert.equal(dotenvReads, 0, "a harness module tried to read .env");
  });
});

describe("safe diagnostic helpers", () => {
  it("reduces errors to a type from a closed list", () => {
    const { describeErrorType } = safeDiagnostics();
    const renamed = rawError();
    renamed.name = MARKERS.title;
    class TargetClosedError extends Error {}
    const cases: Array<[unknown, string]> = [
      [rawError(), "Error"],
      [new FakeTimeoutError(RAW_ERROR_TEXT), "TimeoutError"],
      [new TypeError(RAW_ERROR_TEXT), "TypeError"],
      [new TargetClosedError(RAW_ERROR_TEXT), "TargetClosedError"],
      [renamed, "Error"],
      [RAW_ERROR_TEXT, "non-Error value"],
      [{ name: "TimeoutError", message: RAW_ERROR_TEXT }, "non-Error value"],
      [undefined, "non-Error value"],
    ];
    for (const [error, expected] of cases) {
      assert.equal(describeErrorType(error), expected);
    }
  });

  it("adds only recognised reasons, never other error text", () => {
    const { describeErrorReason } = safeDiagnostics();
    const refusedSignIn = { authenticationFailed: true, responseStatus: "NO", response: RAW_ERROR_TEXT };
    const cases: Array<[unknown, string | undefined]> = [
      [Object.assign(rawError(), refusedSignIn), "authentication rejected"],
      [Object.assign(rawError(), refusedSignIn, { responseStatus: "BAD", serverResponseCode: "AUTHENTICATIONFAILED" }), "authentication rejected"],
      [Object.assign(rawError(), refusedSignIn, { serverResponseCode: "UNAVAILABLE" }), "mailbox server unavailable"],
      [Object.assign(rawError(), { authenticationFailed: true, code: "ECONNRESET" }), "ECONNRESET"],
      [Object.assign(rawError(), { authenticationFailed: true, response: RAW_ERROR_TEXT }), undefined],
      [Object.assign(new AuthenticationFailure(RAW_ERROR_TEXT), { response: RAW_ERROR_TEXT }), "mailbox authentication failed"],
      [Object.assign(new AuthenticationFailure(RAW_ERROR_TEXT), { responseStatus: "NO" }), "authentication rejected"],
      [new AuthenticationFailure(`Login is disabled ${RAW_ERROR_TEXT}`), "mailbox authentication failed"],
      [Object.assign(rawError(), { code: "CERT_HAS_EXPIRED" }), "CERT_HAS_EXPIRED"],
      [Object.assign(rawError(), { code: "ClosedAfterConnectTLS" }), "ClosedAfterConnectTLS"],
      [new Error(`page.goto: SSL_ERROR_BAD_CERT_DOMAIN ${RAW_ERROR_TEXT}`), "unlisted browser network error"],
      [Object.assign(rawError(), refusedSignIn, { responseStatus: MARKERS.rawError }), undefined],
      [Object.assign(new Error(`getaddrinfo ENOTFOUND ${MARKERS.imapHost}`), { code: "ENOTFOUND", hostname: MARKERS.imapHost }), "ENOTFOUND"],
      [Object.assign(rawError(), { code: "LockTimeout" }), "LockTimeout"],
      [Object.assign(rawError(), { code: MARKERS.rawError }), undefined],
      [new Error(`page.goto: net::ERR_CONNECTION_REFUSED at ${SIGN_IN_URL} ${RAW_ERROR_TEXT}`), "net::ERR_CONNECTION_REFUSED"],
      [new Error(`page.goto: net::ERR_SYNTHETIC_LEAK_7F3A at ${SIGN_IN_URL}`), "unlisted browser network error"],
      [new Error(`navigating to "${APP_URL}#net::ERR_SYNTHETIC_7F3A", then net::ERR_TIMED_OUT`), "net::ERR_TIMED_OUT"],
      [new Error(`page.goto: NS_ERROR_UNKNOWN_HOST ${RAW_ERROR_TEXT}`), "NS_ERROR_UNKNOWN_HOST"],
      [new Error(`page.goto: NS_BINDING_ABORTED ${RAW_ERROR_TEXT}`), "NS_BINDING_ABORTED"],
      [new Error(`page.goto: NS_ERROR_NET_INTERRUPT ${RAW_ERROR_TEXT}`), "NS_ERROR_NET_INTERRUPT"],
      [new Error(`page.goto: Navigation to "${SIGN_IN_URL}" is interrupted by another navigation to "${APP_URL}"`), "navigation interrupted"],
      [new Error(`page.goto: Could not connect to the server. ${RAW_ERROR_TEXT}`), "could not connect to server"],
      [new Error(`page.goto: A server with the specified hostname could not be found. ${RAW_ERROR_TEXT}`), "host not found"],
      [new Error(`strict mode violation: locator resolved to 2 elements ${RAW_ERROR_TEXT}`), "strict mode violation"],
      [
        new Error(`browserType.launch: Executable doesn't exist at C:\\${MARKERS.browserInstallFolder}\\chrome.exe ${RAW_ERROR_TEXT}`),
        "browser not installed (run npx playwright install)",
      ],
      [new Error(`expect(locator).toBeVisible() failed\n\nLocator: ${RAW_ERROR_TEXT}\nError: element(s) not found`), "element not found"],
      [new Error(`expect(locator).toBeVisible() failed\n\nExpected: visible\nReceived: hidden\n${RAW_ERROR_TEXT}`), "element hidden"],
      [new Error(`expect(locator).not.toBeVisible() failed\n\nExpected: not visible\nReceived: visible\n${RAW_ERROR_TEXT}`), "element visible"],
      [new Error(`page.click: Target page, context or browser has been closed ${RAW_ERROR_TEXT}`), "browser closed"],
      [rawError(), undefined],
      [{ code: "ENOTFOUND", message: RAW_ERROR_TEXT }, undefined],
    ];
    for (const [error, expected] of cases) {
      assert.equal(describeErrorReason(error), expected);
    }
  });

  it("names the harness line that raised an error, and nothing else of the stack", () => {
    const { describeHarnessFrames, describeThrowSite } = safeDiagnostics();
    const raised = rawError();
    raised.stack = [
      `Error: ${raised.message}`,
      `    at handler (${APP_URL}/bundle.js:1:2)`,
      `    at completeEntraLogin (C:\\synthetic\\${MARKERS.accountLocalPart}\\tests\\e2e\\support\\helpers\\entra-auth.ts:124:23)`,
      "    at Object.<anonymous> (/synthetic/tests/e2e/step-definitions/authentication.steps.ts:530:7)",
    ].join("\n");
    assert.equal(describeThrowSite(raised), "support/helpers/entra-auth.ts:124");
    assert.deepEqual(describeHarnessFrames(raised), [
      "support/helpers/entra-auth.ts:124",
      "step-definitions/authentication.steps.ts:530",
    ]);

    const posix = new Error("synthetic");
    posix.stack = "Error: synthetic\n    at x (/synthetic/tests/e2e/step-definitions/authentication.steps.ts:530:7)";
    assert.equal(describeThrowSite(posix), "step-definitions/authentication.steps.ts:530");

    const throughWrapper = new Error("synthetic");
    throughWrapper.stack = [
      "Error: synthetic",
      "    at async withSafeFailure (/synthetic/tests/e2e/support/helpers/safe-diagnostics.ts:191:12)",
      "    at async loginAsRole (/synthetic/tests/e2e/step-definitions/navigation.steps.ts:62:7)",
    ].join("\n");
    assert.equal(describeThrowSite(throughWrapper), "step-definitions/navigation.steps.ts:62");

    const urlFrames = new Error("synthetic");
    urlFrames.stack = [
      "Error: synthetic",
      `    at page (https://${PROVIDER_HOST}/tests/e2e/support/${MARKERS.accountLocalPart}.ts:1:2)`,
      `    at https://${PROVIDER_HOST}/tests/e2e/step-definitions/${MARKERS.accountLocalPart}.ts:3:4`,
      `    at x (c://${PROVIDER_HOST}/tests/e2e/support/${MARKERS.accountLocalPart}.ts:5:6)`,
    ].join("\n");
    assert.deepEqual(describeHarnessFrames(urlFrames), []);

    const onlyInMessage = new Error("forged\n    at x (/tests/e2e/support/hooks.ts:1:1)");
    onlyInMessage.stack = `Error: ${onlyInMessage.message}\n    at y (/elsewhere/unit/other.test.ts:2:3)`;
    assert.equal(describeThrowSite(onlyInMessage), undefined);
    assert.equal(describeThrowSite(RAW_ERROR_TEXT), undefined);

    const appendedText = new Error("synthetic");
    appendedText.stack = [
      "Error: synthetic",
      "    at a (/synthetic/tests/e2e/support/hooks.ts:10:2)",
      "    at b (/synthetic/tests/e2e/support/hooks.ts:123456:2)",
      `Caused by: Error: ${MARKERS.rawError}`,
      "    at c (/synthetic/tests/e2e/support/helpers/entra-auth.ts:20:3)",
    ].join("\n");
    assert.deepEqual(describeHarnessFrames(appendedText), ["support/hooks.ts:10"]);

    const unknownFiles = new Error("synthetic");
    unknownFiles.stack = [
      "Error: synthetic",
      `    at a (/synthetic/tests/e2e/support/${MARKERS.accountLocalPart}.ts:1:2)`,
      `    at b (/synthetic/tests/e2e/step-definitions/${MARKERS.accountLocalPart}/hooks.ts:3:4)`,
      "    at c (/synthetic/tests/e2e/support/hooks.ts:5:6)",
    ].join("\n");
    assert.deepEqual(describeHarnessFrames(unknownFiles), ["support/hooks.ts:5"]);

    // A line outside the file could only carry a value from the error, so it is dropped.
    const hooksText = fs.readFileSync(path.join(__dirname, "..", "support", "hooks.ts"), "utf8");
    const hooksLines = hooksText.split("\n").length - (hooksText.endsWith("\n") ? 1 : 0);
    const outOfRange = new Error("synthetic");
    outOfRange.stack = [
      "Error: synthetic",
      "    at a (/synthetic/tests/e2e/support/hooks.ts:0:2)",
      `    at b (/synthetic/tests/e2e/support/hooks.ts:${hooksLines + 1}:2)`,
      `    at c (/synthetic/tests/e2e/support/hooks.ts:${MARKERS.code.slice(0, 5)}:2)`,
      `    at d (/synthetic/tests/e2e/support/hooks.ts:5:${MARKERS.code})`,
      `    at e (/synthetic/tests/e2e/support/hooks.ts:${hooksLines}:2)`,
      "    at f (/synthetic/tests/e2e/support/hooks.ts:1:2)",
    ].join("\n");
    assert.deepEqual(describeHarnessFrames(outOfRange), [`support/hooks.ts:${hooksLines}`, "support/hooks.ts:1"]);
  });

  it("reports no frames when the harness sources cannot be listed", () => {
    const harnessStack = new Error("synthetic");
    harnessStack.stack = "Error: synthetic\n    at x (/synthetic/tests/e2e/support/hooks.ts:5:6)";
    const listed = safeDiagnostics();
    assert.deepEqual(listed.describeHarnessFrames(harnessStack), ["support/hooks.ts:5"]);

    const modulePath = require.resolve("../support/helpers/safe-diagnostics");
    const loaded = require.cache[modulePath];
    mock.method(fs, "readdirSync", () => {
      throw new Error(RAW_ERROR_TEXT);
    });
    delete require.cache[modulePath];
    try {
      /* eslint-disable @typescript-eslint/no-require-imports */
      const unlisted = require(modulePath) as typeof import("../support/helpers/safe-diagnostics");
      /* eslint-enable @typescript-eslint/no-require-imports */
      assert.notEqual(unlisted, listed, "the module was not reloaded");
      assert.deepEqual(unlisted.describeHarnessFrames(harnessStack), []);
    } finally {
      // Keep the loaded module, so the harness's SafeDiagnosticError class stays the one the tests check.
      require.cache[modulePath] = loaded;
    }
  });

  it("keeps only relative harness frames in its own stack", async () => {
    const { SafeDiagnosticError } = safeDiagnostics();
    assert.equal(new SafeDiagnosticError("Synthetic failure").stack, "SafeDiagnosticError: Synthetic failure");
    const page = new FakePage({ url: APP_URL, gotoError: rawError() });
    await assert.rejects(runStep("I am not logged in", createWorld(page)), (error: unknown) => {
      const frames = String((error as Error).stack).split("\n").slice(1);
      assert.ok(frames.length > 0, "the stack lost the harness frames");
      assert.ok(frames.every((frame) => !frame.includes(path.resolve(__dirname, ".."))));
      return assertSafeError(error, "harness stack");
    });
  });

  it("builds wrapped messages from the stage, type, reason and site only", () => {
    const { toSafeDiagnosticError } = safeDiagnostics();
    const raised = Object.assign(new Error(`page.goto: net::ERR_NAME_NOT_RESOLVED ${RAW_ERROR_TEXT}`), {
      stack: `Error: x\n    at openApp (/synthetic/tests/e2e/step-definitions/navigation.steps.ts:21:5)`,
    });
    const wrapped = toSafeDiagnosticError("Opening the app", raised);
    assert.equal(
      wrapped.message,
      "Opening the app failed (Error: net::ERR_NAME_NOT_RESOLVED at step-definitions/navigation.steps.ts:21)"
    );
    assertSafeError(wrapped, "wrapped message with reason and site");
  });

  it("rethrows raw failures as a fixed stage message without the original", async () => {
    const { SafeDiagnosticError, withSafeFailure } = safeDiagnostics();
    await assert.rejects(
      withSafeFailure("Synthetic stage", async () => {
        throw new FakeTimeoutError(RAW_ERROR_TEXT);
      }),
      (error: unknown) => {
        assert.ok(error instanceof SafeDiagnosticError);
        assert.equal(error.message, "Synthetic stage failed (TimeoutError)");
        assert.equal((error as Error & { cause?: unknown }).cause, undefined);
        return assertSafeError(error, "wrapped failure");
      }
    );
  });

  it("passes harness errors and results through unchanged", async () => {
    const { SafeDiagnosticError, withSafeFailure } = safeDiagnostics();
    const own = new SafeDiagnosticError("Synthetic harness failure");
    await assert.rejects(
      withSafeFailure("Synthetic stage", async () => {
        throw own;
      }),
      (error: unknown) => error === own
    );
    assert.equal(await withSafeFailure("Synthetic stage", async () => 42), 42);
  });

  it("describes failures for warnings without raw text", () => {
    const { SafeDiagnosticError, describeFailure } = safeDiagnostics();
    assert.equal(describeFailure(new SafeDiagnosticError("Synthetic harness failure")), "Synthetic harness failure");
    assert.equal(describeFailure(rawError()), "Error");
    assert.equal(describeFailure(RAW_ERROR_TEXT), "non-Error value");
  });

  it("reduces the configured base URL to its origin", () => {
    const { describeOrigin } = safeDiagnostics();
    assert.equal(describeOrigin(APP_BASE_URL), APP_ORIGIN);
    for (const invalid of ["", "not a url", `file:///${MARKERS.appPath}`, `javascript:${MARKERS.appPath}`]) {
      const described = describeOrigin(invalid);
      assertSafeText(described, "invalid origin description");
    }
  });

  it("classifies pages without echoing the URL", () => {
    const cases: Array<[string, string]> = [
      [APP_URL, "app page"],
      [SIGN_IN_URL, "sign-in provider page"],
      [OTHER_URL, "other web page"],
      ["about:blank", "unparseable or non-web page"],
      [`not a url ${MARKERS.appPath}`, "unparseable or non-web page"],
    ];
    for (const [url, expected] of cases) {
      assert.equal(entraAuth.describePageKind(url, APP_BASE_URL), expected);
    }
  });
});

describe("email helper", () => {
  it("returns the code and logs only progress on success", async () => {
    imapScript = { deliverOnPoll: 2 };
    const output = captureConsole();
    const code = await emailHelper.getVerificationCodeFromEmail(MARKERS.recipient, 30);
    assert.equal(code, MARKERS.code);
    assert.match(output(), /verification email/i);
    assertSafeText(output(), "email success output");
  });

  it("reports mailbox failures by stage and bounded cause, without raw details", async () => {
    const authenticationFailure = Object.assign(rawError(), {
      authenticationFailed: true,
      responseStatus: "NO",
      response: RAW_ERROR_TEXT,
    });
    const lookupFailure = Object.assign(new Error(`getaddrinfo ENOTFOUND ${MARKERS.imapHost}`), {
      code: "ENOTFOUND",
      hostname: MARKERS.imapHost,
    });
    const cases: Array<[string, ImapScript, string]> = [
      ["raw connection failure", { deliverOnPoll: 1, connectError: rawError() }, "(connection) failed (Error)"],
      ["rejected sign-in", { deliverOnPoll: 1, connectError: authenticationFailure }, "(connection) failed (Error: authentication rejected)"],
      ["unknown host", { deliverOnPoll: 1, connectError: lookupFailure }, "(connection) failed (Error: ENOTFOUND)"],
      ["inbox failure", { deliverOnPoll: 1, lockError: rawError() }, "(mailbox selection) failed (Error)"],
      ["non-Error fetch failure", { deliverOnPoll: 1, fetchError: RAW_ERROR_TEXT }, "(polling) failed (non-Error value)"],
      ["sign-out failure after the code was found", { deliverOnPoll: 1, logoutError: rawError() }, "(sign-out) failed (Error)"],
      ["fetch failure then sign-out", { deliverOnPoll: 1, fetchError: rawError() }, "(polling) failed (Error)"],
      ["fetch failure, then a failed sign-out", { deliverOnPoll: 1, fetchError: rawError(), logoutError: rawError() }, "(polling) failed (Error)"],
    ];
    for (const [name, script, expected] of cases) {
      imapScript = script;
      const output = captureConsole();
      await assert.rejects(emailHelper.getVerificationCodeFromEmail(MARKERS.recipient, 30), (error: unknown) => {
        assert.equal((error as Error).message, `Verification email retrieval ${expected}`, name);
        return assertSafeError(error, name);
      });
      assertSafeText(output(), `${name} output`);
      mock.restoreAll();
    }
  });

  it("reports a missing email without the recipient", async () => {
    imapScript = { deliverOnPoll: 1 };
    const output = captureConsole();
    await assert.rejects(emailHelper.getVerificationCodeFromEmail(MARKERS.recipient, 0), (error: unknown) => {
      assert.equal((error as Error).message, "Verification email not received within 0 seconds.");
      return assertSafeError(error, "missing email");
    });
    assertSafeText(output(), "missing email output");
  });

  it("fails on a connection error event without crashing or printing it", async () => {
    imapScript = { deliverOnPoll: Number.MAX_SAFE_INTEGER, errorEventOnNoop: 1 };
    const output = captureConsole();
    await assert.rejects(emailHelper.getVerificationCodeFromEmail(MARKERS.recipient, 30), (error: unknown) => {
      assert.equal((error as Error).message, "Verification email retrieval (polling) failed (Error)");
      return assertSafeError(error, "connection error event");
    });
    assert.match(output(), /⚠️ IMAP connection error \(Error\)\.$/m);
    assert.equal(lastImapClient?.closeCalls, 1, "the dropped connection was not closed");
    assertSafeText(output(), "connection error event output");
  });

  it("reports a connection error event at the stage it happened, before polling", async () => {
    imapScript = { deliverOnPoll: Number.MAX_SAFE_INTEGER, errorEventOnLock: true };
    const output = captureConsole();
    await assert.rejects(emailHelper.getVerificationCodeFromEmail(MARKERS.recipient, 30), (error: unknown) => {
      assert.equal((error as Error).message, "Verification email retrieval (mailbox selection) failed (Error)");
      return assertSafeError(error, "connection error event during mailbox selection");
    });
    assert.equal(lastImapClient?.noopCalls, 0, "polled a dropped connection");
    assertSafeText(output(), "mailbox selection error event output");
  });

  it("reports a silently dropped connection at the stage it happened, not at sign-out", async () => {
    imapScript = { deliverOnPoll: Number.MAX_SAFE_INTEGER, silentCloseOnNoop: 1 };
    const output = captureConsole();
    await assert.rejects(emailHelper.getVerificationCodeFromEmail(MARKERS.recipient, 30), (error: unknown) => {
      assert.match(
        (error as Error).message,
        /^Verification email retrieval \(polling\) failed \(Error: NoConnection at support\/helpers\/email-helper\.ts:\d+\)$/
      );
      return assertSafeError(error, "silent connection drop");
    });
    assert.equal(lastImapClient?.logoutCalls, 1, "sign-out was not attempted");
    assertSafeText(output(), "silent connection drop output");
  });

  it("fails when the connection errors during sign-out after the code was found", async () => {
    for (const outcome of ["resolve", "reject"] as const) {
      imapScript = { deliverOnPoll: 1, errorEventOnLogout: outcome };
      const output = captureConsole();
      await assert.rejects(emailHelper.getVerificationCodeFromEmail(MARKERS.recipient, 30), (error: unknown) => {
        assert.match(
          (error as Error).message,
          /^Verification email retrieval \(sign-out\) failed \(Error at support\/helpers\/email-helper\.ts:\d+\)$/,
          outcome
        );
        return assertSafeError(error, `sign-out connection error event (${outcome})`);
      });
      assert.match(output(), /⚠️ IMAP connection error \(Error at support\/helpers\/email-helper\.ts:\d+\)\.$/m);
      assertSafeText(output(), `sign-out connection error output (${outcome})`);
      mock.restoreAll();
    }
  });

  it("never lets a cleanup failure replace the failure being reported", async () => {
    // Created here, outside the harness, so it carries no throw site.
    const lost = Object.assign(new Error(RAW_ERROR_TEXT), { code: "NoConnection" });
    const cases: Array<[string, ImapScript, number, string]> = [
      [
        "missing email, then a failed sign-out",
        { deliverOnPoll: Number.MAX_SAFE_INTEGER, logoutError: rawError() },
        0,
        "Verification email not received within 0 seconds.",
      ],
      [
        "missing email, then an error event during sign-out that resolves",
        { deliverOnPoll: Number.MAX_SAFE_INTEGER, errorEventOnLogout: "resolve" },
        0,
        "Verification email not received within 0 seconds.",
      ],
      [
        "missing email, then an error event during sign-out that rejects",
        { deliverOnPoll: Number.MAX_SAFE_INTEGER, errorEventOnLogout: "reject" },
        0,
        "Verification email not received within 0 seconds.",
      ],
      [
        "fetch failure, then an error event during sign-out that resolves",
        { deliverOnPoll: 1, fetchError: rawError(), errorEventOnLogout: "resolve" },
        30,
        "Verification email retrieval (polling) failed (Error)",
      ],
      [
        "fetch failure, then an error event during sign-out that rejects",
        { deliverOnPoll: 1, fetchError: rawError(), errorEventOnLogout: "reject" },
        30,
        "Verification email retrieval (polling) failed (Error)",
      ],
      [
        "lost-connection fetch failure, then an error event during sign-out",
        { deliverOnPoll: 1, fetchError: lost, errorEventOnLogout: "resolve" },
        30,
        "Verification email retrieval (polling) failed (Error: NoConnection)",
      ],
    ];
    for (const [name, script, timeoutSeconds, expected] of cases) {
      imapScript = script;
      const output = captureConsole();
      await assert.rejects(emailHelper.getVerificationCodeFromEmail(MARKERS.recipient, timeoutSeconds), (error: unknown) => {
        assert.equal((error as Error).message, expected, name);
        return assertSafeError(error, name);
      });
      assert.equal(lastImapClient?.logoutCalls, 1, `${name}: sign-out was not attempted`);
      assertSafeText(output(), `${name} output`);
      mock.restoreAll();
    }
  });

  it("closes the connection when connecting fails", async () => {
    imapScript = { deliverOnPoll: 1, connectError: rawError() };
    const output = captureConsole();
    await assert.rejects(emailHelper.getVerificationCodeFromEmail(MARKERS.recipient, 30), (error: unknown) =>
      assertSafeError(error, "connection failure")
    );
    assert.equal(lastImapClient?.closeCalls, 1, "the failed connection was not closed");
    assert.equal(lastImapClient?.logoutCalls, 0, "sign-out was attempted without a connection");
    assertSafeText(output(), "connection failure output");
  });

  it("fails on a connection error event in the poll that found the code", async () => {
    imapScript = { deliverOnPoll: 1, errorEventOnFetchOne: true };
    const output = captureConsole();
    await assert.rejects(emailHelper.getVerificationCodeFromEmail(MARKERS.recipient, 30), (error: unknown) => {
      assert.equal((error as Error).message, "Verification email retrieval (polling) failed (Error)");
      return assertSafeError(error, "connection error event with the code");
    });
    // Best-effort sign-out, not the strict one: the dropped connection is closed.
    assert.equal(lastImapClient?.logoutCalls, 1, "sign-out was not attempted");
    assert.equal(lastImapClient?.closeCalls, 1, "the dropped connection was not closed");
    assertSafeText(output(), "connection error event with the code output");
  });

  it("keeps a failure of its own over an earlier connection error event, unless it only reports the lost connection", async () => {
    // Created here, outside the harness, so neither carries a throw site; their codes tell them apart.
    const throttled = Object.assign(new Error(RAW_ERROR_TEXT), { code: "ETHROTTLE" });
    const lost = Object.assign(new Error(RAW_ERROR_TEXT), { code: "NoConnection" });
    const closed = Object.assign(new Error(RAW_ERROR_TEXT), { code: "EConnectionClosed" });
    const cases: Array<[string, unknown, string]> = [
      ["independent failure", throttled, "Verification email retrieval (polling) failed (Error: ETHROTTLE)"],
      ["lost-connection failure", lost, "Verification email retrieval (polling) failed (Error)"],
      ["closed-connection failure", closed, "Verification email retrieval (polling) failed (Error)"],
    ];
    for (const [name, fetchOneError, expected] of cases) {
      imapScript = { deliverOnPoll: 1, errorEventOnFetchOne: true, fetchOneError };
      const output = captureConsole();
      await assert.rejects(emailHelper.getVerificationCodeFromEmail(MARKERS.recipient, 30), (error: unknown) => {
        assert.equal((error as Error).message, expected, name);
        return assertSafeError(error, name);
      });
      assert.equal(lastImapClient?.closeCalls, 1, `${name}: the dropped connection was not closed`);
      assertSafeText(output(), `${name} output`);
    }
  });

  it("closes a best-effort sign-out that never finishes, reporting the failure", async () => {
    const cases: Array<[string, ImapScript, number, string]> = [
      ["fetch failure", { deliverOnPoll: 1, logoutHangs: true, fetchError: rawError() }, 30, "Verification email retrieval (polling) failed (Error)"],
      ["missing email", { deliverOnPoll: Number.MAX_SAFE_INTEGER, logoutHangs: true }, 0, "Verification email not received within 0 seconds."],
    ];
    for (const [name, script, timeoutSeconds, expected] of cases) {
      await withMockedTimeouts(async (unhandled) => {
        imapScript = script;
        const output = captureConsole();
        let settled = false;
        const retrieval = emailHelper.getVerificationCodeFromEmail(MARKERS.recipient, timeoutSeconds);
        retrieval.then(
          () => {
            settled = true;
          },
          () => {
            settled = true;
          }
        );
        await settleUntil(() => lastImapClient?.logoutCalls === 1, `${name}: sign-out started`);
        mock.timers.tick(DOCUMENTED_SIGN_OUT_DEADLINE_MS - 1);
        for (let turn = 0; turn < 10; turn += 1) {
          await new Promise((resolve) => setImmediate(resolve));
        }
        assert.equal(settled, false, `${name}: settled before the deadline`);
        assert.equal(lastImapClient?.closeCalls, 0, `${name}: closed before the deadline`);
        mock.timers.tick(1);
        await settleUntil(() => settled, `${name}: settled after the deadline`);
        await assert.rejects(retrieval, (error: unknown) => {
          assert.equal((error as Error).message, expected, name);
          return assertSafeError(error, `${name}: best-effort sign-out deadline`);
        });
        assert.equal(lastImapClient?.closeCalls, 1, `${name}: the hung connection was not closed exactly once`);
        assert.deepEqual(unhandled, [], `${name}: the late LOGOUT failure was unhandled`);
        assertSafeText(output(), `${name}: best-effort sign-out deadline output`);
        mock.restoreAll();
      });
    }
  });

  it("waits for sign-out after the code was found with no deadline of its own, as before", async () => {
    await withMockedTimeouts(async (unhandled) => {
      // A slow server that answers after the cleanup deadline still passes, as it did before.
      imapScript = { deliverOnPoll: 1, logoutAnswersAfterMs: SLOW_SIGN_OUT_MS };
      const output = captureConsole();
      let settled = false;
      const retrieval = emailHelper.getVerificationCodeFromEmail(MARKERS.recipient, 30);
      retrieval.then(
        () => {
          settled = true;
        },
        () => {
          settled = true;
        }
      );
      await settleUntil(() => lastImapClient?.logoutCalls === 1, "slow sign-out started");
      mock.timers.tick(SLOW_SIGN_OUT_MS - 1);
      for (let turn = 0; turn < 10; turn += 1) {
        await new Promise((resolve) => setImmediate(resolve));
      }
      assert.equal(settled, false, "settled before the slow sign-out answered");
      mock.timers.tick(1);
      assert.equal(await retrieval, MARKERS.code);
      assert.equal(lastImapClient?.closeCalls, 0, "the slow sign-out was cut off");
      assert.deepEqual(unhandled, []);
      assertSafeText(output(), "slow sign-out output");
      mock.restoreAll();
    });

    await withMockedTimeouts(async (unhandled) => {
      // A sign-out that never answers is left to the step timeout, as before; the helper never closes it.
      imapScript = { deliverOnPoll: 1, logoutHangs: true };
      const output = captureConsole();
      let settled = false;
      const retrieval = emailHelper.getVerificationCodeFromEmail(MARKERS.recipient, 30);
      retrieval.then(
        () => {
          settled = true;
        },
        () => {
          settled = true;
        }
      );
      await settleUntil(() => lastImapClient?.logoutCalls === 1, "hung sign-out started");
      mock.timers.tick(LONG_AFTER_ANY_DEADLINE_MS);
      for (let turn = 0; turn < 10; turn += 1) {
        await new Promise((resolve) => setImmediate(resolve));
      }
      assert.equal(settled, false, "the helper gave up on sign-out by itself");
      assert.equal(lastImapClient?.closeCalls, 0, "the helper closed the connection during sign-out");
      // This fake is stricter than ImapFlow 1.3 (see logoutHangs) and rejects the pending LOGOUT on
      // close; that rejection still fails the step under its own stage, and is handled.
      lastImapClient?.close();
      await assert.rejects(retrieval, (error: unknown) => {
        assert.match((error as Error).message, /^Verification email retrieval \(sign-out\) failed \(Error: NoConnection\)$/);
        return assertSafeError(error, "hung sign-out after the code was found");
      });
      assert.deepEqual(unhandled, []);
      assertSafeText(output(), "hung sign-out output");
      mock.restoreAll();
    });
  });

  it("returns the code when sign-out answers or is refused, without closing the connection later", async () => {
    const scripts: ImapScript[] = [{ deliverOnPoll: 1 }, { deliverOnPoll: 1, logoutRefused: true }];
    for (const script of scripts) {
      await withMockedTimeouts(async (unhandled) => {
        imapScript = script;
        const output = captureConsole();
        // A server that refuses LOGOUT resolves it as false and closes; the code still counts.
        assert.equal(await emailHelper.getVerificationCodeFromEmail(MARKERS.recipient, 30), MARKERS.code);
        mock.timers.tick(LONG_AFTER_ANY_DEADLINE_MS);
        // Let any close queued by a timer's promise continuation run before checking.
        await new Promise((resolve) => setImmediate(resolve));
        assert.equal(lastImapClient?.closeCalls, 0, "the connection was closed after sign-out finished");
        assert.deepEqual(unhandled, []);
        assertSafeText(output(), "sign-out answered output");
        mock.restoreAll();
      });
    }
  });

  it("does not close the connection after a best-effort sign-out that answers", async () => {
    const cases: Array<[string, ImapScript, number, string]> = [
      ["missing email", { deliverOnPoll: Number.MAX_SAFE_INTEGER }, 0, "Verification email not received within 0 seconds."],
      ["fetch failure", { deliverOnPoll: 1, fetchError: rawError() }, 30, "Verification email retrieval (polling) failed (Error)"],
    ];
    for (const [name, script, timeoutSeconds, expected] of cases) {
      await withMockedTimeouts(async (unhandled) => {
        imapScript = script;
        const output = captureConsole();
        await assert.rejects(emailHelper.getVerificationCodeFromEmail(MARKERS.recipient, timeoutSeconds), (error: unknown) => {
          assert.equal((error as Error).message, expected, name);
          return assertSafeError(error, `${name}: best-effort sign-out answered`);
        });
        assert.equal(lastImapClient?.logoutCalls, 1, `${name}: sign-out was not attempted`);
        mock.timers.tick(LONG_AFTER_ANY_DEADLINE_MS);
        // Let any close queued by a timer's promise continuation run before checking.
        await new Promise((resolve) => setImmediate(resolve));
        assert.equal(lastImapClient?.closeCalls, 0, `${name}: the connection was closed after sign-out finished`);
        assert.deepEqual(unhandled, [], name);
        assertSafeText(output(), `${name}: best-effort sign-out answered output`);
        mock.restoreAll();
      });
    }
  });

  it("leaves no timer pending after a best-effort sign-out that answers or fails", async () => {
    // Real timers: a sign-out deadline left pending would hold the process open after a failure. The
    // count covers the whole process, so nothing between the two counts may wait on the event loop:
    // the fake answers in promise callbacks only, and a 0-second wait skips the poll sleep.
    assert.equal(globalThis.setTimeout, REAL_SET_TIMEOUT, "setTimeout is still mocked");
    const pendingTimeouts = (): number =>
      process.getActiveResourcesInfo().filter((resource) => resource === "Timeout").length;
    const cases: Array<[string, ImapScript, number]> = [
      ["sign-out answers", { deliverOnPoll: Number.MAX_SAFE_INTEGER }, 0],
      ["sign-out fails", { deliverOnPoll: Number.MAX_SAFE_INTEGER, logoutError: rawError() }, 1],
    ];
    for (const [name, script, expectedCloses] of cases) {
      imapScript = script;
      const output = captureConsole();
      const before = pendingTimeouts();
      await assert.rejects(emailHelper.getVerificationCodeFromEmail(MARKERS.recipient, 0), (error: unknown) => {
        assert.equal((error as Error).message, "Verification email not received within 0 seconds.", name);
        return assertSafeError(error, `${name}: best-effort sign-out timers`);
      });
      assert.equal(lastImapClient?.logoutCalls, 1, `${name}: sign-out was not attempted`);
      assert.equal(lastImapClient?.closeCalls, expectedCloses, `${name}: closed the wrong number of times`);
      assert.equal(pendingTimeouts(), before, `${name}: a sign-out timer was left pending`);
      assertSafeText(output(), `${name}: best-effort sign-out timers output`);
      mock.restoreAll();
    }
  });

  it("reports missing mailbox settings without the settings", async () => {
    const imap: { host?: string } = configStub.config.imap;
    const savedHost = imap.host;
    try {
      imap.host = undefined;
      await assert.rejects(emailHelper.getVerificationCodeFromEmail(MARKERS.recipient, 30), (error: unknown) => {
        assert.equal(
          (error as Error).message,
          "IMAP settings not configured. Set IMAP_HOST, IMAP_PORT, IMAP_USERNAME, IMAP_PASSWORD in .env"
        );
        return assertSafeError(error, "missing mailbox settings");
      });
      const page = new FakePage({ url: SIGN_IN_URL, shown: [SELECTORS.verificationCode] });
      await assert.rejects(
        runStep("I retrieve and enter the email verification code", createWorld(page, { TestUserEmail: MARKERS.recipient })),
        (error: unknown) => {
          assert.equal(
            (error as Error).message,
            "IMAP not configured. Set IMAP_HOST, IMAP_PORT, IMAP_USERNAME, IMAP_PASSWORD in .env"
          );
          return assertSafeError(error, "missing mailbox settings in the signup step");
        }
      );
    } finally {
      imap.host = savedHost;
    }
  });
});

describe("signup steps", () => {
  const CODE_STEP = "I retrieve and enter the email verification code";

  it("enters the code and submits it without printing it", async () => {
    imapScript = { deliverOnPoll: 1 };
    const page = new FakePage({ url: SIGN_IN_URL, shown: [SELECTORS.verificationCode, SELECTORS.verifyButton] });
    const output = captureConsole();
    await runStep(CODE_STEP, createWorld(page, { TestUserEmail: MARKERS.recipient }));
    assert.deepEqual(page.fills, [{ selector: SELECTORS.verificationCode, value: MARKERS.code }]);
    assert.deepEqual(page.clicks, [SELECTORS.verifyButton]);
    assertSafeText(output(), "verification code success output");
  });

  it("fails on a mailbox error without printing the recipient or raw error", async () => {
    imapScript = { deliverOnPoll: 1, connectError: rawError() };
    const page = new FakePage({ url: SIGN_IN_URL, shown: [SELECTORS.verificationCode] });
    const output = captureConsole();
    await assert.rejects(runStep(CODE_STEP, createWorld(page, { TestUserEmail: MARKERS.recipient })), (error: unknown) => {
      assert.equal((error as Error).message, "Verification email retrieval (connection) failed (Error)");
      return assertSafeError(error, "verification code mailbox failure");
    });
    assertSafeText(output(), "verification code mailbox failure output");
  });

  it("fails on a code entry error without the code", async () => {
    imapScript = { deliverOnPoll: 1 };
    const page = new FakePage({ url: SIGN_IN_URL, shown: [SELECTORS.verificationCode], fillError: rawError() });
    const output = captureConsole();
    await assert.rejects(runStep(CODE_STEP, createWorld(page, { TestUserEmail: MARKERS.recipient })), (error: unknown) => {
      assert.equal((error as Error).message, "Entering the verification code failed (Error)");
      return assertSafeError(error, "verification code entry failure");
    });
    assertSafeText(output(), "verification code entry failure output");
  });

  it("fails on a code submission error without the raw error", async () => {
    imapScript = { deliverOnPoll: 1 };
    const page = new FakePage({
      url: SIGN_IN_URL,
      shown: [SELECTORS.verificationCode, SELECTORS.verifyButton],
      clickError: rawError(),
    });
    const output = captureConsole();
    await assert.rejects(runStep(CODE_STEP, createWorld(page, { TestUserEmail: MARKERS.recipient })), (error: unknown) => {
      assert.equal((error as Error).message, "Submitting the verification code failed (Error)");
      return assertSafeError(error, "verification code submission failure");
    });
    assert.deepEqual(page.fills, [{ selector: SELECTORS.verificationCode, value: MARKERS.code }]);
    assertSafeText(output(), "verification code submission failure output");
  });

  it("fails sign-in page clicks and profile entry without raw errors or typed values", async () => {
    const cases: Array<[string, unknown[], string, Partial<PageSetup>, string]> = [
      ["I click the {string} link on Entra page", ["Create one"], SELECTORS.signupLink, { clickError: rawError() }, "Opening the signup link failed (Error)"],
      ["I click the {string} button on Entra page", ["Next"], SELECTORS.nextButton, { clickError: rawError() }, "Clicking the 'Next' button failed (Error)"],
      [
        "I enter {string} in the {string} field on Entra page",
        [MARKERS.profileValue, "Given Name"],
        SELECTORS.givenName,
        { fillError: rawError() },
        "Entering the 'Given Name' field failed (Error)",
      ],
      ["I click the {string} button", ["Sign In"], sharedButtonSelector("Sign In"), { clickError: rawError() }, "Clicking the 'Sign In' button failed (Error)"],
    ];
    for (const [pattern, args, selector, failure, expected] of cases) {
      const page = new FakePage({ url: SIGN_IN_URL, shown: [selector], ...failure });
      const output = captureConsole();
      await assert.rejects(runStep(pattern, createWorld(page), ...args), (error: unknown) => {
        assert.equal((error as Error).message, expected);
        return assertSafeError(error, pattern);
      });
      assertSafeText(output(), `${pattern} output`);
      mock.restoreAll();
    }
  });

  it("still clicks and enters profile values on success, printing none of them", async () => {
    const cases: Array<[string, unknown[], string]> = [
      ["I click the {string} link on Entra page", ["Create one"], SELECTORS.signupLink],
      ["I click the {string} button on Entra page", ["Next"], SELECTORS.nextButton],
      ["I enter {string} in the {string} field on Entra page", [MARKERS.profileValue, "Given Name"], SELECTORS.givenName],
      ["I click the {string} button", ["Sign In"], sharedButtonSelector("Sign In")],
    ];
    for (const [pattern, args, selector] of cases) {
      const output = captureConsole();
      const page = new FakePage({ url: SIGN_IN_URL, shown: [selector] });
      await runStep(pattern, createWorld(page), ...args);
      assert.deepEqual([...page.clicks, ...page.fills.map((fill) => fill.selector)], [selector], pattern);
      assertSafeText(output(), `${pattern} success output`);
      mock.restoreAll();
    }
  });

  it("enters the generated signup email and fails safely when entry fails", async () => {
    const output = captureConsole();
    const page = new FakePage({ url: SIGN_IN_URL, shown: [SELECTORS.signupEmail] });
    const world = createWorld(page);
    await runStep("I enter a unique test email address", world);
    assert.equal(page.fills.length, 1);
    assert.equal(page.fills[0].value, world.get<string>("TestUserEmail"));

    const failing = new FakePage({ url: SIGN_IN_URL, shown: [SELECTORS.signupEmail], fillError: rawError() });
    const failingWorld = createWorld(failing);
    await assert.rejects(runStep("I enter a unique test email address", failingWorld), (error: unknown) => {
      assert.equal((error as Error).message, "Entering the signup email failed (Error)");
      return assertSafeError(error, "signup email entry failure", [failingWorld.get<string>("TestUserEmail")]);
    });
    assertSafeText(output(), "signup email output", {
      runtimeValues: [world.get<string>("TestUserEmail"), failingWorld.get<string>("TestUserEmail")],
    });
  });

  it("enters the password and username, and fails either without the value", async () => {
    const cases: Array<[string, string, Record<string, unknown>, string, string]> = [
      ["I enter a new password", SELECTORS.newPassword, { TestUserPassword: MARKERS.password }, MARKERS.password, "Entering the new password"],
      ["I enter a unique username", SELECTORS.username, { UsernameGuid: MARKERS.usernameGuid }, `testuser_${MARKERS.usernameGuid}`, "Entering the username"],
    ];
    for (const [pattern, selector, state, value, stage] of cases) {
      const output = captureConsole();
      const page = new FakePage({ url: SIGN_IN_URL, shown: [selector] });
      await runStep(pattern, createWorld(page, state));
      assert.deepEqual(page.fills, [{ selector, value }], pattern);

      const failing = new FakePage({ url: SIGN_IN_URL, shown: [selector], fillError: rawError() });
      await assert.rejects(runStep(pattern, createWorld(failing, state)), (error: unknown) => {
        assert.equal((error as Error).message, `${stage} failed (Error)`);
        return assertSafeError(error, pattern);
      });
      assertSafeText(output(), `${pattern} output`);
      mock.restoreAll();
    }
  });

  it("reports missing sign-in page controls by page kind only", async () => {
    const cases: Array<[string, unknown[], RegExp]> = [
      ["I click the {string} link on Entra page", ["Create one"], /^Could not find signup link \(sign-in provider page\)\.$/],
      [
        "I click the {string} button on Entra page",
        ["Next"],
        /^Could not find 'Next' button \(sign-in provider page\)\. Selectors tried: [^\n]+$/,
      ],
      [
        "I enter {string} in the {string} field on Entra page",
        ["Synthetic", "Given Name"],
        /^Could not find 'Given Name' field \(sign-in provider page\)\.$/,
      ],
      ["I should see the password creation form", [], /^Password creation form not found \(sign-in provider page\)\.$/],
      ["I should see the permissions consent screen", [], /^Consent screen not found \(sign-in provider page\)\.$/],
    ];
    for (const [pattern, args, expected] of cases) {
      const page = new FakePage({ url: SIGN_IN_URL });
      const output = captureConsole();
      await assert.rejects(runStep(pattern, createWorld(page), ...args), (error: unknown) => {
        assert.match((error as Error).message, expected);
        return assertSafeError(error, pattern);
      });
      assertSafeText(output(), `${pattern} output`);
      mock.restoreAll();
    }
  });

  it("checks cleanup tracking without printing the address", async () => {
    const output = captureConsole();
    const tracked = createWorld(new FakePage({ url: SIGN_IN_URL, shown: [SELECTORS.signupEmail] }));
    await runStep("I enter a unique test email address", tracked);
    await runStep("the test user should be marked for cleanup", tracked);

    await assert.rejects(
      runStep("the test user should be marked for cleanup", createWorld(new FakePage({ url: APP_URL }), { TestUserEmail: MARKERS.recipient })),
      (error: unknown) => {
        assert.equal((error as Error).message, "The generated signup user was not recorded for cleanup.");
        return assertSafeError(error, "cleanup tracking failure", [tracked.get<string>("TestUserEmail")]);
      }
    );
    assertSafeText(output(), "cleanup tracking output", { runtimeValues: [tracked.get<string>("TestUserEmail")] });
  });
});

describe("app return after sign-in", () => {
  const REDIRECT_STEP = "I should be redirected back to the RAJ Financial app";
  const SIGN_IN_STEP = "I sign in with test {string} credentials";

  it("still accepts the app and reports a timeout by page kind", async () => {
    const output = captureConsole();
    await runStep(REDIRECT_STEP, createWorld(new FakePage({ url: APP_URL })));

    await assert.rejects(runStep(REDIRECT_STEP, createWorld(new FakePage({ url: SIGN_IN_URL }))), (error: unknown) => {
      assert.equal((error as Error).message, "Timeout waiting for redirect to app (sign-in provider page).");
      return assertSafeError(error, "app redirect timeout");
    });
    assertSafeText(output(), "app redirect output");
  });

  it("signs in with the role's account and password and logs only stages", async () => {
    const page = signInPage();
    const output = captureConsole();
    await runStep(SIGN_IN_STEP, createWorld(page), "Client");
    assert.deepEqual(
      page.fills.map((fill) => fill.selector),
      [SELECTORS.signInUsername, SELECTORS.signInPassword]
    );
    assert.match(page.fills[0].value, /@/);
    assert.equal(page.fills[1].value, MARKERS.password);
    assert.deepEqual(page.urlWaitTimeouts, [30000, 15000]);
    assert.match(output(), /Sign-in stage: email entry[\s\S]*Sign-in stage: password entry[\s\S]*Sign-in stage: submission/);
    assertSafeText(output(), "sign-in success output", { runtimeValues: page.fills.map((fill) => fill.value) });
  });

  it("signs each role in with its own account", async () => {
    const client = signInPage();
    const administrator = signInPage();
    const output = captureConsole();
    await runStep(SIGN_IN_STEP, createWorld(client), "Client");
    await withSyntheticPasswordVariable("TEST_ADMINISTRATOR_PASSWORD", async () => {
      await runStep(SIGN_IN_STEP, createWorld(administrator), "Administrator");
    });
    assert.ok(client.fills[0].value !== administrator.fills[0].value, "both roles signed in with the same account");
    assertSafeText(output(), "per-role sign-in output", {
      runtimeValues: [client.fills[0].value, administrator.fills[0].value],
    });
  });

  it("fails the app-return check without the sign-in URL, with a safe warning", async () => {
    const page = signInPage({ urlWaits: [SIGN_IN_URL, SIGN_IN_URL] });
    const output = captureConsole();
    await assert.rejects(runStep(SIGN_IN_STEP, createWorld(page), "Client"), (error: unknown) => {
      assert.match((error as Error).message, /^Waiting for the return to the app failed \(TimeoutError at step-definitions\/authentication\.steps\.ts:\d+\)$/);
      return assertSafeError(error, "app-return failure", page.fills.map((fill) => fill.value));
    });
    assert.match(output(), /Login redirect did not complete within 30s; continuing\./);
    assertSafeText(output(), "app-return failure output", { runtimeValues: page.fills.map((fill) => fill.value) });
  });

  it("does not accept a return to another origin", async () => {
    const page = signInPage({ urlWaits: [APP_URL, OTHER_URL] });
    const output = captureConsole();
    await assert.rejects(runStep(SIGN_IN_STEP, createWorld(page), "Client"), (error: unknown) => {
      assert.match((error as Error).message, /^Waiting for the return to the app failed \(TimeoutError/);
      return assertSafeError(error, "foreign return failure", page.fills.map((fill) => fill.value));
    });
    assertSafeText(output(), "foreign return output", { runtimeValues: page.fills.map((fill) => fill.value) });
  });
});

describe("sign-in step boundaries", () => {
  const AUTHENTICATION_STEPS = String.raw`step-definitions/authentication\.steps\.ts`;
  const NAVIGATION_STEPS = String.raw`step-definitions/navigation\.steps\.ts`;

  it("fails each sign-in step on a raw page error with its own stage only", async () => {
    mock.method(fs, "existsSync", () => false);
    const signInShown = [SELECTORS.navigationSignIn, SELECTORS.signInUsername, SELECTORS.signInPasswordProbe, SELECTORS.signInPassword];
    const cases: Array<[string, unknown[], PageSetup, Record<string, unknown>, string]> = [
      ["I should see the email verification code input", [], { url: SIGN_IN_URL, contentError: rawError() }, {}, "Checking for the verification code input"],
      ["I should be redirected back to the RAJ Financial app", [], { url: APP_URL, waitForLoadStateError: rawError() }, {}, "Checking the return to the app"],
      ["I should see the client dashboard", [], { url: APP_URL, waitForLoadStateError: rawError() }, {}, "Checking the client dashboard"],
      ["I should see the client dashboard", [], { url: SIGN_IN_URL, contentError: rawError() }, {}, "Checking the client dashboard"],
      [
        "I should see my username next to the logout button",
        [],
        { url: APP_URL, contentError: rawError() },
        { TestUsername: `testuser_${MARKERS.usernameGuid}` },
        "Checking the signed-in username",
      ],
      [
        "I sign in with test {string} credentials",
        ["Client"],
        { url: SIGN_IN_URL, shown: signInShown, urlWaits: [APP_URL, APP_URL], waitForLoadStateError: rawError() },
        {},
        "Signing in as 'Client'",
      ],
      ["I should be logged out", [], { url: APP_URL, evaluateError: rawError() }, {}, "Checking the sign-out"],
      ["I should be on the home page", [], { url: APP_URL, waitForLoadStateError: rawError() }, {}, "Checking the home page"],
      ["I should see an {string} message or be redirected", ["Access Denied"], { url: APP_URL, contentError: rawError() }, {}, "Checking for the 'Access Denied' message"],
      [
        "I am logged in as a {string}",
        ["Client"],
        { url: APP_URL, shown: signInShown, urlWaits: [SIGN_IN_URL, APP_URL], waitForLoadStateError: rawError() },
        {},
        "Signing in as 'Client'",
      ],
      ["I am not logged in", [], { url: APP_URL, evaluateError: rawError() }, {}, "Clearing the sign-in state"],
      // Shared steps that Authentication.feature runs.
      ["I should be redirected to the login page", [], { url: APP_URL, contentError: rawError() }, {}, "Checking the redirect to sign-in"],
      ["I should see the {string} section", ["My Account"], { url: APP_URL, waitForLoadStateError: rawError() }, {}, "Checking the 'My Account' section is shown"],
      ["I navigate to {string}", ["/portfolio"], { url: APP_URL, waitForLoadStateError: rawError() }, {}, "Opening the '/portfolio' page"],
      ["I navigate to {string}", ["/portfolio"], { url: APP_URL, waitForTimeoutError: rawError() }, {}, "Opening the '/portfolio' page"],
      [
        "I click the {string} button",
        ["Sign In"],
        { url: APP_URL, shown: [sharedButtonSelector("Sign In")], waitForTimeoutError: rawError() },
        {},
        "Clicking the 'Sign In' button",
      ],
      ["I am on the home page", [], { url: APP_URL, waitForTimeoutError: rawError() }, {}, "Waiting for the app to render"],
      // Page reads in other shared and admin checks.
      ["the page title should contain {string}", ["RAJ Financial"], { url: APP_URL, titleError: rawError() }, {}, "Checking the page title"],
      [
        "I should not see the {string} section",
        ["Administration"],
        { url: APP_URL, contentError: rawError() },
        {},
        "Checking the 'Administration' section is not shown",
      ],
      ["I should not see an access denied message", [], { url: APP_URL, contentError: rawError() }, {}, "Checking no access denied message is shown"],
      ["I should see an access denied message", [], { url: APP_URL, contentError: rawError() }, {}, "Checking an access denied message is shown"],
    ];
    for (const [pattern, args, setup, state, stage] of cases) {
      const output = captureConsole();
      const page = new FakePage(setup);
      const world = createWorld(page, state);
      await assert.rejects(runStep(pattern, world, ...args), (error: unknown) => {
        assert.equal((error as Error).message, `${stage} failed (Error)`, pattern);
        return assertSafeError(error, pattern, [
          ...page.fills.map((fill) => fill.value),
          (world.state.LoggedInEmail as string | undefined) ?? MARKERS.account,
        ]);
      });
      assertSafeText(output(), `${pattern} output`, { runtimeValues: page.fills.map((fill) => fill.value) });
      mock.restoreAll();
      mock.method(fs, "existsSync", () => false);
    }
  });

  it("fails a sign-in check with its stage and harness line, without Playwright's values", async () => {
    const cases: Array<[string, unknown[], string, string]> = [
      ["I should see the client dashboard", [], "Checking the client dashboard", AUTHENTICATION_STEPS],
      ["I should be on the home page", [], "Checking the home page", AUTHENTICATION_STEPS],
      ["I should see the email verification code input", [], "Checking for the verification code input", AUTHENTICATION_STEPS],
    ];
    const output = captureConsole();
    for (const [pattern, args, stage, site] of cases) {
      // A sign-in page without the expected controls or text.
      const page = new FakePage({ url: SIGN_IN_URL, content: `<html><body>${MARKERS.body} ${MARKERS.account}</body></html>` });
      await assert.rejects(runStep(pattern, createWorld(page), ...args), (error: unknown) => {
        assert.match(
          (error as Error).message,
          new RegExp(`^${escapeForPattern(stage)} failed \\(Error at ${site}:\\d+\\)$`),
          pattern
        );
        return assertSafeError(error, pattern);
      });
    }
    assertSafeText(output(), "sign-in check output");
  });

  it("checks the redirect to sign-in with a fixed message by page kind", async () => {
    const REDIRECT_STEP = "I should be redirected to the login page";
    const output = captureConsole();
    await runStep(REDIRECT_STEP, createWorld(new FakePage({ url: SIGN_IN_URL })));
    // An app page without the sign-in controls or text.
    const appPage = new FakePage({ url: APP_URL, content: `<html><body>${MARKERS.body} ${MARKERS.account}</body></html>` });
    await assert.rejects(runStep(REDIRECT_STEP, createWorld(appPage)), (error: unknown) => {
      assert.equal((error as Error).message, "Expected a sign-in page (app page).");
      return assertSafeError(error, "redirect check");
    });
    assertSafeText(output(), "redirect check output");
  });
});

describe("Entra sign-in helper", () => {
  it("enters the given account and password, printing neither", async () => {
    const page = signInPage();
    const output = captureConsole();
    await entraAuth.handleEntraLogin(page as unknown as Page, MARKERS.account, MARKERS.password);
    assert.deepEqual(page.fills, [
      { selector: SELECTORS.signInUsername, value: MARKERS.account },
      { selector: SELECTORS.signInPassword, value: MARKERS.password },
    ]);
    assertSafeText(output(), "sign-in helper output");
  });

  it("selects the matching account tile without printing it", async () => {
    const page = signInPage({ content: ACCOUNT_PICKER_HTML, shown: [SELECTORS.accountTile, SELECTORS.signInPassword] });
    const output = captureConsole();
    await entraAuth.handleEntraLogin(page as unknown as Page, MARKERS.account, MARKERS.password);
    assert.deepEqual(page.clicks[0], SELECTORS.accountTile);
    assert.deepEqual(page.fills, [{ selector: SELECTORS.signInPassword, value: MARKERS.password }]);
    assertSafeText(output(), "account picker output");
  });

  it("names the stage a failure happened in, without page, account or typed values", async () => {
    const cases: Array<[string, FakePage, string]> = [
      ["missing password field", signInPage({ shown: [SELECTORS.signInUsername] }), "Sign-in password field not found."],
      ["email entry failure", signInPage({ fillError: rawError() }), "Interactive sign-in (email entry) failed (Error)"],
      [
        "password entry failure after the account picker",
        signInPage({ content: ACCOUNT_PICKER_HTML, shown: [SELECTORS.accountTile, SELECTORS.signInPassword], fillError: rawError() }),
        "Interactive sign-in (password entry) failed (Error)",
      ],
      ["submission failure", signInPage({ clickError: rawError() }), "Interactive sign-in (submission) failed (Error)"],
      ["account selection failure", signInPage({ contentError: rawError() }), "Interactive sign-in (account selection) failed (Error)"],
    ];
    for (const [name, page, expected] of cases) {
      const output = captureConsole();
      await assert.rejects(
        entraAuth.handleEntraLogin(page as unknown as Page, MARKERS.account, MARKERS.password),
        (error: unknown) => {
          assert.equal((error as Error).message, expected, name);
          return assertSafeError(error, name);
        }
      );
      assertSafeText(output(), `${name} output`);
      mock.restoreAll();
    }
  });

  it("reports a sign-in page timeout without navigation URLs", async () => {
    const output = captureConsole();
    const page = new FakePage({ url: APP_URL, urlWaits: [OTHER_URL] });
    await assert.rejects(entraAuth.waitForEntraLoginPage(page as unknown as Page), (error: unknown) => {
      assert.match((error as Error).message, /^Waiting for the sign-in page failed \(TimeoutError/);
      return assertSafeError(error, "sign-in page timeout");
    });
    const reached = new FakePage({ url: APP_URL, urlWaits: [SIGN_IN_URL] });
    await entraAuth.waitForEntraLoginPage(reached as unknown as Page);
    assert.deepEqual([...page.urlWaitTimeouts, ...reached.urlWaitTimeouts], [30000, 30000]);
    assertSafeText(output(), "sign-in page wait output");
  });
});

describe("navigation sign-in", () => {
  const LOGIN_STEP = "I am logged in as a {string}";

  it("signs in interactively as the role's account without printing identities", async () => {
    mock.method(fs, "existsSync", () => false);
    const page = new FakePage({
      url: APP_URL,
      shown: [SELECTORS.navigationSignIn, SELECTORS.signInUsername, SELECTORS.signInPasswordProbe, SELECTORS.signInPassword],
      urlWaits: [SIGN_IN_URL, APP_URL],
    });
    const world = createWorld(page);
    const output = captureConsole();
    await runStep(LOGIN_STEP, world, "Client");
    assert.deepEqual(page.fills, [
      { selector: SELECTORS.signInUsername, value: world.get<string>("LoggedInEmail") },
      { selector: SELECTORS.signInPassword, value: MARKERS.password },
    ]);
    assertSafeText(output(), "navigation sign-in output", { runtimeValues: page.fills.map((fill) => fill.value) });
  });

  it("reports a missing Sign In button by page kind only", async () => {
    mock.method(fs, "existsSync", () => false);
    const world = createWorld(new FakePage({ url: APP_URL }));
    const output = captureConsole();
    await assert.rejects(runStep(LOGIN_STEP, world, "Client"), (error: unknown) => {
      assert.equal((error as Error).message, 'Sign In button not found (app page). Viewport: {"width":1280,"height":720}');
      return assertSafeError(error, "missing Sign In button", [world.get<string>("LoggedInEmail")]);
    });
    assertSafeText(output(), "missing Sign In button output", { runtimeValues: [world.get<string>("LoggedInEmail")] });
  });

  it("reports app navigation failures without the base URL", async () => {
    const cases: Array<[string, unknown[], Partial<PageSetup>, string]> = [
      [LOGIN_STEP, ["Client"], { gotoError: rawError() }, "Opening the app failed (Error)"],
      ["I am not logged in", [], { gotoError: rawError() }, "Opening the app failed (Error)"],
      ["I am not logged in", [], { reloadError: rawError() }, "Reloading the app failed (Error)"],
      ["I should be logged out", [], { url: SIGN_IN_URL, gotoError: rawError() }, "Opening the app after sign-out failed (Error)"],
      ["I should be logged out", [], { reloadError: rawError() }, "Reloading the app after sign-out failed (Error)"],
    ];
    for (const [pattern, args, setup, expected] of cases) {
      mock.method(fs, "existsSync", () => false);
      const output = captureConsole();
      const world = createWorld(new FakePage({ url: APP_URL, ...setup }));
      await assert.rejects(runStep(pattern, world, ...args), (error: unknown) => {
        assert.equal((error as Error).message, expected, pattern);
        return assertSafeError(error, pattern, [(world.state.LoggedInEmail as string | undefined) ?? MARKERS.account]);
      });
      assertSafeText(output(), `${pattern} output`);
      mock.restoreAll();
    }
  });

  it("reports an unknown role or missing password with fixed text", async () => {
    mock.method(fs, "existsSync", () => false);
    const output = captureConsole();
    const cases: Array<[string, string]> = [
      ["Auditor", "Unknown role: 'Auditor'. Valid: Client, Administrator"],
      [
        "Administrator",
        "Password not configured for role 'Administrator'. Set TEST_ADMINISTRATOR_PASSWORD in .env or environment.",
      ],
    ];
    for (const [role, expected] of cases) {
      const world = createWorld(new FakePage({ url: APP_URL }));
      await assert.rejects(runStep(LOGIN_STEP, world, role), (error: unknown) => {
        assert.equal((error as Error).message, expected, role);
        return assertSafeError(error, role, [(world.state.LoggedInEmail as string | undefined) ?? MARKERS.account]);
      });
    }
    assertSafeText(output(), "role setup output");
  });
});

describe("shared page steps", () => {
  const ON_PAGE_STEP = "I should be on the {string} page";
  const NAVIGATE_STEP = "I navigate to {string}";

  it("reports the wrong page by kind, not by URL", async () => {
    const output = captureConsole();
    await runStep(ON_PAGE_STEP, createWorld(new FakePage({ url: APP_URL })), "/dashboard");
    await assert.rejects(runStep(ON_PAGE_STEP, createWorld(new FakePage({ url: SIGN_IN_URL })), "/dashboard"), (error: unknown) => {
      assert.equal((error as Error).message, "Expected the '/dashboard' page (sign-in provider page).");
      return assertSafeError(error, "wrong page");
    });
    assertSafeText(output(), "page assertion output");
  });

  it("opens a page by path and reports a failed load without its URL", async () => {
    const output = captureConsole();
    const page = new FakePage({ url: APP_URL });
    await runStep(NAVIGATE_STEP, createWorld(page), "/dashboard");
    assert.equal(page.url(), `${APP_BASE_URL}/dashboard`);
    await assert.rejects(
      runStep(NAVIGATE_STEP, createWorld(new FakePage({ url: APP_URL, gotoError: rawError() })), "/dashboard"),
      (error: unknown) => {
        assert.equal((error as Error).message, "Opening the '/dashboard' page failed (Error)");
        return assertSafeError(error, "page load failure");
      }
    );
    assertSafeText(output(), "page load output");
  });

  it("names a route from a step without its query or fragment", async () => {
    const { describeRoute } = safeDiagnostics();
    assert.equal(describeRoute("/admin/dashboard"), "/admin/dashboard");
    assert.equal(describeRoute("  /dashboard  "), "/dashboard");
    for (const fullUrl of [
      `https://${PROVIDER_HOST}/${MARKERS.appPath}`,
      `//${PROVIDER_HOST}/${MARKERS.appPath}`,
      ` https://${PROVIDER_HOST}/${MARKERS.appPath}`,
      `\t//${PROVIDER_HOST}/${MARKERS.appPath}`,
      `\\\\${PROVIDER_HOST}\\${MARKERS.appPath}`,
      `/\\${PROVIDER_HOST}/${MARKERS.appPath}`,
      `/${MARKERS.appPath}/https://${PROVIDER_HOST}`,
    ]) {
      assert.equal(describeRoute(fullUrl), "a full URL", JSON.stringify(fullUrl));
    }
    const route = `/dashboard?${MARKERS.appQuery}=1#${MARKERS.appPath}`;
    const output = captureConsole();
    await assert.rejects(
      runStep(NAVIGATE_STEP, createWorld(new FakePage({ url: APP_URL, gotoError: rawError() })), route),
      (error: unknown) => {
        assert.equal((error as Error).message, "Opening the '/dashboard' page failed (Error)");
        return assertSafeError(error, "route with a query");
      }
    );
    await assert.rejects(runStep(ON_PAGE_STEP, createWorld(new FakePage({ url: SIGN_IN_URL })), route), (error: unknown) => {
      assert.equal((error as Error).message, "Expected the '/dashboard' page (sign-in provider page).");
      return assertSafeError(error, "on-page route with a query");
    });
    assertSafeText(output(), "route output");
  });

  it("checks buttons without Playwright's element preview", async () => {
    const BUTTONS = "a, button";
    const cases: Array<[string, string, boolean, string]> = [
      ["I should see a {string} button", "Sign In", false, "Checking the 'Sign In' button is shown failed \\(Error: element hidden"],
      ["I should see the {string} button", "Sign In", false, "Checking the 'Sign In' button is shown failed \\(Error: element hidden"],
      ["I should not see a {string} button", "Log out", true, "Checking the 'Log out' button is not shown failed \\(Error: element visible"],
    ];
    const output = captureConsole();
    for (const [pattern, buttonText, shownWhenFailing, expected] of cases) {
      const passingShown = shownWhenFailing ? [] : [filteredSelector(BUTTONS, buttonText)];
      const failingShown = shownWhenFailing ? [filteredSelector(BUTTONS, buttonText)] : [];
      await runStep(pattern, createWorld(new FakePage({ url: APP_URL, shown: passingShown })), buttonText);
      await assert.rejects(
        runStep(pattern, createWorld(new FakePage({ url: APP_URL, shown: failingShown })), buttonText),
        (error: unknown) => {
          assert.match(
            (error as Error).message,
            new RegExp(`^${expected} at step-definitions/shared\\.steps\\.ts:\\d+\\)$`),
            pattern
          );
          return assertSafeError(error, pattern);
        }
      );
    }
    assertSafeText(output(), "button check output");
  });

  it("fails a button check when the page never settles, without the raw error", async () => {
    const output = captureConsole();
    for (const pattern of ["I should see a {string} button", "I should see the {string} button"]) {
      const page = new FakePage({ url: APP_URL, waitForLoadStateError: rawError() });
      await assert.rejects(runStep(pattern, createWorld(page), "Sign In"), (error: unknown) => {
        assert.equal(
          (error as Error).message,
          "Checking the 'Sign In' button is shown failed (Error)",
          pattern
        );
        return assertSafeError(error, `${pattern} page wait`);
      });
    }
    assertSafeText(output(), "button page wait output");
  });

  it("reports a button that never appears without Playwright's call log", async () => {
    const output = captureConsole();
    await assert.rejects(
      runStep("I click the {string} button", createWorld(new FakePage({ url: APP_URL })), "Sign In"),
      (error: unknown) => {
        assert.match(
          (error as Error).message,
          /^Waiting for the 'Sign In' button failed \(TimeoutError at step-definitions\/shared\.steps\.ts:\d+\)$/
        );
        return assertSafeError(error, "button wait");
      }
    );
    assertSafeText(output(), "button wait output");
  });

  it("opens the app and reports a failed load without the base URL", async () => {
    const output = captureConsole();
    for (const pattern of ["the application is running", "the page should load successfully", "I am on the home page"]) {
      await runStep(pattern, createWorld(new FakePage({ url: APP_URL })));
      await assert.rejects(runStep(pattern, createWorld(new FakePage({ url: APP_URL, gotoError: rawError() }))), (error: unknown) => {
        assert.equal((error as Error).message, "Opening the app failed (Error)", pattern);
        return assertSafeError(error, pattern);
      });
    }
    assertSafeText(output(), "app load output");
  });

  it("checks the app answered with a fixed message and its status only", async () => {
    const output = captureConsole();
    const cases: Array<[number | null, string]> = [
      [null, "The app did not return a response."],
      [503, "The app returned HTTP 503."],
    ];
    for (const pattern of ["the application is running", "the page should load successfully"]) {
      for (const [gotoStatus, expected] of cases) {
        await assert.rejects(runStep(pattern, createWorld(new FakePage({ url: APP_URL, gotoStatus }))), (error: unknown) => {
          assert.equal((error as Error).message, expected, pattern);
          return assertSafeError(error, `${pattern}: ${expected}`);
        });
      }
    }
    assertSafeText(output(), "app status output");
  });

  it("checks a shown section with a fixed message by page kind", async () => {
    const SECTION_STEP = "I should see the {string} section";
    const output = captureConsole();
    await runStep(SECTION_STEP, createWorld(new FakePage({ url: APP_URL, shown: ["[data-testid='my-account']"] })), "My Account");
    await runStep(SECTION_STEP, createWorld(new FakePage({ url: APP_URL, shown: ["text"] })), "My Account");
    await assert.rejects(runStep(SECTION_STEP, createWorld(new FakePage({ url: SIGN_IN_URL })), "My Account"), (error: unknown) => {
      assert.equal((error as Error).message, "The 'My Account' section is not shown (sign-in provider page).");
      return assertSafeError(error, "missing section");
    });
    assertSafeText(output(), "shown section output");
  });

  it("checks the page title without printing it", async () => {
    const TITLE_STEP = "the page title should contain {string}";
    const output = captureConsole();
    await runStep(TITLE_STEP, createWorld(new FakePage({ url: APP_URL })), "SyntheticTitle");
    await assert.rejects(runStep(TITLE_STEP, createWorld(new FakePage({ url: APP_URL })), "RAJ Financial"), (error: unknown) => {
      assert.equal((error as Error).message, "The page title does not contain 'RAJ Financial' (app page).");
      return assertSafeError(error, "page title");
    });
    assertSafeText(output(), "page title output");
  });

  it("checks a hidden section without printing the page", async () => {
    const SECTION_STEP = "I should not see the {string} section";
    const signedInPage = `<html><body><nav>Administration</nav> ${MARKERS.account} ${MARKERS.body}</body></html>`;
    const output = captureConsole();
    await runStep(SECTION_STEP, createWorld(new FakePage({ url: APP_URL, content: signedInPage })), "Advisor Tools");
    await assert.rejects(
      runStep(SECTION_STEP, createWorld(new FakePage({ url: APP_URL, content: signedInPage })), "Administration"),
      (error: unknown) => {
        assert.equal((error as Error).message, "The 'Administration' section is shown (app page).");
        return assertSafeError(error, "shown section");
      }
    );
    assertSafeText(output(), "section output");
  });

  it("checks for access denied messages without printing the page", async () => {
    const DENIED_STEP = "I should not see an access denied message";
    const output = captureConsole();
    await runStep(DENIED_STEP, createWorld(new FakePage({ url: APP_URL })));
    const cases: Array<[string, string]> = [
      ["Access Denied", "An 'Access Denied' message is shown."],
      ["You are Not Authorized", "A 'not authorized' message is shown."],
    ];
    for (const [shown, expected] of cases) {
      const content = `<html><body>${shown} ${MARKERS.account} ${MARKERS.body}</body></html>`;
      await assert.rejects(runStep(DENIED_STEP, createWorld(new FakePage({ url: APP_URL, content }))), (error: unknown) => {
        assert.equal((error as Error).message, expected);
        return assertSafeError(error, shown);
      });
    }
    assertSafeText(output(), "access denied output");
  });

  it("checks an access denied message is shown with its stage and harness line, without printing the page", async () => {
    const SHOWN_STEP = "I should see an access denied message";
    const output = captureConsole();
    for (const shown of ["Access Denied", "You are Not Authorized"]) {
      const content = `<html><body>${shown} ${MARKERS.account} ${MARKERS.body}</body></html>`;
      await runStep(SHOWN_STEP, createWorld(new FakePage({ url: APP_URL, content })));
    }
    await assert.rejects(runStep(SHOWN_STEP, createWorld(new FakePage({ url: APP_URL }))), (error: unknown) => {
      assert.match(
        (error as Error).message,
        /^Checking an access denied message is shown failed \(Error at step-definitions\/admin-dashboard\.steps\.ts:\d+\)$/
      );
      return assertSafeError(error, "access denied not shown");
    });
    assertSafeText(output(), "access denied shown output");
  });
});

describe("pre-authentication hook", () => {
  it("saves sign-in state without printing its path or the base URL query", async () => {
    const mkdir = mock.method(fs, "mkdirSync", () => undefined);
    activeBrowser = new FakeBrowser(() => ({
      url: APP_URL,
      shown: [SELECTORS.appSignIn, SELECTORS.signInUsername, SELECTORS.signInPasswordProbe, SELECTORS.signInPassword],
      urlWaits: [SIGN_IN_URL, APP_URL],
    }));
    const output = captureConsole();
    await runBeforeAll();
    assert.equal(mkdir.mock.callCount(), 1, "the state folder is created through the mocked fs only");
    assert.equal(activeBrowser.savedStatePaths.length, 1);
    assert.equal(hooks.getStorageStatePath("Client"), activeBrowser.savedStatePaths[0]);
    assert.match(output(), new RegExp(`Base URL origin: ${escapeForPattern(APP_ORIGIN)}`));
    assertSafeText(output(), "pre-auth success output", { allowedOrigins: [APP_ORIGIN] });
  });

  it("warns about a raw failure with its stage, without forwarding it", async () => {
    mock.method(fs, "mkdirSync", () => undefined);
    const failure = rawError();
    activeBrowser = new FakeBrowser(() => ({ url: APP_URL, gotoError: failure }));
    const output = captureConsole();
    await runBeforeAll();
    assert.equal(activeBrowser.savedStatePaths.length, 0);
    assert.match(output(), /Pre-auth failed for Client: Opening the app failed \(Error\)$/m);
    assertSafeText(output(), "pre-auth raw failure output", { allowedOrigins: [APP_ORIGIN] });
  });

  it("warns about a browser context failure with its stage", async () => {
    mock.method(fs, "mkdirSync", () => undefined);
    activeBrowser = new FakeBrowser(() => ({ url: APP_URL }));
    activeBrowser.contextError = rawError();
    const output = captureConsole();
    await runBeforeAll();
    assert.match(output(), /Pre-auth failed for Client: Opening a browser context failed \(Error\)$/m);

    activeBrowser = new FakeBrowser(() => ({ url: APP_URL }));
    activeBrowser.newPageError = rawError();
    await runBeforeAll();
    assert.match(output(), /Pre-auth failed for Client: Opening a browser page failed \(Error\)$/m);
    assertSafeText(output(), "pre-auth context failure output", { allowedOrigins: [APP_ORIGIN] });
  });

  it("warns about Sign In click and state saving failures with their stages", async () => {
    mock.method(fs, "mkdirSync", () => undefined);
    const clickFailure = rawError();
    activeBrowser = new FakeBrowser(() => ({ url: APP_URL, shown: [SELECTORS.appSignIn], clickError: clickFailure }));
    const output = captureConsole();
    await runBeforeAll();
    assert.match(output(), /Pre-auth failed for Client: Clicking Sign In failed \(Error\)$/m);

    activeBrowser = new FakeBrowser(() => ({
      url: APP_URL,
      shown: [SELECTORS.signInUsername, SELECTORS.signInPasswordProbe, SELECTORS.signInPassword],
      urlWaits: [SIGN_IN_URL, APP_URL],
    }));
    activeBrowser.storageStateError = rawError();
    await runBeforeAll();
    assert.match(output(), /Pre-auth failed for Client: Saving the browser state failed \(Error\)$/m);
    assert.equal(activeBrowser.savedStatePaths.length, 0);
    assertSafeText(output(), "pre-auth stage failure output", { allowedOrigins: [APP_ORIGIN] });
  });

  it("warns about a sign-in failure with its safe stage", async () => {
    mock.method(fs, "mkdirSync", () => undefined);
    activeBrowser = new FakeBrowser(() => ({
      url: APP_URL,
      shown: [SELECTORS.appSignIn, SELECTORS.signInUsername],
      urlWaits: [SIGN_IN_URL],
    }));
    const output = captureConsole();
    await runBeforeAll();
    assert.equal(activeBrowser.savedStatePaths.length, 0);
    assert.match(output(), /Pre-auth failed for Client: Sign-in password field not found\./);
    assertSafeText(output(), "pre-auth sign-in failure output", { allowedOrigins: [APP_ORIGIN] });
  });

  it("fails on a state folder error without printing the folder", async () => {
    const stateFolder = path.resolve(__dirname, "..", MARKERS.storageStateDirectory);
    mock.method(fs, "mkdirSync", () => {
      throw Object.assign(new Error(`EACCES: permission denied, mkdir '${stateFolder}'`), {
        code: "EACCES",
        path: stateFolder,
      });
    });
    activeBrowser = new FakeBrowser(() => ({ url: APP_URL }));
    const output = captureConsole();
    await assert.rejects(runBeforeAll(), (error: unknown) => {
      assert.match((error as Error).message, /^Creating the saved browser state folder failed \(Error: EACCES/);
      return assertSafeError(error, "state folder failure", [stateFolder]);
    });
    assertSafeText(output(), "state folder failure output", { allowedOrigins: [APP_ORIGIN], runtimeValues: [stateFolder] });
  });
});

describe("saved browser state", () => {
  const LOGIN_STEP = "I am logged in as a {string}";

  it("fails to load saved state without printing its path or content", async () => {
    mock.method(fs, "mkdirSync", () => undefined);
    activeBrowser = new FakeBrowser(() => ({
      url: APP_URL,
      shown: [SELECTORS.appSignIn, SELECTORS.signInUsername, SELECTORS.signInPasswordProbe, SELECTORS.signInPassword],
      urlWaits: [SIGN_IN_URL, APP_URL],
    }));
    const output = captureConsole();
    await runBeforeAll();
    assert.equal(hooks.getBrowser(), activeBrowser as unknown as Browser, "the hook did not take the fake browser");
    const savedState = hooks.getStorageStatePath("Client");
    assert.ok(savedState, "pre-authentication did not record a saved state");

    mock.method(fs, "existsSync", () => true);
    const cases: Array<[string, string]> = [
      ["Client", savedState],
      ["Administrator", CONFIGURED_STATE_PATH],
    ];
    for (const [role, statePath] of cases) {
      activeBrowser.contextError = new Error(
        `Error reading storage state from ${statePath}:\nUnexpected token in JSON: {"token":"${MARKERS.signInState}"} ${RAW_ERROR_TEXT}`
      );
      const world = createWorld(new FakePage({ url: APP_URL }));
      await assert.rejects(runStep(LOGIN_STEP, world, role), (error: unknown) => {
        assert.equal((error as Error).message, "Loading the saved browser state failed (Error)", role);
        return assertSafeError(error, `${role} saved state`, [statePath, world.get<string>("LoggedInEmail")]);
      });
    }
    activeBrowser.contextError = undefined;
    activeBrowser.newPageError = rawError();
    for (const [role, statePath] of cases) {
      const world = createWorld(new FakePage({ url: APP_URL }));
      await assert.rejects(runStep(LOGIN_STEP, world, role), (error: unknown) => {
        assert.equal((error as Error).message, "Opening a browser page failed (Error)", role);
        return assertSafeError(error, `${role} page after saved state`, [statePath, world.get<string>("LoggedInEmail")]);
      });
    }
    activeBrowser.newPageError = undefined;
    assertSafeText(output(), "saved state output", {
      allowedOrigins: [APP_ORIGIN],
      runtimeValues: [savedState, CONFIGURED_STATE_PATH],
    });
  });

  it("warns about stale saved state by role only, then signs in interactively", async () => {
    mock.method(fs, "mkdirSync", () => undefined);
    activeBrowser = new FakeBrowser(() => ({
      url: APP_URL,
      shown: [SELECTORS.navigationSignIn, SELECTORS.signInUsername, SELECTORS.signInPasswordProbe, SELECTORS.signInPassword],
      urlWaits: [SIGN_IN_URL, APP_URL],
    }));
    const output = captureConsole();
    await runBeforeAll();
    const savedState = hooks.getStorageStatePath("Client");
    assert.ok(savedState, "pre-authentication did not record a saved state");

    mock.method(fs, "existsSync", () => true);
    const world = createWorld(new FakePage({ url: APP_URL }));
    await runStep(LOGIN_STEP, world, "Client");
    assert.match(output(), /⚠️ Cached state for Client is stale — falling back to interactive login$/m);
    assertSafeText(output(), "stale saved state output", {
      allowedOrigins: [APP_ORIGIN],
      runtimeValues: [savedState, world.get<string>("LoggedInEmail")],
    });
  });
});

describe("browser launch", () => {
  afterEach(() => {
    launchError = undefined;
    activeBrowser.contextError = undefined;
  });

  it("names the launched browser from a closed list", async () => {
    mock.method(fs, "mkdirSync", () => undefined);
    activeBrowser = new FakeBrowser(() => ({ url: APP_URL }));
    const configuredBrowser = configStub.config.browser;
    configStub.config.browser = MARKERS.browserName;
    try {
      const output = captureConsole();
      await runBeforeAll();
      assert.match(output(), /🚀 Browser: chromium, Headless: true, /);
      assertSafeText(output(), "browser banner output", { allowedOrigins: [APP_ORIGIN] });
    } finally {
      configStub.config.browser = configuredBrowser;
    }
  });

  it("fails a launch without the install path", async () => {
    mock.method(fs, "mkdirSync", () => undefined);
    launchError = new Error(
      `browserType.launch: Executable doesn't exist at C:\\${MARKERS.browserInstallFolder}\\chrome.exe\n${RAW_ERROR_TEXT}`
    );
    const output = captureConsole();
    await assert.rejects(runBeforeAll(), (error: unknown) => {
      assert.equal(
        (error as Error).message,
        "Launching the browser failed (Error: browser not installed (run npx playwright install))"
      );
      return assertSafeError(error, "browser launch");
    });
    assertSafeText(output(), "browser launch output");
  });

  it("relaunches a crashed browser and reports relaunch failures by stage", async () => {
    mock.method(fs, "mkdirSync", () => undefined);
    activeBrowser = new FakeBrowser(() => ({ url: APP_URL }));
    const output = captureConsole();
    await runBeforeAll();
    const scenarioHooks = registeredBefore.filter(({ options }) => !(options as { tags?: unknown } | undefined)?.tags);
    assert.equal(scenarioHooks.length, 1, "expected one untagged Before hook");
    const beforeScenario = scenarioHooks[0].hook;

    const world = createWorld(new FakePage({ url: APP_URL }));
    await beforeScenario.call(world);
    assert.ok(world.page instanceof FakePage, "the scenario did not get a page");

    activeBrowser.contextError = rawError();
    launchError = rawError();
    await assert.rejects(Promise.resolve(beforeScenario.call(createWorld(new FakePage({ url: APP_URL })))), (error: unknown) => {
      assert.equal((error as Error).message, "Relaunching the browser failed (Error)");
      return assertSafeError(error, "browser relaunch");
    });

    launchError = undefined;
    await assert.rejects(Promise.resolve(beforeScenario.call(createWorld(new FakePage({ url: APP_URL })))), (error: unknown) => {
      assert.equal((error as Error).message, "Opening a browser context failed (Error)");
      return assertSafeError(error, "browser context after relaunch");
    });

    activeBrowser.contextError = undefined;
    activeBrowser.newPageError = rawError();
    await assert.rejects(Promise.resolve(beforeScenario.call(createWorld(new FakePage({ url: APP_URL })))), (error: unknown) => {
      assert.equal((error as Error).message, "Opening a browser page failed (Error)");
      return assertSafeError(error, "browser page after relaunch");
    });
    assert.match(output(), /Browser crashed — re-launching/);
    assertSafeText(output(), "browser relaunch output", { allowedOrigins: [APP_ORIGIN] });
  });
});

describe("failure screenshot hook", () => {
  it("names the screenshot relative to tests/e2e", async () => {
    mock.method(fs, "mkdirSync", () => undefined);
    assert.equal(registeredAfter.length, 1, "expected one After hook");
    const page = new FakePage({ url: SIGN_IN_URL });
    const output = captureConsole();
    await registeredAfter[0].call(createWorld(page), {
      result: { status: "FAILED" },
      pickle: { name: "Synthetic failing scenario" },
    });
    assert.equal(page.screenshots.length, 1);
    assert.ok(path.isAbsolute(page.screenshots[0]), "the screenshot is still written to its folder");
    assert.match(output(), /📸 Failure screenshot: reports\/screenshots\/Synthetic_failing_scenario_[\w-]+\.png/);
    assert.ok(!output().includes(path.resolve(__dirname, "..")), "the log shows the absolute tests/e2e path");
    assertSafeText(output(), "screenshot output");
  });
});
