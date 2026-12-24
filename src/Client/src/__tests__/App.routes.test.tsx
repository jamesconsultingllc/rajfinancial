import { type ComponentType, type PropsWithChildren } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router-dom";
import { MsalContext, useMsal } from "@azure/msal-react";
import { InteractionStatus } from "@azure/msal-browser";
import { createMockUseAuth, setMockAuthState, resetMockAuthState } from "@/test/msal-mocks";
import i18n from "@/lib/i18n";

const useMockAuth = createMockUseAuth();
const loginRedirect = vi.fn();

// Keep the real ProtectedRoute, MSAL templates and role checks.
function TestAuthProvider({ children }: PropsWithChildren) {
  const context = useMsal();
  const { user, isLoading } = useMockAuth();
  const accounts = user ? [{
    homeAccountId: "test", localAccountId: "test", environment: "localhost",
    tenantId: "test", username: user.email, idTokenClaims: { roles: user.roles },
  }] : [];
  return (
    <MsalContext.Provider value={{
      ...context,
      accounts,
      instance: { ...context.instance, loginRedirect },
      inProgress: isLoading ? InteractionStatus.Login : InteractionStatus.None,
    }}>
      {children}
    </MsalContext.Provider>
  );
}

vi.mock("@/hooks/use-auth-profile", () => ({ useAuthProfile: () => ({ profile: null, isLoading: false }) }));

vi.mock("@/auth/AuthProvider", () => ({
  AuthProvider: TestAuthProvider,
  REDIRECT_COUNT_KEY: "test.redirect-count",
  msalInstance: { loginRedirect },
}));

const pages = ["Index", "Dashboard", "AdminDashboard", "Settings", "Assets", "AssetEditor", "Contacts", "NotFound"];
let App: ComponentType;
let imports: string[];
let onImport: (() => Promise<void>) | undefined;
let renderError: Error | undefined;

function openRoute(path: string, role?: string, inProgress = "none") {
  setMockAuthState({ isAuthenticated: !!role, roles: role ? [role] : [], inProgress });
  history.replaceState(null, "", path);
  render(<App />);
}

function navigate(path: string) {
  act(() => {
    history.pushState(null, "", path);
    window.dispatchEvent(new PopStateEvent("popstate"));
  });
}

function holdDownload(fail = false) {
  let release!: () => void;
  const pending = new Promise<void>(resolve => { release = resolve; });
  onImport = async () => {
    await pending;
    if (fail) throw new Error("Synthetic download failure");
  };
  return () => act(async () => { release(); });
}

beforeEach(async () => {
  // Each cold start needs fresh lazy components, not React's cached module results.
  vi.resetModules();
  imports = [];
  onImport = undefined;
  renderError = undefined;
  vi.doMock("@/lib/i18n", () => ({ default: i18n }));
  for (const name of pages) {
    vi.doMock(`@/pages/${name}`, async () => {
      imports.push(name);
      await onImport?.();
      return {
        default: function Page() {
          if (renderError) throw renderError;
          const heading = <h1>{name}</h1>;
          return name === "NotFound" ? heading : <main>{heading}</main>;
        },
      };
    });
  }
  App = (await import("../App")).default;
});

afterEach(() => {
  resetMockAuthState();
  vi.restoreAllMocks();
  vi.clearAllMocks();
  sessionStorage.clear();
  history.replaceState(null, "", "/");
});

describe("page downloads", () => {
  it.each([
    ["/dashboard", "Advisor"],
    ["/portfolio", "Advisor"],
    ["/assets", "Advisor"],
    ["/assets/new", "Advisor"],
    ["/assets/abc/edit", "Advisor"],
    ["/contacts", "Advisor"],
    ["/admin/dashboard", "Client"],
    ["/admin/users", "Client"],
    ["/admin/reports", "Client"],
  ])("denies %s before importing any page", async (path, role) => {
    openRoute(path, role);
    expect(screen.getByRole("heading", { name: i18n.t("auth.accessDenied") })).toBeVisible();
    await vi.dynamicImportSettled();
    expect(imports).toEqual([]);
  });

  it("waits for authentication before importing a page", async () => {
    openRoute("/assets", "Client", "login");
    expect(screen.getByText(i18n.t("auth.authenticating"))).toBeVisible();
    await vi.dynamicImportSettled();
    expect(imports).toEqual([]);
  });

  it("keeps settings behind sign-in for visitors", async () => {
    openRoute("/profile");
    expect(loginRedirect).toHaveBeenCalledTimes(1);
    await vi.dynamicImportSettled();
    expect(imports).toEqual([]);
  });

  it.each([
    ["/assets", "Assets", "main"],
    ["/missing", "NotFound", "heading"],
  ])("announces loading and preserves skip focus when %s resolves", async (path, name, target) => {
    const release = holdDownload();
    openRoute(path, "Client");
    try {
      const status = screen.getByText(i18n.t("routes:loading"));
      expect(status).toHaveAttribute("role", "status");
      expect(status).toHaveAttribute("aria-live", "polite");
      const user = userEvent.setup();
      await user.tab();
      expect(screen.getByRole("link", { name: i18n.t("routes:skip") })).toHaveFocus();
      await user.keyboard("{Enter}");
      expect(screen.getByRole("main")).toHaveFocus();
      expect(location.hash).toBe("");
      expect(screen.queryByRole("heading")).not.toBeInTheDocument();
    } finally {
      await release();
    }
    expect(await screen.findByRole("heading", { name })).toBeVisible();
    expect(screen.getByRole(target)).toHaveFocus();
    expect(screen.queryByText(i18n.t("routes:loading"))).not.toBeInTheDocument();
  });

  it.each([false, true])("keeps focus when the page settles while the skip link is focused (fails: %s)", async fails => {
    const release = holdDownload(fails);
    const warning = vi.spyOn(console, "warn").mockImplementation(() => {});
    openRoute("/assets", "Client");
    await userEvent.setup().tab();
    expect(screen.getByRole("link", { name: i18n.t("routes:skip") })).toHaveFocus();
    await release();
    expect(await screen.findByRole("heading", { name: fails ? i18n.t("routes:loadFailed") : "Assets" })).toBeVisible();
    expect(screen.getByRole("main")).toHaveFocus();
    expect(warning.mock.calls.filter(([text]) => text === "Route module failed to load")).toHaveLength(fails ? 1 : 0);
  });

  it.each([true, false])("honors a pending skip across a redirect unless focus moved (moved: %s)", async moved => {
    const release = holdDownload();
    vi.doMock("@/pages/Index", async () => {
      await onImport?.();
      return { default: () => <div tabIndex={-1}>Redirecting</div> };
    });
    openRoute("/", "Client");
    await userEvent.click(screen.getByRole("link", { name: i18n.t("routes:skip") }));
    await release();
    const spinner = await screen.findByText("Redirecting");
    if (moved) spinner.focus();
    navigate("/dashboard");
    expect(await screen.findByRole("heading", { name: "Dashboard" })).toBeVisible();
    expect(document.activeElement).toBe(moved ? document.body : screen.getByRole("main"));
  });

  it("isolates a navigation failure without exposing details or breaking other pages", async () => {
    const log = vi.spyOn(console, "error");
    openRoute("/dashboard", "Client");
    expect(await screen.findByRole("heading", { name: "Dashboard" })).toBeVisible();
    const previousTitle = document.title;
    const warning = vi.spyOn(console, "warn").mockImplementation(() => {});
    onImport = async () => { throw new Error("https://example.invalid/chunk.js?private-detail"); };
    navigate("/contacts");
    expect(await screen.findByRole("alert")).toHaveTextContent(i18n.t("routes:loadFailed"));
    expect(document.title).toBe(i18n.t("routes:loadFailed"));
    expect(warning.mock.calls).toEqual([["Route module failed to load"]]);
    expect(screen.getByRole("link", { name: i18n.t("routes:home") })).toHaveAttribute("href", "/");
    expect(document.body).not.toHaveTextContent(/private-detail|example\.invalid/);
    expect(log).not.toHaveBeenCalled();
    expect(loginRedirect).not.toHaveBeenCalled();
    onImport = undefined;
    navigate("/assets");
    expect(await screen.findByRole("heading", { name: "Assets" })).toBeVisible();
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
    expect(document.title).toBe(previousTitle);
  });

  it("downloads the next authorized page only on first navigation", async () => {
    openRoute("/dashboard", "Client");
    expect(await screen.findByRole("heading", { name: "Dashboard" })).toBeVisible();
    expect(imports).toEqual(["Dashboard"]);
    navigate("/contacts");
    expect(await screen.findByRole("heading", { name: "Contacts" })).toBeVisible();
    expect(screen.getByRole("main")).not.toHaveFocus();
    expect(imports).toEqual(["Dashboard", "Contacts"]);
  });

  it.each([
    ["/", "", "Index"],
    ["/missing", "", "NotFound"],
    ["/dashboard", "Client", "Dashboard"],
    ["/assets", "Client", "Assets"],
    ["/assets/new", "Client", "AssetEditor"],
    ["/assets/abc/edit", "Client", "AssetEditor"],
    ["/contacts", "Client", "Contacts"],
    ["/settings/appearance", "Advisor", "Settings"],
    ["/profile", "Advisor", "Settings"],
    ["/settings", "Advisor", "Settings"],
    ["/admin/dashboard", "Administrator", "AdminDashboard"],
    ["/admin/users", "Administrator", "AdminDashboard"],
    ["/admin/reports", "Administrator", "AdminDashboard"],
  ])("loads only the matching page for %s", async (path, role, name) => {
    const length = history.length;
    openRoute(path, role);
    expect(await screen.findByRole("heading", { name })).toBeVisible();
    expect(imports).toEqual([name]);
    expect(history.length).toBe(length);
    expect(location.pathname).toBe(["/profile", "/settings"].includes(path) ? "/settings/profile" : path);
  });

  it("redirects the old portfolio address to the dashboard without a history entry", async () => {
    const length = history.length;
    openRoute("/portfolio", "Client");
    expect(await screen.findByRole("heading", { name: "Dashboard" })).toBeVisible();
    expect(location.pathname).toBe("/dashboard");
    expect(history.length).toBe(length);
  });

  it("has a page of its own behind every client menu link", async () => {
    const { DashboardLayout } = await import("@/components/dashboard/DashboardLayout");
    const { ThemeProvider } = await import("@/hooks/use-theme");
    setMockAuthState({ isAuthenticated: true, roles: ["Client"] });
    const menu = render(
      <TestAuthProvider>
        <ThemeProvider>
          <MemoryRouter><DashboardLayout>Content</DashboardLayout></MemoryRouter>
        </ThemeProvider>
      </TestAuthProvider>,
    );
    const paths = within(menu.getByTestId("sidebar")).getAllByRole("link").map(link => link.getAttribute("href")!);
    menu.unmount();
    expect(paths.length).toBeGreaterThan(0);

    const pageAt: Record<string, [string, string]> = {};
    for (const path of paths) {
      history.replaceState(null, "", path);
      const app = render(<App />);
      const heading = await screen.findByRole("heading");
      pageAt[path] = [heading.textContent!, location.pathname];
      app.unmount();
    }

    // A missing route shows NotFound; an alias would repeat a page or move the address.
    expect(pageAt).toEqual({
      "/": ["Index", "/"],
      "/dashboard": ["Dashboard", "/dashboard"],
      "/assets": ["Assets", "/assets"],
      "/contacts": ["Contacts", "/contacts"],
      "/settings": ["Settings", "/settings/profile"],
    });
  });

  it("delegates render errors to ApiErrorBoundary and preserves skip focus", async () => {
    const release = holdDownload();
    const { ApiError } = await import("@/types/api");
    renderError = new ApiError("FORBIDDEN", "Synthetic failure", 403);
    vi.spyOn(console, "error").mockImplementation(() => {});
    openRoute("/dashboard", "Client");
    await userEvent.click(screen.getByRole("link", { name: i18n.t("routes:skip") }));
    await release();
    expect(await screen.findByRole("alert")).toHaveTextContent(i18n.t("auth.accessDenied"));
    expect(screen.getByRole("heading", { name: i18n.t("auth.accessDenied") })).toHaveFocus();
  });
});
