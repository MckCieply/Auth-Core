// node tests/skills-hooks/support/normalise-fixtures.mjs <recordings folder> <fixtures folder>
// Turns the recording hook's files into fixtures (spec 0014): every field name, the nesting and the type of every value are
// kept; local data is replaced by fixed text. <recordings>/CONTEXT.json, written by the recording script, names the tool, its
// version, the date, the project folder (and its 8.3 spellings), the home folders, and the user and host names.
// Not a module: it runs on load (P1-16). tests/skills-hooks/normalise-fixtures.test.mjs runs it on a fabricated recording.
import { mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';

const BACKSLASH = String.fromCharCode(92);
const [recordings, output] = process.argv.slice(2);

function fail(message) {
  console.error(`normalise-fixtures: ${message}`);
  process.exit(1);
}

const context = JSON.parse(readFileSync(join(recordings, 'CONTEXT.json'), 'utf8'));
if (typeof context.project !== 'string' || context.project.trim().length < 2) fail('CONTEXT.json holds no project folder');

const UUID = /[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/gi;
const API_ID = /\b(?:toolu|msg|req|srvtoolu)_[A-Za-z0-9]+\b/g;
const EMAIL = /[^\s@"'<>]+@[^\s@"'<>]+\.[A-Za-z]{2,}/g;
const TIME = /\d{4}-\d{2}-\d{2}(?:T\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|[+-]\d{2}:\d{2})?)?/g;
const SHORT_NAME = /[A-Za-z0-9_]{1,8}~\d+/g;
const TIME_KEY = /^(?:timestamp|time|date|datetime)$|(?:_at|_time|_date|_timestamp|At|Time|Date|Timestamp)$/;
const ID_KEY = /(?:^|_)id$|Id$/;
/** Words the fixtures need: a user or host name that equals one of them would rewrite the fixtures' own text. */
const NEEDED_WORDS = ['write', 'edit', 'multiedit', 'read', 'test', 'user', 'note', 'new', 'text', 'project', 'home', 'claude', 'bash',
  'default', 'pretooluse', 'posttooluse', 'file', 'path', 'content', 'input'];

const escapeRegExp = (text) => text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');

/**
 * Every written form of a folder: back and forward slashes, doubled backslashes (a path inside JSON text), URL-encoded, the
 * /c/... form of Git Bash. A path with a drive letter is matched whatever its case (Windows does not care); a POSIX path is not.
 * Not exported: this file is a command that runs on load, never a module to import (P1-16).
 */
function forms(path) {
  if (typeof path !== 'string') return [];
  const forward = path.split(BACKSLASH).join('/').replace(/\/+$/, '');
  if (forward.length < 2) return [];
  const msys = /^\/([A-Za-z])(\/.*)?$/.exec(forward);
  const windows = msys ? `${msys[1]}:${msys[2] ?? ''}` : forward;
  const drive = /^([A-Za-z]):(.*)$/.exec(windows);
  const spellings = new Set([forward]);
  if (drive) {
    const [, letter, rest] = drive;
    spellings.add(`${letter}:${rest}`);
    spellings.add(`${letter}:${rest.split('/').join(BACKSLASH)}`);
    spellings.add(`${letter}:${rest.split('/').join(BACKSLASH + BACKSLASH)}`);
    spellings.add(`/${letter}${rest}`);
  }
  for (const spelling of [...spellings]) spellings.add(encodeURIComponent(spelling));
  return [...spellings].map((text) => ({ text, insensitive: Boolean(drive) || text.includes('%') }));
}

function replacementsFor(paths, placeholder) {
  return paths.flatMap(forms).map(({ text, insensitive }) => ({ text, to: placeholder, regex: new RegExp(escapeRegExp(text), insensitive ? 'gi' : 'g') }));
}

const replacements = [
  ...replacementsFor([context.project, ...(context.project_aliases ?? [])], '/__PROJECT__'),
  ...replacementsFor(context.homes ?? [], '/__HOME__'),
].sort((a, b) => b.text.length - a.text.length);

const names = [...new Set((context.names ?? []).filter((name) => typeof name === 'string' && name.trim().length >= 2).map((name) => name.trim()))]
  .sort((a, b) => b.length - a.length);
const nameExpressions = names.map((name) => new RegExp(`(?<![A-Za-z0-9_])${escapeRegExp(name)}(?![A-Za-z0-9_])`, 'gi'));

function collectWords(value, words, key = '') {
  if (Array.isArray(value)) value.forEach((item) => collectWords(item, words, key));
  else if (value !== null && typeof value === 'object') {
    for (const [k, v] of Object.entries(value)) {
      words.add(k.toLowerCase());
      collectWords(v, words, k);
    }
  } else if (typeof value === 'string' && ['tool_name', 'toolName', 'hook_event_name', 'permission_mode'].includes(key)) words.add(value.toLowerCase());
}

const kept = new Set();

function normaliseString(key, value) {
  if (key === 'transcript_path') return '/__TRANSCRIPT__';
  if (key === 'session_id' || key === 'tool_use_id' || ID_KEY.test(key)) return '__ID__';
  if (TIME_KEY.test(key)) return '__TIME__';
  let text = value;
  for (const { regex, to } of replacements) text = text.replace(regex, to);
  text = text.replace(/(\/__(?:PROJECT|HOME)__)([^\s"'*]*)/g, (_, head, tail) => head + tail.replace(/(?:\\|%5C|%2F)+/gi, '/'));
  text = text.replace(UUID, '__ID__').replace(API_ID, '__ID__').replace(EMAIL, '__EMAIL__').replace(TIME, '__TIME__').replace(SHORT_NAME, '__USER__');
  for (const expression of nameExpressions) text = text.replace(expression, '__USER__');
  return text;
}

function normaliseLeaf(key, value) {
  let result = value;
  if (typeof value === 'string') result = normaliseString(key, value);
  else if (typeof value === 'number' && TIME_KEY.test(key)) result = 0;
  if (result === value && key !== '') kept.add(key);
  return result;
}

function normalise(value, key = '') {
  if (Array.isArray(value)) return value.map((item) => normalise(item, key));
  if (value !== null && typeof value === 'object') {
    return Object.fromEntries(Object.entries(value).map(([k, v]) => [normaliseString('', k), normalise(v, k)]));
  }
  return normaliseLeaf(key, value);
}

const records = readdirSync(recordings).filter((f) => f.endsWith('.json') && f !== 'CONTEXT.json').sort().map((file) => {
  const record = JSON.parse(readFileSync(join(recordings, file), 'utf8'));
  let payload;
  try { payload = JSON.parse(record.stdin); } catch { fail(`${file}: standard input of the hook is not JSON`); }
  return { file, record, payload };
});

const words = new Set(NEEDED_WORDS);
for (const { payload } of records) collectWords(payload, words);
for (const name of names) {
  if (words.has(name.toLowerCase())) fail(`the user or host name "${name}" equals a word the fixtures need. Edit "names" in CONTEXT.json of the kept recordings folder (the recording script prints its path) and run this command again; no second paid run is needed`);
}

mkdirSync(output, { recursive: true });
for (const old of readdirSync(output).filter((f) => f.endsWith('.json'))) rmSync(join(output, old));
const cases = new Set();
for (const { file, record, payload } of records) {
  cases.add(record.case);
  const fixture = { _tool: context.tool, _case: record.case, _event: payload.hook_event_name ?? record.event, _verified: true, payload: normalise(payload) };
  writeFileSync(join(output, file), JSON.stringify(fixture, null, 2) + '\n');
}
writeFileSync(join(output, 'RECORDED.json'), JSON.stringify({ tool: context.tool, version: context.version, date: context.date, cases: [...cases].sort() }, null, 2) + '\n');
for (const file of readdirSync(output).sort()) console.log(file);
console.error(`normalise-fixtures: values kept as they were, under these field names (read them in the diff): ${[...kept].sort().join(', ')}`);
