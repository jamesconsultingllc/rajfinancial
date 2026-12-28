import { describe, expect, it } from "vitest";
import config from "../../public/staticwebapp.config.json";

/** Static Web Apps wildcards: `*` and one `{a,b}` group. */
function matches(pattern: string, path: string) {
  const source = pattern
    .replace(/[.+^$()|[\]\\]/g, "\\$&")
    .replace(/\{([^}]*)\}/g, (_, list: string) => `(?:${list.split(",").join("|")})`)
    .replace(/\*/g, ".*");
  return new RegExp(`^${source}$`).test(path);
}

const excluded = (path: string) => config.navigationFallback.exclude.some(p => matches(p, path));

describe("Static Web Apps navigation fallback", () => {
  it.each(["/assets", "/assets/new", "/assets/3f2a/edit"])("serves the app for %s", path => {
    expect(excluded(path)).toBe(false);
  });

  it.each(["/assets/index-a1B2.js", "/assets/index-a1B2.css", "/assets/logo-9.svg", "/assets/logo.png",
    "/assets/inter.woff2", "/api/assets", "/favicon.ico"])("keeps %s out of the fallback", path => {
    expect(excluded(path)).toBe(true);
  });
});
