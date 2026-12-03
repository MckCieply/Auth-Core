// The translation memory of spec 0019 ("The knowledge base") and the command remember. One file per locale,
// <memory>/<locale>.jsonl, one approved pair per line, sorted by en. A pair holds a block or a string with its whitespace
// collapsed and its Markdown as written (an item keeps its "- "), so that context can offer exact matches block by block.
import { existsSync } from 'node:fs';
import { join } from 'node:path';
import { readText, writeText } from './text.mjs';
import { englishFile, translationFile, englishText, translationText } from './units.mjs';
import { bodyBlocks, prosePieces, textFrontMatterPairs, structureDifference } from './checks.mjs';
import { getEntry } from './lock.mjs';
import { unitStates } from './status.mjs';
import { filterProblem } from './api.mjs';

export const FIELDS = ['en', 'text', 'by', 'reviewed', 'project', 'date'];
export const LETTER = /\p{L}/u;
const PIECE_TYPES = ['heading', 'paragraph', 'item', 'footnote', 'row'];

// Runs of spaces, tabs and line breaks become one space, and one space at either end goes. A no-break space (U+00A0, U+202F)
// is typography, not layout: it is kept, so the French space before "!" survives.
export function collapse(text) {
  return text.replace(/[ \t\r\n]+/g, ' ').replace(/^ /, '').replace(/ $/, '');
}

export function memoryFile(folder, locale) {
  return join(folder, `${locale}.jsonl`);
}

const clean = (pair) => Object.fromEntries(FIELDS.map((field) => [field, pair[field] ?? null]));

export function readMemory(folder, locale) {
  const map = new Map();
  if (!folder) return map;
  const file = memoryFile(folder, locale);
  if (!existsSync(file)) return map;
  readText(file).split('\n').forEach((line, index) => {
    if (line.trim() === '') return;
    let pair;
    try {
      pair = JSON.parse(line);
    } catch {
      throw new Error(`${file}: line ${index + 1} is not JSON`);
    }
    if (pair === null || typeof pair !== 'object' || typeof pair.en !== 'string' || typeof pair.text !== 'string') {
      throw new Error(`${file}: line ${index + 1} is not a memory pair (it needs the strings "en" and "text")`);
    }
    if (map.has(pair.en)) throw new Error(`${file}:${index + 1}: a second pair for en ${JSON.stringify(pair.en)}`);
    map.set(pair.en, clean(pair));
  });
  return map;
}

// Sorted by en (code unit order), the fields in the order of FIELDS. An empty map never creates a file.
export function writeMemory(folder, locale, map) {
  const file = memoryFile(folder, locale);
  if (map.size === 0 && !existsSync(file)) return;
  const keys = [...map.keys()].sort();
  writeText(file, keys.map((key) => JSON.stringify(clean(map.get(key))) + '\n').join(''));
}

// One pair per en: a human pair replaces a machine one and is never replaced by one; between equals the newer date wins. On a
// tie (same by, same date, other text) the old pair stays while its text is in current, the texts that en has now in the ok
// units, and loses when it is not (a translation corrected twice on one date). So two units with one en and different texts
// give the same result in every run: the stored text is one of theirs.
export function mergePair(map, pair, current) {
  const old = map.get(pair.en);
  if (!old) {
    map.set(pair.en, clean(pair));
    return 'added';
  }
  if (FIELDS.every((field) => old[field] === pair[field])) return 'kept';
  if (old.by === 'human' && pair.by === 'machine') return 'kept';
  if (old.by === pair.by && old.date > pair.date) return 'kept';
  if (old.by === pair.by && old.date === pair.date && current.has(old.text)) return 'kept';
  map.set(pair.en, clean(pair));
  return 'replaced';
}

// The pieces of one block: the text props of an opening or self-closing tag, the whole block of a heading, paragraph, item,
// footnote or table row; nothing for a closing tag, a table separator, code, a rule or an import.
export function blockPieces(block, set) {
  if (block.type === 'tag') return block.kind === 'close' ? [] : prosePieces(block, set).map(collapse);
  if (block.type === 'row' && block.separator) return [];
  if (PIECE_TYPES.includes(block.type)) return [collapse(block.raw)];
  return [];
}

// The pairs of two documents of the same structure (check 4), by position: the text front matter keys, then the blocks.
// A piece whose English holds no letter (a row of numbers) is no pair.
export function alignedPairs(en, tr, set) {
  const out = textFrontMatterPairs(en, tr, set).map(([, a, b]) => [collapse(a), collapse(b)]);
  const a = bodyBlocks(en);
  const b = bodyBlocks(tr);
  a.forEach((block, index) => {
    const x = blockPieces(block, set);
    const y = b[index] ? blockPieces(b[index], set) : [];
    x.forEach((piece, j) => {
      if (y[j] !== undefined) out.push([piece, y[j]]);
    });
  });
  return out.filter(([english, text]) => LETTER.test(english) && text !== '');
}

// The English pieces of one document, each with the line it starts on, in the order of alignedPairs.
export function alignedSources(en, set) {
  const out = [];
  for (const entry of en.frontMatter) {
    if (set.frontMatter.includes(entry.key) && entry.value.trim() !== '') out.push({ line: entry.line, en: collapse(entry.value) });
  }
  for (const block of bodyBlocks(en)) for (const piece of blockPieces(block, set)) out.push({ line: block.line, en: piece });
  return out.filter((source) => LETTER.test(source.en));
}

// The pairs of one unit in one locale. A document the reader cannot place, or whose structure differs, gives none (an ok unit
// passed check 4 when it was locked, so this only guards a file changed by hand since).
export function unitPairs(project, unit, locale) {
  const { config, cache } = project;
  if (unit.set.kind === 'catalog') {
    const en = collapse(englishText(config, cache, unit));
    const text = collapse(translationText(config, cache, unit, locale));
    return LETTER.test(en) && text !== '' ? [[en, text]] : [];
  }
  const en = project.doc(englishFile(config, unit));
  const tr = project.doc(translationFile(config, unit, locale));
  if (!en || !tr || en.errors.length || tr.errors.length || structureDifference(en, tr, unit.set) !== null) return [];
  return alignedPairs(en, tr, unit.set);
}

// remember [--locale x]: the pairs of every unit whose state is exactly ok, with by, reviewed and date of its lock entry. All
// pairs are collected before the first is merged, because a tie needs every current text of an en.
export function runRemember(project, { values }) {
  const { config, lock } = project;
  const problem = filterProblem(project, { locale: values.locale });
  if (problem) return { code: 1, out: `i18n remember: ${problem}` };
  if (!config.memory) return { code: 1, out: 'i18n remember: the config names no memory folder' };
  const locales = values.locale === undefined ? config.targets : [values.locale];
  const out = [];
  for (const locale of locales) {
    const map = readMemory(config.memory, locale);
    const pairs = [];
    const current = new Map();
    let added = 0;
    let replaced = 0;
    for (const unit of project.units) {
      const states = unitStates(project, unit, locale);
      if (states.length !== 1 || states[0] !== 'ok') continue;
      const entry = getEntry(lock, unit.id, locale);
      for (const [en, text] of unitPairs(project, unit, locale)) {
        pairs.push({ en, text, by: entry.by, reviewed: entry.reviewed, project: config.project, date: entry.date });
        if (!current.has(en)) current.set(en, new Set());
        current.get(en).add(text);
      }
    }
    for (const pair of pairs) {
      const result = mergePair(map, pair, current.get(pair.en));
      if (result === 'added') added++;
      if (result === 'replaced') replaced++;
    }
    writeMemory(config.memory, locale, map);
    out.push(`i18n remember: ${locale}: ${map.size} pairs in memory, ${added} added, ${replaced} replaced`);
  }
  return { code: 0, out: out.join('\n') };
}
