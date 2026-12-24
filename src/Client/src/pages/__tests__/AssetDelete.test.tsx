/** Deleting with the real service hooks: the deleted asset must not come back from the cache. */
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { HelmetProvider } from "react-helmet-async";
import { createMemoryRouter, RouterProvider } from "react-router-dom";
import { TooltipProvider } from "@/components/ui/tooltip";
import { useAssets, useDeleteAsset } from "@/services/asset-service";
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
  if (url === "/api/assets") return json(deleted ? [] : [asset]);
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
  const { data } = useAssets();
  const remove = useDeleteAsset();
  return (
    <>
      <h1>Assets list</h1>
      {data?.map(item => <button key={item.id} onClick={() => remove.mutate(item.id)}>Delete {item.name}</button>)}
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
