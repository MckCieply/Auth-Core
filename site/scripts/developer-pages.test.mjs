// Tests of the developer pages (spec 0022, A1). Run: node --test scripts/developer-pages.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import { BLOB, DEVELOPER_PAGES, TREE, developerPage, rewriteLinks, splitTitle } from '../src/lib/developer-pages.mjs';

const FILES = new Set([
  'docs/integration/angular.md', 'docs/integration/errors.md', 'docs/integration/dev-stack.md', 'docs/integration/python-fastapi.md',
  'docs/operations/api-keys.md', 'docs/deployment/vps.md', 'docs/deployment/provider-keys.md',
  'samples/notes-web/src/app/app.ts', 'deploy/auth.yaml', 'CHANGELOG.md',
]);

test('table: the seven pages of A1, in order, with their sections', () => {
  assert.deepEqual(DEVELOPER_PAGES.map((p) => [p.source, p.slug, p.section]), [
    ['docs/integration/dev-stack.md', 'developers/dev-stack', 'Start here'],
    ['docs/integration/angular.md', 'developers/angular', 'Start here'],
    ['docs/integration/python-fastapi.md', 'developers/python-fastapi', 'Start here'],
    ['docs/integration/errors.md', 'developers/errors', 'Start here'],
    ['docs/operations/api-keys.md', 'developers/api-keys', 'Optional'],
    ['docs/deployment/vps.md', 'developers/deploy-vps', 'Optional'],
    ['docs/deployment/provider-keys.md', 'developers/provider-keys', 'Optional'],
  ]);
  for (const page of DEVELOPER_PAGES) assert.match(page.description, /^[A-Z][^\n]{10,160}\.$/, page.slug);
});

test('title: the first "# " heading outside code fences, removed from the body', () => {
  const text = '```bash\n# not a title\n```\n\n# Connecting an app\n\nBody.\n';
  const { title, body } = splitTitle('docs/x.md', text.replace(/\n/g, '\r\n'));
  assert.equal(title, 'Connecting an app');
  assert.equal(body, '```bash\n# not a title\n```\n\nBody.\n');
});

test('title: a source without one fails naming it', () => {
  assert.throws(() => splitTitle('docs/integration/errors.md', '## Only a section\n'), /docs\/integration\/errors\.md: no "# " heading/);
});

test('links: a listed source becomes its site path, fragment kept (Review Focus 5)', () => {
  const { body, problems } = rewriteLinks('docs/integration/angular.md', 'See [the page](errors.md#no_membership) and [setup](dev-stack.md).', FILES);
  assert.deepEqual(problems, []);
  assert.equal(body, 'See [the page](/Auth-Core/developers/errors/#no_membership) and [setup](/Auth-Core/developers/dev-stack/).');
});

test('links: any other file is blob/main, a folder tree/main, fragments and titles kept', () => {
  const text = '[app](../../samples/notes-web/src/app/app.ts#L10) [samples](../../samples/notes-web) [log](../../CHANGELOG.md "Changes")';
  const { body, problems } = rewriteLinks('docs/integration/angular.md', text, FILES);
  assert.deepEqual(problems, []);
  assert.equal(body, '[app](' + BLOB + 'samples/notes-web/src/app/app.ts#L10) [samples](' + TREE + 'samples/notes-web) [log](' + BLOB + 'CHANGELOG.md "Changes")');
});

test('links: absolute, mailto, in-page and fenced links stay as they are', () => {
  const text = '[a](https://example.com/x) [b](mailto:someone@example.com) [c](#section) [d](/Auth-Core/pricing/)\n```md\n[e](missing.md)\n```';
  const { body, problems } = rewriteLinks('docs/integration/angular.md', text, FILES);
  assert.deepEqual(problems, []);
  assert.equal(body, text);
});

test('links: a missing target or one outside the repository fails with the source file and line', () => {
  const { problems } = rewriteLinks('docs/integration/angular.md', 'line one\n[x](nothere.md)\n[y](../../../outside.md)', FILES);
  assert.deepEqual(problems, [
    'docs/integration/angular.md:2: the link nothere.md does not resolve',
    'docs/integration/angular.md:3: the link ../../../outside.md does not resolve',
  ]);
});

test('page: front matter title, description and editUrl false; the name is the slug\'s last part', () => {
  const entry = DEVELOPER_PAGES[1];
  const page = developerPage(entry, '# Connecting an "Angular" app\n\nText.\n', FILES);
  assert.equal(page.name, 'angular.md');
  assert.equal(page.title, 'Connecting an "Angular" app');
  assert.equal(page.content,
    '---\ntitle: "Connecting an \\"Angular\\" app"\ndescription: ' + JSON.stringify(entry.description) + '\neditUrl: false\n---\n\nText.\n');
  assert.deepEqual(page.problems, []);
});
