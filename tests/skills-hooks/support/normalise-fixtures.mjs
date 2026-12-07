// node tests/skills-hooks/support/normalise-fixtures.mjs <recordings folder> <fixtures folder>
// Turns the recording hook's files into fixtures (spec 0014): every field name, the nesting and the type of every value are
// kept; local data is replaced by fixed text. <recordings>/CONTEXT.json, written by the recording script, names the tool, its
// version, the date, the project folder, the home folders, and the user and host names.
import { mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';

const BACKSLASH = String.fromCharCode(92);
const [recordings, output] = process.argv.slice(2);
const context = JSON.parse(readFileSync(join(recordings, 'CONTEXT.json'), 'utf8'));
const UUID = /[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/gi;
const EMAIL = /[^\s@"'<>]+@[^\s@"'<>]+\.[A-Za-z]{2,}/g;
const TIME = /\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|[+-]\d{2}:\d{2})?/g;

/**
 * Every written form of a folder: back and forward slashes, both drive-letter cases, the /c/... form of Git Bash. Not exported:
 * this file is a command that runs on load, never a module to import (P1-16).
 */
function forms(path) {
  const forward = path.split(BACKSLASH).join('/').replace(/\/+$/, '');
  const msys = /^\/([A-Za-z])(\/.*)?$/.exec(forward);
  const windows = msys ? `${msys[1]}:${msys[2] ?? ''}` : forward;
  const drive = /^([A-Za-z]):(.*)$/.exec(windows);
  const list = new Set([forward]);
  if (drive) {
    for (const letter of [drive[1].toLowerCase(), drive[1].toUpperCase()]) {
      list.add(`${letter}:${drive[2]}`);
      list.add(`${letter}:${drive[2].split('/').join(BACKSLASH)}`);
      list.add(`/${letter}${drive[2]}`);
    }
  }
  return [...list];
}

const replacements = [
  ...forms(context.project).map((f) => [f, '/__PROJECT__']),
  ...context.homes.flatMap((home) => forms(home).map((f) => [f, '/__HOME__'])),
].sort((a, b) => b[0].length - a[0].length);
const names = context.names.filter((name) => typeof name === 'string' && name.length >= 3);

function normaliseString(key, value) {
  if (key === 'transcript_path') return '/__TRANSCRIPT__';
  if (key === 'session_id' || key === 'tool_use_id') return '__ID__';
  let text = value;
  for (const [from, to] of replacements) text = text.split(from).join(to);
  text = text.replace(/(\/__(?:PROJECT|HOME)__)([^\s"'*]*)/g, (_, head, tail) => head + tail.split(BACKSLASH).join('/'));
  text = text.replace(UUID, '__ID__').replace(EMAIL, '__EMAIL__').replace(TIME, '__TIME__');
  for (const name of names) text = text.replace(new RegExp(name.replace(/[.*+?^${}()|[\]\\]/g, '\\$&'), 'gi'), '__USER__');
  return text;
}

function normalise(value, key = '') {
  if (typeof value === 'string') return normaliseString(key, value);
  if (Array.isArray(value)) return value.map((item) => normalise(item, key));
  if (value !== null && typeof value === 'object') return Object.fromEntries(Object.entries(value).map(([k, v]) => [k, normalise(v, k)]));
  return value;
}

mkdirSync(output, { recursive: true });
for (const old of readdirSync(output).filter((f) => f.endsWith('.json'))) rmSync(join(output, old));
const cases = new Set();
for (const file of readdirSync(recordings).filter((f) => f.endsWith('.json') && f !== 'CONTEXT.json').sort()) {
  const record = JSON.parse(readFileSync(join(recordings, file), 'utf8'));
  const payload = JSON.parse(record.stdin);
  cases.add(record.case);
  const fixture = { _tool: context.tool, _case: record.case, _event: payload.hook_event_name ?? record.event, _verified: true, payload: normalise(payload) };
  writeFileSync(join(output, file), JSON.stringify(fixture, null, 2) + '\n');
}
writeFileSync(join(output, 'RECORDED.json'), JSON.stringify({ tool: context.tool, version: context.version, date: context.date, cases: [...cases].sort() }, null, 2) + '\n');
for (const file of readdirSync(output).sort()) console.log(file);
