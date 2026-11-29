// Tests of the lock, check 1, status, lock and confirm (spec 0019, "Hashes and the lock", "Commands", check 1 and the warnings).
// Every project is a temporary copy of SMALL (test/helpers.mjs); the CLI gets an absolute --config, so no test depends on the cwd.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, rmSync, existsSync, linkSync, readdirSync } from 'node:fs';
import { join } from 'node:path';
import { sha256, gitBlob } from '../lib/text.mjs';
import { serialiseLock, writeLock } from '../lib/lock.mjs';
import { gitReadBlob } from '../lib/status.mjs';
import { CAUSES } from '../lib/status.mjs';
import { runCheck, formatReport } from '../lib/api.mjs';
import { SMALL, SMALL_CONFIG, smallProject, makeProject, removeProject, runCli, writeFile, gitInit, lines } from './helpers.mjs';

const NEW_EN = lines('---', 'title: Pricing', '---', '', 'EUR 490 a year per product, for any number of its users.');
const HAND_EDIT = lines('---', 'title: Cennik', '---', '', '490 EUR rocznie za produkt, dowolna liczba użytkowników.');
const configOf = (root) => join(root, 'i18n', 'config.json');
const lockOf = (root) => join(root, 'i18n', 'i18n.lock.json');
const cli = (root, ...args) => runCli([...args, '--config', configOf(root)]);
const readLockFile = (root) => JSON.parse(readFileSync(lockOf(root), 'utf8'));
const OK = { errors: [], warnings: [] };

test('lock: entries hash the English and the translation, the file has sorted keys and version first', () => {
  const root = smallProject();
  try {
    assert.deepEqual(cli(root, 'lock', '--all', '--all', '--date', '2026-12-01'),
      { code: 0, out: lines('i18n lock: 4 locked, 0 skipped (missing), 0 pruned'), err: '' });
    const text = readFileSync(lockOf(root), 'utf8');
    const lock = JSON.parse(text);
    assert.deepEqual(Object.keys(lock), ['version', 'units']);
    assert.deepEqual(Object.keys(lock.units), ['copy:/fitButton', 'pages:price.md']);
    assert.deepEqual(Object.keys(lock.units['pages:price.md']), ['pl', 'xx']);
    assert.deepEqual(Object.keys(lock.units['pages:price.md'].pl), ['by', 'date', 'from', 'fromBlob', 'reviewed', 'target', 'targetBlob']);
    assert.deepEqual(lock.units['pages:price.md'].pl, {
      by: 'machine',
      date: '2026-12-01',
      from: sha256(SMALL['docs/price.md']),
      fromBlob: gitBlob(SMALL['docs/price.md']),
      reviewed: 'agent',
      target: sha256(SMALL['docs/pl/price.md']),
      targetBlob: gitBlob(SMALL['docs/pl/price.md']),
    });
    const copy = lock.units['copy:/fitButton'].pl;
    assert.equal(copy.from, sha256('Check if it fits'));
    assert.equal(copy.target, sha256('Sprawdź, czy pasuje'));
    assert.equal(copy.fromBlob, gitBlob(readFileSync(join(root, 'copy', 'en.json'), 'utf8')));
    assert.equal(copy.targetBlob, gitBlob(readFileSync(join(root, 'copy', 'pl.json'), 'utf8')));
    assert.equal(text, serialiseLock(lock));
    assert.equal(text.includes('\r'), false);
    assert.match(text, /^\{\n {2}"version": 1,\n {2}"units": \{\n {4}"copy:\/fitButton": \{\n {6}"pl": \{\n {8}"by": "machine",\n/);
    assert.ok(text.endsWith('}\n'));
    linkSync(lockOf(root), join(root, 'i18n', 'hard-link.json'));
    writeLock(lockOf(root), { version: 1, units: {} });
    assert.equal(readFileSync(join(root, 'i18n', 'hard-link.json'), 'utf8'), text);
    assert.equal(readFileSync(lockOf(root), 'utf8'), serialiseLock({ version: 1, units: {} }));
    assert.deepEqual(readdirSync(join(root, 'i18n')).filter((name) => name.includes('.tmp-')), []);
  } finally {
    removeProject(root);
  }
});

test('check 1: completeness and freshness', async () => {
  const root = smallProject();
  try {
    assert.deepEqual(await runCheck(configOf(root)), {
      errors: [
        { unit: 'pages:price.md', locales: ['pl', 'xx'], cause: CAUSES.unlocked },
        { unit: 'copy:/fitButton', locales: ['pl', 'xx'], cause: CAUSES.unlocked },
      ],
      warnings: [],
    });
    assert.deepEqual(await runCheck(configOf(root), { noLock: true }), OK);
    assert.equal(cli(root, 'lock', '--all', '--all').code, 0);
    assert.deepEqual(await runCheck(configOf(root)), OK);

    writeFile(root, 'docs/price.md', NEW_EN);
    rmSync(join(root, 'docs', 'xx', 'price.md'));
    writeFile(root, 'docs/pl/only.md', SMALL['docs/pl/price.md']);
    rmSync(join(root, 'copy', 'pl.json'));
    writeFile(root, 'copy/xx.json', {});
    assert.deepEqual(await runCheck(configOf(root)), {
      errors: [
        { unit: 'pages:price.md', locales: ['pl'], cause: CAUSES.stale },
        { unit: 'pages:price.md', locales: ['xx'], cause: CAUSES.missing },
        { unit: 'copy:/fitButton', locales: ['pl', 'xx'], cause: CAUSES.missing },
        { unit: 'pages:only.md', locales: ['pl'], cause: CAUSES.twin },
      ],
      warnings: [],
    });
    const noLock = await runCheck(configOf(root), { noLock: true });
    assert.deepEqual(noLock.errors.map((problem) => problem.cause.split(',')[0]), ['missing', 'missing', 'twin']);
  } finally {
    removeProject(root);
  }
});

test('edited: a hand edit after the lock is a warning, never an error', async () => {
  const root = smallProject();
  try {
    cli(root, 'lock', '--all', '--all', '--date', '2026-12-01');
    writeFile(root, 'docs/pl/price.md', HAND_EDIT);
    assert.deepEqual(await runCheck(configOf(root)), {
      errors: [],
      warnings: [{ unit: 'pages:price.md', locales: ['pl'], cause: CAUSES.edited }],
    });
    assert.deepEqual(cli(root, 'check'), {
      code: 0,
      out: lines('i18n check: 1 problems', `  pages:price.md [pl]: ${CAUSES.edited}`),
      err: '',
    });
    writeFile(root, 'docs/price.md', NEW_EN);
    const both = await runCheck(configOf(root));
    assert.deepEqual(both.errors, [{ unit: 'pages:price.md', locales: ['pl', 'xx'], cause: CAUSES.stale }]);
    assert.deepEqual(both.warnings, [{ unit: 'pages:price.md', locales: ['pl'], cause: CAUSES.edited }]);
  } finally {
    removeProject(root);
  }
});

test('status: a hand edit shows as edited, a stale unit says whether git can read the old English', () => {
  const root = smallProject();
  try {
    cli(root, 'lock', '--all', '--all', '--date', '2026-12-01');
    writeFile(root, 'docs/pl/price.md', HAND_EDIT);
    assert.deepEqual(cli(root, 'status'), {
      code: 0,
      out: lines(
        'i18n status: 2 units, 2 locales',
        '  pages:price.md [pl]: edited',
        '  pages:price.md [xx]: ok',
        '  copy:/fitButton [pl, xx]: ok',
      ),
      err: '',
    });
    writeFile(root, 'docs/price.md', NEW_EN);
    assert.equal(cli(root, 'status').out, lines(
      'i18n status: 2 units, 2 locales',
      '  pages:price.md [pl]: stale (the old English is not readable from git), edited',
      '  pages:price.md [xx]: stale (the old English is not readable from git)',
      '  copy:/fitButton [pl, xx]: ok',
    ));
    writeFile(root, 'docs/price.md', SMALL['docs/price.md']);
    gitInit(root);
    writeFile(root, 'docs/price.md', NEW_EN);
    assert.equal(cli(root, 'status').out, lines(
      'i18n status: 2 units, 2 locales',
      '  pages:price.md [pl]: stale (the old English is readable from git), edited',
      '  pages:price.md [xx]: stale (the old English is readable from git)',
      '  copy:/fitButton [pl, xx]: ok',
    ));
    const blob = gitBlob(SMALL['docs/price.md']);
    assert.equal(gitReadBlob(root, blob), SMALL['docs/price.md']);
    for (const bad of ['HEAD:docs/price.md', '--textconv', blob.slice(1), blob.toUpperCase(), '', undefined, 42]) {
      assert.equal(gitReadBlob(root, bad), null, String(bad));
    }
    const rows = JSON.parse(cli(root, 'status', '--json').out);
    assert.deepEqual(rows, [
      { unit: 'pages:price.md', locale: 'pl', states: ['stale', 'edited'], oldEnglishReadable: true },
      { unit: 'pages:price.md', locale: 'xx', states: ['stale'], oldEnglishReadable: true },
      { unit: 'copy:/fitButton', locale: 'pl', states: ['ok'], oldEnglishReadable: null },
      { unit: 'copy:/fitButton', locale: 'xx', states: ['ok'], oldEnglishReadable: null },
    ]);
  } finally {
    removeProject(root);
  }
});

test('orphan: a lock entry for a unit that no longer exists', async () => {
  const root = smallProject();
  try {
    cli(root, 'lock', '--all', '--all', '--date', '2026-12-01');
    const lock = readLockFile(root);
    lock.units['pages:gone.md'] = { pl: lock.units['pages:price.md'].pl };
    lock.units['pages:price.md'].de = lock.units['pages:price.md'].pl;
    writeFile(root, 'i18n/i18n.lock.json', lock);
    assert.deepEqual(await runCheck(configOf(root)), {
      errors: [
        { unit: 'pages:gone.md', locales: ['pl'], cause: CAUSES.orphan },
        { unit: 'pages:price.md', locales: ['de'], cause: CAUSES.orphan },
      ],
      warnings: [],
    });
    assert.deepEqual(await runCheck(configOf(root), { noLock: true }), OK);
    assert.equal(cli(root, 'status').out, lines(
      'i18n status: 2 units, 2 locales',
      '  pages:price.md [pl, xx]: ok',
      '  copy:/fitButton [pl, xx]: ok',
      '  pages:gone.md [pl]: orphan',
      '  pages:price.md [de]: orphan',
    ));
    assert.deepEqual(cli(root, 'lock', 'pages:price.md', '--all', '--prune', '--date', '2026-12-01'),
      { code: 0, out: lines('i18n lock: 2 locked, 0 skipped (missing), 2 pruned'), err: '' });
    const pruned = readLockFile(root);
    assert.deepEqual(Object.keys(pruned.units), ['copy:/fitButton', 'pages:price.md']);
    assert.deepEqual(Object.keys(pruned.units['pages:price.md']), ['pl', 'xx']);
    assert.deepEqual(await runCheck(configOf(root)), OK);
    pruned.units['pages:gone.md'] = { pl: pruned.units['pages:price.md'].pl };
    writeFile(root, 'i18n/i18n.lock.json', pruned);
    assert.deepEqual(cli(root, 'lock', 'copy:/fitButton', 'pl', '--prune', '--date', '2026-12-01'),
      { code: 0, out: lines('i18n lock: 1 locked, 0 skipped (missing), 1 pruned'), err: '' });
    assert.equal('pages:gone.md' in readLockFile(root).units, false);
  } finally {
    removeProject(root);
  }
});

test('lock: refuses a unit with a check error and leaves the lock file byte-identical', () => {
  const root = smallProject();
  try {
    cli(root, 'lock', '--all', '--all', '--date', '2026-12-01');
    const before = readFileSync(lockOf(root));
    writeFile(root, 'docs/pl/price.md', lines('---', 'title: Cennik', '---', '', '450 EUR rocznie za produkt, dla dowolnej liczby użytkowników.'));
    assert.deepEqual(cli(root, 'lock', 'pages:price.md', 'pl', '--date', '2026-12-02'), {
      code: 1,
      out: lines(
        'i18n lock: refused, the check reports errors; the lock file is unchanged',
        '  pages:price.md [pl]: number 490 of the English is missing',
        '  pages:price.md [pl]: number 450 is not in the English',
      ),
      err: '',
    });
    assert.deepEqual(readFileSync(lockOf(root)), before);
    rmSync(lockOf(root));
    assert.equal(cli(root, 'lock', '--all', '--all').code, 1);
    assert.equal(existsSync(lockOf(root)), false);
    writeFile(root, 'docs/pl/price.md', SMALL['docs/pl/price.md']);
    writeFile(root, 'copy/pl.json', { fitButton: 'Sprawdź, czy pasuje', extra: 'x' });
    const catalog = cli(root, 'lock', 'copy:/fitButton', 'pl');
    assert.equal(catalog.code, 1);
    assert.ok(catalog.out.startsWith('i18n lock: refused, the check reports errors; the lock file is unchanged\n  copy [pl]: '), catalog.out);
    assert.equal(existsSync(lockOf(root)), false);
  } finally {
    removeProject(root);
  }
});

test('lock: skips a unit with no translation and lists it', () => {
  const root = smallProject({ 'copy/xx.json': {} });
  try {
    assert.deepEqual(cli(root, 'lock', '--all', '--all', '--date', '2026-12-01'), {
      code: 0,
      out: lines('i18n lock: 3 locked, 1 skipped (missing), 0 pruned', '  copy:/fitButton [xx]: missing, skipped'),
      err: '',
    });
    assert.deepEqual(Object.keys(readLockFile(root).units['copy:/fitButton']), ['pl']);
  } finally {
    removeProject(root);
  }
});

test("lock: the unit's own lock state is never a reason to refuse", async () => {
  const root = smallProject();
  try {
    assert.equal(cli(root, 'check').code, 1);
    assert.deepEqual(cli(root, 'lock', 'pages:price.md', 'pl', '--date', '2026-12-01'),
      { code: 0, out: lines('i18n lock: 1 locked, 0 skipped (missing), 0 pruned'), err: '' });
    cli(root, 'lock', '--all', '--all', '--date', '2026-12-01');
    writeFile(root, 'docs/price.md', NEW_EN);
    assert.equal(cli(root, 'check').code, 1);
    assert.equal(cli(root, 'lock', '--all', '--all', '--date', '2026-12-02').code, 0);
    assert.equal(cli(root, 'check').code, 0);
    writeFile(root, 'docs/pl/price.md', HAND_EDIT);
    assert.equal(cli(root, 'lock', 'pages:price.md', 'pl', '--by', 'human', '--reviewed', 'owner', '--date', '2026-12-03').code, 0);
    const entry = readLockFile(root).units['pages:price.md'].pl;
    assert.deepEqual([entry.by, entry.reviewed, entry.date, entry.from, entry.target],
      ['human', 'owner', '2026-12-03', sha256(NEW_EN), sha256(HAND_EDIT)]);
    assert.deepEqual(await runCheck(configOf(root)), OK);
  } finally {
    removeProject(root);
  }
});

test('confirm: an English edit with no change of meaning makes the translations fresh without touching them', async () => {
  const root = smallProject();
  try {
    cli(root, 'lock', '--all', '--all', '--date', '2026-12-01');
    const files = ['docs/pl/price.md', 'docs/xx/price.md', 'copy/pl.json', 'copy/xx.json'];
    const before = files.map((rel) => readFileSync(join(root, rel), 'utf8'));
    const typo = lines('---', 'title: Pricing', '---', '', 'EUR 490 a year per product; for any number of users.');
    writeFile(root, 'docs/price.md', typo);
    assert.deepEqual((await runCheck(configOf(root))).errors, [{ unit: 'pages:price.md', locales: ['pl', 'xx'], cause: CAUSES.stale }]);
    assert.deepEqual(cli(root, 'confirm', 'pages:price.md', '--reason', 'punctuation', '--date', '2026-12-04'),
      { code: 0, out: lines('i18n confirm: 2 confirmed, 0 skipped (no lock entry)'), err: '' });
    assert.deepEqual(await runCheck(configOf(root)), OK);
    assert.deepEqual(files.map((rel) => readFileSync(join(root, rel), 'utf8')), before);
    assert.deepEqual(readLockFile(root).units['pages:price.md'].xx, {
      by: 'machine',
      confirmed: 'punctuation',
      date: '2026-12-04',
      from: sha256(typo),
      fromBlob: gitBlob(typo),
      reviewed: 'agent',
      target: sha256(SMALL['docs/xx/price.md']),
      targetBlob: gitBlob(SMALL['docs/xx/price.md']),
    });

    const lock = readLockFile(root);
    delete lock.units['copy:/fitButton'].pl;
    writeFile(root, 'i18n/i18n.lock.json', lock);
    assert.deepEqual(cli(root, 'confirm', 'copy:/fitButton', '--reason', 'a typo', '--locales', 'pl,xx', '--date', '2026-12-04'), {
      code: 0,
      out: lines('i18n confirm: 1 confirmed, 1 skipped (no lock entry)', '  copy:/fitButton [pl]: no lock entry, skipped'),
      err: '',
    });
    assert.deepEqual(cli(root, 'confirm', 'pages:price.md', '--reason', 'a typo', '--locales', 'pl,pl,xx', '--date', '2026-12-04'),
      { code: 0, out: lines('i18n confirm: 2 confirmed, 0 skipped (no lock entry)'), err: '' });
    writeFile(root, 'docs/price.md', lines('---', 'title: Pricing', '---', '', '> EUR 490 a year per product, for any number of users.'));
    const unreadable = cli(root, 'confirm', 'pages:price.md', '--reason', 'a typo');
    assert.equal(unreadable.code, 1);
    assert.ok(unreadable.out.startsWith('i18n confirm: refused, the English cannot be read; the lock file is unchanged\n  pages:price.md: reader, line 5'), unreadable.out);
    assert.deepEqual(cli(root, 'confirm', 'pages:nope.md', '--reason', 'a typo'),
      { code: 1, out: lines('i18n confirm: no unit pages:nope.md'), err: '' });
    assert.deepEqual(cli(root, 'confirm', 'pages:price.md', '--reason', 'a typo', '--locales', 'de'),
      { code: 1, out: lines('i18n confirm: no locale de in the targets'), err: '' });
  } finally {
    removeProject(root);
  }
});

test('runCheck: merges locales in the order of the targets and puts errors before warnings', async () => {
  const root = smallProject({ 'i18n/config.json': { ...SMALL_CONFIG, targets: ['xx', 'pl'] } });
  try {
    cli(root, 'lock', 'pages:price.md', '--all', '--date', '2026-12-01');
    writeFile(root, 'docs/pl/price.md', HAND_EDIT);
    const result = await runCheck(configOf(root));
    assert.deepEqual(result, {
      errors: [{ unit: 'copy:/fitButton', locales: ['xx', 'pl'], cause: CAUSES.unlocked }],
      warnings: [{ unit: 'pages:price.md', locales: ['pl'], cause: CAUSES.edited }],
    });
    assert.equal(formatReport(result) + '\n', lines(
      'i18n check: 2 problems',
      `  copy:/fitButton [xx, pl]: ${CAUSES.unlocked}`,
      `  pages:price.md [pl]: ${CAUSES.edited}`,
    ));
    assert.deepEqual(await runCheck(configOf(root), { unit: 'pages:price.md', locale: 'xx' }), OK);
    assert.equal(formatReport(OK), 'i18n check: ok');
    await assert.rejects(runCheck(configOf(root), { unit: 'pages:nope.md' }), { message: `${configOf(root)}: no unit pages:nope.md` });
    await assert.rejects(runCheck(configOf(root), { locale: 'de' }), { message: `${configOf(root)}: no locale de in the targets` });
  } finally {
    removeProject(root);
  }
});

test('runCheck: a config it cannot read throws an Error naming the file', async () => {
  const root = makeProject({ 'i18n/config.json': '{ not json' });
  const file = configOf(root);
  const cwd = process.cwd();
  try {
    await assert.rejects(runCheck(file), (error) => error instanceof Error && error.message.startsWith(`${file}: the config is not JSON (`));
    await assert.rejects(runCheck(join(root, 'nope.json')), { message: `${join(root, 'nope.json')}: cannot read the config (ENOENT)` });
    process.chdir(root);
    await assert.rejects(runCheck(join('i18n', 'config.json')), (error) => error.message.startsWith(`${file}: the config is not JSON (`));
  } finally {
    process.chdir(cwd);
    removeProject(root);
  }
});
