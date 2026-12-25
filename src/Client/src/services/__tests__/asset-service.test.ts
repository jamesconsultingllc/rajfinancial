import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { InteractionRequiredAuthError } from "@azure/msal-browser";
import { apiClient } from "../api-client";
import { createAsset, deleteAsset, getAsset, getAssets, getAssetSummary, updateAsset } from "../asset-service";

const msal = vi.hoisted(() => ({
  getActiveAccount: vi.fn(), acquireTokenSilent: vi.fn(), acquireTokenRedirect: vi.fn(),
}));
vi.mock("@/auth/AuthProvider", () => ({ msalInstance: msal }));

const fetchMock = vi.fn();
const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const sent = () => {
  const [url, init] = fetchMock.mock.calls[0];
  return { url: url as string, init: init as RequestInit, headers: init.headers as Record<string, string> };
};
const data = { name: "Sample", type: "Other", currentValue: 1 } as const;

beforeEach(() => {
  msal.getActiveAccount.mockReturnValue({});
  msal.acquireTokenSilent.mockResolvedValue({ accessToken: "test-token" });
  msal.acquireTokenRedirect.mockReset();
  fetchMock.mockReset().mockImplementation(async () => json({ id: "a1" }));
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => vi.unstubAllGlobals());

describe("asset service", () => {
  it("lists assets as JSON with the filters", async () => {
    await getAssets({ type: "Vehicle", disposed: "all", cursor: "a+b/c=" });
    expect(sent().url).toBe("/api/assets?type=Vehicle&disposed=all&cursor=a%2Bb%2Fc%3D");
    expect(sent().headers.Accept).toBe("application/json");
  });

  it("lists assets without a query when there is no filter", async () => {
    await getAssets();
    expect(sent().url).toBe("/api/assets");
  });

  it("reads the summary", async () => {
    await getAssetSummary();
    expect(sent()).toMatchObject({ url: "/api/assets/summary" });
  });

  it("reads one asset, escaping the id", async () => {
    await getAsset("a/../b");
    expect(sent().url).toBe("/api/assets/a%2F..%2Fb");
  });

  it.each([
    ["POST", "/api/assets", () => createAsset(data)],
    ["PUT", "/api/assets/a1", () => updateAsset("a1", data, { version: "v1" })],
  ])("sends %s as JSON", async (method, url, call) => {
    await call();
    expect(sent()).toMatchObject({ url, init: { method, body: JSON.stringify(data) } });
    expect(sent().headers).toMatchObject({ Accept: "application/json", "Content-Type": "application/json" });
    if (method === "POST") expect(sent().headers).not.toHaveProperty("If-Match");
    else expect(sent().headers).toHaveProperty("If-Match", "\"v1\"");
  });

  it("deletes an asset", async () => {
    fetchMock.mockImplementation(async () => new Response(null, { status: 204 }));
    await deleteAsset("a1", { version: "v1" });
    expect(sent()).toMatchObject({ url: "/api/assets/a1", init: { method: "DELETE" } });
  });

  it("passes a version on when it has one", async () => {
    await updateAsset("a1", data, { version: "v1" });
    expect(sent().headers["If-Match"]).toBe("\"v1\"");
  });

  it("keeps the field errors of a rejected request", async () => {
    fetchMock.mockImplementation(async () =>
      json({ code: "VALIDATION_FAILED", message: "No", details: { Name: ["No"] } }, 400));
    await expect(createAsset(data)).rejects.toMatchObject({ status: 400, details: { Name: ["No"] } });
  });

  it("reports an unreachable server with status 0", async () => {
    fetchMock.mockRejectedValue(new TypeError("offline"));
    await expect(updateAsset("a1", data, { version: "v1" })).rejects.toMatchObject({ status: 0, code: "NETWORK_ERROR" });
  });

  it.each([
    ["create", () => createAsset(data)],
    ["update", () => updateAsset("a1", data, { version: "v1" })],
    ["delete", () => deleteAsset("a1", { version: "v1" })],
  ])("does not leave the page to sign in during a %s", async (_, call) => {
    msal.acquireTokenSilent.mockRejectedValue(new InteractionRequiredAuthError("interaction_required"));
    await expect(call()).rejects.toMatchObject({ status: 401 });
    expect(msal.acquireTokenRedirect).not.toHaveBeenCalled();
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("leaves other calls asking for MemoryPack", async () => {
    await apiClient("/auth/me");
    expect(sent().headers.Accept).toBe("application/x-memorypack");
  });
});
