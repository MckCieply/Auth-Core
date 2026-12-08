// The fixtures of tests/skills-hooks/fixtures and the helpers that send them through the installed entries (spec 0014).
import { readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { REPO, installHooks, makeProject, runNode } from './testkit.mjs';

export const FIXTURES = join(REPO, 'tests', 'skills-hooks', 'fixtures');
/** The edit tools of the spec's input table; Copilot's are those whose input has a path and a text field (M7). */
export const EDIT_TOOLS = { claude: ['Write', 'Edit', 'MultiEdit'], codex: ['apply_patch', 'Write', 'Edit'], copilot: ['create', 'edit', 'editFiles', 'createFile', 'replaceInFiles', 'insertCode', 'applyPatch'], cursor: ['Write'] };

/** What no fixture may hold (spec 0014: the five classes, plus the forms the review found: encoded, 8.3, temp, ISO time). */
export const LOCAL_DATA = [
  ['a drive-letter path', /\b[A-Za-z]:[\\/]/],
  ['a URL-encoded drive-letter path', /\b[A-Za-z]%3A/i],
  ['/Users/', /\/Users\//i],
  ['/home/', /\/home\//],
  ['AppData', /AppData/i],
  ['/tmp/', /\/tmp\//],
  ['an 8.3 short name', /[A-Za-z0-9_]{1,8}~\d/],
  ['an @ address', /[^\s@"]+@[^\s@"]+\.[A-Za-z]{2,}/],
  ['a UUID', /[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/i],
  ['an ISO time', /\d{4}-\d{2}-\d{2}T\d{2}:\d{2}/],
];

export function loadFixtures() {
  return readdirSync(FIXTURES, { withFileTypes: true }).filter((entry) => entry.isDirectory()).map((entry) => entry.name).flatMap((tool) => readdirSync(join(FIXTURES, tool))
    .filter((f) => f.endsWith('.json') && f !== 'RECORDED.json')
    .map((file) => ({ tool, file, fixture: JSON.parse(readFileSync(join(FIXTURES, tool, file), 'utf8')) })));
}

/** Fills the placeholders: the project folder in its native form or with forward slashes, the texts. */
export function fill(value, root, form, text) {
  if (typeof value === 'string') {
    return value
      .replace(/\/__PROJECT__((?:\/[^\s"'*]*)?)/g, (_, tail) => (form === 'native'
        ? join(root, ...tail.split('/').filter(Boolean))
        : root.split(String.fromCharCode(92)).join('/') + tail))
      .replaceAll('__TEXT__', () => text)
      .replaceAll('__NEW__', () => text);
  }
  if (Array.isArray(value)) return value.map((item) => fill(item, root, form, text));
  if (value !== null && typeof value === 'object') return Object.fromEntries(Object.entries(value).map(([k, v]) => [k, fill(v, root, form, text)]));
  return value;
}

export const isPre = (fixture) => /^pretooluse$/i.test(fixture._event);
export const toolName = (fixture) => fixture.payload.tool_name ?? fixture.payload.toolName;
export const isEdit = (tool, fixture) => EDIT_TOOLS[tool].includes(toolName(fixture));

export function refused(tool, result) {
  if (tool === 'cursor') return result.code === 0 && JSON.parse(result.stdout).permission === 'deny';
  if (tool === 'copilot') return result.code === 2 && JSON.parse(result.stdout).permissionDecision === 'deny';
  return result.code === 0 && result.stdout !== '' && JSON.parse(result.stdout).hookSpecificOutput.permissionDecision === 'deny';
}

export function letThrough(tool, result) {
  if (tool === 'cursor') return result.code === 0 && result.stdout.trim() === '{"permission":"allow"}';
  return result.code === 0 && result.stdout === '';
}

export async function project() {
  const p = await makeProject();
  installHooks(p);
  return p;
}

export const run = (p, entry, tool, payload) => runNode(p.path(`.auth-core/hooks/${entry}.mjs`), ['--tool', tool], { input: payload, cwd: p.root });
