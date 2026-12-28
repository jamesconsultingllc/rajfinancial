# Offline checks for the E2E harness

The tests in this folder use Node's built-in test runner and run offline: they don't start a browser, read `.env` or saved sign-in state, or contact any service. Cucumber doesn't load them, because its `require` globs only cover `support/` and `step-definitions/`.

Run them from `tests/e2e`:

```bash
node --require ts-node/register --test unit/app-origin.test.ts unit/feature-selection.test.ts unit/config-env.test.ts unit/mail-parsing.test.ts unit/known-accessibility-findings.test.ts
```

`config-env.test.ts` loads `support/config.ts` with its read of `.env` replaced by synthetic text in memory, to check that `DOTENV_*` variables can't change how the file loads. `mail-parsing.test.ts` parses synthetic messages to check what the mailbox helper relies on.

Start this and the preview below from a clean environment with no `NODE_OPTIONS`, `NODE_PATH` or `TS_NODE_*` variables set, because those can make Node load other code first.

## Checking which scenarios a run would select

`feature-selection.test.ts` (AB#1205) plans scenarios from the real `cucumber.js` through Cucumber's `loadConfiguration` and `loadSources` APIs. It checks that a feature path, a `feature:line` path, several paths and a path with `--tags` select only what was asked for, and that a missing path selects nothing. It also checks that a run with no path, or with only `--tags`, selects exactly what Cucumber's own defaults would without the profile, so the profile can't quietly add or hide scenarios. Planning runs `cucumber.js` and parses Gherkin; it loads no support code and runs no scenarios.

To preview your own arguments the same way, run this from `tests/e2e` and put them after `--` (works in Bash and PowerShell). Only pass feature paths under `features/` (optionally with `:line`), `--tags` and `--name`. Cucumber reads any other file you name, and reads any path whose file name starts with `@` as a list of paths. It uses the default profile; `-p`/`--profile` and `-c`/`--config` are ignored. Like the test, it gives Cucumber an empty environment, so `CUCUMBER_*` variables in your shell don't apply.

```bash
node -e "const c=require('@cucumber/cucumber/api'),e={env:{}},u=x=>x.uri.split(require('path').sep).join('/');c.loadConfiguration({provided:process.argv.slice(1)},e).then(r=>c.loadSources(r.runConfiguration.sources,e)).then(s=>{if(s.errors.length){console.log('parse errors, nothing planned:',s.errors.map(x=>u(x)+':'+x.location.line).join(' '));process.exitCode=1}else console.log(s.plan.map(p=>u(p)+':'+p.location.line).join('\n')||'(nothing planned)')})" -- features/HomePage.feature --tags "@smoke"
```

A mistyped path prints `(nothing planned)`. If a feature file doesn't parse, the preview lists where each error is (file and line), plans nothing and exits with an error, as a real run would fail. A real `cucumber-js` run with a mistyped path runs no scenarios, but it still loads the support code and runs the `BeforeAll` hook described below, and it doesn't fail just because nothing was selected. Preview the selection first.

Don't use `cucumber-js --dry-run` as a safe preview. It skips the hooks, but it still loads the support code, and `support/config.ts` reads `.env` (test passwords and mailbox settings) when it loads. Like every run, it also writes `reports/`. Publishing results online only happens with `--publish` or the `CUCUMBER_PUBLISH_*` environment variables.

## Selection is not isolation

Selecting the right scenarios does not make a run offline. Every real `cucumber-js` run, however focused and even when it selects nothing, loads `support/hooks.ts`. Its `BeforeAll` hook launches a browser and signs in each test user that has a configured password, against `BASE_URL`, before any scenario runs, and saves their sign-in state to `.auth/<role>.json`. Only start a browser run against an environment and with test accounts you intend to use.

Running the `@signup` scenario in `Authentication.feature` can create a real account and send a verification email, even if signup doesn't finish (WebKit runs skip it). It also signs in to the test mailbox to read the code, prints the generated address and code to the console, and never deletes the account: `@cleanup` only records it in memory. Any selection that includes it runs it, for example no path, `features/`, the whole `Authentication.feature`, or `--tags "@authentication"` or `"@requires-auth"`. Add `--tags "not @signup"` to leave it out and preview the selection first; that doesn't stop the global sign-in above. AB#1206 tracks separating these live steps from offline checks.
