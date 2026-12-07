// The report's scanner (spec 0014, criterion 27): the files git tracks and the untracked files git does not ignore are
// scanned with the guard's own detectors; an ignored file is never read; a file with a NUL byte in its first 8 KiB is skipped
// as binary; each finding is <path>:<line>: <detector>, never the value.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, rmSync } from 'node:fs';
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

test('a NUL byte in the first 8 KiB skips the file; one after 8 KiB does not', async () => {
  const project = await makeProject();
  const key = secretShaped('apiKey');
  project.write('assets/blob.bin', Buffer.concat([Buffer.from([0x89, 0x00, 0x01]), Buffer.from(`\nk = "${key}"\n`)]));
  project.write('data/big.txt', Buffer.concat([Buffer.from('x'.repeat(9000)), Buffer.from([0x00]), Buffer.from(`\nk = "${key}"\n`)]));
  const run = await runNode(SCANNER, [], { cwd: project.root });
  assert.equal(run.code, 1, run.stderr);
  assert.deepEqual(lines(run.stdout), ['data/big.txt:2: Auth-Core API key']);
  assert.equal(summary(run.stderr), 'scan-tracked: scanned 2, binary 1, skipped 0, findings 1');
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

test('a file over 1 MiB and the files under node_modules, bin and obj are not read; each large file is named (P3-6)', async () => {
  const project = await makeProject();
  const key = secretShaped('apiKey');
  project.write('big.txt', 'x'.repeat(2 * 1024 * 1024) + `\nKEY = "${key}"\n`);
  for (const folder of ['node_modules/pkg', 'bin', 'obj', 'src/bin']) project.write(`${folder}/a.py`, `KEY = "${key}"\n`);
  project.write('app.py', 'print(1)\n');

  const run = await runNode(SCANNER, [], { cwd: project.root });

  assert.equal(run.code, 0, run.stderr);
  assert.equal(run.stdout, '');
  assert.ok(lines(run.stderr).includes('scan-tracked: skipped (too large, over 1 MiB): big.txt'), run.stderr);
  assert.equal(summary(run.stderr), 'scan-tracked: scanned 2, binary 0, skipped 5, findings 0');
});

test('the time limit stops the scan with exit 2 and says how many files were not scanned (P3-6)', async () => {
  const project = await makeProject(); // .gitignore plus three files
  for (let i = 0; i < 3; i += 1) project.write(`f${i}.txt`, 'x\n');

  const run = await runNode(SCANNER, [], { cwd: project.root, env: { ...process.env, AUTH_CORE_SCAN_LIMIT_MS: '0' } });

  assert.equal(run.code, 2, run.stderr);
  assert.ok(lines(run.stderr).includes('scan-tracked: stopped at the time limit (0 ms); 4 files were not scanned'), run.stderr);
  assert.equal(summary(run.stderr), 'scan-tracked: scanned 0, binary 0, skipped 0, findings 0');
});
