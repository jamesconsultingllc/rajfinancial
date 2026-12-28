// ============================================================================
// Entra External ID Authentication Helper
// ============================================================================
// Handles Microsoft Entra login flow for E2E tests.
// Works with both single-page and two-step Entra CIAM login forms.
// ============================================================================

import { Page } from "playwright";
import { isAppOriginUrl } from "./app-origin";
import {
  SafeDiagnosticError,
  WEB_PROTOCOLS,
  toSafeDiagnosticError,
  withSafeFailure,
} from "./safe-diagnostics";

/** Bounded labels for where a page is, used in failures instead of its URL or title. */
export const PAGE_KINDS = {
  app: "app page",
  provider: "sign-in provider page",
  other: "other web page",
  unparseable: "unparseable or non-web page",
} as const;

export type PageKind = (typeof PAGE_KINDS)[keyof typeof PAGE_KINDS];

type SignInStage =
  | "account selection"
  | "email entry"
  | "password entry"
  | "submission";

interface SignInProgress {
  stage: SignInStage;
}

/**
 * Performs interactive login on the Microsoft Entra External ID login page.
 * Handles email entry, password entry, "Stay signed in?" prompt, and
 * redirect back to the application.
 *
 * Failures are rethrown as a {@link SafeDiagnosticError} that names the stage
 * reached and the bounded cause, never the page, account, typed values or the
 * original error text. Each stage is also logged as it starts.
 */
export async function handleEntraLogin(
  page: Page,
  email: string,
  password: string
): Promise<void> {
  const progress: SignInProgress = { stage: "account selection" };
  try {
    enterSignInStage(progress, "account selection");
    await completeEntraLogin(page, email, password, progress);
  } catch (error) {
    throw toSafeDiagnosticError(`Interactive sign-in (${progress.stage})`, error);
  }
}

/** Records and prints the sign-in stage, so a step timeout still shows how far sign-in got. */
function enterSignInStage(progress: SignInProgress, stage: SignInStage): void {
  progress.stage = stage;
  console.log(`🔐 Sign-in stage: ${stage}`);
}

async function completeEntraLogin(
  page: Page,
  email: string,
  password: string,
  progress: SignInProgress
): Promise<void> {
  await page.waitForLoadState("domcontentloaded").catch(() => {});
  await page.waitForTimeout(1000);

  // Handle "Pick an account" page when cached accounts exist
  const accountPickerHandled = await tryHandleAccountPicker(page, email);

  if (!accountPickerHandled) {
    enterSignInStage(progress, "email entry");
    // No account picker — proceed with email/password entry
    // Step 1: Email
    const emailSelectors = [
      "input[name='username']", // Entra External ID (CIAM)
      "input[data-testid='iusernameInput']",
      "input[type='email']",
      "input[name='loginfmt']", // Entra ID (B2B/workforce)
      "input[name='email']",
    ];

    const emailInput = await findVisibleLocator(page, emailSelectors, 5000);
    if (emailInput) {
      await emailInput.fill(email);

      // Check if password field is already visible (same-page flow)
      const pwdVisible = await page
        .locator(
          "input[data-testid='ipasswordInput'], input[type='password']"
        )
        .first()
        .isVisible()
        .catch(() => false);

      if (!pwdVisible) {
        // Two-step flow: click Next
        const next = page
          .locator(
            "input[type='submit'], button[type='submit'], button[name='idSIButton9']"
          )
          .first();
        await next.click();
        await page.waitForLoadState("domcontentloaded").catch(() => {});
        await page.waitForTimeout(1000);
      }
    }
  }

  // Step 2: Password
  enterSignInStage(progress, "password entry");
  const passwordSelectors = [
    "input[name='password']",
    "input[data-testid='ipasswordInput']",
    "input[type='password']",
    "input[name='passwd']",
  ];

  const passwordInput = await findVisibleLocator(page, passwordSelectors, 15000);
  if (!passwordInput) {
    throw new SafeDiagnosticError("Sign-in password field not found.");
  }
  await passwordInput.fill(password);

  // Step 3: Submit
  enterSignInStage(progress, "submission");
  const submit = page
    .locator(
      "input[type='submit'], button[type='submit'], button:has-text('Sign in'), button[name='idSIButton9']"
    )
    .first();
  await submit.click();

  // Step 4: "Stay signed in?" prompt
  try {
    const noBtn = page
      .locator(
        "#idBtn_Back, #declineButton, button:has-text('No'), button:has-text(\"Don't show\")"
      )
      .first();
    await noBtn.waitFor({ state: "visible", timeout: 8000 });
    if (await noBtn.isVisible()) await noBtn.click();
  } catch {
    // Prompt not shown — continue
  }

  // Step 5: Wait for redirect back to app
  try {
    await page.waitForURL(
      (url) => !isEntraHost(url.hostname),
      { timeout: 30000 }
    );
  } catch {
    console.warn(
      "⚠️ Login redirect did not complete within 30s; continuing."
    );
  }
}

/**
 * Waits for the Entra External ID login page to appear after a redirect.
 * A timeout is rethrown as a {@link SafeDiagnosticError} without the
 * navigation log, which can hold full sign-in URLs.
 */
export async function waitForEntraLoginPage(page: Page): Promise<void> {
  await withSafeFailure("Waiting for the sign-in page", () =>
    page.waitForURL(
      (url) => {
        const hostname = new URL(url.toString()).hostname;
        return (
          hostname.endsWith(".ciamlogin.com") ||
          hostname.endsWith(".login.microsoftonline.com") ||
          hostname === "login.microsoftonline.com" ||
          hostname.endsWith(".b2clogin.com")
        );
      },
      { timeout: 30000 }
    )
  );
}

/**
 * Classifies a page for diagnostics without revealing its URL: the configured
 * app origin, the sign-in provider, another web page, or a value that is not
 * an http(s) URL.
 *
 * @param url - The page URL, typically `page.url()`.
 * @param appBaseUrl - The configured app base URL (`config.baseUrl`).
 * @returns A bounded page kind label.
 */
export function describePageKind(url: string, appBaseUrl: string): PageKind {
  if (isAppOriginUrl(url, appBaseUrl)) {
    return PAGE_KINDS.app;
  }
  let parsed: URL;
  try {
    parsed = new URL(url);
  } catch {
    return PAGE_KINDS.unparseable;
  }
  if (!WEB_PROTOCOLS.has(parsed.protocol)) {
    return PAGE_KINDS.unparseable;
  }
  return isEntraHost(parsed.hostname) ? PAGE_KINDS.provider : PAGE_KINDS.other;
}

/**
 * Handles the "Pick an account" page shown when Entra has cached accounts.
 * Tries to click the matching account tile directly, or falls back to
 * "Use another account" to get to the email/password form.
 *
 * @returns true if the account picker was found and handled
 */
async function tryHandleAccountPicker(
  page: Page,
  email: string
): Promise<boolean> {
  // Check if we're on the account picker page
  const pageContent = await page.content();
  const isAccountPicker =
    pageContent.includes("Pick an account") ||
    pageContent.includes("otherTile");

  if (!isAccountPicker) return false;

  console.log("ℹ Account picker detected — looking for matching account tile");

  // Try to click the account tile that matches the target email.
  // Entra renders tiles as clickable divs containing the email text.
  const tileSelectors = [
    `div[data-test-id] :text-is("${email}")`,
    `small:text-is("${email}")`,
    `div:has-text("${email}")`,
  ];

  for (const selector of tileSelectors) {
    try {
      const tile = page.locator(selector).first();
      const visible = await tile.isVisible().catch(() => false);
      if (visible) {
        console.log("✓ Found the matching account tile — clicking");
        await tile.click();
        await page.waitForLoadState("domcontentloaded").catch(() => {});
        await page.waitForTimeout(1000);
        return true;
      }
    } catch {
      // try next
    }
  }

  console.log("ℹ Account tile not found — trying 'Use another account'");

  // Account not in picker — click "Use another account" to get to email form
  const useAnotherSelectors = [
    "[data-test-id='otherTile']",
    "#otherTile",
    "div:has-text('Use another account')",
    "button:has-text('Use another account')",
    "a:has-text('Use another account')",
    "[aria-label*='Use another account']",
    "#otherTileText",
  ];

  for (const selector of useAnotherSelectors) {
    try {
      const el = page.locator(selector).first();
      await el.waitFor({ state: "visible", timeout: 2000 });
      console.log(`✓ Clicked 'Use another account' using selector: ${selector}`);
      await el.click();
      await page.waitForLoadState("domcontentloaded").catch(() => {});
      await page.waitForTimeout(1000);
      return false; // still need email/password entry
    } catch {
      // try next
    }
  }

  console.log("ℹ 'Use another account' not found — proceeding with current page");
  return false;
}

async function findVisibleLocator(
  page: Page,
  selectors: string[],
  timeoutMs: number
) {
  for (const selector of selectors) {
    try {
      const locator = page.locator(selector).first();
      await locator.waitFor({ state: "visible", timeout: timeoutMs });
      return locator;
    } catch {
      // try next
    }
  }
  return null;
}

export function isEntraHost(hostname: string): boolean {
  return (
    hostname === "ciamlogin.com" || hostname.endsWith(".ciamlogin.com") ||
    hostname === "login.microsoftonline.com" || hostname.endsWith(".login.microsoftonline.com") ||
    hostname === "b2clogin.com" || hostname.endsWith(".b2clogin.com")
  );
}
