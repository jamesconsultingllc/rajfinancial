// ============================================================================
// Add and edit asset pages (AB#1299)
// ============================================================================
// Moves through the app by its own links, so that the signed-in session and the
// sample data survive from step to step.
// ============================================================================

import { Given, When, Then } from "@cucumber/cucumber";
import { expect } from "@playwright/test";
import { config } from "../support/config";
import { CustomWorld } from "../support/world";
import { withSafeFailure } from "../support/helpers/safe-diagnostics";
import assets from "../../../src/Client/src/locales/en/assets.json";

const exactly = (name: string) => ({ name, exact: true });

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
    const box = (name: RegExp) => this.page.getByRole("textbox", { name });
    await box(/^Name/).fill("Harbor test duplex");
    await box(/^Current value/).fill("412500");
    await this.page.getByRole("combobox", { name: /Property type/ }).click();
    await this.page.getByRole("option", exactly(assets.options.PropertyType.MultiFamily)).click();
    await box(/^Address/).fill("100 Sample Street");
    await box(/^City/).fill("Springfield");
    await box(/^State/).fill("IL");
    await box(/^ZIP code/).fill("62701");
  });
});

When("I open the asset {string}", async function (this: CustomWorld, name: string) {
  await withSafeFailure("Opening an asset", async () => {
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

Then("the Assets page shows {string} with focus on it", async function (this: CustomWorld, name: string) {
  await expect(this.page.getByRole("link", exactly(name))).toBeFocused();
});

Then("the card for {string} shows {string}", async function (this: CustomWorld, name: string, amount: string) {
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
