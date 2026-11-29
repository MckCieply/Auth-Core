// The knowledge base of spec 0019 ("The knowledge base"): the shared layer is config.kb (the kit's kb/ folder for the site), the
// project layer sits beside the config. A missing shared file reads as empty; a glossary the config names must exist.
import { existsSync } from 'node:fs';
import { join } from 'node:path';
import { readText } from './text.mjs';
import { LOCALE } from './config.mjs';
import { termRegExp, escapeRegExp } from './checks.mjs';

function readGlossary(file) {
  let raw;
  try {
    raw = JSON.parse(readText(file));
  } catch (error) {
    throw new Error(`${file}: the glossary is not JSON (${error.message})`);
  }
  if (raw === null || typeof raw !== 'object' || Array.isArray(raw)) throw new Error(`${file}: the glossary must be a JSON object`);
  for (const key of Object.keys(raw)) if (key !== 'keep' && key !== 'terms') throw new Error(`${file}: unknown key "${key}"`);
  const keep = raw.keep ?? [];
  const terms = raw.terms ?? [];
  if (!Array.isArray(keep) || !keep.every((term) => typeof term === 'string' && term !== '')) {
    throw new Error(`${file}: "keep" must be a list of non-empty strings`);
  }
  if (!Array.isArray(terms)) throw new Error(`${file}: "terms" must be a list`);
  terms.forEach((term, index) => {
    if (term === null || typeof term !== 'object' || Array.isArray(term)) throw new Error(`${file}: term ${index + 1} must be a JSON object`);
    if (typeof term.en !== 'string' || term.en === '') throw new Error(`${file}: term ${index + 1} needs a non-empty "en"`);
    for (const [key, value] of Object.entries(term)) {
      if (key === 'en') continue;
      if (key !== 'why' && !LOCALE.test(key)) throw new Error(`${file}: term "${term.en}": unknown key "${key}"`);
      if (typeof value !== 'string' || value === '') throw new Error(`${file}: term "${term.en}": "${key}" must be a non-empty string`);
    }
  });
  return { keep, terms };
}

// The shared glossary, then the project's: keep lists are joined in order; a project term with the same en replaces the shared
// one in its place. A term names only the locales it has a translation for.
export function loadGlossaries(config) {
  const layers = [];
  if (config.kb) {
    const shared = join(config.kb, 'glossary.json');
    if (existsSync(shared)) layers.push(readGlossary(shared));
  }
  if (config.glossary) {
    if (!existsSync(config.glossary)) throw new Error(`${config.file}: the glossary ${config.glossary} does not exist`);
    layers.push(readGlossary(config.glossary));
  }
  const keep = [];
  const terms = [];
  for (const layer of layers) {
    for (const term of layer.keep) if (!keep.includes(term)) keep.push(term);
    for (const term of layer.terms) {
      const index = terms.findIndex((known) => known.en === term.en);
      if (index === -1) terms.push(term);
      else terms[index] = term;
    }
  }
  return { keep, terms };
}

// The preferred terms of one locale, for the warning of check 9's neighbour (spec "Warnings").
export function termsFor(glossary, locale) {
  return glossary.terms
    .filter((term) => typeof term[locale] === 'string')
    .map((term) => ({ en: term.en, translation: term[locale] }));
}

// The style guides of a locale that exist: shared first, then the project's. A missing folder or file is simply not listed.
export function styleGuides(config, locale) {
  const candidates = [];
  if (config.kb) candidates.push(join(config.kb, 'style', `${locale}.md`));
  if (config.style) candidates.push(join(config.style, `${locale}.md`));
  return candidates.filter((file) => existsSync(file));
}

// The lessons of one locale: the "- " lines of its "## <locale>" section, without the "- ". A null or missing file has none.
export function readLessons(file, locale) {
  if (!file || !existsSync(file)) return [];
  const out = [];
  let inside = false;
  for (const line of readText(file).split('\n')) {
    const heading = /^## (\S+)\s*$/.exec(line);
    if (heading) {
      inside = heading[1] === locale;
      continue;
    }
    if (inside && line.startsWith('- ')) out.push(line.slice(2).trim());
  }
  return out;
}

export function lessonsFor(config, locale) {
  return [...readLessons(config.kb ? join(config.kb, 'lessons.md') : null, locale), ...readLessons(config.lessons, locale)];
}

// The glossary entries of one unit (spec "Commands", context): kept terms found as check 9 finds them, and the terms with a
// translation for the locale whose English occurs in the prose, case-insensitive, as the warning finds them.
export function glossaryFor(glossary, locale, prose) {
  return {
    keep: glossary.keep.filter((term) => termRegExp(term).test(prose)),
    terms: glossary.terms
      .filter((term) => typeof term[locale] === 'string' && new RegExp(escapeRegExp(term.en), 'iu').test(prose))
      .map((term) => ({ en: term.en, why: term.why ?? null, translation: term[locale] })),
  };
}
