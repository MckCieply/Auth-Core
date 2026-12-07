// Entry of the manifest check (spec 0014). It has no static import: when a module is missing or broken, or anything fails, this
// file still answers, and the answer lets the edit stand and tells the agent the file was not validated (the check fails open,
// Decision 8). Its messages name the stage and the class of the error, never the error's message.
//   node .auth-core/hooks/manifest-check.mjs --tool claude|codex|copilot|cursor   (JSON on standard input)
//   node .auth-core/hooks/manifest-check.mjs --check <path>
// A payload above 64 MiB is not read to its end; the check lets the write through with its failure text (it fails open).
const INPUT_LIMIT = 64 * 1024 * 1024;
const TOOLS = ['claude', 'codex', 'copilot', 'cursor'];
const args = process.argv.slice(2);
const checking = args[0] === '--check';
// The budget (P1-13). A hook run: one docker run of at most 60 s plus 15 s for its removal fits in 80 s; with two or three
// manifests in one edit the run can reach 80 s, and the answer is then "ran out of time" (fails open; P1-5). A --check run
// is started by hand: the self-test (parallel runs, at most 20 s) plus one check (75 s) fits in 150 s.
// AUTH_CORE_CHECK_DEADLINE_MS is for tests only.
const testDeadline = Number(process.env.AUTH_CORE_CHECK_DEADLINE_MS);
const DEADLINE_MS = Number.isInteger(testDeadline) && testDeadline > 0 ? testDeadline : checking ? 150_000 : 80_000;
const tool = !checking && args[0] === '--tool' && TOOLS.includes(args[1]) ? args[1] : null;
let answered = false;
let mod = null;
let pathText = checking && typeof args[1] === 'string' ? args[1] : null;

// The class of an error comes from error-class.mjs, the one copy of that rule (P1-15). An entry has no static import, so main()
// loads it first with a dynamic import; until it is loaded, or when it cannot load, every failure is named Error and the answer
// is the same.
let errorClass = () => 'Error';

/** Control characters out, cut at 200: the path came from the tool's input. */
function shown(text) {
  const clean = [...String(text)].map((c) => (c.charCodeAt(0) < 0x20 || (c.charCodeAt(0) >= 0x7F && c.charCodeAt(0) <= 0x9F) ? '?' : c)).join('');
  return clean.length > 200 ? clean.slice(0, 200) + '...' : clean;
}

function finish(code, stdout, stderr) {
  if (answered) return;
  answered = true;
  clearTimeout(deadline);
  let pending = 1;
  const done = () => { pending -= 1; if (pending === 0) process.exit(code); };
  for (const [stream, text] of [[process.stdout, stdout], [process.stderr, stderr]]) {
    if (text) { pending += 1; stream.write(text, done); }
  }
  done();
}

function fail(stage, cls) {
  try { mod?.stopChildren?.(); } catch { /* answering matters more */ }
  const where = pathText === null ? 'the edited file' : shown(pathText);
  const text = `Auth-Core manifest check: could not run (${stage}, ${cls}); ${where} was not validated. Run node `
    + `.auth-core/hooks/manifest-check.mjs --check ${pathText === null ? '<path>' : shown(pathText)} to see why.`;
  if (checking) return finish(3, text + '\n', '');
  const post = { hookEventName: 'PostToolUse', additionalContext: text };
  if (tool === 'cursor') return finish(0, JSON.stringify({ additional_context: text }) + '\n', '');
  if (tool === 'copilot') return finish(0, JSON.stringify({ additionalContext: text, hookSpecificOutput: post }) + '\n', '');
  return finish(0, JSON.stringify({ hookSpecificOutput: post }) + '\n', '');
}

process.on('uncaughtException', (error) => fail('failed', errorClass(error)));
process.on('unhandledRejection', (error) => fail('failed', errorClass(error)));
process.on('beforeExit', () => fail('failed', 'Unfinished'));
const deadline = setTimeout(() => fail('ran out of time', 'Deadline'), DEADLINE_MS);

/** The first path the payload names, for the failure text only. */
function firstPath(payload) {
  let input = payload?.tool_input;
  if (typeof input === 'string') { try { input = JSON.parse(input); } catch { input = null; } }
  for (const key of ['file_path', 'path', 'filePath']) if (typeof input?.[key] === 'string') return input[key];
  const command = typeof input?.command === 'string' ? input.command : '';
  const header = /^\*\*\* (?:Add|Update) File: (.+)$/m.exec(command);
  return header === null ? null : header[1].trim();
}

async function readInput() {
  const chunks = [];
  let size = 0;
  for await (const chunk of process.stdin) {
    size += chunk.length;
    if (size > INPUT_LIMIT) throw Object.assign(new RangeError('input too large'), { code: 'InputTooLarge' });
    chunks.push(chunk);
  }
  let text = Buffer.concat(chunks).toString('utf8');
  if (text.charCodeAt(0) === 0xFEFF) text = text.slice(1);
  const payload = JSON.parse(text);
  if (payload === null || typeof payload !== 'object' || Array.isArray(payload)) throw new TypeError('not an object');
  return payload;
}

async function main() {
  try { ({ errorClass } = await import('./error-class.mjs')); } catch { /* the fallback name stays */ }
  if (!checking && tool === null) return fail('could not read its input', 'UsageError');
  let payload = null;
  if (!checking) {
    try { payload = await readInput(); } catch (error) { return fail('could not read its input', errorClass(error)); }
    pathText = firstPath(payload);
  }
  try { mod = await import('./manifest-check-run.mjs'); } catch (error) { return fail('could not load its code', errorClass(error)); }
  try {
    const answer = checking ? await mod.check(args.slice(1)) : await mod.run({ tool, payload });
    return finish(answer.code, answer.stdout, answer.stderr);
  } catch (error) {
    return fail('failed', errorClass(error));
  }
}

main();
