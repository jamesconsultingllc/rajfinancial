// ============================================================================
// Opening the app under test
// ============================================================================
// One safe boundary for loading the configured app URL: a failure names only
// the stage and bounded cause, not Playwright's navigation log, which holds
// the configured URL and any sign-in redirect URL with its parameters.
// ============================================================================

import { Page, Response } from "playwright";
import { config } from "../config";
import { SafeDiagnosticError, withSafeFailure } from "./safe-diagnostics";

/**
 * Opens the configured app base URL.
 *
 * @param page - The page to navigate.
 * @param options - Playwright goto options, such as `waitUntil`.
 * @returns The main resource response, as from `page.goto`.
 */
export async function openApp(
  page: Page,
  options?: Parameters<Page["goto"]>[1]
): ReturnType<Page["goto"]> {
  // Awaited here so the async stack keeps this caller's frames.
  return await withSafeFailure("Opening the app", () =>
    page.goto(config.baseUrl, options)
  );
}

/**
 * Fails with a fixed message unless `response.ok()`, as base's `expect()`
 * checks did; their failures printed only true, false or null, with
 * Cucumber's absolute-path stack.
 *
 * @param response - The main resource response from {@link openApp}.
 * @throws SafeDiagnosticError when there is no response or it is not `ok()`.
 */
export function assertAppLoaded(response: Response | null): void {
  if (response === null) {
    throw new SafeDiagnosticError("The app did not return a response.");
  }
  if (!response.ok()) {
    throw new SafeDiagnosticError(`The app returned HTTP ${response.status()}.`);
  }
}
