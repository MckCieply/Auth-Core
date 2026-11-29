// Tests of the /translate procedure (spec 0019, "The skill"): every command it tells an agent to run is one the CLI accepts, and
// it holds the spec's eight steps. skill.md is read inside each test, so a missing file fails both tests, not the file's loading.
import test from 'node:test';
import assert from 'node:assert/strict';
import { join } from 'node:path';
import { readText } from '../lib/text.mjs';
import { parseArgs, COMMANDS } from '../lib/args.mjs';
import { KIT } from './helpers.mjs';

const SKILL = join(KIT, 'skill.md');
const PLACEHOLDERS = [
  ['<config>', 'i18n/config.json'],
  ['<unit>', 'pages:pricing.mdx'],
  ['<locale>', 'pl'],
  ['<reason>', 'a typo'],
];
const STEPS = [
  '## 1. Find the work',
  '## 2. Translate',
  '## 3. Review',
  '## 4. Learn',
  '## 5. Lock',
  '## 6. Report to the owner, in Polish',
  '## 7. Hand edits',
  '## 8. Remember',
];

function commandsOf(text) {
  return [...text.matchAll(/node tools\/i18n\/cli\.mjs ([^`\n]+)/g)].map((match) => match[1].trim());
}

test('skill: every command in skill.md parses', () => {
  const text = readText(SKILL);
  // every command sits in a code span that opens and closes on its own line, so commandsOf sees all of it
  for (const line of text.split('\n')) {
    for (const match of line.matchAll(/node tools\/i18n\/cli\.mjs/g)) {
      const before = (line.slice(0, match.index).match(/`/g) ?? []).length;
      const after = (line.slice(match.index).match(/`/g) ?? []).length;
      assert.ok(before % 2 === 1 && after >= 1, `a command is not inside one-line code span: ${line}`);
    }
  }
  const commands = commandsOf(text);
  assert.ok(commands.length >= 10, `only ${commands.length} commands found`);
  const seen = new Set();
  for (const command of commands) {
    let line = command;
    for (const [placeholder, value] of PLACEHOLDERS) line = line.split(placeholder).join(value);
    assert.doesNotMatch(line, /<[a-z]+>/, `an unknown placeholder in: ${command}`);
    const argv = (line.match(/"[^"]*"|\S+/g) ?? []).map((token) => token.replace(/^"(.*)"$/, '$1'));
    let parsed;
    assert.doesNotThrow(() => {
      parsed = parseArgs(argv);
    }, command);
    seen.add(parsed.command);
  }
  assert.deepEqual([...seen].sort(), Object.keys(COMMANDS).sort());
});

test('skill: skill.md holds the eight steps of the spec', () => {
  const text = readText(SKILL);
  assert.deepEqual(text.split('\n').filter((line) => /^## \d\./.test(line)), STEPS);
  assert.match(text, /both `edited` and `stale` is not locked here/, 'skill.md states the rule for a unit both edited and stale');
  for (const phrase of ['commits nothing', '/translate learn', '--back <locale>', 'git cat-file blob', 'ownerLocales']) {
    assert.ok(text.includes(phrase), `skill.md says ${phrase}`);
  }
});
