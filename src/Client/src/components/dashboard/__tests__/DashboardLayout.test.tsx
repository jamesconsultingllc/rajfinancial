import { describe, expect, it, vi } from "vitest";
import { render, screen, within } from "@testing-library/react";
import i18n from "@/lib/i18n";
import userEvent from "@testing-library/user-event";
import { createMockUseAuth, createTestWrapper, setMockAuthState } from "@/test/msal-mocks";
import { DashboardLayout } from "../DashboardLayout";

vi.mock("@/auth/useAuth", () => ({ useAuth: () => createMockUseAuth()() }));
vi.mock("@/hooks/use-auth-profile", () => ({ useAuthProfile: () => ({ profile: null, isLoading: false }) }));

function renderAt(path: string) {
  setMockAuthState({ isAuthenticated: true, roles: ["Client"] });
  return render(<DashboardLayout><h1>Content</h1></DashboardLayout>, { wrapper: createTestWrapper(path) });
}

describe("DashboardLayout", () => {
  it("starts with a skip link that moves focus to main", async () => {
    renderAt("/assets");
    const user = userEvent.setup();
    await user.tab();
    const skip = screen.getByRole("link", { name: "Skip to main content" });
    expect(skip).toHaveFocus();
    await user.keyboard("{Enter}");
    expect(screen.getByRole("main")).toHaveFocus();
  });

  it.each(["/assets", "/assets/new", "/assets/abc/edit"])("marks Assets as the current page on %s", path => {
    renderAt(path);
    expect(screen.getByRole("link", { name: "Assets" })).toHaveAttribute("aria-current", "page");
    expect(screen.getByRole("link", { name: "Dashboard" })).not.toHaveAttribute("aria-current");
  });

  it("does not mark Assets on a page that only starts with the same letters", () => {
    renderAt("/assets-report");
    expect(screen.getByRole("link", { name: "Assets" })).not.toHaveAttribute("aria-current");
  });

  const openDrawer = async () => {
    renderAt("/assets");
    const user = userEvent.setup();
    const toggle = screen.getByTestId("mobile-menu-toggle");
    await user.click(toggle);
    return { user, toggle, content: screen.getByRole("main").parentElement! };
  };

  it("takes the page behind the open drawer out of reach and moves focus inside", async () => {
    const { content } = await openDrawer();
    expect(content).toHaveAttribute("inert");
    const close = within(screen.getByTestId("sidebar")).getByRole("button", { name: "Close menu" });
    expect(close).toHaveFocus();
  });

  it.each(["Escape", "the close button"])("closes the drawer with %s and returns focus to the menu button", async how => {
    const { user, toggle, content } = await openDrawer();
    expect(content).toHaveAttribute("inert");
    if (how === "Escape") await user.keyboard("{Escape}");
    else await user.click(within(screen.getByTestId("sidebar")).getByRole("button", { name: "Close menu" }));
    expect(content).not.toHaveAttribute("inert");
    expect(toggle).toHaveFocus();
  });

  it("moves focus to the menu button, not a hidden link, when a drawer link is followed", async () => {
    const { user, toggle } = await openDrawer();
    await user.click(screen.getByRole("link", { name: "Assets" }));
    expect(toggle).toHaveFocus();
  });

  it("takes the menu and sidebar button names from the locale files", () => {
    const original = i18n.getResourceBundle("en", "routes");
    i18n.addResourceBundle("en", "routes", { openMenu: "Menu X", collapseSidebar: "Collapse X" }, true, true);
    try {
      renderAt("/assets");
      expect(screen.getByRole("button", { name: "Menu X" })).toBeInTheDocument();
      expect(screen.getByRole("button", { name: "Collapse X" })).toBeInTheDocument();
    } finally {
      i18n.addResourceBundle("en", "routes", original, true, true);
    }
  });

  it("does not make main a scroll container, so a sticky bar can stick", () => {
    renderAt("/assets");
    expect(screen.getByRole("main").className).not.toMatch(/overflow/);
  });
});
