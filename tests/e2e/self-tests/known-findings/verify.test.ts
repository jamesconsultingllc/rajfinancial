// ============================================================================
// Known accessibility findings in a real browser (AB#441)
// ============================================================================
// Runs the real list and the real scan against small synthetic pages, and checks
// the colors of a focused destructive menu item with the app's own style sheet.
// Offline: Chromium only, every request is answered or refused by the test.
// Run from tests/e2e: npm run test:known-findings-selftest
// ============================================================================

import { after, before, describe, it } from "node:test";
import assert from "node:assert/strict";
import * as fs from "node:fs";
import * as path from "node:path";
import { chromium, type Browser, type Page } from "playwright";
import { hasBlockingFindings, runAccessibilityScan } from "../../support/helpers/accessibility-scan";

const ORIGIN = "http://known-findings.invalid";
const CLIENT = path.resolve(__dirname, "../../../../src/Client");

// The Export tab as the list knows it: #999 on white is 2.85:1.
const EXPORT_TAB = `
  <main>
    <h1>Settings</h1><p class="text-muted-foreground">Subtitle</p>
    <nav aria-label="Settings">
      <button class="text-muted-foreground">Profile</button>
      <button class="text-muted-foreground">Subscription</button>
      <button class="text-muted-foreground">Sharing</button>
      <button class="text-muted-foreground">Notifications</button>
      <button class="text-muted-foreground">Appearance</button>
      <button aria-current="page">Export</button>
      <button class="text-destructive">Delete Account</button>
    </nav>
    <button class="hover:shadow-gold-sm">Download</button>
    EXTRA
  </main>`;

let browser: Browser;

before(async () => {
  browser = await chromium.launch();
});

after(async () => {
  await browser.close();
});

async function open(route: string, body: string, rootClass = ""): Promise<Page> {
  // axe opens a second page in the same context, so not browser.newPage().
  const page = await (await browser.newContext()).newPage();
  await page.route("**/*", (request) =>
    request.request().url() === ORIGIN + route
      ? request.fulfill({
          contentType: "text/html",
          body: `<!doctype html><html lang="en" class="${rootClass}"><head><title>t</title>
            <style>body { background: #fff } h1 { color: #000 } p, button, span { color: #999; background: #fff }</style>
            </head><body>${body}</body></html>`,
        })
      : request.abort()
  );
  await page.goto(ORIGIN + route);
  return page;
}

async function scan(body: string, rootClass = "") {
  const page = await open("/settings/export", body, rootClass);
  try {
    return await runAccessibilityScan(page, { skipKnownFindings: true });
  } finally {
    await page.context().close();
  }
}

describe("the known findings list", () => {
  it("passes a page that has exactly the listed failures", async () => {
    const summary = await scan(EXPORT_TAB.replace("EXTRA", ""));

    assert.deepEqual(summary.blocking, []);
    assert.equal(summary.knownMismatches, undefined);
    assert.equal(hasBlockingFindings(summary), false);
  });

  it("fails on a new gold button rather than hiding it", async () => {
    const summary = await scan(EXPORT_TAB.replace("EXTRA", '<button class="hover:shadow-gold-sm">New</button>'));

    assert.equal(summary.knownMismatches?.length, 1);
    assert.match(summary.knownMismatches[0], /shadow-gold-sm: expected 1, found 2/);
    assert.equal(hasBlockingFindings(summary), true);
  });

  it("fails on a stale entry, one that no longer finds its failure", async () => {
    const fixed = EXPORT_TAB.replace('<p class="text-muted-foreground">', '<p class="text-muted-foreground" style="color:#000">');
    const summary = await scan(fixed.replace("EXTRA", ""));

    assert.match(summary.knownMismatches?.[0] ?? "", /expected 1, found 0/);
    assert.equal(hasBlockingFindings(summary), true);
  });

  it("still fails on an element that is not listed", async () => {
    const summary = await scan(EXPORT_TAB.replace("EXTRA", "<span>Unlisted</span>"));

    assert.deepEqual(summary.blocking.map(({ ruleId, count }) => [ruleId, count]), [["color-contrast", 1]]);
  });

  it("skips nothing in the dark theme", async () => {
    const summary = await scan(EXPORT_TAB.replace("EXTRA", ""), "dark");

    assert.equal(summary.knownMismatches, undefined);
    assert.equal(summary.blocking[0]?.count, 9);
  });
});

const read = (file: string) => fs.readFileSync(path.join(CLIENT, "src", file), "utf8");

/**
 * The contrast of the #subject element against #surface (itself by default) in the
 * dark theme, styled by the client's own Tailwind set-up and style sheet, which
 * generates only the classes in the markup.
 */
async function darkContrast(markup: string, state: "focus" | "hover" | "rest"): Promise<number> {
  const load = (name: string) => require(require.resolve(name, { paths: [CLIENT] }));
  const config = load("tailwindcss/loadConfig")(path.join(CLIENT, "tailwind.config.ts"));
  const content = [{ raw: `<html class="dark">${markup}`, extension: "html" }];
  const compiler = load("postcss")([load("tailwindcss")({ ...config, content })]);
  const { css } = await compiler.process(read("index.css"), { from: path.join(CLIENT, "src", "index.css") });

  const page = await browser.newPage();
  try {
    await page.setContent(`<html class="dark"><head><style>${css}</style></head><body>${markup}</body></html>`);
    const subject = page.locator("#subject");
    if (state === "focus") await subject.focus();
    if (state === "hover") await subject.hover();
    await page.waitForTimeout(400); // the items' color transition
    return await subject.evaluate((element) => {
      const luminance = (color: string) => {
        const [r, g, b] = color.match(/[\d.]+/g)!.map((part) => {
          const channel = Number(part) / 255;
          return channel <= 0.04045 ? channel / 12.92 : ((channel + 0.055) / 1.055) ** 2.4;
        });
        return 0.2126 * r + 0.7152 * g + 0.0722 * b;
      };
      let surface: Element = element;
      while (getComputedStyle(surface).backgroundColor === "rgba(0, 0, 0, 0)") surface = surface.parentElement!;
      const pair = [getComputedStyle(element).color, getComputedStyle(surface).backgroundColor].map(luminance);
      return (Math.max(...pair) + 0.05) / (Math.min(...pair) + 0.05);
    });
  } finally {
    await page.close();
  }
}

/** The first class list found by the pattern, so the test follows the source. */
function classesIn(file: string, pattern: RegExp): string {
  const found = pattern.exec(read(file));
  assert.ok(found, `Classes not found in ${file}.`);
  return found[1];
}

const assertContrast = (ratio: number, atLeast: number) =>
  assert.ok(ratio >= atLeast, `contrast ${ratio.toFixed(2)}:1, needs ${atLeast}:1`);

describe("dark theme colors", () => {
  it("keeps a focused destructive menu item readable", async () => {
    const item = classesIn("components/ui/dropdown-menu.tsx", /const DropdownMenuItem =[\s\S]*?cn\(\s*"([^"]+)"/);
    const own = classesIn("pages/Contacts.tsx", /onClick=\{\(\) => onDelete\(contact\)\}\s*className="([^"]+)"/);

    assertContrast(await darkContrast(`<div id="subject" tabindex="0" class="${item} ${own}">Delete</div>`, "focus"), 4.5);
  });

  it("keeps the other focused destructive menu items readable", async () => {
    const item = classesIn("components/ui/dropdown-menu.tsx", /const DropdownMenuItem =[\s\S]*?cn\(\s*"([^"]+)"/);
    const logOut = classesIn("components/dashboard/DashboardLayout.tsx", /onClick=\{\(\) => logout\(\)\} className="(text-destructive[^"]*)"/);
    const shared = classesIn("components/assets/styles.ts", /MENU_ITEM = "([^"]+)"/);
    const asset = classesIn("pages/Assets.tsx", /className=\{cn\("(text-destructive[^"]*)", MENU_ITEM\)\}/);

    for (const own of [logOut, `${asset} ${shared}`]) {
      assertContrast(await darkContrast(`<div id="subject" tabindex="0" class="${item} ${own}">Delete</div>`, "focus"), 4.5);
    }
  });

  it("keeps a hovered delete-assignment icon visible", async () => {
    const own = classesIn(
      "components/assets/BeneficiaryAssignmentDialog.tsx",
      /className="(h-7 w-7 text-destructive[^"]*)"/
    );
    const ghost = classesIn("components/ui/button.tsx", /ghost: "([^"]+)"/);
    // As the button component merges them: the icon's hover color replaces the variant's.
    const classes = `${ghost.replace("hover:text-foreground", "")} ${own}`;

    assertContrast(await darkContrast(`<div class="bg-card"><button id="subject" class="${classes}">x</button></div>`, "hover"), 4.5);
  });

  it("makes the muted text of a dark page section near-white", async () => {
    const markup = '<section class="section-dark"><p id="subject" class="section-muted">Text</p></section>';

    assertContrast(await darkContrast(markup, "rest"), 12);
  });
});
