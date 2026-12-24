/**
 * The list page against the API's contract, through the real hooks and service: pages, the
 * portfolio summary, the type filter and deleting.
 */
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe, toHaveNoViolations } from "jest-axe";
import { QueryClientProvider } from "@tanstack/react-query";
import { HelmetProvider } from "react-helmet-async";
import { MemoryRouter } from "react-router-dom";
import { TooltipProvider } from "@/components/ui/tooltip";
import { createQueryClient } from "@/lib/query-client";
import errors from "@/test/fixtures/assets/asset-errors.json";
import list from "@/test/fixtures/assets/list.json";
import { ASSET_TYPE_LABELS } from "@/types/assets";
import Assets from "../Assets";

expect.extend(toHaveNoViolations);

// Kept and tested for when assignments are stored (AB#1309, AB#1310).
vi.mock("@/components/assets/features", () => ({ BENEFICIARIES_AVAILABLE: true }));
vi.mock("@/auth/AuthProvider", () => ({
  msalInstance: {
    getActiveAccount: () => ({}),
    acquireTokenSilent: async () => ({ accessToken: "test-token" }),
  },
}));
vi.mock("@/components/dashboard/DashboardLayout", () => ({
  DashboardLayout: ({ children }: { children: React.ReactNode }) => <main>{children}</main>,
}));
vi.mock("sonner", () => ({ toast: { success: vi.fn(), error: vi.fn() } }));

const [sample] = list.page.items;
const item = (n: number) => ({ ...sample, id: `id-${n}`, name: `Asset ${n}`, version: `000000000000000${n}` });

/** The server's assets, two to a page. */
let stored: ReturnType<typeof item>[] = [];
let summaryResponse: () => Response;
/** Answers that replace the normal one, used once each. */
let next: { list?: Response; remove?: Response } = {};

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });

const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
  const { pathname, searchParams } = new URL(url, "http://test");
  if (init?.method === "DELETE") {
    const answer = next.remove ?? new Response(null, { status: 204 });
    next.remove = undefined;
    stored = stored.filter((asset) => !pathname.endsWith(asset.id));
    return answer;
  }
  if (pathname.endsWith("/summary")) return summaryResponse();
  const one = stored.find((asset) => pathname.endsWith(`/assets/${asset.id}`));
  if (one) return json(one);
  if (next.list && searchParams.has("cursor")) {
    const answer = next.list;
    next.list = undefined;
    return answer;
  }
  const start = Number(searchParams.get("cursor") ?? 0);
  const type = searchParams.get("type");
  const matching = stored.filter((asset) => !type || asset.type === type);
  return json({
    items: matching.slice(start, start + 2),
    ...(start + 2 < matching.length ? { nextCursor: String(start + 2) } : {}),
  });
});

const serve = fetchMock.getMockImplementation()!;

const listRequests = () => fetchMock.mock.calls
  .map(([url]) => String(url))
  .filter((url) => /\/assets(\?|$)/.test(url));

beforeEach(() => {
  stored = [1, 2, 3, 4, 5].map(item);
  summaryResponse = () => json(list.summary);
  next = {};
  fetchMock.mockClear();
  vi.stubGlobal("fetch", fetchMock);
  localStorage.clear();
});
afterEach(() => vi.unstubAllGlobals());

function open(entry: string | { pathname: string; state: unknown } = "/assets", client = createQueryClient({ retry: false })) {
  return render(
    <HelmetProvider>
      <QueryClientProvider client={client}>
        <TooltipProvider><MemoryRouter initialEntries={[entry]}><Assets /></MemoryRouter></TooltipProvider>
      </QueryClientProvider>
    </HelmetProvider>,
  );
}

const loadMore = () => screen.getByRole("button", { name: "Load more" });
const names = () => screen.queryAllByRole("link", { name: /^Asset \d/ }).map((link) => link.textContent);
const status = () => screen.getByTestId("list-status");

describe("pages of the list", () => {
  it("loads more on request, keeps focus on the button and says how many arrived", async () => {
    const { container } = open();
    const user = userEvent.setup();
    await screen.findByRole("link", { name: "Asset 2" });
    expect(names()).toEqual(["Asset 1", "Asset 2"]);

    await user.click(loadMore());

    await screen.findByRole("link", { name: "Asset 4" });
    expect(loadMore()).toHaveFocus();
    expect(status()).toHaveTextContent("2 more assets loaded.");
    expect(status()).toHaveAttribute("role", "status");
    expect(await axe(container)).toHaveNoViolations();
  }, 20000);

  it("moves focus to the first new asset when there are no more", async () => {
    stored = stored.slice(0, 3);
    open();
    const user = userEvent.setup();
    await screen.findByRole("link", { name: "Asset 2" });

    await user.click(loadMore());

    await waitFor(() => expect(screen.getByRole("link", { name: "Asset 3" })).toHaveFocus());
    expect(screen.queryByRole("button", { name: "Load more" })).not.toBeInTheDocument();
    expect(status()).toHaveTextContent("1 more asset loaded. All assets are shown.");
  });

  it("starts again with fresh cursors when one is refused, keeping what was shown", async () => {
    open();
    const user = userEvent.setup();
    await screen.findByRole("link", { name: "Asset 2" });
    await user.click(loadMore());
    await screen.findByRole("link", { name: "Asset 4" });
    fetchMock.mockClear();
    next.list = json(errors.ASSET_CURSOR_INVALID, 400);

    await user.click(loadMore());

    await screen.findByRole("link", { name: "Asset 5" });
    expect(names()).toEqual(["Asset 1", "Asset 2", "Asset 3", "Asset 4", "Asset 5"]);
    expect(listRequests()).toEqual([
      "/api/assets?cursor=4", "/api/assets", "/api/assets?cursor=2", "/api/assets?cursor=4",
    ]);
  });

  it("keeps the list and offers to try again when the next page fails", async () => {
    open();
    const user = userEvent.setup();
    await screen.findByRole("link", { name: "Asset 2" });
    next.list = json({ code: "SERVER_ERROR", message: "x" }, 500);

    await user.click(loadMore());

    expect(await screen.findByRole("alert")).toHaveTextContent("More assets could not be loaded.");
    expect(names()).toEqual(["Asset 1", "Asset 2"]);
    await user.click(loadMore());
    await screen.findByRole("link", { name: "Asset 4" });
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });

  it("assigns beneficiaries to a saved asset that is on a later page", async () => {
    open({ pathname: "/assets", state: { focusAssetId: "id-5", assignAssetId: "id-5" } });
    expect(await screen.findByRole("dialog")).toHaveTextContent("Asset 5");
  });

  it("never asks for disposed assets with the refused parameter", async () => {
    open();
    await screen.findByRole("link", { name: "Asset 2" });
    expect(listRequests()).toEqual(["/api/assets"]);
  });
});

describe("totals", () => {
  const total = (label: string) => screen.getByText(label).nextElementSibling;

  it("come from the summary, not from the loaded page", async () => {
    open();
    await screen.findByText("Total Assets Value");
    expect(total("Total Assets Value")).toHaveTextContent("$2,469");
    expect(total("Number of Assets")).toHaveTextContent("2");
    expect(total("Top Category")).toHaveTextContent("Vehicle");
  });

  it("counts assets without beneficiaries only once every asset is loaded", async () => {
    open();
    const user = userEvent.setup();
    await screen.findByRole("link", { name: "Asset 2" });
    expect(screen.queryByText("Needs Attention")).not.toBeInTheDocument();

    await user.click(loadMore());
    await screen.findByRole("link", { name: "Asset 4" });
    await user.click(loadMore());

    await screen.findByText("Needs Attention");
    expect(total("Needs Attention")).toHaveTextContent("5");
  });

  it("leave the page usable when they cannot be read, and can be asked for again", async () => {
    summaryResponse = () => json({ code: "SERVER_ERROR", message: "x" }, 500);
    open();
    const user = userEvent.setup();
    await screen.findByRole("link", { name: "Asset 2" });
    expect(await screen.findByRole("alert")).toHaveTextContent("Your totals could not be loaded.");

    summaryResponse = () => json(list.summary);
    await user.click(screen.getByRole("button", { name: "Try again" }));
    expect(await screen.findByText("Total Assets Value")).toBeInTheDocument();
  });
});

describe("totals that could not be refreshed", () => {
  it("stay on screen with a warning and a way to try again", async () => {
    const client = createQueryClient({ retry: false });
    const { container } = open("/assets", client);
    const user = userEvent.setup();
    await screen.findByText("Total Assets Value");
    summaryResponse = () => json({ code: "SERVER_ERROR", message: "x" }, 500);

    await act(() => client.invalidateQueries({ queryKey: ["assets", "summary"] }));

    expect(await screen.findByRole("alert")).toHaveTextContent("These totals may be out of date");
    expect(screen.getByText("Total Assets Value")).toBeInTheDocument();
    expect(await axe(container)).toHaveNoViolations();
    summaryResponse = () => json(list.summary);
    await user.click(screen.getByRole("button", { name: "Try again" }));
    await waitFor(() => expect(screen.queryByRole("alert")).not.toBeInTheDocument());
    expect(screen.getByRole("group", { name: "Totals" })).toHaveFocus();
  }, 20000);
});

describe("trying the totals again", () => {
  it("leaves focus where the person has moved it since", async () => {
    const client = createQueryClient({ retry: false });
    open("/assets", client);
    const user = userEvent.setup();
    await screen.findByText("Total Assets Value");
    summaryResponse = () => json({ code: "SERVER_ERROR", message: "x" }, 500);
    await act(() => client.invalidateQueries({ queryKey: ["assets", "summary"] }));
    await screen.findByRole("alert");
    summaryResponse = () => json(list.summary);
    let answer: () => void = () => {};
    const held = new Promise<void>((resolve) => { answer = resolve; });
    const normal = fetchMock.getMockImplementation()!;
    fetchMock.mockImplementationOnce(async (url, init) => { await held; return normal(url, init); });

    await user.click(screen.getByRole("button", { name: "Try again" }));
    screen.getByRole("link", { name: "Asset 1" }).focus();
    await act(async () => answer());

    await waitFor(() => expect(screen.queryByRole("alert")).not.toBeInTheDocument());
    expect(screen.getByRole("link", { name: "Asset 1" })).toHaveFocus();
  });
});

describe("a list that could not be read again", () => {
  const broken = () => json({ code: "SERVER_ERROR", message: "x" }, 500);
  let listFails = false;
  let summaryFails = false;

  beforeEach(() => {
    listFails = summaryFails = false;
    summaryResponse = () => (summaryFails ? broken() : json(list.summary));
    const normal = fetchMock.getMockImplementation()!;
    fetchMock.mockImplementation(async (url, init) =>
      listFails && /\/assets(\?|$)/.test(String(url)) ? broken() : normal(url, init));
  });
  afterEach(() => fetchMock.mockImplementation(serve));

  async function reread(totalsToo = false) {
    const client = createQueryClient({ retry: false });
    const view = open("/assets", client);
    await screen.findByRole("link", { name: "Asset 2" });
    await screen.findByText("Total Assets Value");
    listFails = true;
    summaryFails = totalsToo;
    await act(() => client.invalidateQueries({ queryKey: ["assets"] }));
    await screen.findByRole("alert");
    return { ...view, client, user: userEvent.setup() };
  }
  const again = () => screen.getByRole("button", { name: "Try again" });
  const heading = () => screen.getByRole("heading", { level: 1, name: "Assets" });

  it("stays on screen with a warning, and no second one about loading more", async () => {
    const { container, user } = await reread();

    expect(screen.getByRole("alert")).toHaveTextContent("This list may be out of date. It could not be refreshed.");
    expect(screen.getAllByRole("alert")).toHaveLength(1);
    expect(names()).toEqual(["Asset 1", "Asset 2"]);
    expect(screen.queryByText("More assets could not be loaded.")).not.toBeInTheDocument();
    // Loading more would take the warning away with the old pages still on screen.
    expect(screen.queryByRole("button", { name: "Load more" })).not.toBeInTheDocument();
    expect(await axe(container)).toHaveNoViolations();

    listFails = false;
    await user.click(again());

    await waitFor(() => expect(screen.queryByRole("alert")).not.toBeInTheDocument());
    expect(heading()).toHaveFocus();
    expect(loadMore()).toBeInTheDocument();
  }, 20000);

  it("shares one warning with the totals, whose button reads both again", async () => {
    const { user } = await reread(true);
    await waitFor(() => expect(screen.getByRole("alert"))
      .toHaveTextContent("Your list and totals may be out of date. They could not be refreshed."));
    expect(screen.getAllByRole("alert")).toHaveLength(1);
    expect(screen.getAllByRole("button", { name: "Try again" })).toHaveLength(1);
    listFails = summaryFails = false;
    fetchMock.mockClear();

    await user.click(again());

    await waitFor(() => expect(screen.queryByRole("alert")).not.toBeInTheDocument());
    expect(listRequests()).toContain("/api/assets");
    expect(fetchMock.mock.calls.some(([url]) => String(url).includes("summary"))).toBe(true);
    expect(screen.getByRole("group", { name: "Totals" })).toHaveFocus();
  });

  it("does not say the old warning again once everything is read", async () => {
    const { user } = await reread(true);
    listFails = summaryFails = false;
    const said: string[] = [];
    const watch = new MutationObserver((changes) => changes.forEach((change) => change.addedNodes.forEach((node) => {
      if (node instanceof HTMLElement && node.getAttribute("role") === "alert") said.push(node.textContent ?? "");
    })));
    watch.observe(document.body, { childList: true, subtree: true });

    await user.click(again());
    await waitFor(() => expect(screen.queryByRole("alert")).not.toBeInTheDocument());
    watch.disconnect();

    expect(said).toEqual([]);
  });

  it("keeps the button where it is when totals that were never read arrive and the list still fails", async () => {
    summaryFails = true;
    const client = createQueryClient({ retry: false });
    open("/assets", client);
    const user = userEvent.setup();
    await screen.findByRole("link", { name: "Asset 2" });
    listFails = true;
    await act(() => client.invalidateQueries({ queryKey: ["assets", "list"] }));
    await waitFor(() => expect(screen.getByRole("alert"))
      .toHaveTextContent("Your totals could not be loaded, and this list may be out of date."));
    summaryFails = false;
    const button = again();

    await user.click(button);

    await screen.findByText("Total Assets Value");
    await waitFor(() => expect(button).toHaveAccessibleName("Try again"));
    expect(button).toBeInTheDocument();
    expect(button).toHaveFocus();
  });

  it("keeps its warning when only the totals could be read again", async () => {
    const { user } = await reread(true);
    summaryFails = false;

    await user.click(again());

    await waitFor(() => expect(screen.getByRole("alert")).toHaveTextContent("This list may be out of date."));
    expect(again()).toHaveFocus();
  });
});

describe("a slow second try for totals that were never read", () => {
  it("keeps the button, and focus on it, until the answer is known", async () => {
    summaryResponse = () => json({ code: "SERVER_ERROR", message: "x" }, 500);
    open();
    const user = userEvent.setup();
    await screen.findByRole("link", { name: "Asset 2" });
    await screen.findByRole("alert");
    let answer: () => void = () => {};
    const held = new Promise<void>((resolve) => { answer = resolve; });
    const normal = fetchMock.getMockImplementation()!;
    fetchMock.mockImplementationOnce(async (url, init) => { await held; return normal(url, init); });
    const button = screen.getByRole("button", { name: "Try again" });

    await user.click(button);

    expect(button).toHaveFocus();
    expect(button).toHaveAttribute("aria-disabled", "true");
    expect(button).toHaveAccessibleName("Trying again...");
    expect(screen.getAllByRole("status").some((el) => el.textContent === "Trying again...")).toBe(true);
    await act(async () => answer());
    await waitFor(() => expect(button).toHaveAccessibleName("Try again"));
    expect(button).toHaveFocus();
    expect(button).not.toHaveAttribute("aria-disabled");
    expect(screen.getByRole("alert")).toHaveTextContent("Your totals could not be loaded.");
  });
});

describe("arriving while the list is being read again", () => {
  /** A client whose list was read when the server held `before`, and is now being read again. */
  async function rereading(before: ReturnType<typeof item>[]) {
    const client = createQueryClient({ retry: false });
    const now = stored;
    stored = before;
    const first = open("/assets", client);
    await waitFor(() => expect(listRequests()).toHaveLength(1));
    await waitFor(() => expect(client.isFetching()).toBe(0));
    first.unmount();
    stored = now;
    let answer: () => void = () => {};
    const held = new Promise<void>((resolve) => { answer = resolve; });
    const normal = fetchMock.getMockImplementation()!;
    fetchMock.mockImplementationOnce(async (url, init) => { await held; return normal(url, init); });
    void client.invalidateQueries({ queryKey: ["assets", "list"], refetchType: "all" });
    return { client, answer };
  }

  it("focuses the saved asset once it arrives", async () => {
    stored = [item(1), item(2)];
    const { client, answer } = await rereading([item(1)]);
    open({ pathname: "/assets", state: { focusAssetId: "id-2" } }, client);
    await screen.findByRole("link", { name: "Asset 1" });

    await act(async () => answer());

    await waitFor(() => expect(screen.getByRole("link", { name: "Asset 2" })).toHaveFocus());
  });

  it("shows loading, not an empty portfolio, when nothing is cached to show", async () => {
    stored = [item(1)];
    const { client, answer } = await rereading([]);
    open({ pathname: "/assets", state: { focusAssetId: "id-1" } }, client);

    expect(screen.queryByText("No assets yet")).not.toBeInTheDocument();
    expect(screen.queryByText("No active assets")).not.toBeInTheDocument();
    await act(async () => answer());
    expect(await screen.findByRole("link", { name: "Asset 1" })).toBeInTheDocument();
  });
});

describe("type filter", () => {
  it("offers every asset type and announces the chosen one", async () => {
    open();
    const user = userEvent.setup();
    const group = await screen.findByRole("group", { name: "Filter by asset type" });
    expect(within(group).getAllByRole("radio")).toHaveLength(1 + Object.keys(ASSET_TYPE_LABELS).length);
    expect(within(group).getByRole("radio", { name: "All" })).toBeChecked();

    await user.click(within(group).getByRole("radio", { name: "Cryptocurrency" }));

    expect(within(group).getByRole("radio", { name: "Cryptocurrency" })).toBeChecked();
    await screen.findByText("No assets match this filter");
    expect(listRequests().at(-1)).toBe("/api/assets?type=Cryptocurrency");
  });

  it("is one tab stop, moved with the arrow keys", async () => {
    open();
    const user = userEvent.setup();
    await screen.findByRole("link", { name: "Asset 2" });
    screen.getByRole("radio", { name: "All" }).focus();

    await user.keyboard("{ArrowRight}");

    expect(screen.getByRole("radio", { name: "Real Estate" })).toBeChecked();
    expect(screen.getByRole("radio", { name: "Real Estate" })).toHaveFocus();
  });
});

describe("deleting from the list", () => {
  const remove = async (user: ReturnType<typeof userEvent.setup>) => {
    await user.click(screen.getAllByRole("button", { name: /^More actions for / })[0]);
    await user.click(screen.getByRole("menuitem", { name: "Delete" }));
    await user.click(within(screen.getByRole("alertdialog")).getByRole("button", { name: "Delete" }));
  };

  const askToDelete = async (user: ReturnType<typeof userEvent.setup>) => {
    screen.getAllByRole("button", { name: /^More actions for / })[0].focus();
    await user.keyboard("{Enter}");
    screen.getByRole("menuitem", { name: "Delete" }).focus();
    await user.keyboard("{Enter}");
    await screen.findByRole("alertdialog");
  };

  it("gives focus back to the asset's menu button on cancel", async () => {
    open();
    const user = userEvent.setup();
    await screen.findByRole("link", { name: "Asset 1" });
    await askToDelete(user);

    await user.keyboard("{Escape}");

    await waitFor(() => expect(screen.getAllByRole("button", { name: /^More actions for / })[0]).toHaveFocus());
  });

  it("moves focus to the heading once the asset is gone", async () => {
    open();
    const user = userEvent.setup();
    await screen.findByRole("link", { name: "Asset 1" });
    await askToDelete(user);

    await user.click(within(screen.getByRole("alertdialog")).getByRole("button", { name: "Delete" }));

    await waitFor(() => expect(screen.getByRole("heading", { level: 1, name: "Assets" })).toHaveFocus());
  });

  it("does not call the portfolio merely inactive while the totals are read after the last one goes", async () => {
    stored = [item(1)];
    open();
    const user = userEvent.setup();
    await screen.findByRole("link", { name: "Asset 1" });
    let answer: () => void = () => {};
    const held = new Promise<void>((resolve) => { answer = resolve; });
    const normal = fetchMock.getMockImplementation()!;
    fetchMock.mockImplementation(async (url, init) => {
      if (String(url).includes("summary")) await held;
      return normal(url, init);
    });
    summaryResponse = () => json({ ...list.summary, totalAssets: 0, disposedAssets: 0 });

    await remove(user);
    await waitFor(() => expect(screen.queryByRole("link", { name: "Asset 1" })).not.toBeInTheDocument());

    expect(screen.queryByText("No active assets")).not.toBeInTheDocument();
    await act(async () => answer());
    expect(await screen.findByText("No assets yet")).toBeInTheDocument();
  });

  it("counts an asset that is already gone as deleted", async () => {
    open();
    const user = userEvent.setup();
    await screen.findByRole("link", { name: "Asset 1" });
    next.remove = json(errors.ASSET_NOT_FOUND, 404);

    await remove(user);

    await waitFor(() => expect(screen.queryByRole("alertdialog")).not.toBeInTheDocument());
    await waitFor(() => expect(screen.queryByRole("link", { name: "Asset 1" })).not.toBeInTheDocument());
  });

  it("does not take another 404 for a deleted asset", async () => {
    open();
    const user = userEvent.setup();
    await screen.findByRole("link", { name: "Asset 1" });
    next.remove = json({ code: "UNKNOWN_ERROR", message: "x" }, 404);

    await remove(user);

    expect(await screen.findByRole("alert")).toHaveTextContent("was not deleted");
  });
});
