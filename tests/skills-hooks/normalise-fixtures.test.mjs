// The normaliser on a fabricated recording that holds every written form of local data the review of Task 5 found, so that a miss
// is seen here, for free, and not on the paid recording (spec 0014). No login, no claude.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { spawnSync } from 'node:child_process';
import { REPO } from './support/testkit.mjs';
import { LOCAL_DATA } from './support/fixtures.mjs';

const SCRIPT = join(REPO, 'tests', 'skills-hooks', 'support', 'normalise-fixtures.mjs');
const BACKSLASH = String.fromCharCode(92);
const win = (forward) => forward.split('/').join(BACKSLASH);

const PROJECT = 'C:/Users/Jdoe/AppData/Local/Temp/tmp.k3f/run/project';
const HOME = 'C:/Users/Jdoe/AppData/Local/Temp/tmp.k3f/run/home';
const REAL_HOME = 'C:/Users/Jdoe';
const SHORT_PROJECT = 'C:/Users/JDOE~1/AppData/Local/Temp/tmp.k3f/run/project';
const CONTEXT = {
  tool: 'claude', version: '9.9.9 (Claude Code)', date: '2026-12-07', project: PROJECT, project_aliases: [SHORT_PROJECT],
  homes: [HOME, REAL_HOME, 'C:/Users/JDOE~1'], names: ['Jdoe', 'JDOE-PC'],
};

/** [label, input, expected]: every form must come out as the fixed text. */
const PROBES = [
  ['native path', `${win(PROJECT)}${BACKSLASH}note.txt`, '/__PROJECT__/note.txt'],
  ['upper-case path', `${win(PROJECT).toUpperCase()}${BACKSLASH}y.txt`, '/__PROJECT__/y.txt'],
  ['lower-case path', `${win(PROJECT).toLowerCase()}${BACKSLASH}x.txt`, '/__PROJECT__/x.txt'],
  ['forward path', `${PROJECT}/z.txt`, '/__PROJECT__/z.txt'],
  ['Git Bash path', `/c/Users/Jdoe/AppData/Local/Temp/tmp.k3f/run/project/m.txt`, '/__PROJECT__/m.txt'],
  ['path inside JSON text', JSON.stringify({ file_path: `${win(PROJECT)}${BACKSLASH}a.txt` }), '{"file_path":"/__PROJECT__/a.txt"}'],
  ['URL-encoded path', `path=${encodeURIComponent(win(PROJECT))}%5Cb.txt`, 'path=/__PROJECT__/b.txt'],
  ['8.3 path of the project', `${win(SHORT_PROJECT)}${BACKSLASH}s.txt`, '/__PROJECT__/s.txt'],
  ['8.3 path of the home', `${win('C:/Users/JDOE~1')}${BACKSLASH}notes`, '/__HOME__/notes'],
  ['home folder', `${win(REAL_HOME)}${BACKSLASH}.claude${BACKSLASH}x`, '/__HOME__/.claude/x'],
  ['run home folder', `${HOME}/.claude/projects`, '/__HOME__/.claude/projects'],
  ['user and host name as words', 'hello JDOE-PC and jdoe, jdoes and xjdoe stay', 'hello __USER__ and __USER__, jdoes and xjdoe stay'],
  ['e-mail address', 'mail a.b@corp.example now', 'mail __EMAIL__ now'],
  ['UUID', 'id 123e4567-e89b-12d3-a456-426614174000 here', 'id __ID__ here'],
  ['ISO date-time', 'at 2026-12-07T10:11:12.123Z ok', 'at __TIME__ ok'],
  ['date only', 'on 2026-12-07 ok', 'on __TIME__ ok'],
  ['API ids', 'toolu_01ABCdef and msg_01XYZ', '__ID__ and __ID__'],
];

function normalise({ context = CONTEXT, payloads, extra = () => {} }) {
  const root = mkdtempSync(join(tmpdir(), 'norm-test-'));
  const recordings = join(root, 'recordings');
  const output = join(root, 'out');
  mkdirSync(recordings);
  writeFileSync(join(recordings, 'CONTEXT.json'), JSON.stringify(context));
  payloads.forEach((payload, index) => {
    const event = index % 2 === 0 ? 'pre' : 'post';
    const stdin = typeof payload === 'string' ? payload : JSON.stringify(payload);
    writeFileSync(join(recordings, `write-${event}-${index + 1}.json`), JSON.stringify({ case: 'write', event, argv: [], cwd: win(PROJECT), env_names: [], node: 'v0', stdin }));
  });
  extra(recordings);
  const result = spawnSync(process.execPath, [SCRIPT, recordings, output], { encoding: 'utf8' });
  const read = (name) => JSON.parse(readFileSync(join(output, name), 'utf8'));
  return { ...result, output, read, files: () => readdirSync(output).sort(), done: () => rmSync(root, { recursive: true, force: true }) };
}

const payloadOf = () => ({
  session_id: 'abc', transcript_path: `${win(HOME)}${BACKSLASH}t.jsonl`, cwd: win(PROJECT), hook_event_name: 'PreToolUse', tool_name: 'Write',
  tool_use_id: 'toolu_01ABC', request_id: 'req-abc',
  tool_input: Object.fromEntries(PROBES.map(([label, input]) => [label, input])),
  keyed: { [`${win(PROJECT)}${BACKSLASH}k.txt`]: 1 },
  timestamp: 1765100000000, created_at: 'yesterday', count: 3, flag: true, nothing: null, list: [1, 'x', { a: 1 }],
});

test('every written form of local data comes out as the fixed text, and the types and field names stay', () => {
  const run = normalise({ payloads: [payloadOf()] });
  try {
    assert.equal(run.status, 0, run.stderr);
    const { payload } = run.read('write-pre-1.json');
    for (const [label, , expected] of PROBES) assert.equal(payload.tool_input[label], expected, label);
    assert.deepEqual(Object.keys(payload.tool_input), PROBES.map(([label]) => label));
    assert.deepEqual(payload.keyed, { '/__PROJECT__/k.txt': 1 }, 'an object key that holds a path');
    assert.deepEqual([payload.session_id, payload.tool_use_id, payload.request_id, payload.transcript_path, payload.cwd],
      ['__ID__', '__ID__', '__ID__', '/__TRANSCRIPT__', '/__PROJECT__']);
    assert.deepEqual([payload.timestamp, payload.created_at], [0, '__TIME__'], 'a time keeps its type');
    assert.deepEqual([payload.count, payload.flag, payload.nothing, payload.list], [3, true, null, [1, 'x', { a: 1 }]]);
    assert.equal(payload.tool_name, 'Write');
  } finally { run.done(); }
});

test('the output holds nothing the local-data patterns find, and the header says what was recorded', () => {
  const run = normalise({ payloads: [payloadOf(), payloadOf()] });
  try {
    assert.equal(run.status, 0, run.stderr);
    assert.deepEqual(run.files(), ['RECORDED.json', 'write-post-2.json', 'write-pre-1.json']);
    assert.equal(run.stdout.trim().split(/\r?\n/).length, 3, 'lists the three files');
    for (const name of run.files()) {
      const text = readFileSync(join(run.output, name), 'utf8');
      for (const [what, pattern] of LOCAL_DATA) assert.ok(!pattern.test(text), `${name} holds ${what}`);
      assert.ok(!/(?<![a-z0-9_])jdoe(?![a-z0-9_])/i.test(text), `${name} holds the user name`);
    }
    assert.deepEqual(run.read('RECORDED.json'), { tool: 'claude', version: '9.9.9 (Claude Code)', date: '2026-12-07', cases: ['write'] });
    const fixture = run.read('write-pre-1.json');
    assert.deepEqual([fixture._tool, fixture._case, fixture._event, fixture._verified], ['claude', 'write', 'PreToolUse', true]);
  } finally { run.done(); }
});

test('a leftover 8.3 name is replaced, so a miss is loud and not silent', () => {
  const run = normalise({ payloads: [{ hook_event_name: 'PreToolUse', note: `D:${BACKSLASH}ZZZZZZ~1${BACKSLASH}q` }] });
  try {
    assert.equal(run.status, 0, run.stderr);
    const { payload } = run.read('write-pre-1.json');
    assert.ok(!payload.note.includes('~1'), payload.note);
    assert.ok(LOCAL_DATA.some(([, pattern]) => pattern.test(payload.note)), 'fixtures.test.mjs still sees the drive-letter path');
  } finally { run.done(); }
});

test('the values kept as they were are listed for the reviewer, and replaced ones are not', () => {
  const run = normalise({ payloads: [payloadOf()] });
  try {
    assert.equal(run.status, 0, run.stderr);
    const line = run.stderr.split(/\r?\n/).find((l) => l.includes('values kept as they were')) ?? '';
    assert.match(line, /\btool_name\b/);
    assert.match(line, /\bcount\b/);
    assert.doesNotMatch(line, /\bsession_id\b/);
    assert.doesNotMatch(line, /\btimestamp\b/);
  } finally { run.done(); }
});

test('an empty project folder, a user name that is a word of the fixtures, and input that is not JSON all fail', () => {
  for (const [label, options, pattern] of [
    ['empty project', { context: { ...CONTEXT, project: '' }, payloads: [payloadOf()] }, /no project folder/],
    ['one-character project', { context: { ...CONTEXT, project: '/' }, payloads: [payloadOf()] }, /no project folder/],
    ['a user named like the tool', { context: { ...CONTEXT, names: ['write'] }, payloads: [payloadOf()] }, /equals a word the fixtures need.*Edit "names" in CONTEXT\.json of the kept recordings folder.*no second paid run/],
    ['a user named like a field', { context: { ...CONTEXT, names: ['Tool_Input'] }, payloads: [payloadOf()] }, /equals a word the fixtures need.*Edit "names" in CONTEXT\.json of the kept recordings folder.*no second paid run/],
    ['input that is not JSON', { payloads: ['not json'] }, /not JSON/],
  ]) {
    const run = normalise(options);
    try {
      assert.equal(run.status, 1, `${label}: ${run.stderr}`);
      assert.match(run.stderr, pattern, label);
    } finally { run.done(); }
  }
});

test('an empty home folder does not put the marker between every character', () => {
  const run = normalise({ context: { ...CONTEXT, homes: ['', '/'] }, payloads: [{ hook_event_name: 'PreToolUse', text: 'plain words' }] });
  try {
    assert.equal(run.status, 0, run.stderr);
    assert.equal(run.read('write-pre-1.json').payload.text, 'plain words');
  } finally { run.done(); }
});
