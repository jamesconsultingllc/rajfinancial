/** What the cached lists hold after a change, when reading them again is slow or fails. */
import { afterEach, describe, expect, it, vi } from "vitest";
import { act, renderHook, waitFor } from "@testing-library/react";
import { type InfiniteData, QueryClientProvider } from "@tanstack/react-query";
import { createQueryClient } from "@/lib/query-client";
import type { AssetPage } from "@/types/assets";
import { useAssets, useAssetSummary, useCreateAsset, useDeleteAsset, useUpdateAsset } from "../asset-service";

vi.mock("@/auth/AuthProvider", () => ({
  msalInstance: { getActiveAccount: () => ({}), acquireTokenSilent: async () => ({ accessToken: "test-token" }) },
}));

afterEach(() => vi.unstubAllGlobals());

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const vehicle = { id: "a", version: "1", type: "Vehicle", name: "Car", isDisposed: false };
const other = { ...vehicle, id: "b", name: "Van" };

/** Lists answer with `items` until `readsFail` or `readsHang` is set; writes answer with `written`. */
function server() {
  const state = { items: [vehicle, other], written: vehicle as object, readsFail: false, readsHang: false, reads: 0 };
  vi.stubGlobal("fetch", vi.fn(async (_url: string, init?: RequestInit) => {
    if (init?.method === "DELETE") return new Response(null, { status: 204 });
    if (init?.method && init.method !== "GET") return json(state.written);
    state.reads += 1;
    if (state.readsHang) return new Promise<Response>(() => {});
    if (state.readsFail) return json({ code: "SERVER_ERROR", message: "x" }, 500);
    return json({ items: state.items });
  }));
  return state;
}

function setup() {
  const client = createQueryClient({ retry: false });
  const wrapper = ({ children }: { children: React.ReactNode }) =>
    <QueryClientProvider client={client}>{children}</QueryClientProvider>;
  const ids = (type?: string) => client.getQueryData<InfiniteData<AssetPage>>(["assets", "list", type ? { type } : {}])
    ?.pages.flatMap((page) => page.items.map((item) => item.id));
  const visit = async (type?: string) => {
    const view = renderHook(() => useAssets(type ? { type } : {}), { wrapper });
    await waitFor(() => expect(view.result.current.data).toBeDefined());
    return view;
  };
  return { client, wrapper, ids, visit };
}

const writes = [
  ["a create", useCreateAsset, {}],
  ["an update", useUpdateAsset, { id: "a", data: {}, version: "1" }],
  ["a delete", useDeleteAsset, { id: "a", version: "1" }],
] as const;

describe("asset writes", () => {
  it.each(writes)("finishes %s without waiting for the lists to be read again", async (_name, useWrite, input) => {
    const state = server();
    const { wrapper, visit } = setup();
    await visit();
    state.readsHang = true;
    const { result } = renderHook(() => useWrite(), { wrapper });

    let done = false;
    act(() => { (result.current.mutateAsync as (value: unknown) => Promise<unknown>)(input).then(() => { done = true; }); });

    await waitFor(() => expect(done).toBe(true));
  });

  it("reads a list again on the next visit when its reading after a change failed", async () => {
    const state = server();
    const { wrapper, visit } = setup();
    (await visit()).unmount();
    state.readsFail = true;
    const { result } = renderHook(() => useCreateAsset(), { wrapper });
    await act(() => result.current.mutateAsync({} as never));
    await waitFor(() => expect(state.reads).toBe(2));

    state.readsFail = false;
    state.items = [vehicle, other, { ...vehicle, id: "c" }];
    const again = await visit();

    await waitFor(() => expect(again.result.current.data?.pages[0].items).toHaveLength(3));
  });

  it("moves an asset whose type changed out of the old type's list", async () => {
    const state = server();
    const { wrapper, ids, visit } = setup();
    await visit();
    await visit("Vehicle");
    state.readsFail = true;
    state.written = { ...vehicle, type: "Other" };
    const { result } = renderHook(() => useUpdateAsset(), { wrapper });

    await act(() => result.current.mutateAsync({ id: "a", data: {} as never, version: "1" }));

    expect(ids("Vehicle")).toEqual(["b"]);
    expect(ids()).toEqual(["a", "b"]);
  });

  it.each([
    ["the server fails", async () => json({ code: "SERVER_ERROR", message: "x" }, 503)],
    ["the connection drops", async () => { throw new TypeError("offline"); }],
  ])("reads the list on screen again when %s during a create", async (_case, answer) => {
    const state = server();
    const { wrapper, visit } = setup();
    const page = await visit();
    const normal = vi.mocked(fetch).getMockImplementation()!;
    vi.mocked(fetch).mockImplementation(async (url, init) => init?.method === "POST" ? answer() : normal(url, init));
    state.items = [vehicle, other, { ...vehicle, id: "c" }];
    const { result } = renderHook(() => useCreateAsset(), { wrapper });

    await act(() => result.current.mutateAsync({} as never).catch(() => {}));

    await waitFor(() => expect(page.result.current.data?.pages[0].items).toHaveLength(3));
  });

  it.each(writes)("does not take totals read before %s for the ones after it", async (_name, useWrite, input) => {
    server();
    const { wrapper } = setup();
    const normal = vi.mocked(fetch).getMockImplementation()!;
    let answerOld: (response: Response) => void = () => {};
    let summaries = 0;
    vi.mocked(fetch).mockImplementation(async (url, init) => {
      if (!String(url).includes("summary")) return normal(url, init);
      summaries += 1;
      return summaries === 1 ? new Promise<Response>((resolve) => { answerOld = resolve; }) : json({ totalAssets: 2 });
    });
    const totals = renderHook(() => useAssetSummary(), { wrapper });
    await waitFor(() => expect(summaries).toBe(1));
    const { result } = renderHook(() => useWrite(), { wrapper });

    await act(() => (result.current.mutateAsync as (value: unknown) => Promise<unknown>)(input));
    await act(async () => answerOld(json({ totalAssets: 1 })));

    await waitFor(() => expect(totals.result.current.data).toEqual({ totalAssets: 2 }));
  });

  it.each([["unsure", 503], ["refused as behind", 412]])(
    "does not take totals read before a change that was %s for current ones", async (_case, status) => {
      server();
      const { wrapper } = setup();
      let answerOld: (response: Response) => void = () => {};
      let summaries = 0;
      vi.mocked(fetch).mockImplementation(async (url, init) => {
        if (init?.method === "PUT") return json({ code: "X", message: "x" }, status);
        if (!String(url).includes("summary")) return json({ items: [] });
        summaries += 1;
        return summaries === 1 ? new Promise<Response>((resolve) => { answerOld = resolve; }) : json({ totalAssets: 2 });
      });
      const totals = renderHook(() => useAssetSummary(), { wrapper });
      await waitFor(() => expect(summaries).toBe(1));
      const { result } = renderHook(() => useUpdateAsset(), { wrapper });

      await act(() => result.current.mutateAsync({ id: "a", data: {} as never, version: "1" }).catch(() => {}));
      await act(async () => answerOld(json({ totalAssets: 1 })));

      await waitFor(() => expect(totals.result.current.data).toEqual({ totalAssets: 2 }));
    });

  it("takes a deleted asset out of the cached lists even if they cannot be read again", async () => {
    const state = server();
    const { wrapper, ids, visit } = setup();
    await visit();
    (await visit("Vehicle")).unmount();
    state.readsFail = true;
    const { result } = renderHook(() => useDeleteAsset(), { wrapper });

    await act(() => result.current.mutateAsync({ id: "a", version: "1" }));

    expect(ids()).toEqual(["b"]);
    expect(ids("Vehicle")).toEqual(["b"]);
  });
});

describe("lists of several types", () => {
  it("keeps an asset whose type is one of them, and drops one that is none", async () => {
    const state = server();
    const { client, wrapper, visit } = setup();
    await visit("Vehicle,Other");
    state.readsFail = true;
    const { result } = renderHook(() => useUpdateAsset(), { wrapper });
    const ids = () => client.getQueryData<InfiniteData<AssetPage>>(["assets", "list", { type: "Vehicle,Other" }])
      ?.pages.flatMap((page) => page.items.map((item) => item.id));

    state.written = { ...vehicle, type: "Other" };
    await act(() => result.current.mutateAsync({ id: "a", data: {} as never, version: "1" }));
    expect(ids()).toEqual(["a", "b"]);

    state.written = { ...vehicle, type: "Business" };
    await act(() => result.current.mutateAsync({ id: "a", data: {} as never, version: "1" }));
    expect(ids()).toEqual(["b"]);
  });
});
