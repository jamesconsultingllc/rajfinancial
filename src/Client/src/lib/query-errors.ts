import { ApiError } from "@/types/api";

/**
 * Predicate that determines which errors should bubble up to the nearest
 * error boundary (ApiErrorBoundary) rather than being handled in-component.
 *
 * @description Routes 401 (needs silent/interactive refresh), 403 (access
 * denied UI), and status 0 (network/API unreachable) into the global
 * boundary. Validation and other 4xx/5xx errors still surface via the
 * query's `error` property so individual screens can show inline UI.
 */
export function shouldThrowApiError(error: unknown): boolean {
  return (
    error instanceof ApiError &&
    (error.status === 401 || error.status === 403 || error.status === 0)
  );
}

/**
 * The same rule for queries, except that a query marked `keepsNetworkErrors`
 * keeps status 0 for its callers. They can fetch again; the boundary's retry
 * does not. Sign-in and permission errors still go to the boundary.
 */
export function shouldThrowQueryError(
  error: unknown,
  query: { meta?: Record<string, unknown> },
): boolean {
  if (query.meta?.keepsNetworkErrors && error instanceof ApiError && error.status === 0) return false;
  return shouldThrowApiError(error);
}
