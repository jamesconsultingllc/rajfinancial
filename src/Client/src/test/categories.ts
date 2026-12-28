import { screen } from "@testing-library/react";
import type { UserEvent } from "@testing-library/user-event";

/** The button that opens the list of categories. */
export const categoriesButton = () => screen.getByRole("button", { name: /^Categories/ });

/** Opens the categories, ticks or clears the named ones, and closes them again. */
export async function toggleCategories(user: UserEvent, ...names: string[]) {
  await user.click(categoriesButton());
  for (const name of names) await user.click(screen.getByRole("menuitemcheckbox", { name }));
  await user.keyboard("{Escape}");
}
