// prebuild (spec 0018, 0019, 0022): the parser's self-test, versions.json, the changelog bodies, the version summaries and the
// OpenAPI copies, the developer pages and the translations (the i18n kit's check over pages, copy and summaries). Each failure prints its cause and exits 1. npm runs
// it before astro dev and astro build (site/package.json).
import { spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, readdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { formatReport, runCheck } from '../../tools/i18n/lib/api.mjs';
import { DEVELOPER_PAGES, developerPage } from '../src/lib/developer-pages.mjs';
import { checkBodies, checkOpenApiFiles, checkSummaries, pickPython, SUMMARY_FILES } from './checks.mjs';

const site = join(dirname(fileURLToPath(import.meta.url)), '..');
const root = join(site, '..');
const parser = 'scripts/release-notes.py';

function run(command, args) {
  return spawnSync(command, args, { cwd: root, encoding: 'utf8', maxBuffer: 64 * 1024 * 1024 });
}

function fail(step, problems) {
  console.error('prebuild failed at ' + step + ':\n  ' + problems.join('\n  '));
  process.exit(1);
}

// 1. the parser's self-test, with the first Python that passes it
const { python, tried } = pickPython(run, parser);
if (!python) fail('the parser self-test (tried python3, python, py -3)', tried);

// 2. versions.json, from the same interpreter
const json = run(python[0], [...python.slice(1), parser, '--all-json']);
if (json.error || json.status !== 0) {
  fail('release-notes.py --all-json', [String(json.stderr || (json.error && json.error.message) || 'exit ' + json.status).trim()]);
}
let versions;
try {
  versions = JSON.parse(json.stdout);
} catch (error) {
  fail('release-notes.py --all-json', ['the output is not JSON: ' + error.message]);
}
const bodyProblems = checkBodies(versions);
if (bodyProblems.length) fail('the changelog bodies', bodyProblems);
mkdirSync(join(site, 'src', 'data'), { recursive: true });
writeFileSync(join(site, 'src', 'data', 'versions.json'), JSON.stringify(versions, null, 2) + '\n');

// 2b. the OpenAPI copies (spec 0022, A3)
const openapi = join(site, 'openapi');
const openapiNames = existsSync(openapi) ? readdirSync(openapi).filter((name) => !name.startsWith('.')).sort() : [];
const openapiProblems = checkOpenApiFiles(versions, openapiNames);
if (openapiProblems.length) fail('the OpenAPI copies', openapiProblems);

// 2c. the developer pages (spec 0022, A1), into the git-ignored src/content/docs/developers/. Links are checked against the files git
// knows (tracked and untracked, not ignored), so the check is case-exact on Windows too.
const listing = run('git', ['ls-files', '-co', '--exclude-standard']);
if (listing.error || listing.status !== 0) fail('git ls-files', [String(listing.stderr || (listing.error && listing.error.message)).trim()]);
const repoFiles = new Set(listing.stdout.split('\n').map((line) => line.trim()).filter(Boolean));
const developers = join(site, 'src', 'content', 'docs', 'developers');
rmSync(developers, { recursive: true, force: true });
mkdirSync(developers, { recursive: true });
const pageProblems = [];
for (const entry of DEVELOPER_PAGES) {
  if (!repoFiles.has(entry.source)) {
    pageProblems.push(entry.source + ': the file is missing');
    continue;
  }
  try {
    const page = developerPage(entry, readFileSync(join(root, entry.source), 'utf8'), repoFiles);
    pageProblems.push(...page.problems);
    writeFileSync(join(developers, page.name), page.content);
  } catch (error) {
    pageProblems.push(error.message);
  }
}
if (pageProblems.length) fail('the developer pages', pageProblems);

// 3. the version summaries
const files = {};
const readProblems = [];
for (const [lang, name] of Object.entries(SUMMARY_FILES)) {
  if (!existsSync(join(site, name))) {
    readProblems.push(name + ': the file is missing');
    continue;
  }
  try {
    files[lang] = JSON.parse(readFileSync(join(site, name), 'utf8'));
  } catch (error) {
    readProblems.push(name + ': not valid JSON (' + error.message + ')');
  }
}
if (readProblems.length) fail('the version summaries', readProblems);
const summaryProblems = checkSummaries(versions, files);
if (summaryProblems.length) fail('the version summaries', summaryProblems);

// 4. the translations: every target locale of i18n/config.json complete, fresh and passing the kit's checks
const report = await runCheck(join(site, 'i18n', 'config.json'));
if (report.errors.length) {
  console.error('prebuild failed at the translations:\n' + formatReport(report));
  process.exit(1);
}
if (report.warnings.length) console.log('i18n: ' + report.warnings.length + ' warnings, shown by npm run i18n -- check');

const server = versions.filter((entry) => entry.kind === 'server').length;
console.log('prebuild ok: ' + python.join(' ') + ', ' + versions.length + ' versions (' + server + ' server), ' + DEVELOPER_PAGES.length + ' developer pages, summaries and translations checked');
