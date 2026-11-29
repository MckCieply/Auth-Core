// Tests of units: document files, catalog leaves by JSON Pointer, the files and texts of a unit (spec 0019, "Units").
import test from 'node:test';
import assert from 'node:assert/strict';
import { join } from 'node:path';
import { loadConfig } from '../lib/config.mjs';
import {
  listDocumentFiles, listTargetFiles, listUnits, createFileCache, escapeKey, unescapeKey, getPointer,
  englishFile, translationFile, englishText, translationText,
} from '../lib/units.mjs';
import { SMALL_CONFIG, SMALL, makeProject, removeProject, smallProject } from './helpers.mjs';

const [PAGES, COPY] = SMALL_CONFIG.sets;

test('units: document files skip locale folders and follow include and exclude', () => {
  const root = makeProject({
    'i18n/config.json': { ...SMALL_CONFIG, sets: [{ ...PAGES, include: ['**/*.md', '**/*.mdx'], exclude: ['draft/**'] }] },
    'docs/index.mdx': 'x\n',
    'docs/guide/start.md': 'x\n',
    'docs/guide/404.mdx': 'x\n',
    'docs/guide/notes.txt': 'x\n',
    'docs/guide/pl/start.md': 'x\n',
    'docs/draft/new.md': 'x\n',
    'docs/pl/index.mdx': 'x\n',
    'docs/pl/only-polish.md': 'x\n',
    'docs/xx/guide/ok.md': 'x\n',
    'docs/xx/guide/pl/skipped.md': 'x\n',
  });
  try {
    const config = loadConfig(join(root, 'i18n', 'config.json'));
    assert.deepEqual(listDocumentFiles(config, config.sets[0]), ['guide/404.mdx', 'guide/start.md', 'index.mdx']);
    assert.deepEqual(listTargetFiles(config, config.sets[0], 'pl'), ['index.mdx', 'only-polish.md']);
    assert.deepEqual(listTargetFiles(config, config.sets[0], 'xx'), ['guide/ok.md']);
  } finally {
    removeProject(root);
  }
});

test('units: catalog leaves by JSON Pointer, escaped keys, non-string leaves are problems', () => {
  const root = makeProject({
    'i18n/config.json': { ...SMALL_CONFIG, sets: [COPY] },
    'copy/en.json': {
      start: { headline: 'Sign-in for products used by many companies.', benefits: [{ title: 'Out of your API path.' }] },
      'a/b': 'slash',
      'm~n': 'tilde',
      '0.4.0': 'version',
      count: 3,
      flag: true,
      none: null,
    },
  });
  try {
    const config = loadConfig(join(root, 'i18n', 'config.json'));
    const { units, problems } = listUnits(config, createFileCache());
    assert.deepEqual(units.map((unit) => unit.id), [
      'copy:/start/headline', 'copy:/start/benefits/0/title', 'copy:/a~1b', 'copy:/m~0n', 'copy:/0.4.0',
    ]);
    assert.deepEqual(problems, [
      { level: 'error', unit: 'copy:/count', locale: 'en', cause: 'catalog, the value at /count is a number, only strings are allowed' },
      { level: 'error', unit: 'copy:/flag', locale: 'en', cause: 'catalog, the value at /flag is a boolean, only strings are allowed' },
      { level: 'error', unit: 'copy:/none', locale: 'en', cause: 'catalog, the value at /none is null, only strings are allowed' },
    ]);
    assert.equal(escapeKey('a/b~c'), 'a~1b~0c');
    assert.equal(unescapeKey('a~1b~0c'), 'a/b~c');
    assert.equal(unescapeKey('~01'), '~1');
    const doc = { 'a/b': ['x', 'y'] };
    assert.deepEqual(getPointer(doc, '/a~1b/1'), { found: true, value: 'y' });
    assert.deepEqual(getPointer(doc, '/a~1b/2'), { found: false });
    assert.deepEqual(getPointer(doc, '/a~1b/01'), { found: false });
    assert.deepEqual(getPointer({}, '/toString'), { found: false });
    assert.deepEqual(getPointer(doc, 'a~1b/1'), { found: false });
    assert.deepEqual(getPointer(doc, ''), { found: true, value: doc });
  } finally {
    removeProject(root);
  }
});

test('units: translation texts and files, missing ones are null', () => {
  const root = smallProject({ 'docs/xx/price.md': null, 'copy/xx.json': {} });
  try {
    const config = loadConfig(join(root, 'i18n', 'config.json'));
    const cache = createFileCache();
    const { units, problems } = listUnits(config, cache);
    assert.deepEqual(problems, []);
    assert.deepEqual(units.map((unit) => unit.id), ['pages:price.md', 'copy:/fitButton']);
    const [page, button] = units;
    assert.equal(page.key, 'price.md');
    assert.equal(button.key, '/fitButton');
    assert.equal(englishFile(config, page), join(root, 'docs', 'price.md'));
    assert.equal(translationFile(config, page, 'pl'), join(root, 'docs', 'pl', 'price.md'));
    assert.equal(englishFile(config, button), join(root, 'copy', 'en.json'));
    assert.equal(translationFile(config, button, 'pl'), join(root, 'copy', 'pl.json'));
    assert.equal(englishText(config, cache, page), SMALL['docs/price.md']);
    assert.equal(translationText(config, cache, page, 'pl'), SMALL['docs/pl/price.md']);
    assert.equal(translationText(config, cache, page, 'xx'), null);
    assert.equal(englishText(config, cache, button), 'Check if it fits');
    assert.equal(translationText(config, cache, button, 'pl'), 'Sprawdź, czy pasuje');
    assert.equal(translationText(config, cache, button, 'xx'), null);
    assert.equal(translationText(config, cache, button, 'de'), null);
    // a folder where a file is expected reads as missing, not as a raw EISDIR
    assert.equal(cache.text(join(root, 'docs')), null);
    assert.equal(cache.json(join(root, 'docs')).missing, true);
  } finally {
    removeProject(root);
  }
});

test('units: a missing source folder or catalog throws naming the config', () => {
  const cases = [
    [{ 'docs/price.md': null, 'docs/pl/price.md': null, 'docs/xx/price.md': null }, 'set "pages": the source folder docs does not exist'],
    [{ 'copy/en.json': null }, 'set "copy": the catalog copy/en.json does not exist'],
    [{ 'copy/en.json': '"just text"\n' }, 'set "copy": the catalog copy/en.json must be an object or an array'],
  ];
  for (const [overrides, message] of cases) {
    const root = smallProject(overrides);
    const file = join(root, 'i18n', 'config.json');
    try {
      const config = loadConfig(file);
      assert.throws(() => listUnits(config, createFileCache()), { message: `${file}: ${message}` });
    } finally {
      removeProject(root);
    }
  }
  const root = smallProject({ 'copy/en.json': '{ "fitButton": ' });
  const file = join(root, 'i18n', 'config.json');
  try {
    assert.throws(
      () => listUnits(loadConfig(file), createFileCache()),
      (error) => error.message.startsWith(`${file}: set "copy": the catalog copy/en.json is not JSON (`),
    );
  } finally {
    removeProject(root);
  }
});
