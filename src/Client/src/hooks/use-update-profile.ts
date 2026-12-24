import { useMutation, useQueryClient } from "@tanstack/react-query";
import { apiClient } from "@/services/api-client";
import { UpdateProfileRequest } from "@/generated/memorypack/UpdateProfileRequest";
import { UserProfileResponse } from "@/generated/memorypack/UserProfileResponse";
import { AUTH_PROFILE_QUERY_KEY } from "@/hooks/use-auth-profile";

/**
 * Input for the profile update mutation: the fields the user edited. The API
 * leaves every other field as it is.
 */
export interface UpdateProfileInput {
  displayName?: string;
  locale?: string;
  timezone?: string;
  currency?: string;
}

/**
 * Sends a PUT /api/profile/me request with MemoryPack binary serialization.
 */
async function updateProfile(input: UpdateProfileInput): Promise<UserProfileResponse> {
  const request = new UpdateProfileRequest();
  request.displayName = input.displayName ?? null;
  request.locale = input.locale ?? null;
  request.timezone = input.timezone ?? null;
  request.currency = input.currency ?? null;

  return apiClient<UserProfileResponse>("/profile/me", {
    method: "PUT",
    body: UpdateProfileRequest.serialize(request),
    deserialize: (buf) => UserProfileResponse.deserialize(buf),
  });
}

/**
 * Custom hook to update the authenticated user's profile via PUT /api/profile/me.
 *
 * @description Uses TanStack Query mutation with MemoryPack binary serialization.
 * On success, caches the saved profile and refetches it so the UI reflects the update.
 *
 * @returns Mutation trigger, loading/error/success states
 *
 * @example
 * ```tsx
 * const { mutate, isPending } = useUpdateProfile();
 *
 * const handleSave = () => {
 *   mutate({ displayName: "Jane", locale: "en-US", timezone: "America/New_York", currency: "USD" });
 * };
 * ```
 */
export function useUpdateProfile() {
  const queryClient = useQueryClient();

  return useMutation({
    mutationFn: updateProfile,
    // Without this a save made offline waits in silence until the connection returns.
    networkMode: "always",
    // A failed save stays with the form, which keeps the edits. The global boundary would
    // unmount it, and after a 401 its token refresh shows the form again without saving.
    throwOnError: false,
    onSuccess: (profile) => {
      // Cache what was saved first, so a failed refetch cannot bring back older values.
      queryClient.setQueryData(AUTH_PROFILE_QUERY_KEY, profile);
      queryClient.invalidateQueries({ queryKey: AUTH_PROFILE_QUERY_KEY });
    },
  });
}
