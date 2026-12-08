// The secret scan of the security report (spec 0014, auth-core-security-report): the detectors of the secret guard over every
// file git tracks or would track, as `git ls-files -co --exclude-standard` lists them. A file git ignores is never opened. A file
// with a NUL byte in its first 8 KiB is scanned with the NULs removed, as the guard reads it; UTF-16 text (with or without a byte
// order mark) is decoded first. One line per finding, <path>:<line>: <detector>; never the value.
//
// Limits, because the scan runs inside an agent's turn (P3-6): a file over 1 MiB is not read (named on standard error), a
// path with a folder .git or node_modules is not read, and the scan stops after 20 seconds
// (AUTH_CORE_SCAN_LIMIT_MS, for the tests).
//
// Run from the project's root, with no argument: node <this skill's folder>/scripts/scan-tracked.mjs
// Exit 0: no finding. 1: findings. 2: it could not run, and nothing was scanned; or it stopped at the time limit.
import { spawnSync } from 'node:child_process';
import { lstatSync, readFileSync } from 'node:fs';
import { findSecrets } from './secrets.mjs';

const BINARY_PROBE = 8 * 1024;
const MAX_BYTES = 1024 * 1024;
// bin/ and obj/ are not skipped: git leaves ignored build output out already, so what is tracked there is scripts or sources (S11).
const SKIP_FOLDERS = new Set(['.git', 'node_modules']);
const LIMIT_MS = /^[0-9]+$/.test(process.env.AUTH_CORE_SCAN_LIMIT_MS ?? '') ? Number(process.env.AUTH_CORE_SCAN_LIMIT_MS) : 20_000;
const NUL = String.fromCharCode(0);

function stop(line) {
  console.error(line);
  process.exitCode = 2;
}

const ODD_CHARACTER = /[\u0000-\u001f\u007f-\u009f\u2028\u2029\ud800-\udfff\p{Cf}\p{Co}\p{Cn}]/u;

/**
 * A path as git gave it, or quoted as JSON when it holds a control, format, private-use or unassigned character, a line or
 * paragraph separator or a lone surrogate, so that one finding stays one line and nothing hides in it. The characters JSON
 * leaves as they are get a backslash-u escape, like project.mjs printable (S9).
 */
function printable(path) {
  if (!ODD_CHARACTER.test(path)) return path;
  return JSON.stringify(path).replace(/[\u007f-\u009f\u2028\u2029\ud800-\udfff\p{Cf}\p{Co}\p{Cn}]/gu,
    (ch) => Array.from({ length: ch.length }, (_, k) => '\\u' + ch.charCodeAt(k).toString(16).toUpperCase().padStart(4, '0')).join(''));
}

/** A UTF-16 text file starts with a byte order mark or has a NUL in every second byte. Returns the text, or null. */
function decodeUtf16(data) {
  const probe = data.subarray(0, BINARY_PROBE);
  if (probe.length >= 2 && probe[0] === 0xff && probe[1] === 0xfe) return data.subarray(2).toString('utf16le');
  if (probe.length >= 2 && probe[0] === 0xfe && probe[1] === 0xff) return Buffer.from(data.subarray(2)).swap16().toString('utf16le');
  const pairs = Math.floor(probe.length / 2);
  if (pairs < 2) return null;
  let evenNul = 0;
  let oddNul = 0;
  for (let i = 0; i < pairs; i += 1) {
    if (probe[2 * i] === 0) evenNul += 1;
    if (probe[2 * i + 1] === 0) oddNul += 1;
  }
  if (oddNul >= pairs * 0.4 && evenNul <= pairs * 0.05) return data.toString('utf16le');
  if (evenNul >= pairs * 0.4 && oddNul <= pairs * 0.05) return Buffer.from(data).swap16().toString('utf16le');
  return null;
}

function git(args) {
  return spawnSync('git', args, {
    encoding: 'buffer', windowsHide: true, maxBuffer: 512 * 1024 * 1024, timeout: 120_000, env: { ...process.env, LC_ALL: 'C' },
  });
}

function gitCouldNotRun(result) {
  return { error: result.error.code === 'ENOENT' ? 'git is not on the PATH' : `git could not run (${result.error.code ?? result.error.name})` };
}

function listFiles() {
  const inside = git(['rev-parse', '--is-inside-work-tree', '--show-prefix']);
  if (inside.error) return gitCouldNotRun(inside);
  if (inside.status !== 0) {
    // "not a git repository" is the one answer that means no work tree; any other failure (an unsafe directory, a damaged
    // index) is not that, and says so without git's own text.
    return { error: /not a git repository/i.test(inside.stderr.toString('utf8')) ? 'not a git work tree' : `git failed (exit ${inside.status})` };
  }
  const [answer, prefix = ''] = inside.stdout.toString('utf8').split(/\r?\n/);
  if (answer.trim() !== 'true') return { error: 'not a git work tree' };
  const result = git(['ls-files', '-co', '--exclude-standard', '-z']);
  if (result.error) return gitCouldNotRun(result);
  if (result.status !== 0) return { error: `git failed (exit ${result.status})` };
  return { files: result.stdout.toString('utf8').split(NUL).filter((path) => path !== ''), prefix: prefix.trim() };
}

function main() {
  if (process.argv.length > 2) {
    stop("usage: node scan-tracked.mjs (run it from the project's root; it takes no argument)");
    return;
  }
  const listed = listFiles();
  if (listed.error) {
    stop(`scan-tracked: ${listed.error}; nothing was scanned`);
    return;
  }
  if (listed.prefix !== '') {
    console.error(`scan-tracked: run from the folder ${printable(listed.prefix)}, not the project's root: only that folder was scanned`);
  }
  let scanned = 0;
  let binary = 0;
  let skipped = 0;
  let findings = 0;
  const deadline = Date.now() + LIMIT_MS;
  for (const [index, path] of listed.files.entries()) {
    if (Date.now() >= deadline) {
      console.error(`scan-tracked: stopped at the time limit (${LIMIT_MS} ms); ${listed.files.length - index} files were not scanned`);
      console.error(`scan-tracked: scanned ${scanned}, binary ${binary}, skipped ${skipped}, findings ${findings}`);
      process.exitCode = 2;
      return;
    }
    if (path.split('/').slice(0, -1).some((folder) => SKIP_FOLDERS.has(folder))) {
      skipped += 1; // build output or packages: not opened
      continue;
    }
    let data;
    try {
      const stat = lstatSync(path);
      if (!stat.isFile()) {
        skipped += 1; // a link or a submodule: not opened
        console.error(`scan-tracked: skipped (link or submodule): ${printable(path)}`);
        continue;
      }
      if (stat.size > MAX_BYTES) {
        skipped += 1;
        console.error(`scan-tracked: skipped (too large, over 1 MiB): ${printable(path)}`);
        continue;
      }
      data = readFileSync(path);
    } catch (error) {
      skipped += 1; // deleted from the folder (nothing to name), or unreadable
      if (error?.code !== 'ENOENT') console.error(`scan-tracked: skipped (unreadable): ${printable(path)}`);
      continue;
    }
    let text = null;
    if (data.subarray(0, BINARY_PROBE).includes(0)) {
      // Not UTF-16: scanned all the same, with the NUL bytes removed as the guard does; the count tells how many held a NUL (S11).
      text = decodeUtf16(data);
      if (text === null) binary += 1;
    }
    scanned += 1;
    for (const finding of findSecrets(text ?? data.toString('utf8'), path)) {
      findings += 1;
      console.log(`${printable(path)}:${finding.line}: ${finding.detector}`);
    }
  }
  console.error(`scan-tracked: scanned ${scanned}, binary ${binary}, skipped ${skipped}, findings ${findings}`);
  process.exitCode = findings === 0 ? 0 : 1;
}

main();
