// What both hooks share: the project root, paths inside it, git, .auth-core/kit.json and its version rule, the image rule, the
// error class of a failure, the hash of the hooks, the trace and the printable escaping of text quoted to the agent (spec 0014).
import { appendFileSync, readFileSync, readdirSync, realpathSync, statSync } from 'node:fs';
import { basename, dirname, isAbsolute, join, parse, relative, resolve, sep } from 'node:path';
import { fileURLToPath } from 'node:url';
import { spawn } from 'node:child_process';
import { createHash } from 'node:crypto';
import { errorClass } from './error-class.mjs';
import { CONFIG_FILES, TOOLS } from './hook-io.mjs';

/** <root>/.auth-core/hooks: the root is two folders up from this file, wherever the project is. */
export const HOOKS_DIR = dirname(fileURLToPath(import.meta.url));
export const ROOT = dirname(dirname(HOOKS_DIR));

export const BACKSLASH = String.fromCharCode(92);
const children = new Set();

/** realpath of the nearest ancestor that exists, with the rest appended as it is; throws when even that fails. */
export function realpathNearest(path) {
  let current = resolve(path);
  const rest = [];
  for (;;) {
    try {
      const real = realpathSync.native(current);
      return rest.length === 0 ? real : join(real, ...rest.reverse());
    } catch (error) {
      if (error?.code !== 'ENOENT' && error?.code !== 'ENOTDIR') throw error;
      const parent = dirname(current);
      if (parent === current) throw error;
      rest.push(basename(current));
      current = parent;
    }
  }
}

function fold(path) {
  return process.platform === 'win32' ? path.toLowerCase() : path;
}

/** The path made absolute against cwd (the root when there is none), resolved, and its path inside root; null outside. */
export function resolveInside(root, path, cwd) {
  const absolute = isAbsolute(path) ? path : resolve(cwd || root, path);
  const real = realpathNearest(absolute);
  const rel = relative(fold(root), fold(real));
  if (rel === '..' || rel.startsWith('..' + sep) || isAbsolute(rel)) return null;
  if (rel === '') return { abs: real, rel: '' };
  const parts = real.slice(root.length).replace(/^[\\/]+/, '').split(sep);
  // Windows ignores trailing dots and spaces in a name: "s.ini." is the file "s.ini" (T3-M9). A ':' in a name is an NTFS stream
  // ("s.ini::$DATA" writes the file s.ini): the caller refuses it, because the kind of file cannot be read from the name (S7).
  // The path as given is read too: for an existing file Windows resolves "s.ini::$DATA" to "s.ini" and the colon is gone from `real`.
  const stream = process.platform === 'win32' && (parts.some((part) => part.includes(':')) || absolute.slice(parse(absolute).root.length).includes(':'));
  return { abs: real, stream, rel: (process.platform === 'win32' ? parts.map((part) => part.replace(/[. ]+$/, '') || part) : parts).join('/') };
}

/** git in the project root, without a shell. Rejects when git cannot be started (ENOENT): the caller fails closed. */
export function git(root, args) {
  return new Promise((resolvePromise, reject) => {
    const child = startTracked('git', args, { cwd: root, stdio: ['ignore', 'pipe', 'ignore'] });
    let stdout = '';
    child.stdout.setEncoding('utf8').on('data', (chunk) => { stdout += chunk; });
    child.on('error', (error) => { reject(error); });
    child.on('close', (code) => { resolvePromise({ code, stdout }); });
  });
}

/** Starts a program without a shell and keeps it in the set stopChildren() kills at an entry's deadline. */
export function startTracked(command, args, options) {
  const child = spawn(command, args, { ...options, windowsHide: true });
  children.add(child);
  const forget = () => children.delete(child);
  child.on('close', forget);
  child.on('error', forget);
  return child;
}

/** Kills the git processes still running; the entry calls it at its deadline. */
export function stopChildren() {
  for (const child of children) child.kill('SIGKILL');
  children.clear();
}

function gitError() {
  const error = new Error('git cannot be used here');
  error.name = 'GitError';
  return error;
}

/** True when a .git entry (folder or file) exists in the folder or any folder above it. */
function gitEntryAbove(folder) {
  for (let current = folder; ; current = dirname(current)) {
    try {
      statSync(join(current, '.git'));
      return true;
    } catch (error) {
      if (error?.code !== 'ENOENT' && error?.code !== 'ENOTDIR') return true;
    }
    if (dirname(current) === current) return false;
  }
}

/**
 * True inside a work tree. False only when git says "not a repository" and no .git entry exists in the root or above it. A git
 * killed by a signal, or a .git that git cannot use (dubious ownership, a broken repository), throws GitError: the caller
 * fails closed (T3-I2). A missing git program rejects from git() as before.
 */
export async function insideWorkTree(root) {
  const result = await git(root, ['rev-parse', '--is-inside-work-tree']);
  if (result.code === null) throw gitError();
  if (result.code === 0) return result.stdout.trim() === 'true';
  if (gitEntryAbove(root)) throw gitError();
  return false;
}

/**
 * True only for a file git does not track and an ignore rule matches. The path gets a leading ./ so that a name that starts with a
 * colon is not read as pathspec magic (check-ignore does not accept GIT_LITERAL_PATHSPECS; T3-M10).
 */
export async function isIgnored(root, rel) {
  const result = await git(root, ['check-ignore', '-q', '--', './' + rel]);
  if (result.code === 0) return true;
  if (result.code === 1) return false;
  const error = new Error('git check-ignore failed');
  error.name = 'GitError';
  throw error;
}

/** A kit.json above 64 KiB is not usable: the installer writes a few hundred bytes, and its text reaches messages (P1-6). */
const KIT_LIMIT = 64 * 1024;

/** .auth-core/kit.json, trusted for nothing: usable only with the four fields of the right types. */
export function readKit(root) {
  try {
    const file = join(root, '.auth-core', 'kit.json');
    if (statSync(file).size > KIT_LIMIT) return { usable: false, kit: null };
    let text = readFileSync(file, 'utf8');
    if (text.charCodeAt(0) === 0xFEFF) text = text.slice(1);
    const kit = JSON.parse(text);
    const usable = kit !== null && typeof kit === 'object' && !Array.isArray(kit)
      && typeof kit.kit_version === 'string' && typeof kit.server_version === 'string' && typeof kit.image === 'string'
      && Array.isArray(kit.manifests) && kit.manifests.every((entry) => typeof entry === 'string');
    return { usable, kit: usable ? kit : null };
  } catch {
    return { usable: false, kit: null };
  }
}

/** A version: three numbers, an optional suffix of 1 to 32 characters, at most 64 characters in all (P1-6). */
export const VERSION = /^v?([0-9]+)\.([0-9]+)\.([0-9]+)(?:-[0-9A-Za-z.-]{1,32})?$/;
const VERSION_LIMIT = 64;

const isVersion = (text) => typeof text === 'string' && text.length <= VERSION_LIMIT && VERSION.test(text);

/** The version without its leading v, or null when the text is not a version. */
export function asVersion(text) {
  return isVersion(text) ? text.replace(/^v/, '') : null;
}

/** Older than 0.7.0 by the three numbers; the suffix is ignored. Not a version: false. */
export function olderThan070(text) {
  const match = isVersion(text) ? VERSION.exec(text) : null;
  return match !== null && Number(match[1]) === 0 && Number(match[2]) < 7;
}

export function shownVersion(text) {
  return asVersion(text) ?? 'not a version';
}

export function linkRef(kit) {
  const version = asVersion(kit?.kit_version);
  return version === null ? 'main' : `v${version}`;
}

export const IMAGE_RULE = /^[A-Za-z0-9][A-Za-z0-9._/:@-]{0,254}$/;

export { errorClass };

/** The first 12 hex digits of the SHA-256 of the .mjs files of the hooks folder, read in name order. */
export function hooksHash(dir = HOOKS_DIR) {
  const hash = createHash('sha256');
  for (const name of readdirSync(dir).filter((n) => n.endsWith('.mjs')).sort()) hash.update(readFileSync(join(dir, name)));
  return hash.digest('hex').slice(0, 12);
}

/** For tests only: one JSON line per hook run when AUTH_CORE_HOOK_TRACE names a file. Never a value or a reason. */
export function trace(record) {
  const file = process.env.AUTH_CORE_HOOK_TRACE;
  if (!file) return;
  try { appendFileSync(file, JSON.stringify(record) + '\n'); } catch { /* the trace never changes an answer */ }
}

function escaped(code) {
  return BACKSLASH + 'u' + code.toString(16).toUpperCase().padStart(4, '0');
}

/**
 * The server's printable escaping (ManifestParser.Printable): control and format characters, line and paragraph separators
 * and lone surrogates become a backslash, u and four upper-case hex digits. A surrogate pair stays, unless its code point is a
 * format, private-use or unassigned character (the tag characters U+E0000-U+E007F among them, which a reader cannot see): then
 * both halves are escaped. Here the hook is stricter than the server on purpose (M3, P1-4). The two quote marks of the
 * check's frame (U+00AB, U+00BB) are escaped too. Cut at max characters, then "...", never inside an escape or a pair.
 */
export function printable(text, max = 200) {
  let out = '';
  for (let i = 0; i < text.length; i += 1) {
    const c = text.charCodeAt(i);
    let piece;
    if (c >= 0xD800 && c <= 0xDBFF && i + 1 < text.length && text.charCodeAt(i + 1) >= 0xDC00 && text.charCodeAt(i + 1) <= 0xDFFF) {
      const pair = text.slice(i, i + 2);
      piece = /[\p{Cf}\p{Co}\p{Cn}]/u.test(pair) ? escaped(c) + escaped(text.charCodeAt(i + 1)) : pair;
      i += 1;
    } else if (c < 0x20 || (c >= 0x7F && c <= 0x9F) || c === 0x2028 || c === 0x2029 || (c >= 0xD800 && c <= 0xDFFF)
      || c === 0xAB || c === 0xBB || /\p{Cf}/u.test(text[i])) {
      piece = escaped(c);
    } else {
      piece = text[i];
    }
    if (out.length + piece.length > max) return out + '...';
    out += piece;
  }
  return out;
}

/**
 * The tools whose configuration file exists in the project root and names .auth-core/hooks/ (M6); with none, the four.
 * The installer passes the tools it configured instead.
 */
export function configuredTools(root) {
  const found = TOOLS.filter((tool) => {
    try { return readFileSync(join(root, ...CONFIG_FILES[tool].split('/')), 'utf8').includes('.auth-core/hooks/'); } catch { return false; }
  });
  return found.length === 0 ? [...TOOLS] : found;
}

const SELF_TEST_LIMIT_MS = 20_000;

/** AUTH_CORE_SELFTEST_LIMIT_MS is for tests only. */
function selfTestLimitMs() {
  const value = Number(process.env.AUTH_CORE_SELFTEST_LIMIT_MS);
  return Number.isInteger(value) && value > 0 ? value : SELF_TEST_LIMIT_MS;
}

function selfTestPayload(root, tool) {
  const file = join(root, '.auth-core', 'selftest.txt');
  if (tool === 'copilot') return { cwd: root, tool_name: 'create', tool_input: { path: file, file_text: 'ok' } };
  return { cwd: root, tool_name: 'Write', tool_input: { file_path: file, content: 'ok' } };
}

function expectedAnswer(tool, hook) {
  return hook === 'secret-guard' && tool === 'cursor' ? '{"permission":"allow"}\n' : '';
}

/** The environment of a self-test run: the self-test is not a hook run, so it writes no trace line. */
function quietEnv() {
  const env = { ...process.env };
  delete env.AUTH_CORE_HOOK_TRACE;
  return env;
}

/** Runs one entry with the harmless payload; null when it answers as expected, else "<tool> <hook>: <stage>, <class>". */
function selfTestOne(root, hooksDir, tool, hook) {
  return new Promise((resolvePromise) => {
    let stdout = '';
    let stderr = '';
    let done = false;
    const end = (failure) => { if (!done) { done = true; clearTimeout(timer); resolvePromise(failure); } };
    const child = startTracked(process.execPath, [join(hooksDir, `${hook}.mjs`), '--tool', tool], { cwd: root, env: quietEnv(), stdio: ['pipe', 'pipe', 'pipe'] });
    const timer = setTimeout(() => { child.kill('SIGKILL'); end(`${tool} ${hook}: ran out of time, Deadline`); }, selfTestLimitMs());
    child.stdout.setEncoding('utf8').on('data', (chunk) => { stdout += chunk; });
    child.stderr.setEncoding('utf8').on('data', (chunk) => { stderr += chunk; });
    child.on('error', (error) => end(`${tool} ${hook}: failed, ${errorClass(error)}`));
    child.on('close', (code) => {
      const named = /could not run \(([^,()]+), ([A-Za-z0-9_]+)\)/.exec(stdout + stderr);
      if (named !== null) return end(`${tool} ${hook}: ${named[1]}, ${named[2]}`);
      if (code !== 0 || stdout !== expectedAnswer(tool, hook)) return end(`${tool} ${hook}: failed, UnexpectedAnswer`);
      return end(null);
    });
    child.stdin.on('error', () => {});
    child.stdin.end(JSON.stringify(selfTestPayload(root, tool)));
  });
}

/** The self-test line(s): each entry once per tool with a write of "ok" to .auth-core/selftest.txt (never written). */
export async function selfTest(root, tools, hooksDir = HOOKS_DIR) {
  const runs = [];
  for (const tool of tools) for (const hook of ['secret-guard', 'manifest-check']) runs.push(selfTestOne(root, hooksDir, tool, hook));
  const failures = (await Promise.all(runs)).filter((failure) => failure !== null);
  if (failures.length > 0) return failures.map((failure) => `hooks self-test: FAILED ${failure}`).join('\n');
  return `hooks self-test: ok (kit ${shownVersion(readKit(root).kit?.kit_version)}, hooks ${hooksHash(hooksDir)})`;
}
