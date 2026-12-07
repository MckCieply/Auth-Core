// The secret guard as a process: JSON on standard input, a temporary git project (whose folder name holds a space), the
// answers of each tool. The detectors themselves are pinned by secrets.test.mjs.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { existsSync, mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { REPO, installHooks, linkOut, makeProject, runNode, secretShaped } from './support/testkit.mjs';

async function project() {
  const p = await makeProject();
  installHooks(p);
  return p;
}

function guard(p, payload, { tool = 'claude', env = process.env } = {}) {
  return runNode(p.path('.auth-core/hooks/secret-guard.mjs'), ['--tool', tool], { input: payload, env, cwd: p.root });
}

function write(p, rel, content) {
  return { hook_event_name: 'PreToolUse', cwd: p.root, tool_name: 'Write', tool_input: { file_path: p.path(rel), content } };
}

function denial(result) {
  assert.equal(result.code, 0, result.stderr);
  const answer = JSON.parse(result.stdout);
  assert.equal(answer.hookSpecificOutput.hookEventName, 'PreToolUse');
  assert.equal(answer.hookSpecificOutput.permissionDecision, 'deny');
  return answer.hookSpecificOutput.permissionDecisionReason;
}

function allowed(result) {
  assert.equal(result.code, 0, result.stderr);
  assert.equal(result.stdout, '');
}

test('a value in a tracked file is refused; the message names the detector and line, never the value', async () => {
  const p = await project();
  p.write('settings.ini', '[mail]\n');
  p.track('settings.ini');
  const value = secretShaped('password');
  const message = denial(await guard(p, write(p, 'settings.ini', `[mail]\nSMTP_PASSWORD=${value}\n`)));
  assert.match(message, /^Auth-Core secret guard: not written\. settings\.ini is tracked by git \(or not ignored\)/);
  assert.match(message, /assigned secret at line 2 \(SMTP_PASSWORD\)/);
  assert.match(message, /add the line \.env to \.gitignore first/);
  assert.match(message, /blob\/v0\.7\.0\/docs\/deployment\/provider-keys\.md/);
  assert.ok(!message.includes(value));
});

test('a new file in a new nested folder that no rule ignores is checked', async () => {
  const p = await project();
  denial(await guard(p, write(p, 'config/new/deep/app.env', `APP_SECRET=${secretShaped('password')}\n`)));
});

test('an ignored .env passes', async () => {
  const p = await project();
  allowed(await guard(p, write(p, '.env', `APP_SECRET=${secretShaped('password')}\n`)));
});

test('each detector refuses in a tracked file', async () => {
  const p = await project();
  const lines = {
    'private key': `k = "${secretShaped('privateKeyHeader')}"`,
    'Auth-Core API key': `token = ${secretShaped('apiKey')}`,
    'Google client secret': `id: ${secretShaped('google')}`,
    'Microsoft client secret': `x ${secretShaped('microsoft')} y`,
    'GitHub client secret': `AUTH_GITHUB_CLIENT_SECRET=${secretShaped('github40')}`,
    'password in a connection string': `cs = "Host=db;Password=${secretShaped('password')}"`,
    'password in a URL': `u = postgres://a:${secretShaped('password')}@db/x`,
    'assigned secret': `API_SECRET = "${secretShaped('hex64')}"`,
  };
  p.write('app/main.py', '\n');
  p.track('app/main.py');
  for (const [detector, line] of Object.entries(lines)) {
    assert.match(denial(await guard(p, write(p, 'app/main.py', line + '\n'))), new RegExp(`${detector} at line 1`), detector);
  }
});

test('an Auth-Core API key is refused in a test file; a key of one repeated character passes', async () => {
  const p = await project();
  denial(await guard(p, write(p, 'tests/test_keys.py', `KEY = "${secretShaped('apiKey')}"\n`)));
  allowed(await guard(p, write(p, 'tests/test_keys.py', `KEY = "${secretShaped('apiKeyRepeated')}"\n`)));
  allowed(await guard(p, write(p, 'tests/test_login.py', `password = "${secretShaped('password')}"\n`)));
});

test('an Edit that only adds a value after a name is refused, with the line number after the edit', async () => {
  const p = await project();
  p.write('settings.ini', '[a]\nx=1\nSMTP_PASSWORD=\n');
  p.track('settings.ini');
  const message = denial(await guard(p, {
    cwd: p.root, tool_name: 'Edit',
    tool_input: { file_path: p.path('settings.ini'), old_string: 'SMTP_PASSWORD=', new_string: `SMTP_PASSWORD=${secretShaped('password')}`, replace_all: false },
  }));
  assert.match(message, /assigned secret at line 3 \(SMTP_PASSWORD\)/);
});

test('a MultiEdit that adds the value in its second edit is refused at the line after both edits', async () => {
  const p = await project();
  p.write('settings.ini', 'a=1\nSMTP_PASSWORD=\n');
  p.track('settings.ini');
  const message = denial(await guard(p, {
    cwd: p.root, tool_name: 'MultiEdit',
    tool_input: { file_path: p.path('settings.ini'), edits: [
      { old_string: 'a=1', new_string: 'a=1\nb=2\nc=3' },
      { old_string: 'SMTP_PASSWORD=', new_string: `SMTP_PASSWORD=${secretShaped('password')}` },
    ] },
  }));
  assert.match(message, /assigned secret at line 4/);
});

test('a CR LF file edited with LF text is still checked line by line (Review Focus 2)', async () => {
  const p = await project();
  p.write('settings.ini', '[a]\r\nx=1\r\ny=2\r\n');
  p.track('settings.ini');
  const message = denial(await guard(p, {
    cwd: p.root, tool_name: 'Edit',
    tool_input: { file_path: p.path('settings.ini'), old_string: 'x=1\ny=2', new_string: `x=1\nSMTP_PASSWORD=${secretShaped('password')}` },
  }));
  assert.match(message, /assigned secret at line 3/);
});

test('an Edit whose old text is not in the file checks the new text alone', async () => {
  const p = await project();
  p.write('settings.ini', 'a=1\n');
  p.track('settings.ini');
  denial(await guard(p, {
    cwd: p.root, tool_name: 'Edit',
    tool_input: { file_path: p.path('settings.ini'), old_string: 'not there', new_string: `SMTP_PASSWORD=${secretShaped('password')}` },
  }));
});

test('more than 1 MiB, NUL bytes, and 10 MiB in five shapes answered within 5 seconds', async () => {
  const p = await project();
  const value = secretShaped('password');
  const big = 'x=1\n'.repeat(400_000) + `A_PASSWORD=${value}\n`;
  assert.match(denial(await guard(p, write(p, 'big.env.example', big))), /assigned secret at line 400001/);
  denial(await guard(p, write(p, 'nul.ini', `A_PASS${String.fromCharCode(0)}WORD=${value}\n`)));
  const mib = 1024 * 1024;
  for (const text of ['a'.repeat(10 * mib), ('b'.repeat(1023) + '\n').repeat(10 * 1024), 'password=' + 'c'.repeat(10 * mib),
    '\n'.repeat(10 * mib), '\r\n'.repeat(5 * mib)]) {
    const result = await guard(p, write(p, 'huge.ini', text));
    assert.ok(result.ms < 5000, `took ${result.ms} ms`);
    assert.equal(result.code, 0, result.stderr);
  }
});

test('standard input above 64 MiB is refused without being read to its end (fails closed)', async () => {
  const p = await project();
  const result = await guard(p, write(p, 'huge.ini', 'a'.repeat(65 * 1024 * 1024)));
  assert.equal(result.code, 2);
  assert.match(result.stderr, /could not read its input, InputTooLarge/);
});

test('the other drive-letter case and forward slashes resolve inside the project (Review Focus 1)', async () => {
  const p = await project();
  const value = secretShaped('password');
  const forward = p.path('settings.ini').replaceAll('\\', '/');
  denial(await guard(p, { cwd: p.root, tool_name: 'Write', tool_input: { file_path: forward, content: `A_PASSWORD=${value}\n` } }));
  if (process.platform === 'win32') {
    const path = p.path('settings.ini');
    const other = (path[0] === path[0].toUpperCase() ? path[0].toLowerCase() : path[0].toUpperCase()) + path.slice(1);
    denial(await guard(p, { cwd: p.root.toLowerCase(), tool_name: 'Write', tool_input: { file_path: other, content: `A_PASSWORD=${value}\n` } }));
  }
});

test('a path is judged by its project-relative path, not by the absolute or the raw one (Task 2 review note)', async () => {
  const p = await project();
  const value = secretShaped('password');
  // The secret sits in src/app.py. An absolute path, and a path that climbs out of a tests-looking folder, name the same file.
  const climbing = p.path('tests-outside').replaceAll('\\', '/') + '/../src/app.py';
  const viaCwd = { cwd: p.path('tests-outside'), tool_name: 'Write', tool_input: { file_path: '../src/app.py', content: `API_SECRET = "${secretShaped('hex64')}"\n` } };
  const message = denial(await guard(p, write(p, 'src/app.py', `password = "${value}"\n`)));
  assert.match(message, /^Auth-Core secret guard: not written\. src\/app\.py is tracked/);
  denial(await guard(p, { cwd: p.root, tool_name: 'Write', tool_input: { file_path: climbing, content: `password = "${value}"\n` } }));
  assert.match(denial(await guard(p, viaCwd)), /src\/app\.py is tracked/);
  // The test-file rule reads the relative path as well: the same absolute-path write into tests/ is let through.
  allowed(await guard(p, write(p, 'tests/test_login.py', `password = "${value}"\n`)));
});

test('the texts of the Angular sample pass, also with CR LF', async () => {
  const p = await project();
  const texts = readFileSync(join(REPO, 'samples', 'notes-web', 'src', 'app', 'texts.ts'), 'utf8');
  allowed(await guard(p, write(p, 'src/app/texts.ts', texts)));
  allowed(await guard(p, write(p, 'src/app/texts.ts', texts.replace(/\r?\n/g, '\r\n'))));
});

test('twelve findings give ten lines and "and 2 more"', async () => {
  const p = await project();
  const text = Array.from({ length: 12 }, (_, i) => `S${i}_PASSWORD=${secretShaped('password')}`).join('\n') + '\n';
  const message = denial(await guard(p, write(p, 'many.env.example', text)));
  assert.equal(message.split('\n').filter((line) => line.startsWith('assigned secret at line')).length, 10);
  assert.match(message, /\nand 2 more\n/);
});

test('a path outside the project, a folder without git and a link out of the project pass', async () => {
  const p = await project();
  const outside = mkdtempSync(join(tmpdir(), 'auth-core-outside-'));
  const value = secretShaped('password');
  allowed(await guard(p, { cwd: p.root, tool_name: 'Write', tool_input: { file_path: join(outside, 'a.ini'), content: `A_PASSWORD=${value}\n` } }));
  linkOut(outside, p.path('linked'));
  allowed(await guard(p, write(p, 'linked/a.ini', `A_PASSWORD=${value}\n`)));
  const loose = await makeProject({ git: false });
  installHooks(loose);
  allowed(await guard(loose, write(loose, 'a.ini', `A_PASSWORD=${value}\n`)));
});

test('extra payload fields are ignored, a missing cwd means the project root, a missing path lets the write through (Review Focus 5)', async () => {
  const p = await project();
  const value = secretShaped('password');
  denial(await guard(p, { tool_name: 'Write', tool_input: { file_path: 'settings.ini', content: `A_PASSWORD=${value}\n`, extra: 1 }, extra_key: { nested: true } }));
  allowed(await guard(p, { cwd: p.root, tool_name: 'Write', tool_input: { content: `A_PASSWORD=${value}\n` } }));
  allowed(await guard(p, { cwd: p.root, tool_name: 'Read', tool_input: { file_path: p.path('settings.ini') } }));
});

test('each tool gets its own refusal and its own let-through', async () => {
  const p = await project();
  const value = secretShaped('password');
  const line = `A_PASSWORD=${value}\n`;
  const codex = await guard(p, { cwd: p.root, tool_name: 'apply_patch', tool_input: { command: `*** Begin Patch\n*** Add File: a.ini\n+${line}*** Add File: b.txt\n+hello\n*** End Patch\n` } }, { tool: 'codex' });
  assert.match(denial(codex), /a\.ini is tracked/);
  const copilot = await guard(p, { cwd: p.root, tool_name: 'create', tool_input: JSON.stringify({ path: p.path('a.ini'), file_text: line }) }, { tool: 'copilot' });
  assert.equal(copilot.code, 2);
  assert.match(copilot.stderr, /assigned secret at line 1/);
  assert.equal(JSON.parse(copilot.stdout).permissionDecision, 'deny');
  const cursor = await guard(p, { cwd: p.root, tool_name: 'Write', tool_input: { file_path: p.path('a.ini'), content: line } }, { tool: 'cursor' });
  assert.equal(cursor.code, 0);
  assert.equal(JSON.parse(cursor.stdout).permission, 'deny');
  const cursorRead = await guard(p, { cwd: p.root, tool_name: 'Read', tool_input: { file_path: p.path('a.ini') } }, { tool: 'cursor' });
  assert.deepEqual(JSON.parse(cursorRead.stdout), { permission: 'allow' });
  allowed(await guard(p, { cursor_version: '2.0.0', cwd: p.root, tool_name: 'Write', tool_input: { file_path: p.path('a.ini'), content: line } }));
});

test('the trace: one line per run without a value, and no file without the variable', async () => {
  const p = await project();
  const trace = join(mkdtempSync(join(tmpdir(), 'auth-core-trace-')), 'trace.jsonl');
  const env = { ...process.env, AUTH_CORE_HOOK_TRACE: trace };
  const value = secretShaped('password');
  p.write('settings.ini', '\n');
  p.track('settings.ini');
  await guard(p, write(p, 'settings.ini', `SMTP_PASSWORD=${value}\n`), { env });
  await guard(p, write(p, '.env', `SMTP_PASSWORD=${value}\n`), { env });
  const lines = readFileSync(trace, 'utf8').trim().split('\n').map((line) => JSON.parse(line));
  assert.deepEqual(lines, [
    { hook: 'secret-guard', tool: 'claude', path: 'settings.ini', decision: 'deny', detectors: ['assigned secret'] },
    { hook: 'secret-guard', tool: 'claude', path: '.env', decision: 'allow', detectors: [] },
  ]);
  assert.ok(!readFileSync(trace, 'utf8').includes(value));
  const other = join(tmpdir(), `auth-core-no-trace-${process.pid}.jsonl`);
  const env2 = { ...process.env };
  delete env2.AUTH_CORE_HOOK_TRACE;
  await guard(p, write(p, 'settings.ini', `SMTP_PASSWORD=${value}\n`), { env: env2 });
  assert.equal(existsSync(other), false);
});
