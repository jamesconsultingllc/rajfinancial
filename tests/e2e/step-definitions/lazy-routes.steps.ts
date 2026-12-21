import { Then, When } from "@cucumber/cucumber";
import { expect, type Page, type Route } from "@playwright/test";
import { config } from "../support/config";
import { CustomWorld } from "../support/world";
import routes from "../../../src/Client/src/locales/en/routes.json";

// Vite's lowercase index entry must load; hold only the page, in dev or production.
const homeModule = /^\/(?:src\/pages\/Index\.tsx|assets\/Index-[\w-]+\.js)$/;
const home = new URL("/", config.baseUrl);
const heldModule = "heldHomeModule";
const requests = "homeRequests";
const downloadTimeoutMs = 15_000;

When("I open the home page with its page module held back", async function (this: CustomWorld) {
  const documents: string[] = [];
  this.set(requests, documents);
  await this.context.route("**/*", route => {
    const request = route.request();
    const url = new URL(request.url());
    if (request.isNavigationRequest() || request.method() !== "GET") {
      documents.push(request.method() === "GET" && url.href === home.href ? "home GET" : "unexpected");
    }
    if (url.origin !== home.origin || request.method() !== "GET") return route.abort();
    return route.continue();
  });
  await this.page.route(url => url.origin === home.origin && homeModule.test(url.pathname),
    route => this.set(heldModule, route), { times: 1 });
  await this.page.goto(home.href, { waitUntil: "commit" });
  await expect.poll(() => Boolean(this.state[heldModule]), { timeout: downloadTimeoutMs }).toBe(true);
});

Then("a localized status announces that the page is loading", async function (this: CustomWorld) {
  const status = this.page.getByRole("status").filter({ hasText: routes.loading });
  await expect(status).toBeVisible();
  await expect(status).toHaveAttribute("aria-live", "polite");
});

When("the home page module finishes downloading", async function (this: CustomWorld) {
  await this.get<Route>(heldModule).continue();
});

When("the home page module fails to load", async function (this: CustomWorld) {
  await this.get<Route>(heldModule).abort("failed");
});

Then("a localized page load error hides technical details", async function (this: CustomWorld) {
  await expect(this.page.getByRole("alert")).toHaveText(routes.loadFailed);
  await expect(this.page).toHaveTitle(routes.loadFailed);
  await expect(this.page.locator("body")).not.toContainText(/https?:\/\/|\.js\b|\.tsx\b|TypeError/);
  await expect(this.page.getByText(routes.loading)).toHaveCount(0);
});

async function skipToMain(page: Page) {
  await page.keyboard.press("Tab");
  await expect(page.getByRole("link", { name: routes.skip })).toBeFocused();
  await page.keyboard.press("Enter");
  await expect(page.getByRole("main")).toBeFocused();
}

When("I skip to the loading content using the keyboard", async function (this: CustomWorld) {
  await skipToMain(this.page);
});

Then("focus stays on the loaded main content", async function (this: CustomWorld) {
  await expect(this.page.getByRole("main")).toBeFocused();
});

When("I use the keyboard to follow the recovery link", async function (this: CustomWorld) {
  const link = this.page.getByRole("link", { name: routes.home });
  await expect(link).toHaveAttribute("href", "/");
  await skipToMain(this.page);
  await this.page.keyboard.press("Tab");
  await expect(link).toBeFocused();
  const [navigation] = await Promise.all([
    this.page.waitForRequest(request => request.isNavigationRequest() && request.url() === home.href),
    this.page.keyboard.press("Enter"),
  ]);
  expect(await navigation.headerValue("referer") === null).toBe(true);
});

Then("the landing page replaces the loading status", async function (this: CustomWorld) {
  await expect(this.page.getByRole("main").getByRole("heading", {
    level: 1, name: /take control of your financial future/i,
  })).toBeVisible();
  await expect(this.page.getByRole("alert")).toHaveCount(0);
  await expect(this.page.getByText(routes.loading)).toHaveCount(0);
});

Then("recovery made a fresh home request without submitting data", function (this: CustomWorld) {
  expect(this.get<string[]>(requests)).toEqual(["home GET", "home GET"]);
});
