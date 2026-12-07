// Both --check forms: the self-test line first, then the messages and exit codes of the contract.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { existsSync, mkdirSync, mkdtempSync, readdirSync, readFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { REPO, installHooks, makeProject, runNode, secretShaped } from './support/testkit.mjs';

const STUB = join(REPO, 'tests', 'skills-hooks', 'support', 'docker-stub.mjs');
const docker = (answer) => ({ ...process.env, AUTH_CORE_DOCKER: JSON.stringify([process.execPath, STUB]), DOCKER_STUB: JSON.stringify(answer) });

function expectedHash(folder) {
  const hash = createHash('sha256');
  for (const name of readdirSync(folder).filter((n) => n.endsWith('.mjs')).sort()) hash.update(readFileSync(join(folder, name)));
  return hash.digest('hex').slice(0, 12);
}

async function project() {
  const p = await makeProject();
  installHooks(p);
  p.write('auth.yaml', 'permissions: [a:read]\ndefault_roles:\n  admin: ["*"]\n');
  return p;
}

const manifest = (p, args, env) => runNode(p.path('.auth-core/hooks/manifest-check.mjs'), ['--check', ...args], { env, cwd: p.root });
const guard = (p, args, env = process.env) => runNode(p.path('.auth-core/hooks/secret-guard.mjs'), ['--check', ...args], { env, cwd: p.root });

test('the self-test line comes first, with the kit version and the hash of the hooks', async () => {
  const p = await project();
  const result = await manifest(p, ['auth.yaml'], docker({ exit: 0, stdout: 'valid\n' }));
  const [first] = result.stdout.split('\n');
  assert.equal(first, `hooks self-test: ok (kit 0.7.0, hooks ${expectedHash(p.path('.auth-core/hooks'))})`);
});

test('manifest --check: valid 0, not valid 1, could not be checked 3, outside the project 3', async () => {
  const p = await project();
  const valid = await manifest(p, ['auth.yaml'], docker({ exit: 0, stdout: 'valid\n' }));
  assert.equal(valid.code, 0);
  assert.equal(valid.stdout.split('\n')[1], 'Auth-Core manifest check: auth.yaml is valid for Auth-Core 0.7.0.');
  const invalid = await manifest(p, [p.path('auth.yaml')], docker({ exit: 1, stderr: 'invalid: the file is empty\n' }));
  assert.equal(invalid.code, 1);
  assert.match(invalid.stdout, /auth\.yaml is not valid for Auth-Core 0\.7\.0\./);
  const error = await manifest(p, ['auth.yaml'], docker({ exit: 125, stderr: 'No such image: x\n' }));
  assert.equal(error.code, 3);
  assert.match(error.stdout, /is not on this machine/);
  const outside = await manifest(p, [join(mkdtempSync(join(tmpdir(), 'auth-core-out-')), 'auth.yaml')], docker({ exit: 0, stdout: 'valid\n' }));
  assert.equal(outside.code, 3);
  assert.match(outside.stdout, /could not be checked: it is outside the project/);
});

test('secret-guard --check: a finding exits 1, a clean file 0, an ignored file is skipped and says so', async () => {
  const p = await project();
  const value = secretShaped('password');
  p.write('settings.ini', `SMTP_PASSWORD=${value}\n`);
  p.write('clean.ini', 'SMTP_PASSWORD=\n');
  p.write('.env', `SMTP_PASSWORD=${value}\n`);
  const found = await guard(p, ['settings.ini', 'clean.ini']);
  assert.equal(found.code, 1);
  assert.match(found.stdout, /^hooks self-test: ok/);
  assert.match(found.stdout, /settings\.ini is tracked by git \(or not ignored\)/);
  assert.ok(!found.stdout.includes(value));
  const clean = await guard(p, ['clean.ini']);
  assert.equal(clean.code, 0);
  const ignored = await guard(p, ['.env']);
  assert.equal(ignored.code, 0);
  assert.match(ignored.stdout, /\.env: ignored by git, not checked/);
});

test('secret-guard --check --no-git checks a folder without git', async () => {
  const p = await makeProject({ git: false });
  installHooks(p);
  p.write('templates/app.env.example', `SMTP_PASSWORD=${secretShaped('password')}\n`);
  const result = await guard(p, ['--no-git', p.path('templates/app.env.example')]);
  assert.equal(result.code, 1);
  assert.match(result.stdout, /assigned secret at line 1/);
  assert.match(result.stdout, /is not checked against git \(--no-git\), and the new text holds a secret value:/);
  assert.ok(!result.stdout.includes('tracked by git'));
});

const MANIFEST_USAGE = /usage: node \.auth-core\/hooks\/manifest-check\.mjs --check <path>/;
const GUARD_USAGE = /usage: node \.auth-core\/hooks\/secret-guard\.mjs --check \[--no-git\] <file>\.\.\./;

test('--check with the wrong arguments prints the usage line and exits 3', async () => {
  const p = await project();
  const env = docker({ exit: 0, stdout: 'valid\n' });
  for (const args of [[], ['auth.yaml', 'other.yaml'], ['-x']]) {
    const result = await manifest(p, args, env);
    assert.equal(result.code, 3, args.join(' '));
    assert.match(result.stdout, MANIFEST_USAGE);
  }
  for (const args of [[], ['-x'], ['--no-git']]) {
    const result = await guard(p, args);
    assert.equal(result.code, 3, args.join(' '));
    assert.match(result.stdout, GUARD_USAGE);
  }
});

test('manifest --check without a usable kit.json, or with a path Docker cannot take, exits 3 with the reason', async () => {
  const bare = await makeProject();
  installHooks(bare, { kit: null });
  bare.write('auth.yaml', 'default_roles:\n  a: ["*"]\n');
  const noKit = await manifest(bare, ['auth.yaml'], docker({ exit: 0, stdout: 'valid\n' }));
  assert.equal(noKit.code, 3);
  assert.match(noKit.stdout, /no usable \.auth-core\/kit\.json; run the auth-core-setup skill\./);
  assert.match(noKit.stdout, /hooks self-test: ok \(kit not a version,/);
  const p = await project();
  p.write('a,b/auth.yaml', 'default_roles:\n  a: ["*"]\n');
  const comma = await manifest(p, ['a,b/auth.yaml'], docker({ exit: 0, stdout: 'valid\n' }));
  assert.equal(comma.code, 3);
  assert.match(comma.stdout, /holds a comma, a quote or a control character/);
});

test('--check on a file that does not exist or is a folder says so plainly and exits 3', async () => {
  const p = await project();
  mkdirSync(p.path('folder'));
  const env = docker({ exit: 0, stdout: 'valid\n' });
  const missing = await manifest(p, ['gone.yaml'], env);
  assert.equal(missing.code, 3);
  assert.match(missing.stdout, /gone\.yaml could not be checked: the file does not exist\./);
  const folder = await manifest(p, ['folder'], env);
  assert.equal(folder.code, 3);
  assert.match(folder.stdout, /folder could not be checked: it is not a file\./);
  const guardMissing = await guard(p, ['gone.ini']);
  assert.equal(guardMissing.code, 3);
  assert.match(guardMissing.stdout, /gone\.ini: the file does not exist/);
  assert.ok(!guardMissing.stdout.includes('Run node'));
  const guardFolder = await guard(p, ['folder']);
  assert.equal(guardFolder.code, 3);
  assert.match(guardFolder.stdout, /could not run \(failed, NotRegularFile\)/);
});

test('neither --check form writes a trace line, and the self-test does not either', async () => {
  const p = await project();
  p.write('clean.ini', 'A=1\n');
  const trace = join(mkdtempSync(join(tmpdir(), 'auth-core-trace-')), 'trace.jsonl');
  const env = { ...docker({ exit: 0, stdout: 'valid\n' }), AUTH_CORE_HOOK_TRACE: trace };
  assert.equal((await manifest(p, ['auth.yaml'], env)).code, 0);
  assert.equal((await guard(p, ['clean.ini'], env)).code, 0);
  assert.equal(existsSync(trace), false);
});
