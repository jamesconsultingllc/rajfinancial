// ============================================================================
// Safe diagnostics for sign-in and email steps
// ============================================================================
// Sign-in and email output must never carry a verification code, address,
// message content, page title, URL, file path or raw exception text. These
// helpers reduce a failure to a fixed stage plus bounded parts: an error type
// and a reason from closed lists, and the harness line that raised it.
// No config, .env, browser or network access; the only I/O is listing this
// harness's own source files, and counting their lines, once at load.
// ============================================================================

import * as fs from "fs";
import * as path from "path";

const KNOWN_ERROR_TYPES: ReadonlySet<string> = new Set([
  "Error",
  "TimeoutError",
  "TargetClosedError",
  "TypeError",
  "RangeError",
  "SyntaxError",
  "ReferenceError",
  "AbortError",
]);
const FALLBACK_ERROR_TYPE = "Error";
const NON_ERROR_TYPE = "non-Error value";
const INVALID_ORIGIN = "invalid base URL";
/** URL protocols that count as web pages; anything else is reported as unparseable. */
export const WEB_PROTOCOLS: ReadonlySet<string> = new Set(["http:", "https:"]);

/** Library error codes (Node network and file system, ImapFlow) that are safe to print as-is. */
const KNOWN_ERROR_CODES: ReadonlySet<string> = new Set([
  "EACCES",
  "EAI_AGAIN",
  "ECONNREFUSED",
  "ECONNRESET",
  "EHOSTUNREACH",
  "ENETUNREACH",
  "ENOENT",
  "ENOTFOUND",
  "EPERM",
  "EPIPE",
  "ETIMEDOUT",
  "CERT_HAS_EXPIRED",
  "DEPTH_ZERO_SELF_SIGNED_CERT",
  "ERR_TLS_CERT_ALTNAME_INVALID",
  "SELF_SIGNED_CERT_IN_CHAIN",
  "UNABLE_TO_VERIFY_LEAF_SIGNATURE",
  "CONNECT_TIMEOUT",
  "ClosedAfterConnectTLS",
  "ClosedAfterConnectText",
  "EConnectionClosed",
  "ETHROTTLE",
  "ETIMEOUT",
  "GREETING_TIMEOUT",
  "InvalidResponse",
  "LockTimeout",
  "NoConnection",
  "ProxyError",
  "StateLogout",
  "UPGRADE_TIMEOUT",
]);
/** Browser network error names (Chromium and Firefox) that are safe to print as-is. */
const KNOWN_NETWORK_ERRORS: ReadonlySet<string> = new Set([
  "net::ERR_ABORTED",
  "net::ERR_ADDRESS_UNREACHABLE",
  "net::ERR_CERT_AUTHORITY_INVALID",
  "net::ERR_CERT_COMMON_NAME_INVALID",
  "net::ERR_CERT_DATE_INVALID",
  "net::ERR_CONNECTION_CLOSED",
  "net::ERR_CONNECTION_REFUSED",
  "net::ERR_CONNECTION_RESET",
  "net::ERR_CONNECTION_TIMED_OUT",
  "net::ERR_EMPTY_RESPONSE",
  "net::ERR_FAILED",
  "net::ERR_HTTP2_PROTOCOL_ERROR",
  "net::ERR_INTERNET_DISCONNECTED",
  "net::ERR_NAME_NOT_RESOLVED",
  "net::ERR_NETWORK_CHANGED",
  "net::ERR_PROXY_CONNECTION_FAILED",
  "net::ERR_SSL_PROTOCOL_ERROR",
  "net::ERR_TIMED_OUT",
  "net::ERR_TOO_MANY_REDIRECTS",
  "NS_BINDING_ABORTED",
  "NS_ERROR_CONNECTION_REFUSED",
  "NS_ERROR_NET_INTERRUPT",
  "NS_ERROR_NET_RESET",
  "NS_ERROR_NET_TIMEOUT",
  "NS_ERROR_UNKNOWN_HOST",
]);
const AUTHENTICATION_REJECTED = "authentication rejected";
const MAILBOX_AUTHENTICATION_FAILED = "mailbox authentication failed";
const MAILBOX_SERVER_UNAVAILABLE = "mailbox server unavailable";
/** IMAP response codes for a temporary server condition rather than bad credentials. */
const UNAVAILABLE_RESPONSE_CODES: ReadonlySet<string> = new Set(["UNAVAILABLE", "LIMIT"]);
/** IMAP command statuses that mean the server answered and refused. */
const REFUSED_RESPONSE_STATUSES: ReadonlySet<string> = new Set(["NO", "BAD"]);
/**
 * ImapFlow's class for a failed mailbox sign-in. It is thrown both when the
 * server refuses the account after LOGIN appeared to succeed and for local
 * states (login disabled, no password, no matching method), so on its own it
 * gets a neutral label.
 */
const AUTHENTICATION_FAILURE_CLASS = "AuthenticationFailure";
const UNLISTED_NETWORK_ERROR = "unlisted browser network error";
const STRICT_MODE_VIOLATION = "strict mode violation";
const BROWSER_NOT_INSTALLED = "browser not installed (run npx playwright install)";
/**
 * Candidate browser network and TLS error names (Chromium net::ERR_*, Firefox
 * NS_*, SSL_ERROR_* and SEC_ERROR_*); only names in {@link KNOWN_NETWORK_ERRORS}
 * are printed, any other gets a fixed label.
 */
const NETWORK_ERROR_TOKENS = /\b(?:net::ERR|NS_ERROR|NS_BINDING|SSL_ERROR|SEC_ERROR)_[A-Z0-9_]{1,60}\b/g;
/** Fixed phrases from Playwright and WebKit failures, each mapped to a fixed reason. */
const KNOWN_FAILURE_PHRASES: ReadonlyArray<readonly [RegExp, string]> = [
  [/\bstrict mode violation\b/, STRICT_MODE_VIOLATION],
  [/\bis interrupted by another navigation\b/, "navigation interrupted"],
  [/\bCould not connect to (?:the )?server\b/, "could not connect to server"],
  [/\bA server with the specified hostname could not be found\b/, "host not found"],
  [/\bExecutable doesn't exist\b/, BROWSER_NOT_INSTALLED],
  [/\belement\(s\) not found\b/, "element not found"],
  [/\bReceived: hidden\b/, "element hidden"],
  [/\bReceived: visible\b/, "element visible"],
  [/\bTarget page, context or browser has been closed\b/, "browser closed"],
];
const STACK_FRAME_LINE = /^\s+at\s/;
/**
 * A stack frame located in this harness's own source on the local file
 * system (a drive or root path, never a URL), reduced to its path relative to
 * tests/e2e and its line.
 */
const HARNESS_FRAME =
  /^\s+at (?:[^()]* \()?(?:[A-Za-z]:)?[\\/](?:[^:()]*[\\/])?tests[\\/]e2e[\\/]((?:support|step-definitions)(?:[\\/][\w.-]+)+\.ts):(\d{1,5}):\d{1,5}\)?$/;
/** This file, relative to tests/e2e: its frames are the wrapper, never the failing step. */
const OWN_SOURCE = "support/helpers/safe-diagnostics.ts";
/** tests/e2e, the folder harness frames and artifact paths are reported relative to. */
export const E2E_ROOT = path.resolve(__dirname, "..", "..");
const HARNESS_SOURCE_FOLDERS = ["support", "step-definitions"] as const;
/**
 * This harness's own TypeScript sources, relative to tests/e2e with "/"
 * separators, each with its line count. A frame is reported only when it
 * names one of them at a line inside it, so no part of a reported frame is
 * taken from the error itself.
 */
const HARNESS_SOURCES: ReadonlyMap<string, number> = listHarnessSources();
const ROUTE_SUFFIX = /[?#]/;
/** A scheme ("https:", "javascript:"), a protocol-relative "//" or "\\" start, or "://" anywhere. */
const FULL_URL = /^(?:[a-z][a-z0-9+.-]*:|[\\/]{2})|:\/\//i;
const FULL_URL_LABEL = "a full URL";

/** Lists {@link HARNESS_SOURCES}; empty, so no frames are reported, if any of them cannot be read. */
function listHarnessSources(): ReadonlyMap<string, number> {
  const sources = new Map<string, number>();
  try {
    for (const folder of HARNESS_SOURCE_FOLDERS) {
      addHarnessSources(folder, sources);
    }
    return sources;
  } catch {
    return new Map();
  }
}

/**
 * Adds the .ts files under one folder, relative to tests/e2e, walking
 * subfolders itself rather than relying on readdirSync's recursive option.
 */
function addHarnessSources(folder: string, sources: Map<string, number>): void {
  for (const entry of fs.readdirSync(path.join(E2E_ROOT, folder), { withFileTypes: true })) {
    const file = `${folder}/${entry.name}`;
    if (entry.isDirectory()) {
      addHarnessSources(file, sources);
    } else if (entry.isFile() && entry.name.endsWith(".ts")) {
      const text = fs.readFileSync(path.join(E2E_ROOT, file), "utf8");
      // A final newline ends the last line rather than starting another.
      sources.set(file, text.split("\n").length - (text.endsWith("\n") ? 1 : 0));
    }
  }
}

/**
 * An error whose message is built only from fixed harness text and bounded
 * labels (stage names, step parameters from feature files, page kinds and
 * error types), so it is safe to print. Never put page, account, mailbox or
 * exception text in its message. Its stack keeps only harness frames, as
 * paths relative to tests/e2e, so it shows no local or runner paths either.
 */
export class SafeDiagnosticError extends Error {
  constructor(message: string) {
    super(message);
    this.name = "SafeDiagnosticError";
    this.stack = [
      `${this.name}: ${message}`,
      ...describeHarnessFrames(this).map((frame) => `    at ${frame}`),
    ].join("\n");
  }
}

/**
 * Returns the error's type when it is one of a fixed set of names, otherwise
 * a generic label. Never returns the message or any other property.
 *
 * @param error - Any thrown value.
 * @returns A bounded error type label.
 */
export function describeErrorType(error: unknown): string {
  if (!(error instanceof Error)) {
    return NON_ERROR_TYPE;
  }
  if (error.name !== FALLBACK_ERROR_TYPE && KNOWN_ERROR_TYPES.has(error.name)) {
    return error.name;
  }
  // Playwright's TargetClosedError keeps the default name "Error", so the
  // class name is checked against the same list.
  const className = error.constructor?.name;
  return typeof className === "string" && KNOWN_ERROR_TYPES.has(className) ? className : FALLBACK_ERROR_TYPE;
}

/**
 * Returns a fixed reason for well-known failures: a library error code, a
 * refused or unavailable mailbox sign-in, a browser network error name, or a
 * known Playwright or browser failure phrase. Every reason comes from a closed
 * list; nothing else of the error is read out.
 *
 * @param error - Any thrown value.
 * @returns A bounded reason, or undefined when none is recognised.
 */
export function describeErrorReason(error: unknown): string | undefined {
  if (!(error instanceof Error)) {
    return undefined;
  }
  const details = error as Error & {
    code?: unknown;
    authenticationFailed?: unknown;
    responseStatus?: unknown;
    serverResponseCode?: unknown;
  };
  // A connection lost mid-sign-in also sets authenticationFailed, so the
  // library code comes first, and a rejection needs the server's NO or BAD.
  // ImapFlow's own AuthenticationFailure without one gets a neutral label.
  if (typeof details.code === "string" && KNOWN_ERROR_CODES.has(details.code)) {
    return details.code;
  }
  if (details.authenticationFailed === true) {
    if (typeof details.responseStatus === "string" && REFUSED_RESPONSE_STATUSES.has(details.responseStatus)) {
      return typeof details.serverResponseCode === "string" &&
        UNAVAILABLE_RESPONSE_CODES.has(details.serverResponseCode)
        ? MAILBOX_SERVER_UNAVAILABLE
        : AUTHENTICATION_REJECTED;
    }
    if (error.constructor?.name === AUTHENTICATION_FAILURE_CLASS) {
      return MAILBOX_AUTHENTICATION_FAILED;
    }
  }
  const message = typeof error.message === "string" ? error.message : "";
  const networkErrors = message.match(NETWORK_ERROR_TOKENS) ?? [];
  if (networkErrors.length > 0) {
    return networkErrors.find((token) => KNOWN_NETWORK_ERRORS.has(token)) ?? UNLISTED_NETWORK_ERROR;
  }
  return KNOWN_FAILURE_PHRASES.find(([phrase]) => phrase.test(message))?.[1];
}

/**
 * Returns the stack frames, after the message, that lie in this harness's
 * support/ or step-definitions/ source on the local file system, as paths
 * relative to tests/e2e with line numbers. Frames in this file (the wrapper,
 * not the caller), other files, lines past the end of the file and URLs are
 * left out.
 *
 * @param error - Any thrown value.
 * @returns For example ["support/helpers/entra-auth.ts:124"], possibly empty.
 */
export function describeHarnessFrames(error: unknown): string[] {
  if (!(error instanceof Error) || typeof error.stack !== "string") {
    return [];
  }
  const messageLines = String(error.message).split("\n").length;
  const frames: string[] = [];
  for (const line of error.stack.split("\n").slice(messageLines)) {
    // Frames end at the first line that is not one, such as an appended inner
    // error, so text placed after the frames is never read as a frame.
    if (!STACK_FRAME_LINE.test(line)) {
      break;
    }
    const frame = line.includes("://") ? null : HARNESS_FRAME.exec(line);
    const file = frame ? frame[1].replace(/\\/g, "/") : undefined;
    const lineCount = file === undefined || file === OWN_SOURCE ? undefined : HARNESS_SOURCES.get(file);
    const lineNumber = frame ? Number(frame[2]) : 0;
    if (lineCount !== undefined && lineNumber >= 1 && lineNumber <= lineCount) {
      frames.push(`${file}:${lineNumber}`);
    }
  }
  return frames;
}

/**
 * Returns where in this harness the error was raised: the first frame from
 * {@link describeHarnessFrames}.
 *
 * @param error - Any thrown value.
 * @returns For example "support/helpers/entra-auth.ts:124", or undefined.
 */
export function describeThrowSite(error: unknown): string | undefined {
  return describeHarnessFrames(error)[0];
}

/**
 * Describes a raw failure from bounded parts only: its type, a recognised
 * reason and the harness line that raised it, e.g.
 * "Error: net::ERR_CONNECTION_REFUSED at support/hooks.ts:96".
 *
 * @param error - Any thrown value.
 * @returns Printable failure text.
 */
export function describeErrorCause(error: unknown): string {
  try {
    const reason = describeErrorReason(error);
    const site = describeThrowSite(error);
    return `${describeErrorType(error)}${reason ? `: ${reason}` : ""}${site ? ` at ${site}` : ""}`;
  } catch {
    // Reading the error threw (a hostile getter or proxy): fail closed.
    return FALLBACK_ERROR_TYPE;
  }
}

/** Whether the value is a {@link SafeDiagnosticError}; false if the check itself throws. */
function isSafeDiagnosticError(error: unknown): error is SafeDiagnosticError {
  try {
    return error instanceof SafeDiagnosticError;
  } catch {
    return false;
  }
}

/**
 * Describes a failure for a warning: the message of a {@link SafeDiagnosticError},
 * otherwise the bounded description from {@link describeErrorCause}.
 *
 * @param error - Any thrown value.
 * @returns Printable failure text.
 */
export function describeFailure(error: unknown): string {
  return isSafeDiagnosticError(error) ? error.message : describeErrorCause(error);
}

/**
 * Converts a failure into a {@link SafeDiagnosticError} naming the stage and
 * the bounded cause. A {@link SafeDiagnosticError} is returned unchanged. The
 * original error is not kept as a cause, so formatters cannot print it.
 *
 * @param stage - Fixed text naming what was being done.
 * @param error - Any thrown value.
 * @returns An error that is safe to print.
 */
export function toSafeDiagnosticError(stage: string, error: unknown): SafeDiagnosticError {
  if (isSafeDiagnosticError(error)) {
    return error;
  }
  return new SafeDiagnosticError(`${stage} failed (${describeErrorCause(error)})`);
}

/**
 * Runs `action` and rethrows any failure through {@link toSafeDiagnosticError}.
 * Results and success behavior are unchanged.
 *
 * @param stage - Fixed text naming what is being done.
 * @param action - The work to run.
 * @returns The action's result.
 */
export async function withSafeFailure<T>(stage: string, action: () => Promise<T>): Promise<T> {
  try {
    return await action();
  } catch (error) {
    throw toSafeDiagnosticError(stage, error);
  }
}

/**
 * Returns only the origin of an http(s) URL, dropping any path, query and
 * fragment, or a fixed label when the value is not one.
 *
 * @param url - A configured URL such as the app base URL.
 * @returns The origin or a fixed label.
 */
export function describeOrigin(url: string): string {
  try {
    const parsed = new URL(url);
    return WEB_PROTOCOLS.has(parsed.protocol) ? parsed.origin : INVALID_ORIGIN;
  } catch {
    return INVALID_ORIGIN;
  }
}

/**
 * Returns a route from a feature step, trimmed and without its query or
 * fragment, or a fixed label when it is or contains a full URL, so a route
 * with parameters is never echoed in full. The path itself is feature-file
 * text and is kept.
 *
 * @param route - An app route such as "/admin/dashboard".
 * @returns For example "/admin/dashboard".
 */
export function describeRoute(route: string): string {
  const trimmed = route.trim();
  return FULL_URL.test(trimmed) ? FULL_URL_LABEL : trimmed.split(ROUTE_SUFFIX, 1)[0];
}
