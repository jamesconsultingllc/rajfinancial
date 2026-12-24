// Tests for .github/scripts/preview-redirect-uris.cjs.
// Run from the repository root: node --test .github/scripts/preview-redirect-uris.tests.cjs
'use strict';

const { test } = require('node:test');
const assert = require('node:assert/strict');
const { main, planRedirectUris } = require('./preview-redirect-uris.cjs');

const PREFIX = 'gray-cliff-072f3b510-';
const SUFFIX = '.centralus.azurestaticapps.net';
const preview = (name) => `https://${PREFIX}${name}${SUFFIX}/`;
const LOCAL = 'http://localhost:3000';
const PRODUCTION = 'https://gray-cliff-072f3b510.azurestaticapps.net/';

const plan = (options) => planRedirectUris({ prefix: PREFIX, suffix: SUFFIX, ...options });

test('adds the deployed preview and keeps redirect URIs that are not previews', () => {
  const result = plan({ current: [LOCAL, PRODUCTION], live: ['default', 'develop'], add: 'develop' });

  assert.deepEqual(result.uris, [LOCAL, preview('develop'), PRODUCTION].sort());
  assert.deepEqual(result.added, [preview('develop')]);
  assert.deepEqual(result.removed, []);
  assert.equal(result.changed, true);
});

test('removes the closed pull request preview, and a deleted branch preview, but keeps develop', () => {
  const current = [LOCAL, preview('develop'), preview('42'), preview('featurelogin')];

  // The merged branch's preview was deleted, so it is no longer listed.
  const result = plan({ current, live: ['default', 'develop', '42'], remove: ['42'], protect: ['develop'] });

  assert.deepEqual(result.uris, [LOCAL, preview('develop')].sort());
  assert.deepEqual(result.removed, [preview('42'), preview('featurelogin')]);
  assert.equal(result.changed, true);
});

test('keeps a branch preview that is still listed, such as one whose deletion failed', () => {
  const current = [preview('develop'), preview('42'), preview('featurelogin')];

  const result = plan({ current, live: ['default', 'develop', '42', 'featurelogin'], remove: ['42'] });

  assert.deepEqual(result.uris, [preview('develop'), preview('featurelogin')]);
});

test('keeps protected previews even when the environment list misses them', () => {
  const current = [preview('develop'), preview('featureold')];

  const result = plan({ current, live: ['default', 'featurenew'], add: 'featurenew', protect: ['develop'] });

  assert.deepEqual(result.uris, [preview('develop'), preview('featurenew')]);
  assert.deepEqual(result.removed, [preview('featureold')]);
  assert.throws(() => plan({ current, live: ['default', 'develop'], remove: ['develop'], protect: ['develop'] }), /protected/);
  assert.throws(() => plan({ current, live: ['default'], add: 'develop', protect: ['develop'] }), /protected develop/);
});

test('skips a deployed preview that was deleted before its redirect URI was added', () => {
  const result = plan({ current: [LOCAL, preview('featuregone')], live: ['default'], add: 'featuregone' });

  assert.deepEqual(result.uris, [LOCAL]);
  assert.deepEqual(result.skipped, [preview('featuregone')]);
  assert.deepEqual(result.removed, [preview('featuregone')]);
});

test('drops previews whose environment no longer exists, such as evicted ones', () => {
  const current = [LOCAL, preview('develop'), preview('featureold'), preview('7')];

  const result = plan({ current, live: ['default', 'develop', 'featurenew'], add: 'featurenew' });

  assert.deepEqual(result.uris, [LOCAL, preview('develop'), preview('featurenew')].sort());
  assert.deepEqual(result.removed, [preview('7'), preview('featureold')]);
});

test('keeps URIs that only look like previews', () => {
  const lookalikes = [
    `https://${PREFIX}gone${SUFFIX}/callback`,
    `https://${PREFIX}Gone${SUFFIX}/`,
    `https://${PREFIX}a.b${SUFFIX}/`,
    `https://${PREFIX}${'a'.repeat(17)}${SUFFIX}/`,
    `https://other-${PREFIX}gone${SUFFIX}/`,
    `http://${PREFIX}gone${SUFFIX}/`,
  ];

  const result = plan({ current: lookalikes, live: ['default'] });

  assert.deepEqual(result.uris, [...lookalikes].sort());
  assert.equal(result.changed, false);
});

test('reports no change once the redirect URIs match the plan', () => {
  const current = [preview('develop'), LOCAL];

  const result = plan({ current, live: ['default', 'develop'], add: 'develop' });

  assert.equal(result.changed, false);
  assert.deepEqual(result.added, []);
  assert.deepEqual(result.removed, []);
});

test('fails closed on an incomplete environment list', () => {
  assert.throws(() => plan({ current: [preview('develop')], live: [] }), /no production environment/);
});

test('rejects invalid names, hosts and redirect URI lists', () => {
  assert.throws(() => plan({ current: [], live: ['default', 'Develop'], add: 'Develop' }), /Invalid added/);
  assert.throws(() => plan({ current: [], live: ['default'], remove: ['a b/c'] }), /Invalid removed/);
  assert.throws(() => plan({ current: [], live: ['default'], protect: ['Develop'] }), /Invalid protected/);
  assert.throws(() => plan({ current: [], live: ['default', 'x'], add: 'x', remove: ['x'] }), /both added and removed/);
  assert.throws(() => plan({ current: null, live: ['default'] }), /list of strings/);
  assert.throws(() => planRedirectUris({ current: [], live: ['default'], prefix: 'evil.', suffix: SUFFIX }), /prefix or suffix/);
});

test('main reads the plan inputs from the environment', () => {
  const result = main({
    CURRENT_URIS: JSON.stringify([LOCAL, preview('12')]),
    LIVE_ENVIRONMENTS: JSON.stringify(['default', 'develop', '12']),
    ADD_ENVIRONMENT: 'develop',
    REMOVE_ENVIRONMENTS: ' 12  ',
    PROTECTED_ENVIRONMENTS: 'develop',
    PREVIEW_HOST_PREFIX: PREFIX,
    PREVIEW_HOST_SUFFIX: SUFFIX,
  });

  assert.deepEqual(result.uris, [LOCAL, preview('develop')].sort());
  assert.throws(() => main({ CURRENT_URIS: 'null', LIVE_ENVIRONMENTS: '', PREVIEW_HOST_PREFIX: PREFIX, PREVIEW_HOST_SUFFIX: SUFFIX }), /list of strings|valid JSON/);
  assert.throws(() => main({ CURRENT_URIS: '[]', PREVIEW_HOST_PREFIX: PREFIX, PREVIEW_HOST_SUFFIX: SUFFIX }), /LIVE_ENVIRONMENTS isn't valid JSON/);
});
