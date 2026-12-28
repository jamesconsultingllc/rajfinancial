/**
 * Marking an asset as sold or disposed and restoring it, through the real pages, hooks and
 * service, with answers in the shapes the API writes (AB#1306).
 */
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe, toHaveNoViolations } from "jest-axe";
import { toast } from "sonner";
import { QueryClientProvider } from "@tanstack/react-query";
import { HelmetProvider } from "react-helmet-async";
import { createMemoryRouter, RouterProvider } from "react-router-dom";
import { TooltipProvider } from "@/components/ui/tooltip";
import { createQueryClient } from "@/lib/query-client";
import disposal from "@/test/fixtures/assets/disposal.json";
import errors from "@/test/fixtures/assets/asset-errors.json";
import { categoriesButton, toggleCategories } from "@/test/categories";
import Assets from "../Assets";
import AssetEditor from "../AssetEditor";

expect.extend(toHaveNoViolations);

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

const active = {
  id: "a1", version: "00000000000000a1", name: "Old truck", type: "Other", currentValue: 100,
  purchaseDate: "2024-05-10T13:00:00Z", isDepreciable: false, isDisposed: false, hasBeneficiaries: false,
  createdAt: "2024-01-01T00:00:00Z", beneficiaries: [],
};
const gone = {
  ...active, isDisposed: true, disposalDate: "2025-03-14T00:00:00Z", disposalPrice: 900.5, disposalNotes: "Sold to a neighbour",
};
let server: typeof gone | typeof active = { ...active };
/** Answers that replace the next change. */
let refuse: Response | undefined;

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });

const answer = async (url: string, init?: RequestInit) => {
  const { pathname, searchParams } = new URL(url, "http://test");
  if (init?.method === "POST") {
    if (refuse) { const answer = refuse; refuse = undefined; return answer; }
    server = pathname.endsWith("/dispose")
      ? { ...active, ...JSON.parse(init.body as string), isDisposed: true, version: "00000000000000b2" }
      : { ...active, version: "00000000000000c3" };
    return json(server);
  }
  if (pathname.endsWith("/summary")) {
    return json({ totalValue: server.isDisposed ? 0 : 100, totalAssets: server.isDisposed ? 0 : 1,
      disposedAssets: server.isDisposed ? 1 : 0, byType: [] });
  }
  if (pathname.endsWith("/assets")) {
    const wanted = searchParams.get("disposed") ?? "false";
    return json({ items: wanted === "all" || String(server.isDisposed) === wanted ? [server] : [] });
  }
  return json(server);
};
const fetchMock = vi.fn(answer);

const changes = () => fetchMock.mock.calls
  .filter(([, init]) => init?.method === "POST")
  .map(([url, init]) => ({
    url, ifMatch: new Headers(init!.headers).get("If-Match"),
    body: init!.body ? JSON.parse(init!.body as string) : undefined,
  }));

beforeEach(() => {
  server = { ...active };
  refuse = undefined;
  fetchMock.mockClear();
  vi.mocked(toast.success).mockClear();
  vi.stubGlobal("fetch", fetchMock);
  localStorage.clear();
  window.HTMLElement.prototype.scrollIntoView = vi.fn();
});
afterEach(() => vi.unstubAllGlobals());

function renderAt(path: string) {
  const client = createQueryClient({ retry: false });
  const router = createMemoryRouter(
    [{ path: "/assets", element: <Assets /> }, { path: "/assets/:id/edit", element: <AssetEditor /> }],
    { initialEntries: [path] },
  );
  return render(
    <HelmetProvider>
      <QueryClientProvider client={client}>
        <TooltipProvider><RouterProvider router={router} /></TooltipProvider>
      </QueryClientProvider>
    </HelmetProvider>,
  );
}

type User = ReturnType<typeof userEvent.setup>;
const DISPOSE = "Mark as sold or disposed";

/** Opens the menu by keyboard and picks an item. */
async function pick(user: User, item: string) {
  (await screen.findByRole("button", { name: /^More actions for / })).focus();
  await user.keyboard("{Enter}");
  screen.getByRole("menuitem", { name: item }).focus();
  await user.keyboard("{Enter}");
}
const show = async (user: User, view: string) =>
  user.selectOptions(await screen.findByRole("combobox", { name: "Show" }), view);
const dateField = (dialog: HTMLElement) => within(dialog).getByLabelText(/^Date/);
const fill = async (user: User, dialog: HTMLElement, date = "2025-03-14") => {
  await user.type(dateField(dialog), date);
  await user.type(within(dialog).getByLabelText(/^Price/), "1,900.50");
  await user.type(within(dialog).getByLabelText(/^Notes/), "Sold to a neighbour");
};
const submit = (user: User, dialog: HTMLElement) => user.click(within(dialog).getByRole("button", { name: DISPOSE }));

async function openDispose(user: User) {
  await pick(user, DISPOSE);
  return screen.findByRole("dialog", { name: DISPOSE });
}

describe("marking as sold or disposed from the list", () => {
  it("sends the date, price, notes and version, then leaves the active list", async () => {
    renderAt("/assets");
    const user = userEvent.setup();
    const dialog = await openDispose(user);
    await fill(user, dialog);

    await submit(user, dialog);

    await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
    expect(changes()).toEqual([{
      url: "/api/assets/a1/dispose", ifMatch: "\"00000000000000a1\"",
      body: { disposalDate: "2025-03-14T00:00:00Z", disposalPrice: 1900.5, disposalNotes: "Sold to a neighbour" },
    }]);
    expect(Object.keys(disposal.request)).toEqual(Object.keys(changes()[0].body));
    expect(toast.success).toHaveBeenCalledWith("\"Old truck\" is marked as sold or disposed");
    await waitFor(() => expect(screen.getByRole("heading", { level: 1, name: "Assets" })).toHaveFocus());
    expect(await screen.findByRole("heading", { name: "No active assets" })).toBeInTheDocument();
  });

  it("leaves out an empty price and notes", async () => {
    renderAt("/assets");
    const user = userEvent.setup();
    const dialog = await openDispose(user);
    await user.type(dateField(dialog), "2025-03-14");
    await submit(user, dialog);
    await waitFor(() => expect(changes()).toHaveLength(1));
    expect(changes()[0].body).toEqual({ disposalDate: "2025-03-14T00:00:00Z" });
  });

  it.each([
    ["", "Enter the date."],
    ["2024-05-09", "The date cannot be before the purchase date."],
    ["2999-01-01", "The date cannot be in the future."],
  ])("refuses the date %s at the field, without sending it", async (date, message) => {
    renderAt("/assets");
    const user = userEvent.setup();
    const dialog = await openDispose(user);
    if (date) await user.type(dateField(dialog), date);

    await submit(user, dialog);

    expect(dateField(dialog)).toHaveFocus();
    expect(dateField(dialog)).toHaveAttribute("aria-invalid", "true");
    expect(dateField(dialog)).toHaveAccessibleDescription(message);
    expect(changes()).toHaveLength(0);
    expect(await axe(dialog)).toHaveNoViolations();
  }, 20000);

  it("shows the server's refusal of the date at the field", async () => {
    renderAt("/assets");
    const user = userEvent.setup();
    const dialog = await openDispose(user);
    await fill(user, dialog);
    refuse = json(disposal.ASSET_DISPOSAL_BEFORE_PURCHASE, 400);

    await submit(user, dialog);

    await waitFor(() => expect(dateField(dialog)).toHaveFocus());
    expect(dateField(dialog)).toHaveAccessibleDescription("The date cannot be before the purchase date.");
    expect(within(dialog).getByLabelText(/^Notes/)).toHaveValue("Sold to a neighbour");
  });

  it.each([
    [errors.ASSET_VERSION_STALE, 412, "changed after you opened it"],
    [disposal.ASSET_ALREADY_DISPOSED, 409, "already marked as sold or disposed"],
  ])("offers the latest after %s, without sending again", async (body, status, message) => {
    renderAt("/assets");
    const user = userEvent.setup();
    const dialog = await openDispose(user);
    await fill(user, dialog);
    refuse = json(body, status);

    await submit(user, dialog);

    const alert = await within(dialog).findByRole("alert");
    expect(alert).toHaveTextContent(message);
    const load = within(dialog).getByRole("button", { name: "Load latest" });
    expect(load).toHaveFocus();
    expect(within(dialog).queryByRole("button", { name: DISPOSE })).not.toBeInTheDocument();
    await user.click(load);
    await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
    expect(changes()).toHaveLength(1);
  });

  it("keeps what was typed when the change is not confirmed", async () => {
    renderAt("/assets");
    const user = userEvent.setup();
    const dialog = await openDispose(user);
    await fill(user, dialog);
    refuse = json({ code: "SERVER_ERROR", message: "x" }, 500);

    await submit(user, dialog);

    expect(await within(dialog).findByRole("alert")).toHaveTextContent("The change was not confirmed.");
    expect(within(dialog).getByLabelText(/^Notes/)).toHaveValue("Sold to a neighbour");
    await submit(user, dialog);
    await waitFor(() => expect(changes()).toHaveLength(2));
  });

  it("gives focus back to the menu button on cancel", async () => {
    renderAt("/assets");
    const user = userEvent.setup();
    await openDispose(user);
    await user.keyboard("{Escape}");
    await waitFor(() => expect(screen.getByRole("button", { name: /^More actions for / })).toHaveFocus());
    expect(changes()).toHaveLength(0);
  });
});

describe("disposed assets in the list", () => {
  beforeEach(() => { server = { ...gone }; });

  it("are shown only on request, and say so in words", async () => {
    renderAt("/assets");
    const user = userEvent.setup();
    await screen.findByRole("heading", { name: "No active assets" });

    await show(user, "Sold or disposed");

    const link = await screen.findByRole("link", { name: "Old truck" });
    expect(link.closest(".relative")).toHaveTextContent("Sold or disposed");
    expect(screen.queryByText("Needs Attention")).not.toBeInTheDocument();
  });

  it("marks them in the table with all assets shown", async () => {
    localStorage.setItem("assets-view-mode", "table");
    renderAt("/assets");
    const user = userEvent.setup();
    await show(user, "All assets");
    expect((await screen.findByRole("link", { name: "Old truck" })).closest("tr"))
      .toHaveTextContent("Sold or disposed");
  });

  it("are restored only after saying what is removed", async () => {
    renderAt("/assets");
    const user = userEvent.setup();
    await show(user, "Sold or disposed");
    await pick(user, "Restore");
    const dialog = screen.getByRole("alertdialog", { name: "Restore asset" });
    expect(dialog).toHaveAccessibleDescription(/date, price and notes are permanently removed/);
    expect(changes()).toHaveLength(0);

    await user.click(within(dialog).getByRole("button", { name: "Restore" }));

    await waitFor(() => expect(screen.queryByRole("alertdialog")).not.toBeInTheDocument());
    expect(changes()).toEqual([{ url: "/api/assets/a1/restore", ifMatch: "\"00000000000000a1\"", body: undefined }]);
    expect(toast.success).toHaveBeenCalledWith("\"Old truck\" is restored");
    await waitFor(() => expect(screen.getByRole("heading", { level: 1, name: "Assets" })).toHaveFocus());
  });

  it("offers the latest when the asset is not disposed any more", async () => {
    renderAt("/assets");
    const user = userEvent.setup();
    await show(user, "Sold or disposed");
    await pick(user, "Restore");
    refuse = json(disposal.ASSET_NOT_DISPOSED, 409);
    const dialog = screen.getByRole("alertdialog");

    await user.click(within(dialog).getByRole("button", { name: "Restore" }));

    expect(await within(dialog).findByRole("alert")).toHaveTextContent("is not marked as sold or disposed");
    expect(within(dialog).getByRole("button", { name: "Load latest" })).toHaveFocus();
  });
});

describe("showing another set of assets", () => {
  it("is announced, and a reload that fails after a refused change is said", async () => {
    server = { ...gone };
    renderAt("/assets");
    const user = userEvent.setup();
    await show(user, "Sold or disposed");
    await waitFor(() => expect(screen.getByTestId("list-status")).toHaveTextContent("Sold or disposed, All: 1 asset shown."));
    await pick(user, "Restore");
    refuse = json(disposal.ASSET_NOT_DISPOSED, 409);
    const dialog = screen.getByRole("alertdialog");
    await user.click(within(dialog).getByRole("button", { name: "Restore" }));
    const load = await within(dialog).findByRole("button", { name: "Load latest" });
    fetchMock.mockImplementation(async () => json({ code: "SERVER_ERROR", message: "x" }, 500));

    await user.click(load);

    await waitFor(() => expect(within(dialog).getByRole("alert")).toHaveTextContent("The latest version could not be loaded."));
    fetchMock.mockImplementation(answer);
  });
});

describe("on the asset's page", () => {
  const notice = () => screen.queryByRole("region", { name: "Sold or disposed" });

  it("marks the asset and shows the details, then restores it", async () => {
    renderAt("/assets/a1/edit");
    const user = userEvent.setup();
    await screen.findByRole("textbox", { name: /^Name/ });
    expect(notice()).not.toBeInTheDocument();
    const dialog = await openDispose(user);
    expect(dialog).not.toHaveTextContent("unsaved changes");
    await fill(user, dialog);

    await submit(user, dialog);

    await waitFor(() => expect(notice()).toBeInTheDocument());
    expect(notice()).toHaveTextContent("03/14/2025");
    expect(notice()).toHaveTextContent("$1,900.50");
    expect(notice()).toHaveTextContent("Sold to a neighbour");

    await pick(user, "Restore");
    await user.click(within(screen.getByRole("alertdialog")).getByRole("button", { name: "Restore" }));
    await waitFor(() => expect(notice()).not.toBeInTheDocument());
    expect(changes().at(-1)).toMatchObject({ url: "/api/assets/a1/restore", ifMatch: "\"00000000000000b2\"" });
  });

  it("warns that unsaved changes will be lost", async () => {
    renderAt("/assets/a1/edit");
    const user = userEvent.setup();
    await user.type(await screen.findByRole("textbox", { name: /^Name/ }), " 2");
    const dialog = await openDispose(user);
    expect(dialog).toHaveTextContent("Your unsaved changes on this page will be lost.");
  });
});

describe("after the change, when nothing can be read again", () => {
  const failReads = () => fetchMock.mockImplementation(async (url, init) =>
    init?.method === "POST" ? answer(url, init) : json({ code: "X", message: "x" }, 500));
  afterEach(() => fetchMock.mockImplementation(answer));

  it("shows on its page what the server answered, and sends the new version next", async () => {
    renderAt("/assets/a1/edit");
    const user = userEvent.setup();
    await screen.findByRole("textbox", { name: /^Name/ });
    const dialog = await openDispose(user);
    await fill(user, dialog);
    failReads();
    await submit(user, dialog);

    expect(await screen.findByRole("region", { name: "Sold or disposed" })).toBeInTheDocument();
    await pick(user, "Restore");
    await user.click(within(screen.getByRole("alertdialog")).getByRole("button", { name: "Restore" }));

    await waitFor(() => expect(screen.queryByRole("region", { name: "Sold or disposed" })).not.toBeInTheDocument());
    expect(changes().map((change) => change.ifMatch)).toEqual(['"00000000000000a1"', '"00000000000000b2"']);
  });

  it("takes it out of the list it has left", async () => {
    renderAt("/assets");
    const user = userEvent.setup();
    const dialog = await openDispose(user);
    await fill(user, dialog);
    failReads();
    await submit(user, dialog);

    await waitFor(() => expect(screen.queryByRole("link", { name: "Old truck" })).not.toBeInTheDocument());
    expect(screen.getByRole("heading", { level: 1 })).toHaveFocus();
  });

  it("takes a restored asset out of the sold or disposed list", async () => {
    server = { ...gone };
    renderAt("/assets");
    const user = userEvent.setup();
    await show(user, "Sold or disposed");
    await pick(user, "Restore");
    failReads();
    await user.click(within(screen.getByRole("alertdialog")).getByRole("button", { name: "Restore" }));

    await waitFor(() => expect(screen.queryByRole("link", { name: "Old truck" })).not.toBeInTheDocument());
  });
});

describe("correcting what the server refused", () => {
  it("says nothing more about it while the date is typed again", async () => {
    refuse = json(disposal.ASSET_DISPOSAL_BEFORE_PURCHASE, 400);
    renderAt("/assets");
    const user = userEvent.setup();
    const dialog = await openDispose(user);
    await fill(user, dialog);
    await submit(user, dialog);
    await waitFor(() => expect(dateField(dialog)).toHaveAccessibleDescription(/before the purchase/));

    await user.clear(dateField(dialog));
    await user.type(dateField(dialog), "2025-04-01");

    expect(within(dialog).queryByRole("alert")).not.toBeInTheDocument();
  });

  it("says when the price is too high", async () => {
    renderAt("/assets");
    const user = userEvent.setup();
    const dialog = await openDispose(user);
    await user.type(dateField(dialog), "2025-03-14");
    await user.type(within(dialog).getByLabelText(/^Price/), "2000000000000000");
    await submit(user, dialog);

    expect(within(dialog).getByLabelText(/^Price/)).toHaveAccessibleDescription(/too high/);
  });
});

describe("the chosen view", () => {
  it("is still chosen after saving a disposed asset from it", async () => {
    server = { ...gone };
    renderAt("/assets");
    const user = userEvent.setup();
    await show(user, "Sold or disposed");
    await user.click(await screen.findByRole("link", { name: "Old truck" }));
    await user.type(await screen.findByRole("textbox", { name: /^Name/ }), " x");
    await user.click(screen.getByRole("button", { name: "Save changes" }));

    expect(await screen.findByRole("combobox", { name: "Show" })).toHaveValue("disposed");
    expect(await screen.findByRole("link", { name: "Old truck" })).toHaveFocus();
  });

  it("comes from the address", async () => {
    server = { ...gone };
    renderAt("/assets?view=disposed");
    expect(await screen.findByRole("link", { name: "Old truck" })).toBeInTheDocument();
    expect(screen.getByRole("combobox", { name: "Show" })).toHaveValue("disposed");
  });

  it("is announced by its name", async () => {
    renderAt("/assets");
    const user = userEvent.setup();
    await screen.findByRole("link", { name: "Old truck" });
    await show(user, "All assets");
    await show(user, "Active assets");
    await waitFor(() => expect(screen.getByTestId("list-status")).toHaveTextContent("Active assets"));
  });

  it.each([
    ["disposed", "Show active assets"],
    ["active", "Show sold or disposed"],
  ])("keeps focus when the %s view has nothing and its button is used", async (view, button) => {
    server = view === "disposed" ? { ...active } : { ...gone };
    renderAt(`/assets?view=${view}`);
    const user = userEvent.setup();
    await user.click(await screen.findByRole("button", { name: button }));
    expect(screen.getByRole("heading", { level: 1 })).toHaveFocus();
  });

  it("shows every asset when asked from a filter with no match", async () => {
    server = { ...gone };
    renderAt("/assets?view=disposed");
    const user = userEvent.setup();
    await screen.findByRole("link", { name: "Old truck" });
    fetchMock.mockImplementation(async (url, init) =>
      url.includes("type=") ? json({ items: [] }) : answer(url, init));
    await toggleCategories(user, "Vehicles");
    await user.click(await screen.findByRole("button", { name: "Show all assets" }));
    fetchMock.mockImplementation(answer);

    expect(screen.getByRole("combobox", { name: "Show" })).toHaveValue("all");
    expect(categoriesButton()).toHaveAccessibleName("Categories All categories");
  });

  it("does not claim there are no assets when the totals cannot be read", async () => {
    server = { ...gone };
    fetchMock.mockImplementation(async (url, init) =>
      url.includes("/summary") ? json({ code: "X", message: "x" }, 500) : answer(url, init));
    renderAt("/assets");

    expect(await screen.findByRole("button", { name: "Show sold or disposed" })).toBeInTheDocument();
    expect(screen.queryByRole("heading", { name: "No assets yet" })).not.toBeInTheDocument();
    fetchMock.mockImplementation(answer);
  });
});

describe("loading the latest", () => {
  it("needs only the list, not the totals", async () => {
    refuse = json(errors.ASSET_VERSION_STALE, 412);
    renderAt("/assets");
    const user = userEvent.setup();
    const dialog = await openDispose(user);
    await fill(user, dialog);
    await submit(user, dialog);
    await within(dialog).findByRole("alert");
    fetchMock.mockImplementation(async (url, init) =>
      url.includes("/summary") ? json({ code: "X", message: "x" }, 500) : answer(url, init));
    await user.click(within(dialog).getByRole("button", { name: "Load latest" }));

    await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
    fetchMock.mockImplementation(answer);
  });
});

const reads = (suffix: string) => fetchMock.mock.calls
  .filter(([url, init]) => !init?.method?.match(/POST|PUT|DELETE/) && new URL(url, "http://test").pathname.endsWith(suffix)).length;

describe("leaving an asset's page", () => {
  it.each(["Cancel", "Assets"])("keeps the chosen view when left by %s", async (name) => {
    server = { ...gone };
    renderAt("/assets/a1/edit?view=disposed");
    await userEvent.setup().click(await screen.findByRole("link", { name }));

    expect(await screen.findByRole("combobox", { name: "Show" })).toHaveValue("disposed");
  });
});

describe("a change whose outcome is not known", () => {
  it.each([
    ["the connection is lost", () => Promise.reject(new TypeError("Failed to fetch"))],
    ["the server fails", async () => json({ code: "X", message: "x" }, 500)],
  ])("is read again when %s", async (_case, outcome) => {
    renderAt("/assets");
    const user = userEvent.setup();
    const dialog = await openDispose(user);
    await fill(user, dialog);
    const before = { list: reads("/assets"), summary: reads("/summary") };
    fetchMock.mockImplementation(async (url, init) => init?.method === "POST" ? outcome() : answer(url, init));
    await submit(user, dialog);
    await within(dialog).findByRole("alert");

    await waitFor(() => expect(reads("/assets")).toBeGreaterThan(before.list));
    expect(reads("/summary")).toBeGreaterThan(before.summary);
    fetchMock.mockImplementation(answer);
  });

  it("is not read again when the server refuses what was sent", async () => {
    refuse = json({ code: "X", message: "x" }, 400);
    renderAt("/assets");
    const user = userEvent.setup();
    const dialog = await openDispose(user);
    await fill(user, dialog);
    const before = reads("/assets");
    await submit(user, dialog);
    await within(dialog).findByRole("alert");

    expect(reads("/assets")).toBe(before);
  });
});

describe("after the only asset is sold and nothing more can be read", () => {
  it.each([
    ["reading fails", async () => json({ code: "X", message: "x" }, 500)],
    ["reading has not finished", () => new Promise<Response>(() => {})],
  ])("does not claim there are no assets while %s", async (_case, read) => {
    renderAt("/assets");
    const user = userEvent.setup();
    const dialog = await openDispose(user);
    await fill(user, dialog);
    fetchMock.mockImplementation(async (url, init) => init?.method === "POST" ? answer(url, init) : read());
    await submit(user, dialog);

    await waitFor(() => expect(screen.queryByText("Old truck")).not.toBeInTheDocument());
    expect(await screen.findByText("No active assets")).toBeInTheDocument();
    expect(screen.queryByText("No assets yet")).not.toBeInTheDocument();
    fetchMock.mockImplementation(answer);
  });
});
