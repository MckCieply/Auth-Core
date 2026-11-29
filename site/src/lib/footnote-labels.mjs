// Satteri hast plugin: the footnote heading reads the catalog's sources.heading on every page, and the back links' labels
// start with sources.back; an empty table header cell gets the role cell. The locale comes from the page's folder
// (src/content/docs/<code>/), the source at the root.
import { copyFor } from './copy.mjs';
import { SOURCE, TARGETS } from './locales.mjs';

const BACK = 'Back to reference ';

export function localeOfFile(fileURL) {
  const path = decodeURIComponent(String(fileURL?.pathname ?? '')).split(String.fromCharCode(92)).join('/');
  return TARGETS.find((code) => path.includes('/content/docs/' + code + '/')) ?? SOURCE;
}

export function relabelHeading(node, ctx, sources) {
  if (node.properties?.id !== 'footnote-label') return;
  const count = node.children?.length ?? 0;
  for (let index = count - 1; index >= 0; index--) ctx.removeChildAt(node, index);
  ctx.appendChild(node, { type: 'text', value: sources.heading });
  const cls = node.properties?.className;
  const names = Array.isArray(cls) ? cls : typeof cls === 'string' ? cls.split(' ') : [];
  if (names.includes('sr-only')) ctx.setProperty(node, 'className', names.filter((name) => name !== 'sr-only'));
}

const TEXT_STYLE = String.fromCharCode(0xfe0e);

export function relabelBackLink(node, ctx, sources) {
  const label = node.properties?.ariaLabel;
  if (typeof label !== 'string' || !label.startsWith(BACK)) return;
  const relabelled = sources.back + ' ' + label.slice(BACK.length);
  if (relabelled !== label) ctx.setProperty(node, 'ariaLabel', relabelled);
  // U+21A9 renders as a blue emoji box on Windows; the text-style selector keeps it a plain arrow.
  const kids = [...(node.children ?? [])];
  const arrow = kids.find((child) => child.type === 'text' && child.value.length > 0 && !child.value.endsWith(TEXT_STYLE));
  if (!arrow) return;
  // Rebuild every child in its original order; only the arrow's text changes.
  for (let index = kids.length - 1; index >= 0; index--) ctx.removeChildAt(node, index);
  for (const child of kids) ctx.appendChild(node, child === arrow ? { type: 'text', value: arrow.value + TEXT_STYLE } : child);
}

function hasText(node) {
  if (node.type === 'text') return /\S/.test(node.value ?? '');
  return (node.children ?? []).some(hasText);
}

// An empty header cell (the comparison table's corner) names no column: its true role is a plain cell.
export function markEmptyHeaderCell(node, ctx) {
  if (hasText(node)) return;
  ctx.setProperty(node, 'role', 'cell');
}

export default function footnoteLabels(factoryContext) {
  const sources = copyFor(localeOfFile(factoryContext?.fileURL)).sources;
  const element = [
    { filter: ['h2'], visit: (node, ctx) => relabelHeading(node, ctx, sources) },
    { filter: ['a'], visit: (node, ctx) => relabelBackLink(node, ctx, sources) },
    { filter: ['th'], visit: (node, ctx) => markEmptyHeaderCell(node, ctx) },
  ];
  return { name: 'footnote-labels', element };
}
