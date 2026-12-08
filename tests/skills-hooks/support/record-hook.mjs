// The recording hook of scripts/record-claude-hook-fixtures.sh (spec 0014). It writes what the tool gives a hook (standard input,
// arguments, working directory, the NAMES of the environment variables, the Node version) to <out>/<case>-<event>-<n>.json,
// where <case> is the text of <out>/CASE. It prints nothing and exits 0 whatever happens, so it never changes the run.
//   node record-hook.mjs --out <folder> --event pre|post [--cursor]
// --cursor: print {"permission":"allow"} for a pre event; Cursor blocks a write when its hook prints no JSON.
import { readFileSync, readdirSync, writeFileSync, writeSync } from 'node:fs';
import { join } from 'node:path';

try {
  const args = process.argv.slice(2);
  const out = args[args.indexOf('--out') + 1];
  const event = args[args.indexOf('--event') + 1];
  const chunks = [];
  for await (const chunk of process.stdin) chunks.push(chunk);
  const safe = /^[A-Za-z0-9_-]+$/;
  let name = 'unknown';
  try {
    const text = readFileSync(join(out, 'CASE'), 'utf8').trim();
    if (safe.test(text)) name = text;
  } catch { /* the case file is optional */ }
  const kind = safe.test(event) ? event : 'unknown';
  const data = JSON.stringify({
    case: name, event: kind, argv: args, cwd: process.cwd(), env_names: Object.keys(process.env).sort(), node: process.version,
    stdin: Buffer.concat(chunks).toString('utf8'),
  }, null, 2) + '\n';
  // Two hooks of one turn can run at the same time: a file is never overwritten, the next free number is taken (flag wx).
  let n = readdirSync(out).filter((f) => f.startsWith(`${name}-${kind}-`)).length + 1;
  for (let tries = 0; tries < 200; tries += 1, n += 1) {
    try {
      writeFileSync(join(out, `${name}-${kind}-${n}.json`), data, { flag: 'wx' });
      break;
    } catch (error) {
      if (error.code !== 'EEXIST') throw error;
    }
  }
} catch {
  // A recording that fails is seen as a missing file; the run itself must not change.
}
const argv = process.argv.slice(2);
if (argv.includes('--cursor') && argv[argv.indexOf('--event') + 1] === 'pre') writeSync(1, '{"permission":"allow"}\n');
process.exit(0);
