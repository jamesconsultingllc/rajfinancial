// ============================================================================
// Add and edit asset pages (AB#1299)
// ============================================================================
// Moves through the app by its own links, so that the signed-in session survives
// from step to step. Scenarios add the assets they need, under names of their own,
// and the hook below deletes them.
// ============================================================================

import { After, Given, When, Then } from "@cucumber/cucumber";
import { expect } from "@playwright/test";
import { config } from "../support/config";
import { openApp } from "../support/helpers/app-navigation";
import { CustomWorld } from "../support/world";
import { withSafeFailure } from "../support/helpers/safe-diagnostics";
import assets from "../../../src/Client/src/locales/en/assets.json";

const exactly = (name: string) => ({ name, exact: true });

/** The names of the assets this scenario added, or is about to. */
const mine = (world: CustomWorld) => (world.state.assets ??= []) as string[];

function newName(world: CustomWorld): string {
  const name = `E2E ${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 8)}`;
  mine(world).push(name);
  return name;
}

const myAsset = (world: CustomWorld) => {
  const [name] = mine(world);
  if (!name) throw new Error("This scenario has not added an asset.");
  return name;
};

const assetLink = (world: CustomWorld, name: string) => world.page.getByRole("link", exactly(name));
const loadMore = (world: CustomWorld) => world.page.getByRole("button", exactly(assets.list.loadMore));

async function addAsset(world: CustomWorld, type: "Other" | "BankAccount") {
  await withSafeFailure("Adding an asset", async () => {
    const name = newName(world);
    await world.page.getByRole("link", exactly(assets.page.addAsset)).click();
    await world.page.getByRole("link", exactly(assets.types[type])).click();
    await world.page.getByRole("textbox", { name: /^Name/ }).fill(name);
    await world.page.getByRole("textbox", { name: /^Current value/ }).fill("50");
    if (type === "BankAccount") {
      await world.page.getByRole("combobox", { name: /Account type/ }).click();
      await world.page.getByRole("option").first().click();
    }
    await world.page.getByRole("button", exactly(assets.editor.add)).click();
    await expect(assetLink(world, name)).toBeFocused();
  });
}

async function deleteFromPage(world: CustomWorld, name: string) {
  const label = assets.actions.moreActionsFor.replace("{{name}}", name);
  await world.page.getByRole("button", exactly(label)).click();
  await world.page.getByRole("menuitem", exactly(assets.actions.delete)).click();
  await world.page.getByRole("alertdialog").getByRole("button", exactly(assets.actions.delete)).click();
  await expect(world.page.getByRole("heading", { level: 1, ...exactly(assets.page.heading) })).toBeVisible();
}

/** Finds the asset in the list, loading further pages if need be. */
async function isListed(world: CustomWorld, name: string): Promise<boolean> {
  const link = assetLink(world, name);
  const more = loadMore(world);
  await expect(world.page.getByRole("link", exactly(assets.page.addAsset))).toBeVisible();
  await expect(world.page.getByRole("radio", { name: assets.filters.All })).toBeVisible();
  await world.page.waitForLoadState("networkidle");
  while (!(await link.isVisible()) && (await more.isVisible())) {
    await more.click();
    await world.page.waitForLoadState("networkidle");
  }
  return link.isVisible();
}

// Runs whether or not the scenario passed. A name that never became an asset is not listed.
After({ tags: "@assets", timeout: 120_000 }, async function (this: CustomWorld) {
  const names = mine(this);
  if (!names.length) return;
  await withSafeFailure("Deleting the scenario's assets", async () => {
    this.page.on("dialog", dialog => void dialog.accept());
    await this.page.unrouteAll({ behavior: "ignoreErrors" });
    for (const name of names) {
      await openApp(this.page);
      await this.page.getByRole("link", exactly("Assets")).first().click();
      if (!(await isListed(this, name))) continue;
      await assetLink(this, name).click();
      await deleteFromPage(this, name);
    }
  });
});

Given("I have added a bank account of my own", async function (this: CustomWorld) {
  await addAsset(this, "BankAccount");
});

Given(/^I have added (?:an|another) asset of my own$/, async function (this: CustomWorld) {
  await addAsset(this, "Other");
});

When("I delete the asset from its page", async function (this: CustomWorld) {
  await withSafeFailure("Deleting the asset", () => deleteFromPage(this, myAsset(this)));
});

Then("the Assets page no longer lists my asset", async function (this: CustomWorld) {
  expect(await isListed(this, myAsset(this))).toBe(false);
});

// The real list, asked for one asset at a time, so that two assets make two pages.
When("the list is read one asset at a time", async function (this: CustomWorld) {
  await withSafeFailure("Shortening the pages", async () => {
    await this.page.route(url => url.pathname.endsWith("/api/assets"), route => {
      const url = new URL(route.request().url());
      url.searchParams.set("limit", "1");
      return route.fallback({ url: url.href });
    });
    // A filter not looked at before is read from the server.
    await this.page.getByRole("radio", { name: assets.filters.Other }).check({ force: true });
    await expect(loadMore(this)).toBeVisible();
  });
});

When("I choose to load more", async function (this: CustomWorld) {
  await withSafeFailure("Loading more", async () => {
    this.set("listed", await this.page.locator("[data-asset-id]").count());
    await loadMore(this).click();
  });
});

Then("one more asset is listed", async function (this: CustomWorld) {
  await expect(this.page.locator("[data-asset-id]")).toHaveCount(this.get<number>("listed") + 1);
});

When("I show only {string}", async function (this: CustomWorld, type: string) {
  await withSafeFailure("Filtering the list", async () => {
    const filter = type === "Other" ? assets.filters.Other : assets.filters.RealEstate;
    await this.page.getByRole("radio", { name: filter }).check({ force: true });
  });
});

Then("my asset is listed", async function (this: CustomWorld) {
  expect(await isListed(this, myAsset(this))).toBe(true);
});

Then("my asset is not listed", async function (this: CustomWorld) {
  await expect(assetLink(this, myAsset(this))).toHaveCount(0);
});

// The server refuses the save because it is sent with a version it no longer has.
When("my copy of the asset is out of date when I save", async function (this: CustomWorld) {
  await withSafeFailure("Sending an old version", () =>
    this.page.route(url => /\/api\/assets\/[^/]+$/.test(url.pathname), route =>
      route.request().method() === "PUT"
        ? route.fallback({ headers: { ...route.request().headers(), "if-match": '"0000000000000000"' } })
        : route.fallback()));
});

Then("I am told that the asset has changed", async function (this: CustomWorld) {
  await expect(this.page.getByText(assets.errors.staleTitle)).toBeVisible();
});

When("I load the latest version", async function (this: CustomWorld) {
  await withSafeFailure("Loading the latest version", () =>
    this.page.getByRole("button", exactly(assets.errors.loadLatest)).click());
});

Given("I am on the Assets page", async function (this: CustomWorld) {
  await withSafeFailure("Opening the Assets page", async () => {
    await this.page.getByRole("link", exactly("Assets")).first().click();
    await expect(this.page.getByRole("heading", { level: 1, ...exactly(assets.page.heading) })).toBeVisible();
  });
});

When("I choose to add an asset of type {string}", async function (this: CustomWorld, type: string) {
  await withSafeFailure("Choosing an asset type", async () => {
    await this.page.getByRole("link", exactly(assets.page.addAsset)).click();
    await this.page.getByRole("link", exactly(type)).click();
    await expect(this.page.getByRole("textbox", { name: /^Name/ })).toBeVisible();
  });
});

When("I follow the Add Asset button with the keyboard", async function (this: CustomWorld) {
  await withSafeFailure("Opening the add page by keyboard", async () => {
    await this.page.getByRole("link", exactly(assets.page.addAsset)).focus();
    await this.page.keyboard.press("Enter");
    await expect(this.page.getByRole("heading", { level: 1, ...exactly(assets.editor.chooseTitle) })).toBeFocused();
  });
});

When("I choose the type {string} with the keyboard", async function (this: CustomWorld, type: string) {
  await withSafeFailure("Choosing an asset type by keyboard", async () => {
    const link = this.page.getByRole("link", exactly(type));
    // The type links follow the heading, which has focus.
    for (let presses = 0; presses < 12 && !(await link.evaluate(node => node === document.activeElement)); presses++) {
      await this.page.keyboard.press("Tab");
    }
    await expect(link).toBeFocused();
    await this.page.keyboard.press("Enter");
    await expect(this.page.getByRole("textbox", { name: /^Name/ })).toBeVisible();
  });
});

When("I fill in the property's required details", async function (this: CustomWorld) {
  await withSafeFailure("Filling in the property", async () => {
    const name = newName(this);
    const box = (name: RegExp) => this.page.getByRole("textbox", { name });
    await box(/^Name/).fill(name);
    await box(/^Current value/).fill("412500");
    await this.page.getByRole("combobox", { name: /Property type/ }).click();
    await this.page.getByRole("option", exactly(assets.options.PropertyType.MultiFamily)).click();
    await box(/^Address(?! line)/).fill("100 Sample Street");
    await box(/^City/).fill("Springfield");
    await box(/^State/).fill("IL");
    await box(/^ZIP code/).fill("62701");
  });
});

When("I open my asset", async function (this: CustomWorld) {
  await withSafeFailure("Opening an asset", async () => {
    const name = myAsset(this);
    await this.page.getByRole("link", exactly(name)).click();
    await expect(this.page.getByRole("textbox", { name: /^Name/ })).toHaveValue(name);
  });
});

When("I change the current value to {string}", async function (this: CustomWorld, value: string) {
  await withSafeFailure("Changing the value", () =>
    this.page.getByRole("textbox", { name: /^Current value/ }).fill(value));
});

When("I save the asset", async function (this: CustomWorld) {
  await withSafeFailure("Saving the asset", async () => {
    const add = this.page.getByRole("button", exactly(assets.editor.add));
    await add.or(this.page.getByRole("button", exactly(assets.editor.save))).click();
  });
});

Then("the Assets page shows my asset with focus on it", async function (this: CustomWorld) {
  await expect(assetLink(this, myAsset(this))).toBeFocused();
});

Then("the card for my asset shows {string}", async function (this: CustomWorld, amount: string) {
  const name = myAsset(this);
  // The nearest block around the asset's link that shows a price is its card.
  const card = this.page.getByRole("link", exactly(name))
    .locator("xpath=ancestor::div[contains(concat(' ', @class, ' '), ' relative ')][1]");
  await expect(card).toContainText(amount);
});

Then("the current value field holds {string}", async function (this: CustomWorld, value: string) {
  await expect(this.page.getByRole("textbox", { name: /^Current value/ })).toHaveValue(value);
});

Then("an error summary with focus lists the fields to fix", async function (this: CustomWorld) {
  const summary = this.page.getByRole("group", { name: /^Fix \d+ fields? to save this asset$/ });
  await expect(summary).toBeFocused();
  await expect(summary.getByRole("link").first()).toBeVisible();
});

Then("following its first link moves focus to that field", async function (this: CustomWorld) {
  await withSafeFailure("Following a summary link", async () => {
    await this.page.getByRole("link", exactly(assets.errors.required.name)).click();
    await expect(this.page.getByRole("textbox", { name: /^Name/ })).toBeFocused();
  });
});

When("I type {string} as the asset's name", async function (this: CustomWorld, name: string) {
  await withSafeFailure("Typing the name", () => this.page.getByRole("textbox", { name: /^Name/ }).fill(name));
});

When("I go back with the browser", async function (this: CustomWorld) {
  await withSafeFailure("Going back", () => this.page.evaluate(() => window.history.back()));
});

Then("I am asked whether to leave without saving", async function (this: CustomWorld) {
  await expect(this.page.getByRole("alertdialog", exactly(assets.editor.leave.title))).toBeVisible();
});

When("I keep editing", async function (this: CustomWorld) {
  await withSafeFailure("Keeping the form open", () =>
    this.page.getByRole("button", exactly(assets.editor.leave.stay)).click());
});

Then("the asset's name is still {string}", async function (this: CustomWorld, name: string) {
  await expect(this.page.getByRole("textbox", { name: /^Name/ })).toHaveValue(name);
});

When("I open the address {string}", async function (this: CustomWorld, path: string) {
  await withSafeFailure("Opening a page by its address", () =>
    this.page.goto(new URL(path, config.baseUrl).href));
});

When("the window is {int} pixels wide", async function (this: CustomWorld, width: number) {
  await this.page.setViewportSize({ width, height: 640 });
});

Then("the page does not scroll sideways", async function (this: CustomWorld) {
  await expect.poll(() => this.page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth))
    .toBeLessThanOrEqual(0);
});
