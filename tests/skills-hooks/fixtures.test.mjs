// No fixture holds local data; every hand-written fixture says where it comes from and that it is not verified (spec 0014).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { REPO } from './support/testkit.mjs';

const FIXTURES = join(REPO, 'tests', 'skills-hooks', 'fixtures');
const LOCAL = [
  ['a drive-letter path', /\b[A-Za-z]:[\\/]/],
  ['/Users/', /\/Users\//i],
  ['/home/', /\/home\//],
  ['an @ address', /[^\s@"]+@[^\s@"]+\.[A-Za-z]{2,}/],
  ['a UUID', /[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/i],
];

function files() {
  return readdirSync(FIXTURES).flatMap((tool) => readdirSync(join(FIXTURES, tool)).filter((f) => f.endsWith('.json')).map((f) => ({ tool, f, path: join(FIXTURES, tool, f) })));
}

test('no fixture holds local data', () => {
  for (const { path } of files()) {
    const text = readFileSync(path, 'utf8');
    for (const [what, pattern] of LOCAL) assert.ok(!pattern.test(text), `${path} holds ${what}`);
  }
});

test('the Claude Code fixtures are recorded; every other fixture is hand-written and says so', () => {
  assert.ok(existsSync(join(FIXTURES, 'claude', 'RECORDED.json')), 'run scripts/record-claude-hook-fixtures.sh');
  for (const { tool, f, path } of files()) {
    if (f === 'RECORDED.json') continue;
    const fixture = JSON.parse(readFileSync(path, 'utf8'));
    assert.equal(fixture._tool, tool, path);
    if (tool === 'claude') {
      assert.equal(fixture._verified, true, path);
    } else {
      assert.equal(fixture._verified, false, path);
      assert.match(fixture._source, /^https:\/\//, path);
    }
  }
});
