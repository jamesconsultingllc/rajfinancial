import { Given, Then, When } from "@cucumber/cucumber";
import { expect, type Locator } from "@playwright/test";
import en from "../../../src/Client/src/locales/en/settings.json";
import type { CustomWorld } from "../support/world";

const { appearance, profile, tabs } = en;

/** Text that only the tab's own content shows, so a step can wait for that content. */
const TAB_CONTENT: Readonly<Record<string, string>> = {
  profile: profile.personalInfo,
  subscription: en.subscription.currentPlan,
  sharing: en.sharing.inviteAdvisor,
  notifications: en.notifications.digest,
  appearance: appearance.systemDescription,
  export: en.export.requestExport,
  delete: en.delete.title,
};

const preferences = [profile.locale, profile.timezone, profile.currency];

Then("each profile preference label activates its own named combobox", async function (this: CustomWorld) {
  for (const name of preferences) {
    const trigger = this.page.getByRole("combobox", { name, exact: true });
    await expect(trigger).toBeVisible();
    await this.page.getByText(name, { exact: true }).click();
    await this.page.keyboard.press("Escape");
    await expect(trigger).toBeFocused();
  }
});

Then("changing each preference by keyboard and pointer preserves its name", async function (this: CustomWorld) {
  for (const name of preferences) {
    const trigger = this.page.getByRole("combobox", { name, exact: true });
    const original = await trigger.innerText();
    await trigger.press("Enter");
    await expect(this.page.getByRole("option", { selected: true })).toBeFocused();
    const options = this.page.getByRole("option");
    const atEnd = await options.last().innerText() === original;
    const target = atEnd ? options.first() : options.last();
    const value = await target.innerText();
    await this.page.keyboard.press(atEnd ? "Home" : "End");
    await expect(target).toBeFocused();
    await this.page.keyboard.press("Enter");
    await expect(trigger).toHaveText(value);
    await expect(trigger).toBeFocused();
    await trigger.click();
    await this.page.getByRole("option", { name: original, exact: true }).click();
    await expect(trigger).toHaveText(original);
  }
});

When("I select the light theme by pointer", async function (this: CustomWorld) {
  await this.page.getByText(appearance.light, { exact: true }).click();
  await expect(this.page.getByRole("radio", { checked: true })).toHaveAttribute("value", "light");
});

When("I tab into the theme options", async function (this: CustomWorld) {
  await this.page.getByRole("button", { name: tabs.delete, exact: true }).focus();
  await this.page.keyboard.press("Tab");
  await expect(this.page.getByRole("radio", { checked: true })).toBeFocused();
});

async function outlinedThemes(group: Locator) {
  return group.getByRole("radio").evaluateAll(radios => radios.map(radio => {
    const card = (radio as HTMLButtonElement).labels?.[0];
    if (!card) throw new Error("Theme option has no label");
    const style = getComputedStyle(card);
    return style.outlineStyle !== "none" && parseFloat(style.outlineWidth) >= 2
      && style.outlineColor !== "rgba(0, 0, 0, 0)" && card.getBoundingClientRect().width > 1;
  }));
}

Then("only the focused theme card shows a focus outline", async function (this: CustomWorld) {
  const group = this.page.getByRole("radiogroup");
  const focused = await group.getByRole("radio").evaluateAll(radios =>
    radios.map(radio => radio === document.activeElement));
  expect(focused).toContain(true);
  await expect.poll(() => outlinedThemes(group)).toEqual(focused);
});

When("I move to the dark theme with the keyboard", async function (this: CustomWorld) {
  // Radix moves focus asynchronously and selects while the arrow is held.
  await this.page.keyboard.down("ArrowRight");
  try {
    await expect(this.page.getByRole("radio", { checked: true })).toHaveAttribute("value", "dark");
  } finally {
    await this.page.keyboard.up("ArrowRight");
  }
});

Then("the dark theme notice is visible", async function (this: CustomWorld) {
  await expect(this.page.getByRole("radio", { checked: true })).toBeFocused();
  const notice = appearance.changed.replace("{{theme}}", appearance.dark);
  await expect(this.page.getByText(notice, { exact: true })).toBeVisible();
});

When("I move focus to System without selecting it", async function (this: CustomWorld) {
  await this.page.keyboard.press("Home");
  await expect(this.page.getByRole("radio", { name: appearance.system, checked: false })).toBeFocused();
  await expect(this.page.getByRole("radio", { checked: true })).toHaveAttribute("value", "dark");
});

Then("leaving the group removes the outline without changing the selection", async function (this: CustomWorld) {
  const group = this.page.getByRole("radiogroup");
  const selected = group.getByRole("radio", { checked: true });
  await this.page.getByRole("button", { name: tabs.appearance, exact: true }).focus();
  await expect(selected).not.toBeFocused();
  await expect(selected).toHaveAttribute("value", "dark");
  await expect.poll(() => outlinedThemes(group)).toEqual([false, false, false]);
});

Given("the viewport is {int} pixels wide", async function (this: CustomWorld, width: number) {
  await this.page.setViewportSize({ width, height: 900 });
});

Given(/^my system uses the (light|dark) theme$/, async function (this: CustomWorld, theme: "light" | "dark") {
  await this.page.emulateMedia({ colorScheme: theme });
});

Then(/^the (\w+) settings are shown$/, async function (this: CustomWorld, tab: string) {
  const content = TAB_CONTENT[tab];
  expect(content, `No content is listed for the '${tab}' tab.`).toBeTruthy();
  await expect(this.page.getByText(content, { exact: true }).first()).toBeVisible();
});

Then(/^the page is in the (light|dark) theme$/, async function (this: CustomWorld, theme: string) {
  await expect(this.page.locator("html")).toHaveClass(new RegExp(`\\b${theme}\\b`));
});
