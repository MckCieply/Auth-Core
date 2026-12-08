// Every fixture through both entries: the guard reads the path and the text and answers in the tool's shape and exit code; the
// manifest check with nothing to say prints nothing; the claude entry does nothing on Cursor's payloads (spec 0014).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { secretShaped } from './support/testkit.mjs';
import { fill, isEdit, isPre, letThrough, loadFixtures, project, refused, run, toolName } from './support/fixtures.mjs';

// fixtures.test.mjs checks that every Claude Code fixture is recorded (_verified, RECORDED.json); this file only needs them to exist.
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
  // The same, in each tool's own shape: the pre fixtures of a tool that is not an edit tool (Codex shell, Copilot view, Cursor read).
  const own = loadFixtures().filter((x) => isPre(x.fixture) && !isEdit(x.tool, x.fixture));
  for (const tool of ['codex', 'copilot', 'cursor']) assert.ok(own.some((x) => x.tool === tool), `${tool}: no non-edit fixture`);
  for (const { tool, file, fixture } of own) {
    assert.ok(letThrough(tool, await run(p, 'secret-guard', tool, fill(fixture.payload, p.root, 'native', `KEY=${secretShaped('apiKey')}`))), `${tool}/${file}`);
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
  const cursor = loadFixtures().filter((x) => x.tool === 'cursor');
  assert.ok(cursor.length > 0, 'no Cursor fixture');
  for (const { file, fixture } of cursor) {
    const result = await run(p, 'secret-guard', 'claude', fill(fixture.payload, p.root, 'native', `KEY=${secretShaped('apiKey')}`));
    assert.deepEqual([result.code, result.stdout], [0, ''], file);
  }
});

test('every row of the input table has a fixture: the edit tools of each tool, a post event, a tool that is not an edit tool', () => {
  const all = loadFixtures();
  const has = (tool, why, ok) => assert.ok(all.some((x) => x.tool === tool && ok(x.fixture)), `${tool}: no fixture for ${why}`);
  const input = (f) => (f.payload.tool_input !== null && typeof f.payload.tool_input === 'object' ? f.payload.tool_input : {});
  const command = (f) => String(input(f).command ?? '');
  has('codex', 'apply_patch adding two files', (f) => isPre(f) && toolName(f) === 'apply_patch'
    && (command(f).match(/^\*\*\* Add File: /gm) ?? []).length >= 2);
  has('codex', 'apply_patch with Update File and Move to', (f) => isPre(f) && toolName(f) === 'apply_patch'
    && /^\*\*\* Update File: /m.test(command(f)) && /^\*\*\* Move to: /m.test(command(f)));
  has('copilot', 'create (path, file_text)', (f) => isPre(f) && toolName(f) === 'create' && 'path' in input(f) && 'file_text' in input(f));
  has('copilot', 'edit (path, old_str, new_str)', (f) => isPre(f) && toolName(f) === 'edit' && 'old_str' in input(f) && 'new_str' in input(f));
  has('copilot', 'a VS Code tool (filePath, content)', (f) => isPre(f) && 'filePath' in input(f) && 'content' in input(f));
  has('cursor', 'Write with content', (f) => isPre(f) && toolName(f) === 'Write' && 'content' in input(f));
  has('cursor', 'Write with edits', (f) => isPre(f) && toolName(f) === 'Write' && Array.isArray(input(f).edits));
  has('cursor', 'cursor_version (the claude entry ignores the payload)', (f) => typeof f.payload.cursor_version === 'string');
  for (const tool of ['codex', 'copilot', 'cursor']) {
    has(tool, 'a post event', (f) => !isPre(f));
    has(tool, 'a tool that is not an edit tool', (f) => isPre(f) && !isEdit(tool, f));
  }
});

test('Codex: a patch that adds two files is refused when only the second holds a secret, and only that file is named', async () => {
  const p = await project();
  const patch = ['*** Begin Patch', '*** Add File: note.txt', '+hello', '*** Add File: config/app.env',
    `+APP_KEY=${secretShaped('apiKey')}`, '*** End Patch'].join('\n');
  const result = await run(p, 'secret-guard', 'codex',
    { hook_event_name: 'PreToolUse', cwd: p.root, tool_name: 'apply_patch', tool_input: { command: patch } });
  assert.ok(refused('codex', result), result.stdout);
  const reason = JSON.parse(result.stdout).hookSpecificOutput.permissionDecisionReason;
  assert.match(reason, /config\/app\.env/);
  assert.ok(!reason.includes('note.txt'), reason);
});

test('Codex: after Move to, the new path is the one checked', async () => {
  const p = await project();
  const payload = (to) => ({
    hook_event_name: 'PreToolUse', cwd: p.root, tool_name: 'apply_patch',
    tool_input: { command: ['*** Begin Patch', '*** Update File: note.txt', `*** Move to: ${to}`, '@@', '-hello',
      `+APP_KEY=${secretShaped('apiKey')}`, '*** End Patch'].join('\n') },
  });
  assert.ok(letThrough('codex', await run(p, 'secret-guard', 'codex', payload('.env'))), 'a move into the ignored .env');
  const result = await run(p, 'secret-guard', 'codex', payload('config/app.env'));
  assert.ok(refused('codex', result), result.stdout);
  assert.match(JSON.parse(result.stdout).hookSpecificOutput.permissionDecisionReason, /config\/app\.env/);
});

test('Copilot: a tool_input sent as JSON text is parsed, with the native path in it', async () => {
  const p = await project();
  const input = JSON.stringify({ path: p.path('config/app.env'), file_text: `APP_KEY=${secretShaped('apiKey')}\n` });
  const result = await run(p, 'secret-guard', 'copilot',
    { hook_event_name: 'PreToolUse', cwd: p.root, tool_name: 'create', tool_input: input });
  assert.ok(refused('copilot', result), `${result.code} ${result.stdout}`);
  assert.match(result.stderr, /config\/app\.env/);
});

test('Cursor: every edits[].new_string is read', async () => {
  const p = await project();
  const edits = [{ old_string: 'a', new_string: 'hello' }, { old_string: 'b', new_string: `APP_KEY=${secretShaped('apiKey')}` }];
  const result = await run(p, 'secret-guard', 'cursor', { hook_event_name: 'preToolUse', cursor_version: '1.0.0', cwd: p.root,
    tool_name: 'Write', tool_input: { file_path: p.path('config/app.env'), edits } });
  assert.ok(refused('cursor', result), result.stdout);
});
