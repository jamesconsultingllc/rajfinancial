import { msalInstance } from "@/auth/AuthProvider";
import { apiRequest } from "@/auth/authConfig";

/** Refreshes the token without leaving the page, so that typed values are not lost. */
export async function trySilentSignIn(): Promise<boolean> {
  const account = msalInstance.getActiveAccount();
  if (!account) return false;
  try {
    await msalInstance.acquireTokenSilent({ scopes: apiRequest.scopes, account, forceRefresh: true });
    return true;
  } catch (error) {
    console.warn("[trySilentSignIn] Silent sign-in failed", error instanceof Error ? error.name : "unknown");
    return false;
  }
}
