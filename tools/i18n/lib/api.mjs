// The check of spec 0019 ("Checks"): check 1 from the states, checks 2 to 10 from lib/checks.mjs, merged by unit and cause.
// runCheck and formatReport are the interface the site's prebuild uses (plan 0019, "Interfaces between the kit and the site").
import { resolve } from 'node:path';
import { abs, targetOf } from './config.mjs';
import { englishFile, translationFile, englishText, translationText, rootRel } from './units.mjs';
import { checkDocument, checkString, checkCatalogShape } from './checks.mjs';
import { termsFor } from './kb.mjs';
import { CAUSES, unitStates, orphanEntries, twinlessTargets, mergeLocales } from './status.mjs';
import { openProject } from './project.mjs';

export function filterProblem(project, { unit, locale } = {}) {
  if (unit != null && !project.byId.has(unit)) return `no unit ${unit}`;
  if (locale != null && !project.config.targets.includes(locale)) return `no locale ${locale} in the targets`;
  return null;
}

// units and locales narrow the check (null: all). Orphans, twins and the catalog files belong to no single unit, so a unit
// filter leaves them out (catalogSets names the catalog sets to check anyway). noLock drops unlocked, stale, edited and orphans; skipMissing drops missing (for lock's refusal check).
export function collectProblems(project, { noLock = false, units = null, locales = null, skipMissing = false, catalogSets = null } = {}) {
  const { config, cache } = project;
  const raw = [];
  const add = (level, unit, locale, cause) => raw.push({ level, unit, locale, cause });
  const targets = locales ?? config.targets;
  const chosen = units === null ? project.units : project.units.filter((unit) => units.includes(unit.id));
  const whole = units === null;

  for (const problem of project.sourceProblems) if (whole || units.includes(problem.unit)) raw.push(problem);
  const unreadable = new Set();
  for (const unit of chosen) {
    if (unit.set.kind !== 'document') continue;
    const en = project.doc(englishFile(config, unit));
    if (!en.errors.length) continue;
    unreadable.add(unit.id);
    for (const error of en.errors) add('error', unit.id, config.source, `reader, line ${error.line} of the English cannot be placed: ${error.message}`);
  }

  for (const unit of chosen) {
    for (const locale of targets) {
      for (const state of unitStates(project, unit, locale)) {
        if (state === 'ok') continue;
        if (state === 'missing') {
          if (!skipMissing) add('error', unit.id, locale, CAUSES.missing);
        } else if (!noLock) {
          add(state === 'edited' ? 'warning' : 'error', unit.id, locale, CAUSES[state]);
        }
      }
    }
  }

  if (whole && !noLock) {
    for (const orphan of orphanEntries(project)) {
      if (locales === null || locales.includes(orphan.locale)) add('error', orphan.unit, orphan.locale, CAUSES.orphan);
    }
  }
  if (whole) {
    for (const twin of twinlessTargets(project)) if (targets.includes(twin.locale)) add('error', twin.unit, twin.locale, CAUSES.twin);
  }
  // The catalog files belong to no single unit: a whole check covers them all, a unit filter only the sets named in catalogSets.
  if (whole || catalogSets !== null) {
    for (const set of config.sets) {
      if (set.kind !== 'catalog') continue;
      if (!whole && !catalogSets.includes(set.name)) continue;
      const english = cache.json(abs(config, set.source)).value;
      for (const locale of targets) {
        const json = cache.json(abs(config, targetOf(set, locale)));
        if (!json.ok && json.missing) continue;
        if (!json.ok) add('error', set.name, locale, `catalog, the file cannot be read as JSON: ${json.message}`);
        else for (const cause of checkCatalogShape(english, json.value)) add('error', set.name, locale, cause);
      }
    }
  }

  for (const unit of chosen) {
    if (unreadable.has(unit.id)) continue;
    for (const locale of targets) {
      const translation = translationText(config, cache, unit, locale);
      if (translation === null) continue;
      const ctx = { set: unit.set, locale, keep: project.glossary.keep, terms: termsFor(project.glossary, locale) };
      let result;
      if (unit.set.kind === 'document') {
        const enFile = englishFile(config, unit);
        const trFile = translationFile(config, unit, locale);
        result = checkDocument(project.doc(enFile), project.doc(trFile), { ...ctx, enRel: rootRel(config, enFile), trRel: rootRel(config, trFile) });
      } else {
        result = checkString(englishText(config, cache, unit), translation, ctx);
      }
      for (const cause of result.errors) add('error', unit.id, locale, cause);
      for (const cause of result.warnings) add('warning', unit.id, locale, cause);
    }
  }

  const order = [config.source, ...config.targets];
  return {
    errors: mergeLocales(raw.filter((problem) => problem.level === 'error'), order),
    warnings: mergeLocales(raw.filter((problem) => problem.level === 'warning'), order),
  };
}

export async function runCheck(configPath, options = {}) {
  const { noLock = false, unit = null, locale = null } = options;
  const project = openProject(resolve(configPath));
  const problem = filterProblem(project, { unit, locale });
  if (problem) throw new Error(`${project.config.file}: ${problem}`);
  return collectProblems(project, { noLock, units: unit === null ? null : [unit], locales: locale === null ? null : [locale] });
}

export function problemLine(problem) {
  return `  ${problem.unit} [${problem.locales.join(', ')}]: ${problem.cause}`;
}

// The spec's output: the count first ("problems" for any count), then errors, then warnings.
export function formatReport({ errors, warnings }) {
  const count = errors.length + warnings.length;
  if (count === 0) return 'i18n check: ok';
  return [`i18n check: ${count} problems`, ...errors.map(problemLine), ...warnings.map(problemLine)].join('\n');
}
