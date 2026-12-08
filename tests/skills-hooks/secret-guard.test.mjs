// The secret guard as a process: JSON on standard input, a temporary git project (whose folder name holds a space), the
// answers of each tool. The detectors themselves are pinned by secrets.test.mjs.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { chmodSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';
import { REPO, installHooks, linkOut, makeProject, pathWith, runNode, secretShaped } from './support/testkit.mjs';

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
  // An untouched line sits between the edits: the line after both edits (5) differs from the line the fallback would give (4).
  p.write('settings.ini', 'a=1\nmid=0\nSMTP_PASSWORD=\n');
  p.track('settings.ini');
  const message = denial(await guard(p, {
    cwd: p.root, tool_name: 'MultiEdit',
    tool_input: { file_path: p.path('settings.ini'), edits: [
      { old_string: 'a=1', new_string: 'a=1\nb=2\nc=3' },
      { old_string: 'SMTP_PASSWORD=', new_string: `SMTP_PASSWORD=${secretShaped('password')}` },
    ] },
  }));
  assert.match(message, /assigned secret at line 5 \(SMTP_PASSWORD\)/);
});

test('a MultiEdit that adds the value first and two lines above it second moves the line mark', async () => {
  const p = await project();
  p.write('settings.ini', 'a=1\nmid=0\nSMTP_PASSWORD=\n');
  p.track('settings.ini');
  const message = denial(await guard(p, {
    cwd: p.root, tool_name: 'MultiEdit',
    tool_input: { file_path: p.path('settings.ini'), edits: [
      { old_string: 'SMTP_PASSWORD=', new_string: `SMTP_PASSWORD=${secretShaped('password')}` },
      { old_string: 'a=1', new_string: 'a=1\nb=2\nc=3' },
    ] },
  }));
  assert.match(message, /assigned secret at line 5 \(SMTP_PASSWORD\)/);
});

test('a replace_all of 40 000 one-character hits is answered within 5 seconds (linear time)', async () => {
  const p = await project();
  p.write('settings.ini', 'a'.repeat(40_000) + '\nSMTP_PASSWORD=\n');
  p.track('settings.ini');
  const result = await guard(p, {
    cwd: p.root, tool_name: 'Edit',
    tool_input: { file_path: p.path('settings.ini'), old_string: 'a', new_string: 'b', replace_all: true },
  });
  assert.ok(result.ms < 5000, `took ${result.ms} ms`);
  allowed(result);
  const after = await guard(p, {
    cwd: p.root, tool_name: 'Edit',
    tool_input: { file_path: p.path('settings.ini'), old_string: 'SMTP_PASSWORD=', new_string: `SMTP_PASSWORD=${secretShaped('password')}` },
  });
  assert.match(denial(after), /assigned secret at line 2/);
});

test('an Edit of a path that is a folder is refused, not read', async () => {
  const p = await project();
  mkdirSync(p.path('folder.ini'));
  const result = await guard(p, {
    cwd: p.root, tool_name: 'Edit',
    tool_input: { file_path: p.path('folder.ini'), old_string: 'a', new_string: 'b' },
  });
  assert.equal(result.code, 2);
  assert.match(result.stderr, /could not run \(failed, NotRegularFile\)/);
});

test('a force-added file that an ignore rule matches is still checked', async () => {
  const p = await project();
  p.write('.env', 'X=1\n');
  p.git('add', '-f', '--', '.env');
  denial(await guard(p, write(p, '.env', `APP_SECRET=${secretShaped('password')}\n`)));
});

test('a .git that git cannot use refuses; a folder without any .git passes (T3-I2)', async () => {
  const value = secretShaped('password');
  const broken = await makeProject({ git: false });
  installHooks(broken);
  mkdirSync(broken.path('.git'));
  const own = await guard(broken, write(broken, 'a.ini', `A_PASSWORD=${value}\n`));
  assert.equal(own.code, 2);
  assert.match(own.stderr, /could not run \(failed, GitError\)/);
  // The unusable .git is in a folder above the project.
  const inner = await makeProject({ parent: broken.root });
  installHooks(inner);
  const above = await guard(inner, write(inner, 'a.ini', `A_PASSWORD=${value}\n`));
  assert.equal(above.code, 2);
  assert.match(above.stderr, /GitError/);
});

test('a git killed by a signal refuses (T3-I2)', { skip: process.platform === 'win32' }, async () => {
  const p = await project();
  const folder = mkdtempSync(join(tmpdir(), 'auth-core-killed-git-'));
  writeFileSync(join(folder, 'git'), '#!/bin/sh\nkill -9 $$\n');
  chmodSync(join(folder, 'git'), 0o755);
  const result = await guard(p, write(p, 'a.ini', `A_PASSWORD=${secretShaped('password')}\n`), { env: pathWith(folder) });
  assert.equal(result.code, 2);
  assert.match(result.stderr, /GitError/);
});

test('a name with a trailing dot or space is judged as the file Windows writes (T3-M9)', { skip: process.platform !== 'win32' }, async () => {
  const p = await project();
  const value = secretShaped('password');
  for (const name of ['settings.ini.', 'settings.ini ']) {
    const message = denial(await guard(p, { cwd: p.root, tool_name: 'Write', tool_input: { file_path: p.path('settings.ini') + name.slice('settings.ini'.length), content: `SMTP_PASSWORD=${value}\n` } }));
    assert.match(message, /^Auth-Core secret guard: not written\. settings\.ini is tracked/);
  }
});

test('a patch that adds secrets to seven files names five of them and "and 2 more files"', async () => {
  const p = await project();
  const line = `A_PASSWORD=${secretShaped('password')}\n`;
  const body = Array.from({ length: 7 }, (_, i) => `*** Add File: f${i}.ini\n+${line}`).join('');
  const result = await guard(p, { cwd: p.root, tool_name: 'apply_patch', tool_input: { command: `*** Begin Patch\n${body}*** End Patch\n` } }, { tool: 'codex' });
  const message = denial(result);
  assert.equal(message.split('\n').filter((l) => l.includes(' is tracked by git')).length, 5);
  assert.match(message, /\nand 2 more files$/);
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
  // The project folder sits in a folder named tests: its absolute path holds a test segment, its project-relative path does not.
  const outer = await makeProject();
  mkdirSync(outer.path('tests'));
  const p = await makeProject({ parent: outer.path('tests') });
  installHooks(p);
  const value = secretShaped('password');
  const line = `password = "${value}"\n`;
  const message = denial(await guard(p, write(p, 'src/app.py', line)));
  assert.match(message, /^Auth-Core secret guard: not written\. src\/app\.py is tracked/);
  // The raw path holds a test segment, the real path does not.
  const climbing = p.path('tests').replaceAll('\\', '/') + '/../src/app.py';
  denial(await guard(p, { cwd: p.root, tool_name: 'Write', tool_input: { file_path: climbing, content: line } }));
  const viaCwd = { cwd: p.path('tests'), tool_name: 'Write', tool_input: { file_path: '../src/app.py', content: line } };
  assert.match(denial(await guard(p, viaCwd)), /src\/app\.py is tracked/);
  // The test-file rule still reads the relative path: a file under tests/ of the project is let through.
  allowed(await guard(p, write(p, 'tests/test_login.py', line)));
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
  // Without the variable, and with it empty, no file appears in the project or the folder the guard runs in.
  const listing = () => readdirSync(p.root, { recursive: true }).filter((name) => !String(name).startsWith('.git')).sort();
  const before = listing();
  for (const unset of [true, false]) {
    const env2 = { ...process.env, AUTH_CORE_HOOK_TRACE: '' };
    if (unset) delete env2.AUTH_CORE_HOOK_TRACE;
    await guard(p, write(p, 'settings.ini', `SMTP_PASSWORD=${value}\n`), { env: env2 });
    assert.deepEqual(listing(), before);
  }
});

test('a name that starts with a colon is not read as pathspec magic (T3-M10)', async () => {
  const p = await project();
  const { isIgnored } = await import(pathToFileURL(p.path('.auth-core/hooks/project.mjs')).href);
  assert.equal(await isIgnored(p.root, '.env'), true);
  assert.equal(await isIgnored(p.root, ':(top).env'), false);
});

test('apply_patch is read like Codex reads it: indented headers, End of File, and lines the grammar does not allow (S3)', async () => {
  const p = await project();
  const secret = `A_PASSWORD=${secretShaped('password')}`;
  const patch = (body) => ({ cwd: p.root, tool_name: 'apply_patch', tool_input: { command: `*** Begin Patch\n${body}*** End Patch\n` } });
  const run = (body) => guard(p, patch(body), { tool: 'codex' });
  // (a) an indented header starts a new file: the secret under it is checked against b.ini, not the ignored first file.
  p.write('.gitignore', '.env\n');
  const indented = denial(await run(`*** Add File: .env\n+X=1\n  *** Add File: b.ini\n+${secret}\n`));
  assert.match(indented, /b\.ini is tracked/);
  // (b) a chunk after "*** End of File" still belongs to the same Update File.
  const afterEnd = denial(await run(`*** Update File: a.ini\n@@\n-x\n+y\n*** End of File\n@@\n-z\n+${secret}\n`));
  assert.match(afterEnd, /a\.ini is tracked/);
  // (c) a line the grammar does not allow is refused, never guessed.
  for (const body of [`*** Add File: a.ini\n+x=1\nhello\n+${secret}\n`, `*** Add File: a.ini\n+x=1\n*** Frobnicate: a\n+${secret}\n`,
    `*** Update File: a.ini\n?odd\n+${secret}\n`, '*** Add File: .env\n+X=1\n*** End Patch\n+later\n*** Add File: a.ini\n']) {
    assert.match(denial(await run(body)), /^Auth-Core secret guard: not written\. The patch holds /, JSON.stringify(body));
  }
  // harmless, well-formed patches still pass: context, deletions, End of File, a Delete File, a blank line in an Update File.
  allowed(await run('*** Add File: n.txt\n+hello\n+changeme\n*** Update File: m.txt\n@@ a\n ctx\n-old\n+new\n\n*** End of File\n*** Delete File: o.txt\n'));
  allowed(await run(`*** Add File: .env\n+${secret}\n`));
});

test('Claude NotebookEdit: the new cell source is checked against the notebook (S5)', async () => {
  const p = await project();
  p.write('analysis.ipynb', '{}\n');
  p.track('analysis.ipynb');
  const edit = (source) => ({ hook_event_name: 'PreToolUse', cwd: p.root, tool_name: 'NotebookEdit',
    tool_input: { notebook_path: p.path('analysis.ipynb'), new_source: source, cell_id: 'c1', edit_mode: 'replace' } });
  const value = secretShaped('apiKey');
  assert.match(denial(await guard(p, edit(`token = "${value}"`))), /analysis\.ipynb is tracked/);
  allowed(await guard(p, edit('print("hello")')));
  allowed(await guard(p, edit('token = "changeme"')));
});

test('a name with an NTFS stream suffix is refused, whatever the text (S7)', { skip: process.platform !== 'win32' }, async () => {
  const p = await project();
  p.write('settings.ini', '[a]\n');
  p.track('settings.ini');
  for (const name of ['settings.ini::$DATA', 'settings.ini:stream', '.env::$DATA']) {
    const message = denial(await guard(p, write(p, name, 'hello\n')));
    assert.match(message, /^Auth-Core secret guard: not written\. .* names an NTFS stream/, name);
  }
  allowed(await guard(p, write(p, 'notes.txt', 'hello\n')));
});

test('inside an Update File an indented header is a context line, as Codex reads it (R1)', async () => {
  const p = await project();
  p.write('.gitignore', '.env\n');
  const secret = `A_PASSWORD=${secretShaped('password')}`;
  const run = (body) => guard(p, { cwd: p.root, tool_name: 'apply_patch', tool_input: { command: `*** Begin Patch\n${body}*** End Patch\n` } }, { tool: 'codex' });
  for (const marker of [' *** Add File: .env', ' *** Update File: .env', ' *** Move to: .env', ' *** Delete File: x']) {
    const message = denial(await run(`*** Update File: a.ini\n@@\n ctx\n${marker}\n+${secret}\n`));
    assert.match(message, /a\.ini is tracked/, marker);
  }
  allowed(await run('*** Update File: m.txt\n@@\n ctx\n *** Add File: .env\n+hello\n'));
});

test('a Copilot input past the list or depth limit that holds a write is refused, not let through (R3)', async () => {
  const p = await project();
  const body = `A_PASSWORD=${secretShaped('password')}
`;
  const run = (input) => guard(p, { cwd: p.root, tool_name: 'multi_edit', tool_input: input }, { tool: 'copilot' });
  const edit = (n) => ({ filePath: p.path('a.ini'), newString: n === 100 ? body : 'x' });
  const longList = Array.from({ length: 101 }, (_, i) => edit(i === 100 ? 100 : 0));
  const deep = { a: { b: { c: { d: edit(100) } } } };
  for (const input of [{ replacements: longList }, deep]) {
    const result = await run(input);
    assert.equal(result.code, 2);
    assert.match(result.stderr, /^Auth-Core secret guard: not written. The input holds (?:a list of more than 100 entries|a write nested deeper than the guard reads), .*Write the files one at a time.$/m);
    assert.ok(!result.stderr.includes('patch'), result.stderr);
  }
  allowed(await run({ replacements: Array.from({ length: 101 }, () => ({ note: 'x' })) }));
  allowed(await run({ a: { b: { c: { d: { note: 'x' } } } } }));
});

test('a patch line with no current file is refused (R4)', async () => {
  const p = await project();
  const run = (body) => guard(p, { cwd: p.root, tool_name: 'apply_patch', tool_input: { command: `*** Begin Patch\n${body}*** End Patch\n` } }, { tool: 'codex' });
  for (const body of ['+orphan\n*** Add File: n.txt\n+hello\n', '*** Delete File: o.txt\n+orphan\n']) {
    assert.match(denial(await run(body)), /^Auth-Core secret guard: not written\. The patch holds a line outside any file/, JSON.stringify(body));
  }
  allowed(await run('\n*** Add File: n.txt\n+hello\n*** Delete File: o.txt\n\n'));
});
