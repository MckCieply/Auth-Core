// Runs every *.test.mjs file of this folder with Node's test runner. The list is built here and passed as absolute paths,
// because a folder or a glob argument behaves differently on Node 20 and 24 and under PowerShell (spec 0014).
// Arguments, when given, keep only the files whose file name contains one of them: node tests/skills-hooks/run.mjs secrets.
// The name, not the full path: a worktree folder named like a filter word would select every file (P1-18).
import { readdirSync } from 'node:fs';
import { basename, dirname, join } from 'node:path';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));
const files = readdirSync(here).filter((name) => name.endsWith('.test.mjs')).sort().map((name) => join(here, name));
const only = process.argv.slice(2);
const chosen = only.length === 0 ? files : files.filter((file) => only.some((part) => basename(file).includes(part)));
if (chosen.length === 0) {
  console.error('run.mjs: no *.test.mjs file matched');
  process.exit(1);
}

const result = spawnSync(process.execPath, ['--test', '--test-concurrency=1', ...chosen], { stdio: 'inherit' });
process.exit(result.status ?? 1);
