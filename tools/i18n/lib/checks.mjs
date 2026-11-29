// The content checks 2 to 10 of spec 0019 ("Checks"). Each returns causes, plain strings that start with the check's keyword;
// Task 4 adds the unit and the locales. Inline causes carry no line number: the unit and the cause name the problem.
import { posix } from 'node:path';
import { escapeKey, kindOf, nonStringCause } from './units.mjs';

const PLACEHOLDER = /\{[A-Za-z0-9_]+\}/g;

export function escapeRegExp(text) {
  return text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
}

// A kept term starts at a word boundary (no letter or digit before it); letters may follow it (Docker in Dockerem).
export function termRegExp(term) {
  return new RegExp('(?<![\\p{L}\\p{N}])' + escapeRegExp(term), 'u');
}

export function multisetDiff(expected, actual) {
  const rest = [...actual];
  const missing = [];
  for (const item of expected) {
    const index = rest.indexOf(item);
    if (index === -1) missing.push(item);
    else rest.splice(index, 1);
  }
  return { missing, extra: rest };
}

export function tagSignature(tag, textProps = [], linkBase = null) {
  if (tag.kind === 'close') return `</${tag.name}>`;
  const parts = tag.props.map((prop) => {
    if (prop.kind === 'spread') return prop.raw;
    if (prop.kind === 'boolean') return prop.name;
    if (prop.kind === 'string' && textProps.includes(prop.name)) return `${prop.name}=<text>`;
    // an internal link in a prop is compared by check 6 (it gains the locale), not as written
    if (prop.kind === 'string' && linkBase && prop.value.startsWith(linkBase)) return `${prop.name}=<link>`;
    if (prop.kind === 'string') return `${prop.name}=${JSON.stringify(prop.value)}`;
    return `${prop.name}=${prop.raw}`;
  });
  return '<' + [tag.name, ...parts].join(' ') + (tag.kind === 'self' ? ' />' : '>');
}

export function blockSignature(block, set) {
  let what;
  if (block.type === 'heading') what = `heading ${block.level}`;
  else if (block.type === 'item') what = `item ${block.marker} at level ${block.level}`;
  else if (block.type === 'row') what = block.separator ? `table separator ${block.cells.join('|')}` : `table row of ${block.cells.length} cells`;
  else if (block.type === 'footnote') what = `footnote [^${block.id}]`;
  else if (block.type === 'code') what = 'code block';
  else if (block.type === 'tag') what = 'tag ' + tagSignature(block, set.props[block.name] ?? [], set.linkBase);
  else what = block.type;
  return `${what} at depth ${block.depth}`;
}

export function bodyBlocks(doc) {
  return doc.blocks.filter((block) => block.type !== 'import');
}

function textPropValues(tag, set) {
  const textProps = set.props[tag.name] ?? [];
  return tag.props.filter((prop) => prop.kind === 'string' && textProps.includes(prop.name)).map((prop) => prop.value);
}

// The prose of a block: its text tokens, the text and titles of its links, the text props of its tags.
export function prosePieces(block, set) {
  if (block.type === 'tag') return textPropValues(block, set);
  const out = [];
  const walk = (tokens) => {
    for (const token of tokens) {
      if (token.type === 'text') out.push(token.value);
      else if (token.type === 'link') {
        walk(token.children);
        if (token.title) out.push(token.title);
      } else if (token.type === 'tag') out.push(...textPropValues(token, set));
    }
  };
  walk(block.tokens);
  return out;
}

export function textFrontMatterPairs(en, tr, set) {
  const trValues = new Map(tr.frontMatter.map((entry) => [entry.key, entry.value]));
  const out = [];
  for (const entry of en.frontMatter) {
    if (!set.frontMatter.includes(entry.key) || !trValues.has(entry.key)) continue;
    const translated = trValues.get(entry.key);
    if (entry.value.trim() !== '' && translated.trim() !== '') out.push([entry.key, entry.value, translated]);
  }
  return out;
}

export function documentProse(doc, set) {
  const front = doc.frontMatter.filter((entry) => set.frontMatter.includes(entry.key)).map((entry) => entry.value);
  return [...front, ...doc.blocks.flatMap((block) => prosePieces(block, set))].join('\n');
}

// Check 6: an internal link to a page (empty path or a trailing slash) gains the locale; anything else stays equal.
export function expectLink(target, linkBase, locale) {
  if (!linkBase || !target.startsWith(linkBase)) return target;
  const rest = target.slice(linkBase.length);
  const path = rest.split(/[#?]/)[0];
  if (path === '' || path.endsWith('/')) return linkBase + locale + '/' + rest;
  return target;
}

// Check 2.
export function checkFrontMatter(en, tr, set) {
  const enValues = new Map(en.frontMatter.map((entry) => [entry.key, entry.value]));
  const trValues = new Map(tr.frontMatter.map((entry) => [entry.key, entry.value]));
  const out = [];
  for (const [key, value] of enValues) {
    if (!trValues.has(key)) {
      out.push(`frontmatter, the key ${key} is missing`);
      continue;
    }
    const translated = trValues.get(key);
    if (set.frontMatter.includes(key)) {
      if (value.trim() !== '' && translated.trim() === '') out.push(`frontmatter, the key ${key} is empty`);
    } else if (translated !== value) {
      out.push(`frontmatter, the key ${key} is not text and differs from the English: ${JSON.stringify(translated)} against ${JSON.stringify(value)}`);
    }
  }
  for (const key of trValues.keys()) if (!enValues.has(key)) out.push(`frontmatter, the key ${key} is not in the English`);
  return out;
}

function resolveImport(rel, from) {
  return from.startsWith('.') ? posix.normalize(posix.join(posix.dirname(rel), from)) : from;
}

// Check 3.
export function checkImports(en, tr, ctx) {
  const a = en.blocks.filter((block) => block.type === 'import');
  const b = tr.blocks.filter((block) => block.type === 'import');
  if (a.length !== b.length) return [`import, the translation has ${b.length} import lines, the English ${a.length}`];
  const out = [];
  a.forEach((x, index) => {
    const y = b[index];
    const names = (block) => block.clause || '(no names)';
    const enPath = resolveImport(ctx.enRel, x.from);
    const trPath = resolveImport(ctx.trRel, y.from);
    if (x.clause !== y.clause) out.push(`import, line ${y.line} imports ${names(y)}, the English line ${x.line} imports ${names(x)}`);
    else if (enPath !== trPath) out.push(`import, line ${y.line} points at ${trPath}, the English line ${x.line} at ${enPath}`);
  });
  return out;
}

// Check 4: the first difference in the sequence of blocks (imports are check 3), or null.
export function structureDifference(en, tr, set) {
  const a = bodyBlocks(en);
  const b = bodyBlocks(tr);
  const head = 'structure differs from the English: ';
  for (let i = 0; i < Math.max(a.length, b.length); i++) {
    const x = a[i];
    const y = b[i];
    if (!x) return `${head}the English has ended, line ${y.line} of the translation is ${blockSignature(y, set)}`;
    if (!y) return `${head}line ${x.line} of the English is ${blockSignature(x, set)}, the translation has ended`;
    const sx = blockSignature(x, set);
    const sy = blockSignature(y, set);
    if (sx !== sy) return `${head}line ${x.line} of the English is ${sx}, line ${y.line} of the translation is ${sy}`;
  }
  return null;
}

export function emptyTextProps(tr, set) {
  const out = [];
  const visit = (tag, line) => {
    const textProps = set.props[tag.name] ?? [];
    for (const prop of tag.props) {
      if (prop.kind === 'string' && textProps.includes(prop.name) && prop.value.trim() === '') {
        out.push(`structure, the text prop ${prop.name} of <${tag.name}> on line ${line} is empty`);
      }
    }
  };
  const walk = (tokens, line) => {
    for (const token of tokens ?? []) {
      if (token.type === 'tag') visit(token, line);
      else if (token.type === 'link') walk(token.children, line);
    }
  };
  for (const block of tr.blocks) {
    if (block.type === 'tag') visit(block, block.line);
    walk(block.tokens, block.line);
  }
  return out;
}

// Check 5: fenced blocks byte for byte; inline code and inline tags as a multiset per block.
export function checkCode(enBlock, trBlock, set) {
  if (enBlock.type === 'code') {
    return enBlock.raw === trBlock.raw ? [] : [`code, the code block on line ${trBlock.line} differs from the English one on line ${enBlock.line}`];
  }
  const pieces = (block) => {
    const out = [];
    const walk = (tokens) => {
      for (const token of tokens) {
        if (token.type === 'code') out.push(token.raw);
        else if (token.type === 'tag') out.push(tagSignature(token, set.props[token.name] ?? [], set.linkBase));
        else if (token.type === 'link') walk(token.children);
      }
    };
    walk(block.tokens);
    return out;
  };
  const { missing, extra } = multisetDiff(pieces(enBlock), pieces(trBlock));
  return [...missing.map((item) => `code, ${item} of the English is missing`), ...extra.map((item) => `code, ${item} is not in the English`)];
}

const isLink = (token) => token.type === 'link' || token.type === 'autolink' || token.type === 'url';

// The links of a block: markdown links and URLs, and the string props of its tags that start with the link base.
function linkItems(block, set) {
  const out = block.tokens.filter(isLink);
  const prop = (tag) => {
    for (const p of tag.props) {
      if (p.kind === 'string' && set.linkBase && p.value.startsWith(set.linkBase)) out.push({ type: 'prop', target: p.value });
    }
  };
  if (block.type === 'tag') prop(block);
  const walk = (tokens) => {
    for (const token of tokens) {
      if (token.type === 'tag') prop(token);
      else if (token.type === 'link') walk(token.children);
    }
  };
  walk(block.tokens);
  return out;
}

// Check 6, per block; a footnote's URLs are check 7.
export function checkLinks(enBlock, trBlock, set, locale) {
  if (enBlock.type === 'footnote') return [];
  const enLinks = linkItems(enBlock, set);
  const trLinks = linkItems(trBlock, set);
  const expected = enLinks.map((link) => expectLink(link.target, set.linkBase, locale));
  const { missing, extra } = multisetDiff(expected, trLinks.map((link) => link.target));
  const out = [];
  const paired = Math.min(missing.length, extra.length);
  for (let i = 0; i < paired; i++) out.push(`link ${extra[i]} should be ${missing[i]}`);
  for (const target of missing.slice(paired)) out.push(`link ${target} of the English is missing`);
  for (const target of extra.slice(paired)) out.push(`link ${target} is not in the English`);
  const used = new Set();
  enLinks.forEach((link, index) => {
    if (link.type !== 'link') return;
    const target = expected[index];
    const match = trLinks.findIndex((other, j) => !used.has(j) && other.type === 'link' && other.target === target);
    if (match === -1) return;
    used.add(match);
    const a = link.title;
    const b = trLinks[match].title;
    if (a === null && b !== null) out.push(`link ${target} has a title, the English has none`);
    else if (a !== null && b === null) out.push(`link ${target} has no title, the English has one`);
    else if (a === '' && b !== '') out.push(`link ${target} has a title, the English title is empty`);
    else if (a !== '' && b === '') out.push(`link ${target} has an empty title, the English has one`);
  });
  return out;
}

// Check 7: footnote ids referenced and defined, and the URLs of each definition.
export function checkFootnotes(en, tr) {
  const refs = (doc) => {
    const ids = new Set();
    const walk = (tokens) => {
      for (const token of tokens) {
        if (token.type === 'footref') ids.add(token.id);
        else if (token.type === 'link') walk(token.children);
      }
    };
    for (const block of doc.blocks) walk(block.tokens);
    return ids;
  };
  const defs = (doc) => new Map(doc.blocks.filter((block) => block.type === 'footnote').map((block) => [block.id, block]));
  const urls = (block) => block.tokens.filter(isLink).map((token) => token.target).join(' ');
  const out = [];
  const [enRefs, trRefs] = [refs(en), refs(tr)];
  for (const id of enRefs) if (!trRefs.has(id)) out.push(`footnote reference [^${id}] of the English is missing`);
  for (const id of trRefs) if (!enRefs.has(id)) out.push(`footnote reference [^${id}] is not in the English`);
  const [enDefs, trDefs] = [defs(en), defs(tr)];
  for (const id of enDefs.keys()) if (!trDefs.has(id)) out.push(`footnote definition [^${id}] of the English is missing`);
  for (const id of trDefs.keys()) if (!enDefs.has(id)) out.push(`footnote definition [^${id}] is not in the English`);
  for (const [id, block] of enDefs) {
    if (!trDefs.has(id)) continue;
    const a = urls(block);
    const b = urls(trDefs.get(id));
    if (a !== b) out.push(`footnote [^${id}] links ${b} instead of ${a}`);
  }
  return out;
}

// Check 8: the multiset of digit runs.
// A thousands separator (space, no-break space, narrow no-break space, dot, comma) may change, so groups are joined first.
const THOUSANDS = new RegExp('(?<=\\d)[ ' + String.fromCharCode(0xa0, 0x202f) + '.,](?=\\d{3}(?!\\d))', 'g');
export function checkNumbers(enProse, trProse) {
  const digits = (text) => text.replace(THOUSANDS, '').match(/\d+/g) ?? [];
  const { missing, extra } = multisetDiff(digits(enProse), digits(trProse));
  return [...missing.map((n) => `number ${n} of the English is missing`), ...extra.map((n) => `number ${n} is not in the English`)];
}

// Check 9.
export function checkKeptTerms(enProse, trProse, keep) {
  return keep
    .filter((term) => termRegExp(term).test(enProse) && !termRegExp(term).test(trProse))
    .map((term) => `keep, the term ${term} of the English is missing (it stays as written)`);
}

// Case-insensitive, with the word boundary of termRegExp (company is not in accompany).
const wordRegExp = (text) => new RegExp('(?<![\\p{L}\\p{N}])' + escapeRegExp(text), 'iu');

// The warning of a preferred glossary term, per unit, case-insensitive.
export function checkTerms(enProse, trProse, terms) {
  return terms
    .filter(({ en, translation }) => wordRegExp(en).test(enProse) && !wordRegExp(translation).test(trProse))
    .map(({ en, translation }) => `term, the glossary term ${en} is not translated as ${translation} (a warning, the reviewer judges it)`);
}

// Check 10, the shape of a translation catalog against the English one. A key the translation lacks is a `missing` unit (Task 4).
export function checkCatalogShape(en, tr) {
  const isObject = (value) => value !== null && typeof value === 'object';
  if (!isObject(tr) || Array.isArray(en) !== Array.isArray(tr)) return [`catalog, the file must hold ${kindOf(en)}, it holds ${kindOf(tr)}`];
  const out = [];
  const walk = (a, b, pointer) => {
    if (!isObject(b)) {
      if (typeof b !== 'string') out.push(nonStringCause(pointer, b));
      else if (isObject(a)) out.push(`catalog, the value at ${pointer} is a string, the English has ${kindOf(a)}`);
      return;
    }
    if (typeof a === 'string' || (isObject(a) && Array.isArray(a) !== Array.isArray(b))) {
      out.push(`catalog, the value at ${pointer} is ${kindOf(b)}, the English has ${kindOf(a)}`);
      return;
    }
    if (!isObject(a)) return;
    for (const key of Object.keys(b)) {
      const child = pointer + '/' + escapeKey(key);
      if (Object.hasOwn(a, key)) walk(a[key], b[key], child);
      else out.push(`catalog, the key ${child} is not in the English`);
    }
  };
  for (const key of Object.keys(tr)) {
    const child = '/' + escapeKey(key);
    if (Object.hasOwn(en, key)) walk(en[key], tr[key], child);
    else out.push(`catalog, the key ${child} is not in the English`);
  }
  return out;
}

// Checks 8, 9 and 10 on one catalog string, and the glossary warning.
export function checkString(en, tr, ctx) {
  if (en.trim() !== '' && tr.trim() === '') return { errors: ['catalog, the string is empty'], warnings: [] };
  const errors = [];
  const { missing, extra } = multisetDiff(en.match(PLACEHOLDER) ?? [], tr.match(PLACEHOLDER) ?? []);
  errors.push(...missing.map((p) => `catalog, the placeholder ${p} of the English is missing`));
  errors.push(...extra.map((p) => `catalog, the placeholder ${p} is not in the English`));
  const length = [...tr].length;
  if (ctx.set.maxLength !== null && length > ctx.set.maxLength) errors.push(`catalog, the string has ${length} characters, more than ${ctx.set.maxLength}`);
  errors.push(...checkNumbers(en, tr), ...checkKeptTerms(en, tr, ctx.keep));
  return { errors: [...new Set(errors)], warnings: checkTerms(en, tr, ctx.terms) };
}

// Checks 2 to 9 of one document unit in one locale. A translation the reader cannot place gives only its reader causes.
export function checkDocument(en, tr, ctx) {
  const { set, locale } = ctx;
  if (tr.errors.length) {
    return { errors: tr.errors.map((e) => `reader, line ${e.line} of the translation cannot be placed: ${e.message}`), warnings: [] };
  }
  const errors = [...checkFrontMatter(en, tr, set), ...checkImports(en, tr, ctx)];
  const structure = structureDifference(en, tr, set);
  if (structure) errors.push(structure);
  errors.push(...emptyTextProps(tr, set), ...checkFootnotes(en, tr));
  if (!structure) {
    const a = bodyBlocks(en);
    const b = bodyBlocks(tr);
    a.forEach((x, index) => {
      const y = b[index];
      errors.push(...checkCode(x, y, set), ...checkLinks(x, y, set, locale));
      const enProse = prosePieces(x, set).join('\n');
      const trProse = prosePieces(y, set).join('\n');
      errors.push(...checkNumbers(enProse, trProse), ...checkKeptTerms(enProse, trProse, ctx.keep));
    });
  }
  for (const [, enValue, trValue] of textFrontMatterPairs(en, tr, set)) {
    errors.push(...checkNumbers(enValue, trValue), ...checkKeptTerms(enValue, trValue, ctx.keep));
  }
  const warnings = checkTerms(documentProse(en, set), documentProse(tr, set), ctx.terms);
  return { errors: [...new Set(errors)], warnings: [...new Set(warnings)] };
}
