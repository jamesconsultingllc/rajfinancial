import { useQuery } from "@tanstack/react-query";
import { apiClient } from "@/services/api-client";
import { useAuth } from "@/auth/useAuth";
import { UserProfileResponse } from "@/generated/memorypack/UserProfileResponse";

/**
 * Query key for the auth profile query.
 * Export for cache invalidation on logout.
 */
export const AUTH_PROFILE_QUERY_KEY = ["auth", "profile"] as const;

/**
 * Fetches the authenticated user's profile from GET /api/auth/me.
 */
async function fetchAuthProfile(): Promise<UserProfileResponse> {
  return apiClient<UserProfileResponse>("/auth/me", {
    deserialize: (buf) => UserProfileResponse.deserialize(buf),
  });
}

/**
 * Return type for the useAuthProfile hook.
 */
export interface UseAuthProfileResult {
  /** The user's profile from the API, or undefined if not loaded */
  profile: UserProfileResponse | undefined;
  /** Whether the profile is currently being fetched */
  isLoading: boolean;
  /** Whether the fetch failed */
  isError: boolean;
  /** Whether a fetch has failed and no profile has arrived yet, including while retrying */
  loadFailed: boolean;
  /** Whether a request is in flight, the first load or a later one */
  isFetching: boolean;
  /** The error if the fetch failed */
  error: Error | null;
  /** When the profile last arrived, in milliseconds since the epoch; 0 before it has */
  updatedAt: number;
  /** Function to manually refetch the profile */
  refetch: () => void;
}

/**
 * Custom hook to fetch the authenticated user's profile from the API.
 *
 * @description Uses TanStack Query to fetch GET /api/auth/me when authenticated.
 * Caches the result with a 5-minute stale time and auto-refetches on window focus.
 * Supplements the existing useAuth hook with richer profile data from the API.
 *
 * @returns Profile data, loading/error states, and refetch function
 *
 * @example
 * ```tsx
 * const { profile, isLoading, isError } = useAuthProfile();
 *
 * if (isLoading) return <Spinner />;
 * if (isError) return <ErrorMessage />;
 *
 * return <div>Welcome, {profile?.displayName}</div>;
 * ```
 */
export function useAuthProfile(): UseAuthProfileResult {
  const { isAuthenticated, isLoading: isAuthLoading } = useAuth();

  const {
    data: profile,
    isLoading,
    isError,
    isFetching,
    error,
    errorUpdatedAt,
    dataUpdatedAt,
    refetch,
  } = useQuery({
    queryKey: AUTH_PROFILE_QUERY_KEY,
    queryFn: fetchAuthProfile,
    // Only enable when auth is fully settled
    enabled: isAuthenticated && !isAuthLoading,
    // Callers show their own error and retry when the API is unreachable.
    meta: { keepsNetworkErrors: true },
  });

  return {
    profile,
    isLoading: isLoading && isAuthenticated,
    isError,
    loadFailed: !profile && (isError || errorUpdatedAt > 0),
    isFetching,
    error: error as Error | null,
    updatedAt: dataUpdatedAt,
    refetch,
  };
}
