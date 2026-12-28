import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";

const css = readFileSync(resolve(__dirname, "index.css"), "utf8");

describe("reduced motion", () => {
  it("stops pop-up layers from sliding and zooming", () => {
    const rule = /@media \(prefers-reduced-motion: reduce\) \{([\s\S]*?)\n {2}\}/.exec(css)?.[1] ?? "";
    for (const role of ["dialog", "alertdialog", "listbox", "menu"]) expect(rule).toContain(`[role="${role}"]`);
    expect(rule).toContain("animation: none !important");
    expect(rule).toContain("transition: none !important");
  });
});
