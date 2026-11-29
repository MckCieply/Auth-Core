// Test helpers of the i18n kit: temporary projects, the command line, the fixture. Every path comes from this file's URL,
// never from the cwd, so the tests run the same from the repository root and from site/.
import { mkdtempSync, mkdirSync, writeFileSync, rmSync, readdirSync, readFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
import { spawnSync, execFileSync } from 'node:child_process';
import { normalise } from '../lib/text.mjs';

export const KIT = fileURLToPath(new URL('..', import.meta.url));
export const CLI = join(KIT, 'cli.mjs');
export const FIXTURE = join(KIT, 'test', 'fixture');

// Writes one file under root; an object or array is written as JSON with two-space indentation and a final newline.
export function writeFile(root, rel, content) {
  const file = join(root, rel);
  mkdirSync(dirname(file), { recursive: true });
  const text = typeof content === 'string' ? content : JSON.stringify(content, null, 2) + '\n';
  writeFileSync(file, text, 'utf8');
  return file;
}

export function makeProject(files) {
  const root = mkdtempSync(join(tmpdir(), 'i18n-'));
  for (const [rel, content] of Object.entries(files)) writeFile(root, rel, content);
  return root;
}

export function removeProject(root) {
  rmSync(root, { recursive: true, force: true });
}

// Runs the kit's CLI with the running Node; output is normalised to LF.
export function runCli(args, cwd = KIT) {
  const result = spawnSync(process.execPath, [CLI, ...args], { cwd, encoding: 'utf8' });
  return { code: result.status, out: normalise(result.stdout), err: normalise(result.stderr) };
}

// A git repository that only holds the files in its index: enough for `git cat-file blob`, no commit, no identity needed.
export function gitInit(root) {
  execFileSync('git', ['init', '-q'], { cwd: root, stdio: 'pipe' });
  execFileSync('git', ['-c', 'core.autocrlf=false', 'add', '-A'], { cwd: root, stdio: 'pipe' });
}

// Every file under dir, as sorted paths with forward slashes.
export function listFiles(dir, prefix = '') {
  const out = [];
  for (const entry of readdirSync(dir, { withFileTypes: true })) {
    const rel = prefix + entry.name;
    if (entry.isDirectory()) out.push(...listFiles(join(dir, entry.name), rel + '/'));
    else if (entry.isFile()) out.push(rel);
  }
  return out.sort();
}

// A copy of test/fixture/ with LF line endings, without expected/.
export function copyFixture() {
  const root = mkdtempSync(join(tmpdir(), 'i18n-fixture-'));
  for (const rel of listFiles(FIXTURE)) {
    if (rel.startsWith('expected/')) continue;
    writeFile(root, rel, normalise(readFileSync(join(FIXTURE, rel), 'utf8')));
  }
  return root;
}

export function snapshot(root) {
  return Object.fromEntries(listFiles(root).map((rel) => [rel, readFileSync(join(root, rel), 'utf8')]));
}

export function lines(...rows) {
  return rows.join('\n') + '\n';
}

export function readExpected(name) {
  return normalise(readFileSync(join(FIXTURE, 'expected', name), 'utf8'));
}

// A small project: one page and one catalog string, in Polish and in the pseudo-locale xx (an identity copy of the English).
export const SMALL_CONFIG = {
  project: 'small',
  root: '..',
  source: 'en',
  targets: ['pl', 'xx'],
  lock: 'i18n/i18n.lock.json',
  glossary: 'i18n/glossary.json',
  memory: 'i18n/memory',
  sets: [
    {
      name: 'pages',
      kind: 'document',
      source: 'docs',
      target: 'docs/{locale}',
      include: ['**/*.md'],
      frontMatter: ['title'],
      props: { Card: ['title'] },
      linkBase: '/Auth-Core/',
    },
    { name: 'copy', kind: 'catalog', source: 'copy/en.json', target: 'copy/{locale}.json', maxLength: 60 },
  ],
};

const PRICE_EN = lines('---', 'title: Pricing', '---', '', 'EUR 490 a year per product, for any number of users.');
const PRICE_PL = lines('---', 'title: Cennik', '---', '', '490 EUR rocznie za produkt, dla dowolnej liczby użytkowników.');

export const SMALL = {
  'i18n/config.json': SMALL_CONFIG,
  'i18n/glossary.json': { keep: ['Auth-Core', 'Docker'], terms: [] },
  'docs/price.md': PRICE_EN,
  'docs/pl/price.md': PRICE_PL,
  'docs/xx/price.md': PRICE_EN,
  'copy/en.json': { fitButton: 'Check if it fits' },
  'copy/pl.json': { fitButton: 'Sprawdź, czy pasuje' },
  'copy/xx.json': { fitButton: 'Check if it fits' },
};

// SMALL with overrides; an override of null removes the file.
export function smallProject(overrides = {}) {
  const files = { ...SMALL, ...overrides };
  for (const [rel, content] of Object.entries(files)) if (content === null) delete files[rel];
  return makeProject(files);
}
