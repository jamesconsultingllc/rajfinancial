// ============================================================================
// Known accessibility findings: offline unit tests (AB#441)
// ============================================================================
// Synthetic axe results only: no browser or network.
// Run from tests/e2e: node --require ts-node/register --test unit/known-accessibility-findings.test.ts
// ============================================================================

import { describe, it } from "node:test";
import assert from "node:assert/strict";
import { withoutKnownFindings } from "../support/helpers/accessibility-scan";

const node = (target: string) => ({ target: [target] });
const results = () => ({
  violations: [
    { id: "color-contrast", impact: "serious", nodes: [node("#known"), node("#new")] },
    { id: "label", impact: "critical", nodes: [node("#known")] },
  ],
  passes: [],
  incomplete: [],
  inapplicable: [],
});
const isKnown = async (target: string) => target === "#known";

describe("withoutKnownFindings", () => {
  it("removes only the listed rule on the listed elements", async () => {
    const { results: filtered, excluded } = await withoutKnownFindings(results(), isKnown);
    const after = filtered as ReturnType<typeof results>;

    assert.deepEqual(after.violations.map((v) => [v.id, v.nodes.map((n) => n.target[0])]), [
      ["color-contrast", ["#new"]],
      ["label", ["#known"]],
    ]);
    assert.equal(excluded, 1);
  });

  it("keeps a rule reported when every element it failed on is known", async () => {
    const input = results();
    input.violations[0].nodes = [node("#known")];
    const { results: filtered } = await withoutKnownFindings(input, isKnown);
    const after = filtered as { violations: { id: string }[]; inapplicable: { id: string }[] };

    assert.deepEqual(after.violations.map((v) => v.id), ["label"]);
    assert.deepEqual(after.inapplicable.map((r) => r.id), ["color-contrast"]);
  });

  it("does not also call an emptied rule inapplicable when it ran elsewhere", async () => {
    for (const group of ["passes", "incomplete"] as const) {
      const input = { ...results(), [group]: [{ id: "color-contrast", nodes: [node("#other")] }] };
      input.violations[0].nodes = [node("#known")];
      const { results: filtered } = await withoutKnownFindings(input, isKnown);

      assert.deepEqual((filtered as { inapplicable: unknown[] }).inapplicable, []);
    }
  });

  it("leaves a node inside a frame or shadow root, and malformed results, to the scan", async () => {
    const input = results();
    input.violations[0].nodes = [{ target: ["#frame", "#known"] }];
    const { excluded } = await withoutKnownFindings(input, isKnown);

    assert.equal(excluded, 0);
    assert.deepEqual(await withoutKnownFindings("nonsense", isKnown), { results: "nonsense", excluded: 0 });
  });
});
