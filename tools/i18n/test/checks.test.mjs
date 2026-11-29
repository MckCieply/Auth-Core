// Tests of the content checks 2 to 10 (spec 0019, "Checks"); check 1 and the warnings of the lock are in lock.test.mjs.
// The translations are the pseudo-locale xx (the English with the changes a test needs) or the fixture's Polish pages.
import test from 'node:test';
import assert from 'node:assert/strict';
import { join } from 'node:path';
import { readDocument, BT } from '../lib/blocks.mjs';
import { readText } from '../lib/text.mjs';
import {
  checkDocument, checkCatalogShape, checkString, checkKeptTerms, expectLink,
} from '../lib/checks.mjs';
import { FIXTURE, lines } from './helpers.mjs';

const SET = {
  name: 'pages', kind: 'document', source: 'docs', target: 'docs/{locale}', include: ['**/*.mdx'], exclude: [],
  frontMatter: ['title', 'description'], props: { Card: ['title'] }, linkBase: '/Auth-Core/', maxLength: null,
};

function run(en, tr, extra = {}) {
  const ctx = { set: SET, locale: 'xx', keep: [], terms: [], enRel: 'docs/page.mdx', trRel: 'docs/xx/page.mdx', ...extra };
  return checkDocument(readDocument(en), readDocument(tr), ctx);
}

test('check 2: front matter', () => {
  const en = lines('---', 'title: Pricing', 'template: splash', '---', '', 'Text.');
  assert.deepEqual(run(en, en), { errors: [], warnings: [] });
  assert.deepEqual(run(en, lines('---', 'title: Price list', 'template: doc', 'extra: 1', '---', '', 'Text.')).errors, [
    'frontmatter, the key template is not text and differs from the English: "doc" against "splash"',
    'frontmatter, the key extra is not in the English',
  ]);
  assert.deepEqual(run(en, lines('---', 'title: ""', '---', '', 'Text.')).errors, [
    'frontmatter, the key title is empty',
    'frontmatter, the key template is missing',
  ]);
});

test('check 3: imports', () => {
  const card = "import { Card } from '@astrojs/starlight/components';";
  const en = lines(card, "import Picks from '../components/Picks.astro';", '', 'Text.');
  assert.deepEqual(run(en, lines(card, "import Picks from '../../components/Picks.astro';", '', 'Text.')).errors, []);
  assert.deepEqual(run(en, lines(card, "import Picks from '../components/Picks.astro';", '', 'Text.')).errors, [
    'import, line 2 points at docs/components/Picks.astro, the English line 2 at components/Picks.astro',
  ]);
  assert.deepEqual(run(en, lines(card, "import Cards from '../../components/Picks.astro';", '', 'Text.')).errors, [
    'import, line 2 imports Cards, the English line 2 imports Picks',
  ]);
  assert.deepEqual(run(en, lines(card, '', 'Text.')).errors, ['import, the translation has 1 import lines, the English 2']);
});

test('check 4: structure', () => {
  const en = lines('<CardGrid>', '  <Card title="Free">', '    - One.', '    - Two.', '  </Card>', '</CardGrid>');
  assert.deepEqual(run(en, lines('<CardGrid>', '  <Card title="No fee">', '    - One.', '    - Two.', '  </Card>', '</CardGrid>')).errors, []);
  assert.deepEqual(run(en, lines('<CardGrid>', '  <Card title="Free">', '    - One.', '    - Two.', '    - Three.', '  </Card>', '</CardGrid>')).errors, [
    'structure differs from the English: line 5 of the English is tag </Card> at depth 1, line 5 of the translation is item - at level 0 at depth 2',
  ]);
  assert.deepEqual(run(en, lines('<CardGrid>', '  <Card title="Free" icon="star">', '    - One.', '    - Two.', '  </Card>', '</CardGrid>')).errors, [
    'structure differs from the English: line 2 of the English is tag <Card title=<text>> at depth 1, line 2 of the translation is tag <Card title=<text> icon="star"> at depth 1',
  ]);
  assert.deepEqual(run(en, lines('<CardGrid>', '  <Card title="">', '    - One.', '    - Two.', '  </Card>', '</CardGrid>')).errors, [
    'structure, the text prop title of <Card> on line 2 is empty',
  ]);
  assert.deepEqual(run(lines('Text <Card title="Free">x</Card> here.'), lines('Text <Card title="">x</Card> here.')).errors, [
    'structure, the text prop title of <Card> on line 1 is empty',
  ]);
  assert.deepEqual(run(lines('## One', '', 'Two.'), lines('### One')).errors, [
    'structure differs from the English: line 1 of the English is heading 2 at depth 0, line 1 of the translation is heading 3 at depth 0',
  ]);
  assert.deepEqual(run(lines('One.', '', 'Two.'), lines('One.')).errors, [
    'structure differs from the English: line 3 of the English is paragraph at depth 0, the translation has ended',
  ]);
  assert.deepEqual(run(lines('One.', '', 'Two.'), lines('<div class="x">', '  One.', '</div>')).errors, [
    'structure differs from the English: line 1 of the English is paragraph at depth 0, line 1 of the translation is tag <div class="x"> at depth 0',
  ]);
  assert.deepEqual(run(en, lines('<CardGrid>', '  <Card title="Free">', '    - One.')).errors, [
    'reader, line 1 of the translation cannot be placed: the tag <CardGrid> is not closed',
    'reader, line 2 of the translation cannot be placed: the tag <Card> is not closed',
  ]);
});

test('check 5: code', () => {
  const fence = BT + BT + BT;
  const en = lines('Run ' + BT + 'npm test' + BT + ' and <CurrentVersion />.', '', fence + 'sh', 'npm ci', fence);
  assert.deepEqual(run(en, lines('Start ' + BT + 'npm test' + BT + ', then <CurrentVersion />.', '', fence + 'sh', 'npm ci', fence)).errors, []);
  assert.deepEqual(run(en, lines('Run ' + BT + 'npm run test' + BT + ' and <CurrentVersion lang="pl" />.', '', fence + 'sh', 'npm install', fence)).errors, [
    'code, ' + BT + 'npm test' + BT + ' of the English is missing',
    'code, <CurrentVersion /> of the English is missing',
    'code, ' + BT + 'npm run test' + BT + ' is not in the English',
    'code, <CurrentVersion lang="pl" /> is not in the English',
    'code, the code block on line 3 differs from the English one on line 3',
  ]);
});

test('check 6: links', () => {
  const en = lines('[See pricing](/Auth-Core/pricing/ "Pricing") and [GitHub](https://github.com/MckCieply/Auth-Core).');
  assert.deepEqual(run(en, lines('[Pricing](/Auth-Core/xx/pricing/ "Price list") and [GitHub](https://github.com/MckCieply/Auth-Core).')).errors, []);
  assert.deepEqual(run(en, lines('[See pricing](/Auth-Core/pricing/ "Pricing") and [GitHub](https://github.com/MckCieply/Auth-Core).')).errors, [
    'link /Auth-Core/pricing/ should be /Auth-Core/xx/pricing/',
  ]);
  assert.deepEqual(run(en, lines('[See pricing](/Auth-Core/xx/pricing/ "Pricing") and GitHub.')).errors, [
    'link https://github.com/MckCieply/Auth-Core of the English is missing',
  ]);
  assert.deepEqual(run(en, lines('[See pricing](/Auth-Core/xx/pricing/ "Pricing") and [GitHub](https://github.com/MckCieply/Auth-Core), [more](https://example.com).')).errors, [
    'link https://example.com is not in the English',
  ]);
  assert.deepEqual(run(en, lines('[See pricing](/Auth-Core/xx/pricing/) and [GitHub](https://github.com/MckCieply/Auth-Core "GitHub").')).errors, [
    'link /Auth-Core/xx/pricing/ has no title, the English has one',
    'link https://github.com/MckCieply/Auth-Core has a title, the English has none',
  ]);
});

test('links: an anchor, the Start page, a file and an empty title', () => {
  assert.equal(expectLink('/Auth-Core/pricing/#price', '/Auth-Core/', 'de'), '/Auth-Core/de/pricing/#price');
  assert.equal(expectLink('/Auth-Core/', '/Auth-Core/', 'de'), '/Auth-Core/de/');
  assert.equal(expectLink('/Auth-Core/favicon.svg', '/Auth-Core/', 'de'), '/Auth-Core/favicon.svg');
  assert.equal(expectLink('https://example.com/', '/Auth-Core/', 'de'), 'https://example.com/');
  assert.equal(expectLink('/Auth-Core/pricing/', null, 'de'), '/Auth-Core/pricing/');
  const en = lines('[Price](/Auth-Core/pricing/#price), [Start](/Auth-Core/), [icon](/Auth-Core/favicon.svg) and [a](/Auth-Core/fit/ "").');
  assert.deepEqual(run(en, lines('[Price](/Auth-Core/xx/pricing/#price), [Start](/Auth-Core/xx/), [icon](/Auth-Core/favicon.svg) and [a](/Auth-Core/xx/fit/ "").')).errors, []);
  assert.deepEqual(run(en, lines('[Price](/Auth-Core/pricing/#price), [Start](/Auth-Core/xx/), [icon](/Auth-Core/favicon.svg) and [a](/Auth-Core/xx/fit/ "").')).errors, [
    'link /Auth-Core/pricing/#price should be /Auth-Core/xx/pricing/#price',
  ]);
  assert.deepEqual(run(en, lines('[Price](/Auth-Core/xx/pricing/#price), [Start](/Auth-Core/), [icon](/Auth-Core/favicon.svg) and [a](/Auth-Core/xx/fit/ "").')).errors, [
    'link /Auth-Core/ should be /Auth-Core/xx/',
  ]);
  assert.deepEqual(run(en, lines('[Price](/Auth-Core/xx/pricing/#price), [Start](/Auth-Core/xx/), [icon](/Auth-Core/xx/favicon.svg) and [a](/Auth-Core/xx/fit/ "").')).errors, [
    'link /Auth-Core/xx/favicon.svg should be /Auth-Core/favicon.svg',
  ]);
  assert.deepEqual(run(en, lines('[Price](/Auth-Core/xx/pricing/#price), [Start](/Auth-Core/xx/), [icon](/Auth-Core/favicon.svg) and [a](/Auth-Core/xx/fit/ "Fit").')).errors, [
    'link /Auth-Core/xx/fit/ has a title, the English title is empty',
  ]);
  const tagEn = (href) => lines('Go <Card href="' + href + '">x</Card>.');
  assert.deepEqual(run(tagEn('/Auth-Core/pricing/'), tagEn('/Auth-Core/xx/pricing/')).errors, []);
  assert.deepEqual(run(tagEn('/Auth-Core/pricing/'), tagEn('/Auth-Core/pricing/')).errors, [
    'link /Auth-Core/pricing/ should be /Auth-Core/xx/pricing/',
  ]);
  assert.deepEqual(run(tagEn('mailto:a@b.c'), tagEn('mailto:a@b.c')).errors, []);
  assert.deepEqual(run(tagEn('mailto:a@b.c'), tagEn('mailto:d@b.c')).errors, [
    'code, <Card href="mailto:a@b.c"> of the English is missing',
    'code, <Card href="mailto:d@b.c"> is not in the English',
  ]);
  // a query string: the path is empty, so the link is a page and gains the locale
  assert.deepEqual(run(lines('[a](/Auth-Core/?x=1)'), lines('[a](/Auth-Core/xx/?x=1)')).errors, []);
  assert.deepEqual(run(lines('[a](/Auth-Core/?x=1)'), lines('[a](/Auth-Core/?x=1)')).errors, [
    'link /Auth-Core/?x=1 should be /Auth-Core/xx/?x=1',
  ]);
  assert.equal(expectLink('/Auth-Core/?x=1', '/Auth-Core/', 'de'), '/Auth-Core/de/?x=1');
});

test('check 7: footnotes', () => {
  const inLink = lines('Text [see[^a]](/x/) end', '', '[^a]: Source: https://example.com/a');
  assert.deepEqual(run(inLink, inLink).errors, []);
  assert.ok(run(inLink, lines('Text [see](/x/) end', '', '[^a]: Source: https://example.com/a')).errors.includes('footnote reference [^a] of the English is missing'));
  const en = lines('A claim[^a] and another[^b].', '', '[^a]: Source A: https://example.com/a', '[^b]: Source B: https://example.com/b');
  assert.deepEqual(run(en, en).errors, []);
  assert.deepEqual(run(en, lines('A claim[^a] and another[^c].', '', '[^a]: Source A: https://example.com/a', '[^c]: Source B: https://example.com/b')).errors, [
    'structure differs from the English: line 4 of the English is footnote [^b] at depth 0, line 4 of the translation is footnote [^c] at depth 0',
    'footnote reference [^b] of the English is missing',
    'footnote reference [^c] is not in the English',
    'footnote definition [^b] of the English is missing',
    'footnote definition [^c] is not in the English',
  ]);
  assert.deepEqual(run(en, lines('A claim[^a] and another[^b].', '', '[^a]: Source A: https://example.com/a', '[^b]: Source B: https://example.com/c')).errors, [
    'footnote [^b] links https://example.com/c instead of https://example.com/b',
  ]);
  assert.deepEqual(run(en, lines('A claim[^a] and another.', '', '[^a]: Source A: https://example.com/a', '[^b]: Source B: https://example.com/b')).errors, [
    'footnote reference [^b] of the English is missing',
  ]);
});

test('check 8: numbers', () => {
  for (const sep of [' ', String.fromCharCode(0xa0), String.fromCharCode(0x202f), '.']) {
    assert.deepEqual(run(lines('For 10000 users.'), lines('For 10' + sep + '000 users.')).errors, []);
  }
  assert.deepEqual(run(lines('For 10000 users.'), lines('For 12 000 users.')).errors, [
    'number 10000 of the English is missing',
    'number 12000 is not in the English',
  ]);
  const en = lines('---', 'title: Version 0.4.0', '---', '', '**EUR 490** a year, 2.5 times, for 10 users.');
  assert.deepEqual(run(en, lines('---', 'title: Version 0.4.0', '---', '', '**490 EUR** a year, 2,5 times, for 10 users.')).errors, []);
  assert.deepEqual(run(en, lines('---', 'title: Version 0.4.0', '---', '', '**450 EUR** a year, 2,5 times, for 10 users.')).errors, [
    'number 490 of the English is missing',
    'number 450 is not in the English',
  ]);
  assert.deepEqual(run(en, lines('---', 'title: Version 0.4.1', '---', '', '**EUR 490** a year, 2.5 times, for 10 users.')).errors, [
    'number 0 of the English is missing',
    'number 1 is not in the English',
  ]);
  // footnote ids and link targets are not prose: ba-2fa and /v2/ carry no number
  assert.deepEqual(run(lines('With 2FA[^ba-2fa], see [docs](https://example.com/v2/).', '', '[^ba-2fa]: Two: https://example.com/2fa'),
    lines('With 2FA[^ba-2fa], see [the docs](https://example.com/v2/).', '', '[^ba-2fa]: Two: https://example.com/2fa')).errors, []);
});

test('check 9: kept terms', () => {
  const keep = ['Docker', 'GitHub'];
  const en = lines('---', 'title: Docker image', '---', '', 'It runs with Docker; sign in with GitHub.');
  assert.deepEqual(run(en, lines('---', 'title: Docker image', '---', '', 'It runs with Dockerem; sign in with GitHub.'), { keep }).errors, []);
  assert.deepEqual(run(en, lines('---', 'title: Docker image', '---', '', 'It runs with Docker; sign in with Githubie.'), { keep }).errors, [
    'keep, the term GitHub of the English is missing (it stays as written)',
  ]);
  assert.deepEqual(run(en, lines('---', 'title: Image', '---', '', 'It runs with Docker; sign in with GitHub.'), { keep }).errors, [
    'keep, the term Docker of the English is missing (it stays as written)',
  ]);
  const card = (title) => lines('<Card title="' + title + '">', '  Text.', '</Card>');
  assert.deepEqual(run(card('GitHub sign-in'), card('Sign-in'), { keep }).errors, [
    'keep, the term GitHub of the English is missing (it stays as written)',
  ]);
});

test('kept terms: an ending passes, inside a longer word or another case fails, JWKS alone needs no JWT', () => {
  const keep = ['Docker', 'GitHub', 'JWT'];
  const en = 'It runs on a small x86-64 Linux VPS with Docker; sign-in with Google, Microsoft and GitHub is optional.';
  const pl = 'Działa na małym VPS z Linuksem x86-64 i Dockerem; logowanie przez Google, Microsoft i GitHub jest opcjonalne.';
  assert.deepEqual(checkKeptTerms(en, pl, keep), []);
  assert.deepEqual(checkKeptTerms('Check the JWT.', 'Check the JWTs.', keep), []);
  assert.deepEqual(checkKeptTerms('Sign in with GitHub.', 'Sign in with MyGitHub.', keep), [
    'keep, the term GitHub of the English is missing (it stays as written)',
  ]);
  assert.deepEqual(checkKeptTerms('Sign in with GitHub.', 'Sign in with Githubie.', keep), [
    'keep, the term GitHub of the English is missing (it stays as written)',
  ]);
  assert.deepEqual(checkKeptTerms('Sign in with GitHub.', 'Sign in with github.', keep), [
    'keep, the term GitHub of the English is missing (it stays as written)',
  ]);
  assert.deepEqual(checkKeptTerms('Any library that reads a JWKS.', 'Any library.', keep), []);
  assert.deepEqual(checkKeptTerms('Auth-Core runs.', 'AuthCore runs.', ['Auth-Core']), [
    'keep, the term Auth-Core of the English is missing (it stays as written)',
  ]);
});

test('check 10: catalogs', () => {
  const en = { a: 'Hello {name}', list: ['x', 'y'], nested: { b: 'Price: 490' }, count: 'Three' };
  assert.deepEqual(checkCatalogShape(en, structuredClone(en)), []);
  assert.deepEqual(checkCatalogShape(en, { a: 'Hello' }), []);
  assert.deepEqual(checkCatalogShape(en, { a: 'Hello', list: ['x', 'y', 'z'], nested: 'flat', count: 3, extra: 'e' }), [
    'catalog, the key /list/2 is not in the English',
    'catalog, the value at /nested is a string, the English has an object',
    'catalog, the value at /count is a number, only strings are allowed',
    'catalog, the key /extra is not in the English',
  ]);
  assert.deepEqual(checkCatalogShape(en, { list: { 0: 'x' }, a: { b: 'c' } }), [
    'catalog, the value at /list is an object, the English has an array',
    'catalog, the value at /a is an object, the English has a string',
  ]);
  assert.deepEqual(checkCatalogShape(en, ['x']), ['catalog, the file must hold an object, it holds an array']);
  const ctx = { set: { maxLength: 20 }, keep: ['Auth-Core'], terms: [] };
  assert.deepEqual(checkString('Hello {name}', 'Hello {name}', ctx), { errors: [], warnings: [] });
  assert.deepEqual(checkString('Hello {name}', ' ', ctx).errors, ['catalog, the string is empty']);
  assert.deepEqual(checkString('Hello {name}', 'Hello {nam}', ctx).errors, [
    'catalog, the placeholder {name} of the English is missing',
    'catalog, the placeholder {nam} is not in the English',
  ]);
  assert.deepEqual(checkString('Short', 'A string far longer than twenty', ctx).errors, [
    'catalog, the string has 31 characters, more than 20',
  ]);
  // maxLength counts code points: 20 characters outside the BMP are 40 UTF-16 units and pass
  assert.deepEqual(checkString('Short', String.fromCodePoint(0x1d11e).repeat(20), ctx).errors, []);
  assert.deepEqual(checkString('Short', 'ł'.repeat(21), ctx).errors, ['catalog, the string has 21 characters, more than 20']);
  assert.deepEqual(checkString('Price: 490', 'Price: 450', ctx).errors, [
    'number 490 of the English is missing',
    'number 450 is not in the English',
  ]);
  assert.deepEqual(checkString('Auth-Core runs', 'Auth Core runs', ctx).errors, [
    'keep, the term Auth-Core of the English is missing (it stays as written)',
  ]);
  assert.deepEqual(checkString('Hello', 'Hello', { set: { maxLength: null }, keep: [], terms: [] }), { errors: [], warnings: [] });
});

test('terms: a preferred term not found is a warning', () => {
  const terms = [{ en: 'company', translation: 'firma' }];
  const en = lines('- A company evaluating Auth-Core before buying.');
  assert.deepEqual(run(en, lines('- Firma, która ocenia Auth-Core przed zakupem.'), { terms }), { errors: [], warnings: [] });
  assert.deepEqual(run(en, en, { terms }), {
    errors: [],
    warnings: ['term, the glossary term company is not translated as firma (a warning, the reviewer judges it)'],
  });
  assert.deepEqual(checkString('A company', 'A company', { set: { maxLength: null }, keep: [], terms }), {
    errors: [],
    warnings: ['term, the glossary term company is not translated as firma (a warning, the reviewer judges it)'],
  });
  // a word boundary: company is not found inside accompany
  assert.deepEqual(checkString('They accompany us', 'They accompany us', { set: { maxLength: null }, keep: [], terms }).warnings, []);
  assert.deepEqual(checkString('A company', 'We accompany', { set: { maxLength: null }, keep: [], terms }).warnings, [
    'term, the glossary term company is not translated as firma (a warning, the reviewer judges it)',
  ]);
  // companies does not hold company: no warning for a term the English does not use
  assert.deepEqual(checkString('Many companies', 'Many companies', { set: { maxLength: null }, keep: [], terms }).warnings, []);
});

test('fixture: the pages pass every check against their Polish twins', () => {
  const set = { ...SET, frontMatter: ['title', 'description', 'hero.title'] };
  const keep = ['PostgreSQL', 'Docker', 'GitHub', 'JWT', 'JWKS', 'RS256', 'Auth-Core'];
  for (const name of ['compare.mdx', 'index.mdx', 'pricing.mdx']) {
    const en = readDocument(readText(join(FIXTURE, 'docs', name)));
    const pl = readDocument(readText(join(FIXTURE, 'docs', 'pl', name)));
    const ctx = { set, locale: 'pl', keep, terms: [], enRel: `docs/${name}`, trRel: `docs/pl/${name}` };
    assert.deepEqual(checkDocument(en, pl, ctx), { errors: [], warnings: [] }, name);
  }
});
