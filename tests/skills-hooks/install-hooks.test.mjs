// The installer (spec 0014, ".auth-core/ and the hook installer"), with a stub claude and the docker stub.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { existsSync, mkdtempSync, readFileSync, readdirSync, realpathSync, statSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { delimiter, dirname, join } from 'node:path';
import { HOOKS_SOURCE, REPO, linkOut, makeProject, runNode } from './support/testkit.mjs';

const INSTALLER = join(REPO, 'skills', 'auth-core-setup', 'scripts', 'install-hooks.mjs');
const STUB = join(REPO, 'tests', 'skills-hooks', 'support', 'docker-stub.mjs');
const SKILL_VERSION = /^\s*auth-core-version:\s*"?([^"\s]+)"?\s*$/m.exec(readFileSync(join(REPO, 'skills', 'auth-core-setup', 'SKILL.md'), 'utf8'))[1];
const HOOK_FILES = readdirSync(HOOKS_SOURCE).filter((n) => n.endsWith('.mjs')).sort();

/** A folder with a claude that prints "<version> (Claude Code)", or one that never answers. */
function stubClaude(answer) {
  const folder = mkdtempSync(join(tmpdir(), 'auth-core-claude-'));
  if (process.platform === 'win32') {
    const body = answer === 'hang' ? '@"%SystemRoot%\\System32\\ping.exe" -n 30 127.0.0.1 >nul\r\n' : `@echo ${answer} (Claude Code)\r\n`;
    writeFileSync(join(folder, 'claude.cmd'), body);
  } else {
    writeFileSync(join(folder, 'claude'), answer === 'hang' ? '#!/bin/sh\nexec sleep 30\n' : `#!/bin/sh\necho "${answer} (Claude Code)"\n`, { mode: 0o755 });
  }
  return folder;
}

/** PATH = the stub claude, node and git only, so a claude.exe elsewhere on the machine is never found first. */
function env({ claude = '2.1.259', docker = { exit: 0, stdout: 'sha256:1\n' } } = {}) {
  const git = spawnSync(process.platform === 'win32' ? 'where' : 'which', ['git'], { encoding: 'utf8' }).stdout.split(/\r?\n/)[0].trim();
  const copy = { ...process.env };
  for (const key of Object.keys(copy)) if (key.toUpperCase() === 'PATH') delete copy[key];
  copy.PATH = [stubClaude(claude), dirname(process.execPath), dirname(git)].join(delimiter);
  copy.AUTH_CORE_DOCKER = JSON.stringify([process.execPath, STUB]);
  copy.DOCKER_STUB = JSON.stringify(docker);
  return copy;
}

function install(p, args = [], options = {}) {
  return runNode(INSTALLER, ['--project', p.root, '--server-version', '0.7.0', '--manifest', 'auth.yaml', ...args], { env: env(options), cwd: p.root });
}

const json = (p, rel) => JSON.parse(readFileSync(p.path(rel), 'utf8'));
const lines = (result) => result.stdout.split(/\r?\n/).filter(Boolean);
const snapshot = (p, rels) => Object.fromEntries(rels.map((rel) => [rel, existsSync(p.path(rel)) ? [readFileSync(p.path(rel)).toString('base64'), statSync(p.path(rel)).mtimeMs] : null]));
const ALL = [...HOOK_FILES.map((n) => `.auth-core/hooks/${n}`), '.auth-core/kit.json', '.claude/settings.json', '.codex/hooks.json',
  '.github/hooks/auth-core.json', '.cursor/hooks.json', 'AGENTS.md', 'CLAUDE.md'];

test('a fresh project gets every file, a kit.json with the skill\'s version, the tool lines and the self-test line', async () => {
  const p = await makeProject();
  const result = await install(p);
  assert.equal(result.code, 0, result.stderr);
  for (const rel of ALL) assert.ok(lines(result).includes(`created ${rel}`), rel);
  assert.deepEqual(json(p, '.auth-core/kit.json'), { kit_version: SKILL_VERSION, server_version: '0.7.0', image: 'ghcr.io/mckcieply/auth-core:0.7.0', manifests: ['auth.yaml'] });
  assert.ok(readFileSync(p.path('.auth-core/kit.json'), 'utf8').endsWith('}\n'));
  const out = lines(result);
  assert.ok(out.includes('codex: run /hooks in Codex and trust the project\'s hooks (not verified yet)'));
  assert.ok(out.includes('copilot: VS Code runs workspace hooks only in a trusted workspace (not verified yet)'));
  assert.ok(out.includes('cursor: nothing to do (not verified yet)'));
  const hash = createHash('sha256');
  for (const name of HOOK_FILES) hash.update(readFileSync(join(HOOKS_SOURCE, name)));
  assert.equal(out.at(-1), `hooks self-test: ok (kit ${SKILL_VERSION}, hooks ${hash.digest('hex').slice(0, 12)})`);
});

test('a second run prints no file line and changes no file, in bytes or times', async () => {
  const p = await makeProject();
  await install(p);
  const before = snapshot(p, ALL);
  const again = await install(p);
  assert.equal(again.code, 0);
  assert.ok(!lines(again).some((line) => /^(created|changed) /.test(line)), again.stdout);
  assert.deepEqual(snapshot(p, ALL), before);
});

test('existing configurations keep their hooks, CR LF endings and four-space indentation', async () => {
  const p = await makeProject();
  const mine = { matcher: 'Bash', hooks: [{ type: 'command', command: 'echo mine' }] };
  const text = JSON.stringify({ permissions: { allow: ['Read'] }, hooks: { PreToolUse: [mine] } }, null, 4).split('\n').join('\r\n') + '\r\n';
  p.write('.claude/settings.json', text);
  const result = await install(p);
  assert.ok(lines(result).includes('changed .claude/settings.json'));
  const after = readFileSync(p.path('.claude/settings.json'), 'utf8');
  assert.ok(after.includes('\r\n') && !/[^\r]\n/.test(after), 'CR LF kept');
  assert.match(after, /\r\n {4}"permissions"/);
  const merged = JSON.parse(after);
  assert.deepEqual(merged.permissions, { allow: ['Read'] });
  assert.deepEqual(merged.hooks.PreToolUse[0], mine);
  assert.equal(merged.hooks.PreToolUse.filter((e) => JSON.stringify(e).includes('.auth-core/hooks/')).length, 1);
});

test('an older Auth-Core entry is replaced, not added twice', async () => {
  const p = await makeProject();
  const old = { matcher: 'Write', hooks: [{ type: 'command', command: 'node .auth-core/hooks/secret-guard.mjs --tool claude --old' }] };
  p.write('.claude/settings.json', JSON.stringify({ hooks: { PreToolUse: [old, old] } }, null, 2) + '\n');
  await install(p);
  const pre = json(p, '.claude/settings.json').hooks.PreToolUse;
  assert.equal(pre.length, 1);
  assert.equal(pre[0].matcher, 'Write|Edit|MultiEdit');
});

test('a configuration that is not JSON is left alone, exit 1, and the other tools are installed', async () => {
  const p = await makeProject();
  p.write('.cursor/hooks.json', '{ "version": 1, ');
  const result = await install(p);
  assert.equal(result.code, 1);
  assert.equal(readFileSync(p.path('.cursor/hooks.json'), 'utf8'), '{ "version": 1, ');
  assert.ok(lines(result).some((line) => line.startsWith('cursor: .cursor/hooks.json is not valid JSON')));
  assert.ok(existsSync(p.path('.codex/hooks.json')));
});

test('--manifest paths that leave the project are refused before anything is written', async () => {
  for (const manifest of ['../auth.yaml', 'sub/../../auth.yaml', join(tmpdir(), 'auth.yaml'), 'linked/auth.yaml']) {
    const p = await makeProject();
    if (manifest.startsWith('linked')) linkOut(mkdtempSync(join(tmpdir(), 'auth-core-out-')), p.path('linked'));
    const result = await runNode(INSTALLER, ['--project', p.root, '--server-version', '0.7.0', '--manifest', manifest], { env: env(), cwd: p.root });
    assert.equal(result.code, 2, manifest);
    assert.match(result.stderr, /leaves the project/);
    assert.ok(!existsSync(p.path('.auth-core')) && !existsSync(p.path('AGENTS.md')), manifest);
  }
});

test('--manifest names with other characters are refused before anything is written; such an old kit.json entry is dropped (P2-3)', async () => {
  for (const manifest of ['a\nb.yaml', 'a`b`.yaml', '$(x).yaml', 'a b.yaml', "a'b.yaml", 'a$&.yaml']) {
    const p = await makeProject();
    const result = await runNode(INSTALLER, ['--project', p.root, '--server-version', '0.7.0', '--manifest', manifest], { env: env(), cwd: p.root });
    assert.equal(result.code, 2, JSON.stringify(manifest));
    assert.match(result.stderr, /may hold only letters, digits/);
    assert.ok(!existsSync(p.path('.auth-core')) && !existsSync(p.path('AGENTS.md')), JSON.stringify(manifest));
  }
  const p = await makeProject();
  p.write('.auth-core/kit.json', JSON.stringify({ manifests: ['x`y.yaml', 'b$&.yaml', 'auth.yaml'] }));
  assert.equal((await install(p)).code, 0);
  assert.deepEqual(json(p, '.auth-core/kit.json').manifests, ['auth.yaml']);
  assert.ok(!readFileSync(p.path('AGENTS.md'), 'utf8').includes('`y') && !readFileSync(p.path('AGENTS.md'), 'utf8').includes('$&'));
});

test('a .claude or .auth-core folder linked out of the project is never written through (P2-5)', async () => {
  for (const [folder, line] of [['.claude', /^claude: \.claude\/settings\.json leads out of the project through a link/],
    ['.auth-core', /^refused \.auth-core\/kit\.json: it leads out of the project through a link/]]) {
    const p = await makeProject();
    const outside = mkdtempSync(join(tmpdir(), 'auth-core-out-'));
    linkOut(outside, p.path(folder));
    const result = await install(p);
    assert.equal(result.code, 1, folder);
    assert.deepEqual(readdirSync(outside), [], folder);
    assert.ok(lines(result).some((l) => line.test(l)), `${folder}: ${result.stdout}`);
  }
});

test('wrong arguments exit 2', async () => {
  const p = await makeProject();
  for (const args of [[], ['--project', p.root], ['--project', p.root, '--server-version', '0.7.0', '--claude-hook-form', 'pwsh'],
    ['--project', p.root, '--server-version', '0.7.0', '--claude-md', 'yes'], ['--project', p.root, '--server-version', 'a b']]) {
    assert.equal((await runNode(INSTALLER, args, { env: env(), cwd: p.root })).code, 2, args.join(' '));
  }
});

test('AGENTS.md: created; text between the markers replaced; appended after a blank line; a lone begin marker left alone', async () => {
  const fresh = await makeProject();
  await install(fresh);
  const created = readFileSync(fresh.path('AGENTS.md'), 'utf8');
  assert.match(created, /^<!-- auth-core:begin/);
  assert.match(created, /signs people in with Auth-Core 0\.7\.0\. Its manifest is `auth\.yaml`\./);
  assert.ok(Buffer.byteLength(created) < 2048);

  const marked = await makeProject();
  marked.write('AGENTS.md', '# Mine\r\n\r\n<!-- auth-core:begin old -->\r\nold text\r\n<!-- auth-core:end -->\r\n\r\nAfter.\r\n');
  await install(marked);
  const replaced = readFileSync(marked.path('AGENTS.md'), 'utf8');
  assert.ok(replaced.startsWith('# Mine\r\n\r\n<!-- auth-core:begin (written by'));
  assert.ok(replaced.endsWith('<!-- auth-core:end -->\r\n\r\nAfter.\r\n'));
  assert.ok(!replaced.includes('old text') && !/[^\r]\n/.test(replaced));

  const plain = await makeProject();
  plain.write('AGENTS.md', '# Mine\n');
  await install(plain);
  assert.match(readFileSync(plain.path('AGENTS.md'), 'utf8'), /^# Mine\n\n<!-- auth-core:begin/);

  const lone = await makeProject();
  lone.write('AGENTS.md', '<!-- auth-core:begin -->\nhalf\n');
  const result = await install(lone);
  assert.equal(result.code, 1);
  assert.equal(readFileSync(lone.path('AGENTS.md'), 'utf8'), '<!-- auth-core:begin -->\nhalf\n');
  assert.ok(lines(result).some((line) => line.startsWith('skipped AGENTS.md:')));
});

test('CLAUDE.md: created; kept with the line; skipped without it; appended with --claude-md add', async () => {
  const fresh = await makeProject();
  await install(fresh);
  assert.equal(readFileSync(fresh.path('CLAUDE.md'), 'utf8'), '@AGENTS.md\n');
  const has = await makeProject();
  has.write('CLAUDE.md', '# Notes\n@AGENTS.md\n');
  await install(has);
  assert.equal(readFileSync(has.path('CLAUDE.md'), 'utf8'), '# Notes\n@AGENTS.md\n');
  const without = await makeProject();
  without.write('CLAUDE.md', '# Notes\n');
  const skipped = await install(without);
  assert.equal(skipped.code, 0);
  assert.ok(lines(skipped).includes('skipped CLAUDE.md: it does not import AGENTS.md'));
  assert.equal(readFileSync(without.path('CLAUDE.md'), 'utf8'), '# Notes\n');
  await install(without, ['--claude-md', 'add']);
  assert.equal(readFileSync(without.path('CLAUDE.md'), 'utf8'), '# Notes\n@AGENTS.md\n');
});

test('Claude Code: exec form by default, shell form on request', async () => {
  const p = await makeProject();
  await install(p);
  const exec = json(p, '.claude/settings.json').hooks.PreToolUse[0].hooks[0];
  assert.equal(exec.command, 'node');
  assert.deepEqual(exec.args, ['${CLAUDE_PROJECT_DIR}/.auth-core/hooks/secret-guard.mjs', '--tool', 'claude']);
  await install(p, ['--claude-hook-form', 'shell']);
  const shell = json(p, '.claude/settings.json').hooks.PreToolUse[0].hooks[0];
  assert.equal(shell.command, 'node "$CLAUDE_PROJECT_DIR/.auth-core/hooks/secret-guard.mjs" --tool claude');
  assert.equal(shell.args, undefined);
});

test('onFailure: on the guard only from 2.1.295; older or silent claude gives the warning line', async () => {
  const p = await makeProject();
  const recent = await install(p, [], { claude: '2.1.295' });
  const settings = json(p, '.claude/settings.json');
  assert.equal(settings.hooks.PreToolUse[0].hooks[0].onFailure, 'block');
  assert.equal(settings.hooks.PostToolUse[0].hooks[0].onFailure, undefined);
  assert.ok(lines(recent).includes('claude: nothing to do (Claude Code 2.1.295)'));
  for (const [claude, shown] of [['2.1.259', '2.1.259'], ['hang', 'unknown']]) {
    const q = await makeProject();
    const started = Date.now();
    const result = await install(q, [], { claude });
    assert.equal(json(q, '.claude/settings.json').hooks.PreToolUse[0].hooks[0].onFailure, undefined);
    assert.ok(lines(result).includes(`claude: Claude Code ${shown} lets a write through when the guard cannot start (no node, a timeout); update to 2.1.295 or later and run the setup again`), result.stdout);
    assert.ok(Date.now() - started < 20_000);
  }
});

test('claude is found by its full path on PATH: a claude in the project folder never runs, even with . on PATH (M4, P1-10)', async () => {
  const p = await makeProject();
  if (process.platform === 'win32') writeFileSync(p.path('claude.cmd'), '@echo 2.1.295 (Claude Code)\r\n');
  else writeFileSync(p.path('claude'), '#!/bin/sh\necho "2.1.295 (Claude Code)"\n', { mode: 0o755 });
  const e = env({ claude: '2.1.259' });
  e.PATH = ['.', '', e.PATH].join(delimiter);
  const result = await runNode(INSTALLER, ['--project', p.root, '--server-version', '0.7.0', '--manifest', 'auth.yaml'], { env: e, cwd: p.root });
  assert.equal(json(p, '.claude/settings.json').hooks.PreToolUse[0].hooks[0].onFailure, undefined);
  assert.ok(lines(result).includes('claude: Claude Code 2.1.259 lets a write through when the guard cannot start (no node, a timeout); update to 2.1.295 or later and run the setup again'), result.stdout);
});

test('Codex: the git-root form at the git root, the relative form and its line in a subfolder', async () => {
  const p = await makeProject();
  await install(p);
  assert.match(json(p, '.codex/hooks.json').hooks.PreToolUse[0].hooks[0].command, /^node "\$\(git rev-parse --show-toplevel\)\/\.auth-core/);
  const repo = await makeProject();
  const sub = await makeProject({ parent: repo.root });
  const result = await install(sub);
  assert.equal(json(sub, '.codex/hooks.json').hooks.PreToolUse[0].hooks[0].command, 'node .auth-core/hooks/secret-guard.mjs --tool codex');
  assert.ok(lines(result).includes(`codex: start Codex in ${realpathSync.native(sub.root)}; started elsewhere the hooks do not find their scripts (not verified yet)`));
  assert.ok(lines(result).some((line) => line.startsWith('copilot: the Copilot CLI and cloud agent read .github/hooks/ at the repository root only')));
});

test('the image lines from the stub', async () => {
  const missing = await makeProject();
  const a = await install(missing, [], { docker: { exit: 1, stderr: 'Error: No such image: ghcr.io/mckcieply/auth-core:0.7.0\n' } });
  assert.ok(lines(a).includes('image ghcr.io/mckcieply/auth-core:0.7.0 is not on this machine; run: docker pull ghcr.io/mckcieply/auth-core:0.7.0'));
  const down = await makeProject();
  const b = await install(down, [], { docker: { exit: 1, stderr: 'error during connect: this error may indicate that the docker daemon is not running\n' } });
  assert.ok(lines(b).includes('Docker is not available; when it is, run: docker pull ghcr.io/mckcieply/auth-core:0.7.0'));
  assert.equal(b.code, 0);
  const present = await makeProject();
  assert.ok(!lines(await install(present)).some((line) => line.startsWith('image ') || line.startsWith('Docker is not')));
});
