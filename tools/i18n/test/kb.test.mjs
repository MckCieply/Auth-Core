// Tests of the knowledge base, the translation memory, context and remember (spec 0019, "The knowledge base", "Commands").
// Temporary projects come from test/helpers.mjs; the CLI gets an absolute --config or runs with cwd set to the project, so no test
// depends on the cwd it was started from.
import test from 'node:test';
import assert from 'node:assert/strict';
import { existsSync, readFileSync, rmSync } from 'node:fs';
import { join } from 'node:path';
import { readText } from '../lib/text.mjs';
import { loadConfig } from '../lib/config.mjs';
import { readDocument } from '../lib/blocks.mjs';
import { loadGlossaries, termsFor, glossaryFor, styleGuides, lessonsFor } from '../lib/kb.mjs';
import { collapse, readMemory, writeMemory, mergePair, alignedPairs, alignedSources } from '../lib/memory.mjs';
import {
  KIT, FIXTURE, SMALL, SMALL_CONFIG, makeProject, smallProject, removeProject, runCli, writeFile, gitInit, listFiles, lines, snapshot,
} from './helpers.mjs';

const NEW_EN = lines('---', 'title: Pricing', '---', '', 'EUR 490 a year per product, for any number of its users.');
const HAND_EDIT = lines('---', 'title: Cennik', '---', '', '490 EUR rocznie za produkt, dowolna liczba użytkowników.');
const configOf = (root) => join(root, 'i18n', 'config.json');
const cli = (root, ...args) => runCli([...args, '--config', configOf(root)]);
const LESSON = /^- \d{4}-\d{2}-\d{2} \([a-z0-9-]+\): .+\. Why: .+\.$/;
const SET = {
  name: 'pages', kind: 'document', source: 'docs', target: 'docs/{locale}', include: ['**/*.mdx'], exclude: [],
  frontMatter: ['title', 'description', 'hero.title'], props: { Card: ['title'] }, linkBase: '/Auth-Core/', maxLength: null,
};
const fixtureDoc = (...path) => readDocument(readText(join(FIXTURE, 'docs', ...path)));
const pairLine = (pair) => JSON.stringify(pair);
const readPairsOf = (root, locale) => readFileSync(join(root, 'i18n', 'memory', locale + '.jsonl'), 'utf8').trimEnd().split(String.fromCharCode(10)).map((line) => JSON.parse(line));

test('kb: the shared knowledge base holds no memory folder', () => {
  const kb = join(KIT, 'kb');
  assert.equal(existsSync(join(kb, 'memory')), false, 'tools/i18n/kb/memory must not exist: the translation memory is per project');
  assert.deepEqual(listFiles(kb).filter((rel) => rel.endsWith('.jsonl')), []);
});

test('kb: the shared knowledge base holds only the files of the kit', () => {
  const kb = join(KIT, 'kb');
  assert.deepEqual(listFiles(kb), ['glossary.json', 'lessons.md', 'style/de.md', 'style/es.md', 'style/fr.md', 'style/pl.md', 'style/uk.md']);
  const lessons = readText(join(kb, 'lessons.md')).split('\n');
  assert.deepEqual(lessons.filter((line) => line.startsWith('## ')), ['## pl', '## de', '## fr', '## es', '## uk']);
  for (const line of lessons.filter((row) => row.startsWith('- '))) assert.match(line, LESSON);
  const glossary = loadGlossaries({ file: 'the kit test', kb, glossary: null });
  for (const term of ['PostgreSQL', 'Docker', 'GitHub', 'JWT', 'JWKS', 'RS256']) assert.ok(glossary.keep.includes(term), term);
  assert.ok(glossary.terms.some((term) => term.en === 'sign-in'));
  // No sentence of the site: no block of the fixture's pages (copied from the site) appears in a file of kb/.
  const kbText = listFiles(kb).map((rel) => readText(join(kb, rel))).join('\n');
  for (const name of ['compare.mdx', 'index.mdx', 'pricing.mdx']) {
    for (const { en } of alignedSources(fixtureDoc(name), SET)) {
      if (en.split(' ').length >= 4) assert.equal(kbText.includes(en), false, `kb/ quotes a sentence of the site: ${en}`);
    }
  }
});

test('glossary: a project term replaces the shared one, keep lists are joined, a term may name only some locales', () => {
  const root = makeProject({
    'i18n/config.json': { ...SMALL_CONFIG, kb: 'kb' },
    'kb/glossary.json': {
      keep: ['PostgreSQL', 'Docker'],
      terms: [
        { en: 'sign-in', why: 'the act', pl: 'logowanie', xx: 'sign-in-xx' },
        { en: 'password', xx: 'password-xx' },
      ],
    },
    'i18n/glossary.json': {
      keep: ['Auth-Core', 'Docker'],
      terms: [
        { en: 'sign-in', pl: 'logowanie' },
        { en: 'company', why: 'the customer organisation', pl: 'firma' },
      ],
    },
    'other/config.json': { ...SMALL_CONFIG, glossary: 'i18n/missing.json' },
  });
  try {
    const glossary = loadGlossaries(loadConfig(configOf(root)));
    assert.deepEqual(glossary, {
      keep: ['PostgreSQL', 'Docker', 'Auth-Core'],
      terms: [
        { en: 'sign-in', pl: 'logowanie' },
        { en: 'password', xx: 'password-xx' },
        { en: 'company', why: 'the customer organisation', pl: 'firma' },
      ],
    });
    // The project's sign-in replaced the shared one whole: it has no xx, so xx keeps only password.
    assert.deepEqual(termsFor(glossary, 'xx'), [{ en: 'password', translation: 'password-xx' }]);
    assert.deepEqual(termsFor(glossary, 'pl'), [
      { en: 'sign-in', translation: 'logowanie' },
      { en: 'company', translation: 'firma' },
    ]);
    assert.deepEqual(glossaryFor(glossary, 'pl', 'Sign-In for every Company on PostgreSQL, with Dockerfile.'), {
      keep: ['PostgreSQL', 'Docker'],
      terms: [
        { en: 'sign-in', why: null, translation: 'logowanie' },
        { en: 'company', why: 'the customer organisation', translation: 'firma' },
      ],
    });
    assert.deepEqual(glossaryFor(glossary, 'xx', 'No terms here.'), { keep: [], terms: [] });
    const bare = loadConfig(join(root, 'other', 'config.json'));
    assert.throws(() => loadGlossaries(bare), /other[\\/]config\.json: the glossary .*missing\.json does not exist/);
  } finally {
    removeProject(root);
  }
});

test('style and lessons: shared then project, a missing folder or file is empty', () => {
  const root = makeProject({
    'i18n/config.json': { ...SMALL_CONFIG, kb: 'kb', style: 'i18n/style', lessons: 'i18n/lessons.md' },
    'kb/style/pl.md': lines('# Polish'),
    'i18n/style/pl.md': lines('# Polish, this project'),
    'kb/lessons.md': lines(
      '# Lessons', '', '## pl', '',
      '- 2026-11-20 (small): Put the currency after the amount. Why: a review finding.',
      '', '## xx', '',
      '- 2026-11-20 (small): Keep the English as it is. Why: xx is a pseudo-locale.',
    ),
    'i18n/lessons.md': lines('## pl', '- 2026-11-21 (small): Address the reader as Ty. Why: a review finding.'),
    'other/config.json': { ...SMALL_CONFIG, kb: 'nokb', style: 'nostyle', lessons: 'none.md' },
  });
  try {
    const config = loadConfig(configOf(root));
    assert.deepEqual(styleGuides(config, 'pl'), [join(root, 'kb', 'style', 'pl.md'), join(root, 'i18n', 'style', 'pl.md')]);
    assert.deepEqual(styleGuides(config, 'xx'), []);
    assert.deepEqual(lessonsFor(config, 'pl'), [
      '2026-11-20 (small): Put the currency after the amount. Why: a review finding.',
      '2026-11-21 (small): Address the reader as Ty. Why: a review finding.',
    ]);
    assert.deepEqual(lessonsFor(config, 'xx'), ['2026-11-20 (small): Keep the English as it is. Why: xx is a pseudo-locale.']);
    assert.deepEqual(lessonsFor(config, 'de'), []);
    const bare = loadConfig(join(root, 'other', 'config.json'));
    assert.deepEqual(styleGuides(bare, 'pl'), []);
    assert.deepEqual(lessonsFor(bare, 'pl'), []);
    assert.equal(readMemory(join(root, 'nomemory'), 'pl').size, 0);
    assert.equal(readMemory(null, 'pl').size, 0);
  } finally {
    removeProject(root);
  }
});

test('memory: a human pair beats a machine pair, the newer wins between equals, the file is sorted by en', () => {
  const nbsp = String.fromCharCode(0x202f);
  assert.equal(collapse('  One\tprice,\n  per product.  '), 'One price, per product.');
  assert.equal(collapse(`Yes${nbsp}!`), `Yes${nbsp}!`);
  const map = new Map();
  const pair = (text, by, reviewed, date) => ({ en: 'Security fixes.', text, by, reviewed, project: 'small', date });
  assert.equal(mergePair(map, pair('A', 'machine', 'agent', '2026-11-20')), 'added');
  assert.equal(mergePair(map, pair('A', 'machine', 'agent', '2026-11-20')), 'kept');
  assert.equal(mergePair(map, pair('B', 'machine', 'agent', '2026-11-25')), 'replaced');
  assert.equal(mergePair(map, pair('C', 'machine', 'agent', '2026-11-22')), 'kept');
  assert.equal(mergePair(map, pair('D', 'human', 'owner', '2026-11-01')), 'replaced');
  assert.equal(mergePair(map, pair('E', 'machine', 'agent', '2026-12-01')), 'kept');
  assert.equal(map.get('Security fixes.').text, 'D');
  // A tie (same by, same date, other text): the old pair stays while its text is a current translation, and loses when it is not.
  const tie = new Map();
  assert.equal(mergePair(tie, pair('first', 'machine', 'agent', '2026-11-20')), 'added');
  assert.equal(mergePair(tie, pair('second', 'machine', 'agent', '2026-11-20'), new Set(['first', 'second'])), 'kept');
  assert.equal(tie.get('Security fixes.').text, 'first');
  assert.equal(mergePair(tie, pair('second', 'machine', 'agent', '2026-11-20'), new Set(['second'])), 'replaced');
  assert.equal(tie.get('Security fixes.').text, 'second');
  // Only a tie: an outdated text still keeps its place against an older pair, and a human pair against a machine one.
  assert.equal(mergePair(tie, pair('third', 'machine', 'agent', '2026-11-19'), new Set(['third'])), 'kept');
  assert.equal(mergePair(tie, pair('H', 'human', 'owner', '2026-11-20'), new Set(['H'])), 'replaced');
  assert.equal(mergePair(tie, pair('M', 'machine', 'agent', '2026-11-20'), new Set(['M'])), 'kept');
  assert.equal(tie.get('Security fixes.').text, 'H');
  assert.equal(mergePair(map, { en: 'Production use.', text: 'P', by: 'machine', reviewed: 'agent', project: 'small', date: '2026-11-20' }), 'added');
  const root = makeProject({});
  try {
    const folder = join(root, 'i18n', 'memory');
    writeMemory(folder, 'xx', new Map());
    assert.equal(existsSync(join(folder, 'xx.jsonl')), false);
    writeMemory(folder, 'xx', map);
    assert.equal(readFileSync(join(folder, 'xx.jsonl'), 'utf8'), lines(
      '{"en":"Production use.","text":"P","by":"machine","reviewed":"agent","project":"small","date":"2026-11-20"}',
      '{"en":"Security fixes.","text":"D","by":"human","reviewed":"owner","project":"small","date":"2026-11-01"}',
    ));
    assert.deepEqual(readMemory(folder, 'xx'), map);
    writeFile(root, 'bad/xx.jsonl', lines(pairLine({ en: 'A', text: 'B', by: 'machine', reviewed: 'agent', project: 'p', date: '2026-11-20' }), 'not json'));
    assert.throws(() => readMemory(join(root, 'bad'), 'xx'), /bad[\\/]xx\.jsonl: line 2 is not JSON/);
    const dup = (text) => pairLine({ en: 'A', text, by: 'machine', reviewed: 'agent', project: 'p', date: '2026-11-20' });
    writeFile(root, 'dup/xx.jsonl', lines(dup('B'), dup('C')));
    assert.throws(() => readMemory(join(root, 'dup'), 'xx'), (error) => error instanceof Error && error.message === `${join(root, 'dup', 'xx.jsonl')}:2: a second pair for en "A"`);
    writeFile(root, 'odd/xx.jsonl', lines('{"en":"A"}'));
    assert.throws(() => readMemory(join(root, 'odd'), 'xx'), /odd[\\/]xx\.jsonl: line 1 is not a memory pair/);
  } finally {
    removeProject(root);
  }
});

test('memory: blocks pair by position, with front matter and text props', () => {
  const en = fixtureDoc('pricing.mdx');
  const pl = fixtureDoc('pl', 'pricing.mdx');
  assert.deepEqual(alignedPairs(en, pl, SET), [
    ['Pricing', 'Cennik'],
    ['EUR 490 a year per product, what it covers, what is free, and how to buy.', '490 EUR rocznie za produkt, co obejmuje, co jest za darmo i jak kupić.'],
    ['One price per product, for any number of users.', 'Jedna cena za produkt, dla dowolnej liczby użytkowników.'],
    ['Free', 'Bezpłatnie'],
    ['- Development, testing and evaluation.', '- Development, testy i ocena.'],
    ['- A personal, non-commercial project in production.', '- Osobisty projekt bez celów komercyjnych, produkcyjnie.'],
    ['- A non-profit organisation or an educational institution, for non-commercial purposes.', '- Organizacja non-profit albo instytucja edukacyjna, w celach niekomercyjnych.'],
    ['- A company evaluating Auth-Core before buying.', '- Firma, która ocenia Auth-Core przed zakupem.'],
    ['Commercial', 'Komercyjnie'],
    ['**EUR 490** a year per product, net of VAT, flat, for any number of users.', '**490 EUR** netto rocznie za produkt, stała cena, dowolna liczba użytkowników.'],
    ['- Production use.', '- Użycie produkcyjne.'],
    ['- Security fixes.', '- Poprawki bezpieczeństwa.'],
    ['- Best-effort email support, with a reply usually within two working days.', '- Wsparcie mailowe w miarę możliwości, z odpowiedzią zwykle w ciągu dwóch dni roboczych.'],
    ['<div class="ac-buy"><LinkButton href="mailto:kontakt@toviq.pl">Write to buy</LinkButton></div>', '<div class="ac-buy"><LinkButton href="mailto:kontakt@toviq.pl">Napisz, aby kupić</LinkButton></div>'],
    [
      'A company running Auth-Core in production, even for internal use, needs the commercial licence. The [License](/Auth-Core/license/ "License") page explains the licence terms.',
      'Firma, która używa Auth-Core produkcyjnie, nawet wewnętrznie, potrzebuje licencji komercyjnej. Strona [Licencja](/Auth-Core/pl/license/ "Licencja") objaśnia warunki licencji.',
    ],
  ]);
  assert.deepEqual(alignedSources(en, SET).map((source) => source.line), [2, 3, 8, 11, 12, 13, 14, 15, 17, 18, 20, 21, 22, 24, 28]);
  // A block without a letter in the English (a row of numbers) gives no pair; a table separator gives nothing.
  const a = readDocument(lines('## Prices', '', '| 2026 | 490 |', '|---|---|', '| EUR | 490 |'));
  const b = readDocument(lines('## Prices (xx)', '', '| 2026 | 490 |', '|---|---|', '| EUR | 490 |'));
  assert.deepEqual(alignedPairs(a, b, SET), [['## Prices', '## Prices (xx)'], ['| EUR | 490 |', '| EUR | 490 |']]);
  assert.deepEqual(alignedSources(a, SET), [{ line: 1, en: '## Prices' }, { line: 5, en: '| EUR | 490 |' }]);
});

test('context: the bundle of a stale unit', () => {
  const root = makeProject({
    ...SMALL,
    'i18n/config.json': { ...SMALL_CONFIG, kb: 'kb', lessons: 'i18n/lessons.md', style: 'i18n/style', memoryFrom: ['other/memory'] },
    'kb/glossary.json': { keep: ['PostgreSQL', 'EUR'], terms: [{ en: 'sign-in', pl: 'logowanie' }] },
    'i18n/glossary.json': { keep: ['Auth-Core', 'Docker'], terms: [{ en: 'product', pl: 'produkt' }] },
    'kb/style/pl.md': lines('# Polish'),
    'i18n/style/pl.md': lines('# Polish, this project'),
    'kb/lessons.md': lines('## pl', '', '- 2026-11-20 (small): Put the currency after the amount. Why: a review finding.'),
    'i18n/lessons.md': lines('## pl', '', '- 2026-11-21 (small): Address the reader as Ty. Why: a review finding.'),
    'i18n/memory/pl.jsonl': lines(
      pairLine({ en: 'Pricing', text: 'Cennik', by: 'machine', reviewed: 'agent', project: 'small', date: '2026-11-20' }),
    ),
    'other/memory/pl.jsonl': lines(
      pairLine({
        en: 'EUR 490 a year per product, for any number of users.', text: '490 EUR rocznie za produkt, dla dowolnej liczby użytkowników.',
        by: 'machine', reviewed: 'agent', project: 'other-site', date: '2026-11-20',
      }),
      pairLine({ en: 'Pricing', text: 'Cennik', by: 'human', reviewed: 'owner', project: 'other-site', date: '2026-11-25' }),
    ),
  });
  const run = (...args) => runCli([...args, '--config', 'i18n/config.json'], root);
  try {
    assert.equal(run('lock', '--all', '--all', '--date', '2026-12-01').code, 0);
    gitInit(root);
    writeFile(root, 'docs/price.md', NEW_EN);
    const result = run('context', 'pages:price.md', 'pl');
    assert.equal(result.code, 0);
    const bundle = JSON.parse(result.out);
    assert.deepEqual(Object.keys(bundle), [
      'unit', 'locale', 'kind', 'files', 'states', 'english', 'englishThen', 'translation', 'rules', 'glossary', 'style', 'lessons', 'memory',
    ]);
    assert.deepEqual(bundle, {
      unit: 'pages:price.md',
      locale: 'pl',
      kind: 'document',
      files: { english: 'docs/price.md', translation: 'docs/pl/price.md' },
      states: ['stale'],
      english: NEW_EN,
      englishThen: SMALL['docs/price.md'],
      translation: SMALL['docs/pl/price.md'],
      rules: { frontMatter: ['title'], props: { Card: ['title'] }, linkBase: '/Auth-Core/' },
      glossary: { keep: ['EUR'], terms: [{ en: 'product', why: null, translation: 'produkt' }] },
      style: ['kb/style/pl.md', 'i18n/style/pl.md'],
      lessons: [
        '2026-11-20 (small): Put the currency after the amount. Why: a review finding.',
        '2026-11-21 (small): Address the reader as Ty. Why: a review finding.',
      ],
      memory: [
        {
          line: 2,
          en: 'Pricing',
          matches: [
            { source: 'project', text: 'Cennik', by: 'machine', reviewed: 'agent', project: 'small', date: '2026-11-20' },
            { source: 'other/memory', text: 'Cennik', by: 'human', reviewed: 'owner', project: 'other-site', date: '2026-11-25' },
          ],
        },
      ],
    });
    assert.deepEqual(JSON.parse(run('context', 'copy:/fitButton', 'xx').out), {
      unit: 'copy:/fitButton',
      locale: 'xx',
      kind: 'catalog',
      files: { english: 'copy/en.json', translation: 'copy/xx.json' },
      states: ['ok'],
      english: 'Check if it fits',
      translation: 'Check if it fits',
      rules: { maxLength: 60 },
      glossary: { keep: [], terms: [] },
      style: [],
      lessons: [],
      memory: [],
    });
    // A malformed fromBlob cannot be read back: englishThen is null, the bundle still comes.
    const lockFile = join(root, 'i18n', 'i18n.lock.json');
    const saved = readFileSync(lockFile, 'utf8');
    const broken = JSON.parse(saved);
    broken.units['pages:price.md'].pl.fromBlob = '--not-a-blob';
    writeFile(root, 'i18n/i18n.lock.json', JSON.stringify(broken, null, 2) + '\n');
    const unreadable = JSON.parse(run('context', 'pages:price.md', 'pl').out);
    assert.equal(unreadable.englishThen, null);
    assert.deepEqual(unreadable.states, ['stale']);
    writeFile(root, 'i18n/i18n.lock.json', saved);
    rmSync(join(root, 'copy', 'xx.json'));
    const gone = JSON.parse(run('context', 'copy:/fitButton', 'xx').out);
    assert.equal(gone.translation, null);
    assert.deepEqual(gone.states, ['missing']);
    assert.deepEqual(run('context', 'pages:nope.md', 'pl'), { code: 1, out: lines('i18n context: no unit pages:nope.md'), err: '' });
    assert.deepEqual(run('context', 'pages:price.md', 'de'), { code: 1, out: lines('i18n context: no locale de in the targets'), err: '' });
  } finally {
    removeProject(root);
  }
});

test('remember: adds the pairs of every ok unit and skips the rest', () => {
  const root = smallProject();
  const memoryOf = (locale) => join(root, 'i18n', 'memory', `${locale}.jsonl`);
  const readPairs = (locale) => readFileSync(memoryOf(locale), 'utf8').trimEnd().split('\n').map((line) => JSON.parse(line));
  try {
    cli(root, 'lock', '--all', '--all', '--date', '2026-12-01');
    writeFile(root, 'docs/pl/price.md', HAND_EDIT);
    // pages:price.md [pl] is edited, not ok: only the catalog string of pl is remembered.
    assert.deepEqual(cli(root, 'remember'), {
      code: 0,
      out: lines(
        'i18n remember: pl: 1 pairs in memory, 1 added, 0 replaced',
        'i18n remember: xx: 3 pairs in memory, 3 added, 0 replaced',
      ),
      err: '',
    });
    assert.equal(readFileSync(memoryOf('pl'), 'utf8'), lines(
      '{"en":"Check if it fits","text":"Sprawdź, czy pasuje","by":"machine","reviewed":"agent","project":"small","date":"2026-12-01"}',
    ));
    assert.deepEqual(readPairs('xx').map((pair) => pair.en), [
      'Check if it fits', 'EUR 490 a year per product, for any number of users.', 'Pricing',
    ]);
    assert.equal(cli(root, 'remember').out, lines(
      'i18n remember: pl: 1 pairs in memory, 0 added, 0 replaced',
      'i18n remember: xx: 3 pairs in memory, 0 added, 0 replaced',
    ));
    cli(root, 'lock', 'pages:price.md', 'pl', '--by', 'human', '--reviewed', 'human', '--date', '2026-12-02');
    assert.equal(cli(root, 'remember', '--locale', 'pl').out, lines('i18n remember: pl: 3 pairs in memory, 2 added, 0 replaced'));
    const pairs = readPairs('pl');
    assert.deepEqual(pairs.map((pair) => pair.en), [
      'Check if it fits', 'EUR 490 a year per product, for any number of users.', 'Pricing',
    ]);
    assert.deepEqual(pairs[1], {
      en: 'EUR 490 a year per product, for any number of users.',
      text: '490 EUR rocznie za produkt, dowolna liczba użytkowników.',
      by: 'human',
      reviewed: 'human',
      project: 'small',
      date: '2026-12-02',
    });
    assert.deepEqual(cli(root, 'remember', '--locale', 'de'), { code: 1, out: lines('i18n remember: no locale de in the targets'), err: '' });
  } finally {
    removeProject(root);
  }
  // Two units with the same English and different translations (same by, same date): the first seen stays, nothing is "replaced".
  const twins = smallProject({
    'docs/a.md': lines('---', 'title: Free', '---', '', 'Free forever.'),
    'docs/pl/a.md': lines('---', 'title: Za darmo', '---', '', 'Za darmo na zawsze.'),
    'docs/xx/a.md': lines('---', 'title: Free', '---', '', 'Free forever.'),
    'docs/b.md': lines('---', 'title: Free', '---', '', 'Free forever.'),
    'docs/pl/b.md': lines('---', 'title: Bezpłatnie', '---', '', 'Bezpłatnie, bez końca.'),
    'docs/xx/b.md': lines('---', 'title: Free', '---', '', 'Free forever.'),
    // A pair for Pricing in a memoryFrom folder, and a catalog string without a letter.
    'other/memory/pl.jsonl': lines(pairLine({ en: 'Pricing', text: 'Cennik', by: 'human', reviewed: 'owner', project: 'other', date: '2026-11-25' })),
    'copy/en.json': { fitButton: 'Check if it fits', count: '2026' },
    'copy/pl.json': { fitButton: 'Sprawdź, czy pasuje', count: '2026' },
    'copy/xx.json': { fitButton: 'Check if it fits', count: '2026' },
    'i18n/config.json': { ...SMALL_CONFIG, memoryFrom: ['other/memory'] },
  });
  try {
    cli(twins, 'lock', '--all', '--all', '--date', '2026-12-01');
    const fromBefore = snapshot(join(twins, 'other'));
    const first = cli(twins, 'remember', '--locale', 'pl');
    assert.match(first.out, /^i18n remember: pl: [0-9]+ pairs in memory, [0-9]+ added, 0 replaced$/m);
    assert.match(cli(twins, 'remember', '--locale', 'pl').out, /, 0 added, 0 replaced$/m);
    const pairs = readPairsOf(twins, 'pl');
    assert.equal(pairs.find((pair) => pair.en === 'Free forever.').text, 'Za darmo na zawsze.');
    assert.equal(pairs.some((pair) => pair.en === '2026'), false, 'a catalog string without a letter is no pair');
    assert.deepEqual(snapshot(join(twins, 'other')), fromBefore, 'remember never writes to a memoryFrom folder');
    const bundle = JSON.parse(runCli(['context', 'copy:/count', 'pl', '--config', 'i18n/config.json'], twins).out);
    assert.deepEqual(bundle.memory, []);
  } finally {
    removeProject(twins);
  }
  const bare = smallProject({ 'i18n/config.json': { ...SMALL_CONFIG, memory: undefined } });
  try {
    assert.deepEqual(cli(bare, 'remember'), { code: 1, out: lines('i18n remember: the config names no memory folder'), err: '' });
  } finally {
    removeProject(bare);
  }
});

test('remember: a translation corrected twice on one date ends with the new text', () => {
  const root = smallProject();
  const en = 'EUR 490 a year per product, for any number of users.';
  const stored = () => readPairsOf(root, 'pl').find((pair) => pair.en === en);
  const correct = (text, ...by) => {
    writeFile(root, 'docs/pl/price.md', lines('---', 'title: Cennik', '---', '', text));
    assert.equal(cli(root, 'lock', 'pages:price.md', 'pl', ...by, '--date', '2026-12-01').code, 0);
    return cli(root, 'remember', '--locale', 'pl').out;
  };
  try {
    cli(root, 'lock', '--all', '--all', '--date', '2026-12-01');
    cli(root, 'remember', '--locale', 'pl');
    assert.equal(correct('490 EUR rocznie za produkt, poprawka.'), lines('i18n remember: pl: 3 pairs in memory, 0 added, 1 replaced'));
    assert.equal(stored().text, '490 EUR rocznie za produkt, poprawka.');
    assert.equal(cli(root, 'remember', '--locale', 'pl').out, lines('i18n remember: pl: 3 pairs in memory, 0 added, 0 replaced'));
    // The same for two corrections by a person on one date.
    const human = ['--by', 'human', '--reviewed', 'owner'];
    correct('490 EUR rocznie za produkt, ręcznie.', ...human);
    assert.equal(correct('490 EUR rocznie za produkt, ręcznie drugi raz.', ...human), lines('i18n remember: pl: 3 pairs in memory, 0 added, 1 replaced'));
    assert.deepEqual([stored().text, stored().by], ['490 EUR rocznie za produkt, ręcznie drugi raz.', 'human']);
    // A machine correction on that date never replaces the human pair, although the human text is no longer current.
    assert.equal(correct('490 EUR rocznie za produkt, maszynowo.'), lines('i18n remember: pl: 3 pairs in memory, 0 added, 0 replaced'));
    assert.deepEqual([stored().text, stored().by], ['490 EUR rocznie za produkt, ręcznie drugi raz.', 'human']);
  } finally {
    removeProject(root);
  }
});

test('remember: two units with one English text give a stable result, also after a correction on the same date', () => {
  const page = (text) => lines('---', 'title: Free', '---', '', text);
  const root = smallProject({
    'docs/a.md': page('Free forever.'), 'docs/pl/a.md': page('Za darmo na zawsze.'), 'docs/xx/a.md': page('Free forever.'),
    'docs/b.md': page('Free forever.'), 'docs/pl/b.md': page('Bezpłatnie, bez końca.'), 'docs/xx/b.md': page('Free forever.'),
  });
  const stored = () => readPairsOf(root, 'pl').find((pair) => pair.en === 'Free forever.').text;
  const correct = (name, text) => {
    writeFile(root, `docs/pl/${name}.md`, page(text));
    assert.equal(cli(root, 'lock', `pages:${name}.md`, 'pl', '--date', '2026-12-01').code, 0);
  };
  const remember = () => cli(root, 'remember', '--locale', 'pl').out;
  const stable = (text) => {
    for (let run = 0; run < 2; run++) {
      assert.match(remember(), /, 0 added, 0 replaced$/m);
      assert.equal(stored(), text);
    }
  };
  try {
    cli(root, 'lock', '--all', '--all', '--date', '2026-12-01');
    remember();
    stable('Za darmo na zawsze.');
    // The unit the pair does not come from is corrected: the stored text is still current and stays.
    correct('b', 'Bezpłatnie, zawsze.');
    stable('Za darmo na zawsze.');
    // The unit the pair comes from is corrected: the first current pair takes its place, once.
    correct('a', 'Za darmo, zawsze.');
    assert.match(remember(), /, 0 added, 1 replaced$/m);
    stable('Za darmo, zawsze.');
    // The stored text is now the translation of the second unit only: it is still current and stays.
    correct('b', 'Za darmo, zawsze.');
    correct('a', 'Darmowe na zawsze.');
    stable('Za darmo, zawsze.');
  } finally {
    removeProject(root);
  }
});
