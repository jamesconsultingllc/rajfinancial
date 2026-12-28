// ============================================================================
// Cucumber feature selection: offline regression tests (AB#1205)
// ============================================================================
// Plans scenarios with the real cucumber.js profile through Cucumber's
// loadConfiguration/loadSources APIs only. Nothing here loads support code,
// hooks or step definitions, starts a browser, reads credentials, touches the
// network or runs a scenario. Kept outside support/ and step-definitions/ so
// Cucumber never loads it.
// Run from tests/e2e: node --require ts-node/register --test unit/feature-selection.test.ts
// ============================================================================

import { before, describe, it } from "node:test";
import assert from "node:assert/strict";
import * as fs from "node:fs";
import * as path from "node:path";
import { loadConfiguration, loadSources } from "@cucumber/cucumber/api";

const E2E_ROOT = path.resolve(__dirname, "..");
const FEATURES_DIR = "features";
const FEATURE_EXTENSIONS = [".feature", ".feature.md"];
const TAGS_FLAG = "--tags";
const SMOKE_TAG = "@smoke";
const AUTHENTICATED_TAG = "@requires-auth";
const MISSING_FEATURE = `${FEATURES_DIR}/__missing_ab1205__.feature`;
const SUPPORT_DIRS = ["support", "step-definitions"];
const LIVE_PACKAGES = /[\\/]node_modules[\\/](dotenv|playwright|playwright-core|imapflow)[\\/]/i;

/** Planned scenario start lines, keyed by feature URI relative to tests/e2e. */
type Selection = Record<string, number[]>;

const toPosix = (p: string): string => p.split(path.sep).join("/");

/**
 * Plans CLI arguments with the default profile, through the same argument parser and
 * profile merge as `cucumber-js`, without running anything. `file: false` ignores
 * cucumber.js so the result shows Cucumber's built-in defaults instead.
 */
async function plan(argv: string[], file?: false): Promise<Selection> {
  const environment = { cwd: E2E_ROOT, env: {}, debug: false };
  const { runConfiguration } = await loadConfiguration({ file, provided: argv }, environment);
  const { plan: pickles, errors } = await loadSources(runConfiguration.sources, environment);
  const errorLocations = errors.map((error) => `${error.uri}:${error.location?.line ?? "?"}`);
  assert.deepEqual(errorLocations, [], `parse errors planning [${argv.join(" ")}]`);

  const selection: Selection = {};
  for (const pickle of pickles) {
    (selection[toPosix(pickle.uri)] ??= []).push(pickle.location.line);
  }
  for (const lines of Object.values(selection)) lines.sort((a, b) => a - b);
  return selection;
}

const pick = (source: Selection, uris: string[]): Selection =>
  Object.fromEntries(uris.map((uri) => [uri, source[uri]]));

describe("Cucumber feature selection (AB#1205)", () => {
  let full: Selection;
  let uris: string[];

  before(async () => {
    full = await plan([]);
    uris = Object.keys(full).sort();
  });

  it("plans every feature on disk, as Cucumber's own defaults do, when no path is given", async () => {
    const onDisk = fs
      .readdirSync(path.join(E2E_ROOT, FEATURES_DIR), { recursive: true, encoding: "utf8" })
      .filter((name) => FEATURE_EXTENSIONS.some((extension) => name.endsWith(extension)))
      .map((name) => toPosix(path.join(FEATURES_DIR, name)))
      .sort();

    assert.ok(onDisk.length >= 3, "expected at least three features to compare selections");
    assert.deepEqual(uris, onDisk, "a feature on disk planned no scenarios");
    assert.deepEqual(full, await plan([], false), "the profile hides or adds scenarios");
  });

  it("keeps every authenticated scenario in the full discovery", async () => {
    const authenticated = await plan([TAGS_FLAG, AUTHENTICATED_TAG]);

    assert.ok(Object.keys(authenticated).length > 0, `no ${AUTHENTICATED_TAG} scenarios planned`);
    assert.deepEqual(authenticated, await plan([TAGS_FLAG, AUTHENTICATED_TAG], false));
  });

  it("plans only the named feature for a single path", async () => {
    for (const uri of uris) {
      assert.deepEqual(await plan([uri]), pick(full, [uri]), `selecting ${uri}`);
    }
  });

  it("plans only the scenario at a feature:line path", async () => {
    const uri = uris.find((candidate) => full[candidate].length > 1);
    assert.ok(uri, "expected a feature with more than one scenario");
    const line = full[uri][1];

    assert.deepEqual(await plan([`${uri}:${line}`]), { [uri]: [line] });
  });

  it("plans exactly the union of several paths", async () => {
    const chosen = [uris[0], uris[uris.length - 1]];

    assert.deepEqual(await plan(chosen), pick(full, chosen));
  });

  it("applies a tag filter only inside the selected path", async () => {
    const tagged = await plan([TAGS_FLAG, SMOKE_TAG]);
    const uri = uris.find(
      (candidate) =>
        (tagged[candidate]?.length ?? 0) > 0 &&
        tagged[candidate].length < full[candidate].length &&
        Object.keys(tagged).some((other) => other !== candidate),
    );
    assert.ok(uri, `expected a feature with some, but not only, ${SMOKE_TAG} scenarios`);

    assert.deepEqual(await plan([uri, TAGS_FLAG, SMOKE_TAG]), pick(tagged, [uri]));
  });

  it("plans nothing for a missing feature instead of the whole suite", async () => {
    assert.equal(fs.existsSync(path.join(E2E_ROOT, MISSING_FEATURE)), false);
    assert.ok(uris.length > 0);

    assert.deepEqual(await plan([MISSING_FEATURE]), {});
  });

  // Last on purpose: node:test runs these in order, so this sees every module the plans above loaded.
  // It relies on node:test's default of one process per test file; unit/app-origin.test.ts loads support/helpers in its own.
  it("never loads support code or live-run packages while planning", () => {
    const supportRoots = SUPPORT_DIRS.map((dir) => (path.join(E2E_ROOT, dir) + path.sep).toLowerCase());
    const loaded = Object.keys(require.cache).filter(
      (file) =>
        supportRoots.some((root) => file.toLowerCase().startsWith(root)) || LIVE_PACKAGES.test(file),
    );

    assert.deepEqual(loaded, []);
  });
});
