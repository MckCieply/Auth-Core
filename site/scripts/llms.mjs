// postbuild (spec 0022, A2 and A3), after check-links.mjs: writes the Markdown copy of every English page, llms.txt, llms-full.txt
// and the OpenAPI copies into dist/. The content is decided by src/lib/llms.mjs; this script only reads and writes files.
import { copyFileSync, existsSync, mkdirSync, readFileSync, readdirSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { copyFor } from '../src/lib/copy.mjs';
import { TARGETS } from '../src/lib/locales.mjs';
import { buildOutputs, unknownDirectories } from '../src/lib/llms.mjs';
import { summariesFor } from '../src/lib/summaries.mjs';

const site = join(dirname(fileURLToPath(import.meta.url)), '..');
const dist = join(site, 'dist');
const docs = join(site, 'src', 'content', 'docs');
const developers = join(docs, 'developers');
const openapiDir = join(site, 'openapi');
const summaryFile = join(site, 'src', 'data', 'llms-summary.txt');

function fail(message) {
  console.error('llms failed: ' + message);
  process.exit(1);
}

if (!existsSync(dist)) fail('dist/ is missing: run astro build first');
if (!existsSync(developers)) fail('src/content/docs/developers/ is missing: run the prebuild first');
try {
  unknownDirectories(readdirSync(docs, { withFileTypes: true }).filter((entry) => entry.isDirectory()).map((entry) => entry.name), ['developers'], TARGETS);
} catch (error) {
  fail(error.message);
}
const pages = [];
for (const name of readdirSync(docs).sort()) {
  if (/\.mdx?$/.test(name) && name !== '404.mdx') pages.push({ file: name, text: readFileSync(join(docs, name), 'utf8') });
}
for (const name of readdirSync(developers).sort()) {
  if (name.endsWith('.md')) pages.push({ file: 'developers/' + name, text: readFileSync(join(developers, name), 'utf8') });
}
const openapiNames = existsSync(openapiDir) ? readdirSync(openapiDir).sort() : [];

let outputs;
try {
  outputs = buildOutputs({
    pages,
    versions: JSON.parse(readFileSync(join(site, 'src', 'data', 'versions.json'), 'utf8')),
    summaries: summariesFor('en'),
    copy: copyFor('en'),
    summary: existsSync(summaryFile) ? readFileSync(summaryFile, 'utf8') : '',
    openapiNames,
  });
} catch (error) {
  fail(error.message);
}

for (const [name, text] of Object.entries(outputs.files)) {
  mkdirSync(dirname(join(dist, name)), { recursive: true });
  writeFileSync(join(dist, name), text);
}
if (outputs.openapi.length) {
  mkdirSync(join(dist, 'openapi'), { recursive: true });
  for (const name of outputs.openapi) copyFileSync(join(openapiDir, name), join(dist, 'openapi', name));
  copyFileSync(join(openapiDir, outputs.openapi[0]), join(dist, 'openapi', 'latest.json'));
}
const copies = Object.keys(outputs.files).filter((name) => name.endsWith('.md')).length;
console.log('llms ok: ' + copies + ' Markdown copies, llms.txt, llms-full.txt, ' + outputs.openapi.length + ' OpenAPI files');
