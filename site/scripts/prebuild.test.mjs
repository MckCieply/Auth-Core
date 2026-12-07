// Tests of the build checks and the pure functions of the site (spec 0018, "Prebuild"). Run: node --test scripts/*.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import { checkSummaries, checkBodies, pickPython, outcomeOf, brokenLinks, SUMMARY_LIMIT, SUMMARY_FILES, summaryFile, checkOpenApiFiles, OPENAPI_FROM } from './checks.mjs';
import { formatDate, splitBody, firstSentence, findRawHtml, serverVersions, compareVersions } from '../src/lib/versions.mjs';
import { languagePaths, langOf, pagePath, withBase, slugOf, BASE } from '../src/lib/paths.mjs';
import footnoteLabels, { localeOfFile } from '../src/lib/footnote-labels.mjs';
import { BINDING_LOCALES, CODES, LOCALES, SOURCE, TARGETS } from '../src/lib/locales.mjs';
import { BINDING_SLUGS, CATALOGS, bindingNote, copyFor, cssString } from '../src/lib/copy.mjs';
import { SUMMARIES, summariesFor } from '../src/lib/summaries.mjs';
import { NAV_SLUGS, sidebarItems, starlightLocales } from '../src/lib/site-nav.mjs';
import { DEVELOPER_PAGES } from '../src/lib/developer-pages.mjs';
import { existsSync, readFileSync, readdirSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

const PL = 'src/data/version-summaries.pl.json';
const EN = 'src/data/version-summaries.en.json';
const FULL = 'Full changelog: [CHANGELOG.md](https://github.com/MckCieply/Auth-Core/blob/v0.2.0/CHANGELOG.md)';
const BT = String.fromCharCode(96);
const versions = [
  { tag: 'v0.2.0', kind: 'server', version: '0.2.0', date: '2026-01-02', title: 'Auth-Core 0.2.0', body: 'Two.\n\n' + FULL + '\n' },
  { tag: 'v0.1.0', kind: 'server', version: '0.1.0', date: '2026-01-01', title: 'Auth-Core 0.1.0', body: 'One.\n\n' + FULL + '\n' },
  { tag: 'python-v0.1.1', kind: 'python', version: '0.1.1', date: '2026-01-03', title: 'auth-core-fastapi 0.1.1', body: 'Py.\n\n' + FULL + '\n' },
];
const goodPl = { '0.2.0': 'Dwa.', '0.1.0': 'Jeden.' };
const goodEn = { '0.2.0': 'Two.', '0.1.0': 'One.' };
const both = (pl, en) => ({ pl, en });

const SIX = [
  { code: 'en', label: 'English', lang: 'en' },
  { code: 'pl', label: 'Polski', lang: 'pl' },
  { code: 'de', label: 'Deutsch', lang: 'de' },
  { code: 'fr', label: 'Français', lang: 'fr' },
  { code: 'es', label: 'Español', lang: 'es' },
  { code: 'uk', label: 'Українська', lang: 'uk' },
];

test('locales: English is the source and first, the targets are the rest in order', () => {
  assert.equal(SOURCE, 'en');
  assert.equal(LOCALES[0].code, SOURCE);
  assert.deepEqual(CODES, LOCALES.map((locale) => locale.code));
  assert.deepEqual(TARGETS, CODES.slice(1));
  assert.deepEqual(BINDING_LOCALES, ['de', 'fr', 'es', 'uk']);
  assert.deepEqual(LOCALES.slice(0, 2), SIX.slice(0, 2));
  for (const locale of LOCALES) assert.deepEqual(Object.keys(locale), ['code', 'label', 'lang']);
});

test('versions: only server versions, in file order', () => {
  assert.deepEqual(serverVersions(versions).map((entry) => entry.version), ['0.2.0', '0.1.0']);
});

test('summaries: complete files pass', () => {
  assert.deepEqual(checkSummaries(versions, both(goodPl, goodEn)), []);
});

test('summaries: a version missing from the Polish file is named', () => {
  assert.deepEqual(checkSummaries(versions, both({ '0.2.0': 'Dwa.' }, goodEn)), [PL + ': no summary for 0.1.0']);
});

test('summaries: a version missing from the English file is named', () => {
  assert.deepEqual(checkSummaries(versions, both(goodPl, { '0.1.0': 'One.' })), [EN + ': no summary for 0.2.0']);
});

test('summaries: a key that is not a server version is named', () => {
  assert.deepEqual(checkSummaries(versions, both({ ...goodPl, '9.9.9': 'X.', '0.1.1': 'Py.' }, goodEn)), [
    PL + ': 9.9.9 is not a server version of CHANGELOG.md',
    PL + ': 0.1.1 is not a server version of CHANGELOG.md',
  ]);
});

test('summaries: 300 characters pass, 301 fail', () => {
  assert.equal(SUMMARY_LIMIT, 300);
  assert.deepEqual(checkSummaries(versions, both({ ...goodPl, '0.1.0': 'a'.repeat(300) }, goodEn)), []);
  assert.deepEqual(checkSummaries(versions, both(goodPl, { ...goodEn, '0.2.0': 'a'.repeat(301) })), [
    EN + ': the summary of 0.2.0 has 301 characters, more than 300',
  ]);
});

test('summaries: 300 Polish letters count as 300 characters', () => {
  assert.deepEqual(checkSummaries(versions, both({ ...goodPl, '0.2.0': 'ą'.repeat(300) }, goodEn)), []);
});

test('summaries: an empty summary is named', () => {
  assert.deepEqual(checkSummaries(versions, both({ ...goodPl, '0.1.0': '  ' }, goodEn)), [PL + ': the summary of 0.1.0 is empty']);
});

test('summaries: a file that is not an object from version to text is named', () => {
  assert.deepEqual(checkSummaries(versions, both(['Dwa.'], { ...goodEn, '0.1.0': 1 })), [
    PL + ': not an object from version to text',
    EN + ': not an object from version to text',
  ]);
});

test('summaries: one file per locale of the list', () => {
  assert.equal(summaryFile('de'), 'src/data/version-summaries.de.json');
  assert.deepEqual(Object.keys(SUMMARY_FILES), CODES);
  for (const code of CODES) assert.equal(SUMMARY_FILES[code], summaryFile(code));
});

test('summaries: a third language is checked like the others', () => {
  assert.deepEqual(checkSummaries(versions, { pl: goodPl, en: goodEn, de: { '0.2.0': 'X.' } }), [
    'src/data/version-summaries.de.json: no summary for 0.1.0',
  ]);
});

test('dates: every month in both languages, the day without a leading zero', () => {
  const en = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
  const pl = ['sty', 'lut', 'mar', 'kwi', 'maj', 'cze', 'lip', 'sie', 'wrz', 'paź', 'lis', 'gru'];
  for (let month = 1; month <= 12; month++) {
    const date = '2026-' + String(month).padStart(2, '0') + '-05';
    assert.equal(formatDate(date, 'en'), '5 ' + en[month - 1] + ' 2026');
    assert.equal(formatDate(date, 'pl'), '5 ' + pl[month - 1] + ' 2026');
  }
  assert.equal(formatDate('2026-11-24', 'en'), '24 Nov 2026');
  assert.equal(formatDate('2026-11-24', 'pl'), '24 lis 2026');
  assert.equal(formatDate('2026-10-01', 'pl'), '1 paź 2026');
});

test('dates: a malformed date, or a locale without a catalog, throws', () => {
  assert.throws(() => formatDate('2026-1-5', 'en'), /expected YYYY-MM-DD/);
  assert.throws(() => formatDate('2026-13-01', 'en'), /no such date/);
  assert.throws(() => formatDate('2026-11-24', 'xx'), /copyFor: no catalog for the locale "xx"/);
});

test('dates: the pattern and the month names come from the catalog of the locale', () => {
  for (const code of Object.keys(CATALOGS)) {
    const { months, pattern } = copyFor(code).date;
    assert.equal(months.length, 12, code);
    assert.equal(formatDate('2026-11-24', code), pattern.replace('{d}', '24').replace('{m}', months[10]).replace('{y}', '2026'), code);
  }
});

test('upgrading: cut in the middle ends at the next ### heading', () => {
  const body = ['Intro.', '', '### Added', '- a', '', '### Upgrading', '', '- run the migration', '- set X', '', '### Fixed', '- b', '', FULL, ''].join('\n');
  assert.deepEqual(splitBody(body), {
    upgrading: '- run the migration\n- set X',
    rest: 'Intro.\n\n### Added\n- a\n\n### Fixed\n- b',
    fullChangelog: FULL,
  });
});

test('upgrading: cut at the end ends before the Full changelog line', () => {
  const body = ['Intro.', '', '### Upgrading', '', 'Back up first.', '', FULL, ''].join('\n');
  assert.deepEqual(splitBody(body), { upgrading: 'Back up first.', rest: 'Intro.', fullChangelog: FULL });
});

test('upgrading: a body without Upgrading keeps everything', () => {
  assert.deepEqual(splitBody('Intro.\n\n### Added\n- a\n\n' + FULL + '\n'), {
    upgrading: '',
    rest: 'Intro.\n\n### Added\n- a',
    fullChangelog: FULL,
  });
});

test('upgrading: a body without the Full changelog line throws', () => {
  assert.throws(() => splitBody('Intro.\n'), /Full changelog/);
});

test('first sentence: a version number does not end it', () => {
  assert.equal(firstSentence('Moves from 0.3.0 to 0.4.0 without a migration. Then more.'), 'Moves from 0.3.0 to 0.4.0 without a migration.');
  assert.equal(firstSentence('Sign-in with GitHub (spec 0012). A second one.'), 'Sign-in with GitHub (spec 0012).');
  assert.equal(firstSentence('Ends on a version 0.4.0.'), 'Ends on a version 0.4.0.');
  assert.equal(firstSentence('No full stop at all'), 'No full stop at all');
  assert.equal(firstSentence('Poprawka: mail nie podaje roli. Druga.'), 'Poprawka: mail nie podaje roli.');
});

test('raw html: a tag in prose is found', () => {
  assert.deepEqual(findRawHtml('Text <b>bold</b> and <br/>.'), ['<b>', '</b>', '<br/>']);
  assert.deepEqual(findRawHtml('<details open>'), ['<details open>']);
});

test('raw html: code spans, fences, autolinks and a lone < are ignored', () => {
  const fence = BT.repeat(3);
  const text = ['Use ' + BT + '<b>' + BT + ' here, see <https://x.y/z>, 1 < 2 and a -> b.', fence + 'html', '<div>', fence, ''].join('\n');
  assert.deepEqual(findRawHtml(text), []);
});

test('bodies: a raw HTML tag and a missing Full changelog line are named', () => {
  const bad = [{ ...versions[0], body: 'Two <b>x</b>.\n\n' + FULL + '\n' }, { ...versions[1], body: 'One.\n' }, versions[2]];
  assert.deepEqual(checkBodies(bad), [
    'versions.json: v0.2.0: raw HTML <b> in the changelog section',
    'versions.json: v0.2.0: raw HTML </b> in the changelog section',
    'versions.json: v0.1.0: splitBody: the body has no line starting with "Full changelog: "',
  ]);
  assert.deepEqual(checkBodies(versions), []);
});

const STORE = 'Python was not found; run without arguments to install from the Microsoft Store, or disable this shortcut from Settings > Manage App Execution Aliases.';
const missing = { error: Object.assign(new Error('spawnSync ENOENT'), { code: 'ENOENT' }), status: null, stdout: null, stderr: null };
const passing = { status: 0, stdout: 'self-test ok\n', stderr: '' };
function fake(results) {
  const calls = [];
  const run = (command, args) => {
    calls.push([command, ...args].join(' '));
    return results[command];
  };
  return { run, calls };
}

test('python: the Windows stub of python3 and a missing python move on to py -3', () => {
  const { run, calls } = fake({ python3: { status: 9009, stdout: '', stderr: STORE + '\r\n' }, python: missing, py: passing });
  const picked = pickPython(run, 'scripts/release-notes.py');
  assert.deepEqual(picked.python, ['py', '-3']);
  assert.deepEqual(calls, [
    'python3 scripts/release-notes.py --self-test',
    'python scripts/release-notes.py --self-test',
    'py -3 scripts/release-notes.py --self-test',
  ]);
  assert.deepEqual(picked.tried, ['python3: exit 9009: ' + STORE, 'python: not found']);
});

test('python: when none passes, all three are named with their cause', () => {
  const failing = { status: 1, stdout: '', stderr: 'self-test FAILED: all-json body\n' };
  const { run } = fake({ python3: missing, python: failing, py: missing });
  const picked = pickPython(run, 'scripts/release-notes.py');
  assert.equal(picked.python, null);
  assert.deepEqual(picked.tried, ['python3: not found', 'python: exit 1: self-test FAILED: all-json body', 'py -3: not found']);
});

test('python: exit 0 without the self-test ok line does not pass', () => {
  assert.equal(outcomeOf({ status: 0, stdout: 'self-test okay\n', stderr: '' }), 'exit 0: self-test okay');
  assert.equal(outcomeOf({ status: 0, stdout: 'self-test ok\r\n', stderr: '' }), 'ok');
  assert.equal(outcomeOf(passing), 'ok');
});

const hrefs = (id) => languagePaths(id, SIX).map((link) => link.href);
const START = { en: '/Auth-Core/', pl: '/Auth-Core/pl/', de: '/Auth-Core/de/', fr: '/Auth-Core/fr/', es: '/Auth-Core/es/', uk: '/Auth-Core/uk/' };

test('language links: from each Start page, the other five Start pages', () => {
  assert.deepEqual(hrefs(''), ['/Auth-Core/pl/', '/Auth-Core/de/', '/Auth-Core/fr/', '/Auth-Core/es/', '/Auth-Core/uk/']);
  assert.deepEqual(hrefs('index'), hrefs(''));
  assert.deepEqual(hrefs('de'), ['/Auth-Core/', '/Auth-Core/pl/', '/Auth-Core/fr/', '/Auth-Core/es/', '/Auth-Core/uk/']);
  assert.deepEqual(hrefs('de/index'), hrefs('de'));
  assert.deepEqual(hrefs('pl'), ['/Auth-Core/', '/Auth-Core/de/', '/Auth-Core/fr/', '/Auth-Core/es/', '/Auth-Core/uk/']);
  for (const { code } of SIX) {
    const others = SIX.filter((locale) => locale.code !== code).map((locale) => START[locale.code]);
    assert.deepEqual(hrefs(code === 'en' ? '' : code), others, code);
    assert.deepEqual(hrefs(code === 'en' ? 'index' : code + '/index'), others, code + '/index');
  }
});

test('language links: from each inner page, the same page in the other five', () => {
  assert.deepEqual(hrefs('fit'), ['/Auth-Core/pl/fit/', '/Auth-Core/de/fit/', '/Auth-Core/fr/fit/', '/Auth-Core/es/fit/', '/Auth-Core/uk/fit/']);
  assert.deepEqual(hrefs('de/fit'), ['/Auth-Core/fit/', '/Auth-Core/pl/fit/', '/Auth-Core/fr/fit/', '/Auth-Core/es/fit/', '/Auth-Core/uk/fit/']);
  assert.deepEqual(hrefs('uk/versions/'), ['/Auth-Core/versions/', '/Auth-Core/pl/versions/', '/Auth-Core/de/versions/', '/Auth-Core/fr/versions/', '/Auth-Core/es/versions/']);
  for (const { code } of SIX) {
    const others = SIX.filter((locale) => locale.code !== code).map((locale) => START[locale.code] + 'compare/');
    assert.deepEqual(hrefs(code === 'en' ? 'compare' : code + '/compare'), others, code);
  }
});

test('language links: each link carries the label and lang of its locale; the site list gives every other locale', () => {
  assert.deepEqual(languagePaths('fr/compare', SIX).map(({ code, lang, label }) => [code, lang, label]), [
    ['en', 'en', 'English'], ['pl', 'pl', 'Polski'], ['de', 'de', 'Deutsch'], ['es', 'es', 'Español'], ['uk', 'uk', 'Українська'],
  ]);
  assert.deepEqual(languagePaths('fit').map((link) => link.code), TARGETS);
  assert.deepEqual(languagePaths(TARGETS[0] + '/fit').map((link) => link.code), CODES.filter((code) => code !== TARGETS[0]));
});

test('paths: pagePath and withBase add the base path; slugOf and langOf read the locale folder', () => {
  assert.equal(BASE, '/Auth-Core/');
  assert.equal(pagePath('en', ''), '/Auth-Core/');
  assert.equal(pagePath('pl', ''), '/Auth-Core/pl/');
  assert.equal(pagePath('pl', 'license'), '/Auth-Core/pl/license/');
  assert.equal(pagePath('uk', 'fit'), '/Auth-Core/uk/fit/');
  assert.equal(withBase('/favicon.svg'), '/Auth-Core/favicon.svg');
  assert.equal(slugOf('pl/compare'), 'compare');
  assert.equal(slugOf('de/index', SIX), '');
  assert.equal(slugOf('404'), '404');
  assert.equal(slugOf('pl/404'), '404');
  assert.equal(langOf('pl/fit'), 'pl');
  assert.equal(langOf('fit'), 'en');
  assert.equal(langOf(''), 'en');
  assert.equal(langOf('uk/fit', SIX), 'uk');
});

const built = new Set(['index.html', 'fit/index.html', 'pl/index.html', 'pl/fit/index.html', '_astro/a.css', 'favicon.svg']);
const exists = (path) => built.has(path);

test('links: good links, anchors, other hosts and assets pass', () => {
  const html = '<a href="/Auth-Core/fit/">x</a><a href="/Auth-Core/">s</a><a href="/Auth-Core">s</a><a href="#_top">t</a>'
    + '<a href="https://github.com/MckCieply/Auth-Core">g</a><a href="mailto:kontakt@toviq.pl">m</a>'
    + '<link rel="stylesheet" href="/Auth-Core/_astro/a.css"><img src="/Auth-Core/favicon.svg" alt=""><a href="pl/?x=1&amp;y=2">p</a>';
  assert.deepEqual(brokenLinks({ 'index.html': html }, exists, '/Auth-Core/'), []);
});

test('links: a component link without the base path is reported', () => {
  assert.deepEqual(brokenLinks({ 'pl/fit/index.html': '<a href="/fit/">x</a>' }, exists, '/Auth-Core/'), [
    'pl/fit/index.html: the link /fit/ is outside /Auth-Core/',
  ]);
});

test('links: a link to a missing page is reported', () => {
  assert.deepEqual(brokenLinks({ 'index.html': '<a href="/Auth-Core/nope/">x</a><a href="fit">y</a>' }, exists, '/Auth-Core/'), [
    'index.html: the link /Auth-Core/nope/ leads to no file',
  ]);
});

test('links: a malformed percent escape is reported, not thrown', () => {
  assert.deepEqual(brokenLinks({ 'index.html': '<a href="/Auth-Core/a%zz">x</a>' }, exists, '/Auth-Core/'), [
    'index.html: the link /Auth-Core/a%zz is not a valid URL',
  ]);
});

import { readFileSync as readText } from 'node:fs';
import { STEP_YAML } from '../src/lib/start-copy.mjs';

function shapeOf(value) {
  if (Array.isArray(value)) return value.map(shapeOf);
  if (value && typeof value === 'object') {
    return Object.fromEntries(Object.keys(value).sort().map((key) => [key, shapeOf(value[key])]));
  }
  return typeof value;
}

function leavesOf(value, path = '') {
  if (value && typeof value === 'object') return Object.entries(value).flatMap(([key, child]) => leavesOf(child, path + '/' + key));
  return [[path, value]];
}

test('copy: every catalog has the keys and list lengths of the English', () => {
  assert.equal(Object.keys(CATALOGS)[0], SOURCE);
  for (const [code, catalog] of Object.entries(CATALOGS)) assert.deepEqual(shapeOf(catalog), shapeOf(CATALOGS[SOURCE]), code);
});

test('copy: every leaf of the English catalog is a non-empty string, the top-level keys in order', () => {
  assert.deepEqual(Object.keys(CATALOGS[SOURCE]), ['start', 'footer', 'versions', 'sources', 'date', 'nav', 'compare', 'binding', 'notFound']);
  const leaves = leavesOf(CATALOGS[SOURCE]);
  assert.equal(leaves.length, 91);
  for (const [path, value] of leaves) assert.ok(typeof value === 'string' && value.trim() !== '', path);
});

test('copy: a locale without a catalog throws, naming the file', () => {
  assert.throws(() => copyFor('xx'), /copyFor: no catalog for the locale "xx" \(site\/src\/copy\/xx\.json\)/);
  assert.equal(copyFor(SOURCE), CATALOGS[SOURCE]);
});

test('copy: cssString quotes a label for a CSS content property', () => {
  const BS = String.fromCharCode(92);
  assert.equal(cssString('Pick it when'), "'Pick it when'");
  assert.equal(cssString("l'heure"), "'l" + BS + "'heure'");
  assert.equal(cssString('a' + BS + 'b'), "'a" + BS + BS + "b'");
});

test('copy: the headline is the title and the hero title of the Start page in every catalog', () => {
  for (const code of Object.keys(CATALOGS)) {
    const file = 'src/content/docs/' + (code === SOURCE ? '' : code + '/') + 'index.mdx';
    const text = readText(file, 'utf8').replace(/\r\n/g, '\n');
    assert.equal(/^title: (.*)$/m.exec(text)?.[1], copyFor(code).start.headline, file);
    assert.equal(/^  title: (.*)$/m.exec(text)?.[1], copyFor(code).start.headline, file + ' hero.title');
  }
});

test('summaries: summariesFor gives the file of the locale and throws for another', () => {
  assert.equal(summariesFor(SOURCE), SUMMARIES[SOURCE]);
  assert.deepEqual(Object.keys(SUMMARIES), Object.keys(CATALOGS));
  assert.throws(() => summariesFor('xx'), /summariesFor: no summaries for the locale "xx" \(site\/src\/data\/version-summaries\.xx\.json\)/);
});

test('start copy: the YAML of step 1 is the README example', () => {
  const readme = readText(new URL('../../README.md', import.meta.url), 'utf8').replace(/\r\n/g, '\n');
  assert.ok(readme.includes(STEP_YAML), 'README.md holds the four lines of STEP_YAML as one consecutive block');
  assert.equal(STEP_YAML.split('\n').length, 4);
});

test('theme: every url() of an asset in theme.css points at a file that exists', () => {
  const cssUrl = new URL('../src/styles/theme.css', import.meta.url);
  const css = readFileSync(cssUrl, 'utf8');
  const paths = [...css.matchAll(/url\(\s*(?:'([^']*)'|"([^"]*)"|([^)'"\s]*))\s*\)/g)]
    .map((m) => m[1] ?? m[2] ?? m[3])
    .filter((p) => p.startsWith('.'));
  assert.ok(paths.length >= 2, 'expected at least 2 relative url() in theme.css, found ' + paths.length);
  for (const p of paths) {
    const file = fileURLToPath(new URL(p, cssUrl));
    assert.ok(existsSync(file), 'theme.css points at a missing file: ' + p);
  }
});

function footnotesOn(url) {
  const heading = { type: 'element', tagName: 'h2', properties: { id: 'footnote-label', className: ['sr-only'] }, children: [{ type: 'text', value: 'Footnotes' }] };
  const link = { type: 'element', tagName: 'a', properties: { ariaLabel: 'Back to reference 1' }, children: [{ type: 'text', value: String.fromCharCode(0x21a9) }] };
  const plugin = footnoteLabels({ fileURL: new URL(url) });
  const ctx = {
    removeChildAt: (node, index) => node.children.splice(index, 1),
    appendChild: (node, child) => node.children.push(child),
    setProperty: (node, key, value) => { node.properties[key] = value; },
  };
  plugin.element[0].visit(heading, ctx);
  plugin.element[1].visit(link, ctx);
  assert.ok(!heading.properties.className.includes('sr-only'), 'heading must be visible');
  assert.equal(link.children.map((c) => c.value).join(''), String.fromCharCode(0x21a9, 0xfe0e));
  return { heading: heading.children.map((c) => c.value).join(''), label: link.properties.ariaLabel };
}

test('footnote labels: the heading and the back label are the catalog\'s for each locale', () => {
  for (const code of Object.keys(CATALOGS)) {
    const url = 'file:///C:/x/site/src/content/docs/' + (code === SOURCE ? '' : code + '/') + 'compare.mdx';
    const { heading, back } = copyFor(code).sources;
    assert.deepEqual(footnotesOn(url), { heading, label: back + ' 1' }, code);
  }
  assert.deepEqual(footnotesOn('file:///C:/x/site/src/content/docs/pl/compare.mdx'), { heading: 'Źródła', label: 'Powrót do miejsca z przypisem 1' });
  assert.deepEqual(footnotesOn('file:///C:/x/site/src/content/docs/compare.mdx'), { heading: 'Sources', label: 'Back to reference 1' });
});

test('footnote labels: the locale comes from the folder of the page, with either slash', () => {
  const BS = String.fromCharCode(92);
  assert.equal(localeOfFile(new URL('file:///C:/x/site/src/content/docs/pl/fit.mdx')), 'pl');
  assert.equal(localeOfFile({ pathname: ['C:', 'x', 'site', 'src', 'content', 'docs', 'pl', 'fit.mdx'].join(BS) }), 'pl');
  assert.equal(localeOfFile(new URL('file:///C:/x/site/src/content/docs/fit.mdx')), 'en');
  assert.equal(localeOfFile(new URL('file:///C:/x/site/src/content/docs/plan.mdx')), 'en');
  assert.equal(localeOfFile(undefined), 'en');
});

test('footnote labels: a back link keeps its children in order', () => {
  const sup = { type: 'element', tagName: 'sup', properties: {}, children: [{ type: 'text', value: '2' }] };
  const link = { type: 'element', tagName: 'a', properties: { ariaLabel: 'Back to reference 1-2' }, children: [{ type: 'text', value: String.fromCharCode(0x21a9) }, sup] };
  const ctx = {
    removeChildAt: (node, index) => node.children.splice(index, 1),
    appendChild: (node, child) => node.children.push(child),
    setProperty: (node, key, value) => { node.properties[key] = value; },
  };
  const plugin = footnoteLabels({ fileURL: new URL('file:///C:/x/site/src/content/docs/compare.mdx') });
  plugin.element[1].visit(link, ctx);
  assert.equal(link.children[0].value, String.fromCharCode(0x21a9, 0xfe0e));
  assert.equal(link.children[1], sup);
  assert.deepEqual(plugin.element[2].filter, ['th']);
  const emptyCell = { type: 'element', tagName: 'th', properties: {}, children: [] };
  const blankCell = { type: 'element', tagName: 'th', properties: {}, children: [{ type: 'text', value: '  ' }] };
  const textCell = { type: 'element', tagName: 'th', properties: {}, children: [{ type: 'text', value: 'Pick it when' }] };
  for (const cell of [emptyCell, blankCell, textCell]) plugin.element[2].visit(cell, ctx);
  assert.equal(emptyCell.properties.role, 'cell');
  assert.equal(blankCell.properties.role, 'cell');
  assert.equal(textCell.properties.role, undefined);
});

test('sidebar: the five labels are the catalog\'s for each locale', () => {
  const targets = Object.keys(CATALOGS).filter((code) => code !== SOURCE);
  const langOfCode = (code) => LOCALES.find((locale) => locale.code === code).lang;
  const items = sidebarItems(targets).slice(0, 5);
  assert.equal(sidebarItems(targets).length, 6);
  assert.deepEqual(NAV_SLUGS, ['fit', 'compare', 'pricing', 'license', 'versions']);
  assert.deepEqual(items.map((item) => item.slug), NAV_SLUGS);
  for (const item of items) {
    assert.deepEqual(Object.keys(item), ['slug', 'label', 'translations']);
    assert.equal(item.label, copyFor(SOURCE).nav[item.slug]);
    assert.deepEqual(Object.keys(item.translations), targets.map(langOfCode));
    for (const code of targets) assert.equal(item.translations[langOfCode(code)], copyFor(code).nav[item.slug], code + ' ' + item.slug);
  }
  assert.equal(items[0].label, 'Is it for me?');
  assert.equal(items[0].translations.pl, 'Czy to dla mnie?');
  assert.equal(items[4].translations.pl, 'Wersje');
});

test('starlight locales: the root is the source, every other locale by its code, in order', () => {
  const locales = starlightLocales(SIX);
  assert.deepEqual(Object.keys(locales), ['root', 'pl', 'de', 'fr', 'es', 'uk']);
  assert.deepEqual(locales.root, { label: 'English', lang: 'en' });
  assert.deepEqual(locales.pl, { label: 'Polski', lang: 'pl' });
  assert.deepEqual(locales.uk, { label: 'Українська', lang: 'uk' });
  assert.deepEqual(Object.keys(starlightLocales()), ['root', ...TARGETS]);
});

test('locales: no pl string literal in site/src or site/scripts outside the allowed files', () => {
  const allowed = (path) => path === 'src/lib/locales.mjs' || path.startsWith('src/copy/') || path.startsWith('src/content/')
    || path.endsWith('.test.mjs');
  const found = [];
  for (const folder of ['src', 'scripts']) {
    for (const name of readdirSync(folder, { recursive: true })) {
      const path = folder + '/' + String(name).split(String.fromCharCode(92)).join('/');
      if (!/\.(mjs|js|ts|astro|css)$/.test(path) || allowed(path)) continue;
      readFileSync(path, 'utf8').split('\n').forEach((line, index) => {
        if (/(['"])pl\1/.test(line)) found.push(path + ':' + (index + 1));
      });
    }
  }
  assert.deepEqual(found, []);
});

test('i18n config: the targets are the locales of the list without the source, in order', () => {
  const config = JSON.parse(readText('i18n/config.json', 'utf8'));
  assert.equal(config.project, 'auth-core-site');
  assert.equal(config.root, '..');
  assert.equal(config.source, SOURCE);
  assert.deepEqual(config.targets, TARGETS);
  assert.deepEqual(config.ownerLocales, ['pl']);
  assert.deepEqual(config.sets.map((set) => set.name), ['pages', 'copy', 'summaries']);
  const [pages, copy, summaries] = config.sets;
  assert.equal(pages.source, 'src/content/docs');
  assert.equal(copy.source, 'src/copy/' + SOURCE + '.json');
  assert.equal(summaries.source, summaryFile(SOURCE));
  for (const code of TARGETS) {
    assert.equal(pages.target.replace('{locale}', code), 'src/content/docs/' + code);
    assert.equal(copy.target.replace('{locale}', code), 'src/copy/' + code + '.json');
    assert.equal(summaries.target.replace('{locale}', code), summaryFile(code));
  }
  assert.deepEqual(pages.exclude, ['404.mdx', 'developers/**']);
  assert.equal(pages.linkBase, BASE);
  assert.equal(summaries.maxLength, SUMMARY_LIMIT);
});

test('locales: the six of the spec, in order', () => {
  assert.deepEqual(LOCALES, SIX);
  assert.deepEqual(CODES, ['en', 'pl', 'de', 'fr', 'es', 'uk']);
  assert.deepEqual(TARGETS, ['pl', 'de', 'fr', 'es', 'uk']);
});

test('binding note: License and Pricing in the binding locales, with both links', () => {
  const english = copyFor(SOURCE);
  assert.deepEqual(BINDING_SLUGS, ['license', 'pricing']);
  assert.deepEqual(bindingNote('de', 'license', english), {
    note: 'This page is a translation for convenience. The English page is binding.',
    english: 'Read the English page',
    englishHref: '/Auth-Core/license/',
    englishLang: 'en',
    license: 'LICENSE in the repository',
    licenseHref: 'https://github.com/MckCieply/Auth-Core/blob/main/LICENSE',
  });
  for (const code of BINDING_LOCALES) {
    for (const slug of BINDING_SLUGS) {
      const note = bindingNote(code, slug, english);
      assert.equal(note.englishHref, pagePath(SOURCE, slug), code + ' ' + slug);
      assert.equal(note.note, english.binding.note);
    }
  }
});

test('binding note: none in English and Polish, and none on other pages', () => {
  for (const slug of BINDING_SLUGS) {
    assert.equal(bindingNote('en', slug), null);
    assert.equal(bindingNote('pl', slug), null);
  }
  for (const code of BINDING_LOCALES) {
    for (const slug of ['', 'fit', 'compare', 'versions', '404']) assert.equal(bindingNote(code, slug), null, code + ' ' + slug);
  }
});

test('copy: a catalog and a summary file for every locale of the list', () => {
  assert.deepEqual(Object.keys(CATALOGS), CODES);
  assert.deepEqual(Object.keys(SUMMARIES), CODES);
  for (const item of sidebarItems()) assert.deepEqual(Object.keys(item.translations), TARGETS, item.slug ?? item.label);
});

test('dates: one date in each of the six locales', () => {
  assert.equal(formatDate('2026-11-24', 'en'), '24 Nov 2026');
  assert.equal(formatDate('2026-11-24', 'pl'), '24 lis 2026');
  assert.equal(copyFor('de').date.pattern, '{d}. {m} {y}');
  assert.equal(formatDate('2026-11-24', 'de'), '24. ' + copyFor('de').date.months[10] + ' 2026');
  for (const code of ['fr', 'es', 'uk']) {
    const { months, pattern } = copyFor(code).date;
    assert.deepEqual(pattern.match(/\{[dmy]\}/g).sort(), ['{d}', '{m}', '{y}'], code);
    assert.equal(formatDate('2026-11-24', code), pattern.replace('{d}', '24').replace('{m}', months[10]).replace('{y}', '2026'), code);
  }
});

test('binding note: the real catalogs of the binding locales', () => {
  for (const code of BINDING_LOCALES) {
    for (const slug of BINDING_SLUGS) {
      const note = bindingNote(code, slug);
      assert.equal(note.note, copyFor(code).binding.note, code);
      assert.equal(note.english, copyFor(code).binding.english, code);
      assert.equal(note.license, copyFor(code).binding.license, code);
      assert.equal(note.englishHref, '/Auth-Core/' + slug + '/');
      assert.notEqual(note.note, copyFor(SOURCE).binding.note, code + ': the note is translated');
    }
  }
});

test('links: text inside code is not a link', () => {
  const html = '<p><code dir="auto">&lt;a href="/auth/start"&gt;</code></p><pre><code>src="/x"</code></pre>';
  assert.deepEqual(brokenLinks({ 'index.html': html }, () => false, '/Auth-Core/'), []);
});

test('links: a broken link after a code span still fails', () => {
  assert.deepEqual(brokenLinks({ 'index.html': '<code>x</code><a href="/Auth-Core/nope/">y</a>' }, () => false, '/Auth-Core/'), [
    'index.html: the link /Auth-Core/nope/ leads to no file',
  ]);
});

test('versions: compared by major, minor and patch as numbers', () => {
  assert.ok(compareVersions('0.10.0', '0.9.0') > 0);
  assert.ok(compareVersions('0.7.0', '0.7.1') < 0);
  assert.equal(compareVersions('1.2.3', '1.2.3'), 0);
});

test('openapi: a file per server version from 0.7.0, and no other file', () => {
  const v = (version, kind = 'server') => ({ version, kind });
  assert.equal(OPENAPI_FROM, '0.7.0');
  assert.deepEqual(checkOpenApiFiles([v('0.6.0'), v('0.2.0', 'python')], []), []);
  assert.deepEqual(checkOpenApiFiles([v('0.7.0'), v('0.6.0')], ['0.7.0.json']), []);
  assert.deepEqual(checkOpenApiFiles([v('0.7.0'), v('0.6.0')], []),
    ['site/openapi/0.7.0.json is missing: copy docs/api/openapi.json to it in the commit of the changelog heading ## 0.7.0']);
  assert.deepEqual(checkOpenApiFiles([v('0.7.0')], ['0.7.0.json', '0.8.0.json', '0.6.0.json']), [
    'site/openapi/0.6.0.json names no server version 0.7.0 or later in the changelog',
    'site/openapi/0.8.0.json names no server version 0.7.0 or later in the changelog',
  ]);
  assert.deepEqual(checkOpenApiFiles([v('0.10.0'), v('0.9.0')], ['0.9.0.json', '0.10.0.json']), []);
});

test('sidebar: the group "Developers" last, the seven slugs in A1 order, the label of each catalog', () => {
  const targets = Object.keys(CATALOGS).filter((code) => code !== SOURCE);
  const langOfCode = (code) => LOCALES.find((locale) => locale.code === code).lang;
  const group = sidebarItems(targets).at(-1);
  assert.deepEqual(Object.keys(group), ['label', 'translations', 'items']);
  assert.equal(group.label, 'Developers');
  assert.equal(group.label, copyFor(SOURCE).nav.developers);
  assert.deepEqual(group.items, DEVELOPER_PAGES.map((page) => ({ slug: page.slug })));
  assert.deepEqual(Object.keys(group.translations), targets.map(langOfCode));
  for (const code of targets) {
    assert.equal(group.translations[langOfCode(code)], copyFor(code).nav.developers, code);
    assert.ok(copyFor(code).nav.developers, code + ' has nav.developers');
  }
});
