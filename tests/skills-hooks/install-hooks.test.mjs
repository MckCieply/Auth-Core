// The installer (spec 0014, ".auth-core/ and the hook installer"), with a stub claude and the docker stub.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { existsSync, lstatSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, realpathSync, rmSync, statSync, symlinkSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { delimiter, dirname, isAbsolute, join } from 'node:path';
import { HOOKS_SOURCE, REPO, linkOut, makeProject, runNode } from './support/testkit.mjs';
import { onPath } from '../../skills/auth-core-setup/scripts/install-hooks.mjs';

const INSTALLER = join(REPO, 'skills', 'auth-core-setup', 'scripts', 'install-hooks.mjs');
const STUB = join(REPO, 'tests', 'skills-hooks', 'support', 'docker-stub.mjs');
const SKILL_VERSION = /^\s*auth-core-version:\s*"?([^"\s]+)"?\s*$/m.exec(readFileSync(join(REPO, 'skills', 'auth-core-setup', 'SKILL.md'), 'utf8'))[1];
const HOOK_FILES = readdirSync(HOOKS_SOURCE).filter((n) => n.endsWith('.mjs')).sort();

/** A folder with a claude that prints "<version> (Claude Code)", or one that never answers. */
function stubClaude(answer, folderName = 'auth-core-claude-') {
  const folder = mkdtempSync(join(tmpdir(), folderName));
  if (process.platform === 'win32') {
    const body = answer === 'hang' ? '@"%SystemRoot%\\System32\\ping.exe" -n 30 127.0.0.1 >nul\r\n' : `@echo ${answer} (Claude Code)\r\n`;
    writeFileSync(join(folder, 'claude.cmd'), body);
  } else {
    writeFileSync(join(folder, 'claude'), answer === 'hang' ? '#!/bin/sh\nexec sleep 30\n' : `#!/bin/sh\necho "${answer} (Claude Code)"\n`, { mode: 0o755 });
  }
  return folder;
}

/** PATH = the stub claude, node and git only, so a claude.exe elsewhere on the machine is never found first. */
function env({ claude = '2.1.259', claudeFolder, docker = { exit: 0, stdout: 'sha256:1\n' } } = {}) {
  const git = spawnSync(process.platform === 'win32' ? 'where' : 'which', ['git'], { encoding: 'utf8' }).stdout.split(/\r?\n/)[0].trim();
  const copy = { ...process.env };
  for (const key of Object.keys(copy)) if (key.toUpperCase() === 'PATH') delete copy[key];
  copy.PATH = [stubClaude(claude, claudeFolder), dirname(process.execPath), dirname(git)].join(delimiter);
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
  assert.equal(pre[0].matcher, 'Write|Edit|MultiEdit|NotebookEdit');
});

test('a configuration that is not JSON is left alone, exit 1, and the other tools are installed', async () => {
  const p = await makeProject();
  p.write('.cursor/hooks.json', '{ "version": 1, ');
  const result = await install(p);
  assert.equal(result.code, 1);
  assert.equal(readFileSync(p.path('.cursor/hooks.json'), 'utf8'), '{ "version": 1, ');
  assert.ok(lines(result).some((line) => line.startsWith('cursor: .cursor/hooks.json is not valid JSON; left alone')));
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
    if (folder === '.auth-core') assert.equal(lines(result).at(-1), 'hooks self-test: skipped (a refused .auth-core path)');
  }
});

test('a link planted at <file>.auth-core-tmp is never written through, for every kind of file the installer writes (S1)', { skip: process.platform === 'win32' }, async () => {
  const kinds = ['.auth-core/hooks/secret-guard.mjs', '.auth-core/kit.json', '.claude/settings.json', '.codex/hooks.json',
    '.github/hooks/auth-core.json', '.cursor/hooks.json', 'AGENTS.md', 'CLAUDE.md'];
  const p = await makeProject();
  const outside = mkdtempSync(join(tmpdir(), 'auth-core-out-'));
  const victims = kinds.map((rel, i) => {
    const victim = join(outside, `victim-${i}.txt`);
    writeFileSync(victim, 'untouched\n');
    mkdirSync(dirname(p.path(rel)), { recursive: true });
    symlinkSync(victim, `${p.path(rel)}.auth-core-tmp`, 'file');
    return victim;
  });
  const result = await install(p);
  assert.equal(result.code, 0, result.stderr);
  for (const victim of victims) assert.equal(readFileSync(victim, 'utf8'), 'untouched\n', victim);
  for (const rel of kinds) {
    assert.ok(lstatSync(p.path(rel)).isFile(), rel);
    assert.ok(!lstatSync(p.path(rel)).isSymbolicLink(), rel);
    assert.ok(!existsSync(`${p.path(rel)}.auth-core-tmp`), rel);
  }
});

test('disableAllHooks: true in a project Claude settings is reported and exits 1; false is not (S8)', async () => {
  for (const file of ['.claude/settings.json', '.claude/settings.local.json']) {
    const p = await makeProject();
    p.write(file, JSON.stringify({ disableAllHooks: true }, null, 2) + '\n');
    const result = await install(p);
    assert.equal(result.code, 1, file);
    assert.ok(lines(result).includes(`claude: hooks are turned off by disableAllHooks in ${file}; the guard does not run`), result.stdout);
    assert.ok(!lines(result).some((l) => l.startsWith('claude: nothing to do')), result.stdout);
  }
  const p = await makeProject();
  p.write('.claude/settings.json', JSON.stringify({ disableAllHooks: false }, null, 2) + '\n');
  assert.equal((await install(p)).code, 0);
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
  e.PATH = ['.', '', 'bin', e.PATH].join(delimiter);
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

// ---- Fix round 1 (T6-I1, T6-M1 to T6-M8) ----

const CLAUDE_NAMES = process.platform === 'win32' ? ['claude.exe', 'claude.cmd'] : ['claude'];
const plant = (folder) => writeFileSync(join(folder, process.platform === 'win32' ? 'claude.cmd' : 'claude'), process.platform === 'win32' ? '@echo planted\r\n' : '#!/bin/sh\necho planted\n', { mode: 0o755 });

test('onPath: only absolute PATH folders count; a relative or empty entry never finds the planted claude (T6-I1)', () => {
  const planted = mkdtempSync(join(tmpdir(), 'auth-core-planted-'));
  mkdirSync(join(planted, 'bin'));
  plant(planted);
  plant(join(planted, 'bin'));
  const good = stubClaude('2.1.259');
  const savedPath = process.env.PATH;
  const savedCwd = process.cwd();
  try {
    process.chdir(planted);
    process.env.PATH = ['.', '', 'bin', good].join(delimiter);
    const found = onPath(CLAUDE_NAMES);
    assert.ok(found !== null && isAbsolute(found), String(found));
    assert.equal(dirname(found), good);
    process.env.PATH = ['.', '', 'bin'].join(delimiter);
    assert.equal(onPath(CLAUDE_NAMES), null);
  } finally {
    process.chdir(savedCwd);
    process.env.PATH = savedPath;
  }
});

test('onPath: on Windows a drive-relative PATH entry such as a rooted path without a drive is skipped (T6-M7)', { skip: process.platform !== 'win32' }, () => {
  const planted = mkdtempSync(join(tmpdir(), 'auth-core-planted-'));
  plant(planted);
  const driveRelative = planted.replace(/^[A-Za-z]:/, '');
  assert.ok(driveRelative.startsWith(String.fromCharCode(92)), driveRelative);
  const saved = process.env.PATH;
  try {
    process.env.PATH = driveRelative;
    assert.equal(onPath(CLAUDE_NAMES), null);
    process.env.PATH = planted;
    assert.equal(onPath(CLAUDE_NAMES), join(planted, 'claude.cmd'));
  } finally {
    process.env.PATH = saved;
  }
});

test('writes leave no temporary file behind, also when a configuration is merged (T6-M1)', async () => {
  const p = await makeProject();
  p.write('.claude/settings.json', '{ "permissions": {} }\n');
  await install(p);
  const leftovers = [];
  const walk = (folder) => {
    for (const entry of readdirSync(folder, { withFileTypes: true })) {
      if (entry.name === '.git') continue;
      if (entry.name.endsWith('.auth-core-tmp')) leftovers.push(entry.name);
      if (entry.isDirectory()) walk(join(folder, entry.name));
    }
  };
  walk(p.root);
  assert.deepEqual(leftovers, []);
});

test('a configuration, AGENTS.md or CLAUDE.md that cannot be read is skipped with a line, exit 1, nothing else lost (T6-M2)', async () => {
  const config = await makeProject();
  mkdirSync(config.path('.cursor/hooks.json'), { recursive: true });
  const a = await install(config);
  assert.equal(a.code, 1);
  assert.ok(lines(a).some((line) => line.startsWith('cursor: .cursor/hooks.json cannot be read; left alone')), a.stdout);
  assert.ok(existsSync(config.path('.codex/hooks.json')));
  const agents = await makeProject();
  mkdirSync(agents.path('AGENTS.md'));
  const b = await install(agents);
  assert.equal(b.code, 1);
  assert.ok(lines(b).includes('skipped AGENTS.md: it cannot be read; fix the file and run the setup again'), b.stdout);
  const claudeMd = await makeProject();
  mkdirSync(claudeMd.path('CLAUDE.md'));
  const c = await install(claudeMd);
  assert.equal(c.code, 1);
  assert.ok(lines(c).includes('skipped CLAUDE.md: it cannot be read; fix the file and run the setup again'), c.stdout);
  assert.ok(existsSync(claudeMd.path('AGENTS.md')));
});

test('a hooks.<event> that is not an array leaves the configuration alone (T6-M8)', async () => {
  const p = await makeProject();
  const text = JSON.stringify({ hooks: { PreToolUse: 'x' } });
  p.write('.claude/settings.json', text);
  const result = await install(p);
  assert.equal(result.code, 1);
  assert.equal(readFileSync(p.path('.claude/settings.json'), 'utf8'), text);
  assert.ok(lines(result).some((line) => line.startsWith('claude: .claude/settings.json has a hooks entry of another shape; left alone')), result.stdout);
});

test('claude in a folder with a space, or with % or ! in its name, on Windows (T6-M8)', async () => {
  for (const [name, runs] of [['auth core claude ', true], ['auth-core-claude-%!-', process.platform !== 'win32']]) {
    const p = await makeProject();
    const result = await install(p, [], { claude: '2.1.295', claudeFolder: name });
    const settings = json(p, '.claude/settings.json');
    assert.equal(settings.hooks.PreToolUse[0].hooks[0].onFailure, runs ? 'block' : undefined, name);
    assert.ok(lines(result).includes(runs ? 'claude: nothing to do (Claude Code 2.1.295)'
      : 'claude: Claude Code unknown lets a write through when the guard cannot start (no node, a timeout); update to 2.1.295 or later and run the setup again'), `${name}: ${result.stdout}`);
  }
});

test('the self-test line says it was skipped when a .auth-core path was refused (T6-M3)', async () => {
  const p = await makeProject();
  linkOut(mkdtempSync(join(tmpdir(), 'auth-core-out-')), p.path('.auth-core'));
  const result = await install(p);
  assert.equal(lines(result).at(-1), 'hooks self-test: skipped (a refused .auth-core path)');
});

test('an entry that holds the user\'s own hook next to ours keeps the user\'s hook and gets ours once (T6-M4)', async () => {
  const p = await makeProject();
  const mine = { type: 'command', command: 'echo mine' };
  const old = { type: 'command', command: 'node .auth-core/hooks/secret-guard.mjs --tool claude --old' };
  p.write('.claude/settings.json', JSON.stringify({ hooks: { PreToolUse: [{ matcher: 'Write', hooks: [old, mine] }] } }, null, 2) + '\n');
  await install(p);
  const pre = json(p, '.claude/settings.json').hooks.PreToolUse;
  assert.deepEqual(pre[0], { matcher: 'Write', hooks: [mine] });
  assert.equal(pre.filter((e) => JSON.stringify(e).includes('secret-guard.mjs')).length, 1);
  const again = await install(p);
  assert.ok(!lines(again).some((line) => /^(created|changed) /.test(line)), again.stdout);
});

test('an older entry written with backslashes is recognised and replaced, not added twice (T6-M4)', async () => {
  const p = await makeProject();
  const bs = String.fromCharCode(92);
  const old = { matcher: 'Write', hooks: [{ type: 'command', command: ['node .auth-core', 'hooks', 'secret-guard.mjs --tool claude'].join(bs) }] };
  p.write('.claude/settings.json', JSON.stringify({ hooks: { PreToolUse: [old] } }, null, 2) + '\n');
  await install(p);
  const pre = json(p, '.claude/settings.json').hooks.PreToolUse;
  assert.equal(pre.length, 1);
  assert.equal(pre[0].matcher, 'Write|Edit|MultiEdit|NotebookEdit');
});

test('AGENTS.md names the manifest given in this run, not the oldest one in kit.json (T6-M5)', async () => {
  const p = await makeProject();
  await install(p);
  await install(p, ['--manifest', 'other.yaml']);
  const text = readFileSync(p.path('AGENTS.md'), 'utf8');
  assert.match(text, /Its manifest is `auth\.yaml`\./);
  const only = await runNode(INSTALLER, ['--project', p.root, '--server-version', '0.7.0', '--manifest', 'other.yaml'], { env: env(), cwd: p.root });
  assert.equal(only.code, 0, only.stderr);
  assert.match(readFileSync(p.path('AGENTS.md'), 'utf8'), /Its manifest is `other\.yaml`\./);
  assert.deepEqual(json(p, '.auth-core/kit.json').manifests, ['auth.yaml', 'other.yaml']);
});

test('--manifest: a leading - or a trailing / is refused; ./ is stripped and // collapsed (T6-M6)', async () => {
  for (const manifest of ['-x.yaml', 'dir/', './-x.yaml']) {
    const p = await makeProject();
    const result = await runNode(INSTALLER, ['--project', p.root, '--server-version', '0.7.0', '--manifest', manifest], { env: env(), cwd: p.root });
    assert.equal(result.code, 2, manifest);
    assert.match(result.stderr, /must not start with '-' or end with '\/'/, manifest);
    assert.ok(!existsSync(p.path('.auth-core')), manifest);
  }
  const p = await makeProject();
  const result = await runNode(INSTALLER, ['--project', p.root, '--server-version', '0.7.0', '--manifest', './auth.yaml', '--manifest', 'auth.yaml', '--manifest', 'a//b.yaml'], { env: env(), cwd: p.root });
  assert.equal(result.code, 0, result.stderr);
  assert.deepEqual(json(p, '.auth-core/kit.json').manifests, ['auth.yaml', 'a/b.yaml']);
});

// ---- Fix round 2 (T6-R1) ----

test('the installer runs when started through a symlinked or junctioned skill folder (T6-R1)', async () => {
  const holder = mkdtempSync(join(tmpdir(), 'auth-core-skilllink-'));
  const link = join(holder, 'auth-core-setup');
  try {
    symlinkSync(join(REPO, 'skills', 'auth-core-setup'), link, 'junction');
    const p = await makeProject();
    const result = await runNode(join(link, 'scripts', 'install-hooks.mjs'), ['--project', p.root, '--server-version', '0.7.0', '--manifest', 'auth.yaml'], { env: env(), cwd: p.root });
    assert.equal(result.code, 0, result.stderr);
    for (const rel of ['.auth-core/kit.json', '.claude/settings.json', '.codex/hooks.json', 'AGENTS.md']) assert.ok(existsSync(p.path(rel)), rel);
    assert.ok(lines(result).at(-1).startsWith('hooks self-test: ok'), result.stdout);
  } finally {
    // The link goes first and without recursion, so the skill folder behind it is never touched.
    rmSync(link, { force: true });
    rmSync(holder, { recursive: true, force: true });
  }
});

test('--keep-image keeps a valid image of kit.json; without it, or with no valid image, the image follows the server version', async () => {
  const p = await makeProject();
  await install(p);
  const kit = json(p, '.auth-core/kit.json');
  p.write('.auth-core/kit.json', JSON.stringify({ ...kit, image: 'auth-core:dev' }, null, 2) + '\n');
  const kept = await install(p, ['--keep-image'], { docker: { exit: 1, stderr: 'Error: No such image: auth-core:dev\n' } });
  assert.equal(kept.code, 0, kept.stderr);
  assert.equal(json(p, '.auth-core/kit.json').image, 'auth-core:dev');
  assert.ok(!lines(kept).includes('changed .auth-core/kit.json'), kept.stdout);
  assert.ok(lines(kept).includes('image auth-core:dev is not on this machine; build or pull auth-core:dev yourself'), kept.stdout);
  const dropped = await install(p);
  assert.ok(lines(dropped).includes('changed .auth-core/kit.json'), dropped.stdout);
  assert.equal(json(p, '.auth-core/kit.json').image, 'ghcr.io/mckcieply/auth-core:0.7.0');
  for (const image of ['--privileged', 'a b', 42]) {
    p.write('.auth-core/kit.json', JSON.stringify({ ...kit, image }, null, 2) + '\n');
    const refused = await install(p, ['--keep-image']);
    assert.equal(refused.code, 0, refused.stderr);
    assert.equal(json(p, '.auth-core/kit.json').image, 'ghcr.io/mckcieply/auth-core:0.7.0', String(image));
    assert.ok(lines(refused).includes('skipped --keep-image: .auth-core/kit.json names no valid image; wrote ghcr.io/mckcieply/auth-core:0.7.0'),
      refused.stdout);
    assert.ok(!refused.stdout.includes('privileged'), 'the old value is never printed');
  }
  for (const text of ['{ not json', '']) {
    p.write('.auth-core/kit.json', text);
    const unreadable = await install(p, ['--keep-image']);
    assert.equal(unreadable.code, 0, unreadable.stderr);
    assert.ok(lines(unreadable).includes('skipped --keep-image: .auth-core/kit.json could not be read; wrote ghcr.io/mckcieply/auth-core:0.7.0'),
      unreadable.stdout);
  }
});

test('--keep-image takes no value', async () => {
  const p = await makeProject();
  const result = await runNode(INSTALLER, ['--project', p.root, '--server-version', '0.7.0', '--keep-image', 'yes'], { env: env(), cwd: p.root });
  assert.equal(result.code, 2);
  assert.match(result.stderr, /unknown argument yes/);
  assert.ok(!existsSync(p.path('.auth-core')));
});
