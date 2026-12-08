// The per-tool reading of a hook's input and writing of its answer (spec 0014, "Input, per tool" and "Answers, per tool").
// No row is verified against the real tool yet: all four follow the tools' documentation and are tested with hand-written payloads;
// recorded Claude Code payloads come with a later check.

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
  // NotebookEdit writes one cell of a notebook: its new source is checked as a whole text of notebook_path (S5).
  if (toolName === 'NotebookEdit') {
    const notebook = text(input?.notebook_path);
    return notebook ? [{ path: notebook, whole: text(input.new_source) ?? '' }] : [];
  }
  const path = text(input?.file_path);
  if (!path) return [];
  if (toolName === 'Write') return [{ path, whole: text(input.content) ?? '' }];
  if (toolName === 'Edit') return [{ path, edits: [edit(input)] }];
  if (toolName === 'MultiEdit') return [{ path, edits: Array.isArray(input.edits) ? input.edits.map(edit) : [] }];
  return [];
}

/**
 * Codex's apply_patch: the added lines under each "*** Add File:", "*** Update File:" and "*** Move to:" header. Headers are
 * matched on the trimmed line, as Codex does, and an "*** End of File" keeps the current file. The grammar is strict: a line
 * it does not allow (in an Add File a line not starting with "+", in an Update File a line not starting with " ", "+", "-" or
 * "@@", an unknown "***" line) makes `refuse` a short fixed reason and the guard refuses the patch, never guessing (S3).
 */
export function patchTargets(patch) {
  const targets = [];
  const lines = patch.split(/\r?\n/);
  while (lines.length > 0 && lines[lines.length - 1].trim() === '') lines.pop();
  let current = null;
  let kind = null;
  let refuse = null;
  let begun = false;
  let ended = false;
  for (const line of lines) {
    // Codex matches a header on the trimmed line, except inside an Update File: there on the line without its trailing blanks, so
    // an indented "*** ..." is a context line (R1).
    const trimmed = kind === 'Update File' ? line.trimEnd() : line.trim();
    if (ended) refuse ??= 'text after *** End Patch';
    if (trimmed.startsWith('***')) {
      const header = /^\*\*\* (Add File|Update File|Move to|Delete File): (.+)$/.exec(trimmed);
      if (header !== null) {
        if (header[1] === 'Move to') {
          if (current === null || kind !== 'Update File') { refuse ??= 'a Move to without an Update File'; continue; }
          current.path = header[2].trim();
          continue;
        }
        kind = header[1];
        current = kind === 'Delete File' ? null : { path: header[2].trim(), added: [] };
        if (current !== null) targets.push(current);
      } else if (trimmed === '*** End of File' && kind === 'Update File') {
        continue;
      } else if (trimmed === '*** Begin Patch' || trimmed === '*** End Patch') {
        if (trimmed === '*** Begin Patch') {
          if (begun) refuse ??= 'a second *** Begin Patch';
          begun = true;
        } else {
          ended = true;
        }
        current = null;
        kind = null;
      } else {
        refuse ??= 'an unknown *** line';
        current = null;
        kind = null;
      }
    } else if (current !== null && kind === 'Add File') {
      if (line.startsWith('+')) current.added.push(line.slice(1));
      else refuse ??= 'a line in an Add File that does not start with +';
    } else if (current !== null && kind === 'Update File') {
      if (line.startsWith('+')) current.added.push(line.slice(1));
      else if (!(line === '' || line.startsWith(' ') || line.startsWith('-') || line.startsWith('@@'))) refuse ??= 'a line in an Update File that does not start with a space, +, - or @@';
    } else if (trimmed !== '') {
      refuse ??= 'a line outside any file'; // before the first header or after a Delete File (R4)
    }
  }
  return { targets, refuse };
}

function codexTargets(toolName, input) {
  if (toolName !== 'apply_patch') return { targets: claudeTargets(toolName, input) };
  const command = input?.command;
  const patch = text(command) ?? (Array.isArray(command) ? text(command[command.length - 1]) : undefined) ?? first(input, ['patch', 'input']);
  return patch === undefined ? { targets: [] } : patchTargets(patch);
}

/** Copilot: any tool whose input has a path field and a text field (M7); a JSON text input is parsed first. */
const COPILOT_PATHS = ['path', 'file_path', 'filePath'];
const COPILOT_BODIES = ['file_text', 'content', 'new_str', 'new_string', 'newString', 'code', 'text', 'contents', 'new_text', 'newText', 'replacement'];
const COPILOT_PATCH = /^\s*\*\*\* Begin Patch/;

/**
 * Every entry of the input that holds a path and a text, however deep (three levels, 100 entries a list): a list of edits that
 * share the path of the input, a `code` or `text` field, a patch under `input` or `patch`. The tool names are undocumented (K2),
 * so an input with a path and a text in a shape the guard does not know must not be let through (S6).
 */
/**
 * Past the limits of copilotCollect: does anything below hold a path and a text (or a patch), or is there too much to look at?
 * Then the guard refuses the input instead of letting an unread write through (R3).
 */
function holdsWrite(value, inherited, budget) {
  if (value === null || typeof value !== 'object') return false;
  if (budget.left <= 0) return true;
  budget.left -= 1;
  const path = first(value, COPILOT_PATHS) ?? inherited;
  if (path && first(value, COPILOT_BODIES) !== undefined) return true;
  for (const key of ['input', 'patch']) if (typeof value[key] === 'string' && COPILOT_PATCH.test(value[key])) return true;
  return Object.values(value).some((child) => holdsWrite(child, path, budget));
}

function copilotCollect(value, inherited, depth, out) {
  if (value === null || typeof value !== 'object') return;
  const path = first(value, COPILOT_PATHS) ?? inherited;
  const body = first(value, COPILOT_BODIES);
  if (path && body !== undefined) {
    const old = first(value, ['old_str', 'old_string', 'oldString']);
    out.targets.push(old === undefined ? { path, whole: body } : { path, edits: [{ old, new: body, all: false }] });
  }
  for (const key of ['input', 'patch']) {
    if (typeof value[key] === 'string' && COPILOT_PATCH.test(value[key])) {
      const patch = patchTargets(value[key]);
      out.targets.push(...patch.targets);
      out.refuse ??= patch.refuse;
    }
  }
  for (const child of Object.values(value)) {
    if (child === null || typeof child !== 'object') continue;
    if (depth >= 3) {
      if (holdsWrite(child, path, { left: 5000 })) out.refuse ??= 'an input nested deeper than the guard reads';
      continue;
    }
    const entries = Array.isArray(child) ? child : [child];
    for (const entry of entries.slice(0, 100)) copilotCollect(entry, path, depth + 1, out);
    if (entries.length > 100 && entries.slice(100).some((entry) => holdsWrite(entry, path, { left: 5000 }))) out.refuse ??= 'a list of more than 100 entries';
  }
}

function copilotTargets(input) {
  let value = input;
  const out = { targets: [], refuse: null };
  if (typeof value === 'string') {
    if (COPILOT_PATCH.test(value)) return patchTargets(value);
    try { value = JSON.parse(value); } catch { return out; }
  }
  copilotCollect(value, undefined, 0, out);
  return out;
}

/** Cursor: the Write tool, with its content or its edits. */
function cursorTargets(toolName, input) {
  const path = text(input?.file_path);
  if (toolName !== 'Write' || !path) return [];
  if (text(input.content) !== undefined) return [{ path, whole: input.content }];
  if (Array.isArray(input.edits)) return [{ path, edits: input.edits.map(edit) }];
  return [];
}

/** What a payload writes. refuse: a reason the guard refuses the whole write (an unreadable patch). ignore: the claude entry got Cursor's payload (Decision 12): the cursor entry acts instead. */
export function readTargets(tool, payload) {
  if (payload === null || typeof payload !== 'object' || Array.isArray(payload)) return { ignore: false, targets: [] };
  const name = text(payload.tool_name);
  const input = payload.tool_input;
  switch (tool) {
    case 'claude':
      if (typeof payload.cursor_version === 'string') return { ignore: true, targets: [] };
      return { ignore: false, targets: claudeTargets(name, input) };
    case 'codex': return { ignore: false, ...codexTargets(name, input) };
    case 'copilot': return { ignore: false, ...copilotTargets(input) };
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
