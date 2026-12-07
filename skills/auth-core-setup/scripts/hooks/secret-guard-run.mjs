// The secret guard's work (spec 0014, "Secret guard"): which files, which text, which detectors, the message. Loaded by
// secret-guard.mjs, which answers on its own when this module cannot load or fails.
import { readFileSync } from 'node:fs';
import { allow, deny, readTargets } from './hook-io.mjs';
import { ROOT, insideWorkTree, isIgnored, linkRef, printable, readKit, realpathNearest, resolveInside, trace } from './project.mjs';
import { findSecrets, findSecretsInLines } from './secrets.mjs';

export { stopChildren } from './project.mjs';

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

/**
 * Applies the edits in memory as the tool will and returns the whole lines that hold replaced text, numbered in the text after
 * all edits; null when an edit's old text is not found (also after reading LF text as CR LF in a CR LF file).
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
    for (const p of at.reverse()) {
      const delta = replacement.length - old.length;
      current = current.slice(0, p) + replacement + current.slice(p + old.length);
      marks = marks.map(([s, t]) => {
        if (s >= p + old.length) return [s + delta, t + delta];
        if (t <= p) return [s, t];
        return [Math.min(s, p), Math.max(t + delta, p + replacement.length)];
      });
      marks.push([p, p + replacement.length]);
    }
  }
  const starts = [0];
  for (let i = current.indexOf('\n'); i !== -1; i = current.indexOf('\n', i + 1)) starts.push(i + 1);
  const lineOf = (index) => {
    let lo = 0;
    let hi = starts.length - 1;
    while (lo < hi) {
      const mid = (lo + hi + 1) >> 1;
      if (starts[mid] <= index) lo = mid; else hi = mid - 1;
    }
    return lo;
  };
  const wanted = new Set();
  for (const [s, t] of marks) for (let n = lineOf(s); n <= lineOf(Math.max(s, t - 1)); n += 1) wanted.add(n);
  const lines = current.split(/\r?\n/);
  return [...wanted].sort((a, b) => a - b).map((n) => [n + 1, lines[n] ?? '']);
}

function scanTarget(target, inside) {
  if (target.whole !== undefined) return findSecrets(target.whole, inside.rel);
  if (target.added !== undefined) return findSecretsInLines(target.added.map((line, i) => [i + 1, line]), inside.rel);
  let original = null;
  try { original = readFileSync(inside.abs, 'utf8'); } catch { original = null; }
  const lines = original === null ? null : scanEdits(original, target.edits);
  if (lines !== null) return findSecretsInLines(lines, inside.rel);
  return findSecrets(target.edits.map((e) => e.new).join('\n'), inside.rel);
}

export async function run({ tool, payload }) {
  const record = { hook: 'secret-guard', tool, path: null, decision: 'allow', detectors: [] };
  const { ignore, targets } = readTargets(tool, payload);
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
  return deny(tool, blocks.map((b) => guardMessage(b.rel, b.findings, kit)).join('\n\n'));
}
