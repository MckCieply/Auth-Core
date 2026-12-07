// Tests of the dist/ checker (spec 0022, A4 and criterion 11): one case per rule on a fixture folder. Run:
// node --test scripts/check-llms.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { checkDist } from './check-llms.mjs';

const SITE = 'https://mckcieply.github.io/Auth-Core/';
const COPIES = ['index.md', 'pricing.md', 'developers/errors.md'];

function base() {
  const files = {
    'index.html': '<h1>Start</h1>',
    'pricing/index.html': '<h1>Pricing</h1>',
    'developers/errors/index.html': '<h3 id="no_membership">no_membership</h3><h3 id="invalid_grant">invalid_grant</h3>',
    '404.html': '<h1>Not found</h1>',
    'pl/index.html': '<h1>Start</h1>',
    'pl/pricing/index.html': '<h1>Cennik</h1>',
    'pl/developers/errors/index.html': '<h1>fallback</h1>',
    'index.md': '# Start\n\n> The start page.\n\nBody.\n',
    'pricing.md': '# Pricing\n\n> The price.\n\nOne price.\n',
    'developers/errors.md': '# Errors\n\n> The codes.\n\n### invalid_grant\n\nStatus: 400\n\n### no_membership\n\nStatus: 403\n',
    'openapi/0.9.0.json': '{"version":"0.9.0"}\n',
    'openapi/0.10.0.json': '{"version":"0.10.0"}\n',
    'openapi/latest.json': '{"version":"0.10.0"}\n',
  };
  files['llms.txt'] = '# Auth-Core\n\n> Summary.\n\n## Start here\n\n- [Errors](' + SITE + 'developers/errors.md): The codes.\n\n## API\n\n'
    + '- [OpenAPI, latest](' + SITE + 'openapi/latest.json): latest\n- [OpenAPI 0.10.0](' + SITE + 'openapi/0.10.0.json): x\n'
    + '- [OpenAPI 0.9.0](' + SITE + 'openapi/0.9.0.json): x\n\n## About the project\n\n'
    + '- [Start](' + SITE + 'index.md): The start page.\n- [Pricing](' + SITE + 'pricing.md): The price.\n';
  files['llms-full.txt'] = COPIES.map((name) => 'Source: ' + SITE + name + '\n\n' + files[name]).join('\n---\n\n');
  return files;
}

function check(change = () => {}, source = ['0.9.0.json', '0.10.0.json']) {
  const files = base();
  change(files);
  const src = mkdtempSync(join(tmpdir(), 'check-llms-src-'));
  for (const name of source) writeFileSync(join(src, name), '{}');
  const dir = mkdtempSync(join(tmpdir(), 'check-llms-'));
  try {
    for (const [name, text] of Object.entries(files)) {
      mkdirSync(dirname(join(dir, name)), { recursive: true });
      writeFileSync(join(dir, name), text);
    }
    return checkDist(dir, ['pl'], src);
  } finally {
    rmSync(src, { recursive: true, force: true });
    rmSync(dir, { recursive: true, force: true });
  }
}
const has = (problems, pattern) => assert.ok(problems.some((p) => pattern.test(p)), JSON.stringify(problems));

test('a complete folder passes; locale pages and 404 need no copy', () => {
  assert.deepEqual(check(), []);
});

test('rule 1: an English HTML page without its .md copy fails naming the page', () => {
  has(check((f) => delete f['pricing.md']), /^pricing\/index\.html has no Markdown copy pricing\.md$/);
});

test('rule 2: a copy without a line in llms.txt fails naming the copy (criterion 2)', () => {
  has(check((f) => { f['llms.txt'] = f['llms.txt'].replace(/^- \[Pricing\].*\n/m, ''); }), /^pricing\.md has no line in llms\.txt$/);
});

test('rule 3: a link in llms.txt to a missing file, or off the site, fails', () => {
  has(check((f) => { f['llms.txt'] += '- [Gone](' + SITE + 'gone.md): x\n'; }), /llms\.txt links to .*gone\.md, which is not a file of dist\//);
  has(check((f) => { f['llms.txt'] += '- [Elsewhere](https://example.com/x.md): x\n'; }), /llms\.txt links outside the site: https:\/\/example\.com\/x\.md/);
});

test('rule 4: llms-full.txt without a copy text, or with a Source that llms.txt does not list, fails', () => {
  has(check((f) => { f['llms-full.txt'] = f['llms-full.txt'].replace('One price.', 'Another price.'); }),
    /^llms-full\.txt lacks the text of pricing\.md$/);
  has(check((f) => { f['llms-full.txt'] += '\n---\n\nSource: ' + SITE + 'other.md\n\nX\n'; }),
    /llms-full\.txt has Source: .*other\.md, which llms\.txt does not list/);
});

test('rule 5: latest.json must equal the highest version by number', () => {
  has(check((f) => { f['openapi/latest.json'] = f['openapi/0.9.0.json']; }), /openapi\/latest\.json differs from openapi\/0\.10\.0\.json/);
  has(check((f) => delete f['openapi/latest.json']), /openapi\/latest\.json is missing/);
  assert.deepEqual(check((f) => {
    for (const name of Object.keys(f)) if (name.startsWith('openapi/')) delete f[name];
    f['llms.txt'] = f['llms.txt'].replace(/## API\n\n(- .*\n)+\n/, '');
  }, []), []);
});

test('rule 5: dist/openapi must hold exactly the files of site/openapi plus latest.json', () => {
  const noApi = (f) => {
    for (const name of Object.keys(f)) if (name.startsWith('openapi/')) delete f[name];
    f['llms.txt'] = f['llms.txt'].replace(/## API\n\n(- .*\n)+\n/, '');
  };
  has(check(noApi), /^openapi\/0\.9\.0\.json is missing from dist\//);
  has(check((f) => delete f['openapi/0.9.0.json']), /^openapi\/0\.9\.0\.json is missing from dist\//);
  has(check((f) => { f['openapi/0.11.0.json'] = '{}'; }), /^openapi\/0\.11\.0\.json is in dist\/ but not in site\/openapi\/$/);
});

test('rule 1: the root index.html and a flat .html page need their copies too', () => {
  has(check((f) => delete f['index.md']), /^index\.html has no Markdown copy index\.md$/);
  has(check((f) => { f['flat.html'] = '<h1>x</h1>'; }), /^flat\.html has no Markdown copy flat\.md$/);
});

test('rule 4: a copy changed in llms-full.txt fails for the root copy too', () => {
  has(check((f) => { f['llms-full.txt'] = f['llms-full.txt'].replace('Body.', 'Other.'); }), /^llms-full\.txt lacks the text of index\.md$/);
});

test('criterion 11: every code heading of errors.md has its id in the HTML page', () => {
  has(check((f) => { f['developers/errors/index.html'] = '<h3 id="invalid_grant">invalid_grant</h3>'; }),
    /developers\/errors\/index\.html has no id="no_membership"/);
  has(check((f) => {
    f['developers/errors.md'] = '# Errors\n\n> The codes.\n\nNo codes.\n';
    f['llms-full.txt'] = COPIES.map((name) => 'Source: ' + SITE + name + '\n\n' + f[name]).join('\n---\n\n');
  }), /developers\/errors\.md has no "### <code>" heading/);
  has(check((f) => delete f['developers/errors.md']), /developers\/errors\.md is missing/);
});

test('criterion 11: codes with digits are checked, and the id must be an attribute, not page text', () => {
  const withDigit = (f) => {
    f['developers/errors.md'] += '\n### code_2fa\n\nStatus: 400\n';
    f['llms-full.txt'] = COPIES.map((name) => 'Source: ' + SITE + name + '\n\n' + f[name]).join('\n---\n\n');
  };
  has(check(withDigit), /developers\/errors\/index\.html has no id="code_2fa"/);
  has(check((f) => { withDigit(f); f['developers/errors/index.html'] += '<p>id="code_2fa"</p>'; }), /has no id="code_2fa"/);
  assert.deepEqual(check((f) => { withDigit(f); f['developers/errors/index.html'] += '<h3 id="code_2fa">x</h3>'; }), []);
});

test('missing llms.txt or llms-full.txt fails', () => {
  has(check((f) => delete f['llms.txt']), /^llms\.txt is missing$/);
  has(check((f) => delete f['llms-full.txt']), /^llms-full\.txt is missing$/);
});
