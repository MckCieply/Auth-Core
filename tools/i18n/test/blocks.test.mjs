// Tests of the front matter and the block reader (spec 0019, "The block reader"). The fixture copies the shapes of the site's
// pricing.mdx, compare.mdx and index.mdx.
import test from 'node:test';
import assert from 'node:assert/strict';
import { join } from 'node:path';
import { readFrontMatter } from '../lib/frontmatter.mjs';
import { readDocument, tokenize, parseTagAt, BT } from '../lib/blocks.mjs';
import { readText } from '../lib/text.mjs';
import { FIXTURE, lines } from './helpers.mjs';

const doc = (name) => readDocument(readText(join(FIXTURE, 'docs', name)));

function shape(block) {
  const parts = [block.line, block.type, block.depth];
  if (block.type === 'heading') parts.push('h' + block.level);
  if (block.type === 'item') parts.push(block.marker, 'level', block.level);
  if (block.type === 'row') parts.push(block.separator ? 'separator' : block.cells.length + ' cells');
  if (block.type === 'tag') parts.push(block.kind, block.name);
  if (block.type === 'footnote') parts.push(block.id);
  return parts.join(' ');
}

function compact(token) {
  if (token.type === 'text') return ['text', token.value];
  if (token.type === 'code') return ['code', token.value];
  if (token.type === 'tag') return ['tag', token.kind, token.name];
  if (token.type === 'footref') return ['footref', token.id];
  if (token.type === 'link') return [token.image ? 'image' : 'link', token.text, token.target, token.title];
  return [token.type, token.target];
}

test('front matter: scalars, quotes, one level of nesting', () => {
  const sample = lines(
    '---',
    'title: Pricing',
    String.raw`description: "EUR 490 a year, \"flat\" and \\ fair"`,
    "label: 'It''s free'",
    'template: splash  # a comment',
    '# a whole comment line',
    'hero:',
    '  title: Sign-in for products',
    "  tagline: 'One container'",
    'tags: [a, b]',
    'empty:',
    '---',
    '',
    'Body.',
  ).split('\n');
  const { entries, bodyStart, errors } = readFrontMatter(sample);
  assert.deepEqual(errors, []);
  assert.equal(bodyStart, 12);
  assert.deepEqual(entries.map(({ key, value, line }) => [key, value, line]), [
    ['title', 'Pricing', 2],
    ['description', 'EUR 490 a year, "flat" and \\ fair', 3],
    ['label', "It's free", 4],
    ['template', 'splash', 5],
    ['hero.title', 'Sign-in for products', 8],
    ['hero.tagline', 'One container', 9],
    ['tags', '[a, b]', 10],
    ['empty', '', 11],
  ]);
  assert.deepEqual(readFrontMatter(['# Title', '', 'Text']), { entries: [], bodyStart: 0, errors: [] });
});

test('front matter: refused constructs name their line', () => {
  const cases = [
    [['---', 'title: x'], 1, 'the front matter is not closed'],
    [['---', '\ttitle: x', '---'], 2, 'a tab in the front matter is not supported'],
    [['---', 'tags:', '  - a', '---'], 3, 'a list in the front matter is not supported'],
    [['---', 'description: |', '  text', '---'], 2, 'a block scalar (| or >) in the front matter is not supported'],
    [['---', 'hero:', '  title:', '---'], 3, 'front matter nested deeper than one level is not supported'],
    [['---', 'hero:', '  title: x', '    more: y', '---'], 4, 'front matter nested deeper than one level is not supported'],
    [['---', '  title: x', '---'], 2, 'an indented front matter line belongs to no key'],
    [['---', 'title: "x', '---'], 2, 'a double-quoted value is not closed'],
    [['---', "title: 'x", '---'], 2, 'a single-quoted value is not closed'],
    [['---', 'just words', '---'], 2, 'the front matter line cannot be read'],
  ];
  for (const [sample, line, message] of cases) {
    assert.deepEqual(readFrontMatter(sample).errors[0], { line, message }, sample.join(' / '));
  }
});

test('blocks: the shapes of pricing.mdx', () => {
  const { frontMatter, blocks, errors } = doc('pricing.mdx');
  assert.deepEqual(errors, []);
  assert.deepEqual(frontMatter.map((entry) => entry.key), ['title', 'description']);
  assert.deepEqual(blocks.map(shape), [
    '6 import 0', '8 paragraph 0', '10 tag 0 open CardGrid', '11 tag 1 open Card',
    '12 item 2 - level 0', '13 item 2 - level 0', '14 item 2 - level 0', '15 item 2 - level 0',
    '16 tag 1 close Card', '17 tag 1 open Card', '18 paragraph 2',
    '20 item 2 - level 0', '21 item 2 - level 0', '22 item 2 - level 0',
    '24 paragraph 2', '25 tag 1 close Card', '26 tag 0 close CardGrid', '28 paragraph 0',
  ]);
  const [imports] = blocks;
  assert.deepEqual([imports.clause, imports.from], ['{ CardGrid, Card, LinkButton }', '@astrojs/starlight/components']);
  assert.deepEqual(blocks[3].props, [{ name: 'title', kind: 'string', value: 'Free' }]);
  const buy = blocks.find((block) => block.line === 24);
  assert.deepEqual(buy.tokens.filter((token) => token.type === 'tag').map((token) => `${token.kind} ${token.name}`), [
    'open div', 'open LinkButton', 'close LinkButton', 'close div',
  ]);
  assert.deepEqual(buy.tokens.filter((token) => token.type === 'text').map((token) => token.value), ['Write to buy']);
  const last = blocks.at(-1);
  assert.equal(last.raw.split('\n').length, 2);
  assert.deepEqual(last.tokens.filter((token) => token.type === 'link').map(compact), [
    ['link', 'License', '/Auth-Core/license/', 'License'],
  ]);
});

test('blocks: the shapes of compare.mdx', () => {
  const { blocks, errors } = doc('compare.mdx');
  assert.deepEqual(errors, []);
  assert.deepEqual(blocks.map(shape), [
    '6 import 0', '7 import 0', '9 heading 0 h2',
    '11 tag 0 open CardGrid', '12 tag 1 open Card', '13 paragraph 2', '14 tag 1 close Card',
    '15 tag 1 open Card', '16 paragraph 2', '17 tag 1 close Card', '18 tag 0 close CardGrid',
    '20 heading 0 h2', '22 tag 0 open Picks',
    '24 row 1 3 cells', '25 row 1 separator', '26 row 1 3 cells', '27 row 1 3 cells', '28 row 1 3 cells',
    '30 tag 0 close Picks', '32 paragraph 0',
    '34 footnote 0 ba-docs', '35 footnote 0 ba-2fa', '36 footnote 0 ba-passkey', '37 footnote 0 kc-home', '39 paragraph 0',
  ]);
  assert.deepEqual([blocks[1].clause, blocks[1].from], ['Picks', '../../components/Picks.astro']);
  assert.deepEqual(blocks[13].cells, ['', 'Pick it when', 'Auth-Core instead when']);
  assert.deepEqual(blocks[14].cells, ['---', '---', '---']);
  assert.equal(blocks[14].text, '');
  assert.deepEqual(blocks[15].tokens.filter((token) => token.type === 'footref').map((token) => token.id), [
    'ba-docs', 'ba-2fa', 'ba-passkey',
  ]);
  assert.deepEqual(blocks[17].cells.at(-1), '');
  assert.deepEqual(blocks[20].tokens.map(compact), [
    ['text', 'Better Auth, documentation: '],
    ['url', 'https://www.better-auth.com/docs/introduction'],
  ]);
});

test('blocks: list items, continuations and nesting', () => {
  const dated = readDocument('Wir starten am\n2. Mai 2026.\n');
  assert.deepEqual(dated.errors, []);
  assert.deepEqual(dated.blocks.map((block) => [block.type, block.text]), [['paragraph', 'Wir starten am\n2. Mai 2026.']]);
  const interrupted = readDocument('Text\n1. item\n');
  assert.deepEqual(interrupted.blocks.map((block) => block.type), ['paragraph', 'item']);
  const { blocks, errors } = readDocument('1. First\n   still first\n2. Second\n   - nested a\n   - nested b\n     more b\n\n- dash\n* star\n');
  assert.deepEqual(errors, []);
  assert.deepEqual(blocks.map((block) => [block.line, block.type, block.marker, block.level, block.text]), [
    [1, 'item', '1.', 0, 'First\nstill first'],
    [3, 'item', '1.', 0, 'Second'],
    [4, 'item', '-', 1, 'nested a'],
    [5, 'item', '-', 1, 'nested b\nmore b'],
    [8, 'item', '-', 0, 'dash'],
    [9, 'item', '*', 0, 'star'],
  ]);
  const more = readDocument('+ plus\n\n1) paren\n\nLine one  \nline two\n\n#\n\n###### six\n');
  assert.deepEqual(more.errors, []);
  assert.deepEqual(more.blocks.map((block) => [block.line, block.type, block.marker ?? block.level, block.raw, block.text]), [
    [1, 'item', '+', '+ plus', 'plus'],
    [3, 'item', '1)', '1) paren', 'paren'],
    [5, 'paragraph', undefined, 'Line one  \nline two', 'Line one  \nline two'],
    [8, 'heading', 1, '#', ''],
    [10, 'heading', 6, '###### six', 'six'],
  ]);
  assert.equal(readDocument('End  \n').blocks[0].raw, 'End');
  assert.equal(readDocument('a \nb\n').blocks[0].raw, 'a\nb');
  {
    const BT3 = BT + BT + BT;
    const { blocks, errors } = readDocument(
      ["import 'x';", '', BT3 + 'js title', 'let a;', BT3, '', '~~~', 'tilde', '~~~', '', '---', '', '<Card>', '  ' + BT3, '  indented', '  ' + BT3, '</Card>', ''].join('\n'),
    );
    assert.deepEqual(errors, []);
    assert.deepEqual(blocks.map((block) => [block.line, block.type, block.info, block.clause, block.from]), [
      [1, 'import', undefined, '', 'x'],
      [3, 'code', 'js title', undefined, undefined],
      [7, 'code', '', undefined, undefined],
      [11, 'rule', undefined, undefined, undefined],
      [13, 'tag', undefined, undefined, undefined],
      [14, 'code', '', undefined, undefined],
      [17, 'tag', undefined, undefined, undefined],
    ]);
    assert.equal(blocks[1].raw, BT3 + 'js title\nlet a;\n' + BT3);
    assert.equal(blocks[2].raw, '~~~\ntilde\n~~~');
    assert.equal(blocks[5].raw, BT3 + '\nindented\n' + BT3);
    assert.equal(blocks[5].depth, 1);
  }
});

test('tokens: code, tags, links with titles, footnote references, autolinks and URLs', () => {
  const text = 'Run ' + BT + 'npm test' + BT + ' and <CurrentVersion /> now, see [the **guide**](/Auth-Core/start/ "Start") or ' +
    '![logo](/Auth-Core/logo.svg), a note[^n1], <https://example.com> and https://example.com/a.';
  const { tokens, errors } = tokenize(text);
  assert.deepEqual(errors, []);
  assert.deepEqual(tokens.map(compact), [
    ['text', 'Run '], ['code', 'npm test'], ['text', ' and '], ['tag', 'self', 'CurrentVersion'], ['text', ' now, see '],
    ['link', 'the **guide**', '/Auth-Core/start/', 'Start'], ['text', ' or '], ['image', 'logo', '/Auth-Core/logo.svg', null],
    ['text', ', a note'], ['footref', 'n1'], ['text', ', '], ['autolink', 'https://example.com'], ['text', ' and '],
    ['url', 'https://example.com/a'], ['text', '.'],
  ]);
  assert.equal(tokens[1].raw, BT + 'npm test' + BT);
  assert.deepEqual(tokens[5].children.map(compact), [['text', 'the **guide**']]);
  const escaped = tokenize('[a](</Auth-Core/a b/> "") and \\' + BT + 'x\\' + BT);
  assert.deepEqual(escaped.tokens.map(compact), [
    ['link', 'a', '/Auth-Core/a b/', ''],
    ['text', ' and \\' + BT + 'x\\' + BT],
  ]);
  assert.deepEqual(tokenize('**https://x.com/a**').tokens.map(compact), [['text', '**'], ['url', 'https://x.com/a'], ['text', '**']]);
  assert.deepEqual(tokenize('see https://en.wikipedia.org/wiki/X_(y).').tokens.map(compact), [
    ['text', 'see '], ['url', 'https://en.wikipedia.org/wiki/X_(y)'], ['text', '.'],
  ]);
  assert.deepEqual(tokenize('https://x.com/a_b*c').tokens.map(compact), [['url', 'https://x.com/a_b*c']]);
  assert.deepEqual(tokenize('[t](/p/ (Hint))').tokens.map(compact), [['link', 't', '/p/', 'Hint']]);
  assert.deepEqual(tokenize('a <b c="1 d'), { tokens: [{ type: 'text', value: 'a <b c="1 d' }], errors: ['an inline tag cannot be read'] });
});

test('tags: string, expression, boolean and spread props', () => {
  const line = '<Card title="Free" icon={"star"} wide {...rest} style={{ a: "}" }}>';
  const { end, tag } = parseTagAt(line, 0);
  assert.equal(end, line.length);
  assert.deepEqual([tag.kind, tag.name, tag.raw], ['open', 'Card', line]);
  assert.deepEqual(tag.props, [
    { name: 'title', kind: 'string', value: 'Free' },
    { name: 'icon', kind: 'expression', raw: '{"star"}' },
    { name: 'wide', kind: 'boolean' },
    { kind: 'spread', raw: '{...rest}' },
    { name: 'style', kind: 'expression', raw: '{{ a: "}" }}' },
  ]);
  assert.equal(parseTagAt('<br>', 0).tag.kind, 'self');
  assert.equal(parseTagAt('<StartBento />', 0).tag.kind, 'self');
  assert.equal(parseTagAt('<Card title="a"wide>', 0), null);
  assert.equal(parseTagAt('<Card title="a"', 0), null);
  assert.deepEqual(parseTagAt('</Card > rest', 0), { end: 8, tag: { name: 'Card', kind: 'close', props: [], raw: '</Card >' } });
  assert.equal(parseTagAt('<Card style={{\n a: 1 }}>', 0), null);
  assert.equal(parseTagAt('x <b>', 2).end, 5);
});

test('blocks: refused constructs are errors naming the line', () => {
  const cases = [
    ['\tTabbed line.\n', 1, 'a tab in the indentation is not supported'],
    ['</Card>\n', 1, 'the closing tag </Card> closes nothing'],
    ['<CardGrid>\n</Card>\n</CardGrid>\n', 2, 'the closing tag </Card> does not match the open <CardGrid> of line 1'],
    ['<Card>\n  x\n  </Card>\n', 3, 'the closing tag </Card> is indented 2, its opening tag 0'],
    ['<CardGrid>\n  <Card>\n x\n  </Card>\n</CardGrid>\n', 3, 'the line is indented less than its open tag <Card> of line 2'],
    ['<Card>\n    deep\n  shallow\n</Card>\n', 3, 'the line is indented less than the other lines inside <Card> of line 1'],
    ['- item\n\n  second paragraph\n', 3, 'a second paragraph inside a list item is not supported'],
    ['Text.\n\n    indented code\n', 3, 'indented code is not supported; use a fenced block'],
    ['# Title\n  indented\n', 2, 'the indented line continues nothing'],
    [BT + BT + BT + 'js\nlet a;\n', 1, 'the code block is not closed'],
    ['| a | b |\nnot a row\n', 2, 'a line right after a table row must be a table row or blank'],
    ['<Card>\n  import x from "y";\n</Card>\n', 2, 'an import line inside a tag is not supported'],
    ['import nonsense\n', 1, 'the import line cannot be read'],
    ['export const a = 1;\n', 1, 'an export line is not supported'],
    ['Title\n=====\n', 2, 'a setext heading (a line of = or - under text) is not supported'],
    ['> quoted\n', 1, 'a block quote is not supported'],
    ['<!-- note -->\n', 1, 'an HTML comment is not supported'],
    ['{props.title}\n', 1, 'an MDX expression block is not supported'],
    ['[ref]: https://example.com\n', 1, 'a link reference definition is not supported'],
    ['| a | b\n', 1, 'a table row must end with |'],
    ['<Card title="a\n', 1, 'a tag that does not end on its line is not supported'],
    ['- item\nlazy line\n', 2, 'an unindented line inside a list item or footnote is not supported; indent it'],
    ['<Card>\n  x\n', 1, 'the tag <Card> is not closed'],
    ['A </b> here.\n', 1, 'the inline tag </b> closes nothing'],
    ['A <b>bold here.\n', 1, 'the inline tag <b> is not closed in its block'],
    ['A <b c="1 d here.\n', 1, 'an inline tag cannot be read'],
  ];
  for (const [source, line, message] of cases) {
    assert.deepEqual(readDocument(source).errors[0], { line, message }, JSON.stringify(source));
  }
});

test("blocks: the fixture's Polish pages read without errors and have the English structure", () => {
  for (const name of ['compare.mdx', 'index.mdx', 'pricing.mdx']) {
    const en = doc(name);
    const pl = doc('pl/' + name);
    assert.deepEqual(en.errors, [], name);
    assert.deepEqual(pl.errors, [], 'pl/' + name);
    assert.deepEqual(pl.blocks.map(shape), en.blocks.map(shape), name);
    assert.deepEqual(pl.frontMatter.map((entry) => entry.key), en.frontMatter.map((entry) => entry.key), name);
  }
  assert.deepEqual(doc('index.mdx').blocks.map(shape), ['9 import 0', '11 tag 0 self StartBento']);
  assert.deepEqual(doc('index.mdx').frontMatter.map((entry) => entry.key), ['title', 'description', 'template', 'hero.title']);
});
