// Tests of the files for coding agents (spec 0022, A2 and A3). Run: node --test scripts/llms.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import { copyFor } from '../src/lib/copy.mjs';
import {
  SITE, SUMMARY_LIMIT, absoluteLinks, buildOutputs, checkSummary, copyOf, llmsFull, mdxToMarkdown, parseFrontMatter, unknownDirectories,
} from '../src/lib/llms.mjs';

const VERSIONS = [
  { tag: 'v0.10.0', kind: 'server', version: '0.10.0', date: '2027-02-01', title: 'Auth-Core 0.10.0', body: '' },
  { tag: 'python-v0.3.0', kind: 'python', version: '0.3.0', date: '2027-01-20', title: 'auth-core 0.3.0', body: '' },
  { tag: 'v0.9.0', kind: 'server', version: '0.9.0', date: '2027-01-10', title: 'Auth-Core 0.9.0', body: '' },
];
const SUMMARIES = { '0.10.0': 'The tenth. More text.', '0.9.0': 'The ninth.' };
const CONTEXT = { versions: VERSIONS, summaries: SUMMARIES, copy: copyFor('en') };
const SUMMARY = 'Auth-Core is an authentication server that runs on your own server.';

const DEVELOPER_SLUGS = ['dev-stack', 'angular', 'python-fastapi', 'errors', 'api-keys', 'deploy-vps', 'provider-keys'];
function page(file, title, body) {
  return { file, text: '---\ntitle: ' + JSON.stringify(title) + '\ndescription: ' + JSON.stringify('About ' + title + '.') + '\n---\n\n' + body };
}
function pages() {
  return [
    page('index.mdx', 'Start', "import StartBento from '../../components/StartBento.astro';\n\n<StartBento />\n"),
    page('pricing.mdx', 'Pricing', "import { LinkButton } from '@astrojs/starlight/components';\n\nOne price.\n\nSee the [License](/Auth-Core/license/ \"License\").\n"),
    page('license.md', 'License', 'The terms.\n\n## In plain words\n\nFree for testing. [Pricing](/Auth-Core/pricing/#buy "Pricing")\n'),
    page('versions.mdx', 'Versions', "import VersionList from '../../components/VersionList.astro';\n\n<VersionList />\n"),
    page('fit.mdx', 'Is it for me?', 'Fit.\n'),
    page('compare.mdx', 'Comparison', 'Compare.\n'),
    page('zeta.md', 'Zeta', 'A page outside the navigation.\n'),
    ...DEVELOPER_SLUGS.map((slug) => page('developers/' + slug + '.md', 'Guide ' + slug, 'Read [errors](/Auth-Core/developers/errors/#no_membership).\n')),
  ];
}
function inputs(overrides = {}) {
  return { pages: pages(), versions: VERSIONS, summaries: SUMMARIES, copy: copyFor('en'), summary: SUMMARY, openapiNames: [], ...overrides };
}

test('front matter: plain and quoted values, nested keys skipped, CRLF read', () => {
  const text = '---\r\ntitle: Don\'t wait.\r\ndescription: "A \\"quoted\\" text: with a colon."\r\nhero:\r\n  title: Nested\r\n---\r\n\r\nBody.\r\n';
  const { data, body } = parseFrontMatter('index.mdx', text);
  assert.deepEqual(data, { title: "Don't wait.", description: 'A "quoted" text: with a colon.' });
  assert.equal(body, '\nBody.\n');
  assert.throws(() => parseFrontMatter('x.md', '---\ntitle: Only\n---\n'), /x\.md: the front matter needs a title and a description/);
  assert.throws(() => parseFrontMatter('y.md', 'No front matter.\n'), /y\.md: no front matter/);
});

test('mdx: imports go, CardGrid and Card become headings, an HTML tag keeps its children (M2)', () => {
  const body = [
    "import { CardGrid, Card, LinkButton } from '@astrojs/starlight/components';",
    '',
    '<CardGrid>',
    '  <Card title="Free">',
    '    - Testing.',
    '    - Evaluation.',
    '  </Card>',
    '  <Card title="Commercial">',
    '    **EUR 1** a year.',
    '',
    '    <div class="ac-buy"><LinkButton href="mailto:sales@example.com">Write to us</LinkButton></div>',
    '  </Card>',
    '</CardGrid>',
    '',
    'After.',
    '',
  ].join('\n');
  assert.equal(mdxToMarkdown('pricing.mdx', body, CONTEXT), [
    '## Free', '', '- Testing.', '- Evaluation.', '', '## Commercial', '', '**EUR 1** a year.', '',
    '[Write to us](mailto:sales@example.com)', '', 'After.', '',
  ].join('\n'));
});

test('mdx: Picks keeps its table, CurrentVersion is the newest server version inline', () => {
  const body = '<Picks>\n\n| | A | B |\n|---|---|---|\n| **X** | one | two |\n\n</Picks>\n\n- Version <CurrentVersion />. More.\n';
  assert.equal(mdxToMarkdown('compare.mdx', body, CONTEXT), '| | A | B |\n|---|---|---|\n| **X** | one | two |\n\n- Version 0.10.0. More.\n');
});

test('mdx: VersionList is one heading per server version with the English summary', () => {
  assert.equal(mdxToMarkdown('versions.mdx', '<VersionList />\n', CONTEXT),
    '## 0.10.0 - 2027-02-01\n\nThe tenth. More text.\n\n## 0.9.0 - 2027-01-10\n\nThe ninth.\n');
  assert.throws(() => mdxToMarkdown('versions.mdx', '<VersionList />\n', { ...CONTEXT, summaries: {} }),
    /versions\.mdx: VersionList: no English summary for 0\.10\.0/);
});

test('mdx: StartBento writes the start texts as headings and paragraphs, with the .md links', () => {
  const start = copyFor('en').start;
  const out = mdxToMarkdown('index.mdx', '<StartBento />\n', CONTEXT);
  for (const text of [start.benefitsHeading, start.diagramHeading, start.licenceHeading, start.fitHeading, start.versionsHeading, start.stepsHeading]) {
    assert.ok(out.includes('## ' + text + '\n'), 'heading ' + text);
  }
  assert.ok(out.includes('### ' + start.benefits[0].title + '\n\n' + start.benefits[0].text));
  assert.ok(out.includes('[' + start.licenceLink + '](' + SITE + 'pricing.md)'));
  assert.ok(out.includes('- 0.10.0 (2027-02-01): The tenth.\n'));
  assert.ok(out.includes('   ```yaml\n   permissions: ['));
});

test('mdx: a component with no renderer fails naming the page and the component (criterion 3)', () => {
  assert.throws(() => mdxToMarkdown('pricing.mdx', 'Text.\n\n<Mystery foo="1">x</Mystery>\n', CONTEXT),
    /pricing\.mdx: the component <Mystery> has no Markdown renderer/);
  assert.throws(() => mdxToMarkdown('fit.mdx', 'Inline <Badge text="x" /> here.\n', CONTEXT), /fit\.mdx: the component <Badge>/);
});

test('mdx: a tag inside a code fence or a code span is text', () => {
  const body = 'Use `<Mystery />` here.\n\n```html\n<Mystery>\n```\n';
  assert.equal(mdxToMarkdown('fit.mdx', body, CONTEXT), body);
});

test('mdx: an unclosed or crossed tag fails naming the page', () => {
  assert.throws(() => mdxToMarkdown('compare.mdx', '<CardGrid>\nx\n', CONTEXT), /compare\.mdx: <CardGrid> is not closed/);
  assert.throws(() => mdxToMarkdown('compare.mdx', '<CardGrid>\n</Card>\n', CONTEXT), /compare\.mdx: <\/Card> closes <CardGrid>/);
});

test('links: a site page becomes its absolute .md address, fragment and title kept; others absolute; outside the site fails', () => {
  const slugs = new Set(['index', 'license', 'developers/errors']);
  assert.equal(absoluteLinks('p.md', '[a](/Auth-Core/license/ "License") [b](/Auth-Core/) [c](/Auth-Core/developers/errors/#no_membership) [d](/Auth-Core/openapi/latest.json)', slugs),
    '[a](' + SITE + 'license.md "License") [b](' + SITE + 'index.md) [c](' + SITE + 'developers/errors.md#no_membership) [d](' + SITE + 'openapi/latest.json)');
  assert.equal(absoluteLinks('p.md', '```\n[x](/auth/login)\n```', slugs), '```\n[x](/auth/login)\n```');
  assert.throws(() => absoluteLinks('p.md', '[x](/auth/login)', slugs), /p\.md: the link \/auth\/login is outside the site/);
});

test('summary: one line, 1 to 400 characters, ends with a full stop, no Markdown', () => {
  assert.equal(checkSummary('  ' + SUMMARY + '\r\n'), SUMMARY);
  assert.throws(() => checkSummary(''), /llms-summary\.txt is missing or empty/);
  assert.throws(() => checkSummary(undefined), /llms-summary\.txt is missing or empty/);
  assert.throws(() => checkSummary('a'.repeat(SUMMARY_LIMIT) + '.'), /has 401 characters; at most 400/);
  assert.throws(() => checkSummary('One.\nTwo.'), /one paragraph on one line/);
  assert.throws(() => checkSummary('No stop'), /end with a full stop/);
  assert.throws(() => checkSummary('Some `code`.'), /holds Markdown/);
});

test('copy and llms-full shapes', () => {
  assert.equal(copyOf('T', 'D.', '\r\n\nBody.\r\n\n\n'), '# T\n\n> D.\n\nBody.\n');
  assert.equal(llmsFull([{ url: 'u1', text: 'A\n' }, { url: 'u2', text: 'B\n' }]), 'Source: u1\n\nA\n\n---\n\nSource: u2\n\nB\n');
});

test('llms.txt: sections in order; Start here and Optional in table order; About: start, NAV_SLUGS, the rest by slug; no API without files (M3)', () => {
  const { files } = buildOutputs(inputs());
  const text = files['llms.txt'];
  assert.ok(text.startsWith('# Auth-Core\n\n> ' + SUMMARY + ' Current version 0.10.0. Start a local stack with `scripts/dev-stack.sh up` in a clone of https://github.com/MckCieply/Auth-Core.\n\n## Start here\n\n'));
  assert.deepEqual([...text.matchAll(/^## (.+)$/gm)].map((m) => m[1]), ['Start here', 'About the project', 'Optional']);
  const links = [...text.matchAll(/^- \[[^\]]+\]\(([^)]+)\): /gm)].map((m) => m[1].slice(SITE.length));
  assert.deepEqual(links, [
    'developers/dev-stack.md', 'developers/angular.md', 'developers/python-fastapi.md', 'developers/errors.md',
    'index.md', 'fit.md', 'compare.md', 'pricing.md', 'license.md', 'versions.md', 'zeta.md',
    'developers/api-keys.md', 'developers/deploy-vps.md', 'developers/provider-keys.md',
  ]);
  assert.ok(text.includes('- [Guide angular](' + SITE + 'developers/angular.md): About Guide angular.\n'));
  assert.equal(Object.keys(files).filter((name) => name.endsWith('.md')).length, 14);
  assert.ok(files['license.md'].includes('[Pricing](' + SITE + 'pricing.md#buy "Pricing")'));
  assert.ok(files['developers/angular.md'].includes('(' + SITE + 'developers/errors.md#no_membership)'));
});

test('llms.txt: the API section lists latest, then every file newest first by number (0.10.0 above 0.9.0)', () => {
  const { files, openapi } = buildOutputs(inputs({ openapiNames: ['0.9.0.json', '0.10.0.json', '.gitkeep'] }));
  assert.deepEqual(openapi, ['0.10.0.json', '0.9.0.json']);
  const api = files['llms.txt'].split('## API\n\n')[1].split('\n\n')[0];
  assert.equal(api, [
    '- [OpenAPI, latest](' + SITE + 'openapi/latest.json): the HTTP API of the current release',
    '- [OpenAPI 0.10.0](' + SITE + 'openapi/0.10.0.json): the HTTP API of release 0.10.0',
    '- [OpenAPI 0.9.0](' + SITE + 'openapi/0.9.0.json): the HTTP API of release 0.9.0',
  ].join('\n'));
});

test('llms-full.txt: every copy in llms.txt order with its Source line', () => {
  const { files } = buildOutputs(inputs());
  const sources = [...files['llms-full.txt'].matchAll(/^Source: (.+)$/gm)].map((m) => m[1]);
  assert.deepEqual(sources, [...files['llms.txt'].matchAll(/^- \[[^\]]+\]\(([^)]+)\): /gm)].map((m) => m[1]));
  for (const [name, text] of Object.entries(files)) if (name.endsWith('.md')) assert.ok(files['llms-full.txt'].includes(text), name);
});

test('determinism: the same inputs in another order give the same bytes (criterion 1)', () => {
  const first = buildOutputs(inputs({ openapiNames: ['0.9.0.json', '0.10.0.json'] }));
  const second = buildOutputs(inputs({ pages: pages().reverse(), openapiNames: ['0.10.0.json', '0.9.0.json'] }));
  assert.deepEqual(Object.entries(second.files), Object.entries(first.files));
  assert.deepEqual(second.openapi, first.openapi);
});

test('a developer page missing from the sources, or one not in DEVELOPER_PAGES, fails', () => {
  assert.throws(() => buildOutputs(inputs({ pages: pages().filter((p) => p.file !== 'developers/errors.md') })),
    /the developer page developers\/errors is missing/);
  assert.throws(() => buildOutputs(inputs({ pages: [...pages(), page('developers/extra.md', 'Extra', 'x\n')] })),
    /developers\/extra\.md is not in DEVELOPER_PAGES/);
});

test('mdx: a Card is one level below the heading before it, level 2 without one', () => {
  const body = '## Why\n\n<CardGrid>\n  <Card title="A">\n    Text A.\n  </Card>\n  <Card title="B">\n    Text B.\n  </Card>\n</CardGrid>\n\n### Deep\n\n<Card title="C">\n  Text C.\n</Card>\n';
  assert.equal(mdxToMarkdown('compare.mdx', body, CONTEXT), '## Why\n\n### A\n\nText A.\n\n### B\n\nText B.\n\n### Deep\n\n#### C\n\nText C.\n');
  assert.equal(mdxToMarkdown('pricing.mdx', '<Card title="X">\n  Y.\n</Card>\n', CONTEXT), '## X\n\nY.\n');
});

test('links: a fragment-only link points at the own copy; a link in a code span is left alone', () => {
  const slugs = new Set(['developers/api-keys']);
  assert.equal(absoluteLinks('developers/api-keys.md', '[below](#keys) and `[x](/auth/login)` then [y](#z)', slugs),
    '[below](' + SITE + 'developers/api-keys.md#keys) and `[x](/auth/login)` then [y](' + SITE + 'developers/api-keys.md#z)');
});

test('summary: exactly 400 characters passes', () => {
  assert.equal(checkSummary('a'.repeat(SUMMARY_LIMIT - 1) + '.').length, SUMMARY_LIMIT);
});

test('the final scan fails on a component tag, an import line or a relative link, outside code', () => {
  const withBody = (body) => inputs({ pages: [...pages().filter((p) => p.file !== 'zeta.md'), page('zeta.md', 'Zeta', body)] });
  assert.throws(() => buildOutputs(withBody('Text <Mystery /> here.\n')), /zeta\.md:\d+: a component tag <Mystery is left/);
  assert.throws(() => buildOutputs(withBody("import X from './x.astro';\n")), /zeta\.md:\d+: an import line is left/);
  assert.throws(() => buildOutputs(withBody('See [x](other/page.md).\n')), /zeta\.md:\d+: the link other\/page\.md is not absolute/);
  assert.doesNotThrow(() => buildOutputs(withBody('Code `<Mystery />` and [m](mailto:a@example.com).\n\n```\nimport X from "y";\n<Mystery>\n```\n')));
});

test('an unknown docs directory fails; locale and listed ones pass; a bad quoted front matter value names the page', () => {
  assert.throws(() => unknownDirectories(['de', 'developers', 'guides'], ['developers'], ['de']), /src\/content\/docs\/guides is not read/);
  assert.doesNotThrow(() => unknownDirectories(['de', 'developers'], ['developers'], ['de']));
  assert.throws(() => parseFrontMatter('bad.md', '---\ntitle: "Open\ndescription: d\n---\n'), /bad\.md: the front matter value of title is not a valid quoted string/);
});
