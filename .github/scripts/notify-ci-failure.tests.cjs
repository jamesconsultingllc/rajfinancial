// Tests for .github/scripts/notify-ci-failure.cjs against a fake Octokit.
// Run from the repository root: node --test .github/scripts/notify-ci-failure.tests.cjs
'use strict';

const { test } = require('node:test');
const assert = require('node:assert/strict');
const notifyCiFailure = require('./notify-ci-failure.cjs');

const LABEL = 'ci-failure';
const ISSUE_URL = 'https://github.com/octo/app/issues/7';
const COMMENT_URL = 'https://github.com/octo/app/issues/12#issuecomment-99';

function httpError(status, data = {}) {
  return Object.assign(new Error(`HTTP ${status}`), { status, response: { status, data } });
}

// GitHub's 422 body when a label with that name already exists.
const labelExists = () => httpError(422, { message: 'Validation Failed', errors: [{ resource: 'Label', code: 'already_exists', field: 'name' }] });

// Fake of the github-script `github` client. Each REST method records its
// call and returns the queued result, or throws it when it is an Error.
// `pages` are the issue-list pages served by `page` number; every page but the
// last carries a rel="next" Link header, as GitHub sends.
function fakeGitHub({
  getLabel = [{}],
  createLabel = [{}],
  pages = [[]],
  create = [{ number: 7, html_url: ISSUE_URL }],
  createComment = [{ html_url: COMMENT_URL }],
} = {}) {
  const calls = [];
  const queues = { getLabel, createLabel, create, createComment };
  const method = (name) => async (params) => {
    calls.push({ name, params });
    const next = queues[name].length > 1 ? queues[name].shift() : queues[name][0];
    if (next instanceof Error) throw next;
    return { data: next };
  };
  const listForRepo = async (params) => {
    calls.push({ name: 'listForRepo', params });
    const page = pages[params.page - 1];
    if (page instanceof Error) throw page;
    const headers = params.page < pages.length
      ? { link: `<https://api.github.com/repositories/1/issues?page=${params.page + 1}>; rel="next"` }
      : {};
    return { data: page ?? [], headers };
  };
  const github = {
    rest: {
      issues: {
        getLabel: method('getLabel'),
        createLabel: method('createLabel'),
        listForRepo,
        create: method('create'),
        createComment: method('createComment'),
      },
    },
  };
  return { github, calls, named: (name) => calls.filter((c) => c.name === name) };
}

const context = {
  repo: { owner: 'octo', repo: 'app' },
  actor: 'octocat',
  runNumber: 42,
};

const env = {
  RUN_URL: 'https://github.com/octo/app/actions/runs/123',
  BRANCH: 'develop',
  COMMIT: 'abc123',
  CHANGES: 'success',
  BUILD: 'failure',
  MIGRATE_DEV: 'skipped',
  DEPLOY_DEV: 'skipped',
  INTEGRATION_DEV: 'skipped',
  MIGRATE_PROD: 'cancelled',
  DEPLOY_PROD: '',
};

function fakeCore() {
  const messages = [];
  const notices = [];
  return { messages, notices, info: (m) => messages.push(m), notice: (m) => notices.push(m) };
}

async function run(gh, overrides = {}) {
  const core = fakeCore();
  const result = await notifyCiFailure({ github: gh.github, context, core, env: { ...env, ...overrides } });
  return { result, core };
}

test('opens a labelled issue with the run summary when none is open', async () => {
  const gh = fakeGitHub();
  const { result, core } = await run(gh);

  assert.deepEqual(result, { action: 'created', issueNumber: 7, url: ISSUE_URL });
  assert.deepEqual(core.notices, [`CI-failure alert: ${ISSUE_URL}`], 'alert URL is surfaced on the run');
  assert.equal(gh.named('createComment').length, 0);
  const [{ params }] = gh.named('create');
  assert.equal(params.owner, 'octo');
  assert.equal(params.repo, 'app');
  assert.equal(params.title, 'CI failure on develop — run 42');
  assert.deepEqual(params.labels, [LABEL]);
  assert.match(params.body, /run on `develop` failed\./);
  assert.match(params.body, /- \*\*Run:\*\* https:\/\/github\.com\/octo\/app\/actions\/runs\/123\n/);
  assert.match(params.body, /- \*\*Commit:\*\* `abc123`\n/);
  assert.match(params.body, /- \*\*Triggered by:\*\* @octocat\n/);
  assert.match(params.body, /\| Check release paths \| :white_check_mark: success \|/);
  assert.match(params.body, /\| Build and Test \| :x: \*\*failure\*\* \|/);
  assert.match(params.body, /\| Migrate Dev DB \| :fast_forward: skipped \|/);
  assert.match(params.body, /\| Migrate Prod DB \| :no_entry: cancelled \|/);
  assert.match(params.body, /\| Deploy to Prod \| — \|/);
  assert.match(params.body, /opened automatically by the `notify-failure` job/);
});

test('lists only open issues with the exact label, newest first', async () => {
  const gh = fakeGitHub();
  await run(gh);

  const [{ params }] = gh.named('listForRepo');
  assert.equal(params.owner, 'octo');
  assert.equal(params.repo, 'app');
  assert.equal(params.labels, LABEL);
  assert.equal(params.state, 'open');
  assert.equal(params.sort, 'created');
  assert.equal(params.direction, 'desc');
  assert.equal(params.page, 1);
});

test('comments on the newest open issue instead of opening another', async () => {
  const gh = fakeGitHub({ pages: [[{ number: 12 }, { number: 9 }]] });
  const { result, core } = await run(gh, { BUILD: 'success', DEPLOY_DEV: 'failure' });

  assert.deepEqual(result, { action: 'commented', issueNumber: 12, url: COMMENT_URL });
  assert.deepEqual(core.notices, [`CI-failure alert: ${COMMENT_URL}`], 'alert URL is surfaced on the run');
  assert.equal(gh.named('create').length, 0);
  const [{ params }] = gh.named('createComment');
  assert.equal(params.issue_number, 12);
  assert.match(params.body, /\| Build and Test \| :white_check_mark: success \|/);
  assert.match(params.body, /\| Deploy to Dev \| :x: \*\*failure\*\* \|/);
});

test('ignores labelled pull requests, including across pages, and stops at the first issue', async () => {
  const gh = fakeGitHub({ pages: [[{ number: 30, pull_request: {} }], [{ number: 31, pull_request: {} }, { number: 5 }], [{ number: 1 }]] });
  const { result } = await run(gh);

  assert.equal(result.action, 'commented');
  assert.equal(result.issueNumber, 5);
  assert.deepEqual(gh.named('listForRepo').map((c) => c.params.page), [1, 2]);
});

test('opens an issue when only pull requests carry the label', async () => {
  const gh = fakeGitHub({ pages: [[{ number: 30, pull_request: {} }]] });
  const { result } = await run(gh);

  assert.equal(result.action, 'created');
  assert.deepEqual(gh.named('listForRepo').map((c) => c.params.page), [1], 'no request past the last linked page');
});

// Octokit's paginate() turns a 409 into an empty page, which would read as
// "no open issue"; the search must fail instead.
test('fails instead of opening a duplicate when the issue search is rejected with 409', async () => {
  const gh = fakeGitHub({ pages: [httpError(409)] });

  await assert.rejects(run(gh), { status: 409 });
  assert.equal(gh.named('create').length + gh.named('createComment').length, 0);
});

test('creates the label when it does not exist yet', async () => {
  const gh = fakeGitHub({ getLabel: [httpError(404)] });
  await run(gh);

  const [{ params }] = gh.named('createLabel');
  assert.deepEqual(params, {
    owner: 'octo',
    repo: 'app',
    name: LABEL,
    color: 'B60205',
    description: 'Automated alert from notify-failure job; close when underlying CI failure is resolved.',
  });
  assert.equal(gh.named('create').length, 1);
});

test('does not create the label when it already exists', async () => {
  const gh = fakeGitHub();
  await run(gh);

  assert.deepEqual(gh.named('getLabel')[0].params, { owner: 'octo', repo: 'app', name: LABEL });
  assert.equal(gh.named('createLabel').length, 0);
});

test('uses the label created concurrently by another run', async () => {
  const gh = fakeGitHub({ getLabel: [httpError(404), {}], createLabel: [labelExists()] });
  const { result } = await run(gh);

  assert.equal(gh.named('getLabel').length, 2);
  assert.equal(result.action, 'created');
});

test('fails when the label still cannot be found after a create conflict', async () => {
  const gh = fakeGitHub({ getLabel: [httpError(404), httpError(404)], createLabel: [labelExists()] });

  await assert.rejects(run(gh), { status: 404 });
  assert.equal(gh.named('create').length, 0);
});

test('fails on a 422 from label creation that is not a duplicate label, even if the label now exists', async () => {
  const gh = fakeGitHub({
    getLabel: [httpError(404), {}],
    createLabel: [httpError(422, { message: 'Validation Failed', errors: [{ resource: 'Label', code: 'invalid', field: 'color' }] })],
  });

  await assert.rejects(run(gh), { status: 422 });
  assert.equal(gh.named('create').length + gh.named('createComment').length, 0);
});

for (const [name, options, status] of [
  ['label lookup fails', { getLabel: [httpError(403)] }, 403],
  ['label creation fails', { getLabel: [httpError(404)], createLabel: [httpError(403)] }, 403],
  ['issue search fails', { pages: [httpError(500)] }, 500],
  ['opening the issue fails', { create: [httpError(410)] }, 410],
  ['commenting fails', { pages: [[{ number: 3 }]], createComment: [httpError(403)] }, 403],
]) {
  test(`propagates the error when ${name}`, async () => {
    const gh = fakeGitHub(options);
    await assert.rejects(run(gh), { status });
  });
}

test('does not open or comment when the label cannot be ensured', async () => {
  const gh = fakeGitHub({ getLabel: [httpError(500)] });

  await assert.rejects(run(gh));
  assert.equal(gh.named('listForRepo').length, 0);
  assert.equal(gh.named('create').length + gh.named('createComment').length, 0);
});

test('propagates network errors that carry no HTTP status', async () => {
  const gh = fakeGitHub({ getLabel: [new Error('fetch failed')] });

  await assert.rejects(run(gh), /fetch failed/);
  assert.equal(gh.named('create').length + gh.named('createComment').length, 0);
});

test('shows unknown job results verbatim', async () => {
  const gh = fakeGitHub();
  await run(gh, { INTEGRATION_DEV: 'neutral' });

  assert.match(gh.named('create')[0].params.body, /\| Integration Tests \(Dev\) \| neutral \|/);
});
