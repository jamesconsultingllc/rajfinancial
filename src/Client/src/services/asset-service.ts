import { useInfiniteQuery, useQuery, useMutation, useQueryClient, type InfiniteData, type QueryClient } from "@tanstack/react-query";
import { apiClient } from "@/services/api-client";
import { shouldThrowApiError } from "@/lib/should-throw-api-error";
import { ApiError } from "@/types/api";
import type {
  AssetDto, AssetDetailDto, AssetPage, CreateAssetRequest, DisposeAssetRequest, PortfolioSummary, UpdateAssetRequest,
} from "@/types/assets";

/** For update and delete: the `version` of the asset as it was read. */
export interface AssetWriteOptions {
  version: string;
}

const assetPath = (id: string) => `/assets/${encodeURIComponent(id)}`;

/** A write never leaves the page to sign in: that would lose what was typed. */
function write<T>(endpoint: string, method: string, data?: unknown, options?: AssetWriteOptions) {
  return apiClient<T>(endpoint, {
    method,
    json: true,
    redirectToSignIn: false,
    body: data === undefined ? undefined : JSON.stringify(data),
    headers: options ? { "If-Match": `"${options.version}"` } : undefined,
  });
}

// --- Raw service functions ---

export async function getAssets(params?: {
  type?: string;
  disposed?: "false" | "true" | "all";
  limit?: number;
  cursor?: string;
}, signal?: AbortSignal): Promise<AssetPage> {
  // The API refuses parameters that are empty or unknown, so only set ones are sent.
  const query = new URLSearchParams();
  if (params?.type) query.set("type", params.type);
  if (params?.disposed) query.set("disposed", params.disposed);
  if (params?.limit) query.set("limit", String(params.limit));
  if (params?.cursor) query.set("cursor", params.cursor);
  const suffix = query.toString();
  return apiClient<AssetPage>(suffix ? `/assets?${suffix}` : "/assets", { json: true, signal });
}

export async function getAssetSummary(): Promise<PortfolioSummary> {
  return apiClient<PortfolioSummary>("/assets/summary", { json: true });
}

export async function getAsset(id: string): Promise<AssetDetailDto> {
  return apiClient<AssetDetailDto>(assetPath(id), { json: true });
}

export async function createAsset(data: CreateAssetRequest): Promise<AssetDto> {
  return write<AssetDto>("/assets", "POST", data);
}

export async function updateAsset(
  id: string, data: UpdateAssetRequest, options: AssetWriteOptions,
): Promise<AssetDto> {
  return write<AssetDto>(assetPath(id), "PUT", data, options);
}

export async function deleteAsset(id: string, options: AssetWriteOptions): Promise<void> {
  return write<void>(assetPath(id), "DELETE", undefined, options);
}

export async function disposeAsset(
  id: string, data: DisposeAssetRequest, options: AssetWriteOptions,
): Promise<AssetDetailDto> {
  return write<AssetDetailDto>(`${assetPath(id)}/dispose`, "POST", data, options);
}

export async function restoreAsset(id: string, options: AssetWriteOptions): Promise<AssetDetailDto> {
  return write<AssetDetailDto>(`${assetPath(id)}/restore`, "POST", undefined, options);
}

// --- TanStack Query hooks ---

/**
 * Also reads again what no page is showing: nothing is read just because a page opens. A change
 * is finished once the server has answered it, so nothing waits for these readings.
 */
function refreshAssets(qc: QueryClient) {
  void qc.invalidateQueries({ queryKey: ["assets"], refetchType: "all" });
}

/**
 * Stops readings of the lists and totals that started before a change: their answers would put
 * back what was there, and count as fresh.
 */
const cancelReads = (qc: QueryClient) =>
  Promise.all([LIST_KEY, SUMMARY_KEY].map((queryKey) => qc.cancelQueries({ queryKey })));

/**
 * Some refusals show that the list and totals are behind. Any other failure but a refusal
 * (a lost connection, a server's failure) leaves it unknown whether the change was made.
 */
async function refreshIfBehind(qc: QueryClient, error: unknown) {
  const refused = error instanceof ApiError && error.status >= 400 && error.status < 500;
  if (!refused || [404, 409, 412].includes(error.status)) {
    await cancelReads(qc);
    qc.invalidateQueries({ queryKey: LIST_KEY, refetchType: "all" });
    qc.invalidateQueries({ queryKey: SUMMARY_KEY, refetchType: "all" });
  }
}

/**
 * With no answer, or a server's failure, the asset may have been added all the same. What no
 * page is showing is dropped; what one is showing stays there and is read again.
 */
async function dropIfUnsure(qc: QueryClient, error: unknown) {
  if (error instanceof ApiError && error.status >= 400 && error.status < 500) return;
  await cancelReads(qc);
  for (const queryKey of [LIST_KEY, SUMMARY_KEY]) {
    qc.removeQueries({ queryKey, type: "inactive" });
    void qc.invalidateQueries({ queryKey });
  }
}

/**
 * Puts the asset the server answered with, and its new version, in the cached lists it belongs
 * to and takes it out of the others, so that they are right even if nothing can be read again.
 */
function keepInLists(qc: QueryClient, saved: AssetDto) {
  for (const { queryKey } of qc.getQueryCache().findAll({ queryKey: LIST_KEY })) {
    const { type, disposed = "false" } = queryKey[2] as { type?: string; disposed?: string };
    const belongs = (disposed === "all" || disposed === String(saved.isDisposed)) && (!type || type.split(",").includes(saved.type));
    const cached = qc.getQueryData<InfiniteData<AssetPage>>(queryKey);
    const held = cached?.pages.some((page) => page.items.some((item: AssetDto) => item.id === saved.id));
    // A list that lacks it now is read afresh when it is next looked at.
    if (belongs && !held) qc.removeQueries({ queryKey, exact: true, type: "inactive" });
    else {
      qc.setQueryData<InfiniteData<AssetPage>>(queryKey, (old) => old && {
        ...old,
        pages: old.pages.map((page) => ({
          ...page,
          items: belongs
            ? page.items.map((item: AssetDto) => item.id === saved.id ? saved : item)
            : page.items.filter((item: AssetDto) => item.id !== saved.id),
        })),
      });
    }
  }
}

/** `keepInLists`, and the asset's own page too. */
function keepSaved(qc: QueryClient, saved: AssetDetailDto) {
  qc.setQueryData<AssetDetailDto>(["assets", saved.id], (cached) => cached && saved);
  keepInLists(qc, saved);
}

const SUMMARY_KEY = ["assets", "summary"];
const LIST_KEY = ["assets", "list"];

/** `type` is one type or several, separated by commas in the order of the categories. */
export function useAssets(
  params?: { type?: string; disposed?: "true" | "all"; limit?: number },
  /** Whether assets from an earlier choice can stay on screen if this one cannot be read. */
  keepsShown = false,
) {
  return useInfiniteQuery({
    queryKey: [...LIST_KEY, params ?? {}],
    // A read that is no longer wanted is stopped.
    queryFn: ({ pageParam, signal }) => getAssets({ ...params, cursor: pageParam }, signal),
    // While only the page size changes, what is on screen stays, and with it the control used.
    placeholderData: (previous, previousQuery) => {
      const was = previousQuery?.queryKey[2] as typeof params;
      return was && was.type === params?.type && was.disposed === params?.disposed ? previous : undefined;
    },
    initialPageParam: undefined as string | undefined,
    getNextPageParam: (page) => page.nextCursor,
    // A list marked out of date, whose reading failed, is read on the next visit.
    refetchOnMount: (query) => query.state.isInvalidated,
    // With assets on screen, a failed request is shown beside them. A lost connection leaves
    // them there too; being signed out or refused does not.
    throwOnError: (error, query) => query.state.data === undefined && shouldThrowApiError(error)
      && !(keepsShown && error instanceof ApiError && error.status === 0),
  });
}

/**
 * Forgets the lists that only hold a failure. One thrown to the error page stays thrown on the
 * next visit without being asked for again. A refused sign-in is kept: the error page renews
 * it and shows the page again, which would then ask again and again.
 */
export function forgetFailedLists(client: QueryClient) {
  client.removeQueries({
    queryKey: LIST_KEY,
    predicate: ({ state }) => state.status === "error" && state.data === undefined
      && !(state.error instanceof ApiError && state.error.status === 401),
  });
}

export function useAssetSummary() {
  return useQuery({
    queryKey: SUMMARY_KEY,
    queryFn: getAssetSummary,
    // Totals marked out of date, whose reading failed, are read on the next visit.
    refetchOnMount: (query) => query.state.isInvalidated,
    // The totals are not worth replacing the page for.
    throwOnError: false,
  });
}

export function useAsset(id: string) {
  return useQuery({
    queryKey: ["assets", id],
    queryFn: () => getAsset(id),
    enabled: !!id,
    // Editing starts from what is stored now, not from an earlier visit.
    gcTime: 0,
    // With an asset on screen, a failed refetch must not replace the form.
    throwOnError: (error, query) => query.state.data === undefined && shouldThrowApiError(error),
  });
}

// The pages show failures themselves; an error boundary would discard what was typed.

export function useCreateAsset() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (data: CreateAssetRequest) => createAsset(data),
    throwOnError: false,
    // The request can hold a number in full, so it is not kept afterwards.
    gcTime: 0,
    onSuccess: async () => {
      await cancelReads(qc);
      refreshAssets(qc);
    },
    onError: (error) => dropIfUnsure(qc, error),
  });
}

export function useUpdateAsset() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, data, version }: { id: string; data: UpdateAssetRequest; version: string }) =>
      updateAsset(id, data, { version }),
    throwOnError: false,
    gcTime: 0,
    onSuccess: async (saved) => {
      await cancelReads(qc);
      // The next change needs the new version, even if the list cannot be read again.
      if (saved?.type) keepInLists(qc, saved);
      refreshAssets(qc);
    },
    onError: (error) => refreshIfBehind(qc, error),
  });
}

export function useDeleteAsset() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: async ({ id, version }: { id: string; version: string }) => {
      try {
        await deleteAsset(id, { version });
      } catch (error) {
        // Already gone, for instance deleted by a request whose answer was lost.
        if (!(error instanceof ApiError && error.status === 404 && error.code === "ASSET_NOT_FOUND")) throw error;
      }
    },
    throwOnError: false,
    onSuccess: async (_result, { id }) => {
      await cancelReads(qc);
      // Otherwise going Forward to its page would show it again from the cache.
      qc.removeQueries({ queryKey: ["assets", id], exact: true });
      qc.setQueriesData<InfiniteData<AssetPage>>({ queryKey: LIST_KEY }, (cached) => cached && {
        ...cached,
        pages: cached.pages.map((page) => ({ ...page, items: page.items.filter((item: AssetDto) => item.id !== id) })),
      });
      // With nothing left to list, the old totals cannot say whether anything was sold.
      const lists = qc.getQueriesData<InfiniteData<AssetPage>>({ queryKey: LIST_KEY });
      if (lists.every(([, cached]) => !cached?.pages.some((page) => page.items.length))) {
        void qc.resetQueries({ queryKey: SUMMARY_KEY });
      }
      refreshAssets(qc);
    },
    onError: (error) => refreshIfBehind(qc, error),
  });
}

export function useDisposeAsset() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, data, version }: { id: string; data: DisposeAssetRequest; version: string }) =>
      disposeAsset(id, data, { version }),
    throwOnError: false,
    onSuccess: async (saved) => {
      await cancelReads(qc);
      keepSaved(qc, saved);
      refreshAssets(qc);
    },
    onError: (error) => refreshIfBehind(qc, error),
  });
}

export function useRestoreAsset() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, version }: { id: string; version: string }) => restoreAsset(id, { version }),
    throwOnError: false,
    onSuccess: async (saved) => {
      await cancelReads(qc);
      keepSaved(qc, saved);
      refreshAssets(qc);
    },
    onError: (error) => refreshIfBehind(qc, error),
  });
}
