// ============================================================================
// App-return URL comparison
// ============================================================================
// Decides whether a browser URL is a page served by the configured app, by
// parsed origin rather than substring matching.
// ============================================================================

const WEB_PROTOCOLS: ReadonlySet<string> = new Set(["http:", "https:"]);
const PATH_SEPARATOR = "/";

function parseWebUrl(value: string): URL | null {
  try {
    const url = new URL(value);
    return WEB_PROTOCOLS.has(url.protocol) ? url : null;
  } catch {
    return null;
  }
}

interface SameOriginPair {
  candidate: URL;
  base: URL;
}

function parseSameOrigin(candidateUrl: string, appBaseUrl: string): SameOriginPair | null {
  const candidate = parseWebUrl(candidateUrl);
  const base = parseWebUrl(appBaseUrl);
  return candidate && base && candidate.origin === base.origin ? { candidate, base } : null;
}

/**
 * Returns true when `candidateUrl` has the same parsed origin as the app
 * configured at `appBaseUrl` (scheme, host and effective port, so `:443` and
 * an implicit https port are equal). The path is not compared, because the
 * client's sign-in callback lands on `window.location.origin`.
 *
 * Query strings and fragments are ignored, so an identity-provider page that
 * only mentions the app callback (for example in `redirect_uri`) never counts
 * as the app. Malformed or non-http(s) input on either side returns false.
 *
 * @param candidateUrl - The URL to classify, typically `page.url()`.
 * @param appBaseUrl - The configured app base URL (`config.baseUrl`).
 * @returns Whether the candidate is served from the app origin.
 */
export function isAppOriginUrl(candidateUrl: string, appBaseUrl: string): boolean {
  return parseSameOrigin(candidateUrl, appBaseUrl) !== null;
}

/**
 * Returns true when `candidateUrl` passes {@link isAppOriginUrl} and, when
 * the base URL has a non-root path, its path is at or below that path on a
 * segment boundary. With a non-root base path the origin-root sign-in callback
 * does not match, so use {@link isAppOriginUrl} where only the origin is
 * guaranteed.
 *
 * @param candidateUrl - The URL to classify, typically `page.url()`.
 * @param appBaseUrl - The configured app base URL (`config.baseUrl`).
 * @returns Whether the candidate is an app page within the configured path.
 */
export function isAppReturnUrl(candidateUrl: string, appBaseUrl: string): boolean {
  const pair = parseSameOrigin(candidateUrl, appBaseUrl);
  if (!pair) {
    return false;
  }

  const basePathname = pair.base.pathname;
  const basePath = basePathname.endsWith(PATH_SEPARATOR) ? basePathname.slice(0, -1) : basePathname;
  return (
    basePath === "" ||
    pair.candidate.pathname === basePath ||
    pair.candidate.pathname.startsWith(`${basePath}${PATH_SEPARATOR}`)
  );
}
