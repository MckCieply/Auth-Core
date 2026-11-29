// The languages of the site (spec 0019, Locales and paths), in the order of the footer and the language picker.
// English is the source and is served at the root; every other code is the folder of its pages
// (src/content/docs/<code>/) and the first segment of its paths. This file and the catalogs are the only places in
// site/src/ and site/scripts/ that write a locale code as a string (guard: prebuild.test.mjs).
export const SOURCE = 'en';

export const LOCALES = [
  { code: 'en', label: 'English', lang: 'en' },
  { code: 'pl', label: 'Polski', lang: 'pl' },
  { code: 'de', label: 'Deutsch', lang: 'de' },
  { code: 'fr', label: 'Français', lang: 'fr' },
  { code: 'es', label: 'Español', lang: 'es' },
  { code: 'uk', label: 'Українська', lang: 'uk' },
];

export const CODES = LOCALES.map((locale) => locale.code);
export const TARGETS = CODES.filter((code) => code !== SOURCE);

// The locales whose License and Pricing pages show the binding-English note (spec 0019, Pages).
export const BINDING_LOCALES = ['de', 'fr', 'es', 'uk'];
