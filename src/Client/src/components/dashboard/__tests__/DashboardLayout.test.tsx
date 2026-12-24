import { beforeEach, describe, expect, it, vi } from "vitest";
import { render, screen, waitFor, within } from "@testing-library/react";
import i18n from "@/lib/i18n";
import userEvent from "@testing-library/user-event";
import { AUTH_PROFILE_QUERY_KEY } from "@/hooks/use-auth-profile";
import { ThemeProvider } from "@/hooks/use-theme";
import { apiClient } from "@/services/api-client";
import { createMockUseAuth, createTestWrapper, setMockAuthState } from "@/test/msal-mocks";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { MemoryRouter } from "react-router-dom";
import { DashboardLayout } from "../DashboardLayout";

vi.mock("@/services/api-client", () => ({ apiClient: vi.fn() }));
vi.mock("@/auth/useAuth", () => ({ useAuth: () => createMockUseAuth()() }));

const mockApiClient = vi.mocked(apiClient);

// The profile stays on its way unless a test says otherwise.
beforeEach(() => {
  mockApiClient.mockReset();
  mockApiClient.mockImplementation(() => new Promise(() => {}));
});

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

function renderLayout() {
  setMockAuthState({ isAuthenticated: true, roles: ["Client"], name: "Token Name" });
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(
    <ThemeProvider>
      <QueryClientProvider client={queryClient}>
        <MemoryRouter>
          <DashboardLayout>content</DashboardLayout>
        </MemoryRouter>
      </QueryClientProvider>
    </ThemeProvider>,
  );
  return queryClient;
}

const header = () => within(screen.getByRole("banner"));

describe("DashboardLayout header name", () => {
  it("shows the token's name until the profile has loaded", () => {
    renderLayout();

    expect(header().getByText("Token Name")).toBeInTheDocument();
  });

  it("shows the saved name once loaded, and a newly saved one", async () => {
    mockApiClient.mockResolvedValue({ displayName: "Saved Name" });

    const queryClient = renderLayout();

    expect(await header().findByText("Saved Name")).toBeInTheDocument();
    expect(header().queryByText("Token Name")).not.toBeInTheDocument();

    queryClient.setQueryData(AUTH_PROFILE_QUERY_KEY, { displayName: "Newer Name" });
    expect(await header().findByText("Newer Name")).toBeInTheDocument();
  });

  it("keeps the token's name when no name is saved", async () => {
    mockApiClient.mockResolvedValue({ displayName: "" });

    const queryClient = renderLayout();

    await waitFor(() => expect(queryClient.getQueryData(AUTH_PROFILE_QUERY_KEY)).toBeDefined());
    expect(header().getByText("Token Name")).toBeInTheDocument();
  });
});
