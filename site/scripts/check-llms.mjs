// postbuild (spec 0022, A4), after llms.mjs: checks dist/ only, with no code shared with the generator. It fails when
//   1. an English HTML page (outside the locale folders, not 404.html) has no .md copy;
//   2. a .md copy has no line in llms.txt;
//   3. a link in llms.txt does not resolve to a file of dist/;
//   4. llms-full.txt lacks the text of a .md copy, or has a Source line for an address llms.txt does not list;
//   5. openapi/latest.json differs from the file of the highest version (compared by number: 0.10.0 is above 0.9.0), or
//      dist/openapi/ does not hold exactly the .json files of site/openapi/ plus latest.json (read directly, not via the generator);
// and (criterion 11) when a "### <code>" heading of developers/errors.md has no id="<code>" in developers/errors/index.html.
import { existsSync, readFileSync, readdirSync, statSync } from 'node:fs';
import { dirname, join, sep } from 'node:path';
import { fileURLToPath } from 'node:url';
import { TARGETS } from '../src/lib/locales.mjs';

const SITE = 'https://mckcieply.github.io/Auth-Core/';
const VERSION_FILE = /^openapi\/(\d+)\.(\d+)\.(\d+)\.json$/;

function higher(a, b) {
  for (let index = 1; index <= 3; index++) if (Number(a[index]) !== Number(b[index])) return Number(a[index]) > Number(b[index]);
  return false;
}

export function checkDist(dist, locales = TARGETS, openapiSource = join(dist, '..', 'openapi')) {
  const names = readdirSync(dist, { recursive: true })
    .map((name) => String(name).split(sep).join('/'))
    .filter((name) => statSync(join(dist, name)).isFile())
    .sort();
  const files = new Set(names);
  const read = (name) => readFileSync(join(dist, name));
  const text = (name) => read(name).toString('utf8');
  const english = (name) => !locales.some((code) => name.startsWith(code + '/'));
  const problems = [];

  for (const required of ['llms.txt', 'llms-full.txt', 'developers/errors.md']) {
    if (!files.has(required)) problems.push(required + ' is missing');
  }
  const llms = files.has('llms.txt') ? text('llms.txt') : '';
  const full = files.has('llms-full.txt') ? text('llms-full.txt') : '';
  const links = [...llms.matchAll(/\]\(([^)\s]+)\)/g)].map((match) => match[1]);
  const listed = new Set(links);
  const copies = names.filter((name) => name.endsWith('.md') && english(name));

  // 1
  for (const name of names.filter((item) => item.endsWith('.html') && english(item) && item !== '404.html')) {
    const copy = name === 'index.html' ? 'index.md' : name.replace(/\/index\.html$/, '.md').replace(/\.html$/, '.md');
    if (!files.has(copy)) problems.push(name + ' has no Markdown copy ' + copy);
  }
  // 2
  if (files.has('llms.txt')) {
    for (const copy of copies) if (!listed.has(SITE + copy)) problems.push(copy + ' has no line in llms.txt');
  }
  // 3
  for (const link of links) {
    if (!link.startsWith(SITE)) problems.push('llms.txt links outside the site: ' + link);
    else if (!files.has(link.slice(SITE.length).split('#')[0])) problems.push('llms.txt links to ' + link + ', which is not a file of dist/');
  }
  // 4
  if (files.has('llms-full.txt')) {
    for (const copy of copies) if (!full.includes(text(copy))) problems.push('llms-full.txt lacks the text of ' + copy);
    for (const match of full.matchAll(/^Source: (\S+)$/gm)) {
      if (!listed.has(match[1])) problems.push('llms-full.txt has Source: ' + match[1] + ', which llms.txt does not list');
    }
  }
  // 5
  const versions = names.map((name) => VERSION_FILE.exec(name)).filter(Boolean);
  if (versions.length) {
    const top = versions.reduce((best, item) => (higher(item, best) ? item : best));
    if (!files.has('openapi/latest.json')) problems.push('openapi/latest.json is missing; it must equal ' + top[0]);
    else if (!read('openapi/latest.json').equals(read(top[0]))) problems.push('openapi/latest.json differs from ' + top[0]);
  }
  if (existsSync(openapiSource)) {
    const source = readdirSync(openapiSource).filter((name) => name.endsWith('.json'));
    if (source.length) {
      const expected = new Set([...source, 'latest.json']);
      const present = new Set(names.filter((name) => name.startsWith('openapi/')).map((name) => name.slice('openapi/'.length)));
      for (const name of expected) if (!present.has(name)) problems.push('openapi/' + name + ' is missing from dist/ (site/openapi/ has ' + source.length + ' version files)');
      for (const name of present) if (!expected.has(name)) problems.push('openapi/' + name + ' is in dist/ but not in site/openapi/');
    }
  }
  // criterion 11
  if (files.has('developers/errors.md')) {
    const codes = [...text('developers/errors.md').matchAll(/^### ([a-z][a-z0-9_]*)$/gm)].map((match) => match[1]);
    if (!codes.length) problems.push('developers/errors.md has no "### <code>" heading');
    const html = files.has('developers/errors/index.html') ? text('developers/errors/index.html') : '';
    for (const code of codes) {
      if (!new RegExp('<[^>]*\\sid="' + code + '"').test(html)) problems.push('developers/errors/index.html has no id="' + code + '"');
    }
  }
  return problems.sort();
}

if (import.meta.main) {
  const dist = join(dirname(fileURLToPath(import.meta.url)), '..', 'dist');
  if (!existsSync(dist)) {
    console.error('check-llms failed: dist/ is missing');
    process.exit(1);
  }
  const problems = checkDist(dist);
  if (problems.length) {
    console.error('check-llms failed:\n  ' + problems.join('\n  '));
    process.exit(1);
  }
  console.log('check-llms ok');
}
