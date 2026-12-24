import { ApiError } from "@/types/api";

/**
 * Which errors go to the nearest error boundary (`ApiErrorBoundary`) instead of
 * being handled by the component.
 *
 * @description 401 (needs a silent or interactive refresh), 403 (access denied)
 * and status 0 (API unreachable). Validation and other 4xx/5xx errors stay on the
 * query's `error` property so that screens can show them in place.
 */
export function shouldThrowApiError(error: unknown): boolean {
  return (
    error instanceof ApiError &&
    (error.status === 401 || error.status === 403 || error.status === 0)
  );
}
