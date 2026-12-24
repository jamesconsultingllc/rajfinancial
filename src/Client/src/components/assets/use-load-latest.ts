import { useState } from "react";
import { useQueryClient } from "@tanstack/react-query";

/** For a dialog whose asset turned out to have changed: shows it as it is now, then closes. */
export function useLoadLatest(onLoadLatest: (() => Promise<boolean>) | undefined, close: () => void) {
  const queryClient = useQueryClient();
  const [loading, setLoading] = useState(false);
  const [loadFailed, setLoadFailed] = useState(false);

  async function loadLatest() {
    if (loading) return;
    setLoading(true);
    setLoadFailed(false);
    // Without a reader of its own, the list behind reads the assets again. The totals follow
    // by themselves, and failing to read them is no reason to keep the dialog.
    const loaded = onLoadLatest
      ? await onLoadLatest()
      : await queryClient.refetchQueries({ queryKey: ["assets", "list"], type: "active" }, { throwOnError: true }).then(() => true, () => false);
    setLoading(false);
    if (loaded) close();
    else setLoadFailed(true);
  }

  return { loading, loadFailed, loadLatest, reset: () => setLoadFailed(false) };
}
