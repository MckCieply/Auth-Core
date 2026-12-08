// The entry scripts when they cannot do their work: the secret guard fails closed in each tool's form, names the stage and the
// error class, and never the error's message (a marker word that would appear in it is looked for).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { existsSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';
import { HOOKS_SOURCE, REPO, installHooks, makeProject, pathWith, pathWithoutGit, hangingGit, runNode } from './support/testkit.mjs';

const MARKER = 'MARKERWORD' + 'TOLEAK';
const TOOLS = ['claude', 'codex', 'copilot', 'cursor'];

export async function brokenProject(kind) {
  const p = await makeProject();
  installHooks(p);
  const hooks = (name) => p.path(`.auth-core/hooks/${name}`);
  if (kind === 'module missing') rmSync(hooks('secrets.mjs'));
  if (kind === 'shared module missing') rmSync(hooks('hook-io.mjs'));
  if (kind === 'error class missing') rmSync(hooks('error-class.mjs'));
  if (kind === 'throws when loaded') {
    // The module declares every name the real one exports, so that linking succeeds and the Error is thrown by evaluating it
    // (without the names Node stops at link time with a SyntaxError, a different failure).
    const source = readFileSync(join(HOOKS_SOURCE, 'project.mjs'), 'utf8');
    const names = [...source.matchAll(/^export (?:async )?(?:function|const) (\w+)/gm)].map((m) => m[1]);
    writeFileSync(hooks('project.mjs'), `throw new Error('${MARKER}');\nexport var ${[...names, 'errorClass'].join(', ')};\n`);
  }
  if (kind === 'rejects') {
    writeFileSync(hooks('secret-guard-run.mjs'), `export async function run() { Promise.reject(new TypeError('${MARKER}')); await new Promise(() => {}); }\nexport async function check() { Promise.reject(new RangeError('${MARKER}')); await new Promise(() => {}); }\nexport function stopChildren() {}\n`);
    writeFileSync(hooks('manifest-check-run.mjs'), `export async function run() { Promise.reject(new TypeError('${MARKER}')); await new Promise(() => {}); }\nexport async function check() { Promise.reject(new RangeError('${MARKER}')); await new Promise(() => {}); }\nexport function stopChildren() {}\n`);
  }
  return p;
}

export function failureCases(p) {
  const payload = { cwd: p.root, tool_name: 'Write', tool_input: { file_path: p.path('a.txt'), content: 'hello' } };
  return [
    { kind: 'input not JSON', input: `{"${MARKER}": `, stage: 'could not read its input', cls: 'SyntaxError' },
    { kind: 'git missing', input: payload, env: pathWithoutGit(), stage: 'failed', cls: 'ENOENT' },
    { kind: 'module missing', input: payload, stage: 'could not load its code', cls: 'ERR_MODULE_NOT_FOUND' },
    { kind: 'throws when loaded', input: payload, stage: 'could not load its code', cls: 'Error' },
    { kind: 'error class missing', input: payload, stage: 'could not load its code', cls: 'Error' },
    { kind: 'rejects', input: payload, stage: 'failed', cls: 'TypeError' },
  ];
}

function assertGuardRefuses(tool, result, stage, cls) {
  const text = `Auth-Core secret guard: could not run (${stage}, ${cls}), so this write is refused.`;
  assert.ok(!(result.stdout + result.stderr).includes(MARKER), 'the error message leaked');
  if (tool === 'claude' || tool === 'codex') {
    assert.equal(result.code, 2);
    assert.ok(result.stderr.startsWith(text), result.stderr);
  } else if (tool === 'copilot') {
    assert.equal(result.code, 2);
    assert.ok(result.stderr.startsWith(text), result.stderr);
    assert.equal(JSON.parse(result.stdout).hookSpecificOutput.permissionDecision, 'deny');
  } else {
    assert.equal(result.code, 0);
    const answer = JSON.parse(result.stdout);
    assert.equal(answer.permission, 'deny');
    assert.ok(answer.agent_message.startsWith(text));
  }
}

for (const tool of TOOLS) {
  test(`the secret guard fails closed for ${tool}`, async () => {
    for (const kind of ['input not JSON', 'git missing', 'module missing', 'throws when loaded', 'error class missing', 'rejects']) {
      const p = await brokenProject(kind);
      const c = failureCases(p).find((x) => x.kind === kind);
      const result = await runNode(p.path('.auth-core/hooks/secret-guard.mjs'), ['--tool', tool], { input: c.input, env: c.env ?? process.env, cwd: p.root });
      assertGuardRefuses(tool, result, c.stage, c.cls);
    }
  });

  test(`the secret guard stops at its own 12-second deadline for ${tool}`, async () => {
    const p = await makeProject();
    installHooks(p);
    const pidFile = join(mkdtempSync(join(tmpdir(), 'auth-core-pid-')), 'git.pid');
    const env = pathWith(hangingGit(p, pidFile));
    const result = await runNode(p.path('.auth-core/hooks/secret-guard.mjs'), ['--tool', tool],
      { input: { cwd: p.root, tool_name: 'Write', tool_input: { file_path: p.path('a.txt'), content: 'hello' } }, env, cwd: p.root, timeoutMs: 20_000 });
    assertGuardRefuses(tool, result, 'ran out of time', 'Deadline');
    assert.ok(result.ms >= 11_500 && result.ms < 18_000, `answered after ${result.ms} ms`);
    // The git that never answered is stopped by the deadline, not left running.
    assert.ok(existsSync(pidFile), 'the waiting git never started');
    const pid = Number(readFileSync(pidFile, 'utf8').trim());
    let alive = true;
    for (let i = 0; i < 40 && alive; i += 1) {
      try { process.kill(pid, 0); await new Promise((done) => setTimeout(done, 100)); } catch { alive = false; }
    }
    assert.equal(alive, false, 'the git process is still running');
  });
}

test('the configuration file named in the failure text is the one of the tool', async () => {
  const p = await brokenProject('module missing');
  const payload = failureCases(p)[2].input;
  const files = { claude: '.claude/settings.json', codex: '.codex/hooks.json', copilot: '.github/hooks/auth-core.json', cursor: '.cursor/hooks.json' };
  for (const [tool, file] of Object.entries(files)) {
    const result = await runNode(p.path('.auth-core/hooks/secret-guard.mjs'), ['--tool', tool], { input: payload, cwd: p.root });
    assert.ok((result.stdout + result.stderr).includes(`remove its entry from ${file}`), tool);
  }
});

test('a missing or unknown --tool is refused as a usage error', async () => {
  const p = await makeProject();
  installHooks(p);
  const payload = { cwd: p.root, tool_name: 'Write', tool_input: { file_path: p.path('a.txt'), content: 'hello' } };
  for (const args of [[], ['--tool'], ['--tool', 'bogus']]) {
    const result = await runNode(p.path('.auth-core/hooks/secret-guard.mjs'), args, { input: payload, cwd: p.root });
    assert.equal(result.code, 2, args.join(' '));
    assert.match(result.stderr, /could not run \(could not read its input, UsageError\)/);
  }
});

test('the table of configuration files in the entry equals CONFIG_FILES of hook-io.mjs', async () => {
  const { CONFIG_FILES } = await import(pathToFileURL(join(HOOKS_SOURCE, 'hook-io.mjs')).href);
  const entry = readFileSync(join(HOOKS_SOURCE, 'secret-guard.mjs'), 'utf8');
  const table = /^const CONFIG = (\{.*\});$/m.exec(entry);
  assert.notEqual(table, null);
  const parsed = new Function(`return ${table[1]};`)();
  assert.deepEqual(parsed, { ...CONFIG_FILES });
});

const CHECK_KINDS = [
  { kind: 'input not JSON', stage: 'could not read its input', cls: 'SyntaxError' },
  { kind: 'shared module missing', stage: 'could not load its code', cls: 'ERR_MODULE_NOT_FOUND' },
  { kind: 'throws when loaded', stage: 'could not load its code', cls: 'Error' },
  { kind: 'rejects', stage: 'failed', cls: 'TypeError' },
];

for (const tool of TOOLS) {
  test(`the manifest check fails open for ${tool}`, async () => {
    for (const c of CHECK_KINDS) {
      const p = await brokenProject(c.kind);
      const input = c.kind === 'input not JSON' ? `{"${MARKER}": ` : { cwd: p.root, tool_name: 'Write', tool_input: { file_path: p.path('auth.yaml'), content: 'x' } };
      const result = await runNode(p.path('.auth-core/hooks/manifest-check.mjs'), ['--tool', tool], { input, cwd: p.root });
      assert.equal(result.code, 0, c.kind);
      assert.ok(!(result.stdout + result.stderr).includes(MARKER), 'the error message leaked');
      const answer = JSON.parse(result.stdout);
      const text = answer.additional_context ?? answer.additionalContext ?? answer.hookSpecificOutput.additionalContext;
      assert.ok(text.startsWith(`Auth-Core manifest check: could not run (${c.stage}, ${c.cls}); `), text);
      assert.equal(answer.permission, undefined);
      if (c.kind !== 'input not JSON') assert.match(text, /auth\.yaml was not validated\. Run node \.auth-core\/hooks\/manifest-check\.mjs --check .*auth\.yaml to see why\.$/);
    }
  });
}

test('with --check the same failures exit 3', async () => {
  for (const kind of ['shared module missing', 'throws when loaded', 'rejects']) {
    const p = await brokenProject(kind);
    for (const script of ['secret-guard.mjs', 'manifest-check.mjs']) {
      const result = await runNode(p.path(`.auth-core/hooks/${script}`), ['--check', 'auth.yaml'], { cwd: p.root });
      assert.equal(result.code, 3, `${kind} ${script}`);
      assert.match(result.stdout, /could not run \(/);
      if (kind === 'rejects') assert.match(result.stdout, /could not run \(failed, RangeError\)/, script);
      assert.ok(!result.stdout.includes(MARKER));
    }
  }
});

test('a broken entry makes the self-test say FAILED', async () => {
  const p = await makeProject();
  installHooks(p);
  writeFileSync(p.path('.auth-core/hooks/secret-guard-run.mjs'),
    `export async function run() { throw new RangeError('${MARKER}'); }\nexport async function check() { return { code: 0, stdout: '', stderr: '' }; }\nexport function stopChildren() {}\n`);
  const env = { ...process.env, AUTH_CORE_DOCKER: JSON.stringify([process.execPath, join(REPO, 'tests', 'skills-hooks', 'support', 'docker-stub.mjs')]) };
  const result = await runNode(p.path('.auth-core/hooks/manifest-check.mjs'), ['--check', 'notes.txt'], { cwd: p.root, env });
  const lines = result.stdout.split('\n');
  for (const tool of TOOLS) assert.ok(lines.includes(`hooks self-test: FAILED ${tool} secret-guard: failed, RangeError`), tool);
  assert.ok(!result.stdout.includes(MARKER));
});

const stubDocker = { ...process.env, AUTH_CORE_DOCKER: JSON.stringify([process.execPath, join(REPO, 'tests', 'skills-hooks', 'support', 'docker-stub.mjs')]) };
const selfTested = async (p, env = stubDocker) => (await runNode(p.path('.auth-core/hooks/secret-guard.mjs'), ['--check', 'notes.txt'], { cwd: p.root, env })).stdout.split('\n');

test('the self-test says UnexpectedAnswer for an entry that answers something else', async () => {
  const p = await makeProject();
  installHooks(p);
  writeFileSync(p.path('.auth-core/hooks/manifest-check-run.mjs'),
    `export async function run() { return { code: 0, stdout: 'not the answer', stderr: '' }; }\nexport async function check() { return { code: 0, stdout: '', stderr: '' }; }\nexport function stopChildren() {}\n`);
  const lines = await selfTested(p);
  for (const tool of TOOLS) assert.ok(lines.includes(`hooks self-test: FAILED ${tool} manifest-check: failed, UnexpectedAnswer`), tool);
});

test('the self-test says Deadline for an entry that never answers, and a broken manifest check names its class', async () => {
  const p = await makeProject();
  installHooks(p);
  writeFileSync(p.path('.auth-core/hooks/manifest-check.mjs'), 'setInterval(() => {}, 1000);\n');
  const lines = await selfTested(p, { ...stubDocker, AUTH_CORE_SELFTEST_LIMIT_MS: '1500' });
  for (const tool of TOOLS) assert.ok(lines.includes(`hooks self-test: FAILED ${tool} manifest-check: ran out of time, Deadline`), tool);
  const q = await makeProject();
  installHooks(q);
  writeFileSync(q.path('.auth-core/hooks/manifest-check-run.mjs'),
    `export async function run() { throw new RangeError('${MARKER}'); }\nexport async function check() { return { code: 0, stdout: '', stderr: '' }; }\nexport function stopChildren() {}\n`);
  const broken = await selfTested(q);
  for (const tool of TOOLS) assert.ok(broken.includes(`hooks self-test: FAILED ${tool} manifest-check: failed, RangeError`), tool);
});

test('the manifest check names a path with the same escapes as every other message: separators and format characters (S9)', async () => {
  const p = await brokenProject('shared module missing');
  const bs = String.fromCharCode(92);
  const name = `a${String.fromCharCode(0x2028)}b${String.fromCharCode(0x202E)}c${String.fromCodePoint(0xE0041)}d.yaml`;
  const input = { cwd: p.root, tool_name: 'Write', tool_input: { file_path: p.path('sub') + '/' + name, content: 'x' } };
  const result = await runNode(p.path('.auth-core/hooks/manifest-check.mjs'), ['--tool', 'claude'], { input, cwd: p.root });
  const text = JSON.parse(result.stdout).hookSpecificOutput.additionalContext;
  assert.ok(text.includes(`a${bs}u2028b${bs}u202Ec${bs}uDB40${bs}uDC41d.yaml`), text);
  for (const code of [0x2028, 0x202E]) assert.ok(!text.includes(String.fromCharCode(code)), code.toString(16));
  assert.ok(!text.includes(String.fromCodePoint(0xE0041)), 'tag character');
});

test('both entry scripts keep the same INPUT_LIMIT (F5)', () => {
  const limit = (name) => /^const INPUT_LIMIT = (.+);$/m.exec(readFileSync(join(HOOKS_SOURCE, name), 'utf8'))?.[1];
  assert.ok(limit('secret-guard.mjs'), 'secret-guard.mjs has an INPUT_LIMIT');
  assert.equal(limit('manifest-check.mjs'), limit('secret-guard.mjs'));
});
