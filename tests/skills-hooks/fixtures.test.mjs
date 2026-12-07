// No fixture holds local data; every hand-written fixture says where it comes from and that it is not verified (spec 0014).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { homedir, hostname, userInfo } from 'node:os';
import { join } from 'node:path';
import { REPO } from './support/testkit.mjs';
import { LOCAL_DATA } from './support/fixtures.mjs';

const FIXTURES = join(REPO, 'tests', 'skills-hooks', 'fixtures');
const BACKSLASH = String.fromCharCode(92);
const escapeRegExp = (text) => text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');

/** One folder per tool; a stray file in fixtures/ is a failure, and so is a folder without a fixture. */
function files() {
  const found = [];
  for (const entry of readdirSync(FIXTURES, { withFileTypes: true })) {
    assert.ok(entry.isDirectory(), `fixtures/${entry.name} is not a folder`);
    const tool = entry.name;
    const jsons = readdirSync(join(FIXTURES, tool)).filter((f) => f.endsWith('.json'));
    assert.ok(jsons.some((f) => f !== 'RECORDED.json'), `fixtures/${tool} holds no fixture`);
    for (const f of jsons) found.push({ tool, f, path: join(FIXTURES, tool, f) });
  }
  return found;
}

/** The user name, the host name and the home folder of the machine that runs the test, in every slash form. */
function ofThisMachine() {
  const found = [];
  const usable = (text) => text.length >= 3 && !/^(?:user|test|root|admin)$/i.test(text);
  for (const [what, name] of [['the user name', userInfo().username], ['the host name', hostname()]]) {
    if (usable(name)) found.push([what, new RegExp(`(?<![A-Za-z0-9_])${escapeRegExp(name)}(?![A-Za-z0-9_])`, 'i')]);
  }
  const home = homedir();
  if (home.length >= 3) {
    const forward = home.split(BACKSLASH).join('/');
    const drive = /^([A-Za-z]):(.*)$/.exec(forward);
    const spellings = [home, forward, forward.split('/').join(BACKSLASH + BACKSLASH), encodeURIComponent(home), encodeURIComponent(forward)];
    if (drive) spellings.push(`/${drive[1]}${drive[2]}`);
    for (const spelling of spellings) found.push([`the home folder as ${spelling.length} characters`, new RegExp(escapeRegExp(spelling), 'i')]);
  }
  return found;
}

test('no fixture holds local data', () => {
  const local = [...LOCAL_DATA, ...ofThisMachine()];
  for (const { path } of files()) {
    const text = readFileSync(path, 'utf8');
    for (const [what, pattern] of local) assert.ok(!pattern.test(text), `${path} holds ${what}`);
  }
});

test('the Claude Code fixtures are recorded; every other fixture is hand-written and says so', () => {
  const recorded = join(FIXTURES, 'claude', 'RECORDED.json');
  assert.ok(existsSync(recorded), 'run scripts/record-claude-hook-fixtures.sh');
  const header = JSON.parse(readFileSync(recorded, 'utf8'));
  assert.ok(Array.isArray(header.cases) && header.cases.length > 0, 'RECORDED.json lists no case');
  const seen = new Set();
  for (const { tool, f, path } of files()) {
    if (f === 'RECORDED.json') continue;
    const fixture = JSON.parse(readFileSync(path, 'utf8'));
    assert.equal(fixture._tool, tool, path);
    assert.equal(typeof fixture._case, 'string', `${path}: _case`);
    assert.equal(typeof fixture._event, 'string', `${path}: _event`);
    assert.ok(fixture.payload !== null && typeof fixture.payload === 'object', `${path}: payload`);
    if (tool === 'claude') {
      assert.equal(fixture._verified, true, path);
      assert.ok(header.cases.includes(fixture._case), `${path}: case ${fixture._case} is not in RECORDED.json`);
      seen.add(fixture._case);
    } else {
      assert.equal(fixture._verified, false, path);
      assert.match(fixture._source, /^https:\/\//, path);
    }
  }
  for (const name of header.cases) assert.ok(seen.has(name), `RECORDED.json names case ${name}, but no fixture file has it`);
});
