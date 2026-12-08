// Entry of the secret guard (spec 0014). It has no static import: when a module is missing or broken, or anything fails, this
// file still answers, and the answer refuses the write (the guard fails closed, Decision 8). Its messages name the stage and the
// class of the error, never the error's message, because Node's messages quote the input.
//   node .auth-core/hooks/secret-guard.mjs --tool claude|codex|copilot|cursor   (JSON on standard input)
//   node .auth-core/hooks/secret-guard.mjs --check [--no-git] <file>...
// A payload above 64 MiB is not read to its end: the guard refuses it (fails closed) instead of running out of memory, which an
// agent would read as "let through". 10 MiB of CR LF lines is 20 MiB of JSON, well under the limit.
// The same limit stands in manifest-check.mjs, the twin of this entry; a test keeps the two equal (F5).
const INPUT_LIMIT = 64 * 1024 * 1024;
const CONFIG = { claude: '.claude/settings.json', codex: '.codex/hooks.json', copilot: '.github/hooks/auth-core.json', cursor: '.cursor/hooks.json' };
const args = process.argv.slice(2);
const checking = args[0] === '--check';
// A hook run: 12 s. A --check run is started by hand and runs the self-test first (its runs are parallel, at most 20 s), then
// git and the files: 150 s (P1-13).
const DEADLINE_MS = checking ? 150_000 : 12_000;
const tool = !checking && args[0] === '--tool' && Object.hasOwn(CONFIG, args[1]) ? args[1] : null;
let answered = false;
let mod = null;

// The class of an error comes from error-class.mjs, the one copy of that rule (P1-15). An entry has no static import, so main()
// loads it first with a dynamic import; until it is loaded, or when it cannot load, every failure is named Error and the answer
// is the same.
let errorClass = () => 'Error';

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
  const where = CONFIG[tool] ?? 'the configuration file of your tool';
  const text = `Auth-Core secret guard: could not run (${stage}, ${cls}), so this write is refused. Run `
    + 'node .auth-core/hooks/secret-guard.mjs --check <the file> to see the failure, or run the auth-core-setup skill again to '
    + `reinstall the hooks. To turn the guard off, remove its entry from ${where}.`;
  if (checking) return finish(3, text + '\n', '');
  const deny = { hookEventName: 'PreToolUse', permissionDecision: 'deny', permissionDecisionReason: text };
  if (tool === 'cursor') return finish(0, JSON.stringify({ permission: 'deny', agent_message: text, user_message: text }) + '\n', '');
  if (tool === 'copilot') return finish(2, JSON.stringify({ permissionDecision: 'deny', permissionDecisionReason: text, hookSpecificOutput: deny }) + '\n', text + '\n');
  return finish(2, '', text + '\n');
}

process.on('uncaughtException', (error) => fail('failed', errorClass(error)));
process.on('unhandledRejection', (error) => fail('failed', errorClass(error)));
process.on('beforeExit', () => fail('failed', 'Unfinished'));
const deadline = setTimeout(() => fail('ran out of time', 'Deadline'), DEADLINE_MS);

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
  }
  try { mod = await import('./secret-guard-run.mjs'); } catch (error) { return fail('could not load its code', errorClass(error)); }
  try {
    const answer = checking ? await mod.check(args.slice(1)) : await mod.run({ tool, payload });
    return finish(answer.code, answer.stdout, answer.stderr);
  } catch (error) {
    return fail('failed', errorClass(error));
  }
}

main();
