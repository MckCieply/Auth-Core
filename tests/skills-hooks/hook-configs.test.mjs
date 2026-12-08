// The four templates have the shapes of spec 0014, "The configurations".
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { REPO } from './support/testkit.mjs';

const read = (name) => JSON.parse(readFileSync(join(REPO, 'skills', 'auth-core-setup', 'assets', 'hook-configs', name), 'utf8'));
const claudeHook = (script, timeout) => ({ type: 'command', command: 'node', args: [`\${CLAUDE_PROJECT_DIR}/.auth-core/hooks/${script}`, '--tool', 'claude'], timeout });
const codexCommand = (script) => `node "$(git rev-parse --show-toplevel)/.auth-core/hooks/${script}" --tool codex`;

test('claude-settings.json: the exec form', () => {
  assert.deepEqual(read('claude-settings.json'), { hooks: {
    PreToolUse: [{ matcher: 'Write|Edit|MultiEdit|NotebookEdit', hooks: [claudeHook('secret-guard.mjs', 15)] }],
    PostToolUse: [{ matcher: 'Write|Edit|MultiEdit|NotebookEdit', hooks: [claudeHook('manifest-check.mjs', 90)] }],
  } });
});

test('codex-hooks.json: the git-root form', () => {
  assert.deepEqual(read('codex-hooks.json'), { hooks: {
    PreToolUse: [{ matcher: 'apply_patch|Edit|Write', hooks: [{ type: 'command', command: codexCommand('secret-guard.mjs'), timeout: 15 }] }],
    PostToolUse: [{ matcher: 'apply_patch|Edit|Write', hooks: [{ type: 'command', command: codexCommand('manifest-check.mjs'), timeout: 90 }] }],
  } });
});

test('copilot-hooks.json: version 1, no matcher, both timeouts', () => {
  assert.deepEqual(read('copilot-hooks.json'), { version: 1, hooks: {
    PreToolUse: [{ type: 'command', command: 'node .auth-core/hooks/secret-guard.mjs --tool copilot', cwd: '.', timeout: 15, timeoutSec: 15 }],
    PostToolUse: [{ type: 'command', command: 'node .auth-core/hooks/manifest-check.mjs --tool copilot', cwd: '.', timeout: 90, timeoutSec: 90 }],
  } });
});

test('cursor-hooks.json: version 1, matcher Write', () => {
  assert.deepEqual(read('cursor-hooks.json'), { version: 1, hooks: {
    preToolUse: [{ command: 'node .auth-core/hooks/secret-guard.mjs --tool cursor', matcher: 'Write', timeout: 15 }],
    postToolUse: [{ command: 'node .auth-core/hooks/manifest-check.mjs --tool cursor', matcher: 'Write', timeout: 90 }],
  } });
});
