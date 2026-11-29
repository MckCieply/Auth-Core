// The states of spec 0019 ("Commands", status) and the causes of check 1. git is called here only, to read an old English text
// back by its blob id; without git, or with a blob git does not hold, the old English is "not readable".
import { execFileSync } from 'node:child_process';
import { normalise, sha256 } from './text.mjs';
import { getEntry } from './lock.mjs';
import { englishText, translationText, listTargetFiles, getPointer } from './units.mjs';

export const CAUSES = {
  missing: 'missing, no translation',
  unlocked: 'unlocked, a translation with no lock entry (run i18n lock once the check passes)',
  stale: 'stale, the English changed after the translation (run /translate, or i18n confirm for a typo)',
  edited: 'edited, the translation changed after its lock entry (a warning: run /translate learn, then i18n lock)',
  orphan: 'orphan, a lock entry for a unit that no longer exists (run i18n lock --all --all --prune)',
  twin: 'twin, a translation with no English twin (the page exists only in this language)',
};

// blob comes from the lock file: only a full lowercase hex id is passed to git (never an option or a revision expression).
export function gitReadBlob(root, blob) {
  if (typeof blob !== 'string' || !/^[0-9a-f]{40}$/.test(blob)) return null;
  try {
    return execFileSync('git', ['cat-file', 'blob', blob], {
      cwd: root,
      encoding: 'utf8',
      stdio: ['ignore', 'pipe', 'ignore'],
      maxBuffer: 64 * 1024 * 1024,
    });
  } catch {
    return null;
  }
}

// The English a lock entry was made from: the document, or the string at the unit's pointer in the old catalog.
export function oldEnglish(project, unit, entry) {
  if (!entry) return null;
  const text = gitReadBlob(project.config.root, entry.fromBlob);
  if (text === null) return null;
  if (unit.set.kind === 'document') return normalise(text);
  try {
    const found = getPointer(JSON.parse(normalise(text)), unit.key);
    return found.found && typeof found.value === 'string' ? found.value : null;
  } catch {
    return null;
  }
}

export function unitStates(project, unit, locale) {
  const { config, cache, lock } = project;
  const translation = translationText(config, cache, unit, locale);
  if (translation === null) return ['missing'];
  const entry = getEntry(lock, unit.id, locale);
  if (!entry) return ['unlocked'];
  const states = [];
  if (entry.from !== sha256(englishText(config, cache, unit))) states.push('stale');
  if (entry.target !== sha256(translation)) states.push('edited');
  return states.length ? states : ['ok'];
}

// Lock entries for a unit that no longer exists, or for a locale that is no longer a target; in sorted order.
export function orphanEntries(project) {
  const out = [];
  for (const id of Object.keys(project.lock.units).sort()) {
    for (const locale of Object.keys(project.lock.units[id]).sort()) {
      if (!project.byId.has(id) || !project.config.targets.includes(locale)) out.push({ unit: id, locale });
    }
  }
  return out;
}

// Target files of a document set with no English file of the same path.
export function twinlessTargets(project) {
  const { config } = project;
  const out = [];
  for (const set of config.sets) {
    if (set.kind !== 'document') continue;
    const english = new Set(project.units.filter((unit) => unit.set === set).map((unit) => unit.key));
    for (const locale of config.targets) {
      for (const rel of listTargetFiles(config, set, locale)) if (!english.has(rel)) out.push({ unit: `${set.name}:${rel}`, locale });
    }
  }
  return out;
}

export function statusRows(project) {
  const rows = [];
  for (const unit of project.units) {
    for (const locale of project.config.targets) {
      const states = unitStates(project, unit, locale);
      const readable = states.includes('stale') ? oldEnglish(project, unit, getEntry(project.lock, unit.id, locale)) !== null : null;
      rows.push({ unit: unit.id, locale, states, oldEnglishReadable: readable });
    }
  }
  for (const orphan of orphanEntries(project)) rows.push({ ...orphan, states: ['orphan'], oldEnglishReadable: null });
  return rows;
}

// Rows with the same unit and cause become one, in the order they first appear; their locales follow `order`, others last.
export function mergeLocales(rows, order) {
  const rank = (locale) => (order.includes(locale) ? order.indexOf(locale) : order.length);
  const merged = new Map();
  for (const row of rows) {
    const key = row.unit + '\n' + row.cause;
    if (!merged.has(key)) merged.set(key, { unit: row.unit, locales: [], cause: row.cause });
    const item = merged.get(key);
    if (!item.locales.includes(row.locale)) item.locales.push(row.locale);
  }
  const out = [...merged.values()];
  for (const item of out) item.locales.sort((a, b) => rank(a) - rank(b));
  return out;
}

export function formatStatus(project, rows) {
  const { config } = project;
  const describe = (row) => row.states
    .map((state) => (state === 'stale' ? `stale (the old English is ${row.oldEnglishReadable ? 'readable' : 'not readable'} from git)` : state))
    .join(', ');
  const merged = mergeLocales(rows.map((row) => ({ unit: row.unit, locale: row.locale, cause: describe(row) })), [config.source, ...config.targets]);
  return [
    `i18n status: ${project.units.length} units, ${config.targets.length} locales`,
    ...merged.map((item) => `  ${item.unit} [${item.locales.join(', ')}]: ${item.cause}`),
  ].join('\n');
}
