// The report's scanner (spec 0014, criterion 27): the files git tracks and the untracked files git does not ignore are
// scanned with the guard's own detectors; an ignored file is never read; a file with a NUL byte in its first 8 KiB is scanned
// with the NULs removed; each finding is <path>:<line>: <detector>, never the value.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { chmodSync, mkdtempSync, readFileSync, rmSync, symlinkSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { pathToFileURL } from 'node:url';
import { join } from 'node:path';
import { REPO, makeProject, pathWithoutGit, runNode, secretShaped } from './support/testkit.mjs';

const SCRIPTS = join(REPO, 'skills', 'auth-core-security-report', 'scripts');
const SCANNER = join(SCRIPTS, 'scan-tracked.mjs');
const lines = (text) => text.split(/\r?\n/).filter((line) => line !== '');
const summary = (stderr) => lines(stderr).at(-1);

test("the scanner's detectors are byte for byte the hooks' file", () => {
  const hooks = readFileSync(join(REPO, 'skills', 'auth-core-setup', 'scripts', 'hooks', 'secrets.mjs'));
  assert.ok(readFileSync(join(SCRIPTS, 'secrets.mjs')).equals(hooks));
});

test('a tracked file and an untracked file git does not ignore are reported; an ignored file is not; no value is printed', async () => {
  const project = await makeProject(); // its .gitignore lists .env
  const key = secretShaped('apiKey');
  const password = secretShaped('password');
  const hex = secretShaped('hex64');
  project.write('app/main.py', `import os\nKEY = "${key}"\n`);
  project.track('app/main.py');
  project.commit();
  project.write('config/app settings.yaml', `name: app\nport: 8000\ndb_password: ${password}\n`);
  project.write('.env', `DB_PASSWORD=${password}\nAPI_SECRET=${hex}\n`);

  const run = await runNode(SCANNER, [], { cwd: project.root });

  assert.equal(run.code, 1, run.stderr);
  assert.deepEqual(lines(run.stdout).sort(), ['app/main.py:2: Auth-Core API key', 'config/app settings.yaml:3: assigned secret']);
  assert.equal(summary(run.stderr), 'scan-tracked: scanned 3, binary 0, skipped 0, findings 2');
  for (const value of [key, password, hex]) {
    assert.ok(!run.stdout.includes(value) && !run.stderr.includes(value), 'a value was printed');
  }
});

test('a clean project gives exit 0 and no finding', async () => {
  const project = await makeProject();
  project.write('app/main.py', 'print("hello")\n');
  const run = await runNode(SCANNER, [], { cwd: project.root });
  assert.equal(run.code, 0, run.stderr);
  assert.equal(run.stdout, '');
  assert.equal(summary(run.stderr), 'scan-tracked: scanned 2, binary 0, skipped 0, findings 0');
});

test('a file with a NUL byte in the first 8 KiB is scanned with the NULs removed, like one with a NUL after 8 KiB (S11)', async () => {
  const project = await makeProject();
  const key = secretShaped('apiKey');
  project.write('assets/blob.bin', Buffer.concat([Buffer.from([0x89, 0x00, 0x01]), Buffer.from(`\nk = "${key}"\n`)]));
  project.write('data/big.txt', Buffer.concat([Buffer.from('x'.repeat(9000)), Buffer.from([0x00]), Buffer.from(`\nk = "${key}"\n`)]));
  const run = await runNode(SCANNER, [], { cwd: project.root });
  assert.equal(run.code, 1, run.stderr);
  assert.deepEqual(lines(run.stdout).sort(), ['assets/blob.bin:2: Auth-Core API key', 'data/big.txt:2: Auth-Core API key']);
  assert.equal(summary(run.stderr), 'scan-tracked: scanned 3, binary 1, skipped 0, findings 2');
});

test('the test-file rules are the guard\'s: a password in a test passes, an API key in a test is reported', async () => {
  const project = await makeProject();
  project.write('tests/test_login.py', `password = "${secretShaped('password')}"\n`);
  project.write('tests/test_keys.py', `k = "${secretShaped('apiKey')}"\n`);
  const run = await runNode(SCANNER, [], { cwd: project.root });
  assert.deepEqual(lines(run.stdout), ['tests/test_keys.py:1: Auth-Core API key']);
});

test('a tracked file deleted from the folder is skipped, not an error', async () => {
  const project = await makeProject();
  project.write('app/old.py', 'x = 1\n');
  project.track('app/old.py');
  project.commit();
  rmSync(project.path('app/old.py'));
  const run = await runNode(SCANNER, [], { cwd: project.root });
  assert.equal(run.code, 0, run.stderr);
  assert.equal(summary(run.stderr), 'scan-tracked: scanned 1, binary 0, skipped 1, findings 0');
});

test('outside a git work tree, without git, and with an argument it scans nothing and exits 2', async () => {
  const plain = await makeProject({ git: false });
  plain.write('settings.ini', `A_PASSWORD=${secretShaped('password')}\n`);
  const outside = await runNode(SCANNER, [], { cwd: plain.root });
  assert.equal(outside.code, 2);
  assert.equal(outside.stdout, '');
  assert.equal(summary(outside.stderr), 'scan-tracked: not a git work tree; nothing was scanned');

  const project = await makeProject();
  const noGit = await runNode(SCANNER, [], { cwd: project.root, env: pathWithoutGit() });
  assert.equal(noGit.code, 2);
  assert.equal(summary(noGit.stderr), 'scan-tracked: git is not on the PATH; nothing was scanned');

  const withArgument = await runNode(SCANNER, ['.'], { cwd: project.root });
  assert.equal(withArgument.code, 2);
  assert.equal(summary(withArgument.stderr), "usage: node scan-tracked.mjs (run it from the project's root; it takes no argument)");
});

test('a file over 1 MiB and the files under node_modules are not read, tracked bin and obj files are (P3-6, S11)', async () => {
  const project = await makeProject();
  const key = secretShaped('apiKey');
  project.write('big.txt', 'x'.repeat(2 * 1024 * 1024) + `\nKEY = "${key}"\n`);
  for (const folder of ['node_modules/pkg', 'bin', 'obj', 'src/bin']) project.write(`${folder}/a.py`, `KEY = "${key}"\n`);
  project.write('app.py', 'print(1)\n');

  const run = await runNode(SCANNER, [], { cwd: project.root });

  assert.equal(run.code, 1, run.stderr);
  assert.deepEqual(lines(run.stdout).sort(), ['bin/a.py:1: Auth-Core API key', 'obj/a.py:1: Auth-Core API key', 'src/bin/a.py:1: Auth-Core API key']);
  assert.ok(lines(run.stderr).includes('scan-tracked: skipped (too large, over 1 MiB): big.txt'), run.stderr);
  assert.equal(summary(run.stderr), 'scan-tracked: scanned 5, binary 0, skipped 2, findings 3');
});

test('the time limit stops the scan with exit 2 and says how many files were not scanned (P3-6)', async () => {
  const project = await makeProject(); // .gitignore plus three files
  for (let i = 0; i < 3; i += 1) project.write(`f${i}.txt`, 'x\n');

  const run = await runNode(SCANNER, [], { cwd: project.root, env: { ...process.env, AUTH_CORE_SCAN_LIMIT_MS: '0' } });

  assert.equal(run.code, 2, run.stderr);
  assert.ok(lines(run.stderr).includes('scan-tracked: stopped at the time limit (0 ms); 4 files were not scanned'), run.stderr);
  assert.equal(summary(run.stderr), 'scan-tracked: scanned 0, binary 0, skipped 0, findings 0');
});

test('a stop at the time limit keeps the findings printed before it (a clock that jumps after the third look)', async () => {
  const project = await makeProject();
  project.write('a.py', `KEY = "${secretShaped('apiKey')}"\n`);
  project.write('b.txt', 'x\n');
  const folder = mkdtempSync(join(tmpdir(), 'scan clock-'));
  const wrapper = join(folder, 'clock.mjs');
  // Date.now is real for the deadline and the first two files (.gitignore, a.py), then one hour ahead.
  writeFileSync(wrapper, `const real = Date.now; let calls = 0;\nDate.now = () => (++calls <= 3 ? real() : real() + 3_600_000);\nawait import(${JSON.stringify(pathToFileURL(SCANNER).href)});\n`);

  const run = await runNode(wrapper, [], { cwd: project.root });

  assert.equal(run.code, 2, run.stderr);
  assert.deepEqual(lines(run.stdout), ['a.py:1: Auth-Core API key']);
  assert.match(run.stderr, /stopped at the time limit \(20000 ms\); 1 files were not scanned/);
});

test('git failing for another reason than "not a work tree" is reported as a git failure, not as a missing repository', async () => {
  const project = await makeProject();
  project.write('app.py', 'x = 1\n');
  project.track('app.py');
  writeFileSync(project.path('.git/index'), 'this is not an index');
  const run = await runNode(SCANNER, [], { cwd: project.root });
  assert.equal(run.code, 2);
  assert.match(summary(run.stderr), /^scan-tracked: git failed \(exit [0-9]+\); nothing was scanned$/);
  assert.ok(!run.stderr.includes('not a git work tree'), run.stderr);
});

test('a scan from a subfolder says that only the folder was scanned', async () => {
  const project = await makeProject();
  project.write('api/app.py', `KEY = "${secretShaped('apiKey')}"\n`);
  project.write('web/index.ts', 'export {};\n');
  const run = await runNode(SCANNER, [], { cwd: project.path('api') });
  assert.equal(run.code, 1, run.stderr);
  assert.deepEqual(lines(run.stdout), ['app.py:1: Auth-Core API key']);
  assert.ok(lines(run.stderr).includes("scan-tracked: run from the folder api/, not the project's root: only that folder was scanned"), run.stderr);
});

test('UTF-16 text is scanned, with a byte order mark and without one; other NUL files are scanned with the NULs removed', async () => {
  const project = await makeProject();
  const key = secretShaped('apiKey');
  const text = `KEY = "${key}"\r\n`;
  project.write('bom.ini', Buffer.concat([Buffer.from([0xff, 0xfe]), Buffer.from(text, 'utf16le')]));
  project.write('plain16.ini', Buffer.from(text, 'utf16le'));
  project.write('blob.bin', Buffer.from([0x89, 0x50, 0x4e, 0x47, 0, 0, 0, 1, 2, 3, 4, 0, 0, 9]));
  project.write('nul.py', Buffer.concat([Buffer.from([0x00]), Buffer.from(`KEY = "${key}"
`)]));
  const run = await runNode(SCANNER, [], { cwd: project.root });
  assert.equal(run.code, 1, run.stderr);
  assert.deepEqual(lines(run.stdout).sort(), ['bom.ini:1: Auth-Core API key', 'nul.py:1: Auth-Core API key', 'plain16.ini:1: Auth-Core API key']);
  assert.equal(summary(run.stderr), 'scan-tracked: scanned 5, binary 2, skipped 0, findings 3');
  assert.ok(!run.stdout.includes(key) && !run.stderr.includes(key));
});

test('a link is skipped and named', async (t) => {
  const project = await makeProject();
  project.write('real.txt', 'x\n');
  try {
    symlinkSync('real.txt', project.path('alias.txt'), 'file');
  } catch {
    t.skip('this system does not allow a file link');
    return;
  }
  const run = await runNode(SCANNER, [], { cwd: project.root });
  assert.ok(lines(run.stderr).includes('scan-tracked: skipped (link or submodule): alias.txt'), run.stderr);
});

test('a path with a newline is printed quoted, so that one finding stays one line', async (t) => {
  const project = await makeProject();
  try {
    project.write('odd\nname.py', `KEY = "${secretShaped('apiKey')}"\n`);
  } catch {
    t.skip('this system does not allow a newline in a file name');
    return;
  }
  const run = await runNode(SCANNER, [], { cwd: project.root });
  assert.deepEqual(lines(run.stdout), ['"odd\\nname.py":1: Auth-Core API key']);
});

test('a file that cannot be read is skipped and named', async (t) => {
  if (process.platform === 'win32' || process.getuid?.() === 0) {
    t.skip('file modes do not stop this user');
    return;
  }
  const project = await makeProject();
  const file = project.write('secret.py', `KEY = "${secretShaped('apiKey')}"\n`);
  chmodSync(file, 0o000);
  const run = await runNode(SCANNER, [], { cwd: project.root });
  chmodSync(file, 0o600);
  assert.ok(lines(run.stderr).includes('scan-tracked: skipped (unreadable): secret.py'), run.stderr);
});

test('a path with a line separator or a format character is printed quoted and escaped (S9)', async (t) => {
  const project = await makeProject();
  const bs = String.fromCharCode(92);
  try {
    project.write(`odd${String.fromCharCode(0x2028)}na${String.fromCharCode(0x202E)}me.py`, `KEY = "${secretShaped('apiKey')}"\n`);
  } catch {
    t.skip('this system does not allow these characters in a file name');
    return;
  }
  const run = await runNode(SCANNER, [], { cwd: project.root });
  assert.deepEqual(lines(run.stdout), [`"odd${bs}u2028na${bs}u202Eme.py":1: Auth-Core API key`]);
});
