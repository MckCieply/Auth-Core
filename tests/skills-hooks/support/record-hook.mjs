// The recording hook of scripts/record-claude-hook-fixtures.sh (spec 0014). It writes what the tool gives a hook (standard input,
// arguments, working directory, the NAMES of the environment variables, the Node version) to <out>/<case>-<event>-<n>.json,
// where <case> is the text of <out>/CASE. It prints nothing and exits 0 whatever happens, so it never changes the run.
//   node record-hook.mjs --out <folder> --event pre|post
import { readFileSync, readdirSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';

try {
  const args = process.argv.slice(2);
  const out = args[args.indexOf('--out') + 1];
  const event = args[args.indexOf('--event') + 1];
  const chunks = [];
  for await (const chunk of process.stdin) chunks.push(chunk);
  let name = 'unknown';
  try { name = readFileSync(join(out, 'CASE'), 'utf8').trim(); } catch { /* the case file is optional */ }
  const n = readdirSync(out).filter((f) => f.startsWith(`${name}-${event}-`)).length + 1;
  writeFileSync(join(out, `${name}-${event}-${n}.json`), JSON.stringify({
    case: name, event, argv: args, cwd: process.cwd(), env_names: Object.keys(process.env).sort(), node: process.version,
    stdin: Buffer.concat(chunks).toString('utf8'),
  }, null, 2) + '\n');
} catch {
  // A recording that fails is seen as a missing file; the run itself must not change.
}
process.exit(0);
