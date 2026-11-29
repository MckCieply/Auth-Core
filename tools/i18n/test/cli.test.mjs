// The end-to-end test of spec 0019 (criterion 2): status, check, context, lock, confirm and remember on a temporary copy of
// test/fixture/, compared with test/fixture/expected/. Every command runs with its cwd in the copy, so paths in its output are
// relative to the copy, and the test does not depend on the cwd it was started from. The fixture itself is never written.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { readText, sha256, gitBlob } from '../lib/text.mjs';
import { getPointer } from '../lib/units.mjs';
import { serialiseLock } from '../lib/lock.mjs';
import { FIXTURE, copyFixture, removeProject, runCli, gitInit, writeFile, snapshot, readExpected, lines } from './helpers.mjs';

const TOKEN = /^<(sha256|blob):([^#>]+)(#[^>]*)?>$/;

// Replaces "<sha256:rel>", "<sha256:rel#/pointer>" and "<blob:rel>" in the expected lock with the hashes of the copy's files.
function resolveTokens(value, root) {
  if (Array.isArray(value)) return value.map((item) => resolveTokens(item, root));
  if (value !== null && typeof value === 'object') {
    return Object.fromEntries(Object.entries(value).map(([key, item]) => [key, resolveTokens(item, root)]));
  }
  const match = typeof value === 'string' ? TOKEN.exec(value) : null;
  if (!match) return value;
  const [, kind, rel, pointer] = match;
  const text = readText(join(root, rel));
  if (kind === 'blob') return gitBlob(text);
  if (pointer === undefined) return sha256(text);
  const found = getPointer(JSON.parse(text), pointer.slice(1));
  assert.ok(found.found && typeof found.value === 'string', `${rel}${pointer} is a string`);
  return sha256(found.value);
}

function replaceIn(root, rel, from, to) {
  const before = readText(join(root, rel));
  const after = before.replace(from, to);
  assert.notEqual(after, before, `${rel} holds ${from}`);
  writeFile(root, rel, after);
}

test('e2e: status, check, context, lock, confirm and remember on the fixture match the expected files', () => {
  const fixtureBefore = snapshot(FIXTURE);
  const root = copyFixture();
  const run = (...args) => runCli([...args, '--config', 'i18n/config.json'], root);
  const expectOut = (result, code, name) => assert.deepEqual(result, { code, out: readExpected(name), err: '' }, name);
  const lockFile = join(root, 'i18n', 'i18n.lock.json');
  try {
    gitInit(root);

    // 1. The fixture as committed: every pl unit locked and fresh, no de translation.
    expectOut(run('status'), 0, 'status-1.txt');
    expectOut(run('check'), 1, 'check-1.txt');

    // 2. An English sentence changes (pricing goes stale) and a Polish card title is edited by hand (compare is edited).
    replaceIn(root, 'docs/pricing.mdx', 'One price per product, for any number of users.', 'One price per product, whatever the number of users.');
    replaceIn(root, 'docs/pl/compare.mdx', '<Card title="Twoje dane, Twój serwer">', '<Card title="Twój serwer, Twoje dane">');
    assert.deepEqual(run('check', '--no-lock', '--locale', 'pl'), { code: 0, out: lines('i18n check: ok'), err: '' });
    expectOut(run('status'), 0, 'status-2.txt');
    expectOut(run('check'), 1, 'check-2.txt');

    // 3. The context of the stale unit: the texts are compared with the files, the rest with the expected bundle.
    const context = run('context', 'pages:pricing.mdx', 'pl');
    assert.equal(context.code, 0);
    const bundle = JSON.parse(context.out);
    assert.equal(bundle.english, readText(join(root, 'docs', 'pricing.mdx')));
    assert.equal(bundle.englishThen, readText(join(FIXTURE, 'docs', 'pricing.mdx')));
    assert.equal(bundle.translation, readText(join(root, 'docs', 'pl', 'pricing.mdx')));
    const expectedContext = JSON.parse(readExpected('context-pricing-pl.json'));
    const tokened = { ...bundle, english: '<english>', englishThen: '<englishThen>', translation: '<translation>' };
    assert.deepEqual(Object.keys(tokened), Object.keys(expectedContext));
    assert.deepEqual(tokened, expectedContext);

    // 4. A number changed in the Polish: lock refuses and leaves the lock file byte-identical (criterion 3).
    const lockBytes = readFileSync(lockFile);
    replaceIn(root, 'docs/pl/pricing.mdx', '**490 EUR**', '**450 EUR**');
    expectOut(run('lock', 'pages:pricing.mdx', 'pl'), 1, 'lock-refused.txt');
    assert.deepEqual(readFileSync(lockFile), lockBytes);
    replaceIn(root, 'docs/pl/pricing.mdx', '**450 EUR**', '**490 EUR**');

    // 5. Lock everything, relock the hand edit as a human's, confirm a punctuation-only English edit.
    expectOut(run('lock', '--all', '--all', '--date', '2026-12-02'), 0, 'lock-all.txt');
    assert.deepEqual(run('lock', 'pages:compare.mdx', 'pl', '--by', 'human', '--reviewed', 'human', '--date', '2026-12-03'), {
      code: 0,
      out: lines('i18n lock: 1 locked, 0 skipped (missing), 0 pruned'),
      err: '',
    });
    replaceIn(root, 'docs/pricing.mdx', 'per product, whatever', 'per product: whatever');
    expectOut(run('confirm', 'pages:pricing.mdx', '--reason', 'punctuation', '--date', '2026-12-04'), 0, 'confirm.txt');
    assert.deepEqual(run('check', '--locale', 'pl'), { code: 0, out: lines('i18n check: ok'), err: '' });
    assert.equal(readText(lockFile), serialiseLock(resolveTokens(JSON.parse(readExpected('lock.json')), root)));

    // 6. Remember: 43 aligned pairs, 2 of them repeats of a pair already added (the index's hero.title, the copy's headline).
    expectOut(run('remember', '--locale', 'pl'), 0, 'remember.txt');
    const pairs = readText(join(root, 'i18n', 'memory', 'pl.jsonl')).trimEnd().split('\n').map((line) => JSON.parse(line));
    assert.equal(pairs.length, 41);
    const keys = pairs.map((pair) => pair.en);
    assert.deepEqual(keys, [...keys].sort());
    const byEn = new Map(pairs.map((pair) => [pair.en, pair]));
    const pair = (en, text, by, reviewed, date) => ({ en, text, by, reviewed, project: 'fixture-site', date });
    // A human pair is never replaced by a machine one; between machine pairs the newer wins.
    assert.deepEqual(byEn.get('- Production use.'), pair('- Production use.', '- Użycie produkcyjne.', 'human', 'owner', '2026-11-26'));
    assert.deepEqual(byEn.get('Pricing'), pair('Pricing', 'Cennik', 'machine', 'agent', '2026-12-04'));
    assert.deepEqual(byEn.get('Your data, your server'), pair('Your data, your server', 'Twój serwer, Twoje dane', 'human', 'human', '2026-12-03'));
    assert.deepEqual(
      byEn.get('One price per product: whatever the number of users.'),
      pair('One price per product: whatever the number of users.', 'Jedna cena za produkt, dla dowolnej liczby użytkowników.', 'machine', 'agent', '2026-12-04'),
    );
    // A project reads another project's memory and never writes there.
    assert.equal(readText(join(root, 'other', 'memory', 'pl.jsonl')), readText(join(FIXTURE, 'other', 'memory', 'pl.jsonl')));
  } finally {
    removeProject(root);
  }
  assert.deepEqual(snapshot(FIXTURE), fixtureBefore);
});
