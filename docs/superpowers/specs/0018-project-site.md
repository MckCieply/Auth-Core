# Spec 0018 — The project site

- **Status:** Draft (design approved by the owner, 2026-11-26; written spec awaiting review)
- **Date:** 2026-11-26
- **Author:** Alex
- **Milestone:** stage 2 of "versions and changelog". Stage 1 (GitHub Releases written from the changelog,
  `scripts/release-notes.py`, merge `e8f78a8`) is done. The README positioning commit `10592d9` (price, status,
  "Auth-Core or something else") is merged to `main` (`597cc2f`); this spec reads that README as the source of every
  product fact the site states.
- **Context:** [`README.md`](../../../README.md) at `10592d9` (what the product is, price, status, alternatives, licence),
  [`CHANGELOG.md`](../../../CHANGELOG.md) (versions), [`scripts/release-notes.py`](../../../scripts/release-notes.py)
  (the changelog parser of stage 1), [`docs/operations/releases.md`](../../operations/releases.md) (the release steps),
  [`docs/security/threat-model.md`](../../security/threat-model.md) (residual risks),
  [`docs/workflow.md`](../../workflow.md) (local-only flow; this spec adds its first exception),
  [`scripts/check-pins.py`](../../../scripts/check-pins.py) (pin rules; this spec adds two).

## Goal

A developer who hears of Auth-Core decides in five minutes whether it fits their product, in English or Polish, without
reading the whole README. The site answers its questions on six pages: what it is (Start), whether it fits (Is it for
me), why Auth-Core over the alternatives (Comparison), what it costs (Pricing), what the licence allows (License), and
what changed (Versions).

The site lives at `https://mckcieply.github.io/Auth-Core/` (English) and `https://mckcieply.github.io/Auth-Core/pl/`
(Polish). It rebuilds itself on every push to `main` that changes the site, the changelog or the changelog parser, so a
new version appears on the Versions page without a hand edit. It sets no cookie, loads nothing from another host, and
has no analytics.

This is met when, after the merge and the one-time Pages setting:

```
curl -sI https://mckcieply.github.io/Auth-Core/            # -> 200, the Start page in English
curl -sI https://mckcieply.github.io/Auth-Core/pl/         # -> 200, the Start page in Polish
curl -s  https://mckcieply.github.io/Auth-Core/versions/ | grep -o 'releases/tag/v' | wc -l   # -> 6 (0.4.0 ... 0.1.0)
cd site && npm ci && npm run build                          # -> exit 0 locally, the same checks as the workflow
```

## In scope

- A static site in `site/` built with Astro Starlight: six pages, each in English and Polish.
- The look the owner approved on 2026-11-26 ("L4 Noc" in the colours "P4 Cyjan"): a night-city photo tinted sea blue
  behind the top of the page, glass cards, one cyan accent, a 12-column bento on the Start page, light and dark themes
  that follow the system.
- `scripts/release-notes.py --all-json`: every changelog section as JSON, read by the Versions page and by the version
  badge of the Start page.
- `site/src/data/version-summaries.pl.json` and `site/src/data/version-summaries.en.json`: a summary of one or two
  sentences for every server version, in Polish and in English. A missing summary fails the build.
- Build checks that run the same way locally and in the workflow: the parser self-test, the summaries, the page parity
  of English and Polish, the link validator, the build.
- `.github/workflows/site.yml`: builds the site and publishes it to GitHub Pages. The first workflow of the repository.
- Two new rules in `scripts/check-pins.py`: actions pinned by commit SHA, exact versions in `site/package.json`.
- Documents: the exception in `docs/workflow.md`, the summary step in `docs/operations/releases.md`, a link to the site
  in `README.md`, `site/LICENSE` with `site/` named among the MIT parts of `LICENSE` and the README, the photo and font
  credits.
- The one-time repository settings: Pages source "GitHub Actions", the repository's "Website" field.

## Out of scope

- A quickstart or integration guide on the site. The Start page links to the README's "How to use it"; the guides stay
  in `docs/`.
- A blog, a newsletter, a contact form, analytics of any kind, a cookie banner.
- A custom domain. The site stays on `mckcieply.github.io/Auth-Core`.
- Competitor prices. The README carries none; prices change too often to keep true.
- Versions of the Python package on the Versions page beyond one line with a link to its releases.
- Any change to the service, its image, its API or its tests.
- A CI that runs tests. The workflow builds the site only; verification of the product stays local.

## Contract

### General rules

1. **One source per fact.** A product fact (what it does, price, status, licence terms, what it does not do) is stated
   on the site only if the README at the build commit states it. The one other source is the threat model's list of
   residual risks, for the "Known limits" of the Is it for me page. Versions and dates come from `CHANGELOG.md` through
   `--all-json`, never typed by hand. A competitor fact carries a link to its source and the date it was checked.
2. **Both languages, every page.** Every English page has a Polish page at the same path under `pl/`, and the other way
   round. Both state the same facts in the same blocks, and each is written from the meaning, in the words a reader of that
   language uses, not sentence by sentence after the other (Decision 20).
3. **Nothing from another host at run time.** Fonts and photos are files of the site. The built HTML loads no script,
   style sheet, font or image from another host. Links to other hosts are ordinary links.
4. **No cookie, no storage of personal data.** Starlight's theme choice in `localStorage` is the only stored value.
5. **Claims match the code at the build commit.** A page names an endpoint, setting or file only as the README or the
   changelog names it.

### Folder and tooling (`site/`)

- Node 24, npm, exact versions in `site/package.json` (no `^` or `~`), `site/package-lock.json` committed. The same
  rules as `samples/notes-web`.
- Astro and `@astrojs/starlight`: the latest stable versions on the day of implementation, pinned exactly; the plan
  records them. Plugin `starlight-links-validator`, pinned exactly. Fonts from `@fontsource/space-grotesk` and
  `@fontsource/ibm-plex-mono` (SIL Open Font License 1.1), imported through each package's default `index.css` (or
  its weight files that include `latin-ext`), so Polish letters (ą, ć, ę, ł, ń, ó, ś, ź, ż) use the font and not a
  fallback. Package `marked`, pinned exactly, renders the changelog bodies of the Versions page (below).
- `astro.config.mjs`: `site: 'https://mckcieply.github.io'`, `base: '/Auth-Core'`, Starlight `defaultLocale: 'root'`,
  `locales: { root: { label: 'English', lang: 'en' }, pl: { label: 'Polski', lang: 'pl' } }`, `editLink.baseUrl:
  'https://github.com/MckCieply/Auth-Core/edit/main/site/'`, a social link to the repository, Starlight's search
  (Pagefind, local) and sitemap on.
- Content: English in `site/src/content/docs/`, Polish in `site/src/content/docs/pl/`.
- Generated data: `site/src/data/versions.json`, written by the prebuild step.
- `site/.gitignore`: `node_modules/`, `dist/`, `.astro/`, `src/data/versions.json`. This matters beyond tidiness:
  `check-pins.py` and `check-docs.py` read the files git knows, untracked ones included, so an unignored
  `node_modules` would be scanned.
- Internal links in pages and components go through the `base` path (`import.meta.env.BASE_URL`, or Starlight's
  relative links in Markdown), so `/fit/` is served as `/Auth-Core/fit/`; the link validator checks them.
- `site/package.json` scripts:
  - `predev`: `node scripts/prebuild.mjs` (so `versions.json` exists for `npm run dev`);
  - `dev`: `astro dev`;
  - `prebuild`: `node --test scripts/*.test.mjs && node scripts/prebuild.mjs`;
  - `build`: `astro build` (npm runs `prebuild` first);
  - `preview`: `astro preview`.
- `site/LICENSE`: MIT, for the site's code and text. The photos and fonts keep their own licences (below). The root
  `LICENSE` (the files outside the Licensed Work) and the README's "License" section name `site/` beside `clients/`,
  `samples/` and `docs/` (Decision 11).

### Pages and paths

| Page | English path | Polish path | Template |
|---|---|---|---|
| Start | `/` | `/pl/` | Starlight `splash`, own components |
| Is it for me | `/fit/` | `/pl/fit/` | Starlight doc page |
| Comparison | `/compare/` | `/pl/compare/` | Starlight doc page (MDX) |
| Pricing | `/pricing/` | `/pl/pricing/` | Starlight doc page (MDX) |
| License | `/license/` | `/pl/license/` | Starlight doc page |
| Versions | `/versions/` | `/pl/versions/` | Starlight doc page, own component |

The sidebar holds the five inner pages in this order. The header holds the language picker, the theme picker (light,
dark, auto; auto is the default) and the GitHub link. The Polish pages use the same paths, so the language picker moves
a reader to the same page.

### Start

The copy is in Appendix A (English and Polish). The layout:

1. **Hero**, in a glass card over the photo: the version badge, the headline, the subline, two buttons ("Is it for
   me?" to `/fit/`, "Quickstart on GitHub" to the README's "How to use it" section at `main`), and the facts row.
2. **Bento**, 12 columns on a wide screen, one column on a phone, in this order:
   - four benefit cards (3 columns each);
   - the diagram "How Auth-Core works with your app" (8 columns): browser, reverse proxy, `/auth` Auth-Core, `/api` your
     backend, drawn in HTML and CSS, readable as text by a screen reader;
   - the licence and price card on the accent colour (4 columns), linking to `/pricing/` (Decision 16);
   - "A good fit if" and "Not a fit if" (6 columns each), linking to `/fit/`;
   - the three latest versions (7 columns), linking to `/versions/`;
   - the three steps with the YAML example (5 columns).
3. **Footer**: the licence line of Appendix A, "Edit this page on GitHub", and a plain link to the same page in the
   other language ("Polski" / "English"), which works without JavaScript.

**The version badge and the three latest versions are built from `versions.json`:** the newest server version, its date
and the word "latest"; the three newest server versions, each with the first sentence of its summary in the page's
language (`version-summaries.en.json` or `version-summaries.pl.json`).

### Is it for me

Sections, in this order:

1. **A good fit if**: the three items of Appendix A, each with one sentence more.
2. **Not a fit if**: every item of the README's "Not in scope" and "Not there yet" and of its line "Auth-Core
   does not fit when ...": ready-made screens; MFA today (TOTP and passkeys are planned, with no date); one account for
   several apps (the README's "No SSO between products"); SAML, SCIM or LDAP; multi-realm mode; fine-grained
   resource permissions; a TypeScript backend that wants auth as a library inside the app; and a managed cloud service
   (the README's first line: "Self-hosted").
3. **What you need to run it**: the README's "What it adds to run", in plain words: a Linux x86-64 server with Docker, a
   domain, PostgreSQL 16 from the production compose file, a reverse proxy that ends TLS, an SMTP relay with TLS, a
   nightly backup, your own sign-in screens.
4. **Status**: the README's "Status": version (from `versions.json`), "Auth-Core runs in production in Toviq" (one
   sentence, no link, as the README), one author, no external audit yet, the end-to-end suites.
5. **Known limits**: five accepted risks from the threat model, each in one plain sentence with a link to the residual
   risk list, chosen for what a product owner notices:
   - a removed member keeps the token's permissions for up to 15 minutes (residual risk 13);
   - another open tab stays usable for up to 10 minutes after sign-out (15);
   - many people behind one address share its limits, 30 sign-ins a minute (3);
   - a company admin with every permission can delete the company, and only the backup brings it back (4);
   - Safari on a real phone is not yet covered by the browser tests (17).
   The implementer checks each number against the threat model at the build commit. These five are the only facts of
   the site that come from the threat model and not from the README (General rule 1).

### Comparison

The page argues for Auth-Core first and compares second (Decision 15). Three parts:

1. **Why Auth-Core** (Polish: "Dlaczego Auth-Core"): five cards in Starlight's `CardGrid`, each a heading and one or two
   sentences, every fact from the README's "Why use it" or its price line, in this order:
   - **Your data, your server**: no external identity provider, no per-user fees, a small x86-64 Linux VPS with Docker;
   - **A backend in any programming language**: RS256 JWTs that the backend checks itself with any JWT library against the
     JWKS; requests to the API do not pass through Auth-Core;
   - **Companies and roles built in**: members, roles, invitations and a list of permissions in a YAML file;
   - **A flat price**: EUR 490 a year per product, any number of users, linking to `/pricing/`;
   - **Separate from your app**: its own container and database, a non-root user, a read-only file system.
   The cards carry no icon and no cyan (Settled 10); on a phone they stack in one column.
2. **When to pick which**: the facts of the README's table in the site's words ("Pick it when", "Auth-Core is better when") and the line
   "Auth-Core does not fit when ...". Each competitor's "Pick it when" cell carries footnotes to the vendor pages
   that back it. Below 40rem each row shows as a block: the product's name, then the two cells, each under its column
   name as a small label; a cell left empty (the Auth-Core row's second cell) is not shown.
3. **Sources** (Polish: "Źródła"): the footnotes, under the heading "Sources" in place of "Footnotes", then "Checked:
   <date>", the day the implementer read the pages. Quiet, not hidden: 0.8125rem, the muted text colour, links in the
   muted colour with an underline (not cyan), the back links and the reference numbers in the text smaller and muted.

The former facts table (how it runs, licence, companies and roles, screens, MFA, SSO, how you pay) is not on the page.

### License

1. **In plain words**, one line per case, each ending "free" or "needs a commercial licence":
   development, testing and evaluation (free); a personal non-commercial project in production (free); a non-profit or
   educational use, non-commercial (free); a company in production, even for internal use (needs one); a company
   evaluating it before buying (free).
2. **Price**: one line, "EUR 490 a year per product, net of VAT.", and a link to `/pricing/` for what it covers and how
   to buy (Decision 16).
3. **What stays MIT**: `clients/`, `samples/`, `docs/`, `site/`, and `v0.1.0` with everything published before the licence
   change.
4. **Change to Apache 2.0**: each version three years after it is first published, as the README and the Change Date
   of `LICENSE` say. The page computes no per-version dates (Settled 11).
5. A link to the full [`LICENSE`](../../../LICENSE) at `main`, and the sentence "The licence text is binding, and this page
   only explains it." (Polish: "Wiążący jest tekst licencji, a ta strona tylko go objaśnia.").

### Pricing

Two cards side by side (one column below 40rem), every word from the README and the License page (criterion 13):

1. **Free** (Polish: "Bezpłatnie"): development, testing and evaluation; a personal non-commercial project in
   production; a non-profit or educational use, non-commercial; a company evaluating it before buying.
2. **Commercial** (Polish: "Komercyjnie"): "EUR 490 / year per product", net of VAT, flat, any number of users; it
   covers production use and best-effort email support (a reply usually within two working days). A
   button "Write to us to buy" (Polish: "Napisz w sprawie zakupu") to `mailto:kontakt@toviq.pl`, the page's one cyan element.

Under the cards: that security fixes are released to everyone at the same time (Decision 21), who needs the commercial
licence (a company in production, even for internal use) and a link to
`/license/` for the licence terms.

### Versions

- Every server version of `versions.json`, newest first. For each:
  - heading: the version and its changelog date, formatted from the `YYYY-MM-DD` string with a month table of the site
    (English `24 Nov 2026`, Polish `24 lis 2026`), not with `Intl`, so neither the time zone nor the ICU version moves
    it; the newest has the badge "Latest" / "Najnowsza";
  - the summary in the page's language above the entry; on the Polish page also the line "Szczegóły poniżej są po
    angielsku, tak jak w changelogu.";
  - the `### Upgrading` subsection, when the section has one, shown first in a Starlight `caution` aside titled
    "How to upgrade" / "Jak zaktualizować": from its heading to the next `### ` heading or the "Full changelog: ..." line,
    whichever comes first;
  - the rest of the body, rendered to HTML with `marked` (links are absolute already, from `--all-json`). The body is
    the repository's own changelog, so it is trusted and not sanitised; the plan adds a check that it holds no raw
    HTML tag;
  - the "Full changelog: ..." line of the body, as one link under the entry;
  - links: "GitHub Release" to `https://github.com/MckCieply/Auth-Core/releases/tag/v<version>`, and the image tag
    `ghcr.io/mckcieply/auth-core:<version>` in a code span.
- One line at the end: the Python package `auth-core-fastapi` has its own releases, with a link to
  `https://github.com/MckCieply/Auth-Core/releases?q=python-v`.
- A changelog heading that is not a version (`## Unreleased`) is not shown.

### `scripts/release-notes.py --all-json`

- New usage line: `python scripts/release-notes.py --all-json`, prints one JSON array to stdout (UTF-8,
  `ensure_ascii=False`), exit 0. `main()` takes the branch for `--all-json` before it reads an argument as a tag.
- A **version heading** is a line that matches `^## (python-v)?\d+\.\d+\.\d+( |$)`. Every version heading must be
  `## <version> - YYYY-MM-DD` with a real calendar date (`datetime.date.fromisoformat`). Exit 1, with the heading on
  stderr, when a version heading has no date or a bad one, when one version has two headings, or when the file has no
  version heading. Other `## ` headings (`## Unreleased`) are skipped.
- One object per version section, in the order of the file:

  ```json
  {"tag": "v0.4.0", "kind": "server", "version": "0.4.0", "date": "2026-11-24",
   "title": "Auth-Core 0.4.0", "body": "<the same text as `release-notes.py v0.4.0` prints>"}
  ```

  `kind` is `server` for `v*` and `python` for `python-v*`. `body` is exactly `release_body(text, tag)`, so the
  Releases on GitHub and the site show the same text.
- `--self-test` gains cases: the order of the file, both kinds, `## Unreleased` skipped, `body` equal to
  `release_body`, a heading with no date, a heading with an impossible date (`2026-02-30`), a duplicate version.
- The existing usages and their output do not change.

### Version summaries (`site/src/data/version-summaries.pl.json`, `version-summaries.en.json`)

- Each file is an object from version to text: `{"0.4.0": "...", "0.3.0": "...", ...}`. One to two sentences each, at
  most 300 characters. The first texts are in Appendix B, approved by the owner before the merge.
- The prebuild step fails, naming the file and the version, when a server version of `versions.json` has no summary in
  either file, when a summary is empty or longer than 300 characters, and when a file has a key that is not a server
  version.

### Prebuild (`site/scripts/prebuild.mjs`)

In this order, each failure printed with its cause and exit 1:

1. runs `scripts/release-notes.py --self-test` from the repository root with the first Python that works, trying
   `python3`, `python`, then `py -3`: a candidate that is missing, fails to start (the Windows Store stub of `python3`)
   or does not print `self-test ok` moves on to the next; when none works, the step fails and names the three it
   tried. The same interpreter runs step 2;
2. runs `--all-json` and writes `site/src/data/versions.json`;
3. checks the version summaries, Polish and English (above);
4. checks page parity: every `.md` or `.mdx` under `src/content/docs/` outside `pl/` has a file at the same path under
   `pl/`, and the other way round; it names each missing file.

The functions of steps 3 and 4 are tested with `node --test` in `site/scripts/prebuild.test.mjs`: a missing summary (in
each file), an extra key, a long summary, a missing Polish page and a missing English page each fail with their name;
the Upgrading cut and the date format have cases too. The link
validator runs inside `astro build`.

### Look

The look is the board "L4 Noc" of the design canvas (owner decision 2026-11-26) in the colours of the board "P4 Cyjan"
(Decision 10). The values:

- **Fonts:** Space Grotesk for text and headings, IBM Plex Mono for code and the facts row.
- **Tokens**, set as Starlight CSS custom properties in `site/src/styles/theme.css`:

  | Token | Light | Dark |
  |---|---|---|
  | background | `#f5fafb` | `#04090c` |
  | surface | `#e9f3f5` | `#0c171c` |
  | border | `#cfe2e6` | `#1a3038` |
  | text | `#08171b` | `#ecf8fb` |
  | muted text | `#3f5a61` | `#9dbac2` |
  | code background | `#111216` | `#0c171c` |
  | code text | `#f4f4f2` | `#f4f4f2` |
  | code muted text | `#a9abb3` | `#a9abb3` |
  | ok | `#1d7348` | `#5fd08f` |
  | not ok | `#b3261e` | `#ff8a80` |
  | accent | `#22d3ee` | `#22d3ee` |
  | text on accent | `#0a0a0a` | `#0a0a0a` |

- **Photo behind the top:** on the Start page the whole top of the page; on inner pages a 280 px band above the title.
  CSS: a gradient from the background at 35 % to 55 % at 45 % to 100 % at the bottom, over the photo; the photo fills a
  1500 px high area at the top of the Start page, or the 280 px band, with `background-size: cover`, `no-repeat`,
  `center top`, so it is never stretched out of its proportions (Settled 13).
- **Photo tint:** between the gradient and the photo, a flat layer of `#0891b2` at 70 % opacity, with
  `background-blend-mode: normal, color, normal`. The photo keeps its light and dark and takes the tint's colour: a
  sea-blue night. Both themes use the tint. The photo files stay untinted, so one change of the CSS changes the colour.
- **Glass cards:** the background at 80 % opacity, a border of the text colour at 12 %, radius 22 px,
  `backdrop-filter: blur(18px)`. Where `backdrop-filter` is not supported, or `prefers-reduced-transparency: reduce`
  is set, the card uses the solid surface colour.
- **Photos** (`site/src/assets/photos/`), both from Unsplash photo `1480843669328-3f7e37d196ae`, WebP, 2200 × 1300,
  at most 550 KB each (Decision 12):
  - `city-dark.webp`: the photo as it is, cropped to cover;
  - `city-light.webp`: grayscale, inverted, contrast 1.15 (Decision 13).
  The photos are decorative: CSS backgrounds, no text in them, nothing a screen reader announces.
- **Pickers** (theme and language, Decisions 17 and 19): closed, each is a rounded box with a 1 px border in the border
  colour, radius 10 px, at least 44 px high; its icon, its name and a small arrow sit in one row at even spacing, the icon
  and the arrow in the muted colour, the box as wide as its name. On hover the border takes the text colour. No cyan.
  `color-scheme` follows the theme, so a browser's own list opens dark in the dark theme and light in the light one.
  Where `appearance: base-select` is supported, the open list is styled: the surface colour, the border colour, radius
  12 px, rows at least 44 px high, the hovered row on the text colour at 8 %, the chosen row marked with a check in the
  text colour. Elsewhere the browser's list stays, in the theme's colours.
- **Polish letters:** every page renders ą, ć, ę, ł, ń, ó, ś, ź, ż in Space Grotesk (checked in the verification).
- **Accessibility:** text on every background and card at least 4.5:1, icons and borders that carry meaning at least
  3:1, measured over the brightest part of the photo under the card; touch targets at least 44 × 44 px; the layout
  works from 320 px wide; every page passes axe with no serious or critical issue.

### Workflow (`.github/workflows/site.yml`)

- Triggers: `push` with `branches: [main]` and `paths: [site/**, CHANGELOG.md, README.md, scripts/release-notes.py,
  .github/workflows/site.yml]`, and `workflow_dispatch`. `README.md` is there because a site test compares the Start
  page's YAML step with the README's example. A manual run from another branch fails at the `github-pages`
  environment, which allows `main` only; that is intended.
- `permissions`: `contents: read` at the top; the deploy job sets its own in full (`contents: read`, `pages: write`,
  `id-token: write`), since job permissions replace the top-level ones.
- `concurrency: { group: pages, cancel-in-progress: false }`.
- Job `build` on `ubuntu-latest`: `actions/checkout`, then `withastro/action` with `path: site`, `node-version: 24`,
  `package-manager: npm`. The action runs `npm ci` and `npm run build`, so the prebuild checks run.
- Job `deploy`, needs `build`, environment `github-pages`: `actions/deploy-pages`.
- Every `uses:` names a full 40-character commit SHA, followed by a comment with its tag (`# v5.0.0`).
- No secrets. No step that runs on a pull request or a tag.

### `scripts/check-pins.py`: two new rules

6. Every `uses:` in `.github/workflows/*.yml` names a 40-character hexadecimal commit SHA after `@`; a local action
   (`./...`) is the exception.
7. Every version in `dependencies` and `devDependencies` of `site/package.json` is exact (`1.2.3`): no `^`, `~`, `*`,
   range, tag or URL.

Both rules read the files of `git ls-files -co --exclude-standard`, as the other rules do. Before `site/package.json`
exists, rule 7 has nothing to check and passes. Rule 3 already scans every Markdown file outside `docs/superpowers/`,
so the site's pages fall under it too: their prose names images only pinned, like the README. Each new rule has a good
and a bad sample in `--self-test`.

### Repository settings (one time, owner's yes needed)

- Pages source "GitHub Actions": `gh api -X POST repos/MckCieply/Auth-Core/pages -f build_type=workflow`.
- The "Website" field: `gh repo edit MckCieply/Auth-Core --homepage https://mckcieply.github.io/Auth-Core/`.

Both are run at the merge, after the owner says yes to each.

### Documents

- **`docs/workflow.md`**: after the "Local-only" box, one paragraph: "One exception: `.github/workflows/site.yml` builds
  the project site and publishes it to GitHub Pages on a push to `main`. It runs no tests and gates no merge; the
  verification of the product stays local." The section "Branch & integration" names the same exception.
- **`docs/operations/releases.md`**: a step before the tag: "Add the version's summary, in Polish and in English, to
  `site/src/data/version-summaries.pl.json` and `version-summaries.en.json`, or the site's build fails." A step after the release: "Push `main` with the
  tag (`git push origin main v0.5.0`); the site rebuilds on the push and the Versions page shows the version."
- **`README.md`**: a "Site" link next to the release badge line, to `https://mckcieply.github.io/Auth-Core/`; the line
  "the specs (0001 to 0009)" becomes "the specs and the plans built from them"; the repository layout gains
  `site/  the project site (Astro Starlight), published to GitHub Pages`.
- **`CLAUDE.md`** (repository root): a "Release condition" section: no version tag until both summary files carry the
  version, with a link to `docs/operations/releases.md`, "Before the tag".
- **`site/CREDITS.md`**: the photo (Unsplash id, "Unsplash License", the steps that made each file; no author and no
  photo page, Decision 14), the two fonts (name, licence, link).
- **Footer of every page**: "Server: BSL 1.1. Clients, samples and docs: MIT. City photo: Unsplash License." with links
  to `LICENSE`, `/license/` and `site/CREDITS.md`.

## Acceptance criteria (Done when)

Parser

1. `python scripts/release-notes.py --all-json` prints a JSON array with one object per version section of
   `CHANGELOG.md` in file order, each with `tag`, `kind`, `version`, `date`, `title`, `body` (guard: `--self-test` case
   "all-json order and kinds"; and on the real file, the length of the array equals the number of version headings,
   6 server and 1 python at `10592d9`).
2. Each `body` equals the output of `release-notes.py <tag>` (guard: `--self-test` case "all-json body"; and a check
   in the plan's verification that runs both for all 7 tags).
3. `## Unreleased` and other non-version headings are skipped; a version heading with no date or a bad date, and a
   duplicate version, fail with exit 1 (guard: `--self-test` cases "all-json skips unreleased", "all-json no date",
   "all-json bad date", "all-json duplicate").
4. The existing usages print the same bytes as before for all 7 tags (guard: a diff in the verification).

Build checks

5. `npm run build` in `site/` fails, naming the file and the version, when a server version has no summary in either
   file, and when a file has an extra key or a summary over 300 characters (guard: `prebuild.test.mjs` cases).
6. `npm run build` fails, naming the file, when an English page has no Polish page or a Polish page has no English
   page (guard: `prebuild.test.mjs` cases).
7. `npm run build` fails when the parser self-test fails (guard: verification runs the build with a broken sample once).
8. `npm run build` fails on a broken internal link (guard: `starlight-links-validator`, verified once with a broken
   link).
9. `python scripts/check-pins.py` refuses a `uses:` without a SHA and a `^` version in `site/package.json`, and passes
   on the repository (guard: `--self-test` cases for rules 6 and 7).

Pages

10. All six pages exist in English and Polish at the paths of the table; the language picker moves between the two
    versions of the same page (guard: the parity check; the verifier opens each pair).
11. The Start page's badge and three latest versions match the top of `CHANGELOG.md` and change when a section is added
    (guard: the verifier adds a fake `## 0.9.0` section and its two summaries locally, builds, sees both, and drops
    them).
12. The Versions page lists 0.4.0, 0.3.0, 0.2.0, 0.1.2, 0.1.1, 0.1.0 with dates, release links and image tags; the
    `Upgrading` subsections of 0.4.0, 0.3.0 and 0.2.0 sit in the aside and end before the next `###` or the
    "Full changelog" line; each page shows the summaries of its language (guard: `prebuild.test.mjs` cases for the
    cut and the dates; the verifier compares the page with the changelog).
13. Every product fact on the site is in the README at the build commit, except the five known limits, which are in
    the threat model (guard: the verifier lists each fact with its README or threat-model line).
14. Every claim about a competitor on the Comparison page has a source link, the five "Why Auth-Core" cards state only
    README facts, and the page shows the checked date (guard: the verifier opens every source link and lists each
    card's README line).
15. The License page states the five cases, the price, the MIT parts and the Apache rule as the README and `LICENSE`
    do, and the Pricing page states the price, what it covers, the free cases and the contact as the README does
    (guard: the verifier compares line by line).
16. The five known limits name the threat model's residual risks that say the same (guard: the verifier reads each).

Look and privacy

17. The Start page matches the L4 Noc board in both themes: photo behind the top, glass hero card, bento in the order
    above, the tokens of the table (guard: screenshots at 1440 px and 375 px, both themes, compared with the board by
    the owner).
18. Contrast, touch targets and axe as in "Look", in both themes (guard: axe run in the verification; contrast measured
    on the hero card and the accent card).
19. The built site requests nothing from another host and sets no cookie (guard: the verifier loads each page with the
    network log open; a search of `dist/` for `<script src>`, `<img src>`, `<link rel="stylesheet">`,
    `<link rel="preload">` and CSS `url(` that point at `http` or `https` finds none; `canonical`, `alternate` and
    `sitemap` links to the site's own origin are not requests and are allowed).
20. The site can be read with JavaScript off, apart from search, the theme picker, the language picker and the mobile
    menu; the footer's plain link moves between languages (guard: the verifier loads each page with JavaScript off).

Workflow and documents

21. `.github/workflows/site.yml` has the triggers, permissions and pinned actions above (guard: rule 6 of
    `check-pins.py`; the verifier reads the file).
22. After the merge, the owner's yes and the Pages setting, the workflow run is green and the three `curl` lines of
    the Goal answer as written (guard: the run's log and the `curl` output in the report).
23. `docs/workflow.md`, `docs/operations/releases.md`, `README.md`, `LICENSE`, `site/LICENSE` and `site/CREDITS.md` carry
    the text above, and `python scripts/check-docs.py` passes both with no argument (its own list) and with
    `docs/workflow.md docs/operations/releases.md site/CREDITS.md` (guard: `check-docs.py`; the verifier reads each).

## Decisions (owner, 2026-11-26)

1. **Purpose: "is it for me".** The site helps a developer decide; it does not teach integration. Quickstart stays a
   link to the README.
2. **Address and languages.** `mckcieply.github.io/Auth-Core`, English at the root, Polish under `/pl/`, every page in
   both.
3. **Astro Starlight**, five pages: Start, Is it for me, Comparison, License, Versions (six since Decision 16 added
   Pricing). No blog, newsletter or analytics.
4. **Versions from one parser.** `release-notes.py --all-json` feeds the site; the site shows server versions only;
   the Python package gets one line.
5. **Polish summaries, missing fails the build.** One to two sentences per version in a JSON file; the release steps
   gain "add the Polish summary before the tag"; the first summaries are written by Claude and approved by the owner.
6. **Publishing:** `.github/workflows/site.yml` with `withastro/action` and `actions/deploy-pages`, pinned by SHA; it
   builds the site only. The owner sets the Pages source once, or Claude does it with `gh api` after the owner's yes.
7. **Checks:** parser self-test, Polish summaries, page parity, link validator, build.
8. **Look: L4 Noc as built** ("nie komplikujmy"): the night-city photo behind the top, glass bento, headline D, Space
   Grotesk with IBM Plex Mono; no hybrid with other layouts.
9. **Product framing** (owner, 2026-11-26, README commit `10592d9`): Auth-Core is a product; price EUR 490 a year per
   product; MFA and passkeys "planned, no date"; "Auth-Core runs in production in Toviq" may be said in one sentence
   with no link; no external audit yet is stated. The site repeats these as the README does.
10. **Colours: palette "P4 Cyjan"** (owner, 2026-11-26, after six rounds of palettes on the fixed L4 layout): a
    sea-blue night, the photo tinted sea blue, one accent, cyan `#22d3ee`, with near-black text on it. Rejected: the
    board's gold; pairs of two accents (used equally, on frames only, on headings only); one dominant colour with a
    second as a symbol. The generator of the board is `.claude/design-0018/gen9.py` (not committed).
11. **The site is MIT** (owner, 2026-11-26): `site/LICENSE` is MIT, and the root `LICENSE` names `site/` among the files
    outside the Licensed Work, beside `clients/`, `samples/` and `docs/`; the README's "License" section says the same.
    Rejected: the site under BSL 1.1 like the server.
12. **The photos may weigh up to 550 KB** (owner, 2026-11-26): at 2200 x 1300 the dark photo is 516 KB even at WebP
    quality 50, so the limit is 550 KB and the size stays, for sharpness on high-density screens. Rejected: 1920 x 1135
    under 400 KB; quality below 50 (blocks and banding in the dark sky).
13. **The light theme keeps the inverted photo** (owner, 2026-11-26, after the screenshots of both themes). Rejected: a
    separate light photo (fog, dawn).
14. **The photo credit names no author** (owner, 2026-11-26): the file id on Unsplash's CDN does not lead to the photo
    page and a search found neither the page nor the author; the Unsplash License does not require either. The credit
    reads "from Unsplash (the author is not named; the Unsplash License does not require it)"; if the author is found
    later, the credit gains the name and the page.
15. **The Comparison page sells Auth-Core** (owner, 2026-11-26, after the site went live): five "Why Auth-Core" cards
    first, then the README's "When to pick which" table; the facts table goes. Sources stay, small and muted, under
    "Sources" / "Źródła". Rejected: one line per advantage against each competitor (more facts to keep true), and
    the facts table folded under "Show details".
16. **A Pricing page** (owner, 2026-11-26): `/pricing/` between Comparison and License, Free and Commercial cards and a
    `mailto:` button; the License page keeps the licence terms and one price line. Rejected: renaming License to
    "License and pricing"; leaving the price only on License.
17. **Styled pickers** (owner, 2026-11-26): the theme and language pickers look like the site (Look, "Pickers"), in
    CSS only, no override of Starlight's components.
18. **More languages later** (owner, 2026-11-26): German, French, Spanish and Ukrainian come in a stage of their own,
    whose core is a translation mechanism good enough to reuse in other projects. Not in this spec.
19. **Pickers as rounded boxes** (owner, 2026-11-29): the pill with the icon pressed to its edge and a wide gap before the
    arrow did not please the owner, who left the new shape to Claude. Each picker is a box with radius 10 px, its icon,
    name and a small arrow in one row at even spacing (Look, "Pickers"), in CSS only. Rejected: joining both pickers
    into one segmented control (Starlight places them as separate items, also in the mobile menu).

20. **Copy written from the meaning** (owner, 2026-12-01): the Polish of the first version was a sentence-by-sentence
    translation and did not say what the owner meant. The headline is "Nie trać czasu na pisanie autoryzacji od nowa.", in
    English "Don't spend time writing auth from scratch.", and the four benefits are the owner's four points: someone
    else develops auth, everything stays on the customer's server, the screens look like the app, and the customer turns
    on the features they need. The Polish was written first, from the meaning, then the English was aligned to it
    and the other languages were written from the English; each language was read by a reader who saw only that
    language. The site says "app" for the software and "product" only in the price. Rejected: headlines with "logowanie"
    (signing in is one part of it), pairs of short slogan sentences, and correcting the old sentences one by one.

21. **Security fixes for everyone** (owner, 2026-12-01): every vulnerability is fixed in one place, by the project, for
    everyone at the same time. The fixes are not part of what the price buys: the Pricing page says so under the cards,
    neither card lists them, and the README says the same. Rejected: a line in the Free card that compares it with the
    commercial licence.

### Settled in this spec

1. **The README is the source of product facts**, so the site cannot promise what the README does not. Rejected:
   writing the site's copy freely and syncing later.
2. **The comparison uses the README's alternatives** (Better Auth, Keycloak, Clerk, WorkOS). The brainstorm's list
   (Keycloak, Auth0, Supabase Auth, ASP.NET Core Identity) came before the README commit and is dropped, so the two
   never disagree.
3. **No competitor prices**, as in the README; "how you pay" in words only.
4. **The Start page's version data comes from `versions.json`**, never typed, so a release cannot leave a stale badge.
5. **English summaries are written by hand too**, in `version-summaries.en.json` beside the Polish file, with the same
   check. A first sentence cut from the changelog was tried on paper and fails: the sections start with a spec link and
   a colon ("GitHub, and managing one's own logins (spec 0012): ..."), and 0.1.x start with "A patch release of". This
   extends owner decision 5 from one file to two.
6. **`backdrop-filter` has a solid fallback**, so text contrast never depends on blur support.
7. **The prebuild runs the checks**, so `npm run build` locally and `withastro/action` in the workflow run the same
   ones. Rejected: separate workflow steps, which a local build would skip.
8. **Rules 6 and 7 of `check-pins.py`** carry the pinning rule of the images to the workflow and the site's packages.
9. **Inner pages show a 280 px photo band**, so the pages read as one site; the full photo stays on Start.
10. **One accent, no second colour.** Cyan marks the buttons, the badge, the "latest" pill, the licence card, the fact
    dots and the highlighted step of the diagram; nothing else is coloured.
11. **No computed Apache dates.** The licence counts three years from the day a version was first published, which can
    differ from the changelog date (`0.1.0` carries `2026-02-24` and was published later). A wrong date on a licence
    page misleads, so the page states the rule only.
12. **The Versions page shows the changelog date** of each version, labelled as the version's date and never as the
    start of the licence clock, which the License page explains in words.
13. **The photo is placed with `cover`**, not the board's `100% 1500px`, which stretched it on wide screens; the
    screenshots of the verification show the owner the result.

## Open questions for the owner

1. **The summaries of Appendix B**, Polish and English: approve or correct them.

## Verification notes (for the local verifiers)

- Build from a clean clone: `cd site && npm ci && npm run build`, on Windows (Git Bash) and in the Linux test container.
- Break each check once and see the build fail with the named cause: remove a Polish summary, remove a Polish page, break
  an internal link, break the parser self-test sample.
- Compare `--all-json` bodies with `release-notes.py <tag>` for all 7 tags, byte for byte.
- Screenshots of the Start page at 1440 px and 375 px, light and dark, for the owner's comparison with the L4 board.
- Run axe on every page in both themes; measure contrast on the hero card and the accent card over the brightest part
  of the photo.
- Load every page with the network log open: no request to another host, no cookie.
- Open every competitor source link and check the cell against the page.

## To verify during implementation

1. The latest stable Astro, Starlight and `starlight-links-validator` versions, and that the validator works with the
   `base` path and the `root` locale.
2. The current SHAs and tags of `actions/checkout`, `withastro/action` and `actions/deploy-pages`, and that
   `withastro/action` accepts `node-version: 24` and runs the `prebuild` script.
3. That `python3` is on `ubuntu-latest` and the prebuild's fallback to `python` works in Git Bash on Windows.
4. The author's name and the page of Unsplash photo `1480843669328-3f7e37d196ae`, for the credits (not found: Decision
   14). Downloading the photo needs the owner's yes.
5. The weight of both WebP files (at most 550 KB) and the contrast over them.
6. The threat model's residual risk numbers 3, 4, 13, 15 and 17 at the build commit.
7. That `prefers-reduced-transparency` is honoured where supported and harmless elsewhere.

## Appendix A: Start page copy

The text of Decision 20, checked against the README. It replaces the text of the approved board. The badge and the
version lines are built from `versions.json`; the text here shows them at 0.4.0.

| Element | English | Polish |
|---|---|---|
| Badge | v0.4.0 · 24 Nov 2026 · latest | v0.4.0 · 24 lis 2026 · najnowsza |
| Headline | Don't spend time writing auth from scratch. | Nie trać czasu na pisanie autoryzacji od nowa. |
| Subline | Auth-Core is a ready-made auth server that runs next to your app, on your own server. It handles accounts, sign-in, invitations, and the roles of people in your customers' companies. You build the screens in your own frontend, so they look like the rest of your app. | Auth-Core to gotowy serwer autoryzacji, który działa obok Twojej aplikacji, na Twoim serwerze. Zajmuje się kontami, logowaniem, zaproszeniami oraz rolami pracowników w firmach, które są Twoimi klientami. Ekrany budujesz we własnym frontendzie, więc wyglądają jak reszta aplikacji. |
| Buttons | Is it for me? · Quickstart on GitHub | Czy to dla mnie? · Szybki start na GitHubie |
| Facts | At a glance: .NET 10 · PostgreSQL · Docker, linux/amd64 · RS256 JWT + JWKS · REST API, your own screens | W skrócie: .NET 10 · PostgreSQL · Docker, linux/amd64 · RS256 JWT + JWKS · REST API, własne ekrany |
| Benefits heading | What you get | Co dostajesz |
| Benefit 1 | **You get the code and the fixes from us.** Sign-in, sessions, password reset, email verification and invitations are already written. Account lockout after failed attempts, rate limits and an audit log work from the first start. We worry about security holes for you, and we let you know when the new version is ready to install. | **Kod i poprawki dostarczamy my.** Logowanie, sesje, reset hasła, potwierdzanie e-maila i zaproszenia są już napisane. Blokada konta po nieudanych próbach, limity zapytań i dziennik zdarzeń działają od razu po uruchomieniu. My się martwimy lukami bezpieczeństwa za Ciebie i damy znać, jak nowa wersja będzie gotowa do instalacji. |
| Benefit 2 | **The server and the data are yours.** Auth-Core runs on your server, and the user accounts are in your PostgreSQL database. The tokens are standard JWTs. Your backend, in any programming language, checks them by itself and does not call Auth-Core on every request. | **Serwer i dane są u Ciebie.** Auth-Core działa na Twoim serwerze, a konta użytkowników są w Twojej bazie PostgreSQL. Tokeny to standardowe JWT. Twój backend, w dowolnym języku programowania, sprawdza je samodzielnie i nie odpytuje Auth-Core przy każdym zapytaniu. |
| Benefit 3 | **Screens that match your app.** Auth-Core is only an API and has no pages of its own. You build the sign-in, sign-up and invitation screens in your app, so they match its look. | **Ekrany w stylu Twojej aplikacji.** Auth-Core to tylko API, nie ma własnych stron. Ekrany logowania, rejestracji i zaproszeń tworzysz w swojej aplikacji, więc mają jej wygląd. |
| Benefit 4 | **You turn on the features you need.** Sign-up for companies, sign-up for individuals, and sign-in with Google, Microsoft and GitHub: you turn on each of these separately. Companies, roles and invitations are always on. | **Funkcje włączasz według potrzeb.** Samodzielna rejestracja firm, rejestracja osób prywatnych oraz logowanie przez Google, Microsoft i GitHub: każdą z tych funkcji włączasz osobno. Firmy, role i zaproszenia są zawsze włączone. |
| Diagram heading | How Auth-Core works with your app | Jak Auth-Core działa z Twoją aplikacją |
| Diagram boxes | Your frontend: shows the sign-in, password reset and invitation screens · Your reverse proxy: HTTPS, one domain · /auth · Auth-Core: issues tokens, serves the public keys, manages companies · /api · your backend: checks the tokens by itself | Twój frontend: pokazuje ekrany logowania, resetu hasła i zaproszeń · Twój reverse proxy: HTTPS, jedna domena · /auth · Auth-Core: wydaje tokeny, udostępnia klucze publiczne, zarządza firmami · /api · Twój backend: sam sprawdza tokeny |
| Licence card heading | License and price | Licencja i cena |
| Licence card | The source code is public under the Business Source License 1.1, but it is not open source. You can use it for free for development, testing and evaluation, and in personal non-commercial projects. Non-profit organisations and educational institutions use it for free for non-commercial purposes. A company that uses it in production, even for internal use only, needs a commercial licence: EUR 490 a year per product, net of VAT, for any number of users. Three years after it is first published, each version becomes Apache 2.0. | Kod źródłowy jest publicznie dostępny na licencji Business Source License 1.1, ale to nie jest open source. Bezpłatnie możesz na nim rozwijać aplikację, testować go i oceniać, a także używać go w prywatnych projektach niekomercyjnych. Organizacje non-profit i instytucje edukacyjne używają go bezpłatnie w celach niekomercyjnych. Firma, która używa go na produkcji, nawet tylko wewnętrznie, potrzebuje licencji komercyjnej: 490 EUR netto rocznie za jeden produkt, bez limitu użytkowników. Po trzech latach od pierwszej publikacji każda wersja przechodzi na licencję Apache 2.0. |
| Licence link | Pricing and the rules of free use | Cennik i zasady bezpłatnego użycia |
| Fit heading | Is it for me? | Czy to dla mnie? |
| Good fit if | companies use your app, and their people have different roles · your backend, in any programming language, can check a JWT · you have a Linux server with Docker, a domain and an SMTP relay | z Twojej aplikacji korzystają firmy, a ich pracownicy mają różne role · Twój backend, w dowolnym języku programowania, potrafi sprawdzić token JWT · masz serwer z Linuksem i Dockerem, domenę oraz serwer SMTP |
| Not a fit if | you want ready-made sign-in screens (here you build them in your own frontend) · you need MFA today (it is planned, with no date) · you need one account for several apps (SSO) · you need SAML, SCIM or LDAP | chcesz gotowych ekranów logowania (tu budujesz je we własnym frontendzie) · potrzebujesz MFA już dziś (jest w planach, bez terminu) · potrzebujesz jednego konta do kilku aplikacji (SSO) · potrzebujesz SAML, SCIM albo LDAP |
| Versions heading | Latest versions · All versions and the changelog | Najnowsze wersje · Wszystkie wersje i changelog |
| Steps heading | Three steps to the first sign-in | Trzy kroki do pierwszego logowania |
| Step 1 | **Define permissions and roles.** In one YAML file you list the permissions that your code checks and the roles that every new company starts with. | **Określ uprawnienia i role.** W jednym pliku YAML podajesz uprawnienia, które sprawdza Twój kod, i role, które każda nowa firma dostaje na starcie. |
| Step 2 | **Run Auth-Core on your server.** A ready-made Docker Compose file and a guide take you through the setup to the first sign-in. You need a Linux server with Docker, a domain and SMTP. | **Uruchom Auth-Core u siebie.** Gotowy plik Docker Compose i instrukcja przeprowadzą Cię przez uruchomienie aż do pierwszego logowania. Potrzebujesz serwera z Linuksem i Dockerem, domeny i SMTP. |
| Step 3 | **Create the first company.** One command creates the company, and a second command invites its admin. The admin invites the other people. | **Załóż pierwszą firmę.** Jednym poleceniem tworzysz firmę, drugim zapraszasz jej administratora. Administrator zaprasza pozostałe osoby. |
| Footer | Server: BSL 1.1. Client libraries, samples, docs and the tools that translate this site: MIT. City photo: Unsplash License. · Edit this page on GitHub | Serwer: BSL 1.1. Biblioteki klienckie, przykłady, dokumentacja i narzędzia do tłumaczenia strony: MIT. Zdjęcie miasta: licencja Unsplash. · Edytuj tę stronę na GitHubie |
| Navigation | Start · Is it for me? · Comparison · Pricing · License · Versions | Start · Czy to dla mnie? · Porównanie · Cennik · Licencja · Wersje |

The YAML of step 1, the README's example as it is:

```yaml
permissions: [documents:read, documents:write, documents:approve]
default_roles:
  admin: ["*"]
  user: [documents:read, documents:write]
```

## Appendix B: version summaries (draft, for the owner's approval)

`version-summaries.pl.json`:

```json
{
  "0.4.0": "Logowanie przez GitHub. Użytkownik może też dodawać do konta kolejne sposoby logowania, odłączać je i zmieniać hasło.",
  "0.3.0": "Jedno konto może należeć do kilku firm, a przełączanie między nimi nie wymaga ponownego logowania. Użytkownik może założyć kolejną firmę, jeśli aplikacja na to pozwala, a przyjęcie zaproszenia nie usuwa go z pozostałych firm.",
  "0.2.0": "Firmy mogą rejestrować się same, osoby bez firmy mogą mieć konto prywatne, a do logowania doszły Google i Microsoft.",
  "0.1.2": "Poprawka: mail z zaproszeniem nie podaje już roli, bo zamiast jej nazwy pokazywał klucz z pliku YAML.",
  "0.1.1": "Poprawka: ten sam kod z poprawionymi zależnościami pośrednimi, dzięki czemu tę wersję znowu da się zbudować ze źródeł.",
  "0.1.0": "Pierwsze wydanie: serwer i jego obraz Dockera, pakiet Pythona dla backendów, przykładowy frontend w Angularze i instrukcje uruchomienia."
}
```

`version-summaries.en.json`:

```json
{
  "0.4.0": "Sign-in with GitHub. A user can also add sign-in methods to the account, disconnect them and change the password.",
  "0.3.0": "One account can belong to several companies, and switching between them needs no new sign-in. A user can create another company if the app allows it, and accepting an invitation does not remove the user from the other companies.",
  "0.2.0": "Companies can sign up on their own, people without a company can have a private account, and people can sign in with Google and Microsoft.",
  "0.1.2": "A patch: the invitation mail no longer names the role, because it showed the key from the YAML file instead of the role's name.",
  "0.1.1": "A patch: the same code with fixed transitive dependencies, so the version can be built from source again.",
  "0.1.0": "The first release: the server and its Docker image, a Python package for backends, a sample Angular frontend and the guides to run it."
}
```
