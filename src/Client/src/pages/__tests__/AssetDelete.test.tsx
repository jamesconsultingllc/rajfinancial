/** Deleting with the real service hooks: the deleted asset must not come back from the cache. */
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { HelmetProvider } from "react-helmet-async";
import { createMemoryRouter, RouterProvider } from "react-router-dom";
import { TooltipProvider } from "@/components/ui/tooltip";
import { useAssets, useDeleteAsset } from "@/services/asset-service";
import { shouldThrowApiError } from "@/lib/should-throw-api-error";
import { DeleteAssetDialog } from "@/components/assets/DeleteAssetDialog";
import AssetEditor from "../AssetEditor";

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

const asset = { id: "a1", name: "Old truck", type: "Other", currentValue: 1, beneficiaries: [] };
let deleted = false;
const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
  if (init?.method === "DELETE") {
    deleted = true;
    return new Response(null, { status: 204 });
  }
  if (url === "/api/assets") return json({ items: deleted ? [] : [asset] });
  return deleted ? json({ code: "ASSET_NOT_FOUND", message: "x" }, 404) : json(asset);
});

beforeEach(() => {
  deleted = false;
  fetchMock.mockClear();
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => vi.unstubAllGlobals());

const newClient = () => new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 60_000 } } });

function ListStandIn() {
  const query = useAssets();
  const data = query.data?.pages.flatMap((page) => page.items);
  const remove = useDeleteAsset();
  return (
    <>
      <h1>Assets list</h1>
      {data?.map(item => <button key={item.id} onClick={() => remove.mutate({ id: item.id, version: item.version })}>Delete {item.name}</button>)}
    </>
  );
}

describe("deleting an asset", () => {
  it("from the list evicts its cached detail", async () => {
    const client = newClient();
    client.setQueryData(["assets", "a1"], asset);
    render(<QueryClientProvider client={client}><ListStandIn /></QueryClientProvider>);
    await userEvent.setup().click(await screen.findByRole("button", { name: "Delete Old truck" }));
    await waitFor(() => expect(client.getQueryData(["assets", "a1"])).toBeUndefined());
    await waitFor(() => expect(screen.queryByRole("button")).not.toBeInTheDocument());
  });

  it("from its own page returns to the list without asking for it again", async () => {
    const client = newClient();
    const router = createMemoryRouter(
      [
        { path: "/assets", element: <ListStandIn /> },
        { path: "/assets/:id/edit", element: <AssetEditor /> },
      ],
      { initialEntries: ["/assets/a1/edit"] },
    );
    render(
      <HelmetProvider>
        <QueryClientProvider client={client}>
          <TooltipProvider><RouterProvider router={router} /></TooltipProvider>
        </QueryClientProvider>
      </HelmetProvider>,
    );
    const user = userEvent.setup();
    await user.click(await screen.findByRole("button", { name: "More actions" }));
    await user.click(screen.getByRole("menuitem", { name: "Delete" }));
    await user.click(within(screen.getByRole("alertdialog")).getByRole("button", { name: "Delete" }));
    expect(await screen.findByRole("heading", { name: "Assets list" })).toBeInTheDocument();
    const detailReads = fetchMock.mock.calls.filter(([url, init]) => url === "/api/assets/a1" && !init?.method);
    expect(detailReads).toHaveLength(1);
    expect(client.getQueryData(["assets", "a1"])).toBeUndefined();
  });
});

/** The app sends 401, 403 and network failures to an error boundary by default; a delete must not. */
describe("a delete that fails", () => {
  const appClient = () => new QueryClient({
    defaultOptions: {
      queries: { retry: false, throwOnError: shouldThrowApiError },
      mutations: { throwOnError: shouldThrowApiError },
    },
  });

  it.each([
    ["an expired session", () => Promise.resolve(json({ code: "AUTH_REQUIRED", message: "x" }, 401))],
    ["refused access", () => Promise.resolve(json({ code: "FORBIDDEN", message: "x" }, 403))],
    ["no network", () => Promise.reject(new TypeError("Failed to fetch"))],
  ])("because of %s stays in the dialog and can be retried", async (_case, failure) => {
    fetchMock.mockImplementationOnce(failure);
    const onClose = vi.fn();
    render(
      <QueryClientProvider client={appClient()}>
        <DeleteAssetDialog asset={{ id: "a1", name: "Old truck", version: "0000000000000001" }} onClose={onClose} />
      </QueryClientProvider>,
    );
    const user = userEvent.setup();
    const dialog = screen.getByRole("alertdialog");

    await user.click(within(dialog).getByRole("button", { name: "Delete" }));

    expect(await within(dialog).findByRole("alert")).toHaveTextContent("Old truck");
    expect(onClose).not.toHaveBeenCalled();
    await user.click(within(dialog).getByRole("button", { name: "Try again" }));
    await waitFor(() => expect(onClose).toHaveBeenCalled());
  });
});
