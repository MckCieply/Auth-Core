// The files for coding agents (spec 0022, A2 and A3): a Markdown copy of every English page, llms.txt, llms-full.txt and the list
// of OpenAPI copies. Pure functions; site/scripts/llms.mjs reads the sources and writes dist/. Tested in scripts/llms.test.mjs.
// Every output depends only on the inputs, never on the order of a directory listing, a clock or the platform.
import { DEVELOPER_PAGES } from './developer-pages.mjs';
import { NAV_SLUGS } from './site-nav.mjs';
import { STEP_YAML } from './start-copy.mjs';
import { compareVersions, firstSentence, serverVersions } from './versions.mjs';

export const ORIGIN = 'https://mckcieply.github.io';
export const SITE = ORIGIN + '/Auth-Core/';
export const REPOSITORY = 'https://github.com/MckCieply/Auth-Core';
export const SUMMARY_LIMIT = 400;

const BASE_PATH = '/Auth-Core/';
const FENCE = /^\s*(```|~~~)/;
const TAG = /<(\/?)([A-Za-z][A-Za-z0-9]*)((?:\s+[A-Za-z][\w-]*(?:="[^"]*")?)*)\s*(\/?)>/g;
const ATTRIBUTE = /([A-Za-z][\w-]*)(?:="([^"]*)")?/g;
const CODE_SPAN = /`[^`\n]*`/g;
const IMPORT = /^import\s.+\sfrom\s+['"][^'"]+['"];?\s*$/;
const SITE_LINK = /\]\((\/[^)\s]*)/g;
const FRAGMENT_LINK = /\]\((#[^)\s]*)/g;
const VERSION_FILE = /^(\d+\.\d+\.\d+)\.json$/;

const lf = (text) => String(text).replace(/\r\n/g, '\n');

// The front matter's top-level "key: value" lines; a quoted value is read as a JSON string, an indented or empty one is skipped.
export function parseFrontMatter(page, text) {
  const source = lf(text);
  const found = /^---\n([\s\S]*?)\n---\n/.exec(source);
  if (!found) throw new Error(page + ': no front matter');
  const data = {};
  for (const line of found[1].split('\n')) {
    const pair = /^([A-Za-z][A-Za-z0-9_]*):[ \t]*(.*)$/.exec(line);
    if (!pair || pair[2].trim() === '') continue;
    const value = pair[2].trim();
    if (value.startsWith('"')) {
      try {
        data[pair[1]] = JSON.parse(value);
      } catch {
        throw new Error(page + ': the front matter value of ' + pair[1] + ' is not a valid quoted string');
      }
    }
    else if (value.startsWith("'")) data[pair[1]] = value.slice(1, -1).replaceAll("''", "'");
    else data[pair[1]] = value;
  }
  if (!data.title || !data.description) throw new Error(page + ': the front matter needs a title and a description');
  return { data, body: source.slice(found[0].length) };
}

function attributesOf(text) {
  const attributes = {};
  for (const match of text.matchAll(ATTRIBUTE)) attributes[match[1]] = match[2] ?? true;
  return attributes;
}

// Strings and tags, in order. Import lines go; lines in a code fence and tags in a code span are text.
function tokens(body) {
  const out = [];
  let fenced = false;
  for (const line of lf(body).split('\n')) {
    if (FENCE.test(line)) {
      fenced = !fenced;
      out.push(line + '\n');
      continue;
    }
    if (fenced) {
      out.push(line + '\n');
      continue;
    }
    if (IMPORT.test(line)) continue;
    const spans = [...line.matchAll(CODE_SPAN)].map((m) => [m.index, m.index + m[0].length]);
    let last = 0;
    for (const match of line.matchAll(TAG)) {
      if (spans.some(([start, end]) => match.index >= start && match.index < end)) continue;
      out.push(line.slice(last, match.index));
      out.push({ close: match[1] === '/', name: match[2], attributes: attributesOf(match[3]), selfClosing: match[4] === '/' });
      last = match.index + match[0].length;
    }
    out.push(line.slice(last) + '\n');
  }
  return out;
}

function tree(page, list) {
  const root = { name: '', attributes: {}, children: [] };
  const stack = [root];
  for (const token of list) {
    const top = stack[stack.length - 1];
    if (typeof token === 'string') top.children.push(token);
    else if (token.close) {
      if (top.name !== token.name) throw new Error(page + ': </' + token.name + '> closes <' + (top.name || 'nothing') + '>');
      stack.pop();
    } else {
      const node = { name: token.name, attributes: token.attributes, children: [] };
      top.children.push(node);
      if (!token.selfClosing) stack.push(node);
    }
  }
  if (stack.length > 1) throw new Error(page + ': <' + stack[stack.length - 1].name + '> is not closed');
  return root;
}

// Removes the blank lines around the text and the indent that all its lines share.
function dedent(text) {
  const lines = text.split('\n');
  while (lines.length && !lines[0].trim()) lines.shift();
  while (lines.length && !lines[lines.length - 1].trim()) lines.pop();
  const indents = lines.filter((line) => line.trim()).map((line) => /^ */.exec(line)[0].length);
  const cut = indents.length ? Math.min(...indents) : 0;
  return lines.map((line) => line.slice(Math.min(cut, /^ */.exec(line)[0].length))).join('\n');
}

// A Card's heading level depends on the heading before it, which is known only after the page is rendered (see cardHeadings).
const CARD_MARK = '\u0001CARD ';

const block = (text) => '\n\n' + text + '\n\n';

function required(page, name, attributes, key) {
  if (typeof attributes[key] !== 'string' || !attributes[key]) throw new Error(page + ': <' + name + '> needs the attribute ' + key);
  return attributes[key];
}

function versionList(page, context) {
  return serverVersions(context.versions).map((entry) => {
    const summary = context.summaries[entry.version];
    if (!summary) throw new Error(page + ': VersionList: no English summary for ' + entry.version);
    return '## ' + entry.version + ' - ' + entry.date + '\n\n' + summary;
  }).join('\n\n');
}

function startBento(page, context) {
  const c = context.copy.start;
  const d = c.diagram;
  const address = (slug) => SITE + slug + '.md';
  const latest = serverVersions(context.versions).slice(0, 3)
    .map((entry) => '- ' + entry.version + ' (' + entry.date + '): ' + firstSentence(context.summaries[entry.version] ?? ''));
  const yaml = '   ```yaml\n' + STEP_YAML.split('\n').map((line) => '   ' + line).join('\n') + '\n   ```';
  return [
    '## ' + c.benefitsHeading,
    ...c.benefits.map((benefit) => '### ' + benefit.title + '\n\n' + benefit.text),
    '## ' + c.diagramHeading,
    [
      '1. **' + d.frontend.name + '**: ' + d.frontend.text,
      '2. **' + d.proxy.name + '**: ' + d.proxy.text,
      '   - `' + d.auth.path + '` **' + d.auth.name + '**: ' + d.auth.text,
      '   - `' + d.api.path + '` **' + d.api.name + '**: ' + d.api.text,
    ].join('\n'),
    '## ' + c.licenceHeading,
    c.licenceText + '\n\n[' + c.licenceLink + '](' + address('pricing') + ')',
    '## ' + c.fitHeading,
    '### [' + c.goodFitHeading + '](' + address('fit') + ')\n\n' + c.goodFit.map((item) => '- ' + item).join('\n'),
    '### [' + c.elsewhereHeading + '](' + address('fit') + ')\n\n' + c.elsewhere.map((item) => '- ' + item).join('\n'),
    '## ' + c.versionsHeading,
    latest.join('\n') + '\n\n[' + c.versionsLink + '](' + address('versions') + ')',
    '## ' + c.stepsHeading,
    c.steps.map((step, index) => (index + 1) + '. **' + step.title + '** ' + step.text + (index === 0 ? '\n\n' + yaml : '')).join('\n'),
  ].join('\n\n');
}

// One Markdown renderer per component the content pages use (A2). A component without one fails the build (criterion 3).
export const RENDERERS = {
  CardGrid: (page, attributes, inner) => block(dedent(inner)),
  Card: (page, attributes, inner) => block(CARD_MARK + required(page, 'Card', attributes, 'title') + '\n\n' + dedent(inner)),
  Picks: (page, attributes, inner) => block(dedent(inner)),
  LinkButton: (page, attributes, inner) => '[' + inner.trim() + '](' + required(page, 'LinkButton', attributes, 'href') + ')',
  CurrentVersion: (page, attributes, inner, context) => serverVersions(context.versions)[0].version,
  VersionList: (page, attributes, inner, context) => block(versionList(page, context)),
  StartBento: (page, attributes, inner, context) => block(startBento(page, context)),
};

function render(page, node, context) {
  const component = node.name !== '' && /^[A-Z]/.test(node.name);
  if (component && !Object.hasOwn(RENDERERS, node.name)) {
    throw new Error(page + ': the component <' + node.name + '> has no Markdown renderer in site/src/lib/llms.mjs');
  }
  const inner = node.children.map((child) => (typeof child === 'string' ? child : render(page, child, context))).join('');
  // The page itself, or a lowercase tag (HTML such as <div class="ac-buy">): its children only (M2).
  return component ? RENDERERS[node.name](page, node.attributes, inner, context) : inner;
}

// Trailing spaces go, three or more line ends become two, the text starts with its first line and ends with one line end.
function tidy(text) {
  return text.split('\n').map((line) => line.replace(/\s+$/, '')).join('\n')
    .replace(/\n{3,}/g, '\n\n').replace(/^\n+/, '').replace(/\n*$/, '\n');
}

// A Card becomes a heading one level below the nearest heading before it, or level 2 when there is none. Sibling cards share a level.
function cardHeadings(markdown) {
  let fenced = false;
  let level = 1;
  return markdown.split('\n').map((line) => {
    if (FENCE.test(line)) {
      fenced = !fenced;
      return line;
    }
    if (fenced) return line;
    if (line.startsWith(CARD_MARK)) return '#'.repeat(Math.min(level + 1, 6)) + ' ' + line.slice(CARD_MARK.length);
    const heading = /^(#{1,6})\s/.exec(line);
    if (heading) level = heading[1].length;
    return line;
  }).join('\n');
}

export function mdxToMarkdown(page, body, context) {
  return tidy(cardHeadings(render(page, tree(page, tokens(body)), context)));
}

// Text with the inline code spans left alone: fn is applied to the parts between them.
function outsideSpans(line, fn) {
  let out = '';
  let last = 0;
  for (const match of line.matchAll(CODE_SPAN)) {
    out += fn(line.slice(last, match.index)) + match[0];
    last = match.index + match[0].length;
  }
  return out + fn(line.slice(last));
}

// A link to a site path or, with only a fragment, to the page's own copy: a page with a copy becomes the copy's absolute address, any other path an absolute address; the fragment
// and the title stay. A link to a root path outside the site fails. Code fences are left alone.
export function absoluteLinks(page, markdown, slugs) {
  const own = page.replace(/\.mdx?$/, '');
  let fenced = false;
  return markdown.split('\n').map((line) => {
    if (FENCE.test(line)) {
      fenced = !fenced;
      return line;
    }
    if (fenced) return line;
    return outsideSpans(line, (part) => part.replace(FRAGMENT_LINK, (match, fragment) => '](' + SITE + own + '.md' + fragment)
      .replace(SITE_LINK, (match, target) => {
      if (!target.startsWith(BASE_PATH)) throw new Error(page + ': the link ' + target + ' is outside the site');
      const hash = target.indexOf('#');
      const path = (hash < 0 ? target : target.slice(0, hash)).slice(BASE_PATH.length).replace(/\/$/, '');
      const fragment = hash < 0 ? '' : target.slice(hash);
      const slug = path === '' ? 'index' : path;
      return '](' + (slugs.has(slug) ? SITE + slug + '.md' + fragment : ORIGIN + target);
    }));
  }).join('\n');
}

export function checkSummary(text) {
  const summary = lf(text ?? '').trim();
  const name = 'site/src/data/llms-summary.txt';
  if (!summary) throw new Error(name + ' is missing or empty');
  if (summary.length > SUMMARY_LIMIT) throw new Error(name + ' has ' + summary.length + ' characters; at most ' + SUMMARY_LIMIT);
  if (summary.includes('\n')) throw new Error(name + ' must be one paragraph on one line');
  if (!summary.endsWith('.')) throw new Error(name + ' must end with a full stop');
  if (/[`*_#[\]<>]/.test(summary)) throw new Error(name + ' holds Markdown; write plain text');
  return summary;
}

export function copyOf(title, description, body) {
  return '# ' + title + '\n\n> ' + description + '\n\n' + lf(body).replace(/^\n+/, '').replace(/\n*$/, '\n');
}

const bySlug = (a, b) => (a.slug < b.slug ? -1 : a.slug > b.slug ? 1 : 0);

// Start here and Optional: the developer pages in table order. About the project: the start page, NAV_SLUGS, then the rest by slug.
export function pageOrder(pages) {
  const find = (slug) => {
    const found = pages.find((entry) => entry.slug === slug);
    if (!found) throw new Error('the developer page ' + slug + ' is missing from src/content/docs/developers/ (run the prebuild)');
    return found;
  };
  for (const entry of pages) {
    if (entry.slug.startsWith('developers/') && !DEVELOPER_PAGES.some((listed) => listed.slug === entry.slug)) {
      throw new Error(entry.slug + '.md is not in DEVELOPER_PAGES (site/src/lib/developer-pages.mjs)');
    }
  }
  const root = pages.filter((entry) => !entry.slug.includes('/'));
  const navigation = ['index', ...NAV_SLUGS];
  return {
    start: DEVELOPER_PAGES.filter((entry) => entry.section === 'Start here').map((entry) => find(entry.slug)),
    about: [
      ...navigation.map((slug) => root.find((entry) => entry.slug === slug)).filter(Boolean),
      ...root.filter((entry) => !navigation.includes(entry.slug)).sort(bySlug),
    ],
    optional: DEVELOPER_PAGES.filter((entry) => entry.section === 'Optional').map((entry) => find(entry.slug)),
  };
}

export function llmsTxt(order, summary, version, openapi) {
  const line = (entry) => '- [' + entry.title + '](' + SITE + entry.slug + '.md): ' + entry.description;
  const parts = [
    '# Auth-Core\n\n> ' + summary + ' Current version ' + version + '. Start a local stack with `scripts/dev-stack.sh up` in a clone of '
      + REPOSITORY + '.',
    '## Start here\n\n' + order.start.map(line).join('\n'),
  ];
  if (openapi.length) {
    parts.push('## API\n\n' + [
      '- [OpenAPI, latest](' + SITE + 'openapi/latest.json): the HTTP API of the current release',
      ...openapi.map((name) => {
        const number = VERSION_FILE.exec(name)[1];
        return '- [OpenAPI ' + number + '](' + SITE + 'openapi/' + name + '): the HTTP API of release ' + number;
      }),
    ].join('\n'));
  }
  parts.push('## About the project\n\n' + order.about.map(line).join('\n'));
  parts.push('## Optional\n\n' + order.optional.map(line).join('\n'));
  return parts.join('\n\n') + '\n';
}

export function llmsFull(entries) {
  return entries.map((entry) => 'Source: ' + entry.url + '\n\n' + entry.text).join('\n---\n\n');
}

// The last check on every output: no component tag, no import line and no relative link outside code fences and code spans.
export function scanOutputs(files) {
  for (const [name, text] of Object.entries(files)) {
    let fenced = false;
    for (const [index, line] of lf(text).split('\n').entries()) {
      if (FENCE.test(line)) {
        fenced = !fenced;
        continue;
      }
      if (fenced) continue;
      const where = name + ':' + (index + 1) + ': ';
      if (IMPORT.test(line)) throw new Error(where + 'an import line is left in the copy');
      const plain = line.replace(CODE_SPAN, '');
      const tag = /<[A-Z][A-Za-z0-9]*/.exec(plain);
      if (tag) throw new Error(where + 'a component tag ' + tag[0] + ' is left in the copy');
      const link = /\]\((?!https?:\/\/|mailto:)([^)\s]*)/.exec(plain);
      if (link) throw new Error(where + 'the link ' + link[1] + ' is not absolute');
    }
  }
}

// The directories of src/content/docs/ that are neither a locale nor listed: a page there would be left out of llms.txt.
export function unknownDirectories(directories, known, locales) {
  const unknown = directories.filter((name) => !known.includes(name) && !locales.includes(name)).sort();
  if (unknown.length) {
    throw new Error('src/content/docs/' + unknown.join(', ') + ' is not read by site/scripts/llms.mjs: add it to llms.mjs or move it');
  }
}

// pages: [{ file: 'pricing.mdx' | 'developers/errors.md', text }]; openapiNames: the names in site/openapi/.
export function buildOutputs({ pages, versions, summaries, copy, summary, openapiNames }) {
  const paragraph = checkSummary(summary);
  const context = { versions, summaries, copy };
  const parsed = pages.map((entry) => {
    const { data, body } = parseFrontMatter(entry.file, entry.text);
    const markdown = entry.file.endsWith('.mdx') ? mdxToMarkdown(entry.file, body, context) : body;
    return { file: entry.file, slug: entry.file.replace(/\.mdx?$/, ''), title: data.title, description: data.description, markdown };
  });
  const slugs = new Set(parsed.map((entry) => entry.slug));
  const order = pageOrder(parsed);
  const listed = [...order.start, ...order.about, ...order.optional];
  const files = {};
  for (const entry of listed) {
    files[entry.slug + '.md'] = copyOf(entry.title, entry.description, absoluteLinks(entry.file, entry.markdown, slugs));
  }
  const openapi = openapiNames.filter((name) => VERSION_FILE.test(name))
    .sort((a, b) => compareVersions(VERSION_FILE.exec(b)[1], VERSION_FILE.exec(a)[1]));
  files['llms.txt'] = llmsTxt(order, paragraph, serverVersions(versions)[0].version, openapi);
  files['llms-full.txt'] = llmsFull(listed.map((entry) => ({ url: SITE + entry.slug + '.md', text: files[entry.slug + '.md'] })));
  scanOutputs(files);
  return { files, openapi };
}
