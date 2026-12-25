// ============================================================================
// Assets a scenario adds for itself
// ============================================================================
// Each has a name of its own and is remembered in the scenario's state, so that
// the @assets clean-up hook can delete it however the scenario ends.
// ============================================================================

import { expect } from "@playwright/test";
import assets from "../../../../src/Client/src/locales/en/assets.json";
import { CustomWorld } from "../world";
import { withSafeFailure } from "./safe-diagnostics";

export { assets };

export const exactly = (name: string) => ({ name, exact: true });

export type ListView = "active" | "disposed" | "all";

/** The names of the assets this scenario added, or is about to. */
export const mine = (world: CustomWorld) => (world.state.assets ??= []) as string[];

export function newName(world: CustomWorld): string {
  const name = `E2E ${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 8)}`;
  mine(world).push(name);
  return name;
}

export function myAsset(world: CustomWorld): string {
  const [name] = mine(world);
  if (!name) throw new Error("This scenario has not added an asset.");
  return name;
}

export const assetLink = (world: CustomWorld, name: string) => world.page.getByRole("link", exactly(name));
export const loadMore = (world: CustomWorld) => world.page.getByRole("button", exactly(assets.list.loadMore));
export const assetMenu = (world: CustomWorld, name: string) =>
  world.page.getByRole("button", exactly(assets.actions.moreActionsFor.replace("{{name}}", name)));

export async function addAsset(
  world: CustomWorld,
  type: "Other" | "BankAccount",
  { value = "50", purchased }: { value?: string; purchased?: string } = {},
) {
  await withSafeFailure("Adding an asset", async () => {
    const name = newName(world);
    await world.page.getByRole("link", exactly(assets.page.addAsset)).click();
    await world.page.getByRole("link", exactly(assets.types[type])).click();
    await world.page.getByRole("textbox", { name: /^Name/ }).fill(name);
    await world.page.getByRole("textbox", { name: /^Current value/ }).fill(value);
    if (type === "BankAccount") {
      await world.page.getByRole("combobox", { name: /Account type/ }).click();
      await world.page.getByRole("option").first().click();
    }
    if (purchased) {
      const date = world.page.getByRole("textbox", { name: /^Purchase date/ });
      // For some types the section starts closed.
      if (!(await date.isVisible())) {
        await world.page.getByRole("button", { name: assets.editor.sections.purchase }).click();
      }
      await date.fill(purchased);
    }
    await world.page.getByRole("button", exactly(assets.editor.add)).click();
    await expect(assetLink(world, name)).toBeFocused();
  });
}

export async function deleteFromPage(world: CustomWorld, name: string) {
  await assetMenu(world, name).click();
  await world.page.getByRole("menuitem", exactly(assets.actions.delete)).click();
  await world.page.getByRole("alertdialog").getByRole("button", exactly(assets.actions.delete)).click();
  await expect(world.page.getByRole("heading", { level: 1, ...exactly(assets.page.heading) })).toBeVisible();
}

/** Until an asset or a message that there is none is on screen, the list is still loading. */
export async function listLoaded(world: CustomWorld) {
  await world.page.waitForLoadState("networkidle");
  await expect(world.page.locator("main [data-asset-id], main h2").first()).toBeVisible();
}

/** Chooses which assets the list shows, and waits for them. */
export async function showView(world: CustomWorld, view: ListView) {
  const choice = world.page.getByRole("combobox", exactly(assets.views.label));
  // Choosing the view already shown changes nothing and is not announced, so leave it first.
  if ((await choice.inputValue()) === view) await choice.selectOption(view === "all" ? "active" : "all");
  await choice.selectOption(view);
  // Filtering happens inside the page, where the network is idle at once: the announcement
  // names the view only when its list is there.
  await expect(world.page.getByTestId("list-status")).toContainText(assets.views[view]);
  await expect(world.page.locator("main [data-asset-id], main h2").first()).toBeVisible();
}

/** The button that opens the categories; its name starts with its label. */
const categories = (world: CustomWorld) =>
  world.page.getByRole("button", { name: new RegExp(`^${assets.categories.label}`) });

/** Leaves only the given category chosen. */
export async function showOnly(world: CustomWorld, category: string) {
  await categories(world).click();
  await world.page.getByRole("menuitemcheckbox", { name: assets.categories.all, exact: true }).click();
  await world.page.getByRole("menuitemcheckbox", { name: category, exact: true }).click();
  await world.page.keyboard.press("Escape");
}

/** Finds the asset in the list, loading further pages if need be. */
export async function isListed(world: CustomWorld, name: string, view?: ListView): Promise<boolean> {
  const link = assetLink(world, name);
  const more = loadMore(world);
  const reading = world.page.getByRole("button", exactly(assets.list.loadingMore));
  const shown = world.page.locator("main [data-asset-id]");
  await expect(world.page.getByRole("link", exactly(assets.page.addAsset))).toBeVisible();
  await expect(categories(world)).toBeVisible();
  await listLoaded(world);
  if (view) await showView(world, view);
  while (!(await link.isVisible()) && (await more.isVisible())) {
    const before = await shown.count();
    await more.click();
    // Until the page has arrived, the button is renamed; after the last one it is gone.
    await expect.poll(async () =>
      (await shown.count()) > before || (await more.or(reading).count()) === 0).toBe(true);
  }
  return link.isVisible();
}
