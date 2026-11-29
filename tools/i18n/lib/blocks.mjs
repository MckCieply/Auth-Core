// The block reader of spec 0019 ("The block reader"): a line-based reader of Markdown and MDX, no parser dependency. A document
// is its front matter and an ordered list of blocks; each block's prose is split into inline tokens (text, code, tags, links,
// footnote references, autolinks, URLs). A construct the reader cannot place is an error naming its line, never a silent pass.
import { normalise } from './text.mjs';
import { readFrontMatter } from './frontmatter.mjs';

export const BT = String.fromCharCode(96);
const PUNCT = new RegExp('[!-/:-@[-' + BT + '{-~]');
const FENCE = new RegExp('^(' + BT + '{3,}|~{3,})(.*)$');
const IMPORT = /^import\s+(.+?)\s+from\s+(['"])([^'"]+)\2;?$/;
const IMPORT_BARE = /^import\s+(['"])([^'"]+)\1;?$/;
const HEADING = /^(#{1,6})(?:[ \t]+(.*?)(?:[ \t]+#+)?)?$/;
const RULE = /^(?:(?:-[ \t]*){3,}|(?:\*[ \t]*){3,}|(?:_[ \t]*){3,})$/;
const SETEXT = /^(?:=+|-+)$/;
const FOOTNOTE = /^\[\^([^\]\s]+)\]:[ \t]*(.*)$/;
const REFDEF = /^\[[^\]]+\]:/;
const ITEM = /^([-*+]|\d{1,9}[.)])[ \t]+(.*)$/;
const CLOSE = /^<\/([A-Za-z][\w.:-]*)\s*>$/;
const TAG_NAME = /^[A-Za-z][\w.:-]*/;
const PROP_NAME = /^[A-Za-z_:][\w.:-]*/;
const AUTOLINK_LINE = /^<[A-Za-z][A-Za-z0-9+.-]*:[^\s>]*>/;
const AUTOLINK = /^<([A-Za-z][A-Za-z0-9+.-]*:[^\s<>]*)>/;
const VOID = new Set(['area', 'base', 'br', 'col', 'embed', 'hr', 'img', 'input', 'link', 'meta', 'source', 'track', 'wbr']);

function runLength(text, start, char) {
  let end = start;
  while (text[end] === char) end += 1;
  return end - start;
}

// The start of the next run of exactly `run` backticks at or after `from`, or -1.
function findClosingRun(text, from, run) {
  let i = from;
  while (i < text.length) {
    if (text[i] === BT) {
      const length = runLength(text, i, BT);
      if (length === run) return i;
      i += length;
    } else {
      i += 1;
    }
  }
  return -1;
}

// The index after the brace that closes the one at `start`; quotes of all three kinds are skipped; -1 at a newline or the end.
function skipBraces(text, start) {
  let depth = 0;
  let quote = null;
  for (let i = start; i < text.length; i++) {
    const c = text[i];
    if (c === '\n') return -1;
    if (quote) {
      if (c === '\\') i += 1;
      else if (c === quote) quote = null;
      continue;
    }
    if (c === '"' || c === "'" || c === BT) quote = c;
    else if (c === '{') depth += 1;
    else if (c === '}') {
      depth -= 1;
      if (depth === 0) return i + 1;
    }
  }
  return -1;
}

// An MDX/HTML tag starting at `start` (the `<`), on one line, or null.
export function parseTagAt(text, start) {
  let i = start + 1;
  const closing = text[i] === '/';
  if (closing) i += 1;
  const nameMatch = TAG_NAME.exec(text.slice(i));
  if (!nameMatch) return null;
  const name = nameMatch[0];
  i += name.length;
  if (closing) {
    const end = /^\s*>/.exec(text.slice(i));
    if (!end || end[0].includes('\n')) return null;
    i += end[0].length;
    return { end: i, tag: { name, kind: 'close', props: [], raw: text.slice(start, i) } };
  }
  const props = [];
  const done = (kind) => ({ end: i, tag: { name, kind, props, raw: text.slice(start, i) } });
  while (i < text.length) {
    const before = i;
    while (text[i] === ' ' || text[i] === '\t') i += 1;
    if (text.startsWith('/>', i)) {
      i += 2;
      return done('self');
    }
    if (text[i] === '>') {
      i += 1;
      return done(VOID.has(name.toLowerCase()) ? 'self' : 'open');
    }
    if (i === before) return null;
    if (text[i] === '{') {
      const end = skipBraces(text, i);
      if (end === -1 || !text.startsWith('{...', i)) return null;
      props.push({ kind: 'spread', raw: text.slice(i, end) });
      i = end;
      continue;
    }
    const propMatch = PROP_NAME.exec(text.slice(i));
    if (!propMatch) return null;
    const propName = propMatch[0];
    i += propName.length;
    if (text[i] !== '=') {
      props.push({ name: propName, kind: 'boolean' });
      continue;
    }
    i += 1;
    const quote = text[i];
    if (quote === '"' || quote === "'") {
      const end = text.indexOf(quote, i + 1);
      if (end === -1 || text.slice(i + 1, end).includes('\n')) return null;
      props.push({ name: propName, kind: 'string', value: text.slice(i + 1, end) });
      i = end + 1;
    } else if (quote === '{') {
      const end = skipBraces(text, i);
      if (end === -1) return null;
      props.push({ name: propName, kind: 'expression', raw: text.slice(i, end) });
      i = end;
    } else {
      return null;
    }
  }
  return null;
}

// A link or image starting at `start` (`[` or `![`): [text](target "title"), or null.
export function parseLink(text, start) {
  const image = text[start] === '!';
  const open = image ? start + 1 : start;
  let depth = 0;
  let close = -1;
  for (let i = open; i < text.length; ) {
    const c = text[i];
    if (c === '\\') {
      i += 2;
      continue;
    }
    if (c === BT) {
      const run = runLength(text, i, BT);
      const end = findClosingRun(text, i + run, run);
      i = end === -1 ? i + run : end + run;
      continue;
    }
    if (c === '[') depth += 1;
    if (c === ']') {
      depth -= 1;
      if (depth === 0) {
        close = i;
        break;
      }
    }
    i += 1;
  }
  if (close === -1 || text[close + 1] !== '(') return null;
  let j = close + 2;
  while (text[j] === ' ') j += 1;
  let target;
  if (text[j] === '<') {
    const end = text.indexOf('>', j);
    if (end === -1) return null;
    target = text.slice(j + 1, end);
    j = end + 1;
  } else {
    const from = j;
    let parens = 0;
    while (j < text.length && !/\s/.test(text[j])) {
      if (text[j] === '(') parens += 1;
      else if (text[j] === ')') {
        if (parens === 0) break;
        parens -= 1;
      }
      j += 1;
    }
    target = text.slice(from, j);
  }
  while (text[j] === ' ') j += 1;
  let title = null;
  const quote = text[j];
  if (quote === '"' || quote === "'" || quote === '(') {
    const closer = quote === '(' ? ')' : quote;
    let k = j + 1;
    let value = '';
    while (k < text.length && text[k] !== closer) {
      if (text[k] === '\\' && k + 1 < text.length) {
        value += text[k + 1];
        k += 2;
      } else {
        value += text[k];
        k += 1;
      }
    }
    if (k >= text.length) return null;
    title = value;
    j = k + 1;
    while (text[j] === ' ') j += 1;
  }
  if (text[j] !== ')') return null;
  const label = text.slice(open + 1, close);
  const inner = tokenize(label);
  return {
    end: j + 1,
    token: { type: 'link', image, text: label, children: inner.tokens, target, title, raw: text.slice(start, j + 1) },
    errors: inner.errors,
  };
}

export function tokenize(text) {
  const tokens = [];
  const errors = [];
  let buffer = '';
  const flush = () => {
    if (buffer) tokens.push({ type: 'text', value: buffer });
    buffer = '';
  };
  let i = 0;
  while (i < text.length) {
    const c = text[i];
    if (c === '\\' && i + 1 < text.length && PUNCT.test(text[i + 1])) {
      buffer += text.slice(i, i + 2);
      i += 2;
      continue;
    }
    if (c === BT) {
      const run = runLength(text, i, BT);
      const close = findClosingRun(text, i + run, run);
      if (close === -1) {
        buffer += text.slice(i, i + run);
        i += run;
        continue;
      }
      flush();
      tokens.push({ type: 'code', raw: text.slice(i, close + run), value: text.slice(i + run, close) });
      i = close + run;
      continue;
    }
    if (c === '[' && text[i + 1] === '^') {
      const ref = /^\[\^([^\]\s]+)\]/.exec(text.slice(i));
      if (ref) {
        flush();
        tokens.push({ type: 'footref', id: ref[1] });
        i += ref[0].length;
        continue;
      }
    }
    if (c === '[' || (c === '!' && text[i + 1] === '[')) {
      const link = parseLink(text, i);
      if (link) {
        flush();
        tokens.push(link.token);
        errors.push(...link.errors);
        i = link.end;
        continue;
      }
    }
    if (c === '<') {
      const auto = AUTOLINK.exec(text.slice(i));
      if (auto) {
        flush();
        tokens.push({ type: 'autolink', target: auto[1], raw: auto[0] });
        i += auto[0].length;
        continue;
      }
      if (/^<\/?[A-Za-z]/.test(text.slice(i, i + 3))) {
        const tag = parseTagAt(text, i);
        if (tag) {
          flush();
          tokens.push({ type: 'tag', ...tag.tag });
          i = tag.end;
          continue;
        }
        errors.push('an inline tag cannot be read');
      }
    }
    if (c === 'h' && /^https?:\/\//.test(text.slice(i, i + 8)) && !(i > 0 && /[\p{L}\p{N}]/u.test(text[i - 1]))) {
      let end = i;
      while (end < text.length && !/[\s<]/.test(text[end])) end += 1;
      for (;;) {
        const last = text[end - 1];
        const url = text.slice(i, end);
        const unbalanced = last === ')' && url.split(')').length > url.split('(').length;
        if (end > i && ('.,;:!?*_'.includes(last) || unbalanced)) end -= 1;
        else break;
      }
      flush();
      tokens.push({ type: 'url', target: text.slice(i, end) });
      i = end;
      continue;
    }
    buffer += c;
    i += 1;
  }
  flush();
  return { tokens, errors };
}

// The cells of a table row, trimmed; a | inside inline code or after a backslash is not a separator.
function splitCells(row) {
  const inner = row.slice(1, -1);
  const cells = [];
  let cell = '';
  let code = 0;
  for (let i = 0; i < inner.length; i++) {
    const c = inner[i];
    if (c === '\\' && inner[i + 1] === '|') {
      cell += '\\|';
      i += 1;
    } else if (c === BT) {
      const run = runLength(inner, i, BT);
      if (code === 0) code = run;
      else if (code === run) code = 0;
      cell += inner.slice(i, i + run);
      i += run - 1;
    } else if (c === '|' && code === 0) {
      cells.push(cell.trim());
      cell = '';
    } else {
      cell += c;
    }
  }
  cells.push(cell.trim());
  return cells;
}

function isClosingFence(trimmed, mark) {
  return trimmed.length >= mark.length && [...trimmed].every((c) => c === mark[0]);
}

// raw, text and tokens of a finished block; inline tags must balance inside it.
function finish(block, fail) {
  delete block.trail;
  block.raw = block.src.join('\n');
  block.text = block.content.join('\n');
  delete block.src;
  delete block.content;
  const { tokens, errors } = tokenize(block.text);
  block.tokens = tokens;
  for (const message of new Set(errors)) fail(block.line, message);
  const open = [];
  for (const token of tokens) {
    if (token.type !== 'tag') continue;
    if (token.kind === 'open') open.push(token.name);
    if (token.kind === 'close') {
      if (open.at(-1) === token.name) open.pop();
      else fail(block.line, `the inline tag </${token.name}> closes nothing`);
    }
  }
  for (const name of open) fail(block.line, `the inline tag <${name}> is not closed in its block`);
}

export function readDocument(text) {
  const lines = normalise(text).split('\n');
  if (lines.at(-1) === '') lines.pop();
  const front = readFrontMatter(lines);
  const errors = [...front.errors];
  const blocks = [];
  const stack = [];
  const ROOT = { name: null, indent: 0, base: 0, line: 0 };
  let lists = [];
  let current = null;
  let blank = true;
  let afterRow = false;
  const fail = (line, message) => errors.push({ line, message });
  let trail = '';
  const append = (block, body) => {
    if (block.trail) {
      block.src[block.src.length - 1] += block.trail;
      block.content[block.content.length - 1] += block.trail;
    }
    block.src.push(body);
    block.content.push(body);
    block.trail = trail;
  };
  const make = (type, line, body, content, extra = {}) => {
    const block = { type, line, depth: stack.length, ...extra, src: [body], content, trail };
    blocks.push(block);
    return block;
  };
  const startItem = (rel, match, line, body) => {
    while (lists.length && lists.at(-1).indent >= rel) lists.pop();
    const level = lists.length;
    lists.push({ indent: rel });
    const marker = /^\d/.test(match[1]) ? '1' + match[1].slice(-1) : match[1];
    current = make('item', line, body, [match[2]], { marker, level });
  };

  for (let i = front.bodyStart; i < lines.length; i++) {
    const line = lines[i];
    const number = i + 1;
    if (line.trim() === '') {
      blank = true;
      current = null;
      afterRow = false;
      continue;
    }
    const wasBlank = blank;
    blank = false;
    if (/^ *\t/.test(line)) {
      fail(number, 'a tab in the indentation is not supported');
      continue;
    }
    const indent = line.length - line.trimStart().length;
    const body = line.slice(indent).trimEnd();
    const tail = /[ \t]+$/.exec(line);
    trail = tail && /^ {2,}$/.test(tail[0]) ? tail[0] : '';

    const close = CLOSE.exec(body);
    if (close) {
      const top = stack.at(-1);
      if (!top) {
        fail(number, `the closing tag </${close[1]}> closes nothing`);
      } else if (top.name !== close[1]) {
        fail(number, `the closing tag </${close[1]}> does not match the open <${top.name}> of line ${top.line}`);
      } else {
        if (top.indent !== indent) fail(number, `the closing tag </${close[1]}> is indented ${indent}, its opening tag ${top.indent}`);
        stack.pop();
        make('tag', number, body, [], { kind: 'close', name: close[1], props: [] });
      }
      lists = [];
      current = null;
      afterRow = false;
      continue;
    }

    const frame = stack.at(-1) ?? ROOT;
    if (indent < frame.indent) {
      fail(number, `the line is indented less than its open tag <${frame.name}> of line ${frame.line}`);
      continue;
    }
    if (frame.base === undefined) frame.base = indent;
    const rel = indent - frame.base;
    if (rel < 0) {
      fail(number, `the line is indented less than the other lines inside <${frame.name}> of line ${frame.line}`);
      continue;
    }
    if (rel > 0) {
      const item = ITEM.exec(body);
      if (item && lists.length) startItem(rel, item, number, body);
      else if (!wasBlank && current) {
        append(current, body);
      } else if (lists.length) fail(number, 'a second paragraph inside a list item is not supported');
      else if (rel >= 4) fail(number, 'indented code is not supported; use a fenced block');
      else fail(number, 'the indented line continues nothing');
      continue;
    }

    const fence = FENCE.exec(body);
    if (fence) {
      const src = [body];
      let closed = false;
      let j = i + 1;
      for (; j < lines.length; j++) {
        const raw = lines[j];
        const lead = raw.length - raw.trimStart().length;
        src.push(raw.slice(Math.min(indent, lead)));
        if (isClosingFence(raw.trim(), fence[1])) {
          closed = true;
          break;
        }
      }
      if (!closed) fail(number, 'the code block is not closed');
      const block = make('code', number, body, [], { info: fence[2].trim() });
      block.src = src;
      i = closed ? j : lines.length;
      lists = [];
      current = null;
      afterRow = false;
      continue;
    }
    if (afterRow && !body.startsWith('|')) {
      fail(number, 'a line right after a table row must be a table row or blank');
      afterRow = false;
      continue;
    }
    if (/^import[\s{'"*]/.test(body) && (wasBlank || !current)) {
      const named = IMPORT.exec(body);
      const bare = IMPORT_BARE.exec(body);
      if (stack.length) fail(number, 'an import line inside a tag is not supported');
      else if (named) make('import', number, body, [], { clause: named[1].replace(/\s+/g, ' '), from: named[3] });
      else if (bare) make('import', number, body, [], { clause: '', from: bare[2] });
      else fail(number, 'the import line cannot be read');
      lists = [];
      current = null;
      continue;
    }
    if (/^export\s/.test(body) && (wasBlank || !current)) {
      fail(number, 'an export line is not supported');
      current = null;
      continue;
    }
    const heading = HEADING.exec(body);
    if (heading) {
      make('heading', number, body, [heading[2] ?? ''], { level: heading[1].length });
      lists = [];
      current = null;
      continue;
    }
    if (SETEXT.test(body) && !wasBlank && current?.type === 'paragraph') {
      fail(number, 'a setext heading (a line of = or - under text) is not supported');
      current = null;
      continue;
    }
    if (RULE.test(body)) {
      make('rule', number, body, []);
      lists = [];
      current = null;
      continue;
    }
    if (body.startsWith('>')) {
      fail(number, 'a block quote is not supported');
      current = null;
      continue;
    }
    if (body.startsWith('<!--')) {
      fail(number, 'an HTML comment is not supported');
      current = null;
      continue;
    }
    if (body.startsWith('{')) {
      fail(number, 'an MDX expression block is not supported');
      current = null;
      continue;
    }
    const footnote = FOOTNOTE.exec(body);
    if (footnote) {
      lists = [];
      current = make('footnote', number, body, [footnote[2]], { id: footnote[1] });
      continue;
    }
    if (REFDEF.test(body) && !body.startsWith('[^')) {
      fail(number, 'a link reference definition is not supported');
      current = null;
      continue;
    }
    if (body.startsWith('|')) {
      if (body.length < 2 || !body.endsWith('|')) {
        fail(number, 'a table row must end with |');
        current = null;
        continue;
      }
      const cells = splitCells(body);
      const separator = cells.every((cell) => /^:?-+:?$/.test(cell));
      make('row', number, body, separator ? [] : [cells.join('\n')], { cells, separator });
      lists = [];
      current = null;
      afterRow = true;
      continue;
    }
    const item = ITEM.exec(body);
    // CommonMark: only a list that starts at 1 interrupts a paragraph; any other number is paragraph text
    const interrupts = !(current?.type === 'paragraph' && !wasBlank && /^\d/.test(body) && !/^1[.)]/.test(body));
    if (item && interrupts) {
      lists = [];
      startItem(0, item, number, body);
      continue;
    }
    if (/^<[A-Za-z]/.test(body) && !AUTOLINK_LINE.test(body)) {
      const tag = parseTagAt(body, 0);
      if (!tag) {
        fail(number, 'a tag that does not end on its line is not supported');
        current = null;
        continue;
      }
      if (tag.end === body.length) {
        make('tag', number, body, [], { kind: tag.tag.kind, name: tag.tag.name, props: tag.tag.props });
        if (tag.tag.kind === 'open') stack.push({ name: tag.tag.name, indent, line: number, base: undefined });
        lists = [];
        current = null;
        continue;
      }
    }
    if (!wasBlank && current?.type === 'paragraph') {
      append(current, body);
      continue;
    }
    if (!wasBlank && current) {
      fail(number, 'an unindented line inside a list item or footnote is not supported; indent it');
      continue;
    }
    lists = [];
    current = make('paragraph', number, body, [body]);
  }

  for (const frame of stack) fail(frame.line, `the tag <${frame.name}> is not closed`);
  for (const block of blocks) finish(block, fail);
  errors.sort((a, b) => a.line - b.line);
  return { frontMatter: front.entries, bodyStart: front.bodyStart, blocks, errors };
}
