import { readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";

const read = (file: string) => readFileSync(path.join(process.cwd(), file), "utf8");
const fallback: { rewrite: string; exclude: string[] } = JSON.parse(
  read("public/staticwebapp.config.json"),
).navigationFallback;

/** Matches an address the way Static Web Apps does: * is any text and {a,b} is a choice. */
function matches(pattern: string, address: string) {
  const source = pattern
    .replace(/[.+?^$()|[\]\\]/g, "\\$&")
    .replace(/\{([^}]*)\}/g, (_, choices: string) => `(${choices.replace(/,/g, "|")})`)
    .replace(/\*/g, ".*");
  return new RegExp(`^${source}$`, "i").test(address);
}

const isExcluded = (address: string) => fallback.exclude.some((pattern) => matches(pattern, address));

const pages = [...read("src/App.tsx").matchAll(/<Route\s+path="(\/[^"]*)"/g)].map((match) =>
  match[1].replace(/:\w+/g, "example").replace(/\*/g, "example"),
);

const settingsPages = [...read("src/pages/Settings.tsx").matchAll(/\bid: "([a-z-]+)"/g)].map(
  (match) => `/settings/${match[1]}`,
);

describe("static hosting", () => {
  it("returns the app for every page address", () => {
    expect(fallback.rewrite).toBe("/index.html");
    expect(settingsPages).toContain("/settings/profile");
    expect(pages).toEqual(expect.arrayContaining(["/assets", "/contacts", "/admin/dashboard"]));
    expect([...pages, ...settingsPages, "/assets/new", "/assets/example/edit"].filter(isExcluded)).toEqual([]);
  });

  it("keeps a missing built file a 404, also from before the files moved out of /assets", () => {
    const builtFiles = /assetsDir: "([^"]+)"/.exec(read("vite.config.ts"))?.[1];
    const files = [`/${builtFiles}/index-old.js`, `/${builtFiles}/logo-old.png`, "/assets/index-old.js", "/assets/index-old.css", "/assets/logo-old.png"];
    expect(files.filter((file) => !isExcluded(file))).toEqual([]);
  });
});
