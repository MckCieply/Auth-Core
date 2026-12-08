// Entry of the manifest check (spec 0014). It has no static import: when a module is missing or broken, or anything fails, this
// file still answers, and the answer lets the edit stand and tells the agent the file was not validated (the check fails open,
// Decision 8). Its messages name the stage and the class of the error, never the error's message.
//   node .auth-core/hooks/manifest-check.mjs --tool claude|codex|copilot|cursor   (JSON on standard input)
//   node .auth-core/hooks/manifest-check.mjs --check <path>
// A payload above 64 MiB is not read to its end; the check lets the write through with its failure text (it fails open).
// The same limit stands in secret-guard.mjs, the twin of this entry; a test keeps the two equal (F5).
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

/**
 * The path came from the tool's input: the rule of project.mjs printable (an entry has no static import, so this is an inline
 * copy). Control, format, private-use and unassigned characters, line and paragraph separators, lone surrogates and the two
 * quote marks U+00AB and U+00BB become a backslash, u and four hex digits; cut at 200 characters, then "..." (S9).
 */
function shown(text) {
  let out = '';
  for (const ch of String(text)) {
    const c = ch.codePointAt(0);
    const odd = c < 0x20 || (c >= 0x7F && c <= 0x9F) || c === 0x2028 || c === 0x2029 || (c >= 0xD800 && c <= 0xDFFF)
      || c === 0xAB || c === 0xBB || /[\p{Cf}\p{Co}\p{Cn}]/u.test(ch);
    const piece = odd ? Array.from({ length: ch.length }, (_, k) => '\\u' + ch.charCodeAt(k).toString(16).toUpperCase().padStart(4, '0')).join('') : ch;
    if (out.length + piece.length > 200) return out + '...';
    out += piece;
  }
  return out;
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
