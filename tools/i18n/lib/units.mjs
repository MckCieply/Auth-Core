// Units of spec 0019 ("Units"): a document unit is one file of a document set; a catalog unit is one string leaf of a catalog,
// by its JSON Pointer (RFC 6901). Non-string leaves of the English catalog are problems, never units.
import { existsSync, statSync, readdirSync } from 'node:fs';
import { join, relative, sep } from 'node:path';
import { matchGlob } from './glob.mjs';
import { readText } from './text.mjs';
import { abs, targetOf } from './config.mjs';

export function escapeKey(key) {
  return String(key).replaceAll('~', '~0').replaceAll('/', '~1');
}

export function unescapeKey(token) {
  return token.replaceAll('~1', '/').replaceAll('~0', '~');
}

export function kindOf(value) {
  if (value === null) return 'null';
  if (Array.isArray(value)) return 'an array';
  if (typeof value === 'object') return 'an object';
  return 'a ' + typeof value;
}

export function walkCatalog(value, pointer = '', out = []) {
  if (Array.isArray(value)) {
    value.forEach((item, index) => walkCatalog(item, pointer + '/' + index, out));
  } else if (value !== null && typeof value === 'object') {
    for (const key of Object.keys(value)) walkCatalog(value[key], pointer + '/' + escapeKey(key), out);
  } else {
    out.push({ pointer, value });
  }
  return out;
}

export function nonStringCause(pointer, value) {
  return `catalog, the value at ${pointer} is ${kindOf(value)}, only strings are allowed`;
}

export function getPointer(value, pointer) {
  if (pointer === '') return { found: true, value };
  if (pointer[0] !== '/') return { found: false };
  let current = value;
  for (const token of pointer.slice(1).split('/').map(unescapeKey)) {
    if (Array.isArray(current)) {
      if (!/^(0|[1-9]\d*)$/.test(token) || Number(token) >= current.length) return { found: false };
      current = current[Number(token)];
    } else if (current !== null && typeof current === 'object') {
      if (!Object.hasOwn(current, token)) return { found: false };
      current = current[token];
    } else {
      return { found: false };
    }
  }
  return { found: true, value: current };
}

function walkFiles(dir, prefix, skipFolders) {
  const out = [];
  for (const entry of readdirSync(dir, { withFileTypes: true })) {
    const rel = prefix + entry.name;
    if (entry.isDirectory()) {
      if (!skipFolders.has(entry.name)) out.push(...walkFiles(join(dir, entry.name), rel + '/', skipFolders));
    } else if (entry.isFile()) {
      out.push(rel);
    }
  }
  return out;
}

function isFile(file) {
  return existsSync(file) && statSync(file).isFile();
}

function selected(set, rel) {
  return set.include.some((glob) => matchGlob(glob, rel)) && !set.exclude.some((glob) => matchGlob(glob, rel));
}

// The English files of a document set, relative to its source folder; folders named like a target locale are skipped.
export function listDocumentFiles(config, set) {
  const base = abs(config, set.source);
  if (!existsSync(base) || !statSync(base).isDirectory()) {
    throw new Error(`${config.file}: set "${set.name}": the source folder ${set.source} does not exist`);
  }
  return walkFiles(base, '', new Set(config.targets)).filter((rel) => selected(set, rel)).sort();
}

// The files of a document set in one target locale, relative to the locale's folder; [] when the folder does not exist.
export function listTargetFiles(config, set, locale) {
  const base = abs(config, targetOf(set, locale));
  if (!existsSync(base) || !statSync(base).isDirectory()) return [];
  return walkFiles(base, '', new Set(config.targets)).filter((rel) => selected(set, rel)).sort();
}

// Reads each file once. text(file) is the normalised text or null; json(file) is { ok: true, value },
// { ok: false, missing: true } or { ok: false, missing: false, message }.
export function createFileCache() {
  const texts = new Map();
  const jsons = new Map();
  function text(file) {
    if (!texts.has(file)) texts.set(file, isFile(file) ? readText(file) : null);
    return texts.get(file);
  }
  function json(file) {
    if (!jsons.has(file)) {
      const content = text(file);
      let result;
      if (content === null) {
        result = { ok: false, missing: true };
      } else {
        try {
          result = { ok: true, value: JSON.parse(content) };
        } catch (error) {
          result = { ok: false, missing: false, message: error.message };
        }
      }
      jsons.set(file, result);
    }
    return jsons.get(file);
  }
  return { text, json };
}

export function listUnits(config, cache) {
  const units = [];
  const problems = [];
  for (const set of config.sets) {
    if (set.kind === 'document') {
      for (const rel of listDocumentFiles(config, set)) units.push({ id: `${set.name}:${rel}`, set, key: rel });
      continue;
    }
    const where = `${config.file}: set "${set.name}": the catalog ${set.source}`;
    const json = cache.json(abs(config, set.source));
    if (!json.ok && json.missing) throw new Error(`${where} does not exist`);
    if (!json.ok) throw new Error(`${where} is not JSON (${json.message})`);
    if (json.value === null || typeof json.value !== 'object') throw new Error(`${where} must be an object or an array`);
    for (const leaf of walkCatalog(json.value)) {
      const id = `${set.name}:${leaf.pointer}`;
      if (typeof leaf.value === 'string') units.push({ id, set, key: leaf.pointer });
      else problems.push({ level: 'error', unit: id, locale: config.source, cause: nonStringCause(leaf.pointer, leaf.value) });
    }
  }
  return { units, problems };
}

export function englishFile(config, unit) {
  return unit.set.kind === 'document' ? join(abs(config, unit.set.source), unit.key) : abs(config, unit.set.source);
}

export function translationFile(config, unit, locale) {
  const target = abs(config, targetOf(unit.set, locale));
  return unit.set.kind === 'document' ? join(target, unit.key) : target;
}

function catalogString(cache, file, pointer) {
  const json = cache.json(file);
  if (!json.ok) return null;
  const found = getPointer(json.value, pointer);
  return found.found && typeof found.value === 'string' ? found.value : null;
}

export function englishText(config, cache, unit) {
  const file = englishFile(config, unit);
  return unit.set.kind === 'document' ? cache.text(file) : catalogString(cache, file, unit.key);
}

export function translationText(config, cache, unit, locale) {
  const file = translationFile(config, unit, locale);
  return unit.set.kind === 'document' ? cache.text(file) : catalogString(cache, file, unit.key);
}

// A path relative to the project root, with forward slashes (for import resolution and messages).
export function rootRel(config, file) {
  return relative(config.root, file).split(sep).join('/');
}
