// ============================================================================
// E2E Test Configuration
// ============================================================================
// Loads settings from environment variables and .env file.
// ============================================================================

import * as dotenv from "dotenv";
import * as path from "path";

// Every option is passed so no DOTENV_* variable can change how the file loads.
const loaded = dotenv.config({
  path: path.resolve(__dirname, "../.env"),
  encoding: "utf8",
  fast: false,
  override: false,
  debug: false,
  quiet: true,
});
// A missing file is normal. dotenv's own error names the path, so it is not kept.
if (loaded.error && (loaded.error as NodeJS.ErrnoException).code !== "ENOENT") {
  throw new Error("Could not load the e2e .env file.");
}

export interface TestUserConfig {
  email: string;
  password?: string;
  storageStatePath?: string;
}

export const config = {
  baseUrl: process.env.BASE_URL || "https://localhost:8080",

  browser: (process.env.BROWSER || "chromium") as
    | "chromium"
    | "firefox"
    | "webkit",

  headed: process.env.HEADED === "true",

  /** Test users keyed by role */
  testUsers: {
    Client: {
      email: "test-client@rajfinancialdev.onmicrosoft.com",
      password: process.env.TEST_CLIENT_PASSWORD,
      storageStatePath: process.env.TEST_CLIENT_STORAGE_STATE,
    },
    Administrator: {
      email: "test-admin@rajfinancialdev.onmicrosoft.com",
      password: process.env.TEST_ADMINISTRATOR_PASSWORD,
      storageStatePath: process.env.TEST_ADMINISTRATOR_STORAGE_STATE,
    },
  } as Record<string, TestUserConfig>,

  imap: {
    host: process.env.IMAP_HOST,
    port: parseInt(process.env.IMAP_PORT || "993", 10),
    username: process.env.IMAP_USERNAME,
    password: process.env.IMAP_PASSWORD,
  },
};
