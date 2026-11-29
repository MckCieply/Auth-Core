// Criterion 5 of spec 0019: no file under tools/i18n imports anything outside it, and tools/i18n has no package.json dependency.
// The kit is copied to other projects as a folder; anything it reaches outside that folder would not travel with it.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { dirname, isAbsolute, join, relative, resolve, sep } from 'node:path';
import { KIT, listFiles } from './helpers.mjs';

// What this guard sees: static import, export ... from, a dynamic import() with a literal specifier, and require() with a literal.
// It sees nothing more: no variable or template specifiers, no file reads (criterion 5 of the spec is about imports).
// The first capture of each pattern is a module specifier.
const PATTERNS = [
  /^\s*import\s+[\w${}\s,*]+?\s+from\s*['"]([^'"]+)['"]/gm,
  /^\s*export\s+[\w${}\s,*]+?\s+from\s*['"]([^'"]+)['"]/gm,
  /^\s*import\s*['"]([^'"]+)['"]/gm,
  /\bimport\s*\(\s*['"]([^'"]+)['"]/g,
  /\brequire\s*\(\s*['"]([^'"]+)['"]/g,
];
const CODE = /\.(mjs|js|cjs)$/;
const DEPENDENCY_KEYS = ['dependencies', 'devDependencies', 'peerDependencies', 'optionalDependencies'];

function specifiers(text) {
  return PATTERNS.flatMap((pattern) => [...text.matchAll(pattern)].map((match) => match[1]));
}

function insideKit(file, specifier) {
  const target = relative(KIT, resolve(dirname(file), specifier));
  return target !== '' && target !== '..' && !target.startsWith('..' + sep) && !isAbsolute(target);
}

test('standalone: no file under tools/i18n imports anything outside it, and no package.json has dependencies', () => {
  // The patterns themselves, on a sample built so that this file's own text holds no import of its own.
  const I = 'import';
  const E = 'export';
  const R = 'require';
  const sample = [
    `${I} a from 'x';`,
    `${I} { b,`,
    `  c } from "./y.mjs";`,
    `${E} { d } from '../z.mjs';`,
    `${I} 'side';`,
    `const e = await ${I}('dyn');`,
    `const f = ${R}('req');`,
    `${E} function g() { return 'from'; }`,
  ].join('\n');
  assert.deepEqual(specifiers(sample), ['x', './y.mjs', '../z.mjs', 'side', 'dyn', 'req']);

  const files = listFiles(KIT).filter((rel) => CODE.test(rel));
  assert.ok(files.length >= 20, `only ${files.length} code files found under ${KIT}`);
  const problems = [];
  for (const rel of files) {
    const file = join(KIT, rel);
    for (const specifier of specifiers(readFileSync(file, 'utf8'))) {
      if (specifier.startsWith('node:')) continue;
      if ((specifier.startsWith('./') || specifier.startsWith('../')) && insideKit(file, specifier)) continue;
      problems.push(`${rel}: ${specifier}`);
    }
  }
  for (const rel of listFiles(KIT).filter((name) => name === 'package.json' || name.endsWith('/package.json'))) {
    const json = JSON.parse(readFileSync(join(KIT, rel), 'utf8'));
    for (const key of DEPENDENCY_KEYS) if (json[key] && Object.keys(json[key]).length) problems.push(`${rel}: ${key}`);
  }
  assert.deepEqual(problems, []);
});
