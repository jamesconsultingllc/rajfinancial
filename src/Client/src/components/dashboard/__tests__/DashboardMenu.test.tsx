import { describe, expect, it, vi } from "vitest";
import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import i18n from "@/lib/i18n";
import { createMockUseAuth, createTestWrapper, setMockAuthState } from "@/test/msal-mocks";
import { DashboardLayout } from "../DashboardLayout";

vi.mock("@/auth/useAuth", () => ({ useAuth: () => createMockUseAuth()() }));
vi.mock("@/hooks/use-auth-profile", () => ({ useAuthProfile: () => ({ profile: null, isLoading: false }) }));

function renderMenu(path = "/dashboard") {
  setMockAuthState({ isAuthenticated: true, roles: ["Client"] });
  render(<DashboardLayout><h1>Content</h1></DashboardLayout>, { wrapper: createTestWrapper(path) });
  return within(screen.getByTestId("sidebar"));
}

const links = (menu: ReturnType<typeof renderMenu>) =>
  menu.getAllByRole("link").map(link => [link.textContent || link.title, link.getAttribute("href")]);

const expectedLinks = [
  ["Home", "/"],
  ["Dashboard", "/dashboard"],
  ["Assets", "/assets"],
  ["Beneficiaries", "/contacts"],
  ["Settings", "/settings"],
];

describe("client menu", () => {
  it("lists exactly the pages that exist, in order, with Log out last", () => {
    const menu = renderMenu();
    expect(links(menu)).toEqual(expectedLinks);
    expect(menu.getByRole("button", { name: "Log out" })).toBeInTheDocument();
  });

  it("names its groups and keeps the headings as written", () => {
    const menu = renderMenu();
    const groups = menu.getAllByRole("group");
    expect(groups).toHaveLength(2);
    expect(groups[0]).toHaveAccessibleName("My Money");
    expect(groups[1]).toHaveAccessibleName("Planning");
    expect(within(groups[0]).getAllByRole("link").map(link => link.textContent)).toEqual(["Assets"]);
    expect(within(groups[1]).getAllByRole("link").map(link => link.textContent)).toEqual(["Beneficiaries"]);
    for (const heading of ["My Money", "Planning"]) {
      const element = menu.getByText(heading);
      expect(element).toHaveClass("text-foreground");
      expect(element).not.toHaveClass("uppercase");
    }
  });

  it("keeps group and link names when the sidebar is collapsed", async () => {
    const menu = renderMenu();
    await userEvent.click(menu.getByRole("button", { name: "Collapse sidebar" }));
    expect(menu.getByRole("group", { name: "My Money" })).toBeInTheDocument();
    expect(menu.getByRole("group", { name: "Planning" })).toBeInTheDocument();
    for (const [name, href] of expectedLinks) {
      expect(menu.getByRole("link", { name })).toHaveAttribute("href", href);
    }
    expect(menu.getByRole("button", { name: "Log out" })).toBeInTheDocument();
  });

  it.each([
    ["/dashboard", "Dashboard"],
    ["/assets", "Assets"],
    ["/contacts", "Beneficiaries"],
  ])("marks only the current page on %s", (path, name) => {
    const menu = renderMenu(path);
    const current = menu.getAllByRole("link").filter(link => link.getAttribute("aria-current") === "page");
    expect(current).toEqual([menu.getByRole("link", { name })]);
  });

  it("follows the reading order with the keyboard", async () => {
    const menu = renderMenu();
    const user = userEvent.setup();
    for (const [name] of expectedLinks) {
      await user.tab();
      expect(menu.getByRole("link", { name })).toHaveFocus();
    }
    await user.tab();
    expect(menu.getByRole("button", { name: "Log out" })).toHaveFocus();
  });

  it("takes its names from the locale files", () => {
    const original = structuredClone(i18n.getResourceBundle("en", "common"));
    i18n.addResourceBundle("en", "common", { menu: { myMoney: "Money X", assets: "Assets X" } }, true, true);
    try {
      const menu = renderMenu();
      expect(menu.getByRole("group", { name: "Money X" })).toBeInTheDocument();
      expect(menu.getByRole("link", { name: "Assets X" })).toBeInTheDocument();
    } finally {
      i18n.addResourceBundle("en", "common", original, true, true);
    }
  });
});
