import { describe, expect, it, vi } from "vitest";
import { render, screen } from "@testing-library/react";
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

  it("does not make main a scroll container, so a sticky bar can stick", () => {
    renderAt("/assets");
    expect(screen.getByRole("main").className).not.toMatch(/overflow/);
  });
});
