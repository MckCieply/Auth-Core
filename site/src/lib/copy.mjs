// The copy catalogs (spec 0019, Copy catalogs): everything a component says, one nested JSON file per locale with the
// same keys (src/copy/<code>.json). Components and the Starlight config read them through copyFor; the i18n kit checks
// them as the set "copy".
import en from '../copy/en.json' with { type: 'json' };
import pl from '../copy/pl.json' with { type: 'json' };
import de from '../copy/de.json' with { type: 'json' };
import fr from '../copy/fr.json' with { type: 'json' };
import es from '../copy/es.json' with { type: 'json' };
import uk from '../copy/uk.json' with { type: 'json' };
import { BINDING_LOCALES, LOCALES, SOURCE } from './locales.mjs';
import { pagePath, REPO } from './paths.mjs';

export const CATALOGS = { en, pl, de, fr, es, uk };

export function copyFor(code) {
  if (!Object.hasOwn(CATALOGS, code)) {
    throw new Error('copyFor: no catalog for the locale ' + JSON.stringify(code) + ' (site/src/copy/' + code + '.json)');
  }
  return CATALOGS[code];
}

// A label as a CSS string, for a custom property that a content declaration reads (Pick it when -> 'Pick it when').
const BACKSLASH = String.fromCharCode(92);
export function cssString(text) {
  return "'" + String(text).split(BACKSLASH).join(BACKSLASH + BACKSLASH).split("'").join(BACKSLASH + "'") + "'";
}

// The binding-English note of the License and Pricing pages (spec 0019, Pages; owner, 2026-11-28): shown only in the
// binding locales, below the title, with a link to the English page and one to the repository's LICENSE. null elsewhere.
// copy: the catalog to read, read only when the note is shown (default: the catalog of the locale).
export const BINDING_SLUGS = ['license', 'pricing'];

export function bindingNote(code, slug, copy) {
  if (!BINDING_LOCALES.includes(code) || !BINDING_SLUGS.includes(slug)) return null;
  const binding = (copy ?? copyFor(code)).binding;
  return {
    note: binding.note,
    english: binding.english,
    englishHref: pagePath(SOURCE, slug),
    englishLang: LOCALES.find((locale) => locale.code === SOURCE).lang,
    license: binding.license,
    licenseHref: REPO + 'LICENSE',
  };
}
