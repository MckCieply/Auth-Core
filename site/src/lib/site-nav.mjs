// The Starlight locales and the sidebar, built from the list of locales and the catalogs' nav labels (spec 0019, Locales
// and paths). Read by astro.config.mjs; pure functions, tested in prebuild.test.mjs.
import { copyFor } from './copy.mjs';
import { LOCALES, SOURCE, TARGETS } from './locales.mjs';

export const NAV_SLUGS = ['fit', 'compare', 'pricing', 'license', 'versions'];

// { root: { label: 'English', lang: 'en' }, <code>: { label, lang }, ... }, in the order of the list.
export function starlightLocales(locales = LOCALES) {
  return Object.fromEntries(
    locales.map((locale) => [locale.code === SOURCE ? 'root' : locale.code, { label: locale.label, lang: locale.lang }]),
  );
}

// The five sidebar items: the English label, and one translation per target locale, keyed by its lang (Starlight's rule).
export function sidebarItems(targets = TARGETS, locales = LOCALES) {
  const langOfCode = (code) => locales.find((locale) => locale.code === code).lang;
  return NAV_SLUGS.map((slug) => ({
    slug,
    label: copyFor(SOURCE).nav[slug],
    translations: Object.fromEntries(targets.map((code) => [langOfCode(code), copyFor(code).nav[slug]])),
  }));
}
