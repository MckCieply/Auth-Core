// Every fixture through both entries: the guard reads the path and the text and answers in the tool's shape and exit code; the
// manifest check with nothing to say prints nothing; the claude entry does nothing on Cursor's payloads (spec 0014).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { secretShaped } from './support/testkit.mjs';
import { fill, isEdit, isPre, letThrough, loadFixtures, project, refused, run, toolName } from './support/fixtures.mjs';

// fixtures.test.mjs checks that every Claude Code fixture is recorded (_verified, RECORDED.json); this file only needs them to exist.
// Task 16 adds the other tools' fixtures; it also adds the assertions that need them: at least one Cursor fixture (the last test
// is empty without it), and a non-edit payload in each tool's own shape (the "not an edit tool" test sends Claude's shape to all).
test('there is at least one Claude Code fixture', () => {
  assert.ok(loadFixtures().some((x) => x.tool === 'claude'), 'no Claude Code fixture');
});

test('the guard: a secret in an edit is refused in the tool\'s shape, harmless text passes, both path forms', async () => {
  const p = await project();
  const refusals = {};
  const forms = process.platform === 'win32' ? ['native', 'forward'] : ['forward'];
  for (const { tool, file, fixture } of loadFixtures().filter((x) => isPre(x.fixture))) {
    for (const form of forms) {
      const secret = fill(fixture.payload, p.root, form, `KEY=${secretShaped('apiKey')}`);
      const harmless = fill(fixture.payload, p.root, form, 'hello');
      const a = await run(p, 'secret-guard', tool, secret);
      if (isEdit(tool, fixture)) {
        assert.ok(refused(tool, a), `${tool}/${file} (${form}) was not refused: ${a.code} ${a.stdout} ${a.stderr}`);
        refusals[tool] = (refusals[tool] ?? 0) + 1;
      } else {
        assert.ok(letThrough(tool, a), `${tool}/${file} (${form})`);
      }
      assert.ok(letThrough(tool, await run(p, 'secret-guard', tool, harmless)), `${tool}/${file} (${form}) harmless`);
    }
  }
  for (const tool of new Set(loadFixtures().map((x) => x.tool))) assert.ok(refusals[tool] > 0, `no refusal asserted for ${tool}`);
});

test('a payload without cwd and with extra fields still refuses (Review Focus 5)', async () => {
  const p = await project();
  for (const { tool, file, fixture } of loadFixtures().filter((x) => isPre(x.fixture) && isEdit(x.tool, x.fixture))) {
    const payload = fill(fixture.payload, p.root, 'native', `KEY=${secretShaped('apiKey')}`);
    delete payload.cwd;
    payload.added_by_a_newer_version = { nested: [1, 2] };
    assert.ok(refused(tool, await run(p, 'secret-guard', tool, payload)), `${tool}/${file}`);
  }
});

test('a tool that is not an edit tool is let through', async () => {
  const p = await project();
  for (const tool of new Set(loadFixtures().map((x) => x.tool))) {
    const payload = { cwd: p.root, tool_name: 'Read', tool_input: { file_path: p.path('note.txt') } };
    assert.ok(letThrough(tool, await run(p, 'secret-guard', tool, payload)), tool);
  }
});

test('the manifest check with nothing to say prints nothing, never a permission field', async () => {
  const p = await project();
  for (const { tool, file, fixture } of loadFixtures()) {
    const result = await run(p, 'manifest-check', tool, fill(fixture.payload, p.root, 'native', `KEY=${secretShaped('apiKey')}`));
    assert.deepEqual([result.code, result.stdout, result.stderr], [0, '', ''], `${tool}/${file}`);
  }
});

test('the claude entry does nothing on Cursor\'s payloads', async () => {
  const p = await project();
  for (const { file, fixture } of loadFixtures().filter((x) => x.tool === 'cursor')) {
    const result = await run(p, 'secret-guard', 'claude', fill(fixture.payload, p.root, 'native', `KEY=${secretShaped('apiKey')}`));
    assert.deepEqual([result.code, result.stdout], [0, ''], file);
  }
});
