import { describe, it, expect } from "vitest";
import { createQueryClient } from "@/lib/query-client";
import { shouldThrowApiError, shouldThrowQueryError } from "@/lib/query-errors";
import { ApiError } from "@/types/api";

const failure = (status: number) => new ApiError("TEST", "test", status);
const plain = {};
const keeps = { meta: { keepsNetworkErrors: true } };

describe("query error routing", () => {
  it("is what the app's query client uses", () => {
    const { queries, mutations } = createQueryClient().getDefaultOptions();

    expect(queries?.throwOnError).toBe(shouldThrowQueryError);
    expect(mutations?.throwOnError).toBe(shouldThrowApiError);
  });

  it.each([401, 403, 0])("sends status %i to the global boundary", (status) => {
    expect(shouldThrowApiError(failure(status))).toBe(true);
    expect(shouldThrowQueryError(failure(status), plain)).toBe(true);
  });

  it.each([400, 404, 500])("leaves status %i with the caller", (status) => {
    expect(shouldThrowQueryError(failure(status), plain)).toBe(false);
    expect(shouldThrowQueryError(failure(status), keeps)).toBe(false);
  });

  it("leaves a network error with the callers of a query that keeps it", () => {
    expect(shouldThrowQueryError(failure(0), keeps)).toBe(false);
  });

  it.each([401, 403])("still sends status %i from such a query to the boundary", (status) => {
    expect(shouldThrowQueryError(failure(status), keeps)).toBe(true);
  });
});
