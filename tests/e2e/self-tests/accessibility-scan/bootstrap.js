// ============================================================================
// Bootstrap for the accessibility scan self-test verifier
// ============================================================================
// Preloaded by `npm run test:accessibility-scan-selftest` before verify.ts
// (and before TypeScript support is registered), in this order:
//   1. installs the load guard, so nothing loaded afterwards (including
//      modules ts-node preloads) can be the suite's support code or dotenv,
//      and refuses to run if it cannot;
//   2. refuses to run when Playwright would launch on a remote grid, or
//      would write its debugging output, or when a TS_NODE_* setting other
//      than TS_NODE_PROJECT would change how ts-node runs (e.g. TS_NODE_DEBUG
//      prints local module paths);
//   3. registers ts-node with the self-test's own tsconfig, so neither
//      TS_NODE_PROJECT nor a tsconfig found elsewhere can select another one.
// Each refusal prints a fixed message alone. The guard covers only modules
// loaded through Node's CommonJS loader. Other --require preloads in
// NODE_OPTIONS load before this file (the guard refuses to install after
// support code or dotenv), and --import preloads run after it; neither is
// under its control. Nor is Node's own NODE_DEBUG output, which starts
// before it.
// ============================================================================

const fs = require("node:fs");
const path = require("node:path");
const { installLoadGuard, LOAD_GUARD_MESSAGE, WRONG_ROOT_MESSAGE } = require("./load-guard");

// A refusal prints its fixed message alone and stops. A thrown error would
// also print this file's path and stack, which name the checkout.
function refuse(message) {
  fs.writeSync(2, `${message}\n`);
  process.exit(1);
}

// The guard refuses to install, with a fixed message, when support code or
// dotenv already loaded (e.g. through NODE_OPTIONS) or the root is wrong.
const GUARD_NOT_INSTALLED = "The accessibility scan self-test could not install its load guard.";
try {
  installLoadGuard(path.resolve(__dirname, "..", ".."));
} catch (error) {
  const fixed = [LOAD_GUARD_MESSAGE, WRONG_ROOT_MESSAGE];
  refuse(error instanceof Error && fixed.includes(error.message) ? error.message : GUARD_NOT_INSTALLED);
}

// Playwright launches on a remote grid when these are set in the launching
// process, and the verifier launches browsers itself (names only, never values).
const REMOTE_BROWSER_ENV = [
  "SELENIUM_REMOTE_URL",
  "SELENIUM_REMOTE_HEADERS",
  "SELENIUM_REMOTE_CAPABILITIES",
];
const remoteBrowserSettings = REMOTE_BROWSER_ENV.filter((name) => process.env[name] !== undefined);
if (remoteBrowserSettings.length > 0) {
  refuse(`Unset ${remoteBrowserSettings.join(", ")}: the accessibility scan self-test never uses a remote browser.`);
}

// Playwright's debugging output records raw page data (full axe results,
// markup, addresses), and PWDEBUG also shows the browser. The verifier scans
// pages in this process, so these must not reach it (names only, never values).
// Playwright also reads PWDEBUG from npm's config, which `npm run` exports.
const PLAYWRIGHT_DEBUG_ENV = ["DEBUG", "DEBUG_FILE", "PWDEBUG", "npm_config_pwdebug", "npm_package_config_pwdebug"];
const debugSettings = PLAYWRIGHT_DEBUG_ENV.filter((name) => process.env[name] !== undefined);
if (debugSettings.length > 0) {
  refuse(`Unset ${debugSettings.join(", ")}: the accessibility scan self-test runs without Playwright's debugging output.`);
}

// ts-node reads its TS_NODE_* settings when it loads, and the registration
// below fixes only the project. The rest could print local module paths
// (TS_NODE_DEBUG), log type errors instead of failing (TS_NODE_LOG_ERROR) or
// load another compiler, so they must not reach it. TS_NODE_PROJECT is
// overridden instead. Any letter case, because Windows variables ignore it
// (names only, never values).
const TS_NODE_PREFIX = "TS_NODE_";
const TS_NODE_OVERRIDDEN = "TS_NODE_PROJECT";
const tsNodeSettings = Object.keys(process.env).filter((name) => {
  const upper = name.toUpperCase();
  return upper.startsWith(TS_NODE_PREFIX) && upper !== TS_NODE_OVERRIDDEN;
});
if (tsNodeSettings.length > 0) {
  refuse(`Unset ${tsNodeSettings.join(", ")}: the accessibility scan self-test uses only its own TypeScript settings.`);
}

require("ts-node").register({
  project: path.join(__dirname, "tsconfig.json"),
  skipProject: false,
});
