// Plans the Entra SPA redirect URIs for the Static Web App's preview environments. The Static Web Apps
// workflow reads the app registration's current SPA redirect URIs, runs this to add the deployed preview,
// drop a closed pull request's preview and drop previews whose environment no longer exists, then writes the
// result back. Redirect URIs that aren't this Static Web App's preview origins, and protected previews such as
// develop, are always kept. Invalid input throws, so the workflow fails closed instead of writing a partial list.
// Tests: node --test .github/scripts/preview-redirect-uris.tests.cjs
'use strict';

// swa-workflows names previews from the branch or pull request: lowercase alphanumerics, at most 16.
const ENVIRONMENT_NAME = /^[a-z0-9]{1,16}$/;
const HOST_PREFIX = /^[a-z0-9-]+-$/;
const HOST_SUFFIX = /^(\.[a-z0-9-]+)+$/;
// Static Web Apps names the production environment "default"; it is always listed.
const PRODUCTION_ENVIRONMENT = 'default';

function previewOrigin(prefix, suffix, name) {
  return `https://${prefix}${name}${suffix}/`;
}

// The preview environment a redirect URI belongs to, or null when it isn't one of this app's previews.
function previewName(uri, prefix, suffix) {
  const start = `https://${prefix}`;
  const end = `${suffix}/`;
  if (!uri.startsWith(start) || !uri.endsWith(end) || uri.length <= start.length + end.length) {
    return null;
  }
  const name = uri.slice(start.length, uri.length - end.length);
  return ENVIRONMENT_NAME.test(name) ? name : null;
}

function requireName(name, role) {
  if (!ENVIRONMENT_NAME.test(name)) {
    throw new Error(`Invalid ${role} preview environment name.`);
  }
}

function planRedirectUris({ current, live, add = '', remove = [], protect = [], prefix, suffix }) {
  if (!HOST_PREFIX.test(prefix ?? '') || !HOST_SUFFIX.test(suffix ?? '')) {
    throw new Error('Invalid preview host prefix or suffix.');
  }
  if (!Array.isArray(current) || !current.every((uri) => typeof uri === 'string')) {
    throw new Error('The current SPA redirect URIs must be a list of strings.');
  }
  if (!Array.isArray(live) || !live.every((name) => typeof name === 'string')) {
    throw new Error('The live environments must be a list of names.');
  }
  // An incomplete environment list would remove every preview's redirect URI.
  if (!live.includes(PRODUCTION_ENVIRONMENT)) {
    throw new Error('The environment list has no production environment, so it is incomplete.');
  }
  remove.forEach((name) => requireName(name, 'removed'));
  protect.forEach((name) => requireName(name, 'protected'));
  if (remove.some((name) => protect.includes(name))) {
    throw new Error('A protected preview environment can\'t be removed.');
  }
  if (add) {
    requireName(add, 'added');
    if (remove.includes(add)) {
      throw new Error(`The ${add} preview environment can't be both added and removed.`);
    }
    if (protect.includes(add) && !live.includes(add)) {
      throw new Error(`The protected ${add} preview environment isn't in the environment list.`);
    }
  }

  const liveNames = new Set(live);
  const removeNames = new Set(remove);
  const protectNames = new Set(protect);
  // Protected previews keep their redirect URIs even if a single environment list misses them.
  const target = new Set(current.filter((uri) => {
    const name = previewName(uri, prefix, suffix);
    return name === null || protectNames.has(name) || (liveNames.has(name) && !removeNames.has(name));
  }));
  // A preview deleted after its deploy, such as one evicted by another run, gets no redirect URI.
  const skipped = [];
  if (add && liveNames.has(add)) {
    target.add(previewOrigin(prefix, suffix, add));
  } else if (add) {
    skipped.push(previewOrigin(prefix, suffix, add));
  }

  const existing = new Set(current);
  const uris = [...target].sort();
  const added = uris.filter((uri) => !existing.has(uri));
  const removed = [...existing].filter((uri) => !target.has(uri)).sort();
  return { uris, added, removed, skipped, changed: added.length > 0 || removed.length > 0 };
}

function parseJson(value, name) {
  try {
    return JSON.parse(value ?? '');
  } catch {
    throw new Error(`${name} isn't valid JSON.`);
  }
}

const names = (value) => (value ?? '').split(/\s+/).filter(Boolean);

// Reads CURRENT_URIS and LIVE_ENVIRONMENTS (JSON arrays), ADD_ENVIRONMENT, REMOVE_ENVIRONMENTS and
// PROTECTED_ENVIRONMENTS (space-separated), PREVIEW_HOST_PREFIX and PREVIEW_HOST_SUFFIX, and returns the plan.
function main(env = process.env) {
  return planRedirectUris({
    current: parseJson(env.CURRENT_URIS, 'CURRENT_URIS'),
    live: parseJson(env.LIVE_ENVIRONMENTS, 'LIVE_ENVIRONMENTS'),
    add: env.ADD_ENVIRONMENT ?? '',
    remove: names(env.REMOVE_ENVIRONMENTS),
    protect: names(env.PROTECTED_ENVIRONMENTS),
    prefix: env.PREVIEW_HOST_PREFIX,
    suffix: env.PREVIEW_HOST_SUFFIX,
  });
}

if (require.main === module) {
  try {
    process.stdout.write(`${JSON.stringify(main())}\n`);
  } catch (error) {
    console.error(`::error::${error.message}`);
    process.exitCode = 1;
  }
}

module.exports = { main, planRedirectUris, previewName, previewOrigin };
