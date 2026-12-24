/**
 * The API's asset versions, through the real pages, hooks and service: a change is only accepted
 * for the version that was read.
 */
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe, toHaveNoViolations } from "jest-axe";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { HelmetProvider } from "react-helmet-async";
import { createMemoryRouter, RouterProvider } from "react-router-dom";
import { TooltipProvider } from "@/components/ui/tooltip";
import { shouldThrowApiError } from "@/lib/should-throw-api-error";
import type { AssetPage } from "@/types/assets";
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

const OLD = "00000000000000a1";
const NEW = "00000000000000b2";

const stored = {
  id: "a1", name: "Old truck", type: "Other", currentValue: 100, isDepreciable: false, isDisposed: false,
  hasBeneficiaries: false, createdAt: "2024-01-01T00:00:00Z", beneficiaries: [], version: OLD,
};
let server = { ...stored };
let failReads = false;

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });

/** A small API that enforces versions. */
const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
  const method = init?.method ?? "GET";
  if (method === "PUT" || method === "DELETE") {
    const sent = new Headers(init?.headers).get("If-Match");
    if (sent !== `"${server.version}"`) return json({ code: "ASSET_VERSION_STALE", message: "x" }, 412);
    if (method === "DELETE") return new Response(null, { status: 204 });
    server = { ...server, ...JSON.parse(init!.body as string), version: "00000000000000c3" };
    return json(server);
  }
  if (failReads) return json({ code: "SERVER_ERROR", message: "x" }, 500);
  if (url === "/api/assets/summary") {
    return json({ totalValue: 100, totalAssets: 1, disposedAssets: 0, byType: [{ type: "Other", count: 1, totalValue: 100 }] });
  }
  return json(url === "/api/assets" ? { items: [server] } : server);
});

const writes = () => fetchMock.mock.calls
  .filter(([, init]) => init?.method === "PUT" || init?.method === "DELETE")
  .map(([, init]) => `${init!.method} ${new Headers(init!.headers).get("If-Match")}`);

/** Someone else saves the asset. */
const changeElsewhere = () => { server = { ...server, name: "Renamed elsewhere", version: NEW }; };

beforeEach(() => {
  server = { ...stored };
  failReads = false;
  fetchMock.mockClear();
  vi.stubGlobal("fetch", fetchMock);
  window.HTMLElement.prototype.scrollIntoView = vi.fn();
});
afterEach(() => vi.unstubAllGlobals());

function renderAt(path: string) {
  const client = new QueryClient({
    defaultOptions: {
      queries: { retry: false, throwOnError: shouldThrowApiError },
      mutations: { throwOnError: shouldThrowApiError },
    },
  });
  const router = createMemoryRouter(
    [{ path: "/assets", element: <Assets /> }, { path: "/assets/:id/edit", element: <AssetEditor /> }],
    { initialEntries: [path] },
  );
  const view = render(
    <HelmetProvider>
      <QueryClientProvider client={client}>
        <TooltipProvider><RouterProvider router={router} /></TooltipProvider>
      </QueryClientProvider>
    </HelmetProvider>,
  );
  return { client, router, ...view };
}

const name = () => screen.getByRole("textbox", { name: /^Name/ });
const openEditor = async () => {
  const view = renderAt("/assets/a1/edit");
  await screen.findByRole("textbox", { name: /^Name/ });
  return view;
};
const rename = async (user: ReturnType<typeof userEvent.setup>, text: string) => {
  await user.clear(name());
  await user.type(name(), text);
};
const save = (user: ReturnType<typeof userEvent.setup>) =>
  user.click(screen.getByRole("button", { name: "Save changes" }));
const askToDelete = async (user: ReturnType<typeof userEvent.setup>) => {
  await user.click(await screen.findByRole("button", { name: "More actions" }));
  await user.click(screen.getByRole("menuitem", { name: "Delete" }));
};
const staleSummary = () => screen.findByRole("group", { name: "This asset has changed" });

describe("saving with versions", () => {
  it("sends the version that was loaded, even after a background refresh", async () => {
    const { client } = await openEditor();
    const user = userEvent.setup();
    changeElsewhere();
    await act(() => client.refetchQueries({ queryKey: ["assets", "a1"] }));

    await rename(user, "Mine");
    await save(user);

    await staleSummary();
    expect(writes()).toEqual([`PUT "${OLD}"`]);
  });

  it("keeps what was typed after a conflict and does not send it again", async () => {
    const { container } = await openEditor();
    const user = userEvent.setup();
    changeElsewhere();
    await rename(user, "Mine");
    await save(user);

    const summary = await staleSummary();
    expect(summary).toHaveFocus();
    expect(summary).toHaveTextContent("It changed after you opened it");
    expect(summary).not.toHaveTextContent(/not saved/i);
    expect(within(summary).getByRole("button", { name: "Load latest version" })).toBeInTheDocument();
    expect(name()).toHaveValue("Mine");
    expect(writes()).toHaveLength(1);
    expect(await axe(container)).toHaveNoViolations();
  }, 20000);

  it("loads the latest when asked, and saves that version next", async () => {
    await openEditor();
    const user = userEvent.setup();
    changeElsewhere();
    await rename(user, "Mine");
    await save(user);

    await user.click(within(await staleSummary()).getByRole("button", { name: "Load latest version" }));

    await waitFor(() => expect(name()).toHaveValue("Renamed elsewhere"));
    expect(screen.queryByRole("group", { name: "This asset has changed" })).not.toBeInTheDocument();
    expect(writes()).toHaveLength(1);
    await rename(user, "Mine again");
    await save(user);
    await waitFor(() => expect(writes()).toEqual([`PUT "${OLD}"`, `PUT "${NEW}"`]));
  });

  it("keeps what was typed when the latest cannot be loaded", async () => {
    await openEditor();
    const user = userEvent.setup();
    changeElsewhere();
    await rename(user, "Mine");
    await save(user);
    const summary = await staleSummary();

    failReads = true;
    await user.click(within(summary).getByRole("button", { name: "Load latest version" }));

    await waitFor(() => expect(summary).toHaveTextContent("could not be loaded"));
    expect(name()).toHaveValue("Mine");
  });

  it("keeps the version of the response even when the list cannot be read again", async () => {
    const { client, router } = renderAt("/assets");
    const user = userEvent.setup();
    await screen.findByText("Old truck");
    await act(() => router.navigate("/assets/a1/edit"));
    await screen.findByRole("textbox", { name: /^Name/ });
    await rename(user, "Mine");
    failReads = true;
    await save(user);

    await waitFor(() => expect(router.state.location.pathname).toBe("/assets"));
    const listed = client.getQueriesData<{ pages: AssetPage[] }>({ queryKey: ["assets", "list"] })
      .flatMap(([, data]) => data?.pages.flatMap((page) => page.items) ?? []);
    expect(listed).toEqual([expect.objectContaining({ name: "Mine", version: "00000000000000c3" })]);
  });
});

describe("deleting with versions", () => {
  const confirm = (user: ReturnType<typeof userEvent.setup>) =>
    user.click(within(screen.getByRole("alertdialog")).getByRole("button", { name: "Delete" }));

  async function deleteFromForm(user: ReturnType<typeof userEvent.setup>) {
    await askToDelete(user);
    await confirm(user);
  }

  it("from the form sends the version the form loaded, then offers the latest", async () => {
    const { client, router } = await openEditor();
    const user = userEvent.setup();
    changeElsewhere();
    await act(() => client.refetchQueries({ queryKey: ["assets", "a1"] }));

    await deleteFromForm(user);

    const dialog = screen.getByRole("alertdialog");
    expect(await within(dialog).findByRole("alert")).toHaveTextContent("changed after you opened it");
    expect(within(dialog).queryByRole("button", { name: /Delete|Try again/ })).not.toBeInTheDocument();
    const loadButton = within(dialog).getByRole("button", { name: "Load latest" });
    expect(loadButton).toHaveFocus();
    expect(loadButton).not.toHaveClass("bg-primary");
    expect(writes()).toEqual([`DELETE "${OLD}"`]);

    await user.click(within(dialog).getByRole("button", { name: "Load latest" }));
    await waitFor(() => expect(name()).toHaveValue("Renamed elsewhere"));
    expect(screen.queryByRole("alertdialog")).not.toBeInTheDocument();
    expect(writes()).toHaveLength(1);

    await deleteFromForm(user);
    await waitFor(() => expect(router.state.location.pathname).toBe("/assets"));
    expect(writes()).toEqual([`DELETE "${OLD}"`, `DELETE "${NEW}"`]);
  });

  it("from the list sends the version shown when asked, then offers the latest", async () => {
    const { client } = renderAt("/assets");
    const user = userEvent.setup();
    await screen.findByText("Old truck");
    await askToDelete(user);
    changeElsewhere();
    await act(() => client.refetchQueries({ queryKey: ["assets"] }));

    await confirm(user);

    const dialog = screen.getByRole("alertdialog");
    await within(dialog).findByRole("alert");
    expect(writes()).toEqual([`DELETE "${OLD}"`]);
    await user.click(within(dialog).getByRole("button", { name: "Load latest" }));

    await waitFor(() => expect(screen.queryByRole("alertdialog")).not.toBeInTheDocument());
    expect(writes()).toHaveLength(1);
    await askToDelete(user);
    await confirm(user);
    await waitFor(() => expect(writes()).toEqual([`DELETE "${OLD}"`, `DELETE "${NEW}"`]));
  });
});
