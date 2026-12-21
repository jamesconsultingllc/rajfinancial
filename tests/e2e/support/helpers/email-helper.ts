// ============================================================================
// Email Verification Helper
// ============================================================================
// Retrieves verification codes from emails via IMAP.
// Ported from C# AcceptanceTests/Helpers/TestEmailHelper.cs
// ============================================================================

import { ImapFlow } from "imapflow";
import { simpleParser } from "mailparser";
import { config } from "../config";
import {
  SafeDiagnosticError,
  describeErrorCause,
  toSafeDiagnosticError,
} from "./safe-diagnostics";

const TEST_EMAIL_DOMAIN = "rajlegacy.org";

/**
 * How long best-effort sign-out, after a failure, may take before the
 * connection is closed instead. A server that never answers LOGOUT would
 * otherwise hold the step until Cucumber's own timeout, which hides the
 * failure being reported. Sign-out after the code was found has no deadline of
 * its own, as before, so a slow server still passes within the step timeout.
 */
const SIGN_OUT_DEADLINE_MS = 10_000;

/**
 * ImapFlow error codes for a command that failed only because the connection
 * was already gone. When a recorded 'error' event explains such a failure,
 * the event is the cause reported; any other failure is reported as itself.
 */
const LOST_CONNECTION_CODES: ReadonlySet<string> = new Set(["NoConnection", "EConnectionClosed"]);

/**
 * Generates a unique test email address for rajlegacy.org.
 * Pattern: test-e2e-{timestamp}-{guid}@rajlegacy.org
 */
export function generateTestEmail(): string {
  const timestamp = new Date()
    .toISOString()
    .replace(/[-:T]/g, "")
    .slice(0, 14);
  const guid = Math.random().toString(36).substring(2, 10);
  return `test-e2e-${timestamp}-${guid}@${TEST_EMAIL_DOMAIN}`;
}

/**
 * Whether IMAP settings are configured.
 */
export function isImapConfigured(): boolean {
  return !!(config.imap.host && config.imap.username && config.imap.password);
}

/** Where verification email retrieval was when it failed. */
type MailboxStage = "connection" | "mailbox selection" | "polling" | "sign-out";

interface MailboxProgress {
  stage: MailboxStage;
}

/**
 * Retrieves the verification code from the most recent email via IMAP.
 * Polls the inbox every 3 seconds until a matching email arrives.
 *
 * Progress output and failures never include the recipient, the mailbox
 * settings, the message or the code. Mailbox and parsing errors are rethrown
 * as a {@link SafeDiagnosticError} naming only the stage reached and the
 * bounded cause.
 *
 * @param recipientEmail - Email address to filter by (To: header)
 * @param timeoutSeconds - Maximum time to wait for the email
 * @returns The extracted verification code
 */
export async function getVerificationCodeFromEmail(
  recipientEmail: string,
  timeoutSeconds = 120
): Promise<string> {
  if (!isImapConfigured()) {
    throw new SafeDiagnosticError(
      "IMAP settings not configured. " +
        "Set IMAP_HOST, IMAP_PORT, IMAP_USERNAME, IMAP_PASSWORD in .env"
    );
  }

  const progress: MailboxProgress = { stage: "connection" };
  try {
    return await pollForVerificationCode(recipientEmail, timeoutSeconds, progress);
  } catch (error) {
    throw toSafeDiagnosticError(
      `Verification email retrieval (${progress.stage})`,
      error
    );
  }
}

async function pollForVerificationCode(
  recipientEmail: string,
  timeoutSeconds: number,
  progress: MailboxProgress
): Promise<string> {
  const client = new ImapFlow({
    host: config.imap.host!,
    port: config.imap.port,
    secure: true,
    auth: {
      user: config.imap.username!,
      pass: config.imap.password!,
    },
    logger: false,
  });

  // Socket failures arrive as 'error' events outside any awaited call; with no
  // listener Node would crash the run and print the raw error. Record the
  // first one and fail through the safe boundary at the next poll, or after
  // sign-out, so a connection error never ends in a pass. A failure of its own
  // (a rejected fetch, say) still wins unless it only reports the lost
  // connection. Errors during best-effort cleanup are only warned about, so
  // they never replace the failure already being reported.
  const connection: { error?: unknown; stage?: MailboxStage; cleaningUp?: boolean } = {};
  client.on("error", (error: unknown) => {
    if (connection.error === undefined && !connection.cleaningUp) {
      connection.error = error;
      connection.stage = progress.stage;
    }
    console.warn(`⚠️ IMAP connection error (${describeErrorCause(error)}).`);
  });
  const failOnConnectionError = (): void => {
    if (connection.error !== undefined) {
      progress.stage = connection.stage ?? progress.stage;
      throw connection.error;
    }
  };

  const startTime = Date.now();

  console.log("📧 Connecting to the configured IMAP mailbox");
  try {
    await client.connect();
  } catch (error) {
    // ImapFlow can reject connect() with the socket still open.
    client.close();
    throw error;
  }

  let codeFound = false;
  let failure: { error: unknown } | undefined;
  try {
    progress.stage = "mailbox selection";
    const lock = await client.getMailboxLock("INBOX");
    try {
      progress.stage = "polling";
      while ((Date.now() - startTime) / 1000 < timeoutSeconds) {
        failOnConnectionError();

        // Notify server to check for new messages (critical for polling)
        await client.noop();

        const code = await tryFindVerificationCode(
          client,
          recipientEmail
        );
        if (code) {
          codeFound = true;
          console.log("✓ Found a verification code");
          return code;
        }

        const elapsed = Math.round((Date.now() - startTime) / 1000);
        console.log(
          `⏳ Waiting for the verification email... (${elapsed}s elapsed)`
        );
        await new Promise((r) => setTimeout(r, 3000));
      }
    } finally {
      lock.release();
    }
  } catch (error) {
    failure = { error };
    throw error;
  } finally {
    if (codeFound && connection.error === undefined) {
      // The code was found: sign out as before, with no deadline of its own.
      // A sign-out that rejects still fails the step, under its own stage. A
      // server that refuses LOGOUT, which ImapFlow resolves as false after
      // closing, does not.
      progress.stage = "sign-out";
      try {
        await client.logout();
      } catch (error) {
        failOnConnectionError();
        throw error;
      }
    } else {
      // Failing or out of time: sign out on a best-effort basis, else just
      // close. On a dropped connection LOGOUT fails too, and must not hide
      // the failure, or the missing email, being reported.
      connection.cleaningUp = true;
      await logoutWithinDeadline(client).catch(() => client.close());
    }
    if (failure === undefined || reportsLostConnection(failure.error)) {
      failOnConnectionError();
    }
  }

  throw new SafeDiagnosticError(
    `Verification email not received within ${timeoutSeconds} seconds.`
  );
}

/**
 * Signs out, or closes the connection and rejects with a TimeoutError when the
 * server has not answered within {@link SIGN_OUT_DEADLINE_MS}. A LOGOUT that
 * fails after the deadline is already handled by the race, so it is never an
 * unhandled rejection.
 */
async function logoutWithinDeadline(client: ImapFlow): Promise<void> {
  let timer: ReturnType<typeof setTimeout> | undefined;
  const deadline = new Promise<never>((_, reject) => {
    timer = setTimeout(() => {
      // Reject first, so the race settles on the timeout rather than on the
      // LOGOUT failure that closing the connection causes.
      const timeout = new Error("Sign-out did not finish in time");
      timeout.name = "TimeoutError";
      reject(timeout);
      client.close();
    }, SIGN_OUT_DEADLINE_MS);
  });
  try {
    await Promise.race([client.logout(), deadline]);
  } finally {
    clearTimeout(timer);
  }
}

/** Whether a failure only reports that the connection was already gone. */
function reportsLostConnection(error: unknown): boolean {
  const code = typeof error === "object" && error !== null ? (error as { code?: unknown }).code : undefined;
  return typeof code === "string" && LOST_CONNECTION_CODES.has(code);
}

async function tryFindVerificationCode(
  client: ImapFlow,
  recipientEmail: string
): Promise<string | null> {
  // Search for recent messages (last 5 minutes)
  const cutoff = new Date(Date.now() - 5 * 60 * 1000);

  const uids: number[] = [];
  for await (const msg of client.fetch(
    { since: cutoff },
    { envelope: true, source: true }
  )) {
    uids.push(msg.uid);
  }

  if (uids.length === 0) return null;

  // Check newest first
  for (const uid of uids.reverse()) {
    const msg = await client.fetchOne(
      uid,
      { source: true },
      { uid: true }
    );

    if (!msg || !msg.source) continue;

    const parsed = await simpleParser(msg.source as Buffer);

    // Filter by recipient
    const toAddresses = Array.isArray(parsed.to) ? parsed.to : [parsed.to];
    const isForRecipient = toAddresses.some((addr) =>
      addr?.value?.some(
        (v) => v.address?.toLowerCase() === recipientEmail.toLowerCase()
      )
    );

    if (!isForRecipient) continue;

    console.log("📧 Found a message for the test recipient");

    const body = parsed.text || parsed.html || "";
    const code = extractVerificationCode(body);
    if (code) return code;
  }

  return null;
}

/**
 * Extracts a verification code from email body text.
 * Handles common Entra External ID patterns.
 */
function extractVerificationCode(body: string): string | null {
  // Common patterns:
  // "Verification code: 123456"
  // "Your code is: 123456"
  // "Enter code: 123456"
  // "OTP: 123456"
  const patterns = [
    /(?:verification|verify|confirmation)\s*(?:code|number)[\s:]*(\d{4,8})/i,
    /(?:your|the)\s*code\s*(?:is)?[\s:]*(\d{4,8})/i,
    /(?:enter|use)\s*(?:this)?\s*code[\s:]*(\d{4,8})/i,
    /(?:otp|one.?time)[\s:]*(\d{4,8})/i,
    /(?:code|pin)[\s:]+(\d{4,8})/i,
    // Standalone 6-8 digit code on its own line
    /^\s*(\d{6,8})\s*$/m,
  ];

  for (const pattern of patterns) {
    const match = body.match(pattern);
    if (match?.[1]) return match[1];
  }

  return null;
}
