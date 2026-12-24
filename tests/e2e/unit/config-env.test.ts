// ============================================================================
// support/config.ts .env loading: offline unit test
// ============================================================================
// Synthetic values only. A child process loads the real support/config.ts with
// the read of tests/e2e/.env replaced in memory, so no .env on disk is read or
// written. No browser or network.
// Run from tests/e2e: node --require ts-node/register --test unit/config-env.test.ts
// ============================================================================

import { it } from "node:test";
import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import * as path from "node:path";

const E2E_ROOT = path.resolve(__dirname, "..");
const INJECTED_URL = "https://injected.example.test";
const FILE_URL = "https://from-file.example.test";

const CHILD_SCRIPT = `
const fs = require("node:fs");
const path = require("node:path");
const envFile = path.resolve(".env");
const read = fs.readFileSync;
let served = false;
fs.readFileSync = function (file, ...rest) {
  if (typeof file === "string" && path.resolve(file) === envFile) {
    served = true;
    return "BASE_URL=${FILE_URL}\\nBROWSER=webkit\\n";
  }
  return read.call(this, file, ...rest);
};
require("ts-node/register");
const { config } = require("./support/config.ts");
process.stdout.write(JSON.stringify({ served, baseUrl: config.baseUrl, browser: config.browser }));
`;

it("keeps injected variables and prints nothing, whatever DOTENV_* asks for", () => {
  const env: NodeJS.ProcessEnv = { BASE_URL: INJECTED_URL };
  for (const name of ["PATH", "SystemRoot", "TEMP", "TMP"]) {
    env[name] = process.env[name];
  }
  for (const prefix of ["DOTENV_", "DOTENV_CONFIG_"]) {
    env[`${prefix}OVERRIDE`] = "true";
    env[`${prefix}DEBUG`] = "true";
    env[`${prefix}QUIET`] = "false";
  }

  const child = spawnSync(process.execPath, ["-e", CHILD_SCRIPT], { cwd: E2E_ROOT, env, encoding: "utf8" });

  assert.equal(child.status, 0, child.stderr);
  assert.equal(child.stderr, "");
  // Anything dotenv logged to stdout would make this more than the one object.
  assert.deepEqual(JSON.parse(child.stdout), {
    served: true,
    baseUrl: INJECTED_URL,
    // Only in the synthetic file, which shows the file was loaded.
    browser: "webkit",
  });
});
