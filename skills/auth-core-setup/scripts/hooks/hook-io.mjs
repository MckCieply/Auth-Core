// The per-tool reading of a hook's input and writing of its answer (spec 0014, "Input, per tool" and "Answers, per tool").
// Claude Code rows are verified by recorded payloads; Codex, Copilot and Cursor rows follow their documentation (not verified yet).

export const TOOLS = Object.freeze(['claude', 'codex', 'copilot', 'cursor']);
export const CONFIG_FILES = Object.freeze({
  claude: '.claude/settings.json', codex: '.codex/hooks.json', copilot: '.github/hooks/auth-core.json', cursor: '.cursor/hooks.json',
});
const CONTEXT_LIMIT = 9000;

const text = (value) => (typeof value === 'string' ? value : undefined);
const first = (input, names) => names.map((name) => text(input?.[name])).find((value) => value !== undefined);

function edit(entry) {
  return { old: text(entry?.old_string) ?? '', new: text(entry?.new_string) ?? '', all: entry?.replace_all === true };
}

/** Claude Code's Write, Edit and MultiEdit; Codex and Cursor read these the same way. */
function claudeTargets(toolName, input) {
  const path = text(input?.file_path);
  if (!path) return [];
  if (toolName === 'Write') return [{ path, whole: text(input.content) ?? '' }];
  if (toolName === 'Edit') return [{ path, edits: [edit(input)] }];
  if (toolName === 'MultiEdit') return [{ path, edits: Array.isArray(input.edits) ? input.edits.map(edit) : [] }];
  return [];
}

/** Codex's apply_patch: the added lines under each "*** Add File:", "*** Update File:" and "*** Move to:" header. */
export function patchTargets(patch) {
  const targets = [];
  let current = null;
  for (const line of patch.split(/\r?\n/)) {
    const header = /^\*\*\* (Add File|Update File|Move to|Delete File): (.+)$/.exec(line);
    if (header !== null) {
      if (header[1] === 'Move to' && current !== null) { current.path = header[2].trim(); continue; }
      current = header[1] === 'Delete File' ? null : { path: header[2].trim(), added: [] };
      if (current !== null) targets.push(current);
    } else if (line.startsWith('*** ')) {
      current = null;
    } else if (current !== null && line.startsWith('+')) {
      current.added.push(line.slice(1));
    }
  }
  return targets;
}

function codexTargets(toolName, input) {
  if (toolName !== 'apply_patch') return claudeTargets(toolName, input);
  const command = input?.command;
  const patch = text(command) ?? (Array.isArray(command) ? text(command[command.length - 1]) : undefined) ?? first(input, ['patch', 'input']);
  return patch === undefined ? [] : patchTargets(patch);
}

/** Copilot: any tool whose input has a path field and a text field (M7); a JSON text input is parsed first. */
function copilotTargets(input) {
  let value = input;
  if (typeof value === 'string') {
    try { value = JSON.parse(value); } catch { return []; }
  }
  const path = first(value, ['path', 'file_path', 'filePath']);
  const body = first(value, ['file_text', 'content', 'new_str', 'new_string', 'newString']);
  if (!path || body === undefined) return [];
  const old = first(value, ['old_str', 'old_string', 'oldString']);
  return old === undefined ? [{ path, whole: body }] : [{ path, edits: [{ old, new: body, all: false }] }];
}

/** Cursor: the Write tool, with its content or its edits. */
function cursorTargets(toolName, input) {
  const path = text(input?.file_path);
  if (toolName !== 'Write' || !path) return [];
  if (text(input.content) !== undefined) return [{ path, whole: input.content }];
  if (Array.isArray(input.edits)) return [{ path, edits: input.edits.map(edit) }];
  return [];
}

/** What a payload writes. ignore: the claude entry got Cursor's payload (Decision 12): the cursor entry acts instead. */
export function readTargets(tool, payload) {
  if (payload === null || typeof payload !== 'object' || Array.isArray(payload)) return { ignore: false, targets: [] };
  const name = text(payload.tool_name);
  const input = payload.tool_input;
  switch (tool) {
    case 'claude':
      if (typeof payload.cursor_version === 'string') return { ignore: true, targets: [] };
      return { ignore: false, targets: claudeTargets(name, input) };
    case 'codex': return { ignore: false, targets: codexTargets(name, input) };
    case 'copilot': return { ignore: false, targets: copilotTargets(input) };
    case 'cursor': return { ignore: false, targets: cursorTargets(name, input) };
    default: return { ignore: false, targets: [] };
  }
}

const json = (value) => JSON.stringify(value) + '\n';

export function silent() {
  return { code: 0, stdout: '', stderr: '' };
}

/** The secret guard lets a write through. Cursor needs a valid JSON answer, or it blocks (Decision 13). */
export function allow(tool) {
  return tool === 'cursor' ? { code: 0, stdout: json({ permission: 'allow' }), stderr: '' } : silent();
}

/** The secret guard refuses a write. */
export function deny(tool, m) {
  const pre = { hookEventName: 'PreToolUse', permissionDecision: 'deny', permissionDecisionReason: m };
  switch (tool) {
    case 'cursor': return { code: 0, stdout: json({ permission: 'deny', agent_message: m, user_message: m }), stderr: '' };
    case 'copilot': return { code: 2, stdout: json({ permissionDecision: 'deny', permissionDecisionReason: m, hookSpecificOutput: pre }), stderr: m + '\n' };
    default: return { code: 0, stdout: json({ hookSpecificOutput: pre }), stderr: '' };
  }
}

/** The manifest check tells the agent after an edit, cut at 9000 characters for every tool (P1-11). Never a permission field. */
export function tell(tool, m) {
  const cut = m.length > CONTEXT_LIMIT ? m.slice(0, CONTEXT_LIMIT) : m;
  switch (tool) {
    case 'cursor': return { code: 0, stdout: json({ additional_context: cut }), stderr: '' };
    case 'copilot': return { code: 0, stdout: json({ additionalContext: cut, hookSpecificOutput: { hookEventName: 'PostToolUse', additionalContext: cut } }), stderr: '' };
    default: return { code: 0, stdout: json({ hookSpecificOutput: { hookEventName: 'PostToolUse', additionalContext: cut } }), stderr: '' };
  }
}
