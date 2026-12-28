import { afterEach, describe, expect, it, vi } from "vitest";
import { renderHook, waitFor } from "@testing-library/react";
import { QueryClientProvider } from "@tanstack/react-query";
import { createQueryClient } from "@/lib/query-client";
import { useAssetSummary } from "../asset-service";

vi.mock("@/auth/AuthProvider", () => ({
  msalInstance: { getActiveAccount: () => ({}), acquireTokenSilent: async () => ({ accessToken: "test-token" }) },
}));

afterEach(() => vi.unstubAllGlobals());

describe("the totals on a later visit", () => {
  it.each([[true, 2], [false, 1]])("are read again only if marked out of date (%s)", async (outOfDate, readings) => {
    const fetchMock = vi.fn(async () =>
      new Response("{}", { status: 200, headers: { "Content-Type": "application/json" } }));
    vi.stubGlobal("fetch", fetchMock);
    const client = createQueryClient({ retry: false });
    const visit = () => renderHook(() => useAssetSummary(), {
      wrapper: ({ children }) => <QueryClientProvider client={client}>{children}</QueryClientProvider>,
    });
    const first = visit();
    await waitFor(() => expect(first.result.current.isSuccess).toBe(true));
    first.unmount();
    if (outOfDate) await client.invalidateQueries({ queryKey: ["assets", "summary"], refetchType: "none" });

    const second = visit();
    await waitFor(() => expect(second.result.current.isFetching).toBe(false));
    expect(fetchMock).toHaveBeenCalledTimes(readings);
  });
});
