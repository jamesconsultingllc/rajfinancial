import { useEffect, useRef, useState } from "react";
import { ApiError } from "@/types/api";
import type { AssetDto } from "@/types/assets";
import type { useAssets } from "@/services/asset-service";
import { uniqueAssets } from "./assets-summary";

const isCursorRefused = (error: unknown) => error instanceof ApiError && error.code === "ASSET_CURSOR_INVALID";

/** Loads the next page and records what arrived, to announce it and to place focus. */
export function useLoadMore(query: ReturnType<typeof useAssets>, shown: AssetDto[], filter: string) {
  const [added, setAdded] = useState<{ count: number; firstId?: string; last: boolean }>();
  // Counts filter changes: a page asked for under an earlier one is not announced.
  const asked = useRef(0);
  useEffect(() => {
    asked.current += 1;
    setAdded(undefined);
  }, [filter]);

  async function loadMore() {
    if (query.isFetchingNextPage) return;
    const before = new Set(shown.map((asset) => asset.id));
    setAdded(undefined);
    const under = asked.current;
    const moved = () => asked.current !== under;
    let result = await query.fetchNextPage();
    if (moved()) return;
    // The asset a cursor points at has changed: read the loaded pages again, from the first
    // one, for fresh cursors. As many pages as before stay on screen.
    if (isCursorRefused(result.error)) {
      const reloaded = await query.refetch();
      if (reloaded.isError || moved()) return;
      result = await query.fetchNextPage();
    }
    if (moved() || result.isError || !result.data) return;
    const arrived = uniqueAssets(result.data.pages).filter((asset) => !before.has(asset.id));
    setAdded({ count: arrived.length, firstId: arrived[0]?.id, last: !result.hasNextPage });
  }

  return { added, loadMore };
}
