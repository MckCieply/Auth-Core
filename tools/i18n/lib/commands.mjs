// The commands status, check, lock and confirm (spec 0019, "Commands"). Each returns { code, out }; cli.mjs prints out.
import { sha256, gitBlob } from './text.mjs';
import { englishFile, translationFile, englishText, translationText } from './units.mjs';
import { writeLock, lockEntry, getEntry, setEntry, removeEntry } from './lock.mjs';
import { statusRows, formatStatus, orphanEntries, mergeLocales } from './status.mjs';
import { collectProblems, formatReport, problemLine, filterProblem } from './api.mjs';

export function today() {
  return new Date().toISOString().slice(0, 10);
}

const order = (config) => [config.source, ...config.targets];

export function runStatus(project, { flags }) {
  const rows = statusRows(project);
  return { code: 0, out: flags.json ? JSON.stringify(rows, null, 2) : formatStatus(project, rows) };
}

export function runCheckCommand(project, { flags, values }) {
  const problem = filterProblem(project, values);
  if (problem) return { code: 1, out: `i18n check: ${problem}` };
  const result = collectProblems(project, {
    noLock: Boolean(flags['no-lock']),
    units: values.unit === undefined ? null : [values.unit],
    locales: values.locale === undefined ? null : [values.locale],
  });
  const code = result.errors.length ? 1 : 0;
  if (!flags.json) return { code, out: formatReport(result) };
  const list = [
    ...result.errors.map((item) => ({ level: 'error', ...item })),
    ...result.warnings.map((item) => ({ level: 'warning', ...item })),
  ];
  return { code, out: JSON.stringify(list, null, 2) };
}

// Locks every unit and locale that has a translation; refuses, and writes nothing, when check --no-lock reports an error for one
// of them. The lock state of a unit (unlocked, stale, edited) is never a reason to refuse: noLock leaves it out.
export function runLock(project, { positionals, flags, values }) {
  const { config, cache, lock } = project;
  const [unitArg, localeArg] = positionals;
  const problem = filterProblem(project, { unit: unitArg === '--all' ? null : unitArg, locale: localeArg === '--all' ? null : localeArg });
  if (problem) return { code: 1, out: `i18n lock: ${problem}` };
  const units = unitArg === '--all' ? project.units : [project.byId.get(unitArg)];
  const locales = localeArg === '--all' ? config.targets : [localeArg];
  const candidates = [];
  const skipped = [];
  for (const unit of units) {
    for (const locale of locales) {
      if (translationText(config, cache, unit, locale) === null) skipped.push({ unit: unit.id, locale, cause: 'missing, skipped' });
      else candidates.push({ unit, locale });
    }
  }
  const check = collectProblems(project, {
    noLock: true,
    skipMissing: true,
    units: [...new Set(candidates.map((candidate) => candidate.unit.id))],
    catalogSets: [...new Set(candidates.map((candidate) => candidate.unit.set.name))],
    locales,
  });
  if (check.errors.length) {
    return { code: 1, out: ['i18n lock: refused, the check reports errors; the lock file is unchanged', ...check.errors.map(problemLine)].join('\n') };
  }
  const by = values.by ?? 'machine';
  const reviewed = values.reviewed ?? 'agent';
  const date = values.date ?? today();
  for (const { unit, locale } of candidates) {
    setEntry(lock, unit.id, locale, lockEntry({
      englishText: englishText(config, cache, unit),
      englishFileText: cache.text(englishFile(config, unit)),
      translationText: translationText(config, cache, unit, locale),
      translationFileText: cache.text(translationFile(config, unit, locale)),
      by,
      reviewed,
      date,
    }));
  }
  let pruned = 0;
  if (flags.prune) {
    for (const orphan of orphanEntries(project)) {
      removeEntry(lock, orphan.unit, orphan.locale);
      pruned++;
    }
  }
  writeLock(config.lock, lock);
  return {
    code: 0,
    out: [
      `i18n lock: ${candidates.length} locked, ${skipped.length} skipped (missing), ${pruned} pruned`,
      ...mergeLocales(skipped, order(config)).map(problemLine),
    ].join('\n'),
  };
}

// After an English edit that changes no meaning: from and fromBlob take the current English, the translation stays as it is.
export function runConfirm(project, { positionals, values }) {
  const { config, cache, lock } = project;
  const [unitId] = positionals;
  const locales = values.locales === undefined ? config.targets : [...new Set(values.locales.split(',').map((locale) => locale.trim()).filter(Boolean))];
  for (const locale of [null, ...locales]) {
    const problem = filterProblem(project, { unit: unitId, locale });
    if (problem) return { code: 1, out: `i18n confirm: ${problem}` };
  }
  const unit = project.byId.get(unitId);
  const unreadable = [
    ...project.sourceProblems.filter((item) => item.unit === unitId).map((item) => item.cause),
    ...(unit.set.kind === 'document'
      ? project.doc(englishFile(config, unit)).errors.map((error) => `reader, line ${error.line} of the English cannot be placed: ${error.message}`)
      : []),
  ];
  if (unreadable.length) {
    return { code: 1, out: ['i18n confirm: refused, the English cannot be read; the lock file is unchanged', ...unreadable.map((cause) => `  ${unitId}: ${cause}`)].join('\n') };
  }
  const from = sha256(englishText(config, cache, unit));
  const fromBlob = gitBlob(cache.text(englishFile(config, unit)));
  const date = values.date ?? today();
  let confirmed = 0;
  const skipped = [];
  for (const locale of locales) {
    const entry = getEntry(lock, unit.id, locale);
    if (!entry) {
      skipped.push({ unit: unit.id, locale, cause: 'no lock entry, skipped' });
      continue;
    }
    setEntry(lock, unit.id, locale, { ...entry, from, fromBlob, confirmed: values.reason, date });
    confirmed++;
  }
  if (confirmed) writeLock(config.lock, lock);
  return {
    code: 0,
    out: [
      `i18n confirm: ${confirmed} confirmed, ${skipped.length} skipped (no lock entry)`,
      ...mergeLocales(skipped, order(config)).map(problemLine),
    ].join('\n'),
  };
}
