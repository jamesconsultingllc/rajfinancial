/**
 * Review findings on the asset pages (AB#1304): what is cached after a change, loading more,
 * what is announced, and what is hidden until beneficiaries are stored. Uses the app's own
 * query defaults.
 */
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { QueryClientProvider } from "@tanstack/react-query";
import { HelmetProvider } from "react-helmet-async";
import { createMemoryRouter, RouterProvider } from "react-router-dom";
import { TooltipProvider } from "@/components/ui/tooltip";
import { createQueryClient } from "@/lib/query-client";
import { toast } from "sonner";
import Assets from "../Assets";
import AssetEditor from "../AssetEditor";

vi.mock("@/auth/AuthProvider", () => ({
  msalInstance: { getActiveAccount: () => ({}), acquireTokenSilent: async () => ({ accessToken: "t" }) },
}));
vi.mock("@/components/dashboard/DashboardLayout", () => ({
  DashboardLayout: ({ children }: { children: React.ReactNode }) => <main>{children}</main>,
}));
vi.mock("sonner", () => ({ toast: { success: vi.fn(), error: vi.fn() } }));

const make = (n: number, type = "Other") => ({
  id: `id-${n}`, name: `Asset ${n}`, type, currentValue: n * 100, isDepreciable: false, isDisposed: false,
  hasBeneficiaries: false, createdAt: "2024-01-01T00:00:00Z", beneficiaries: [], version: `000000000000000${n}`,
});
let stored: ReturnType<typeof make>[] = [];
let gate: Promise<void> | undefined;
let failList = false;
let offline = false;
/** A new asset is stored, and the answer is one of these instead. */
let lost: "connection" | "server" | undefined;

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });

const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
  const { pathname, searchParams } = new URL(url, "http://test");
  const one = stored.find((asset) => pathname.endsWith(`/${asset.id}`));
  if (init?.method === "POST") {
    if (offline) throw new TypeError("Failed to fetch");
    const added = { ...make(8), ...JSON.parse(init.body as string), id: "id-8" };
    stored = [added, ...stored];
    if (lost === "connection") throw new TypeError("Failed to fetch");
    if (lost === "server") return json({ code: "SERVER_ERROR", message: "x" }, 503);
    return json(added, 201);
  }
  if (init?.method === "DELETE" || init?.method === "PUT") {
    if (new Headers(init.headers).get("If-Match") !== `"${one!.version}"`) {
      return json({ code: "ASSET_VERSION_STALE", message: "x" }, 412);
    }
    stored = stored.filter((asset) => asset !== one);
    return new Response(null, { status: 204 });
  }
  if (pathname.endsWith("/summary")) {
    return json({ totalValue: stored.reduce((sum, a) => sum + a.currentValue, 0), totalAssets: stored.length, disposedAssets: 0, byType: [] });
  }
  if (one) return json(one);
  if (failList) return json({ code: "X", message: "x" }, 500);
  const type = searchParams.get("type");
  if (searchParams.get("cursor") && !type) await gate;
  const start = Number(searchParams.get("cursor") ?? 0);
  const matching = stored.filter((asset) => !type || asset.type === type);
  return json({ items: matching.slice(start, start + 2), ...(start + 2 < matching.length ? { nextCursor: String(start + 2) } : {}) });
});

beforeEach(() => {
  stored = [make(1), make(2)];
  gate = undefined;
  failList = false;
  offline = false;
  lost = undefined;
  vi.mocked(toast.success).mockClear();
  vi.stubGlobal("fetch", fetchMock);
  localStorage.clear();
  window.HTMLElement.prototype.scrollIntoView = vi.fn();
});
afterEach(() => vi.unstubAllGlobals());

function renderAt(path: string) {
  const router = createMemoryRouter(
    [
      { path: "/assets", element: <Assets /> },
      { path: "/assets/new", element: <AssetEditor /> },
      { path: "/assets/:id/edit", element: <AssetEditor /> },
    ],
    { initialEntries: [path] },
  );
  render(
    <HelmetProvider>
      <QueryClientProvider client={createQueryClient({ retry: false })}>
        <TooltipProvider><RouterProvider router={router} /></TooltipProvider>
      </QueryClientProvider>
    </HelmetProvider>,
  );
  return router;
}

const settle = () => act(() => new Promise((resolve) => setTimeout(resolve, 200)));
const status = () => screen.getByTestId("list-status");
const menu = (name: string) => screen.getByRole("button", { name: `More actions for ${name}` });
const total = () => screen.getByText("Number of Assets").parentElement!;
type User = ReturnType<typeof userEvent.setup>;

async function deleteFromMenu(user: User, name: string) {
  await user.click(menu(name));
  await user.click(screen.getByRole("menuitem", { name: "Delete" }));
  await user.click(within(screen.getByRole("alertdialog")).getByRole("button", { name: "Delete" }));
}

describe("what is cached after a change", () => {
  it("leaves no trace of an asset deleted on its own page", async () => {
    const router = renderAt("/assets");
    const user = userEvent.setup();
    await user.click(await screen.findByRole("link", { name: "Asset 1" }));
    await screen.findByRole("textbox", { name: /^Name/ });
    await deleteFromMenu(user, "Asset 1");

    await waitFor(() => expect(router.state.location.pathname).toBe("/assets"));

    await screen.findByRole("link", { name: "Asset 2" });
    await waitFor(() => expect(screen.queryByRole("link", { name: "Asset 1" })).not.toBeInTheDocument());
    await waitFor(() => expect(total()).toHaveTextContent("1"));
  });

  it("shows an asset added from its page in the cached list and totals", async () => {
    const router = renderAt("/assets");
    const user = userEvent.setup();
    await screen.findByRole("link", { name: "Asset 1" });
    await act(() => router.navigate("/assets/new?type=Other"));
    await user.type(await screen.findByRole("textbox", { name: /^Name/ }), "Spare cash");
    await user.type(screen.getByRole("textbox", { name: /^Current value/ }), "5");

    await user.click(screen.getByRole("button", { name: "Add asset" }));

    expect(await screen.findByRole("link", { name: "Spare cash" })).toBeInTheDocument();
    await waitFor(() => expect(total()).toHaveTextContent("3"));
  });

  it.each(["connection", "server"] as const)("reads the list again when the %s failed after adding", async (kind) => {
    const router = renderAt("/assets");
    const user = userEvent.setup();
    await screen.findByRole("link", { name: "Asset 1" });
    await act(() => router.navigate("/assets/new?type=Other"));
    await user.type(await screen.findByRole("textbox", { name: /^Name/ }), "Spare cash");
    await user.type(screen.getByRole("textbox", { name: /^Current value/ }), "5");
    lost = kind;
    await user.click(screen.getByRole("button", { name: "Add asset" }));
    await screen.findAllByText(/The asset was not saved|may have been saved/);
    await settle();

    await act(() => router.navigate("/assets"));
    await user.click(await screen.findByRole("button", { name: /discard|leave/i }));

    expect(await screen.findByRole("link", { name: "Spare cash" })).toBeInTheDocument();
  });

  it("reads the list again after a change there was refused as out of date", async () => {
    const router = renderAt("/assets");
    const user = userEvent.setup();
    await user.click(await screen.findByRole("link", { name: "Asset 1" }));
    await screen.findByRole("textbox", { name: /^Name/ });
    stored[0] = { ...stored[0], name: "Renamed", version: "00000000000000ff" };
    await user.type(screen.getByRole("textbox", { name: /^Name/ }), " x");
    await user.click(screen.getByRole("button", { name: "Save changes" }));
    await screen.findByText("This asset has changed");

    await act(() => router.navigate("/assets"));
    await user.click(await screen.findByRole("button", { name: /discard|leave/i }));

    expect(await screen.findByRole("link", { name: "Renamed" })).toBeInTheDocument();
  });
});

describe("Load more", () => {
  it.each([
    ["several pages", [make(5, "Vehicle"), make(6, "Vehicle"), make(7, "Vehicle")]],
    ["one page", [make(5, "Vehicle")]],
  ])("says and moves nothing when the filter changes meanwhile, with %s of matches", async (_name, vehicles) => {
    stored = [make(1), make(2), make(3), make(4), ...vehicles];
    let open!: () => void;
    gate = new Promise((resolve) => { open = resolve; });
    renderAt("/assets");
    const user = userEvent.setup();
    await screen.findByRole("link", { name: "Asset 2" });
    await user.click(screen.getByRole("button", { name: "Load more" }));
    await user.click(screen.getByRole("radio", { name: "Vehicles" }));
    await screen.findByRole("link", { name: "Asset 5" });

    open();
    await settle();

    expect(status()).not.toHaveTextContent("more asset");
    expect(screen.getByRole("radio", { name: "Vehicles" })).toHaveFocus();
  });

  it("shows an asset that arrives twice once, as it is on the later page", async () => {
    stored = [make(1), make(2), make(3), make(4)];
    renderAt("/assets");
    const user = userEvent.setup();
    await screen.findByRole("link", { name: "Asset 2" });
    stored = [stored[0], stored[1], stored[2], { ...stored[0], name: "Asset 9", version: "00000000000000ee" }];

    await user.click(screen.getByRole("button", { name: "Load more" }));

    await screen.findByRole("link", { name: "Asset 9" });
    expect(document.querySelectorAll('[data-asset-id="id-1"]')).toHaveLength(1);
    expect(status()).toHaveTextContent("1 more asset loaded. All assets are shown.");
    expect(screen.getByRole("link", { name: "Asset 3" })).toHaveFocus();
  });
});

describe("Load latest in the delete dialog", () => {
  it("stays open and says so when the reload fails", async () => {
    renderAt("/assets");
    const user = userEvent.setup();
    await screen.findByRole("link", { name: "Asset 1" });
    stored[0] = { ...stored[0], version: "00000000000000ff" };
    await deleteFromMenu(user, "Asset 1");
    const load = await within(screen.getByRole("alertdialog")).findByRole("button", { name: "Load latest" });
    await settle();
    failList = true;

    await user.click(load);
    await settle();

    expect(within(screen.getByRole("alertdialog")).getByRole("alert"))
      .toHaveTextContent("The latest version could not be loaded.");
  });
});

describe("filter results are announced", () => {
  it("says what the filter found, or that nothing matched", async () => {
    stored = [make(1), make(5, "Vehicle")];
    renderAt("/assets");
    const user = userEvent.setup();
    await screen.findByRole("link", { name: "Asset 1" });
    expect(status()).toHaveTextContent("");

    await user.click(screen.getByRole("radio", { name: "Vehicles" }));
    await waitFor(() => expect(status()).toHaveTextContent("Vehicles: 1 asset shown."));

    await user.click(screen.getByRole("radio", { name: "Business" }));
    await waitFor(() => expect(status()).toHaveTextContent("Business: No assets match this filter"));
  });
});

describe("until beneficiaries are stored", () => {
  it.each(["card", "table"])("offers nothing about them in the %s view", async (view) => {
    localStorage.setItem("assets-view-mode", view);
    stored = [make(1)];
    renderAt("/assets");
    const user = userEvent.setup();
    await screen.findByRole("link", { name: "Asset 1" });
    expect(screen.queryByText("Needs Attention")).not.toBeInTheDocument();
    await user.click(menu("Asset 1"));
    expect(screen.queryByRole("menuitem", { name: /beneficiar/i })).not.toBeInTheDocument();
    await user.click(screen.getByRole("menuitem", { name: "Delete" }));
    expect(screen.getByRole("alertdialog")).not.toHaveTextContent(/beneficiar/i);
  });

  it("says nothing about them in the table", async () => {
    localStorage.setItem("assets-view-mode", "table");
    renderAt("/assets");
    await screen.findByRole("link", { name: "Asset 1" });
    expect(screen.getByRole("table")).not.toHaveTextContent(/beneficiar|None/i);
  });

  it("offers nothing about them on the asset's page", async () => {
    renderAt("/assets/id-1/edit");
    await screen.findByRole("textbox", { name: /^Name/ });
    expect(screen.queryByRole("button", { name: /beneficiar/i })).not.toBeInTheDocument();
    expect(screen.queryByText(/saved right away/)).not.toBeInTheDocument();
    expect(screen.queryByText(/beneficiar/i)).not.toBeInTheDocument();
  });
});

describe("focus when what it came from is gone", () => {
  const heading = () => screen.getByRole("heading", { level: 1, name: "Assets" });

  it.each(["Load latest", "Cancel"])("goes to the heading after a refused delete and %s", async (button) => {
    renderAt("/assets");
    const user = userEvent.setup();
    await screen.findByRole("link", { name: "Asset 1" });
    stored = [stored[1]];
    fetchMock.mockImplementationOnce(async () => json({ code: "ASSET_VERSION_STALE", message: "x" }, 412));
    await deleteFromMenu(user, "Asset 1");
    const dialog = screen.getByRole("alertdialog");
    await within(dialog).findByRole("alert");
    await settle();

    await user.click(within(dialog).getByRole("button", { name: button }));
    await settle();

    expect(heading()).toHaveFocus();
  });

  it("goes to the heading when the row goes after focus was given back", async () => {
    renderAt("/assets");
    const user = userEvent.setup();
    await screen.findByRole("link", { name: "Asset 1" });
    stored = [stored[1]];
    let release!: () => void;
    const held = new Promise<void>((resolve) => { release = resolve; });
    const answer = fetchMock.getMockImplementation()!;
    fetchMock.mockImplementationOnce(async () => json({ code: "ASSET_VERSION_STALE", message: "x" }, 412))
      .mockImplementationOnce(async (url) => { await held; return answer(url); });
    await deleteFromMenu(user, "Asset 1");
    await within(screen.getByRole("alertdialog")).findByRole("alert");
    await user.click(within(screen.getByRole("alertdialog")).getByRole("button", { name: "Cancel" }));
    await settle();

    release();
    await settle();

    expect(heading()).toHaveFocus();
  });

  it("goes to the heading after Show all assets", async () => {
    renderAt("/assets");
    const user = userEvent.setup();
    await screen.findByRole("link", { name: "Asset 1" });
    await user.click(screen.getByRole("radio", { name: "Vehicles" }));

    await user.click(await screen.findByRole("button", { name: "Show all assets" }));

    expect(heading()).toHaveFocus();
  });
});

describe("the depreciation section when adding", () => {
  it.each([["Business", false], ["IntellectualProperty", true]] as const)("for a new %s is there: %s", async (type, shown) => {
    renderAt(`/assets/new?type=${type}`);
    await screen.findByRole("textbox", { name: /^Name/ });
    expect(!!screen.queryByRole("combobox", { name: /^Method/ })).toBe(shown);
  });
});

describe("smaller findings", () => {
  it("heads an empty list one level below the page", async () => {
    stored = [];
    renderAt("/assets");
    expect(await screen.findByRole("heading", { level: 2, name: "No assets yet" })).toBeInTheDocument();
  });

  it("keeps the shared highlight readable on the page's delete item", async () => {
    renderAt("/assets/id-1/edit");
    const user = userEvent.setup();
    await screen.findByRole("textbox", { name: /^Name/ });
    await user.click(menu("Asset 1"));
    const item = screen.getByRole("menuitem", { name: "Delete" });
    expect(item).toHaveClass("focus:text-foreground");
    expect(item.querySelector("svg")).not.toHaveClass("text-destructive");
  });

  it("says a new asset may have been saved when the connection is lost", async () => {
    offline = true;
    renderAt("/assets/new?type=Other");
    const user = userEvent.setup();
    await user.type(await screen.findByRole("textbox", { name: /^Name/ }), "Spare cash");
    await user.type(screen.getByRole("textbox", { name: /^Current value/ }), "5");
    await user.click(screen.getByRole("button", { name: "Add asset" }));
    expect(await screen.findByText(/may have been saved. Check your assets before adding it again/)).toBeInTheDocument();
  });
});
