// Shared helpers of the kit's Node tests: temporary git projects, running a script with JSON on standard input, a PATH without
// git, a git that never answers, links out of a project, and secret-shaped values made at run time, so that no file of the
// repository holds one.
import { randomBytes, randomInt } from 'node:crypto';
import { spawn, spawnSync } from 'node:child_process';
import { copyFileSync, linkSync, mkdirSync, mkdtempSync, readdirSync, symlinkSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { delimiter, dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { CLEAR_WORDS } from '../../../skills/auth-core-setup/scripts/hooks/secrets.mjs';

export const REPO = resolve(dirname(fileURLToPath(import.meta.url)), '..', '..', '..');
export const HOOKS_SOURCE = join(REPO, 'skills', 'auth-core-setup', 'scripts', 'hooks');
const LOWER = 'abcdefghijklmnopqrstuvwxyz';
const ALNUM = LOWER + LOWER.toUpperCase() + '0123456789';

function pick(alphabet, count) {
  let text = '';
  for (let i = 0; i < count; i += 1) text += alphabet[randomInt(alphabet.length)];
  return text;
}

function withClasses(make) {
  for (;;) {
    const value = make();
    if (/[A-Z]/.test(value) && /[a-z]/.test(value) && /[0-9]/.test(value)) return value;
  }
}

const CLEAR_SUBSTRINGS = CLEAR_WORDS.map((word) => word.replaceAll(' ', ''));

function holdsClearWord(value) {
  const lower = value.toLowerCase();
  return CLEAR_SUBSTRINGS.some((word) => lower.includes(word));
}

/** A value of the shape a detector looks for, made now. Literals are split so that no file holds a whole one. */
export function secretShaped(kind) {
  // Random kinds are drawn again until they hold no clear word in any case, so a detector test never meets a value that
  // the clear-reference rule lets pass.
  for (;;) {
    const value = drawSecretShaped(kind);
    if (kind !== 'password' && kind !== 'base64x48' && kind !== 'microsoft' && kind !== 'google') return value;
    if (!holdsClearWord(value)) return value;
  }
}

function drawSecretShaped(kind) {
  switch (kind) {
    case 'apiKey': return 'authcore' + '_' + pick(LOWER + '0123456789', 16) + '_' + withClasses(() => pick(ALNUM, 43));
    case 'apiKeyRepeated': return 'authcore' + '_' + pick(LOWER, 16) + '_' + 'A'.repeat(43);
    case 'google': return 'GOCSPX' + '-' + pick(ALNUM + '_-', 28);
    case 'microsoft': return pick(ALNUM, 3) + String(randomInt(10)) + 'Q' + '~' + pick(ALNUM + '_~.-', 32);
    case 'github40': return randomBytes(20).toString('hex');
    case 'hex64': return randomBytes(32).toString('hex');
    case 'base64x48': return withClasses(() => randomBytes(48).toString('base64'));
    case 'password': return 'Kq' + withClasses(() => pick(ALNUM, 10)) + '7%';
    case 'privateKeyHeader': return '-----BEGIN ' + 'RSA ' + 'PRIVATE KEY-----';
    default: throw new Error(`unknown kind ${kind}`);
  }
}

function git(cwd, ...args) {
  const result = spawnSync('git', args, { cwd, encoding: 'utf8', windowsHide: true });
  if (result.status !== 0) throw new Error(`git ${args.join(' ')} failed: ${result.stderr}`);
  return result.stdout;
}

/**
 * A temporary project. Its folder name holds a space, so every test runs with one (Review Focus 3). With git: true (the
 * default) it is a git repository with one commit and a .gitignore that lists .env. With parent, it is a subfolder of that
 * folder (a monorepo case); git then belongs to the parent.
 */
export async function makeProject({ git: withGit = true, gitignore = ['.env'], parent } = {}) {
  const root = parent ? mkdtempSync(join(parent, 'app ')) : mkdtempSync(join(tmpdir(), 'auth core kit-'));
  const project = {
    root,
    path: (rel) => join(root, ...rel.split('/')),
    write(rel, text) {
      const file = project.path(rel);
      mkdirSync(dirname(file), { recursive: true });
      writeFileSync(file, text);
      return file;
    },
    track(...rels) { git(root, 'add', '--', ...rels); },
    commit() { git(root, 'commit', '-q', '--allow-empty', '-m', 'test'); },
    git: (...args) => git(root, ...args),
  };
  if (withGit && !parent) {
    git(root, 'init', '-q');
    git(root, 'config', 'user.name', 'Kit Test');
    git(root, 'config', 'user.email', 'kit-test@example.invalid');
    git(root, 'config', 'core.autocrlf', 'false');
    project.write('.gitignore', gitignore.map((line) => line + '\n').join(''));
    project.track('.gitignore');
    project.commit();
  }
  return project;
}

/** Copies the hooks of the skill into <root>/.auth-core/hooks/ and writes kit.json (null: no kit.json; a string: as it is). */
export function installHooks(project, { kit = { kit_version: '0.7.0', server_version: '0.7.0', image: 'ghcr.io/mckcieply/auth-core:0.7.0', manifests: ['auth.yaml'] } } = {}) {
  const target = project.path('.auth-core/hooks');
  mkdirSync(target, { recursive: true });
  for (const name of readdirSync(HOOKS_SOURCE)) {
    if (name.endsWith('.mjs')) copyFileSync(join(HOOKS_SOURCE, name), join(target, name));
  }
  if (kit !== null) project.write('.auth-core/kit.json', typeof kit === 'string' ? kit : JSON.stringify(kit, null, 2) + '\n');
  return target;
}

/** Runs `node <script> ...args` with `input` on standard input (an object is sent as JSON). Never through a shell. */
export function runNode(script, args = [], { input = '', env = process.env, cwd, timeoutMs = 120_000 } = {}) {
  return new Promise((resolvePromise, reject) => {
    const started = performance.now();
    const child = spawn(process.execPath, [script, ...args], { cwd, env, windowsHide: true, stdio: ['pipe', 'pipe', 'pipe'] });
    let stdout = '';
    let stderr = '';
    child.stdout.setEncoding('utf8').on('data', (chunk) => { stdout += chunk; });
    child.stderr.setEncoding('utf8').on('data', (chunk) => { stderr += chunk; });
    const timer = setTimeout(() => { child.kill('SIGKILL'); reject(new Error(`timed out after ${timeoutMs} ms: ${script}`)); }, timeoutMs);
    child.on('error', (error) => { clearTimeout(timer); reject(error); });
    child.on('close', (code) => { clearTimeout(timer); resolvePromise({ code, stdout, stderr, ms: Math.round(performance.now() - started) }); });
    child.stdin.on('error', () => {});
    child.stdin.end(typeof input === 'string' ? input : JSON.stringify(input));
  });
}

/** An environment whose PATH holds only the folder of node: git cannot be found. */
export function pathWithoutGit(env = process.env) {
  const copy = { ...env };
  for (const key of Object.keys(copy)) if (key.toUpperCase() === 'PATH') delete copy[key];
  copy.PATH = dirname(process.execPath);
  return copy;
}

/** An environment whose PATH starts with folder. */
export function pathWith(folder, env = process.env) {
  const copy = { ...env };
  const key = Object.keys(copy).find((name) => name.toUpperCase() === 'PATH') ?? 'PATH';
  copy[key] = folder + delimiter + (copy[key] ?? '');
  return copy;
}

/**
 * A folder holding a `git` that never answers, for the guard's own deadline. On win32 a program started without a shell must be
 * an .exe, so the folder gets a hard link to (or a copy of) node.exe named git.exe, and the project gets a file `rev-parse`,
 * which that node runs for `git rev-parse ...` (the guard's first git call, made in the project root): a script that waits for
 * ever. Elsewhere `git` is a shell script that sleeps. With pidFile, the waiting process writes its process id there.
 */
export function hangingGit(project, pidFile) {
  const folder = mkdtempSync(join(tmpdir(), 'auth-core-git-'));
  if (process.platform === 'win32') {
    const exe = join(folder, 'git.exe');
    try { linkSync(process.execPath, exe); } catch { copyFileSync(process.execPath, exe); }
    const note = pidFile ? `require('node:fs').writeFileSync(${JSON.stringify(pidFile)}, String(process.pid));\n` : '';
    project.write('rev-parse', `${note}setInterval(() => {}, 1000);\n`);
  } else {
    const note = pidFile ? `echo $$ > '${pidFile}'\n` : '';
    writeFileSync(join(folder, 'git'), `#!/bin/sh\n${note}exec sleep 1000\n`, { mode: 0o755 });
  }
  return folder;
}

/** A link at linkPath to the folder target: a junction on win32, a symbolic link elsewhere. Throws when it cannot. */
export function linkOut(target, linkPath) {
  symlinkSync(target, linkPath, process.platform === 'win32' ? 'junction' : 'dir');
}
