// The lock of spec 0019 ("Hashes and the lock"). The file holds "version" first, then "units" with every key sorted, two-space
// indentation and a final newline, so that its diffs stay small. A missing lock file is an empty lock.
import { existsSync, renameSync, rmSync } from 'node:fs';
import { readText, writeText, sha256, gitBlob } from './text.mjs';

const isObject = (value) => value !== null && typeof value === 'object' && !Array.isArray(value);

export function readLock(file) {
  if (!existsSync(file)) return { version: 1, units: {} };
  let raw;
  try {
    raw = JSON.parse(readText(file));
  } catch (error) {
    throw new Error(`${file}: the lock is not JSON (${error.message})`);
  }
  if (!isObject(raw) || raw.version !== 1 || !isObject(raw.units) || !Object.values(raw.units).every(isObject)) {
    throw new Error(`${file}: the lock must be {"version": 1, "units": {...}}`);
  }
  return raw;
}

export function sortKeys(value) {
  if (Array.isArray(value)) return value.map(sortKeys);
  if (isObject(value)) return Object.fromEntries(Object.keys(value).sort().map((key) => [key, sortKeys(value[key])]));
  return value;
}

export function serialiseLock(lock) {
  return JSON.stringify({ version: lock.version, units: sortKeys(lock.units) }, null, 2) + '\n';
}

export function writeLock(file, lock) {
  // A temp file in the same folder, then a rename over the lock: a crash never leaves a truncated lock.
  const temp = `${file}.tmp-${process.pid}`;
  writeText(temp, serialiseLock(lock));
  try {
    renameSync(temp, file);
  } catch (error) {
    rmSync(temp, { force: true });
    throw error;
  }
}

// For a catalog unit the texts are the strings and the file texts the whole catalogs (spec: "fromBlob ... of the whole files").
export function lockEntry({ englishText, englishFileText, translationText, translationFileText, by, reviewed, date }) {
  return {
    from: sha256(englishText),
    fromBlob: gitBlob(englishFileText),
    target: sha256(translationText),
    targetBlob: gitBlob(translationFileText),
    by,
    reviewed,
    date,
  };
}

export function getEntry(lock, unitId, locale) {
  return lock.units[unitId]?.[locale] ?? null;
}

export function setEntry(lock, unitId, locale, entry) {
  lock.units[unitId] ??= {};
  lock.units[unitId][locale] = entry;
}

export function removeEntry(lock, unitId, locale) {
  const unit = lock.units[unitId];
  if (!unit) return;
  delete unit[locale];
  if (Object.keys(unit).length === 0) delete lock.units[unitId];
}
