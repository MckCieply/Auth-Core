// Tests of globs and the config (spec 0019, "Config").
import test from 'node:test';
import assert from 'node:assert/strict';
import { join, relative } from 'node:path';
import { matchGlob } from '../lib/glob.mjs';
import { loadConfig, abs, targetOf } from '../lib/config.mjs';
import { SMALL_CONFIG, makeProject, removeProject } from './helpers.mjs';

const [PAGES, COPY] = SMALL_CONFIG.sets;

test('glob: * stays inside a folder, ** crosses folders', () => {
  assert.equal(matchGlob('*.md', 'a.md'), true);
  assert.equal(matchGlob('*.md', 'guide/a.md'), false);
  assert.equal(matchGlob('**/*.md', 'a.md'), true);
  assert.equal(matchGlob('**/*.md', 'guide/deep/a.md'), true);
  assert.equal(matchGlob('**/*.md', 'a.mdx'), false);
  assert.equal(matchGlob('guide/**', 'guide/a/b.md'), true);
  assert.equal(matchGlob('404.mdx', '404.mdx'), true);
  assert.equal(matchGlob('404.mdx', 'guide/404.mdx'), false);
  assert.equal(matchGlob('a.b', 'aXb'), false);
  assert.equal(matchGlob('**', 'a.md'), true);
  assert.equal(matchGlob('**', 'guide/deep/a.md'), true);
  assert.equal(matchGlob('*', 'guide/a.md'), false);
  assert.equal(matchGlob('guide/**', 'guide'), false);
});

test('config: resolves root from the config folder and every path from root', () => {
  const root = makeProject({
    'site/i18n/config.json': {
      ...SMALL_CONFIG,
      kb: '../tools/i18n/kb',
      memoryFrom: ['../other/memory'],
      ownerLocales: ['pl'],
      models: { translator: 'sonnet' },
    },
  });
  try {
    const site = join(root, 'site');
    const file = join(site, 'i18n', 'config.json');
    for (const path of [file, relative(process.cwd(), file)]) {
      const config = loadConfig(path);
      assert.equal(config.file, file);
      assert.equal(config.root, site);
      assert.equal(config.lock, join(site, 'i18n', 'i18n.lock.json'));
      assert.equal(config.glossary, join(site, 'i18n', 'glossary.json'));
      assert.equal(config.memory, join(site, 'i18n', 'memory'));
      assert.equal(config.kb, join(root, 'tools', 'i18n', 'kb'));
      assert.deepEqual(config.memoryFrom, [join(root, 'other', 'memory')]);
      assert.equal(config.lessons, null);
      assert.equal(config.style, null);
      assert.deepEqual(config.targets, ['pl', 'xx']);
      assert.deepEqual(config.ownerLocales, ['pl']);
      assert.deepEqual(config.models, { translator: 'sonnet' });
    }
    const config = loadConfig(file);
    assert.deepEqual(config.sets[0], {
      name: 'pages', kind: 'document', source: 'docs', target: 'docs/{locale}', include: ['**/*.md'], exclude: [],
      frontMatter: ['title'], props: { Card: ['title'] }, linkBase: '/Auth-Core/', maxLength: null,
    });
    assert.deepEqual(config.sets[1], {
      name: 'copy', kind: 'catalog', source: 'copy/en.json', target: 'copy/{locale}.json', include: ['**/*'], exclude: [],
      frontMatter: [], props: {}, linkBase: null, maxLength: 60,
    });
    assert.equal(abs(config, 'docs'), join(site, 'docs'));
    assert.equal(targetOf(config.sets[0], 'pl'), 'docs/pl');
    assert.equal(targetOf(config.sets[1], 'xx'), 'copy/xx.json');
  } finally {
    removeProject(root);
  }
});

test('config: refuses unknown keys, bad locales, bad sets, naming the file', () => {
  const cases = [
    [{ extra: 1 }, 'unknown key "extra"'],
    [{ root: undefined }, 'the key "root" is required'],
    [{ project: '' }, '"project" must be a non-empty string'],
    [{ targets: ['pl', 'pl'] }, '"targets" lists a locale twice'],
    [{ targets: ['pl', 'en'] }, 'the source "en" cannot be a target'],
    [{ targets: ['Polish'] }, '"Polish" is not a locale code'],
    [{ ownerLocales: ['pl', 'pl'] }, '"ownerLocales" lists a locale twice'],
    [{ ownerLocales: ['de'] }, '"ownerLocales" names "de", which is not a target'],
    [{ models: { writer: 'sonnet' } }, 'unknown model role "writer"'],
    [{ sets: [{ ...PAGES, kind: 'page' }] }, 'set "pages": "kind" must be "document" or "catalog"'],
    [{ sets: [{ ...PAGES, target: 'docs/pl' }] }, 'set "pages": "target" must contain {locale}'],
    [{ sets: [{ ...PAGES, linkBase: '/Auth-Core' }] }, 'set "pages": "linkBase" must start and end with "/"'],
    [{ sets: [{ ...COPY, maxLength: 0 }] }, 'set "copy": "maxLength" must be a positive whole number'],
    [{ sets: [{ ...COPY, frontMatter: ['title'] }] }, 'set "copy": unknown key "frontMatter"'],
    [{ sets: [PAGES, PAGES] }, 'the set name "pages" is used twice'],
  ];
  for (const [change, message] of cases) {
    const root = makeProject({ 'i18n/config.json': { ...SMALL_CONFIG, ...change } });
    const file = join(root, 'i18n', 'config.json');
    try {
      assert.throws(() => loadConfig(file), { message: `${file}: ${message}` });
    } finally {
      removeProject(root);
    }
  }
  const root = makeProject({ 'i18n/config.json': [1, 2] });
  const file = join(root, 'i18n', 'config.json');
  try {
    assert.throws(() => loadConfig(file), { message: `${file}: the config must be a JSON object` });
  } finally {
    removeProject(root);
  }
});

test('config: a file it cannot read or parse throws an Error naming the file', () => {
  const root = makeProject({ 'i18n/bad.json': '{ "project": ' });
  try {
    const missing = join(root, 'i18n', 'none.json');
    assert.throws(() => loadConfig(missing), { message: `${missing}: cannot read the config (ENOENT)` });
    const bad = join(root, 'i18n', 'bad.json');
    assert.throws(
      () => loadConfig(bad),
      (error) => error instanceof Error && error.message.startsWith(`${bad}: the config is not JSON (`),
    );
  } finally {
    removeProject(root);
  }
});
