// The copy catalogs (spec 0019, Copy catalogs): everything a component says, one nested JSON file per locale with the
// same keys (src/copy/<code>.json). Components and the Starlight config read them through copyFor; the i18n kit checks
// them as the set "copy".
import en from '../copy/en.json' with { type: 'json' };
import pl from '../copy/pl.json' with { type: 'json' };

export const CATALOGS = { en, pl };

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
