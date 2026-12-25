/** Choosing categories and how many assets a page holds, against a server that pages them. */
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe, toHaveNoViolations } from "jest-axe";
import { QueryClientProvider } from "@tanstack/react-query";
import { HelmetProvider } from "react-helmet-async";
import { MemoryRouter } from "react-router-dom";
import { TooltipProvider } from "@/components/ui/tooltip";
import { createQueryClient } from "@/lib/query-client";
import { msalInstance } from "@/auth/AuthProvider";
import { ApiErrorBoundary } from "@/components/errors/ApiErrorBoundary";
import list from "@/test/fixtures/assets/list.json";
import { categoriesButton, toggleCategories } from "@/test/categories";
import Assets from "../Assets";

expect.extend(toHaveNoViolations);

vi.mock("@/auth/AuthProvider", () => ({
  msalInstance: { getActiveAccount: () => ({}), acquireTokenSilent: async () => ({ accessToken: "test-token" }) },
}));
vi.mock("@/components/dashboard/DashboardLayout", () => ({
  DashboardLayout: ({ children }: { children: React.ReactNode }) => <main>{children}</main>,
}));
vi.mock("sonner", () => ({ toast: { success: vi.fn(), error: vi.fn() } }));

const [sample] = list.page.items;
const item = (n: number, type = "Vehicle") =>
  ({ ...sample, type, id: `id-${n}`, name: `Asset ${String(n).padStart(2, "0")}`, version: `v${n}` });
const many = (count: number) => Array.from({ length: count }, (_, i) => item(i + 1));

let stored: ReturnType<typeof item>[] = [];
/** Holds back list answers for which it returns a promise. */
let hold: (url: URL) => Promise<unknown> | undefined;

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const fetchMock = vi.fn(async (input: string, init?: RequestInit) => {
  const url = new URL(input, "http://test");
  if (url.pathname.endsWith("/summary")) return json({ ...list.summary, totalAssets: stored.length });
  await hold(url);
  if (init?.signal?.aborted) throw new DOMException("aborted", "AbortError");
  const types = url.searchParams.get("type")?.split(",");
  const matching = stored.filter((asset) => !types || types.includes(asset.type));
  const size = Number(url.searchParams.get("limit"));
  const start = Number(url.searchParams.get("cursor") ?? 0);
  return json({
    items: matching.slice(start, start + size),
    ...(start + size < matching.length ? { nextCursor: String(start + size) } : {}),
  });
});
const listRequests = () => fetchMock.mock.calls.map(([url]) => String(url)).filter((url) => !url.includes("summary"));

const serve = fetchMock.getMockImplementation()!;

beforeEach(() => {
  fetchMock.mockImplementation(serve);
  localStorage.clear();
  stored = many(30);
  hold = () => undefined;
  fetchMock.mockClear();
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => { vi.restoreAllMocks(); vi.unstubAllGlobals(); });

function open(entry: string | { pathname: string; state: unknown } = "/assets", client = createQueryClient({ retry: false })) {
  return render(
    <HelmetProvider>
      <QueryClientProvider client={client}>
        <TooltipProvider><MemoryRouter initialEntries={[entry]}><Assets /></MemoryRouter></TooltipProvider>
      </QueryClientProvider>
    </HelmetProvider>,
  );
}

const shown = () => screen.queryAllByRole("link", { name: /^Asset \d/ }).length;
const status = () => screen.getByTestId("list-status");
const loaded = () => screen.findByRole("link", { name: "Asset 01" });
const sizes = () => screen.getByRole("combobox", { name: "Assets per page" });
const noSizes = () => expect(screen.queryByRole("combobox", { name: "Assets per page" })).not.toBeInTheDocument();
const checked = (name: string) => screen.getByRole("menuitemcheckbox", { name }).getAttribute("aria-checked");

describe("categories", () => {
  beforeEach(() => { stored = [item(1, "Vehicle"), item(2, "Investment"), item(3, "Other")]; });

  it("shows every category to begin with", async () => {
    const { container } = open();
    await loaded();

    expect(categoriesButton()).toHaveAccessibleName("Categories All categories");
    expect(categoriesButton()).toHaveAttribute("aria-haspopup", "menu");
    expect(categoriesButton()).toHaveAttribute("aria-expanded", "false");
    expect(await axe(container)).toHaveNoViolations();
  }, 20000);

  it("takes several, stays open, names them in the list's order and reads the list once per choice", async () => {
    open();
    await loaded();
    const user = userEvent.setup();
    await user.click(categoriesButton());

    expect(screen.getAllByRole("menuitemcheckbox")).toHaveLength(13);
    expect(checked("All categories")).toBe("true");
    await user.click(screen.getByRole("menuitemcheckbox", { name: "Investments" }));
    await user.click(screen.getByRole("menuitemcheckbox", { name: "Vehicles" }));

    expect(screen.getByRole("menu")).toBeInTheDocument();
    expect([checked("All categories"), checked("Vehicles"), checked("Investments")]).toEqual(["false", "true", "true"]);
    await waitFor(() => expect(shown()).toBe(2));
    expect(listRequests().at(-1)).toBe("/api/assets?type=Vehicle%2CInvestment&limit=12");
    await waitFor(() => expect(status()).toHaveTextContent("Vehicles, Investments: 2 assets shown."));

    await user.keyboard("{Escape}");
    expect(screen.queryByRole("menu")).not.toBeInTheDocument();
    expect(categoriesButton()).toHaveFocus();
    expect(categoriesButton()).toHaveAccessibleName("Categories Vehicles, Investments");
  });

  it("goes back to all of them when chosen, or when the last is cleared", async () => {
    open();
    await loaded();
    const user = userEvent.setup();
    await toggleCategories(user, "Vehicles", "Other", "All categories");
    expect(categoriesButton()).toHaveAccessibleName("Categories All categories");

    await toggleCategories(user, "Vehicles", "Vehicles");
    expect(categoriesButton()).toHaveAccessibleName("Categories All categories");
    await waitFor(() => expect(shown()).toBe(3));
  });

  it("is worked from the keyboard", async () => {
    open();
    await loaded();
    const user = userEvent.setup();
    categoriesButton().focus();
    await user.keyboard("{Enter}");
    await waitFor(() => expect(screen.getByRole("menuitemcheckbox", { name: "All categories" })).toHaveFocus());

    await user.keyboard("{ArrowDown}{ArrowDown} ");

    expect(checked("Vehicles")).toBe("true");
    expect(screen.getByRole("menuitemcheckbox", { name: "Vehicles" })).toHaveFocus();
  });

  it("closes on Tab and moves on from its button, either way", async () => {
    open();
    await loaded();
    const user = userEvent.setup();

    await user.click(categoriesButton());
    await user.tab();
    expect(screen.queryByRole("menu")).not.toBeInTheDocument();
    await waitFor(() => expect(screen.getByRole("combobox", { name: "Show" })).toHaveFocus());

    // Something ahead of the page's own controls, as the app's header is.
    const before = document.body.insertBefore(document.createElement("button"), document.body.firstChild);
    await user.click(categoriesButton());
    await user.tab({ shift: true });
    expect(screen.queryByRole("menu")).not.toBeInTheDocument();
    await waitFor(() => expect(before).toHaveFocus());
    before.remove();
  });

  it("says how many are chosen when their names do not fit, and keeps the names for a screen reader", async () => {
    vi.spyOn(HTMLElement.prototype, "scrollWidth", "get").mockReturnValue(500);
    vi.spyOn(HTMLElement.prototype, "clientWidth", "get").mockReturnValue(100);
    open();
    await loaded();
    const user = userEvent.setup();
    await toggleCategories(user, "Vehicles", "Investments");

    expect(categoriesButton()).toHaveAccessibleName("Categories 2 categories");
    expect(categoriesButton()).toHaveAccessibleDescription("Vehicles, Investments");
  });

  it("says nothing matches several of them, and shows everything again", async () => {
    open();
    await loaded();
    const user = userEvent.setup();
    await toggleCategories(user, "Business", "Insurance");

    await screen.findByRole("heading", { name: "No assets match these categories" });
    expect(status()).toHaveTextContent("Insurance, Business: No assets match this filter");
    await user.click(screen.getByRole("button", { name: "Show all assets" }));
    await loaded();
    expect(categoriesButton()).toHaveAccessibleName("Categories All categories");
  });
});

describe("assets per page", () => {
  it("reads 12, and the next 12 on request", async () => {
    open();
    await loaded();
    expect(shown()).toBe(12);
    expect(listRequests()).toEqual(["/api/assets?limit=12"]);

    await userEvent.setup().click(screen.getByRole("button", { name: "Load more" }));

    await waitFor(() => expect(shown()).toBe(24));
    expect(listRequests().at(-1)).toBe("/api/assets?limit=12&cursor=12");
  });

  it("is not asked about when 12 or fewer match", async () => {
    stored = many(12);
    open();
    await loaded();
    noSizes();
  });

  it("stays after everything is loaded, to go back to a smaller size", async () => {
    stored = many(13);
    open();
    await loaded();
    const user = userEvent.setup();
    await user.selectOptions(sizes(), "24");

    await waitFor(() => expect(shown()).toBe(13));
    expect(screen.queryByRole("button", { name: "Load more" })).not.toBeInTheDocument();
    expect(sizes()).toHaveValue("24");
    await user.selectOptions(sizes(), "12");
    await waitFor(() => expect(shown()).toBe(12));
  });

  it("reads again from the start, keeps focus and says the result once", async () => {
    const { container } = open();
    await loaded();
    const user = userEvent.setup();
    await user.click(screen.getByRole("button", { name: "Load more" }));
    await waitFor(() => expect(shown()).toBe(24));
    fetchMock.mockClear();
    const said: string[] = [];
    const watch = new MutationObserver(() => {
      const text = status().textContent ?? "";
      if (text && text !== said.at(-1)) said.push(text);
    });
    watch.observe(status(), { childList: true, characterData: true, subtree: true });

    await user.selectOptions(sizes(), "48");

    await waitFor(() => expect(shown()).toBe(30));
    watch.disconnect();
    expect(listRequests()).toEqual(["/api/assets?limit=48"]);
    expect(sizes()).toHaveFocus();
    expect(said).toEqual(["All: 30 assets shown."]);
    expect(await axe(container)).toHaveNoViolations();
  }, 20000);

  it("does not let an older, slower read take the place of the size chosen since", async () => {
    let release: () => void = () => {};
    const slow = new Promise<void>((resolve) => { release = resolve; });
    open();
    await loaded();
    const user = userEvent.setup();
    hold = (url) => (url.searchParams.get("limit") === "24" ? slow : undefined);
    await user.selectOptions(sizes(), "24");
    expect(sizes()).toHaveFocus();

    await user.selectOptions(sizes(), "48");
    await waitFor(() => expect(shown()).toBe(30));
    await act(async () => release());

    expect(shown()).toBe(30);
    expect(sizes()).toHaveValue("48");
  });

  const failing = [
    ["the server fails", async () => json({ code: "SERVER_ERROR" }, 500)],
    ["the connection drops", async () => { throw new TypeError("offline"); }],
  ] as const;

  it.each(failing)("keeps the assets and the choice when %s at the new size", async (_, fail) => {
    open();
    await loaded();
    const user = userEvent.setup();
    const answer = fetchMock.getMockImplementation()!;
    fetchMock.mockImplementation(async (url, init) => (url.includes("limit=24") ? fail() : answer(url, init)));

    await user.selectOptions(sizes(), "24");

    expect(await screen.findByRole("alert")).toHaveTextContent("The assets shown are from before your last choice.");
    expect(shown()).toBe(12);
    expect(sizes()).toHaveFocus();
    expect(sizes()).toHaveValue("24");
    expect(screen.queryByRole("button", { name: "Load more" })).not.toBeInTheDocument();

    // Trying again and failing leaves the button where it is.
    await user.click(screen.getByRole("button", { name: "Try again" }));
    await waitFor(() => expect(screen.getByRole("button", { name: "Try again" })).toHaveFocus());

    fetchMock.mockImplementation(answer);
    await user.click(screen.getByRole("button", { name: "Try again" }));
    await waitFor(() => expect(shown()).toBe(24));
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
    await waitFor(() => expect(sizes()).toHaveFocus());
  });

  it.each(failing)("keeps the assets when %s for a new category", async (_, fail) => {
    stored = many(3);
    open();
    await loaded();
    const user = userEvent.setup();
    const answer = fetchMock.getMockImplementation()!;
    fetchMock.mockImplementation(async (url, init) => (url.includes("type=") ? fail() : answer(url, init)));

    await toggleCategories(user, "Vehicles");

    expect(await screen.findByRole("alert")).toHaveTextContent("The assets shown are from before your last choice.");
    expect(shown()).toBe(3);
    fetchMock.mockImplementation(answer);
    await user.click(screen.getByRole("button", { name: "Try again" }));
    await waitFor(() => expect(screen.queryByRole("alert")).not.toBeInTheDocument());
    // With no size choice to go to, the heading takes the focus of the button that is gone.
    await waitFor(() => expect(screen.getByRole("heading", { level: 1, name: "Assets" })).toHaveFocus());
  });

  it("keeps the chosen size in view once its list is read", async () => {
    const scrolled = vi.fn();
    Element.prototype.scrollIntoView = scrolled;
    open();
    await loaded();
    expect(scrolled).not.toHaveBeenCalled();

    await userEvent.setup().selectOptions(sizes(), "24");

    await waitFor(() => expect(scrolled).toHaveBeenCalledWith({ block: "nearest", behavior: "instant" }));
    expect(scrolled.mock.contexts.at(-1)).toBe(sizes());
    delete (Element.prototype as Partial<Element>).scrollIntoView;
  });

  it("offers no further page while the new size is being read", async () => {
    open();
    await loaded();
    hold = (url) => (url.searchParams.get("limit") === "24" ? new Promise(() => {}) : undefined);

    await userEvent.setup().selectOptions(sizes(), "24");

    expect(shown()).toBe(12);
    expect(screen.queryByRole("button", { name: "Load more" })).not.toBeInTheDocument();
  });

  it("is remembered, and only 12, 24 or 48 are believed", async () => {
    const first = open();
    await loaded();
    await userEvent.setup().selectOptions(sizes(), "24");
    await waitFor(() => expect(shown()).toBe(24));
    first.unmount();
    const second = open();
    await loaded();
    expect(sizes()).toHaveValue("24");
    second.unmount();

    for (const bad of ["50", "200", "12x", " 24", ""]) {
      localStorage.setItem("assets-page-size", bad);
      fetchMock.mockClear();
      const view = open();
      await loaded();
      expect(listRequests()).toEqual(["/api/assets?limit=12"]);
      view.unmount();
    }
  });

  it("works when the browser refuses to store anything", async () => {
    vi.spyOn(Storage.prototype, "getItem").mockImplementation(() => { throw new DOMException("blocked", "SecurityError"); });
    vi.spyOn(Storage.prototype, "setItem").mockImplementation(() => { throw new DOMException("blocked", "SecurityError"); });
    open();
    await loaded();

    await userEvent.setup().selectOptions(sizes(), "24");

    await waitFor(() => expect(shown()).toBe(24));
  });

  it("goes with the filter: the same categories at the new size", async () => {
    open();
    await loaded();
    const user = userEvent.setup();
    await toggleCategories(user, "Vehicles");
    await waitFor(() => expect(listRequests().at(-1)).toBe("/api/assets?type=Vehicle&limit=12"));
    await loaded();

    await user.selectOptions(sizes(), "24");

    await waitFor(() => expect(listRequests().at(-1)).toBe("/api/assets?type=Vehicle&limit=24"));
  });

  it("focuses an asset beyond the first page when its page is still held", async () => {
    const client = createQueryClient({ retry: false });
    const first = open("/assets", client);
    await loaded();
    await userEvent.setup().click(screen.getByRole("button", { name: "Load more" }));
    await screen.findByRole("link", { name: "Asset 20" });
    first.unmount();

    open({ pathname: "/assets", state: { focusAssetId: "id-20" } }, client);

    await waitFor(() => expect(screen.getByRole("link", { name: "Asset 20" })).toHaveFocus());
  });

  it("focuses the heading when the asset is beyond what has been read", async () => {
    open({ pathname: "/assets", state: { focusAssetId: "id-20" } });
    await loaded();
    await waitFor(() => expect(screen.getByRole("heading", { level: 1, name: "Assets" })).toHaveFocus());
  });
});

describe("after a list could not be read", () => {
  const offline = async () => { throw new TypeError("offline"); };
  const broken = async () => json({ code: "SERVER_ERROR" }, 500);
  const vehiclesFrom = (fail: () => Promise<Response>) => {
    const answer = fetchMock.getMockImplementation()!;
    fetchMock.mockImplementation(async (url, init) => (url.includes("type=Vehicle") ? fail() : answer(url, init)));
    return () => fetchMock.mockImplementation(answer);
  };
  const retryButton = () => screen.getByRole("button", { name: /^(Try again|Trying again)/ });
  const bounded = (client = createQueryClient({ retry: false })) => ({
    client,
    view: render(
      <HelmetProvider>
        <QueryClientProvider client={client}>
          <TooltipProvider>
            <MemoryRouter><ApiErrorBoundary><Assets /></ApiErrorBoundary></MemoryRouter>
          </TooltipProvider>
        </QueryClientProvider>
      </HelmetProvider>,
    ),
  });

  it.each([["kept assets", true], ["no list at all", false]])(
    "shows that Try again is at work, beside %s, and says a second failure again", async (_, kept) => {
      const user = userEvent.setup();
      let release: () => void = () => {};
      const gate: { slow?: Promise<void> } = {};
      const answer = fetchMock.getMockImplementation()!;
      fetchMock.mockImplementation(async (url, init) => {
        const failing = kept ? url.includes("type=Vehicle") : !url.includes("summary");
        if (!failing) return answer(url, init);
        await gate.slow;
        return broken();
      });
      open();
      if (kept) { await loaded(); await toggleCategories(user, "Vehicles"); }
      const first = await screen.findByRole("alert");
      gate.slow = new Promise<void>((resolve) => { release = resolve; });
      const sent = listRequests().length;

      await user.click(retryButton());
      await user.click(retryButton());

      expect(retryButton()).toHaveTextContent("Trying again");
      expect(retryButton()).toHaveAttribute("aria-disabled", "true");
      expect(retryButton()).toHaveFocus();
      expect(screen.getAllByRole("status").map((each) => each.textContent)).toContain("Trying again...");
      expect(listRequests()).toHaveLength(sent + 1);

      await act(async () => release());
      await waitFor(() => expect(retryButton()).not.toHaveAttribute("aria-disabled"));
      expect(screen.getByRole("alert")).not.toBe(first);
      expect(retryButton()).toHaveFocus();
      fetchMock.mockImplementation(answer);
    });

  it("announces no failure while a category that failed before is being read again", async () => {
    const user = userEvent.setup();
    open();
    await loaded();
    const mend = vehiclesFrom(broken);
    await toggleCategories(user, "Vehicles");
    await screen.findByRole("alert");
    await toggleCategories(user, "All categories");
    await loaded();
    mend();
    hold = (url) => (url.searchParams.get("type") ? new Promise(() => {}) : undefined);

    await toggleCategories(user, "Vehicles");

    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });

  it("does not bring back an asset deleted while it was kept on screen", async () => {
    const user = userEvent.setup();
    const answer = fetchMock.getMockImplementation()!;
    let down = (url: string) => url.includes("limit=24");
    fetchMock.mockImplementation(async (url, init) => {
      if (init?.method === "DELETE") {
        stored = stored.filter((asset) => asset.id !== "id-1");
        return new Response(null, { status: 204 });
      }
      return down(url) ? broken() : answer(url, init);
    });
    open();
    await loaded();
    await user.selectOptions(sizes(), "24");
    await screen.findByRole("alert");

    await user.click(screen.getByRole("button", { name: "More actions for Asset 01" }));
    await user.click(screen.getByRole("menuitem", { name: "Delete" }));
    await user.click(within(screen.getByRole("alertdialog")).getByRole("button", { name: "Delete" }));
    await waitFor(() => expect(screen.queryByRole("link", { name: "Asset 01" })).not.toBeInTheDocument());
    down = (url) => url.includes("limit=");

    await user.selectOptions(sizes(), "12");

    await screen.findByRole("alert");
    expect(screen.getByRole("link", { name: "Asset 02" })).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: "Asset 01" })).not.toBeInTheDocument();
    fetchMock.mockImplementation(answer);
  });

  it("asks again on the next visit after a lost connection", async () => {
    const user = userEvent.setup();
    const answer = fetchMock.getMockImplementation()!;
    fetchMock.mockImplementation(async (url, init) => (url.includes("limit=24") ? offline() : answer(url, init)));
    const { client, view } = bounded();
    await loaded();
    await user.selectOptions(sizes(), "24");
    await screen.findByRole("alert");
    view.unmount();
    fetchMock.mockImplementation(answer);
    fetchMock.mockClear();

    bounded(client);

    await waitFor(() => expect(shown()).toBe(24));
    expect(listRequests()).toEqual(["/api/assets?limit=24"]);
    expect(screen.queryByText("Connection Problem")).not.toBeInTheDocument();
  });

  it("asks once when the server keeps refusing the sign-in", async () => {
    vi.spyOn(console, "error").mockImplementation(() => {});
    // The boundary renews the token and shows the page again; after that the renewal fails.
    let renewals = 0;
    const signIn = msalInstance as unknown as { acquireTokenSilent: () => Promise<unknown> };
    const answer = fetchMock.getMockImplementation()!;
    fetchMock.mockImplementation(async (url, init) => {
      if (url.includes("summary")) return answer(url, init);
      vi.spyOn(signIn, "acquireTokenSilent").mockImplementation(async () => {
        if (++renewals > 3) throw new Error("stop");
        return { accessToken: "test-token" };
      });
      return json({ code: "AUTH_REQUIRED" }, 401);
    });

    bounded();
    await waitFor(() => expect(renewals).toBeGreaterThan(3));
    await act(() => new Promise((resolve) => setTimeout(resolve, 100)));

    expect(listRequests()).toHaveLength(1);
    fetchMock.mockImplementation(answer);
  });

  it("keeps the size choice and its focus while another size of a failed category is read", async () => {
    const user = userEvent.setup();
    localStorage.setItem("assets-page-size", "24");
    open();
    await loaded();
    vehiclesFrom(broken);
    await toggleCategories(user, "Vehicles");
    await screen.findByRole("alert");
    hold = (url) => (url.searchParams.get("limit") === "48" ? new Promise(() => {}) : undefined);

    await user.selectOptions(sizes(), "48");

    expect(sizes()).toHaveValue("48");
    expect(sizes()).toHaveFocus();
  });
});
