// The bundle of spec 0019's context command: what a translator or reviewer of one unit in one locale needs, as JSON. Paths are
// relative to the folder the command runs in, so a subagent started there opens them as given.
import { relative, sep } from 'node:path';
import { englishFile, translationFile, englishText, translationText } from './units.mjs';
import { documentProse } from './checks.mjs';
import { getEntry } from './lock.mjs';
import { unitStates, oldEnglish } from './status.mjs';
import { glossaryFor, styleGuides, lessonsFor } from './kb.mjs';
import { collapse, LETTER, readMemory, alignedSources } from './memory.mjs';
import { filterProblem } from './api.mjs';

export function cwdRel(file) {
  return relative(process.cwd(), file).split(sep).join('/');
}

// This project's memory first, then each memoryFrom folder in the order of the config.
function memories(config, locale) {
  const out = [];
  if (config.memory) out.push({ source: 'project', map: readMemory(config.memory, locale) });
  for (const folder of config.memoryFrom) out.push({ source: cwdRel(folder), map: readMemory(folder, locale) });
  return out;
}

const match = (source, pair) => ({ source, text: pair.text, by: pair.by, reviewed: pair.reviewed, project: pair.project, date: pair.date });

export function contextBundle(project, unit, locale) {
  const { config, cache, lock } = project;
  const set = unit.set;
  const states = unitStates(project, unit, locale);
  const english = englishText(config, cache, unit);
  const bundle = {
    unit: unit.id,
    locale,
    kind: set.kind,
    files: { english: cwdRel(englishFile(config, unit)), translation: cwdRel(translationFile(config, unit, locale)) },
    states,
    english,
  };
  if (states.includes('stale')) bundle.englishThen = oldEnglish(project, unit, getEntry(lock, unit.id, locale));
  bundle.translation = translationText(config, cache, unit, locale);
  let prose;
  let sources;
  if (set.kind === 'document') {
    const doc = project.doc(englishFile(config, unit));
    bundle.rules = { frontMatter: set.frontMatter, props: set.props, linkBase: set.linkBase };
    prose = documentProse(doc, set);
    sources = alignedSources(doc, set);
  } else {
    bundle.rules = { maxLength: set.maxLength };
    prose = english;
    sources = LETTER.test(english) ? [{ line: null, en: collapse(english) }] : [];
  }
  bundle.glossary = glossaryFor(project.glossary, locale, prose);
  bundle.style = styleGuides(config, locale).map(cwdRel);
  bundle.lessons = lessonsFor(config, locale);
  const folders = memories(config, locale);
  bundle.memory = sources
    .map(({ line, en }) => ({
      line,
      en,
      matches: folders.filter(({ map }) => map.has(en)).map(({ source, map }) => match(source, map.get(en))),
    }))
    .filter((item) => item.matches.length > 0);
  return bundle;
}

export function runContext(project, { positionals }) {
  const [unitId, locale] = positionals;
  const problem = filterProblem(project, { unit: unitId, locale });
  if (problem) return { code: 1, out: `i18n context: ${problem}` };
  return { code: 0, out: JSON.stringify(contextBundle(project, project.byId.get(unitId), locale), null, 2) };
}
