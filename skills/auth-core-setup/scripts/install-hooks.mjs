// Installs the Auth-Core hooks into a project (spec 0014, ".auth-core/ and the hook installer"): copies the hooks, writes
// .auth-core/kit.json, merges the four tools' configurations, writes the AGENTS.md section and handles CLAUDE.md, asks Docker
// whether the image is on the machine, and ends with the hooks' self-test. Node 20 or newer; no dependency; no shell, except the
// fixed string "claude --version" through cmd.exe on Windows when claude is an npm shim (M4).
//   node install-hooks.mjs --project <root> --server-version <v> [--manifest <path>]... [--claude-hook-form exec|shell] [--claude-md add] [--keep-image]
// Exit 0: done. 1: a file it must not overwrite blocked part of it. 2: wrong arguments, checked before anything is written.
import { existsSync, mkdirSync, readFileSync, readdirSync, realpathSync, renameSync, rmSync, statSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { delimiter, dirname, isAbsolute, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { spawn } from 'node:child_process';
import { CONFIG_FILES, TOOLS } from './hooks/hook-io.mjs';
import { BACKSLASH, IMAGE_RULE, realpathNearest, resolveInside, selfTest } from './hooks/project.mjs';

const HERE = dirname(fileURLToPath(import.meta.url));
const SKILL = dirname(HERE);
const HOOKS = join(HERE, 'hooks');
const TEMPLATES = { claude: 'claude-settings.json', codex: 'codex-hooks.json', copilot: 'copilot-hooks.json', cursor: 'cursor-hooks.json' };
const END = '<!-- auth-core:end -->';
const ONFAILURE_FROM = [2, 1, 295];
const UNREACHABLE = /cannot connect to the docker daemon|is the docker daemon running|error during connect/i;
const USAGE = 'usage: node install-hooks.mjs --project <root> --server-version <v> [--manifest <path>]... [--claude-hook-form exec|shell] [--claude-md add] [--keep-image]';
// A rooted absolute path. On Windows a path like \tools is "absolute" to Node but resolves against the current drive, so a
// drive letter with a separator, or a UNC prefix, is required there (T6-M7).
const rooted = (path) => isAbsolute(path) && (process.platform !== 'win32' || /^([A-Za-z]:[\\/]|[\\/]{2})/.test(path));
const same = (a, b) => (process.platform === 'win32' ? a.toLowerCase() === b.toLowerCase() : a === b);

class UsageError extends Error {}

function parseArgs(argv) {
  const options = { manifests: [], form: 'exec', claudeMd: false, keepImage: false };
  for (let i = 0; i < argv.length; i += 1) {
    const flag = argv[i];
    const value = () => {
      const next = argv[i + 1];
      if (next === undefined || next.startsWith('--')) throw new UsageError(`${flag} needs a value`);
      i += 1;
      return next;
    };
    if (flag === '--project') options.project = value();
    else if (flag === '--server-version') options.serverVersion = value();
    else if (flag === '--manifest') options.manifests.push(value());
    else if (flag === '--claude-hook-form') {
      options.form = value();
      if (options.form !== 'exec' && options.form !== 'shell') throw new UsageError('--claude-hook-form is exec or shell');
    } else if (flag === '--claude-md') {
      if (value() !== 'add') throw new UsageError('--claude-md takes only add');
      options.claudeMd = true;
    } else if (flag === '--keep-image') options.keepImage = true;
    else throw new UsageError(`unknown argument ${flag}`);
  }
  if (!options.project || !options.serverVersion) throw new UsageError('--project and --server-version are required');
  return options;
}

/**
 * A manifest path: relative, no "..", resolving inside the root (a link that leaves the project is refused), and only the
 * characters of MANIFEST_CHARS. The path goes into AGENTS.md, which agents read as instructions, and into the command
 * `node .auth-core/hooks/manifest-check.mjs --check <path>`: a newline, a backtick, `$(`, a quote or a space could turn it into
 * an instruction or a second command (P2-3).
 */
const MANIFEST_CHARS = /^[A-Za-z0-9._/-]+$/;
function manifestEntry(root, path) {
  const bad = path === '' || isAbsolute(path) || /^[A-Za-z]:/.test(path) || path.split(/[\\/]/).includes('..');
  const inside = bad ? null : resolveInside(root, path, root);
  if (inside === null || inside.rel === '') throw new UsageError(`--manifest ${JSON.stringify(path)} leaves the project`);
  const clean = path.split(BACKSLASH).join('/').replace(/\/{2,}/g, '/').replace(/^(\.\/)+/, '');
  if (!MANIFEST_CHARS.test(clean)) {
    throw new UsageError(`--manifest ${JSON.stringify(path)} may hold only letters, digits, '.', '_', '-' and '/'`);
  }
  // A leading '-' would read as an option in `manifest-check.mjs --check <path>`; a trailing '/' names a folder (T6-M6).
  if (clean.startsWith('-') || clean.endsWith('/')) {
    throw new UsageError(`--manifest ${JSON.stringify(path)} must not start with '-' or end with '/'`);
  }
  return clean;
}

function kitVersion() {
  const text = readFileSync(join(SKILL, 'SKILL.md'), 'utf8');
  const match = /^\s*auth-core-version:\s*"?([^"\s]+)"?\s*$/m.exec(text);
  if (match === null) throw new Error('SKILL.md holds no metadata.auth-core-version');
  return match[1];
}

/**
 * Starts a program without a shell; resolves with what it printed, or { error } / { timeout }. Never waits past the limit.
 * verbatim: the arguments go to the program as written (cmd.exe's own quoting, used by claudeVersion only).
 */
function runFor(command, args, limitMs, cwd, verbatim = false) {
  return new Promise((resolvePromise) => {
    let stdout = '';
    let stderr = '';
    let done = false;
    let child = null;
    let timer = null;
    const end = (result) => {
      if (done) return;
      done = true;
      clearTimeout(timer);
      child?.stdout?.destroy();
      child?.stderr?.destroy();
      child?.unref();
      resolvePromise({ stdout, stderr, ...result });
    };
    try {
      child = spawn(command, args, { cwd, stdio: ['ignore', 'pipe', 'pipe'], windowsHide: true, windowsVerbatimArguments: verbatim });
    } catch (error) {
      end({ error });
      return;
    }
    timer = setTimeout(() => { child.kill(); end({ timeout: true }); }, limitMs);
    child.stdout.setEncoding('utf8').on('data', (chunk) => { stdout += chunk; });
    child.stderr.setEncoding('utf8').on('data', (chunk) => { stderr += chunk; });
    child.on('error', (error) => end({ error }));
    child.on('close', (code) => end({ code }));
  });
}

/**
 * The full path of a program, found in the absolute folders of PATH only. An empty or relative PATH entry is skipped, so a
 * program planted in the project folder is never run (M4, P1-10). null: not found.
 */
export function onPath(names) {
  for (const entry of (process.env.PATH ?? '').split(delimiter)) {
    const folder = entry.replace(/^"(.*)"$/, '$1');
    if (folder === '' || !rooted(folder)) continue;
    for (const name of names) {
      const full = join(folder, name);
      try { if (statSync(full).isFile()) return full; } catch { /* not in this folder */ }
    }
  }
  return null;
}

/** cmd.exe by its full path: %ComSpec% when it is absolute, else System32 under %SystemRoot%. */
function comSpec() {
  const named = process.env.ComSpec ?? '';
  return rooted(named) ? named : join(process.env.SystemRoot ?? 'C:/Windows', 'System32', 'cmd.exe');
}

/**
 * claude --version, by the full path found on PATH and started in the temp folder, never in the project (M4, P1-10). A .exe or a
 * POSIX program runs without a shell. A .cmd shim (npm's claude.cmd) needs cmd.exe: the command line is the quoted full path and
 * the fixed argument --version, nothing from the payload or the project. A path with %, ! or " (which cmd.exe would expand or end
 * the quote on) or a control character is not run. null: unknown.
 */
async function claudeVersion() {
  const windows = process.platform === 'win32';
  const full = onPath(windows ? ['claude.exe', 'claude.cmd'] : ['claude']);
  let result = { code: null, stdout: '' };
  if (full !== null && (!windows || full.toLowerCase().endsWith('.exe'))) {
    result = await runFor(full, ['--version'], 5000, tmpdir());
  } else if (full !== null && !/[%!"\u0000-\u001f]/.test(full)) {
    result = await runFor(comSpec(), ['/d', '/s', '/c', `""${full}" --version"`], 5000, tmpdir(), true);
  }
  const match = result.code === 0 ? /(\d+)\.(\d+)\.(\d+)/.exec(result.stdout) : null;
  return match === null ? null : match.slice(1, 4).map(Number);
}

const atLeast = (version, floor) => {
  for (let i = 0; i < 3; i += 1) if (version[i] !== floor[i]) return version[i] > floor[i];
  return true;
};

async function atGitRoot(root) {
  const result = await runFor('git', ['rev-parse', '--show-toplevel'], 10_000, root);
  if (result.code !== 0) return false;
  try { return same(realpathNearest(result.stdout.trim()), root); } catch { return false; }
}

function dockerCommand() {
  const named = process.env.AUTH_CORE_DOCKER;
  if (!named) return ['docker'];
  const list = JSON.parse(named);
  if (!Array.isArray(list) || list.length === 0 || !list.every((part) => typeof part === 'string')) throw new TypeError('AUTH_CORE_DOCKER');
  return list;
}

/** The image line, or null when the image is on the machine (read by the rules of the manifest check, step 3). */
async function imageLine(image) {
  const [program, ...prefix] = dockerCommand();
  const result = await runFor(program, [...prefix, 'image', 'inspect', '--format', '{{.Id}}', image], 30_000);
  if (result.code === 0) return null;
  // The image name is the project's own public name on GHCR (README), not a personal or third-party name (P3-9).
  const fetch = image.startsWith('ghcr.io/mckcieply/auth-core:') ? `run: docker pull ${image}` : `build or pull ${image} yourself`;
  const unreachable = result.error?.code === 'ENOENT' || result.timeout
    || result.stderr.split(/\r?\n/).some((line) => !line.startsWith('invalid: ') && !line.startsWith('error: ') && UNREACHABLE.test(line));
  return unreachable ? `Docker is not available; when it is, ${fetch}` : `image ${image} is not on this machine; ${fetch}`;
}

/**
 * A writer that writes rel only when its bytes change and records the created/changed line. It refuses (returns false and
 * records rel) a file whose real path, or the real path of its nearest existing folder, leaves the root: a `.claude`,
 * `.codex`, `.cursor`, `.github` or `.auth-core` that is a link out of the project is never written through (P2-5).
 */
function makePut(fileLines, refused) {
  return function put(root, rel, bytes) {
    const file = join(root, ...rel.split('/'));
    if (resolveInside(root, file, root) === null) {
      if (!refused.includes(rel)) refused.push(rel);
      return false;
    }
    const exists = existsSync(file);
    const data = Buffer.isBuffer(bytes) ? bytes : Buffer.from(bytes, 'utf8');
    if (exists && Buffer.compare(readFileSync(file), data) === 0) return true;
    mkdirSync(dirname(file), { recursive: true });
    // Written beside the file and renamed over it, so a kill or a full disk never leaves a user's config truncated (T6-M1).
    const temp = `${file}.auth-core-tmp`;
    try {
      // A link planted at the temp path is removed, never followed, and 'wx' (O_EXCL) never follows one either (S1).
      rmSync(temp, { force: true });
      writeFileSync(temp, data, { flag: 'wx' });
      renameSync(temp, file);
    } catch (error) {
      rmSync(temp, { force: true });
      throw error;
    }
    fileLines.push(`${exists ? 'changed' : 'created'} ${rel}`);
    return true;
  };
}

function template(tool, { form, onFailure, gitRoot }) {
  const t = JSON.parse(readFileSync(join(SKILL, 'assets', 'hook-configs', TEMPLATES[tool]), 'utf8'));
  const inner = (event) => t.hooks[event].flatMap((group) => group.hooks ?? []);
  if (tool === 'claude') {
    for (const hook of [...inner('PreToolUse'), ...inner('PostToolUse')]) {
      const script = hook.args[0].split('/').pop();
      if (form === 'shell') {
        hook.command = `node "$CLAUDE_PROJECT_DIR/.auth-core/hooks/${script}" --tool claude`;
        delete hook.args;
      }
      if (script === 'secret-guard.mjs' && onFailure) hook.onFailure = 'block';
    }
  }
  if (tool === 'codex' && !gitRoot) {
    for (const hook of [...inner('PreToolUse'), ...inner('PostToolUse')]) {
      hook.command = hook.command.replace(/^node "\$\(git rev-parse --show-toplevel\)\/(\.auth-core\/hooks\/[a-z-]+\.mjs)"/, 'node $1');
    }
  }
  return t;
}

const isObject = (value) => value !== null && typeof value === 'object' && !Array.isArray(value);
// An Auth-Core hook runs one of our two scripts from .auth-core/hooks/; backslashes are read as slashes (T6-M4).
const OUR_SCRIPT = /\.auth-core\/hooks\/(secret-guard|manifest-check)\.mjs/;
const ourHook = (hook) => isObject(hook) && OUR_SCRIPT.test(JSON.stringify([hook.command, hook.args]).split(BACKSLASH + BACKSLASH).join('/'));
const ours = (entry) => ourHook(entry) || (isObject(entry) && Array.isArray(entry.hooks) && entry.hooks.some(ourHook));

/** The merged configuration, or null when the file's JSON has a shape the merge must not touch. */
function merge(existing, wanted) {
  if (!isObject(existing) || (existing.hooks !== undefined && !isObject(existing.hooks))) return null;
  const merged = structuredClone(existing);
  for (const [key, value] of Object.entries(wanted)) if (key !== 'hooks' && !(key in merged)) merged[key] = value;
  merged.hooks ??= {};
  for (const [event, entries] of Object.entries(wanted.hooks)) {
    const list = merged.hooks[event] ?? [];
    if (!Array.isArray(list)) return null;
    const result = [];
    let placed = false;
    for (const entry of list) {
      if (!ours(entry)) { result.push(entry); continue; }
      // The user's own hooks inside an entry of ours stay; only our hooks are replaced.
      const rest = Array.isArray(entry.hooks) ? entry.hooks.filter((hook) => !ourHook(hook)) : [];
      if (rest.length > 0) result.push({ ...entry, hooks: rest });
      if (!placed) { result.push(...entries); placed = true; }
    }
    if (!placed) result.push(...entries);
    merged.hooks[event] = result;
  }
  return merged;
}

/** Merges one tool's configuration; a string (the cause) when the file is left alone, 'outside' when a link leads it out of the project. */
function mergeConfig(root, tool, wanted, put) {
  const rel = CONFIG_FILES[tool];
  const file = join(root, ...rel.split('/'));
  if (resolveInside(root, file, root) === null) return 'outside';
  if (!existsSync(file)) return put(root, rel, JSON.stringify(wanted, null, 2) + '\n');
  let text;
  try { text = readFileSync(file, 'utf8'); } catch { return 'cannot be read'; }
  const bom = text.charCodeAt(0) === 0xFEFF ? text[0] : '';
  text = text.slice(bom.length);
  let existing;
  try { existing = JSON.parse(text); } catch { return 'is not valid JSON'; }
  const merged = merge(existing, wanted);
  if (merged === null) return 'has a hooks entry of another shape';
  if (JSON.stringify(merged) === JSON.stringify(existing)) return true;
  const eol = text.includes('\r\n') ? '\r\n' : '\n';
  const indent = /\n([ \t]+)\S/.exec(text)?.[1] ?? '  ';
  const final = /\r?\n$/.test(text) ? eol : '';
  return put(root, rel, bom + JSON.stringify(merged, null, indent).split('\n').join(eol) + final);
}

/** The project file of Claude settings that sets disableAllHooks to true, or null: Claude Code then runs no hook at all (S8). */
function hooksTurnedOff(root) {
  for (const rel of ['.claude/settings.json', '.claude/settings.local.json']) {
    try {
      if (JSON.parse(readFileSync(join(root, ...rel.split('/')), 'utf8').replace(/^\uFEFF/, ''))?.disableAllHooks === true) return rel;
    } catch { /* absent or not JSON: the merge reports it */ }
  }
  return null;
}

function toolLines(tool, { version, onFailure, gitRoot, root }) {
  const shown = version === null ? 'unknown' : version.join('.');
  switch (tool) {
    case 'claude': return [onFailure ? `claude: nothing to do (Claude Code ${shown})`
      : `claude: Claude Code ${shown} lets a write through when the guard cannot start (no node, a timeout); update to 2.1.295 or later and run the setup again`];
    case 'codex': return ['codex: run /hooks in Codex and trust the project\'s hooks (not verified yet)',
      ...(gitRoot ? [] : [`codex: start Codex in ${root}; started elsewhere the hooks do not find their scripts (not verified yet)`])];
    case 'copilot': return ['copilot: VS Code runs workspace hooks only in a trusted workspace (not verified yet)',
      ...(gitRoot ? [] : ['copilot: the Copilot CLI and cloud agent read .github/hooks/ at the repository root only, so they run no hooks in this project (not verified yet)'])];
    default: return ['cursor: nothing to do (not verified yet)'];
  }
}

function agentsSection(server, manifest) {
  const text = readFileSync(join(SKILL, 'references', 'agents-section.md'), 'utf8').replace(/\r\n/g, '\n');
  const block = /```markdown\n([\s\S]*?)\n```/.exec(text);
  if (block === null) throw new Error('references/agents-section.md holds no markdown block');
  // Function replacers: a string replacement would read `$&`, `$$` or `$\`` in the value as patterns (P2-4).
  return block[1].replaceAll('<server_version>', () => server).replaceAll('<manifest path>', () => manifest);
}

/** true: done; false: AGENTS.md holds one marker without the other (left alone); 'unreadable': it cannot be read (left alone). */
function writeAgents(root, section, put) {
  const file = join(root, 'AGENTS.md');
  if (!existsSync(file)) { put(root, 'AGENTS.md', section + '\n'); return true; }
  let text;
  try { text = readFileSync(file, 'utf8'); } catch { return 'unreadable'; }
  const eol = text.includes('\r\n') ? '\r\n' : '\n';
  const body = section.split('\n').join(eol);
  const begin = text.search(/^<!-- auth-core:begin/m);
  const end = begin === -1 ? text.indexOf(END) : text.indexOf(END, begin);
  if (begin === -1 && end === -1) {
    const lead = text === '' ? '' : (/\r?\n$/.test(text) ? eol : eol + eol);
    put(root, 'AGENTS.md', text + lead + body + eol);
    return true;
  }
  if (begin === -1 || end === -1) return false;
  put(root, 'AGENTS.md', text.slice(0, begin) + body + text.slice(end + END.length));
  return true;
}

/** true: the file cannot be read (left alone). */
function writeClaudeMd(root, add, put, otherLines) {
  const file = join(root, 'CLAUDE.md');
  if (!existsSync(file)) { put(root, 'CLAUDE.md', '@AGENTS.md\n'); return false; }
  let text;
  try { text = readFileSync(file, 'utf8'); } catch {
    otherLines.push('skipped CLAUDE.md: it cannot be read; fix the file and run the setup again');
    return true;
  }
  if (text.split(/\r?\n/).some((line) => line.trim() === '@AGENTS.md')) return false;
  if (!add) { otherLines.push('skipped CLAUDE.md: it does not import AGENTS.md'); return false; }
  const eol = text.includes('\r\n') ? '\r\n' : '\n';
  put(root, 'CLAUDE.md', text + (text === '' || /\r?\n$/.test(text) ? '' : eol) + '@AGENTS.md' + eol);
  return false;
}

async function install(argv) {
  let options;
  let root;
  let server;
  let image;
  let manifests;
  try {
    options = parseArgs(argv);
    const project = resolve(options.project);
    if (!existsSync(project) || !statSync(project).isDirectory()) throw new UsageError(`--project ${options.project} is not a folder`);
    root = realpathNearest(project);
    server = options.serverVersion.replace(/^v/, '');
    // The project's own public image name (P3-9).
    image = `ghcr.io/mckcieply/auth-core:${server}`;
    if (!IMAGE_RULE.test(image)) throw new UsageError(`--server-version ${options.serverVersion} cannot name an image`);
    manifests = options.manifests.map((path) => manifestEntry(root, path));
  } catch (error) {
    if (!(error instanceof UsageError)) throw error;
    process.stderr.write(`install-hooks: ${error.message}\n${USAGE}\n`);
    return 2;
  }

  const fileLines = [];
  const otherLines = [];
  const refused = [];
  const put = makePut(fileLines, refused);
  let blocked = false;

  for (const name of readdirSync(HOOKS).filter((n) => n.endsWith('.mjs')).sort()) put(root, `.auth-core/hooks/${name}`, readFileSync(join(HOOKS, name)));

  let previous = [];
  let oldImage = null;
  let unreadable = false;
  try {
    const old = JSON.parse(readFileSync(join(root, '.auth-core', 'kit.json'), 'utf8'));
    if (Array.isArray(old?.manifests)) previous = old.manifests.filter((entry) => typeof entry === 'string');
    if (typeof old?.image === 'string') oldImage = old.image;
  } catch { unreadable = true; /* no usable kit.json yet */ }
  if (options.keepImage) {
    // The old value is checked by the image rule and never printed: kit.json may hold hostile text.
    if (oldImage !== null && IMAGE_RULE.test(oldImage)) image = oldImage;
    else if (unreadable) otherLines.push(`skipped --keep-image: .auth-core/kit.json could not be read; wrote ${image}`);
    else otherLines.push(`skipped --keep-image: .auth-core/kit.json names no valid image; wrote ${image}`);
  }
  const kept = [];
  for (const entry of [...previous, ...manifests]) {
    try {
      const clean = manifestEntry(root, entry);
      if (!kept.some((k) => same(k, clean))) kept.push(clean);
    } catch { /* an old entry that leaves the project is dropped */ }
  }
  const kit = { kit_version: kitVersion(), server_version: server, image, manifests: kept };
  put(root, '.auth-core/kit.json', JSON.stringify(kit, null, 2) + '\n');

  const version = await claudeVersion();
  const onFailure = version !== null && atLeast(version, ONFAILURE_FROM);
  const gitRoot = await atGitRoot(root);
  const configured = [];
  const tools = [];
  for (const tool of TOOLS) {
    const merged = mergeConfig(root, tool, template(tool, { form: options.form, onFailure, gitRoot }), put);
    if (merged === true) {
      configured.push(tool);
      const off = tool === 'claude' ? hooksTurnedOff(root) : null;
      if (off !== null) {
        blocked = true;
        tools.push(`claude: hooks are turned off by disableAllHooks in ${off}; the guard does not run`);
        continue;
      }
      tools.push(...toolLines(tool, { version, onFailure, gitRoot, root }));
    } else if (merged === 'outside' || refused.includes(CONFIG_FILES[tool])) {
      blocked = true;
      tools.push(`${tool}: ${CONFIG_FILES[tool]} leads out of the project through a link; left alone, so ${tool} runs no Auth-Core hooks. Replace the link with a folder and run the setup again.`);
    } else {
      blocked = true;
      tools.push(`${tool}: ${CONFIG_FILES[tool]} ${merged}; left alone, so ${tool} runs no Auth-Core hooks. Fix the file and run the setup again.`);
    }
  }

  // The section names the first manifest given in this run, else the oldest one kept in kit.json (T6-M5).
  const written = writeAgents(root, agentsSection(server, manifests[0] ?? kept[0] ?? 'auth.yaml'), put);
  if (written === false) {
    blocked = true;
    otherLines.push('skipped AGENTS.md: it holds an auth-core marker without its partner; fix the file and run the setup again');
  } else if (written === 'unreadable') {
    blocked = true;
    otherLines.push('skipped AGENTS.md: it cannot be read; fix the file and run the setup again');
  }
  if (writeClaudeMd(root, options.claudeMd, put, otherLines)) blocked = true;
  for (const rel of refused.filter((r) => !Object.values(CONFIG_FILES).includes(r))) {
    blocked = true;
    otherLines.push(`refused ${rel}: it leads out of the project through a link; nothing written there`);
  }

  const out = [...fileLines, ...otherLines, ...tools];
  const line = await imageLine(image);
  if (line !== null) out.push(line);
  // Files behind a refused link are not ours: the self-test must not run them (T6-M3).
  out.push(refused.some((rel) => rel.startsWith('.auth-core/')) ? 'hooks self-test: skipped (a refused .auth-core path)'
    : await selfTest(root, configured, join(root, '.auth-core', 'hooks')));
  process.stdout.write(out.join('\n') + '\n');
  return blocked ? 1 : 0;
}

// Run only as the entry point, so a test can import onPath (T6-I1). Real paths are compared: Node resolves the main module
// through links, so a skill folder that is a symlink or a junction has a different argv[1] than import.meta.url (T6-R1).
function isEntryPoint() {
  if (!process.argv[1]) return false;
  try {
    return same(realpathSync(fileURLToPath(import.meta.url)), realpathSync(resolve(process.argv[1])));
  } catch {
    return false;
  }
}

if (isEntryPoint()) {
  install(process.argv.slice(2)).then(
    (code) => { process.exitCode = code; },
    (error) => { process.stderr.write(`install-hooks: failed (${error?.code ?? error?.name ?? 'Error'})\n`); process.exitCode = 1; },
  );
}
