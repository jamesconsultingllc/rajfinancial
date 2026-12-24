// ============================================================================
// support/config.ts .env loading: offline unit tests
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
const LOAD_OPTIONS = { encoding: "utf8", fast: false, override: false, debug: false, quiet: true };

const CHILD_SCRIPT = `
const fs = require("node:fs");
const path = require("node:path");
const envFile = path.resolve(".env");
const read = fs.readFileSync;
let served = false;
fs.readFileSync = function (file, options, ...rest) {
  if (typeof file === "string" && path.resolve(file) === envFile) {
    served = true;
    const code = process.env.SYNTHETIC_READ_ERROR;
    if (code) {
      throw Object.assign(new Error(code + ": synthetic failure, open '" + file + "'"), { code });
    }
    const content = Buffer.from(process.env.SYNTHETIC_ENV_FILE);
    return content.toString(typeof options === "string" ? options : options?.encoding ?? "utf8");
  }
  return read.call(this, file, options, ...rest);
};
// dotenv's two parsers give the same values, so which one was asked for can
// only be seen in the options config.ts passes.
const dotenv = require("dotenv");
const load = dotenv.config;
let options;
dotenv.config = (given) => {
  const { path: file, ...rest } = given;
  options = rest;
  return load(given);
};
require("ts-node/register");
try {
  const { config } = require("./support/config.ts");
  process.stdout.write(JSON.stringify({ served, options, baseUrl: config.baseUrl, browser: config.browser }));
} catch (error) {
  process.stdout.write(JSON.stringify({ served, error: error.message }));
}
`;

/** Loads config.ts in a child that has only these and a few system variables. */
function loadConfig(variables: NodeJS.ProcessEnv): unknown {
  const env: NodeJS.ProcessEnv = {
    SYNTHETIC_ENV_FILE: `BASE_URL=${FILE_URL}\nBROWSER=webkit\n`,
    ...variables,
  };
  for (const name of ["PATH", "SystemRoot", "TEMP", "TMP"]) {
    env[name] = process.env[name];
  }

  const child = spawnSync(process.execPath, ["-e", CHILD_SCRIPT], { cwd: E2E_ROOT, env, encoding: "utf8" });

  assert.equal(child.status, 0, child.stderr);
  assert.equal(child.stderr, "");
  // Anything dotenv logged to stdout would make this more than the one object.
  return JSON.parse(child.stdout);
}

for (const prefix of ["DOTENV_", "DOTENV_CONFIG_"]) {
  it(`keeps injected variables and prints nothing, whatever ${prefix}* asks for`, () => {
    const result = loadConfig({
      BASE_URL: INJECTED_URL,
      [`${prefix}OVERRIDE`]: "true",
      [`${prefix}DEBUG`]: "true",
      [`${prefix}QUIET`]: "false",
      [`${prefix}ENCODING`]: "utf16le",
      [`${prefix}FAST`]: "true",
    });

    assert.deepEqual(result, {
      served: true,
      baseUrl: INJECTED_URL,
      // Only in the synthetic file, which shows the file was loaded and read as UTF-8.
      browser: "webkit",
      options: LOAD_OPTIONS,
    });
  });
}

it("accepts a missing .env file", () => {
  assert.deepEqual(loadConfig({ BASE_URL: INJECTED_URL, SYNTHETIC_READ_ERROR: "ENOENT" }), {
    served: true,
    options: LOAD_OPTIONS,
    baseUrl: INJECTED_URL,
    browser: "chromium",
  });
});

it("stops on any other read failure, without the path or variable names", () => {
  assert.deepEqual(loadConfig({ SYNTHETIC_READ_ERROR: "EACCES" }), {
    served: true,
    error: "Could not load the e2e .env file.",
  });
});
