// ============================================================================
// Cucumber config for the accessibility scan step self-test
// ============================================================================
// Used only by verify.ts via `--config`, so the default cucumber.js profile
// (global hooks, Entra pre-authentication, reports/) is never loaded. Loads
// the real consumer step plus self-test-only support and fixture steps.
// ============================================================================

const path = require("node:path");
const { installLoadGuard } = require("./load-guard");

// Before Cucumber loads any support code: refuse the suite's own support
// code and the .env loader, whatever a support file imports.
installLoadGuard(path.resolve(__dirname, "..", ".."));

const REPORT_ENV = "ACCESSIBILITY_SCAN_SELFTEST_REPORT";
// Settings that would send results or the browser to another machine:
// Cucumber publishes reports when either publish variable is set or
// --publish is passed, and Playwright launches on a remote grid when a
// Selenium variable is set.
const EXTERNAL_ENV = [
  "CUCUMBER_PUBLISH_TOKEN",
  "CUCUMBER_PUBLISH_ENABLED",
  "SELENIUM_REMOTE_URL",
  "SELENIUM_REMOTE_HEADERS",
  "SELENIUM_REMOTE_CAPABILITIES",
];
const PUBLISH_FLAG = "--publish";

const reportPath = process.env[REPORT_ENV];
if (!reportPath) {
  throw new Error(
    `${REPORT_ENV} must name a temporary JSON report path; run the self-test through npm run test:accessibility-scan-selftest.`
  );
}
const externalSettings = EXTERNAL_ENV.filter((name) => process.env[name] !== undefined);
if (process.argv.some((arg) => arg === PUBLISH_FLAG || arg.startsWith(`${PUBLISH_FLAG}=`))) {
  externalSettings.push(PUBLISH_FLAG);
}
if (externalSettings.length > 0) {
  throw new Error(
    `Remove ${externalSettings.join(", ")}: the accessibility scan self-test never publishes reports or uses a remote browser.`
  );
}

module.exports = {
  default: {
    requireModule: ["ts-node/register"],
    require: [
      "self-tests/accessibility-scan/support.ts",
      "self-tests/accessibility-scan/fixture.steps.ts",
      "step-definitions/accessibility-scan.steps.ts",
    ],
    paths: ["self-tests/accessibility-scan/accessibility-scan.feature"],
    // Tuple form: a Windows drive letter in "json:C:\..." is ambiguous. The
    // message stream lets the verifier prove the run itself (hooks, teardown)
    // completed even though the "Fails:" scenarios make it exit non-zero.
    // stdout always gets one formatter (progress by default). Snippets prints
    // nothing while every step is defined, so the verifier requires an empty
    // stdout: anything a step or hook prints there fails it.
    format: [
      "snippets",
      ["json", reportPath],
      ["message", `${reportPath}.ndjson`],
    ],
  },
};
