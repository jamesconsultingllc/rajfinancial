import { ApiError } from "@/types/api";
import { isAssetStale } from "./asset-form-mapping";

export interface DisposalAsset {
  id: string;
  name: string;
  version: string;
  purchaseDate?: string;
}

/** The asset on screen is out of date; only reading it again helps. */
export function isOutOfDate(error: unknown): boolean {
  return isAssetStale(error) || (error instanceof ApiError && error.status === 409);
}

/** The translation key for a failed disposal or restore. Nothing is sent again by itself. */
export function disposalFailure(error: unknown): string {
  if (isAssetStale(error)) return "disposal.stale";
  if (error instanceof ApiError) {
    if (error.code === "ASSET_ALREADY_DISPOSED") return "disposal.already";
    if (error.code === "ASSET_NOT_DISPOSED") return "disposal.notDisposed";
    if (error.status === 401) return "disposal.signedOut";
    if (error.status === 403) return "disposal.forbidden";
    if (error.status === 404) return "disposal.notFound";
  }
  return "disposal.failed";
}
