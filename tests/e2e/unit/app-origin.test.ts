// ============================================================================
// App-return URL comparison: offline unit tests
// ============================================================================
// Synthetic URLs only: no browser, network, identity provider or credentials.
// Kept outside support/ and step-definitions/ so Cucumber never loads it.
// Run from tests/e2e: node --require ts-node/register --test unit/app-origin.test.ts
// ============================================================================

import { describe, it } from "node:test";
import assert from "node:assert/strict";
import { isAppOriginUrl, isAppReturnUrl } from "../support/helpers/app-origin";

const LOCAL_HOST = "localhost";
const LOCAL_PORT = 8080;
const OTHER_LOCAL_PORT = 5173;
const HTTPS_DEFAULT_PORT = 443;
const HTTP_DEFAULT_PORT = 80;
const LOCAL_AUTHORITY = `${LOCAL_HOST}:${LOCAL_PORT}`;
const LOCAL_ORIGIN = `https://${LOCAL_AUTHORITY}`;
const PREVIEW_DOMAIN = "preview.example.test";
const PREVIEW_HOST = `pr-42.${PREVIEW_DOMAIN}`;
const PREVIEW_ORIGIN = `https://${PREVIEW_HOST}`;
const PREVIEW_BASE = `${PREVIEW_ORIGIN}/`;
const APP_HOST = "app.example.test";
const APP_ORIGIN = `https://${APP_HOST}`;
const BASE_PATH = "/raj";
const PATH_BASE = `${APP_ORIGIN}${BASE_PATH}/`;
const UNSLASHED_PATH_BASE = `${APP_ORIGIN}${BASE_PATH}`;
const REPEATED_SLASH_BASE = `${APP_ORIGIN}${BASE_PATH}//`;
const PROVIDER_ORIGIN = "https://login.idp.example";
const PROVIDER_CALLBACK_QUERY_PREFIX = `${PROVIDER_ORIGIN}/oauth2/authorize?redirect_uri=`;
const PROVIDER_CONSENT_PATH = "/consent";
const ATTACKER_HOST = "attacker.example";
const DASHBOARD_PATH = "/dashboard";
const OTHER_PATH = "/other";
const SYNTHETIC_QUERY = "?state=synthetic";
const ABOUT_BLANK = "about:blank";
const FILE_BASE = "file:///tmp/";

type Classifier = (candidate: string, base: string) => boolean;

interface Case {
  name: string;
  candidate: string;
  base: string;
  expected: boolean;
}

function runCases(classify: Classifier, cases: Case[]): void {
  for (const { name, candidate, base, expected } of cases) {
    it(name, () => {
      assert.equal(classify(candidate, base), expected, name);
    });
  }
}

// Root-path bases, so both classifiers must agree on every case.
const SHARED_GROUPS: Record<string, Case[]> = {
  "normal app returns": [
    { name: "default local origin root", candidate: `${LOCAL_ORIGIN}/`, base: LOCAL_ORIGIN, expected: true },
    { name: "default local origin without trailing slash", candidate: LOCAL_ORIGIN, base: LOCAL_ORIGIN, expected: true },
    { name: "default local origin deep path", candidate: `${LOCAL_ORIGIN}${DASHBOARD_PATH}`, base: LOCAL_ORIGIN, expected: true },
    { name: "configured base with trailing slash", candidate: `${LOCAL_ORIGIN}${DASHBOARD_PATH}`, base: `${LOCAL_ORIGIN}/`, expected: true },
    { name: "configured preview origin", candidate: `${PREVIEW_ORIGIN}${DASHBOARD_PATH}`, base: PREVIEW_BASE, expected: true },
    { name: "host comparison is case-insensitive", candidate: `https://${PREVIEW_HOST.toUpperCase()}/`, base: PREVIEW_BASE, expected: true },
    { name: "explicit default https port matches implicit port", candidate: `${APP_ORIGIN}/`, base: `${APP_ORIGIN}:${HTTPS_DEFAULT_PORT}`, expected: true },
    { name: "implicit default https port matches explicit port", candidate: `${APP_ORIGIN}:${HTTPS_DEFAULT_PORT}/home`, base: APP_ORIGIN, expected: true },
    { name: "explicit default http port matches implicit port", candidate: `http://${APP_HOST}/`, base: `http://${APP_HOST}:${HTTP_DEFAULT_PORT}/`, expected: true },
  ],
  "provider pages that mention the app callback are not returns": [
    { name: "encoded callback in provider query", candidate: `${PROVIDER_CALLBACK_QUERY_PREFIX}${encodeURIComponent(LOCAL_ORIGIN)}`, base: LOCAL_ORIGIN, expected: false },
    { name: "raw callback in provider query", candidate: `${PROVIDER_CALLBACK_QUERY_PREFIX}${LOCAL_ORIGIN}/`, base: LOCAL_ORIGIN, expected: false },
    { name: "callback in provider fragment", candidate: `${PROVIDER_ORIGIN}${PROVIDER_CONSENT_PATH}#${PREVIEW_BASE}`, base: PREVIEW_BASE, expected: false },
    { name: "callback in provider path", candidate: `${PROVIDER_ORIGIN}/${LOCAL_ORIGIN}/`, base: LOCAL_ORIGIN, expected: false },
    { name: "localhost mentioned on a non-local provider page", candidate: `${PROVIDER_ORIGIN}/${LOCAL_HOST}${PROVIDER_CONSENT_PATH}`, base: LOCAL_ORIGIN, expected: false },
  ],
  "wrong origins are not returns": [
    { name: "other localhost port", candidate: `https://${LOCAL_HOST}:${OTHER_LOCAL_PORT}/`, base: LOCAL_ORIGIN, expected: false },
    { name: "localhost default port", candidate: `https://${LOCAL_HOST}/`, base: LOCAL_ORIGIN, expected: false },
    { name: "localhost when a preview origin is configured", candidate: `${LOCAL_ORIGIN}/`, base: PREVIEW_BASE, expected: false },
    { name: "plain http against https base", candidate: `http://${LOCAL_AUTHORITY}/`, base: LOCAL_ORIGIN, expected: false },
    { name: "app host as a subdomain prefix", candidate: `https://${LOCAL_HOST}.${ATTACKER_HOST}:${LOCAL_PORT}/`, base: LOCAL_ORIGIN, expected: false },
    { name: "app host followed by another domain suffix", candidate: `https://${PREVIEW_HOST}.${ATTACKER_HOST}/`, base: PREVIEW_BASE, expected: false },
    { name: "app origin smuggled as userinfo", candidate: `https://${LOCAL_AUTHORITY}@${ATTACKER_HOST}/`, base: LOCAL_ORIGIN, expected: false },
    { name: "sibling preview origin", candidate: `https://pr-43.${PREVIEW_DOMAIN}/`, base: PREVIEW_BASE, expected: false },
    { name: "backslash before app origin in userinfo position", candidate: `https://${ATTACKER_HOST}\\@${LOCAL_AUTHORITY}/`, base: LOCAL_ORIGIN, expected: false },
    { name: "trailing-dot host", candidate: `https://${LOCAL_HOST}.:${LOCAL_PORT}/`, base: LOCAL_ORIGIN, expected: false },
  ],
  "malformed or non-web input fails closed": [
    { name: "empty candidate", candidate: "", base: LOCAL_ORIGIN, expected: false },
    { name: "non-URL candidate", candidate: "not a url", base: LOCAL_ORIGIN, expected: false },
    { name: "scheme-less candidate", candidate: LOCAL_AUTHORITY, base: LOCAL_ORIGIN, expected: false },
    { name: "about:blank candidate", candidate: ABOUT_BLANK, base: LOCAL_ORIGIN, expected: false },
    { name: "data URL candidate", candidate: `data:text/html,${LOCAL_ORIGIN}/`, base: LOCAL_ORIGIN, expected: false },
    { name: "javascript URL candidate", candidate: `javascript:void('${LOCAL_ORIGIN}/')`, base: LOCAL_ORIGIN, expected: false },
    { name: "blob URL wrapping the app origin", candidate: `blob:${LOCAL_ORIGIN}/synthetic`, base: LOCAL_ORIGIN, expected: false },
    { name: "empty base", candidate: `${LOCAL_ORIGIN}/`, base: "", expected: false },
    { name: "scheme-less base", candidate: `${LOCAL_ORIGIN}/`, base: LOCAL_AUTHORITY, expected: false },
    { name: "opaque-origin pair", candidate: ABOUT_BLANK, base: ABOUT_BLANK, expected: false },
    { name: "file URL pair", candidate: `${FILE_BASE}index.html`, base: FILE_BASE, expected: false },
  ],
};

const CLASSIFIERS: Record<string, Classifier> = { isAppOriginUrl, isAppReturnUrl };

for (const [classifierName, classify] of Object.entries(CLASSIFIERS)) {
  describe(classifierName, () => {
    for (const [group, cases] of Object.entries(SHARED_GROUPS)) {
      describe(group, () => runCases(classify, cases));
    }
  });
}

describe("isAppOriginUrl ignores the configured path", () => {
  runCases(isAppOriginUrl, [
    { name: "callback at origin root when base has a path", candidate: `${APP_ORIGIN}/${SYNTHETIC_QUERY}`, base: PATH_BASE, expected: true },
    { name: "same origin outside base path", candidate: `${APP_ORIGIN}${OTHER_PATH}`, base: PATH_BASE, expected: true },
  ]);
});

describe("isAppReturnUrl configured path and query handling", () => {
  runCases(isAppReturnUrl, [
    { name: "base path exact", candidate: `${APP_ORIGIN}${BASE_PATH}`, base: PATH_BASE, expected: true },
    { name: "base path with trailing slash", candidate: `${APP_ORIGIN}${BASE_PATH}/`, base: PATH_BASE, expected: true },
    { name: "below base path", candidate: `${APP_ORIGIN}${BASE_PATH}${DASHBOARD_PATH}`, base: PATH_BASE, expected: true },
    { name: "base path with query and fragment", candidate: `${APP_ORIGIN}${BASE_PATH}${SYNTHETIC_QUERY}#section`, base: PATH_BASE, expected: true },
    { name: "root query on default local origin", candidate: `${LOCAL_ORIGIN}/${SYNTHETIC_QUERY}`, base: LOCAL_ORIGIN, expected: true },
    { name: "exact match of a base path without trailing slash", candidate: `${APP_ORIGIN}${BASE_PATH}`, base: UNSLASHED_PATH_BASE, expected: true },
    { name: "below a base path that ends in an empty segment", candidate: `${APP_ORIGIN}${BASE_PATH}/${DASHBOARD_PATH}`, base: REPEATED_SLASH_BASE, expected: true },
    { name: "sibling path sharing the base prefix", candidate: `${APP_ORIGIN}${BASE_PATH}x`, base: PATH_BASE, expected: false },
    { name: "sibling path sharing an unslashed base prefix", candidate: `${APP_ORIGIN}${BASE_PATH}x`, base: UNSLASHED_PATH_BASE, expected: false },
    { name: "outside base path", candidate: `${APP_ORIGIN}${OTHER_PATH}`, base: PATH_BASE, expected: false },
    { name: "base path only in query", candidate: `${APP_ORIGIN}${OTHER_PATH}?next=${BASE_PATH}/`, base: PATH_BASE, expected: false },
    { name: "origin root outside base path", candidate: `${APP_ORIGIN}/`, base: PATH_BASE, expected: false },
    { name: "dot-segment traversal out of base path", candidate: `${APP_ORIGIN}${BASE_PATH}/..${OTHER_PATH}`, base: PATH_BASE, expected: false },
    { name: "truncated base path without trailing slash", candidate: `${APP_ORIGIN}${BASE_PATH.slice(0, -1)}`, base: UNSLASHED_PATH_BASE, expected: false },
    { name: "outside a base path that ends in an empty segment", candidate: `${APP_ORIGIN}${BASE_PATH}${DASHBOARD_PATH}`, base: REPEATED_SLASH_BASE, expected: false },
  ]);
});
