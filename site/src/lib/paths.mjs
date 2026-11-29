// Paths of the site with the base path of astro.config.mjs ('/Auth-Core'). Pure functions, shared by the components
// and the tests. A component never writes a path by hand: it calls pagePath or withBase.
import { LOCALES, SOURCE } from './locales.mjs';

export const BASE = '/Auth-Core/';
export const REPO = 'https://github.com/MckCieply/Auth-Core/blob/main/';

export function withBase(path) {
  return BASE + String(path).replace(/^\/+/, '');
}

// code: a code of LOCALES (the source is served at the root); slug: '' (Start), 'fit', 'compare', 'pricing', 'license'
// or 'versions'.
export function pagePath(code, slug) {
  const parts = [code === SOURCE ? '' : code, slug].filter(Boolean);
  return parts.length ? withBase(parts.join('/') + '/') : BASE;
}

// The locale folder that a route id starts with, or '' for a page of the source.
function folderOf(parts, locales) {
  return locales.some((locale) => locale.code !== SOURCE && locale.code === parts[0]) ? parts[0] : '';
}

// Starlight's route id: '' or 'index' for the Start page of the source, '<code>' or '<code>/index' for the Start page of
// another locale, 'fit', '<code>/fit', ... and '404' (or '<code>/404' for Starlight's fallback of the 404 page).
export function slugOf(id, locales = LOCALES) {
  const parts = String(id).split('/').filter(Boolean);
  if (folderOf(parts, locales)) parts.shift();
  if (parts[parts.length - 1] === 'index') parts.pop();
  return parts.join('/');
}

export function langOf(id, locales = LOCALES) {
  return folderOf(String(id).split('/').filter(Boolean), locales) || SOURCE;
}

// The same page in every other locale, in the order of the list: the footer's plain links, which work without
// JavaScript. Each entry: { code, lang, label, href }.
export function languagePaths(id, locales = LOCALES) {
  const current = langOf(id, locales);
  const slug = slugOf(id, locales);
  return locales
    .filter((locale) => locale.code !== current)
    .map((locale) => ({ code: locale.code, lang: locale.lang, label: locale.label, href: pagePath(locale.code, slug) }));
}

// The same page in the first other locale (two locales: the other one).
export function otherLanguagePath(id) {
  return languagePaths(id)[0].href;
}
