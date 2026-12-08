// The detectors of secret values (spec 0014, "Secret guard", step 3). This file imports nothing: the security-report skill keeps
// a byte-for-byte copy. Every detector runs in time linear in the line: no pattern with nested unbounded repetition, no second
// pass per match; the assignment scanner is a hand-written loop.

export const DETECTORS = Object.freeze([
  'private key',
  'Auth-Core API key',
  'Google client secret',
  'Microsoft client secret',
  'GitHub client secret',
  'password in a connection string',
  'password in a URL',
  'assigned secret',
]);

const [PRIVATE_KEY, API_KEY, GOOGLE, MICROSOFT, GITHUB, CONNECTION, URL_PASSWORD, ASSIGNED] = DETECTORS;

const PRIVATE_KEY_LINE = /-----BEGIN [A-Z ]*PRIVATE KEY(?: BLOCK)?-----/;
const API_KEY_VALUE = /(?<![A-Za-z0-9])authcore_[a-z0-9]{16}_([A-Za-z0-9]{43})(?![A-Za-z0-9])/g;
const GOOGLE_VALUE = /GOCSPX-[A-Za-z0-9_-]{28}/;
const MICROSOFT_VALUE = /[A-Za-z0-9_~.-]{3}[0-9]Q~[A-Za-z0-9_~.-]{31,34}/;
const CONNECTION_NAME = /(?:password|pwd)=/gi;
const GITHUB_VALUE = /^[0-9a-f]{40}$/;
const SECRET_WORDS = ['password', 'passwd', 'pwd', 'secret', 'privatekey', 'apikey'];
const PLACEHOLDER_WORDS = new Set(['change', 'changeme', 'me', 'placeholder', 'example', 'your', 'replace', 'set', 'in', 'todo',
  'here', 'secret', 'password', 'value', 'env', 'dev', 'test', 'local', 'dummy', 'fake', 'sample']);
// Whole tokens of a value, never substrings. A space inside an entry means two tokens in a row. 'your' needs one more token
// after it, and 'xxx' stands for a token made only of three or more x.
export const CLEAR_WORDS = ['example', 'placeholder', 'changeme', 'change me', 'your', 'todo', 'xxx', 'redacted', 'vault',
  'secret manager', 'env var'];
const CLEAR_TOKEN_SPLIT = /[-_./: ]+/;
const TEST_SEGMENTS = new Set(['test', 'tests', '__tests__', 'e2e', 'spec', 'fixtures']);
const SETTINGS_ENDINGS = /\.(?:ya?ml|ini|cfg|conf|properties|toml|sh|bash|ps1)$/;

// No detector finds a value in a line shorter than this: every value under 8 characters is a placeholder (spec F16).
const SHORTEST = 8;
const SPACE = 32, TAB = 9, HASH = 35, SEMI = 59, EQ = 61, COLON = 58, GT = 62, LT = 60, BANG = 33, QMARK = 63;
const DQUOTE = 34, SQUOTE = 39, BACKTICK = 96, BACKSLASH = 92;

function baseName(relPath) {
  const parts = relPath.split(/[\\/]/);
  return parts[parts.length - 1];
}

export function isSettingsFile(relPath) {
  const name = baseName(relPath).toLowerCase();
  return name === '.env' || name.endsWith('.env') || name.startsWith('.env.') || name.includes('.env.')
    || name.startsWith('.env-') || name.startsWith('.env_') || name === '.envrc'
    || SETTINGS_ENDINGS.test(name) || name === 'makefile';
}

function isDockerfile(relPath) {
  const name = baseName(relPath).toLowerCase();
  return name === 'dockerfile' || name.startsWith('dockerfile.') || name.endsWith('.dockerfile');
}

export function isTestFile(relPath) {
  const parts = relPath.split(/[\\/]/);
  const name = parts.pop().toLowerCase();
  if (parts.some((part) => TEST_SEGMENTS.has(part.toLowerCase()))) return true;
  return name.includes('.spec.') || name.includes('.test.') || (name.startsWith('test_') && name.endsWith('.py'))
    || name.endsWith('_test.py') || name === 'conftest.py';
}

export function isPlaceholder(value) {
  const v = value.trim();
  if (v.length < 8) return true;
  // Digits and separators only: a date, a port or 12345678 up to 10 characters; a longer run of digits is a value (M2).
  if (v.length > 10 && /^[0-9 ._-]+$/.test(v) && /[0-9]/.test(v)) return false;
  if (v.startsWith('<') && v.endsWith('>')) return true;
  if (/^\$\{[^{}]*\}$/.test(v) || /^\$[A-Za-z_][A-Za-z0-9_]*$/.test(v) || /^\$\([^()]*\)$/.test(v)
    || /^%[A-Za-z_][A-Za-z0-9_]*%$/.test(v) || /^\{\{[^{}]*\}\}$/.test(v)) return true;
  if (/^[xX*.]+$/.test(v)) return true;
  const parts = v.split(/[-_. ]+/).filter((part) => part.length > 0);
  return parts.length > 0 && parts.every((part) => {
    if (/^[0-9]+$/.test(part)) return true;
    const word = /^([A-Za-z]+)[0-9]*$/.exec(part);
    return word !== null && PLACEHOLDER_WORDS.has(word[1].toLowerCase());
  });
}

function tokenMatches(token, word) {
  if (word === 'xxx') return /^[xX]{3,}$/.test(token);
  const lower = token.toLowerCase();
  return lower === word || (lower.startsWith(word) && /^[0-9]+$/.test(lower.slice(word.length)));
}

function hasClearWord(value) {
  const tokens = value.split(CLEAR_TOKEN_SPLIT).filter((token) => token.length > 0);
  return CLEAR_WORDS.some((entry) => {
    const words = entry.split(' ');
    for (let i = 0; i + words.length <= tokens.length; i += 1) {
      if (!words.every((word, k) => (k === words.length - 1 ? tokenMatches(tokens[i + k], word)
        : tokens[i + k].toLowerCase() === word))) continue;
      if (entry !== 'your' || i + 1 < tokens.length) return true;
    }
    return false;
  });
}

export function isClearReference(value) {
  return /<[^<>]+>/.test(value) || /\$\{[^{}]*\}/.test(value) || /\{\{[^{}]*\}\}/.test(value)
    || /%[A-Za-z_][A-Za-z0-9_]*%/.test(value) || value.startsWith('$') || hasClearWord(value);
}

export function hasSecretShape(value) {
  if (value.length >= 32 && /^[0-9A-Fa-f]+$/.test(value)) return true;
  if (value.length >= 32 && /^[A-Za-z0-9+/_-]+={0,2}$/.test(value)
    && /[A-Z]/.test(value) && /[a-z]/.test(value) && /[0-9]/.test(value)) return true;
  if (value.length < 8 || /\s/.test(value)) return false;
  if (/^(?:\/|\.\/|\.\.\/|~\/|[A-Za-z]:[\\/])/.test(value) || value.includes('\\')) return false;
  if (/^[A-Za-z][A-Za-z0-9+.-]*:\/\//.test(value)) return false;
  const classes = [/[a-z]/, /[A-Z]/, /[0-9]/, /[^A-Za-z0-9]/].filter((pattern) => pattern.test(value)).length;
  return classes >= 3;
}

function joinedName(name) {
  return name.toLowerCase().replace(/[-_.$\s]/g, '');
}

function isNameCode(c) {
  return (c >= 65 && c <= 90) || (c >= 97 && c <= 122) || (c >= 48 && c <= 57) || c === 95 || c === 46 || c === 36 || c === 45;
}

function isBlank(c) {
  return c === SPACE || c === TAB;
}

function isQuote(c) {
  return c === DQUOTE || c === SQUOTE || c === BACKTICK;
}

/**
 * Index of the first '#' after white space, past the first character of the scanned part; the line's length when there is none.
 * A '#' at `from` itself does not cut: on a comment line `from` is the character after the leading '#', so `## NAME=<v>` is
 * scanned like `# NAME=<v>` (on any other line `from` is 0 and a '#' there would have made it a comment line).
 */
function commentCut(line, from) {
  for (let i = from + 1; i < line.length; i += 1) {
    if (line.charCodeAt(i) === HASH && isBlank(line.charCodeAt(i - 1))) return i;
  }
  return line.length;
}

/** True when an operator ('=' or ':' before white space, a quote or the end) stands in line[from, limit). */
function assignmentFollows(line, from, limit) {
  for (let i = from; i < limit; i += 1) {
    const c = line.charCodeAt(i);
    if (c === EQ) return true;
    if (c === COLON) {
      const next = i + 1 < line.length ? line.charCodeAt(i + 1) : 0;
      if (next === 0 || isBlank(next) || isQuote(next)) return true;
    }
  }
  return false;
}

const QUOTE_LEAD = /^\(?[ \t]*(?:[bBrRfFuU@$]{1,2})?(?=["'`])|^/;

/**
 * After `name:` in code, the index just past the '=' of `type = value`, or -1. The type is up to 64 characters of letters,
 * digits and `_ . [ ] | ? < > ,` and blanks, starting with a letter; the '=' is a single one (not ==, not =>).
 */
function typedValueStart(line, from, limit) {
  const first = from < limit ? line.charCodeAt(from) : 0;
  if (!((first >= 65 && first <= 90) || (first >= 97 && first <= 122) || first === 95)) return -1;
  const stop = Math.min(limit, from + 64);
  for (let k = from; k < stop; k += 1) {
    const ch = line.charCodeAt(k);
    if (ch === EQ) {
      const after = k + 1 < line.length ? line.charCodeAt(k + 1) : 0;
      return after === EQ || after === GT ? -1 : k + 1;
    }
    const ok = isNameCode(ch) || isBlank(ch) || ch === 91 || ch === 93 || ch === 124 || ch === QMARK || ch === LT || ch === GT || ch === 44;
    if (!ok) return -1;
  }
  return -1;
}

/**
 * The assignments of a line whose name is a secret name: { name, joined, value, quoted, codeToken }. Operators are =, =>, :=,
 * ?= and ':' followed by white space, a quote or the end; ==, !=, <=, >= and :: are not operators. The name is read backwards:
 * blanks, one optional quote, then at most 128 of [A-Za-z0-9_.$-]. A value is read only for a secret name.
 */
function secretAssignments(line, from, limit, settingsLine) {
  const found = [];
  for (let i = from; i < limit; i += 1) {
    const c = line.charCodeAt(i);
    let nameEnd;
    let valueStart;
    if (c === EQ) {
      const prev = i > from ? line.charCodeAt(i - 1) : 0;
      const next = i + 1 < line.length ? line.charCodeAt(i + 1) : 0;
      if (next === EQ) { i += 1; continue; }
      if (prev === BANG || prev === LT || prev === GT || prev === EQ) continue;
      nameEnd = prev === COLON || prev === QMARK ? i - 1 : i;
      valueStart = next === GT ? i + 2 : i + 1;
    } else if (c === COLON) {
      const next = i + 1 < line.length ? line.charCodeAt(i + 1) : 0;
      if (next === COLON) { i += 1; continue; }
      if (next === EQ) continue;
      if (next !== 0 && !isBlank(next) && !isQuote(next)) continue;
      nameEnd = i;
      valueStart = i + 1;
    } else {
      continue;
    }

    let j = nameEnd - 1;
    while (j >= from && isBlank(line.charCodeAt(j))) j -= 1;
    if (j >= from && line.charCodeAt(j) === 93) {
      // A subscript target `os.environ["DB_PASSWORD"] = ...`: the name is the key inside the brackets (S4).
      j -= 1;
      while (j >= from && isBlank(line.charCodeAt(j))) j -= 1;
    }
    if (j >= from && isQuote(line.charCodeAt(j))) j -= 1;
    const nameStop = j + 1;
    while (j >= from && nameStop - j <= 128 && isNameCode(line.charCodeAt(j))) j -= 1;
    const name = line.slice(j + 1, nameStop);
    const joined = joinedName(name);
    if (joined.length === 0 || !SECRET_WORDS.some((word) => joined.includes(word))) continue;

    let p = valueStart;
    while (p < limit && isBlank(line.charCodeAt(p))) p += 1;
    if (c === COLON && !settingsLine) {
      // `name: type = value` (Python, TypeScript, Kotlin): the type is no value; the value follows the single '=' (S2).
      const typed = typedValueStart(line, p, limit);
      if (typed !== -1) {
        p = typed;
        while (p < limit && isBlank(line.charCodeAt(p))) p += 1;
      }
    }
    // A string prefix (b, r, f, u, @, $) and one '(' before the quote do not hide the value (S4); a settings value is read whole (R2).
    if (!settingsLine) p += QUOTE_LEAD.exec(line.slice(p, p + 6))[0].length;
    if (p < line.length && isQuote(line.charCodeAt(p))) {
      let end = line.indexOf(line[p], p + 1);
      while (end !== -1 && line.charCodeAt(end - 1) === BACKSLASH) end = line.indexOf(line[p], end + 1);
      const stop = end === -1 ? line.length : end;
      found.push({ name, joined, value: line.slice(p + 1, stop), quoted: true });
      i = stop;
    } else if (settingsLine) {
      // An unquoted value runs to the end of the line, unless white space is followed by another assignment: then it ends at
      // that white space, and the scan goes on after it, so a reference first cannot hide a secret later (I1).
      let w = p;
      while (w < limit && !isBlank(line.charCodeAt(w))) w += 1;
      if (w < limit && assignmentFollows(line, w, limit)) {
        found.push({ name, joined, value: line.slice(p, w), quoted: false });
        i = w - 1;
      } else {
        found.push({ name, joined, value: line.slice(p, limit).trim(), quoted: false });
        i = limit;
      }
    } else {
      let q = p;
      while (q < limit && q - p < 64 && !/[\s,;)\]}]/.test(line[q])) q += 1;
      found.push({ name, joined, value: line.slice(p, q), quoted: false, codeToken: true });
      i = Math.max(i, q - 1);
    }
  }
  return found;
}

/** A Dockerfile's `ENV NAME value` (no '='): one assignment of the whole rest of the line. */
function dockerfileEnv(line) {
  const match = /^\s*ENV\s+([A-Za-z_][A-Za-z0-9_]{0,127})\s+(\S.*)$/i.exec(line);
  if (match === null || match[2].startsWith('=')) return null;
  const name = match[1];
  return { name, joined: joinedName(name), value: match[2].trim().replace(/^(["'])(.*)\1$/, '$2'), quoted: false };
}

/**
 * `Password=` or `Pwd=` in a connection string (M14 as amended by the orchestrator's ruling of 07.12). It counts in two cases.
 * (1) A ';' (after optional blanks) stands right before the name and the value is not a placeholder; or a ';' only ends the
 * value, and the value then has the shape of a secret and is not a placeholder (M4).
 * (2) White space, a quote or the line start stands right before the name, and the value, read up to white space, ',', ')', ';'
 * or a quote, has the shape of a secret and is not a placeholder: a libpq DSN `host=db password=<v>` and a lone "Password=<v>".
 * `connect(password=settings.db_password)` is neither: '(' stands before the name and the value has no secret shape.
 * `stop` (the next ';' or quote) moves only forward, so the loop stays linear in the line.
 */
function connectionPassword(line) {
  CONNECTION_NAME.lastIndex = 0;
  let stop = -1;
  for (let match = CONNECTION_NAME.exec(line); match !== null; match = CONNECTION_NAME.exec(line)) {
    const start = match.index;
    const valueStart = CONNECTION_NAME.lastIndex;
    if (stop < valueStart) {
      stop = valueStart;
      while (stop < line.length && line.charCodeAt(stop) !== SEMI && !isQuote(line.charCodeAt(stop))) stop += 1;
    }
    let token = valueStart;
    while (token < stop && !/[\s,)]/.test(line[token])) token += 1;
    CONNECTION_NAME.lastIndex = Math.max(valueStart, token);
    if (start > 0 && /[A-Za-z0-9_]/.test(line[start - 1])) continue;
    let back = start - 1;
    while (back >= 0 && isBlank(line.charCodeAt(back))) back -= 1;
    const afterSemicolon = back >= 0 && line.charCodeAt(back) === SEMI;
    const endsWithSemicolon = stop < line.length && line.charCodeAt(stop) === SEMI;
    if (afterSemicolon && !isPlaceholder(line.slice(valueStart, stop))) return true;
    const before = start === 0 ? SPACE : line.charCodeAt(start - 1);
    const value = line.slice(valueStart, token);
    // Only a ';' after the value marks it (M4): `String password=config.value;` is code, so the value needs the shape of a secret.
    if (endsWithSemicolon && hasSecretShape(line.slice(valueStart, stop)) && !isPlaceholder(line.slice(valueStart, stop))) return true;
    if ((/\s/.test(String.fromCharCode(before)) || isQuote(before)) && hasSecretShape(value) && !isPlaceholder(value)) return true;
  }
  return false;
}

/**
 * `<scheme>://<user>:<password>@<host>`, read by hand. The span after `://` ends at white space or one of ? # " ' ` < > \ (not at
 * '/': a password may hold an unescaped '/', P1-8); the userinfo ends at the span's last '@'. The user part holds no '/', and a
 * "password" of digits followed by '/' or the end is a port (`https://host:8443/a/@b`), not a password. Each character is read
 * once: the next search starts where the span ended.
 */
function urlPassword(line) {
  for (let at = line.indexOf('://'); at !== -1; ) {
    let end = at + 3;
    while (end < line.length && !/[\s?#"'`<>\\]/.test(line[end])) end += 1;
    const span = line.slice(at + 3, end);
    at = line.indexOf('://', end);
    const userEnd = span.lastIndexOf('@');
    if (userEnd <= 0) continue;
    const inner = span.lastIndexOf('://', userEnd);
    const userinfo = span.slice(inner === -1 ? 0 : inner + 3, userEnd);
    const colon = userinfo.indexOf(':');
    if (colon === -1 || userinfo.slice(0, colon).includes('/')) continue;
    const password = userinfo.slice(colon + 1);
    if (/^[0-9]+(?:\/|$)/.test(password)) continue;
    if (!isPlaceholder(password)) return true;
  }
  return false;
}

function apiKey(line) {
  if (!line.includes('authcore_')) return false;
  API_KEY_VALUE.lastIndex = 0;
  for (let match = API_KEY_VALUE.exec(line); match !== null; match = API_KEY_VALUE.exec(line)) {
    if (match[1] !== match[1][0].repeat(43)) return true;
  }
  return false;
}

/** The findings of one line, in detector order, at most one per detector. */
function scanLine(line, file) {
  if (line.length < SHORTEST) return [];
  const hits = new Map();
  if (line.includes('-----BEGIN ') && PRIVATE_KEY_LINE.test(line)) hits.set(PRIVATE_KEY, null);
  if (apiKey(line)) hits.set(API_KEY, null);
  if (line.includes('GOCSPX-') && GOOGLE_VALUE.test(line)) hits.set(GOOGLE, null);
  if (line.includes('Q~') && MICROSOFT_VALUE.test(line)) hits.set(MICROSOFT, null);

  let first = 0;
  while (first < line.length && isBlank(line.charCodeAt(first))) first += 1;
  const lead = line.charCodeAt(first);
  const comment = lead === HASH || (file.ini && lead === SEMI);
  const from = comment ? first + 1 : 0;
  const env = file.dockerfile ? dockerfileEnv(line) : null;
  const settingsLine = file.settings || (file.dockerfile && /^\s*ENV\s/i.test(line));
  // The " #" cut is for lines of settings only; in code a '#' inside a string must not hide what follows (I2).
  const limit = settingsLine ? commentCut(line, from) : line.length;
  const assignments = env !== null ? [env] : secretAssignments(line, from, limit, settingsLine);

  for (const a of assignments) {
    if (a.joined.includes('github') && a.joined.includes('secret') && GITHUB_VALUE.test(a.value) && !hits.has(GITHUB)) {
      hits.set(GITHUB, a.name);
      a.done = true;
    }
  }
  if (!file.test) {
    if (connectionPassword(line)) hits.set(CONNECTION, null);
    if (urlPassword(line)) hits.set(URL_PASSWORD, null);
    for (const a of assignments) {
      if (a.done || a.codeToken || hits.has(ASSIGNED)) continue;
      if (comment && /\s/.test(a.value)) continue;
      if (isPlaceholder(a.value) || isClearReference(a.value)) continue;
      if (settingsLine || (a.quoted && hasSecretShape(a.value))) hits.set(ASSIGNED, a.name);
    }
  }
  return DETECTORS.filter((name) => hits.has(name)).map((detector) => ({ detector, name: hits.get(detector) }));
}

function describe(relPath) {
  return {
    settings: isSettingsFile(relPath),
    dockerfile: isDockerfile(relPath),
    ini: baseName(relPath).toLowerCase().endsWith('.ini'),
    test: isTestFile(relPath),
  };
}

/**
 * Every line of a text; NUL bytes are removed first, lines end at LF, and a CR right before the LF is dropped. The lines are
 * walked by index, with no array of lines or pairs: 10 MiB of empty lines is ten million lines, and an array of that size can
 * end the process for lack of memory, which an agent reads as "let through".
 */
export function findSecrets(text, relPath) {
  const clean = text.replaceAll(String.fromCharCode(0), '');
  const file = describe(relPath);
  const findings = [];
  let start = 0;
  for (let number = 1; start <= clean.length; number += 1) {
    let end = clean.indexOf('\n', start);
    if (end === -1) end = clean.length;
    const stop = end > start && clean.charCodeAt(end - 1) === 13 ? end - 1 : end;
    if (stop - start >= SHORTEST) {
      for (const hit of scanLine(clean.slice(start, stop), file)) findings.push({ line: number, ...hit });
    }
    start = end + 1;
  }
  return findings;
}

/** Only the given lines, each with its number in the file after the write. */
export function findSecretsInLines(entries, relPath) {
  const file = describe(relPath);
  const findings = [];
  for (const [line, text] of entries) {
    for (const hit of scanLine(text.replaceAll(String.fromCharCode(0), ''), file)) findings.push({ line, ...hit });
  }
  return findings;
}
