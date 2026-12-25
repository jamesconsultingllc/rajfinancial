import { type DefaultOptions, QueryClient } from "@tanstack/react-query";
import { shouldThrowApiError, shouldThrowQueryError } from "./query-errors";

/** What every query and change does unless it says otherwise; the page tests use the same. */
export const queryDefaults: DefaultOptions = {
  queries: {
    staleTime: 5 * 60 * 1000,
    gcTime: 10 * 60 * 1000,
    refetchOnWindowFocus: false,
    refetchOnMount: false,
    retry: 1,
    throwOnError: shouldThrowQueryError,
  },
  mutations: {
    throwOnError: shouldThrowApiError,
  },
};

export function createQueryClient(queries?: NonNullable<DefaultOptions["queries"]>) {
  return new QueryClient({
    defaultOptions: { ...queryDefaults, queries: { ...queryDefaults.queries, ...queries } },
  });
}
