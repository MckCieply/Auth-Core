// The secret guard's work (spec 0014, "Secret guard"): which files, which text, which detectors, the message. Loaded by
// secret-guard.mjs, which answers on its own when this module cannot load or fails.
import { readFileSync, statSync } from 'node:fs';
import { resolve } from 'node:path';
import { allow, deny, readTargets } from './hook-io.mjs';
import { BACKSLASH, ROOT, configuredTools, insideWorkTree, isIgnored, linkRef, printable, readKit, realpathNearest, resolveInside, selfTest, trace } from './project.mjs';
import { findSecrets, findSecretsInLines } from './secrets.mjs';

export { stopChildren } from './project.mjs';

/** A refusal names at most this many files (T3-M13). */
const MAX_FILES = 5;

const ADVICE = 'Put the value in a git-ignored file such as .env and read it from the environment (if .env is not ignored yet, '
  + 'add the line .env to .gitignore first); in this file write a placeholder or leave it empty. Provider keys:';

/** The refusal text. noGit (the --check --no-git form) says the file was not checked against git (P1-14). */
export function guardMessage(rel, findings, kit, noGit = false) {
  const where = noGit ? 'is not checked against git (--no-git)' : 'is tracked by git (or not ignored)';
  const lines = [`Auth-Core secret guard: not written. ${printable(rel)} ${where}, and the new text holds a secret value:`];
  for (const f of findings.slice(0, 10)) lines.push(`${f.detector} at line ${f.line}${f.name ? ` (${printable(f.name)})` : ''}`);
  if (findings.length > 10) lines.push(`and ${findings.length - 10} more`);
  lines.push(ADVICE);
  lines.push(`https://github.com/MckCieply/Auth-Core/blob/${linkRef(kit)}/docs/deployment/provider-keys.md`);
  return lines.join('\n');
}

function occurrences(text, old, all) {
  const found = [];
  if (old === '') return found;
  for (let at = text.indexOf(old); at !== -1; at = all ? text.indexOf(old, at + old.length) : -1) found.push(at);
  return found;
}

/** The index of the first element of the ascending list that satisfies the test (the test turns true once and stays). */
function firstWhere(list, test) {
  let lo = 0;
  let hi = list.length;
  while (lo < hi) {
    const mid = (lo + hi) >> 1;
    if (test(list[mid])) hi = mid; else lo = mid + 1;
  }
  return lo;
}

/**
 * Applies the edits in memory as the tool will and returns the whole lines that hold replaced text, numbered in the text after
 * all edits; null when an edit's old text is not found (also after reading LF text as CR LF in a CR LF file). Linear in the
 * text: each edit builds its new text in one pass and moves the marks once (a replace_all of one character in 10 MiB must
 * answer before the deadline; T3-I1).
 */
export function scanEdits(original, edits) {
  let current = original;
  let marks = [];
  for (const e of edits) {
    let old = e.old;
    let replacement = e.new;
    let at = occurrences(current, old, e.all);
    if (at.length === 0 && current.includes('\r\n') && old.includes('\n')) {
      old = old.replace(/\r?\n/g, '\r\n');
      replacement = replacement.replace(/\r?\n/g, '\r\n');
      at = occurrences(current, old, e.all);
    }
    if (at.length === 0) return null;
    const delta = replacement.length - old.length;
    const pieces = [];
    let from = 0;
    for (const p of at) {
      pieces.push(current.slice(from, p), replacement);
      from = p + old.length;
    }
    pieces.push(current.slice(from));
    current = pieces.join('');
    const moved = [];
    for (const [s, t] of marks) {
      const i = firstWhere(at, (p) => p + old.length > s);
      const j = firstWhere(at, (p) => p >= t) - 1;
      if (i > j) {
        moved.push([s + i * delta, t + i * delta]);
      } else {
        const end = at[j] + old.length <= t ? t + (j + 1) * delta : 0;
        moved.push([Math.min(s, at[i]) + i * delta, Math.max(end, at[j] + replacement.length + j * delta)]);
      }
    }
    for (let k = 0; k < at.length; k += 1) moved.push([at[k] + k * delta, at[k] + k * delta + replacement.length]);
    marks = moved;
  }
  const starts = [0];
  for (let i = current.indexOf('\n'); i !== -1; i = current.indexOf('\n', i + 1)) starts.push(i + 1);
  const lineOf = (index) => firstWhere(starts, (start) => start > index) - 1;
  const wanted = new Set();
  for (const [s, t] of marks) for (let n = lineOf(s); n <= lineOf(Math.max(s, t - 1)); n += 1) wanted.add(n);
  const lines = current.split(/\r?\n/);
  return [...wanted].sort((a, b) => a - b).map((n) => [n + 1, lines[n] ?? '']);
}

function scanTarget(target, inside) {
  if (target.whole !== undefined) return findSecrets(target.whole, inside.rel);
  if (target.added !== undefined) return findSecretsInLines(target.added.map((line, i) => [i + 1, line]), inside.rel);
  let original = null;
  try {
    const stat = statSync(inside.abs);
    // A folder, a pipe or a device is not read: a pipe would block for ever. The write is refused (fail closed, T3-I1).
    if (!stat.isFile()) throw Object.assign(new Error('not a regular file'), { name: 'NotRegularFile' });
    original = readFileSync(inside.abs, 'utf8');
  } catch (error) {
    if (error?.name === 'NotRegularFile' || (error?.code !== 'ENOENT' && error?.code !== 'ENOTDIR')) throw error;
  }
  const lines = original === null ? null : scanEdits(original, target.edits);
  if (lines !== null) return findSecretsInLines(lines, inside.rel);
  return findSecrets(target.edits.map((e) => e.new).join('\n'), inside.rel);
}

export async function run({ tool, payload }) {
  const record = { hook: 'secret-guard', tool, path: null, decision: 'allow', detectors: [] };
  const { ignore, targets, refuse } = readTargets(tool, payload);
  if (!ignore && typeof refuse === 'string') {
    // The patch holds a line the Codex grammar does not allow: the guard cannot tell what it writes, so it writes nothing (S3).
    trace({ ...record, decision: 'deny' });
    // A Copilot input past the list or depth limit (R3) holds no patch: it gets its own sentence (R5).
    if (/^(?:a write nested|a list of more)/.test(refuse)) {
      return deny(tool, `Auth-Core secret guard: not written. The input holds ${refuse}, so the guard cannot read every text it writes. Write the files one at a time.`);
    }
    return deny(tool, `Auth-Core secret guard: not written. The patch holds ${refuse}, so the guard cannot tell which text goes to which file. Write the files one at a time with plain patches.`);
  }
  if (ignore || targets.length === 0) {
    trace(record);
    return allow(tool);
  }
  const root = realpathNearest(ROOT);
  if (!(await insideWorkTree(root))) {
    trace(record);
    return allow(tool);
  }
  const cwd = typeof payload.cwd === 'string' && payload.cwd !== '' ? payload.cwd : root;
  const blocks = [];
  const detectors = new Set();
  for (const target of targets) {
    const inside = resolveInside(root, target.path, cwd);
    if (inside === null || inside.rel === '') continue;
    if (inside.stream) {
      trace({ ...record, path: inside.rel, decision: 'deny' });
      return deny(tool, `Auth-Core secret guard: not written. ${printable(inside.rel)} names an NTFS stream (a ':' in the name), so the guard cannot tell which file is written. Write the file under its plain name.`);
    }
    record.path ??= inside.rel;
    if (await isIgnored(root, inside.rel)) continue;
    const findings = scanTarget(target, inside);
    if (findings.length === 0) continue;
    if (blocks.length === 0) record.path = inside.rel;
    for (const f of findings) detectors.add(f.detector);
    blocks.push({ rel: inside.rel, findings });
  }
  if (blocks.length === 0) {
    trace(record);
    return allow(tool);
  }
  const { kit } = readKit(root);
  trace({ ...record, decision: 'deny', detectors: [...detectors] });
  const texts = blocks.slice(0, MAX_FILES).map((b) => guardMessage(b.rel, b.findings, kit));
  if (blocks.length > MAX_FILES) texts.push(`and ${blocks.length - MAX_FILES} more files`);
  return deny(tool, texts.join('\n\n'));
}

/** node .auth-core/hooks/secret-guard.mjs --check [--no-git] <file>...: exit 1 when a file holds a finding, else 0. */
export async function check(args) {
  const noGit = args[0] === '--no-git';
  const files = noGit ? args.slice(1) : args;
  const root = realpathNearest(ROOT);
  const out = [await selfTest(root, configuredTools(root))];
  if (files.length === 0 || files.some((file) => file.startsWith('-'))) {
    out.push('usage: node .auth-core/hooks/secret-guard.mjs --check [--no-git] <file>...');
    return { code: 3, stdout: out.join('\n') + '\n', stderr: '' };
  }
  const { kit } = readKit(root);
  const work = noGit || (await insideWorkTree(root));
  let found = false;
  let missing = false;
  for (const file of files) {
    let rel = file.split(BACKSLASH).join('/');
    if (!noGit) {
      const inside = resolveInside(root, file, process.cwd());
      if (inside === null || inside.rel === '') { out.push(`${printable(file)}: outside the project, not checked`); continue; }
      if (!work) { out.push(`${printable(file)}: not in a git work tree, not checked`); continue; }
      if (await isIgnored(root, inside.rel)) { out.push(`${printable(inside.rel)}: ignored by git, not checked`); continue; }
      rel = inside.rel;
    }
    const target = resolve(process.cwd(), file);
    let stat;
    try {
      stat = statSync(target);
    } catch (error) {
      if (error?.code !== 'ENOENT' && error?.code !== 'ENOTDIR') throw error;
      missing = true;
      out.push(`${printable(file)}: the file does not exist`);
      continue;
    }
    // Like scanTarget: a folder, a pipe or a device is not read (a pipe would block for ever).
    if (!stat.isFile()) throw Object.assign(new Error('not a regular file'), { name: 'NotRegularFile' });
    const findings = findSecrets(readFileSync(target, 'utf8'), rel);
    if (findings.length > 0) {
      found = true;
      out.push(guardMessage(rel, findings, kit, noGit));
    }
  }
  return { code: found ? 1 : missing ? 3 : 0, stdout: out.join('\n') + '\n', stderr: '' };
}
