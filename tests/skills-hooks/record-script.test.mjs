// scripts/record-claude-hook-fixtures.sh and scripts/lib/isolation.sh, run against a stub `claude` in a copy of the repository
// pieces they need: the refusals, the checks that no run is reported as recorded when nothing was recorded, the isolation of the
// script's own commands, and the kept recordings. No real claude, no real login, no cost (spec 0014).
import { after, test } from 'node:test';
import assert from 'node:assert/strict';
import { copyFileSync, existsSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import { delimiter, join } from 'node:path';
import { tmpdir } from 'node:os';
import { spawnSync } from 'node:child_process';
import { REPO } from './support/testkit.mjs';

const CI_VARIABLES = ['CI', 'GITHUB_ACTIONS', 'GITLAB_CI', 'JENKINS_URL', 'BUILD_NUMBER', 'TF_BUILD', 'CIRCLECI', 'BUILDKITE', 'TEAMCITY_VERSION', 'TRAVIS',
  'CODEBUILD_BUILD_ID', 'BITBUCKET_BUILD_NUMBER', 'DRONE', 'APPVEYOR', 'SEMAPHORE', 'BUILD_ID'];
const LOGINS = ['ANTHROPIC_API_KEY', 'CLAUDE_CODE_OAUTH_TOKEN'];
const FAKE = 'sk-fake-login-value-for-the-stub';

function findBash() {
  if (process.platform !== 'win32') return 'bash';
  const found = [process.env.CLAUDE_CODE_GIT_BASH_PATH, 'C:\\Program Files\\Git\\bin\\bash.exe', 'C:\\Program Files (x86)\\Git\\bin\\bash.exe']
    .find((candidate) => candidate && existsSync(candidate));
  return found ?? null;
}
const BASH = findBash();
const options = { skip: BASH === null ? 'no Git Bash found' : false };

const STUB = `#!/usr/bin/env bash
here="$(cd "$(dirname "$0")" && pwd)"
mode="$(cat "$here/mode")"
if [ "\${1:-}" = --version ]; then
  if [ "$mode" = versionwarn ]; then echo "warning: update available" >&2; fi
  if [ "$mode" = versionfail ]; then echo "stub: cannot start" >&2; exit 1; fi
  env | cut -d= -f1 | sort > "$here/names-version"
  echo "9.9.9 (Claude Code stub)"
  exit 0
fi
prompt="$2"
env | cut -d= -f1 | sort > "$here/names-run"
git log -1 --format=%an > "$here/author"
case "$mode:$prompt" in
  error:*|failat:*"replace every"*) echo '{"type":"result","subtype":"error_max_budget","is_error":true}'; exit 0 ;;
esac
case "$prompt" in
  Read*) tool=Read ;;
  Create*) tool=Write ;;
  *) tool=Edit ;;
esac
if [ "$mode" != nohook ]; then
  node -e '
    const fs = require("node:fs");
    const cp = require("node:child_process");
    const [tool] = process.argv.slice(1);
    const settings = JSON.parse(fs.readFileSync(".claude/settings.json", "utf8"));
    for (const event of ["PreToolUse", "PostToolUse"]) {
      const entry = settings.hooks[event][0];
      if (!new RegExp("^(" + entry.matcher + ")$").test(tool)) continue;
      const hook = entry.hooks[0];
      cp.spawnSync(hook.command, hook.args, { input: JSON.stringify({ session_id: "s", cwd: process.cwd(), hook_event_name: event, tool_name: tool, tool_use_id: "toolu_1", tool_input: { file_path: process.cwd() + "/note.txt" } }) });
    }
  ' "$tool"
fi
echo '{"type":"result","subtype":"success","is_error":false}'
`;

/** A copy of the pieces of the repository the script needs, and a stub claude in front of PATH. */
function workspace(mode = 'ok') {
  const root = mkdtempSync(join(tmpdir(), 'record-script-'));
  const stubs = join(root, 'stub');
  mkdirSync(stubs);
  writeFileSync(join(stubs, 'claude'), STUB, { mode: 0o755 });
  writeFileSync(join(stubs, 'mode'), mode);
  const repo = join(root, 'repo');
  for (const file of ['scripts/lib/isolation.sh', 'scripts/record-claude-hook-fixtures.sh', 'tests/skills-hooks/support/record-hook.mjs', 'tests/skills-hooks/support/normalise-fixtures.mjs']) {
    mkdirSync(join(repo, file, '..'), { recursive: true });
    copyFileSync(join(REPO, file), join(repo, file));
  }
  return { root, stubs, repo, fixtures: join(repo, 'tests', 'skills-hooks', 'fixtures', 'claude'), done: () => rmSync(root, { recursive: true, force: true }) };
}

function environment(ws, extra = {}, { stub = true } = {}) {
  const env = { ...process.env };
  for (const name of [...CI_VARIABLES, ...LOGINS]) delete env[name];
  if (stub) env.PATH = `${ws.stubs}${delimiter}${env.PATH}`;
  return { ...env, ...extra };
}

function script(ws, args, env) {
  return spawnSync(BASH, [join(ws.repo, 'scripts', 'record-claude-hook-fixtures.sh'), ...args], { env, encoding: 'utf8', cwd: ws.repo, timeout: 120_000 });
}

function refusal(label, args, extra, expectedLine, { stub = true } = {}) {
  test(`refuses with exit 2: ${label}`, options, () => {
    const ws = workspace();
    try {
      const result = script(ws, args, environment(ws, extra, { stub }));
      assert.equal(result.status, 2, `${result.stdout}${result.stderr}`);
      assert.match(result.stderr, expectedLine);
      assert.ok(!existsSync(ws.fixtures), 'nothing was written');
    } finally { ws.done(); }
  });
}

refusal('a CI variable (CI)', [], { CI: '1', ANTHROPIC_API_KEY: FAKE }, /refuses to run under CI \(CI is set\)/);
for (const name of ['JENKINS_URL', 'BUILD_ID', 'DRONE', 'APPVEYOR', 'SEMAPHORE', 'BITBUCKET_BUILD_NUMBER']) {
  refusal(`${name} alone`, [], { [name]: 'x', ANTHROPIC_API_KEY: FAKE }, new RegExp(`refuses to run under CI \\(${name} is set\\)`));
}
refusal('both logins and no choice', [], { ANTHROPIC_API_KEY: FAKE, CLAUDE_CODE_OAUTH_TOKEN: FAKE }, /both ANTHROPIC_API_KEY and CLAUDE_CODE_OAUTH_TOKEN are set; choose one with --login api-key or --login oauth/);
refusal('no login', [], {}, /set ANTHROPIC_API_KEY or CLAUDE_CODE_OAUTH_TOKEN/);
refusal('--login without a value', ['--login'], {}, /--login needs api-key or oauth/);
refusal('--login with a word that is no login', ['--login', 'both'], { ANTHROPIC_API_KEY: FAKE }, /--login is api-key or oauth/);
refusal('--login api-key with only the OAuth variable set: it names the variable asked for', ['--login', 'api-key'], { CLAUDE_CODE_OAUTH_TOKEN: FAKE }, /--login api-key needs ANTHROPIC_API_KEY, and it is not set/);
refusal('an argument it does not know', ['--nope'], { ANTHROPIC_API_KEY: FAKE }, /usage: bash scripts\/record-claude-hook-fixtures.sh/);
refusal('claude missing, before the login is looked at', [], { PATH: '/usr/bin:/bin' }, /claude is not on PATH/, { stub: false });

/** A failed run keeps its result files and recordings under the system temp, on purpose; the tests remove them. */
function removeKept(stderr) {
  for (const pattern of [/the raw recordings are kept in (.+?) \(outside the repository/, /the result file of each case is in (.+)/]) {
    const folder = pattern.exec(stderr)?.[1]?.trim();
    if (folder) rmSync(folder, { recursive: true, force: true });
  }
}

function claudeIsTheStub(ws, env) {
  const probe = spawnSync(BASH, ['-c', 'command -v claude'], { env, encoding: 'utf8' });
  assert.match(probe.stdout, /stub[\\/]claude/, `claude resolves to ${probe.stdout}, not to the stub`);
}

let success;
function successfulRun() {
  if (!success) {
    const ws = workspace();
    // A git setting of the parent: an unisolated git would use this author (and the stub reads the author of the commit).
    const env = environment(ws, { ANTHROPIC_API_KEY: FAKE, GIT_AUTHOR_NAME: 'Poison', GIT_COMMITTER_NAME: 'Poison', POISON_PARENT_VARIABLE: 'x' });
    claudeIsTheStub(ws, env);
    success = { ws, result: script(ws, [], env) };
  }
  return success;
}

test('a successful run records the four edit cases, normalised, and ends with the RECORDED line', options, () => {
  const { ws, result } = successfulRun();
  assert.equal(result.status, 0, `${result.stdout}${result.stderr}`);
  assert.match(result.stdout, /login from ANTHROPIC_API_KEY/);
  assert.equal(result.stdout.trim().split(/\r?\n/).at(-1), 'RECORDED with Claude Code 9.9.9 (Claude Code stub)');
  const files = readdirSync(ws.fixtures).sort();
  for (const name of ['edit', 'multiedit', 'replace_all', 'write']) assert.ok(files.includes(`${name}-pre-1.json`) && files.includes(`${name}-post-1.json`), `${name}: ${files}`);
  assert.ok(!files.some((f) => f.startsWith('read-')), 'no read recording');
  assert.deepEqual(JSON.parse(readFileSync(join(ws.fixtures, 'RECORDED.json'), 'utf8')).cases, ['edit', 'multiedit', 'replace_all', 'write']);
  const fixture = JSON.parse(readFileSync(join(ws.fixtures, 'write-pre-1.json'), 'utf8'));
  assert.deepEqual([fixture.payload.cwd, fixture.payload.tool_input.file_path], ['/__PROJECT__', '/__PROJECT__/note.txt']);
  assert.ok(!`${result.stdout}${result.stderr}`.includes(FAKE), 'the login value is never printed');
});

test('the script\'s own commands and the run are isolated; only the run has the login', options, () => {
  const { ws, result } = successfulRun();
  assert.equal(result.status, 0, `${result.stdout}${result.stderr}`);
  const names = (file) => readFileSync(join(ws.stubs, file), 'utf8').split(/\r?\n/).filter(Boolean);
  const version = names('names-version');
  const run = names('names-run');
  assert.ok(!version.includes('ANTHROPIC_API_KEY'), '"claude --version" has no login');
  assert.ok(run.includes('ANTHROPIC_API_KEY'), 'the run has the login');
  for (const list of [version, run]) {
    assert.ok(!list.includes('POISON_PARENT_VARIABLE'), 'a variable of the parent does not reach the child');
    assert.ok(!list.includes('GIT_AUTHOR_NAME'), 'a git variable of the parent does not reach the child');
  }
  assert.equal(readFileSync(join(ws.stubs, 'author'), 'utf8').trim(), 'Fixture Recorder', 'the commit was made with the project\'s own configuration only');
});

test('claude --version failing stops the script with a FAIL line that names the command', options, () => {
  const ws = workspace('versionfail');
  try {
    const result = script(ws, [], environment(ws, { ANTHROPIC_API_KEY: FAKE }));
    assert.equal(result.status, 1, `${result.stdout}${result.stderr}`);
    assert.match(result.stderr, /FAIL claude --version: the command failed \(stub: cannot start\)/);
    assert.ok(!existsSync(join(ws.fixtures, 'RECORDED.json')));
    removeKept(result.stderr);
  } finally { ws.done(); }
});

test('a warning on standard error before the version is not taken for the version', options, () => {
  const ws = workspace('versionwarn');
  try {
    const result = script(ws, [], environment(ws, { ANTHROPIC_API_KEY: FAKE }));
    assert.equal(result.status, 0, `${result.stdout}${result.stderr}`);
    assert.equal(result.stdout.trim().split(/\r?\n/).at(-1), 'RECORDED with Claude Code 9.9.9 (Claude Code stub)');
    assert.equal(JSON.parse(readFileSync(join(ws.fixtures, 'RECORDED.json'), 'utf8')).version, '9.9.9 (Claude Code stub)');
  } finally { ws.done(); }
});

test('a case that leaves no recording fails by name, and RECORDED is not printed', options, () => {
  const ws = workspace('nohook');
  try {
    const result = script(ws, [], environment(ws, { ANTHROPIC_API_KEY: FAKE }));
    assert.equal(result.status, 1, `${result.stdout}${result.stderr}`);
    assert.match(result.stderr, /FAIL case write: no pre recording; the project hook did not run/);
    assert.ok(!result.stdout.includes('RECORDED with'), result.stdout);
    assert.ok(!existsSync(join(ws.fixtures, 'RECORDED.json')));
    removeKept(result.stderr);
  } finally { ws.done(); }
});

test('a case whose result says is_error fails by name, with is_error and subtype only', options, () => {
  const ws = workspace('error');
  try {
    const result = script(ws, [], environment(ws, { ANTHROPIC_API_KEY: FAKE }));
    assert.equal(result.status, 1, `${result.stdout}${result.stderr}`);
    assert.match(result.stderr, /FAIL case write: is_error=true subtype=error_max_budget/);
    assert.ok(!result.stderr.includes('"type":"result"'), 'the whole result object is not printed');
    removeKept(result.stderr);
  } finally { ws.done(); }
});

test('a failure after some recordings keeps them outside the repository, and the normaliser can run again on them', options, () => {
  const ws = workspace('failat');
  try {
    const result = script(ws, [], environment(ws, { ANTHROPIC_API_KEY: FAKE }));
    assert.equal(result.status, 1, `${result.stdout}${result.stderr}`);
    assert.match(result.stderr, /FAIL case replace_all: is_error=true/);
    const kept = /the raw recordings are kept in (.+?) \(outside the repository/.exec(result.stderr)?.[1];
    assert.ok(kept, result.stderr);
    try {
      const files = readdirSync(kept);
      for (const name of ['CONTEXT.json', 'write-pre-1.json', 'edit-post-1.json']) assert.ok(files.includes(name), `${name} in ${files}`);
      assert.ok(!kept.startsWith(ws.repo), 'outside the repository');
      const again = spawnSync(process.execPath, [join(ws.repo, 'tests', 'skills-hooks', 'support', 'normalise-fixtures.mjs'), kept, join(ws.root, 'again')], { encoding: 'utf8' });
      assert.equal(again.status, 0, again.stderr);
      assert.ok(readdirSync(join(ws.root, 'again')).includes('RECORDED.json'));
    } finally { rmSync(kept, { recursive: true, force: true }); }
    assert.match(result.stderr, /the result file of each case is in/);
    const logs = /the result file of each case is in (.+)/.exec(result.stderr)?.[1]?.trim();
    if (logs) rmSync(logs, { recursive: true, force: true });
  } finally { ws.done(); }
});

after(() => success?.ws.done());
