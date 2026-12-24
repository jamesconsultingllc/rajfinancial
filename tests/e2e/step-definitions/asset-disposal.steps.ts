// ============================================================================
// Mark an asset as sold or disposed, and restore it (AB#1306)
// ============================================================================
// The assets are added and deleted as in the other @assets steps.
// ============================================================================

import { Given, When, Then } from "@cucumber/cucumber";
import { expect, Locator } from "@playwright/test";
import { CustomWorld } from "../support/world";
import { withSafeFailure } from "../support/helpers/safe-diagnostics";
import {
  addAsset, assetLink, assetMenu, assets, exactly, isListed, myAsset,
} from "../support/helpers/assets";

/** The dialog's date box takes `yyyy-mm-dd`; the pages show `mm/dd/yyyy`. */
const isoDate = (shown: string) => shown.replace(/^(\d\d)\/(\d\d)\/(\d{4})$/, "$3-$1-$2");

const disposeDialog = (world: CustomWorld) => world.page.getByRole("dialog", exactly(assets.actions.dispose));
const restoreDialog = (world: CustomWorld) =>
  world.page.getByRole("alertdialog", exactly(assets.disposal.restoreTitle));
const notice = (world: CustomWorld) => world.page.getByRole("region", exactly(assets.disposal.badge));
const dateBox = (dialog: Locator) => dialog.getByLabel(assets.disposal.date, { exact: true });

/** Opens the dialog from whichever menu is for the scenario's asset, and sends the date. */
async function markAsSold(world: CustomWorld, date: string) {
  await assetMenu(world, myAsset(world)).click();
  await world.page.getByRole("menuitem", exactly(assets.actions.dispose)).click();
  const dialog = disposeDialog(world);
  await dateBox(dialog).fill(isoDate(date));
  await dialog.getByRole("button", exactly(assets.actions.dispose)).click();
}

/** The count and value cards; with no active asset there are none, which counts as zero. */
async function totals(world: CustomWorld) {
  const number = async (label: string) => {
    const card = world.page.getByText(label, { exact: true }).locator("xpath=following-sibling::p[1]");
    return (await card.count()) ? Number((await card.innerText()).replace(/[^0-9.-]/g, "")) : 0;
  };
  return { count: await number(assets.summary.count), value: await number(assets.summary.totalValue) };
}

async function expectTotals(world: CustomWorld, count: number, value: number) {
  await expect.poll(() => totals(world)).toEqual({ count, value });
}

const noted = (world: CustomWorld) => world.get<{ count: number; value: number }>("totals");

Given("I have added an asset of my own worth {string}", async function (this: CustomWorld, value: string) {
  await addAsset(this, "Other", { value });
});

Given("I have added an asset of my own bought on {string}", async function (this: CustomWorld, date: string) {
  await addAsset(this, "Other", { purchased: date });
});

Given("I note my totals", async function (this: CustomWorld) {
  await withSafeFailure("Reading the totals", async () => {
    await this.page.waitForLoadState("networkidle");
    await expect(this.page.getByText(assets.summary.count, { exact: true })).toBeVisible();
    this.set("totals", await totals(this));
  });
});

When("I mark my asset as sold from the list on {string}", async function (this: CustomWorld, date: string) {
  await withSafeFailure("Marking the asset from the list", async () => {
    await markAsSold(this, date);
    await expect(disposeDialog(this)).toHaveCount(0);
  });
});

// Also used where the change is refused, so it does not wait for the dialog to close.
When("I mark my asset as sold on {string}", async function (this: CustomWorld, date: string) {
  await withSafeFailure("Marking the asset from its page", () => markAsSold(this, date));
});

When("I return to the Assets page", async function (this: CustomWorld) {
  await withSafeFailure("Returning to the list", async () => {
    await expect(this.page.getByRole("dialog")).toHaveCount(0);
    await this.page.getByRole("link", exactly("Assets")).first().click();
    await expect(this.page.getByRole("heading", { level: 1, ...exactly(assets.page.heading) })).toBeVisible();
  });
});

Then("my asset is not among the active assets", async function (this: CustomWorld) {
  expect(await isListed(this, myAsset(this), "active")).toBe(false);
});

Then("my asset is among the active assets", async function (this: CustomWorld) {
  expect(await isListed(this, myAsset(this), "active")).toBe(true);
});

Then("my asset is listed as sold or disposed", async function (this: CustomWorld) {
  const name = myAsset(this);
  expect(await isListed(this, name, "disposed")).toBe(true);
  // The nearest block around the asset's link that shows the badge is its card.
  const card = assetLink(this, name)
    .locator("xpath=ancestor::div[contains(concat(' ', @class, ' '), ' relative ')][1]");
  await expect(card).toContainText(assets.disposal.badge);
});

Then("my totals are lower by my asset worth {string}", async function (this: CustomWorld, value: string) {
  await expectTotals(this, noted(this).count - 1, noted(this).value - Number(value));
});

Then("my totals are as I noted them", async function (this: CustomWorld) {
  await expectTotals(this, noted(this).count, noted(this).value);
});

Then("its page shows that it was sold on {string}", async function (this: CustomWorld, date: string) {
  await expect(notice(this)).toContainText(date);
});

Then("its page no longer shows that it was sold", async function (this: CustomWorld) {
  await expect(this.page.getByRole("textbox", { name: /^Name/ })).toHaveValue(myAsset(this));
  await expect(notice(this)).toHaveCount(0);
});

When("I choose to restore it", async function (this: CustomWorld) {
  await withSafeFailure("Choosing to restore", async () => {
    // From the list's "sold or disposed" view the link opens the asset's page.
    await assetMenu(this, myAsset(this)).click();
    await this.page.getByRole("menuitem", exactly(assets.actions.restore)).click();
  });
});

Then("I am warned that the sale details are removed", async function (this: CustomWorld) {
  await expect(restoreDialog(this)).toContainText("permanently removed");
});

When("I confirm the restore", async function (this: CustomWorld) {
  await withSafeFailure("Restoring", async () => {
    await restoreDialog(this).getByRole("button", exactly(assets.actions.restore)).click();
    await expect(restoreDialog(this)).toHaveCount(0);
  });
});

Then("the date is refused as before the purchase date", async function (this: CustomWorld) {
  const dialog = disposeDialog(this);
  await expect(dialog.getByText(assets.disposal.beforePurchase)).toBeVisible();
  await expect(dateBox(dialog)).toHaveAttribute("aria-invalid", "true");
  await expect(dateBox(dialog)).toBeFocused();
});

When("I cancel marking it", async function (this: CustomWorld) {
  await withSafeFailure("Cancelling", () =>
    disposeDialog(this).getByRole("button", exactly(assets.disposal.cancel)).click());
});

// The server refuses the change because it is sent with a version it no longer has.
When("my copy of the asset is out of date when I mark it", async function (this: CustomWorld) {
  await withSafeFailure("Sending an old version", () =>
    this.page.route(url => url.pathname.endsWith("/dispose"), route =>
      route.fallback({ headers: { ...route.request().headers(), "if-match": '"0000000000000000"' } })));
});

Then("I am told that the asset changed after I opened it", async function (this: CustomWorld) {
  await expect(disposeDialog(this).getByRole("alert")).toContainText("changed after you opened it");
});

When("I load the latest from the dialog", async function (this: CustomWorld) {
  await withSafeFailure("Loading the latest", async () => {
    await disposeDialog(this).getByRole("button", exactly(assets.deleteDialog.loadLatest)).click();
    await expect(disposeDialog(this)).toHaveCount(0);
  });
});
