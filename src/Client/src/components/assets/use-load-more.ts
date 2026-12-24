import { useEffect, useState } from "react";
import { ApiError } from "@/types/api";
import type { AssetDto } from "@/types/assets";
import type { useAssets } from "@/services/asset-service";

const isCursorRefused = (error: unknown) => error instanceof ApiError && error.code === "ASSET_CURSOR_INVALID";

/** Loads the next page and records what arrived, to announce it and to place focus. */
export function useLoadMore(query: ReturnType<typeof useAssets>, shown: AssetDto[], filter: string) {
  const [added, setAdded] = useState<{ count: number; firstId?: string; last: boolean }>();
  useEffect(() => setAdded(undefined), [filter]);

  async function loadMore() {
    if (query.isFetchingNextPage) return;
    const before = new Set(shown.map((asset) => asset.id));
    setAdded(undefined);
    let result = await query.fetchNextPage();
    // The asset a cursor points at has changed: read the loaded pages again, from the first
    // one, for fresh cursors. As many pages as before stay on screen.
    if (isCursorRefused(result.error)) {
      const reloaded = await query.refetch();
      if (reloaded.isError) return;
      result = await query.fetchNextPage();
    }
    if (result.isError || !result.data) return;
    const arrived = result.data.pages.flatMap((page) => page.items).filter((asset) => !before.has(asset.id));
    setAdded({ count: arrived.length, firstId: arrived[0]?.id, last: !result.hasNextPage });
  }

  return { added, loadMore };
}
