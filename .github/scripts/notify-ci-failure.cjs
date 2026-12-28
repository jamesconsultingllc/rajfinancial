// Opens, or comments on, the single open `ci-failure` tracking issue when a
// post-merge azure-functions workflow run fails. Called by the notify-failure
// job through actions/github-script, so it needs nothing installed on the
// self-hosted runner. Unexpected API errors are rethrown and fail the job.
// Tests: node --test .github/scripts/notify-ci-failure.tests.cjs
'use strict';

const LABEL = {
  name: 'ci-failure',
  color: 'B60205',
  description: 'Automated alert from notify-failure job; close when underlying CI failure is resolved.',
};

const JOBS = [
  ['Check release paths', 'CHANGES'],
  ['Build and Test', 'BUILD'],
  ['Migrate Dev DB', 'MIGRATE_DEV'],
  ['Deploy to Dev', 'DEPLOY_DEV'],
  ['Integration Tests (Dev)', 'INTEGRATION_DEV'],
  ['Migrate Prod DB', 'MIGRATE_PROD'],
  ['Deploy to Prod', 'DEPLOY_PROD'],
];

const RESULT_TEXT = {
  success: ':white_check_mark: success',
  failure: ':x: **failure**',
  cancelled: ':no_entry: cancelled',
  skipped: ':fast_forward: skipped',
  '': '—',
};

const HTTP_NOT_FOUND = 404;
const HTTP_UNPROCESSABLE = 422;
const ALREADY_EXISTS = 'already_exists';
const NEXT_PAGE_LINK = /<[^>]+>;\s*rel="next"/;
const PAGE_SIZE = 100;

function formatResult(result = '') {
  return RESULT_TEXT[result] ?? result;
}

function buildBody(env, actor) {
  const rows = JOBS.map(([job, key]) => `| ${job} | ${formatResult(env[key])} |`);
  return [
    `A post-merge **azure-functions** workflow run on \`${env.BRANCH}\` failed.`,
    '',
    `- **Run:** ${env.RUN_URL}`,
    `- **Commit:** \`${env.COMMIT}\``,
    `- **Triggered by:** @${actor}`,
    '',
    '## Job results',
    '',
    '| Job | Result |',
    '|---|---|',
    ...rows,
    '',
    "See the workflow run logs for the failing step's output.",
    '',
    '---',
    '*This issue was opened automatically by the `notify-failure` job. Close it once the',
    'underlying failure is resolved. If multiple runs fail in a row, this job will leave a',
    'comment on the existing open issue instead of opening a new one.*',
  ].join('\n');
}

// GitHub answers 422 for several validation and abuse errors; only the one
// saying the label already exists means another run created it meanwhile.
function isLabelAlreadyCreated(error) {
  return error.status === HTTP_UNPROCESSABLE
    && (error.response?.data?.errors ?? []).some((detail) => detail.code === ALREADY_EXISTS);
}

// `issues.create` rejects unknown labels, so make sure the label exists first.
async function ensureLabel(github, repo) {
  try {
    await github.rest.issues.getLabel({ ...repo, name: LABEL.name });
    return;
  } catch (error) {
    if (error.status !== HTTP_NOT_FOUND) throw error;
  }
  try {
    await github.rest.issues.createLabel({ ...repo, ...LABEL });
  } catch (error) {
    if (!isLabelAlreadyCreated(error)) throw error;
    await github.rest.issues.getLabel({ ...repo, name: LABEL.name });
  }
}

// The issues API also returns pull requests, so skip them. Pages are read
// directly, following GitHub's rel="next" link: github.paginate() turns an
// HTTP 409 into an empty page, which would look like "no open issue".
async function findOpenIssue(github, repo) {
  for (let page = 1; ; page += 1) {
    const { data, headers } = await github.rest.issues.listForRepo({
      ...repo,
      labels: LABEL.name,
      state: 'open',
      sort: 'created',
      direction: 'desc',
      per_page: PAGE_SIZE,
      page,
    });
    const issue = data.find((item) => !item.pull_request);
    if (issue || !NEXT_PAGE_LINK.test(headers.link ?? '')) return issue;
  }
}

// Surface where the alert went on the run page, as `gh` printed the URL.
function alertFiled(core, action, issueNumber, url) {
  core.notice(`CI-failure alert: ${url}`);
  return { action, issueNumber, url };
}

/**
 * Files the CI-failure alert for the current workflow run.
 *
 * @param {object} args
 * @param {object} args.github Authenticated Octokit client from actions/github-script.
 * @param {object} args.context Workflow run context (repo, actor, runNumber).
 * @param {object} args.core @actions/core, used for log lines and the alert-URL notice.
 * @param {Record<string, string|undefined>} args.env RUN_URL, BRANCH, COMMIT and the six job results.
 * @returns {Promise<{action: 'created'|'commented', issueNumber: number, url: string}>}
 * @throws Any GitHub API error other than a 404 on the first label lookup or a
 *   422 `already_exists` label-create race, so the notify job fails instead of losing the alert.
 */
module.exports = async function notifyCiFailure({ github, context, core, env }) {
  const repo = { owner: context.repo.owner, repo: context.repo.repo };
  const body = buildBody(env, context.actor);

  await ensureLabel(github, repo);
  const existing = await findOpenIssue(github, repo);

  if (existing) {
    core.info(`Existing ${LABEL.name} issue #${existing.number} open — adding a comment`);
    const { data } = await github.rest.issues.createComment({ ...repo, issue_number: existing.number, body });
    return alertFiled(core, 'commented', existing.number, data.html_url);
  }

  core.info(`No existing ${LABEL.name} issue — opening a new one`);
  const { data } = await github.rest.issues.create({
    ...repo,
    title: `CI failure on ${env.BRANCH} — run ${context.runNumber}`,
    labels: [LABEL.name],
    body,
  });
  return alertFiled(core, 'created', data.number, data.html_url);
};
