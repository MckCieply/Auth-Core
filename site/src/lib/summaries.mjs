// The version summaries per locale (spec 0019, Version summaries): src/data/version-summaries.<code>.json. The English is
// written by hand; the other files are translations that the i18n kit checks as the set "summaries".
import en from '../data/version-summaries.en.json' with { type: 'json' };
import pl from '../data/version-summaries.pl.json' with { type: 'json' };

export const SUMMARIES = { en, pl };

export function summariesFor(code) {
  if (!Object.hasOwn(SUMMARIES, code)) {
    throw new Error('summariesFor: no summaries for the locale ' + JSON.stringify(code) + ' (site/src/data/version-summaries.' + code + '.json)');
  }
  return SUMMARIES[code];
}
