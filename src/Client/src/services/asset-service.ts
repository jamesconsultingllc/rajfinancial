import { useQuery, useMutation, useQueryClient } from "@tanstack/react-query";
import { apiClient } from "@/services/api-client";
import { shouldThrowApiError } from "@/lib/should-throw-api-error";
import type { AssetDto, AssetDetailDto, CreateAssetRequest, UpdateAssetRequest } from "@/types/assets";

/** For update and delete: the `version` of the asset as it was read. */
export interface AssetWriteOptions {
  version?: string;
}

const assetPath = (id: string) => `/assets/${encodeURIComponent(id)}`;

/** A write never leaves the page to sign in: that would lose what was typed. */
function write<T>(endpoint: string, method: string, data?: unknown, options?: AssetWriteOptions) {
  return apiClient<T>(endpoint, {
    method,
    json: true,
    redirectToSignIn: false,
    body: data === undefined ? undefined : JSON.stringify(data),
    headers: options?.version ? { "If-Match": `"${options.version}"` } : undefined,
  });
}

// --- Raw service functions ---

export async function getAssets(params?: { type?: string; includeDisposed?: boolean }): Promise<AssetDto[]> {
  const query = new URLSearchParams();
  if (params?.type) query.set("type", params.type);
  if (params?.includeDisposed) query.set("includeDisposed", "true");
  const suffix = query.toString();
  return apiClient<AssetDto[]>(suffix ? `/assets?${suffix}` : "/assets", { json: true });
}

export async function getAsset(id: string): Promise<AssetDetailDto> {
  return apiClient<AssetDetailDto>(assetPath(id), { json: true });
}

export async function createAsset(data: CreateAssetRequest): Promise<AssetDto> {
  return write<AssetDto>("/assets", "POST", data);
}

export async function updateAsset(
  id: string, data: UpdateAssetRequest, options?: AssetWriteOptions,
): Promise<AssetDto> {
  return write<AssetDto>(assetPath(id), "PUT", data, options);
}

export async function deleteAsset(id: string, options?: AssetWriteOptions): Promise<void> {
  return write<void>(assetPath(id), "DELETE", undefined, options);
}

// --- TanStack Query hooks ---

export function useAssets(params?: { type?: string }) {
  return useQuery({
    queryKey: ["assets", params],
    queryFn: () => getAssets(params),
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
    onSuccess: () => qc.invalidateQueries({ queryKey: ["assets"] }),
  });
}

export function useUpdateAsset() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, data, version }: { id: string; data: UpdateAssetRequest; version?: string }) =>
      updateAsset(id, data, { version }),
    throwOnError: false,
    gcTime: 0,
    onSuccess: (saved) => {
      // The next change needs the new version, even if the list cannot be read again.
      qc.setQueriesData({ queryKey: ["assets"] }, (cached: unknown) => Array.isArray(cached)
        ? cached.map((item: AssetDto) => item.id === saved?.id ? saved : item)
        : cached);
      return qc.invalidateQueries({ queryKey: ["assets"] });
    },
  });
}

export function useDeleteAsset() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, version }: { id: string; version?: string }) => deleteAsset(id, { version }),
    throwOnError: false,
    onSuccess: (_result, { id }) => {
      // Otherwise going Forward to its page would show it again from the cache.
      qc.removeQueries({ queryKey: ["assets", id], exact: true });
      return qc.invalidateQueries({ queryKey: ["assets"] });
    },
  });
}
