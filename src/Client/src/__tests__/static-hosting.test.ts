import { readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";

const root = process.cwd();
const read = (file: string) => readFileSync(path.join(root, file), "utf8");
const exclusions: string[] = JSON.parse(read("public/staticwebapp.config.json")).navigationFallback.exclude;
const excludedFolders = exclusions.filter((pattern) => pattern.endsWith("/*")).map((pattern) => pattern.slice(1, -2));
const pageFolders = [...read("src/App.tsx").matchAll(/path="\/?([a-z][^"/:]*)/g)].map((match) => match[1]);

describe("static hosting", () => {
  it("returns the app for every page address", () => {
    expect(pageFolders).toContain("assets");
    expect(pageFolders.filter((folder) => excludedFolders.includes(folder))).toEqual([]);
  });

  it("keeps a missing built file a 404 instead of returning the app", () => {
    const builtFiles = /assetsDir: "([^"]+)"/.exec(read("vite.config.ts"))?.[1];
    expect(excludedFolders).toContain(builtFiles);
  });
});
