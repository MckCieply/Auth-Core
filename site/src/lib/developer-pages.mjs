// The developer pages (spec 0022, A1): the repository guides the site publishes under /developers/, and the pure functions that
// turn one guide into a Starlight page. The prebuild writes the pages; tested in scripts/developer-pages.test.mjs.
import { posix } from 'node:path';

export const SITE_BASE = '/Auth-Core/';
export const BLOB = 'https://github.com/MckCieply/Auth-Core/blob/main/';
export const TREE = 'https://github.com/MckCieply/Auth-Core/tree/main/';

export const DEVELOPER_PAGES = [
  { source: 'docs/integration/dev-stack.md', slug: 'developers/dev-stack', section: 'Start here',
    description: 'Start PostgreSQL, Auth-Core and the notes sample with seeded accounts and an API key in one command.' },
  { source: 'docs/integration/angular.md', slug: 'developers/angular', section: 'Start here',
    description: 'Sign-in, the session across reloads and the interceptor for an Angular app, step by step.' },
  { source: 'docs/integration/python-fastapi.md', slug: 'developers/python-fastapi', section: 'Start here',
    description: 'Check Auth-Core tokens and API keys in a FastAPI backend with the auth-core-fastapi package.' },
  { source: 'docs/integration/errors.md', slug: 'developers/errors', section: 'Start here',
    description: 'Every error code Auth-Core answers with: the status, the cause, the fix and the release that added it.' },
  { source: 'docs/operations/api-keys.md', slug: 'developers/api-keys', section: 'Optional',
    description: 'API keys for programs: issue, list and revoke them, and verify them in a product backend.' },
  { source: 'docs/deployment/vps.md', slug: 'developers/deploy-vps', section: 'Optional',
    description: 'Run Auth-Core in production on one server from the published image.' },
  { source: 'docs/deployment/provider-keys.md', slug: 'developers/provider-keys', section: 'Optional',
    description: 'Get the keys for sign-in with Google, Microsoft and GitHub.' },
];

const FENCE = /^\s*(```|~~~)/;
const LINK = /\]\(([^)\s]+)((?:\s+"[^"]*")?)\)/g;
const SCHEME = /^[a-z][a-z0-9+.-]*:/i;

function lines(text) {
  return text.replace(/\r\n/g, '\n').split('\n');
}

// The page title is the first "# " heading outside code fences; it leaves the body, with the blank lines after it.
export function splitTitle(source, text) {
  const all = lines(text);
  let fenced = false;
  for (let index = 0; index < all.length; index++) {
    if (FENCE.test(all[index])) fenced = !fenced;
    else if (!fenced && all[index].startsWith('# ')) {
      const rest = [...all.slice(0, index), ...all.slice(index + 1)];
      while (index < rest.length && rest[index].trim() === '') rest.splice(index, 1);   // the blank lines after the heading
      return { title: all[index].slice(2).trim(), body: rest.join('\n').replace(/^\n+/, '') };
    }
  }
  throw new Error(source + ': no "# " heading for the page title');
}

// Relative links: a listed source becomes its site path, any other file of the repository blob/main, a folder tree/main; the
// fragment and the title stay. A target outside the repository or not in `files` is a problem "<source>:<line>: ...".
export function rewriteLinks(source, body, files) {
  const problems = [];
  let fenced = false;
  const out = lines(body).map((line, index) => {
    if (FENCE.test(line)) {
      fenced = !fenced;
      return line;
    }
    if (fenced) return line;
    return line.replace(LINK, (match, target, title) => {
      if (SCHEME.test(target) || target.startsWith('#') || target.startsWith('/')) return match;
      const hash = target.indexOf('#');
      const path = hash < 0 ? target : target.slice(0, hash);
      const fragment = hash < 0 ? '' : target.slice(hash);
      const resolved = posix.normalize(posix.join(posix.dirname(source), path)).replace(/\/$/, '');
      const listed = DEVELOPER_PAGES.find((page) => page.source === resolved);
      let address = null;
      if (resolved.startsWith('..')) address = null;
      else if (listed) address = SITE_BASE + listed.slug + '/' + fragment;
      else if (files.has(resolved)) address = BLOB + resolved + fragment;
      else if ([...files].some((file) => file.startsWith(resolved + '/'))) address = TREE + resolved + fragment;
      if (address === null) {
        problems.push(source + ':' + (index + 1) + ': the link ' + target + ' does not resolve');
        return match;
      }
      return '](' + address + title + ')';
    });
  });
  return { body: out.join('\n'), problems };
}

export function developerPage(entry, text, files) {
  const { title, body } = splitTitle(entry.source, text);
  const rewritten = rewriteLinks(entry.source, body, files);
  const content = '---\ntitle: ' + JSON.stringify(title) + '\ndescription: ' + JSON.stringify(entry.description)
    + '\neditUrl: false\n---\n\n' + rewritten.body;
  return { name: entry.slug.slice('developers/'.length) + '.md', title, content, problems: rewritten.problems };
}
