// The recording hook of scripts/record-claude-hook-fixtures.sh: it records, never prints, never fails, never overwrites (spec 0014).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { spawn, spawnSync } from 'node:child_process';
import { REPO } from './support/testkit.mjs';

const HOOK = join(REPO, 'tests', 'skills-hooks', 'support', 'record-hook.mjs');

function folder() {
  return mkdtempSync(join(tmpdir(), 'record-hook-'));
}

const send = (out, event, input) => spawnSync(process.execPath, [HOOK, '--out', out, '--event', event], { input, encoding: 'utf8' });

test('it writes <case>-<event>-<n>.json with the input, prints nothing and exits 0', () => {
  const out = folder();
  try {
    writeFileSync(join(out, 'CASE'), 'write');
    const first = send(out, 'pre', '{"tool_name":"Write"}');
    const second = send(out, 'pre', '{"tool_name":"Edit"}');
    for (const result of [first, second]) assert.deepEqual([result.status, result.stdout, result.stderr], [0, '', '']);
    assert.deepEqual(readdirSync(out).filter((f) => f.endsWith('.json')).sort(), ['write-pre-1.json', 'write-pre-2.json']);
    const record = JSON.parse(readFileSync(join(out, 'write-pre-1.json'), 'utf8'));
    assert.deepEqual([record.case, record.event, record.stdin], ['write', 'pre', '{"tool_name":"Write"}']);
    assert.ok(Array.isArray(record.env_names) && !('env' in record), 'only the names of the environment variables');
  } finally { rmSync(out, { recursive: true, force: true }); }
});

test('a case name or event with path characters is not used in a file name', () => {
  const out = folder();
  try {
    writeFileSync(join(out, 'CASE'), '../../escape');
    const result = send(out, 'pre/../x', '{}');
    assert.equal(result.status, 0);
    assert.deepEqual(readdirSync(out).filter((f) => f.endsWith('.json')), ['unknown-unknown-1.json']);
  } finally { rmSync(out, { recursive: true, force: true }); }
});

test('hooks that run at the same time each keep their own file', async () => {
  const out = folder();
  try {
    writeFileSync(join(out, 'CASE'), 'multiedit');
    const runs = Array.from({ length: 6 }, (_, index) => new Promise((resolve) => {
      const child = spawn(process.execPath, [HOOK, '--out', out, '--event', 'pre'], { stdio: ['pipe', 'ignore', 'ignore'] });
      child.on('close', resolve);
      child.stdin.end(JSON.stringify({ index }));
    }));
    await Promise.all(runs);
    const files = readdirSync(out).filter((f) => f.endsWith('.json'));
    assert.equal(files.length, 6, files.join(', '));
    const indexes = files.map((f) => JSON.parse(JSON.parse(readFileSync(join(out, f), 'utf8')).stdin).index).sort();
    assert.deepEqual(indexes, [0, 1, 2, 3, 4, 5]);
  } finally { rmSync(out, { recursive: true, force: true }); }
});

test('a file that is already there is never overwritten: the next free number is taken', () => {
  const out = folder();
  try {
    writeFileSync(join(out, 'CASE'), 'write');
    // One file with the prefix, so the count says 2; number 2 is taken by a hook that ran at the same time.
    writeFileSync(join(out, 'write-pre-2.json'), 'KEEP');
    assert.equal(send(out, 'pre', '{}').status, 0);
    assert.equal(readFileSync(join(out, 'write-pre-2.json'), 'utf8'), 'KEEP');
    assert.ok(readdirSync(out).includes('write-pre-3.json'));
  } finally { rmSync(out, { recursive: true, force: true }); }
});

test('an unusable output folder still exits 0 and prints nothing', () => {
  const result = send(join(tmpdir(), 'record-hook-does-not-exist', 'x'), 'pre', '{}');
  assert.deepEqual([result.status, result.stdout, result.stderr], [0, '', '']);
});
