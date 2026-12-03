# Spec 0019 — More site languages, and a reusable translation kit

- **Status:** Draft (design approved by the owner, 2026-11-28; written spec awaiting review)
- **Date:** 2026-11-28
- **Author:** Alex
- **Milestone:** the later stage named by Decision 18 of spec 0018: German, French, Spanish and Ukrainian on the
  project site, built on a translation mechanism that other projects (Toviq's UI, other sites, README files) can reuse.
- **Context:** [`0018-project-site.md`](0018-project-site.md) (the site, its two languages, its prebuild checks and its
  release condition), [`site/astro.config.mjs`](../../../site/astro.config.mjs), [`site/scripts/checks.mjs`](../../../site/scripts/checks.mjs),
  [`site/scripts/prebuild.mjs`](../../../site/scripts/prebuild.mjs), [`site/src/lib/`](../../../site/src/lib/) (copy, paths,
  versions, footnote labels), [`docs/operations/releases.md`](../../operations/releases.md), the root
  [`CLAUDE.md`](../../../CLAUDE.md) (release condition).

## Goal

Two results, in this order:

1. **A translation kit** in `tools/i18n/`: a small Node tool with no dependencies, a knowledge base for translators
   (glossary, style guides, translation memory, lessons) and a Claude Code skill, `/translate`. English is the source.
   A translation is a plain file in the repository; a lock file records which English text each translation was made
   from; deterministic checks catch what the owner cannot see in a language they do not read (a changed price, a
   broken link, a lost footnote, a translated product name). The kit knows nothing about Astro: it handles Markdown/MDX
   documents and JSON catalogs, so Toviq's UI strings and README files fit it later without changes.
2. **The site in six languages**: English at the root, Polish, German, French, Spanish and Ukrainian under `/pl/`,
   `/de/`, `/fr/`, `/es/`, `/uk/`, every page in every language, on top of the kit.

Success: a change to an English sentence fails the build until every language carries it; one `/translate` run in
Claude Code brings all five languages up to date, reviewed, with a report in Polish; a later project adopts the kit by
copying `tools/i18n/` and writing one config file.

## In scope

- `tools/i18n/`: the CLI (`status`, `check`, `context`, `lock`, `confirm`, `remember`), its tests and fixture, its
  README, its `LICENSE` (MIT), the shared knowledge base `tools/i18n/kb/`, the skill text `tools/i18n/skill.md`.
- `.claude/skills/translate/SKILL.md`: a pointer to `tools/i18n/skill.md`.
- `site/i18n/`: the site's config, lock, project glossary, project lessons, project style notes and the site's
  translation memory.
- The site: four new locales, the copy moved from code into JSON catalogs, one list of locales instead of the two-language
  branches, a footer with every other language, a binding-English note on License and Pricing, a Cyrillic font, the 404
  page in six languages, version summaries in six languages.
- The prebuild running the kit's tests and `check`; the workflow trigger for `tools/i18n/**`.
- Documents: root `CLAUDE.md` and `docs/operations/releases.md` (six summary files), root `LICENSE` and `README.md`
  (`tools/i18n/` is MIT). On the site, the English License page and the footer's licence line add `tools/i18n/` to
  the MIT folders; the Polish twins follow through the first `/translate` run.
- The first translation run: 24 pages, 4 catalogs of copy, 4 summary files, reviewed, the Polish part approved by the
  owner.

## Out of scope

- Translating the README, the docs under `docs/`, the changelog bodies (they stay English on the Versions page, as in
  Polish today) or the Python package's notes.
- Toviq adopting the kit, and moving the kit to a repository of its own (both later; the folder is built so that
  `git subtree split` moves it unchanged).
- An XLIFF or PO export for human translators. The format leaves room for it (Settled 6); nothing is built now.
- A translation engine run by a script or in CI (an API key, DeepL). Translation happens in a Claude Code session only.
- Right-to-left languages, more languages than the six, a language chosen from the browser's settings.
- Any change to the service, its image, its API or its tests.

## Contract

### General rules

1. **English is the source.** Every other language is a translation of the English text at its current version. The
   Polish text written in spec 0018 is adopted as it is (owner-reviewed), not translated again.
2. **The build never translates.** Translations are files in git. The build checks them and does not call a model or
   a network service. Rule 3 of spec 0018 (nothing from another host at run time) holds for the new fonts too.
3. **Missing or stale fails the build** (owner, 2026-11-28). A page, a catalog key or a version summary that lacks a
   translation in any target language, or whose translation was made from an older English text, stops the build with
   the file, the languages and the cause.
4. **A translation is edited, never regenerated.** When the English changes, the translator gets the old and the new
   English and changes the current translation where the English changed. A correction a person made by hand survives
   the next run.
5. **The kit stands alone.** Nothing under `tools/i18n/` imports or reads a file outside it, except the files a project's
   config names. No npm dependency. Node 24, ES modules, `node:test`.

### The tool (`tools/i18n/`)

Files:

- `cli.mjs`: the entry point, `node tools/i18n/cli.mjs <command> --config <path to config.json> [options]`. Paths in
  the config are relative to its `root`, which is itself relative to the config file's folder (for the site, `".."`,
  that is `site/`).
- `lib/`: pure functions (config, units, hashing, the Markdown/MDX block reader, the checks, the lock, the knowledge
  base), each tested in `test/`.
- `test/*.test.mjs` and `test/fixture/` (a project of two documents, one catalog, a config, a lock and a small
  knowledge base), used by an end-to-end test of every command.
- `README.md`: what the kit is, how a project adopts it (copy the folder, write the config, run `lock` once on existing
  translations), the commands, the formats. `LICENSE`: MIT.

#### Config (`site/i18n/config.json` for the site)

```json
{
  "project": "auth-core-site",
  "root": "..",
  "source": "en",
  "targets": ["pl", "de", "fr", "es", "uk"],
  "kb": "../tools/i18n/kb",
  "lock": "i18n/i18n.lock.json",
  "glossary": "i18n/glossary.json",
  "lessons": "i18n/lessons.md",
  "style": "i18n/style",
  "memory": "i18n/memory",
  "memoryFrom": [],
  "ownerLocales": ["pl"],
  "sets": [
    {
      "name": "pages",
      "kind": "document",
      "source": "src/content/docs",
      "target": "src/content/docs/{locale}",
      "include": ["**/*.md", "**/*.mdx"],
      "exclude": ["404.mdx"],
      "frontMatter": ["title", "description", "hero.title"],
      "props": { "Card": ["title"] },
      "linkBase": "/Auth-Core/"
    },
    { "name": "copy", "kind": "catalog", "source": "src/copy/en.json", "target": "src/copy/{locale}.json" },
    {
      "name": "summaries",
      "kind": "catalog",
      "source": "src/data/version-summaries.en.json",
      "target": "src/data/version-summaries.{locale}.json",
      "maxLength": 300
    }
  ]
}
```

- `ownerLocales`: languages the owner reads and approves in person; the skill shows the owner their full diff (below).
- A document set's `source` folder is read recursively; folders named like a target locale are skipped, so
  `src/content/docs/pl/fit.mdx` is never read as an English page. Globs support `*` and `**` only.
- `frontMatter`: the front matter keys that are text. Every other key must be equal in source and target.
- `props`: per MDX component, the props that are text. Every other prop must be equal.
- `linkBase`: links that start with it are internal (below).
- `maxLength` (catalog sets): the most characters (code points) a translated string may have; check 10 enforces it and
  `context` passes it to the translator.
- `style`, `memory`: the project's style guide folder and translation memory folder. `memoryFrom`: memory folders of
  other projects to read exact matches from (read only; this project never writes there).
- An optional `models` object (`{ "translator": "...", "reviewer": "..." }`) names the subagent models; without it
  the skill uses the session's subagent default (Sonnet on this machine).

#### Units

- **Document unit**: one file of a document set, by its path relative to the set's source folder (`pages:pricing.mdx`).
  Its translation in locale `de` is `<target with {locale}=de>/<same path>`.
- **Catalog unit**: one string leaf of a catalog, by its JSON Pointer (RFC 6901: `/` between keys, `~1` for a `/` and
  `~0` for a `~` inside a key): `copy:/start/benefits/0/title`, `summaries:/0.4.0`. A dot is an ordinary character, so
  a version key is one key. Arrays are indexed. Non-string leaves (numbers, booleans, null) are not allowed.

#### Hashes and the lock (`site/i18n/i18n.lock.json`)

- Text is normalised before hashing: a leading BOM is dropped, CRLF and CR become LF. `sha256` is the hex SHA-256 of
  the UTF-8 bytes. `blob` is the git blob id of the same bytes (SHA-1 of `blob <length>\0<bytes>`), computed without
  calling git, so that the old text can be read back later with `git cat-file blob <id>` when it was committed.
- The lock, written with sorted keys and two-space indentation so its diffs stay small:

```json
{
  "version": 1,
  "units": {
    "pages:pricing.mdx": {
      "de": {
        "from": "<sha256 of the English when translated>",
        "fromBlob": "<blob of the English file then>",
        "target": "<sha256 of the translation when locked>",
        "targetBlob": "<blob of the translation file then>",
        "by": "machine",
        "reviewed": "agent",
        "date": "2026-12-01"
      }
    },
    "copy:/start/headline": {
      "pl": { "from": "...", "fromBlob": "<blob of en.json then>", "target": "...", "targetBlob": "<blob of pl.json then>",
              "by": "human", "reviewed": "owner", "date": "2026-12-01" }
    }
  }
}
```

- `by`: `machine` or `human`. `reviewed`: `agent`, `owner`, `human` or `none`. For a catalog unit, `from` and `target`
  hash the string itself; `fromBlob` and `targetBlob` are the blobs of the whole catalog files, from which the old
  string is read.
- `confirm` adds `"confirmed": "<reason>"` to the entries it touches.
- `date` is today's date in UTC, or the value of `--date YYYY-MM-DD` on `lock` and `confirm` (for tests).

#### Commands

| Command | What it does | Exit |
|---|---|---|
| `status [--json]` | Every unit and target locale with its states: `ok`, `missing` (no translation), `unlocked` (a translation, no lock entry: a new locale, an adoption), `stale` (the English changed after the lock entry), `edited` (the translation changed after its lock entry), `orphan` (a lock entry for a unit that no longer exists). `stale` and `edited` can both hold and are both shown. For `stale`, whether the old English can be read back from git. | 0 |
| `check [--json] [--unit u] [--locale l] [--no-lock]` | The checks below. Errors and warnings, one line each. `--unit` and `--locale` narrow it; `--no-lock` skips the lock part of check 1 (`unlocked`, `stale`, orphans) and keeps the rest, which is what a translator runs before anything is locked. | 1 on any error |
| `context <unit> <locale>` | One JSON bundle for a translator or reviewer: the English now, the English then (when it can be read back), the translation now, the set's rules (text front matter keys, text props, link base), the glossary entries whose English term occurs in the unit, the paths of the style guides for the locale (shared, then project), the lessons for the locale, and the exact matches per block or string from the project's translation memory, then from each `memoryFrom` folder. | 0, 1 when the unit does not exist |
| `lock <unit or --all> <locale or --all> [--by machine or human] [--reviewed agent, owner, human or none]` | Records the current English and translation in the lock (defaults `--by machine --reviewed agent`). Skips units with no translation (`missing`) and lists them. Refuses, and changes nothing, when `check --no-lock` reports an error for a unit it would lock; the unit's own lock state is never a reason to refuse. `--prune` removes orphan entries. | 1 on refusal |
| `confirm <unit> --reason "<text>" [--locales a,b]` | After an English edit that changes no meaning (a typo, punctuation), marks the translations fresh without changing them: `from` and `fromBlob` take the current English, `confirmed` records the reason. Default: every target locale. | 1 when the unit does not exist |
| `remember [--locale x]` | Adds the aligned pairs of every `ok` unit to the project's translation memory (below). | 0 |

#### The block reader (documents)

A line-based reader of Markdown and MDX, no parser dependency. It splits a document into front matter (a YAML subset:
scalars and one level of nesting, plain or quoted) and an ordered list of blocks: `import` lines, fenced code, headings
(with their level), table rows, list items (with their list's marker kind and indentation), footnote definitions,
MDX/HTML tags (opening, closing, self-closing, with name and props), and paragraphs (runs of other non-blank lines).
It also reads:

- **nesting**: lines indented inside an open tag (the four-space bodies of `Card`, with their paragraphs, bold text and
  lists) are child blocks of that tag; the structure of check 4 includes the depth;
- **inline tags**: a tag inside prose (`<CurrentVersion />` in a list item) or a tag line holding text
  (`<div class="ac-buy"><LinkButton href="...">Write to buy</LinkButton></div>`) gives inline tag tokens, compared
  like code (check 5), and prose, which is text;
- **link titles**: in `[text](/Auth-Core/pricing/ "Pricing")` the text and the title are text; an empty title in the
  English stays empty.

Inside a block it separates prose from inline code, inline tags, link targets, footnote references and autolinks. A
prop whose value is an expression (`style={{...}}`) is compared as written, never as text. The checks and the
translation memory work on this list. What it must read correctly is fixed by the site's current pages and the fixture,
which copies the shapes of `pricing.mdx` and `compare.mdx`; a construct it cannot place is an error naming the line,
never a silent pass.

#### Checks (`check`)

Errors (the build stops):

1. **Completeness and freshness.** Every unit has a translation in every target locale (not `missing`), a lock entry
   (not `unlocked`), and the entry's `from` equals the hash of the current English (not `stale`). No orphan lock entry.
   Every target file of a document set has an English twin (no page that exists only in German).
2. **Front matter.** Same keys; non-text keys equal; text keys non-empty.
3. **Imports.** The same import lines in the same order, each pointing at the same file once its relative path is
   resolved from its own folder (`pl/` pages carry one more `../`).
4. **Structure.** The same sequence of blocks: heading levels, list item counts per list, table rows and columns, the
   same MDX/HTML tags in the same order with equal non-text props; text props non-empty.
5. **Code.** Fenced blocks and inline code spans equal, byte for byte, as a multiset per block.
6. **Links.** The same number of links per block. An external link (any scheme, or not starting with `linkBase`) is
   equal. An internal link to a page, `linkBase + rest` in the English, is `linkBase + locale + '/' + rest` in the
   translation (`/Auth-Core/pricing/` becomes `/Auth-Core/de/pricing/`); an internal link to a file that is not a page
   (no trailing slash) is equal.
7. **Footnotes.** The same footnote ids, referenced and defined; the definitions' URLs equal.
8. **Numbers.** Per block (documents), per text front matter key, or per string (catalogs), the multiset of digit
   runs in the prose is the same.
   Order and the number format may change: `EUR 490` against `490 EUR` passes, `2.5` against `2,5` passes, `450 EUR`
   fails.
9. **Kept terms.** Every `keep` term of the glossaries (shared and project) that occurs in the English prose of a
   block, text front matter key or string occurs in its translation, case-sensitive, starting at a word boundary;
   letters may follow it, so a Polish ending passes (`Docker` in `Dockerem`). `Auth-Core` stays in Latin letters in
   Ukrainian. A `keep` entry is a name whose written stem no target language changes: `Linux` (Polish `Linuksem`) is
   not one.
10. **Catalogs.** Same keys, same array lengths, string leaves only, non-empty strings, the same `{name}`
    placeholders, and no string longer than the set's `maxLength`.

Warnings (the build passes; `status` and the skill show them):

- `edited`: the translation changed after its lock entry (a hand edit not yet locked).
- A preferred glossary term not found in a translation. Inflection (German, Ukrainian, Polish) makes this unreliable as
  an error; the reviewer judges it.

Output: one line per problem, `<unit> [<locales>]: <cause>`, then a count; `--json` gives the same as an array. Example:

```
i18n check: 3 problems
  pages:pricing.mdx [de, fr]: stale, the English changed after the translation (run /translate, or i18n confirm for a typo)
  pages:compare.mdx [pl]: link /Auth-Core/pricing/ should be /Auth-Core/pl/pricing/
  pages:pricing.mdx [de]: the number 490 of the English is missing
```

### The knowledge base

Two layers. The shared layer, `tools/i18n/kb/`, travels with the kit to every project and holds only what is true of
a language, never a project's text: general glossary terms, style guides, language lessons. The project layer sits
beside the project's config and wins over the shared one where both speak: product terms, product lessons, and the
translation memory. A project's text never enters the shared layer, because the shared layer is public in this
repository and a later project (Toviq) may be private.

- **Glossary** (`tools/i18n/kb/glossary.json`, `site/i18n/glossary.json`). The shared one, for example (the project
  one adds `Auth-Core`, `BSL 1.1`, `Toviq`):

  ```json
  {
    "keep": ["PostgreSQL", "Docker", "GitHub", "JWT", "JWKS", "RS256"],
    "terms": [
      { "en": "sign-in", "why": "the act; the button verb is 'sign in'",
        "pl": "logowanie", "de": "Anmeldung", "fr": "connexion", "es": "inicio de sesión", "uk": "вхід" }
    ]
  }
  ```

  A project term with the same `en` replaces the shared one. Product meanings live in the project layer (in Auth-Core
  a "company" is the customer organisation: `de` "Unternehmen", not "Firma"); general UI and security vocabulary in the
  shared one.
- **Style guides** (`tools/i18n/kb/style/<locale>.md`, optional `site/i18n/style/<locale>.md`): form of address,
  quotation marks, punctuation, how prices, dates and numbers are written, tone. Defaults (owner, 2026-11-28):

  | Locale | Address | Notes |
  |---|---|---|
  | `pl` | Ty, capitalised | as on the site today |
  | `de` | Sie | the site sells a licence to companies; „…“ quotes |
  | `fr` | vous | French of France; a narrow no-break space before `: ; ! ?`; « … » quotes |
  | `es` | tú | neutral international Spanish, no *vosotros* |
  | `uk` | ви | « … » quotes; no Russian calques |

- **Translation memory** (project layer only: `<memory>/<locale>.jsonl`, in this site `site/i18n/memory/`): one
  approved pair per line,
  `{"en": "...", "text": "...", "by": "machine" or "human", "reviewed": "...", "project": "...", "date": "..."}`, sorted
  by `en`. Pairs come from `remember`: document blocks aligned by position (check 4 guarantees the same structure) and
  catalog strings by key. One pair per `en` text: a `human` pair replaces a `machine` one and is never replaced by one;
  between equals, the newer wins. On a tie (same `by`, same `date`, other text) the stored pair stays while its text is
  still a translation of that `en` in some `ok` unit, and otherwise the first current pair replaces it. So a translation
  corrected twice on one date ends with the new text, and two units with the same `en` and different translations give
  the same result in every run. `context` offers exact matches (after whitespace is collapsed), from this project's
  memory first, then from each `memoryFrom` folder; the translator uses them unless the context of the unit forbids
  it, and says so. A project reads another project's memory only when its config names it, and never writes there.
- **Lessons** (`tools/i18n/kb/lessons.md`, `site/i18n/lessons.md`): one section per locale, one line per lesson:
  `- 2026-12-01 (auth-core-site): <the rule>. Why: <the finding it came from>.` A lesson about the language goes to the
  shared file, a lesson about the product to the project's. A shared lesson quotes at most the word or term it is
  about, never a sentence of a project's text.

### The skill (`/translate`)

`tools/i18n/skill.md` holds the procedure; `.claude/skills/translate/SKILL.md` has the skill's front matter and one
line telling Claude to read and follow `tools/i18n/skill.md`. The session that runs the skill is the orchestrator.

1. **Find the work.** `status --json`. Nothing `missing`, `stale` or `edited`: report that and stop. A unit both `edited` and `stale` goes to step 7 first, for the lessons only, and then to the translation work.
2. **Translate.** One translator subagent per target locale that has work, in parallel: per locale, not per unit,
   because the units of one locale share its glossary, address and tone, and one translator keeps them consistent.
   Each gets the `context` bundle
   of each of its units and the rules of this spec in short (edit in place, keep structure, the checks). It writes the
   target files, runs `check` and fixes its own errors, at most three rounds; a unit still failing is reported, not
   locked.
3. **Review.** One reviewer subagent per locale, started fresh (it sees the bundle and the new translation, not the
   translator's reasoning). It reports findings: meaning that differs from the English, a glossary term not used, tone
   or address against the style guide, typography. The translator, resumed, fixes them; at most two rounds. A finding
   left open becomes a question for the owner.
4. **Learn.** Each fixed finding becomes a lesson (shared or project layer, by its subject). A new term the run used
   becomes a proposed glossary entry, listed in the report and written only after the owner's yes.
5. **Lock.** `lock` for every unit that passes, `--by machine --reviewed agent`.
6. **Report to the owner, in Polish.** Per locale: the units changed, the reviewer's findings and how each was fixed,
   open questions. For each `ownerLocales` locale (Polish): the full diff of the text, for the owner's approval; on the
   owner's yes the skill relocks those units with `--reviewed owner`; a correction the owner makes is a hand edit (step 7). For other
   locales a back-translation to Polish is given only on request: `/translate --back de`.
7. **Hand edits** (`/translate learn`). For each `edited` unit: the locked text is read back from `targetBlob`, the
   difference to the person's text is turned into lessons and, where it is a term, a glossary proposal; then
   `lock --by human --reviewed human` (or `owner` for an owner locale). A unit both `edited` and `stale` is not locked here: the
   translator edits the person's text in place for the English change, and the unit is locked as in step 5.
8. **Remember.** After the owner approves the run, `remember` adds its pairs to the translation memory.

The skill commits nothing; the owner's usual commit rules apply. The report is the session's message, not a file in
the repository; the lasting record is the lock, the lessons, the glossary and the memory.

### The site

#### Locales and paths

- `site/src/lib/locales.mjs`: the one list, in this order:
  `en` (root, "English"), `pl` ("Polski"), `de` ("Deutsch"), `fr` ("Français"), `es` ("Español"), `uk` ("Українська"),
  plus `SOURCE = 'en'` and `BINDING_LOCALES = ['de', 'fr', 'es', 'uk']`. The code of Ukrainian is `uk` (ISO 639-1),
  shown as "Українська".
- `astro.config.mjs`: Starlight `locales` built from the list. Starlight ships UI strings for `de`, `fr`, `es` and `uk`
  (as for `pl`), so `src/content/i18n/` needs no file for them. The sidebar labels come from the catalogs' `nav.*` keys.
- `paths.mjs`: `pagePath(lang, slug)`, `slugOf(id)` and `langOf(id)` read the list; `otherLanguagePath` gives way to
  `languagePaths(id)`: the same page in every other language. No `lang === 'pl'` remains in `site/src/`.

#### Copy catalogs (`site/src/copy/<locale>.json`)

Everything a component says moves out of code into one nested catalog per locale, with the same keys in all six:

- `start.*`: all of `START_COPY` (headline, subline, buttons, facts, benefits, diagram, licence, fit, versions, steps).
  `STEP_YAML` and `QUICKSTART_URL` stay in `start-copy.mjs`, which keeps only them.
- `footer.*`: the licence lines, the edit link label.
- `versions.*`: the Versions page labels and `versions.note`. In English the note is "The details below are in English,
  as in the changelog." and it is shown on every page except the English one.
- `sources.heading` ("Sources") and `sources.back` (the back link's label prefix), read by `footnote-labels.mjs`, which
  finds the locale from the page path (`/content/docs/<locale>/`).
- `date.months` (twelve short names) and `date.pattern` (`"{d} {m} {y}"`, German `"{d}. {m} {y}"`), read by
  `formatDate`, which stays free of `Date` and `Intl` (spec 0018).
- `nav.*`: the five sidebar labels.
- `compare.pickLabel` ("Pick it when") and `compare.insteadLabel` ("Auth-Core instead when"): the two labels that
  `compare.mdx` now passes in a `style` prop, read by `Picks.astro` (Pages).
- `binding.*`: the binding-English note (below). Present in every catalog, like every key; shown only in
  `BINDING_LOCALES`.
- `notFound`: the one line of the 404 page.

`site/src/lib/copy.mjs` imports the six catalogs and gives `copyFor(lang)`. `Hero`, `StartBento`, `VersionList`,
`Footer`, `PageTitle` and the new `Picks` and `NotFound` read their language from `Astro.locals.starlightRoute`, as
`Hero` does now; the `lang` prop goes, so the bodies of `index.mdx` and `versions.mdx` are the same in every language
(only the front matter differs).

The move to catalogs carries only the strings the site has today. The keys new in this spec (Appendix A) join the
English catalog together with the four new locales, and the first `/translate` run gives them in all five languages,
Polish included, for the owner's review.

#### Pages

- `src/content/docs/{de,fr,es,uk}/`: the six pages each, translations of the English (24 files).
- **Polish adoption:** after the move to catalogs, `lock --all pl --by human --reviewed owner` records the current
  Polish pages, copy and summaries: only Polish text the site has today. `versions.note` is the one key whose Polish
  exists before its English (Appendix A); its English is written first and the Polish is locked against it. A Polish page that fails a structural check (a paragraph split differently from
  the English, say) is brought to the English structure first, with no change of meaning; the owner sees that diff.
- **Footer:** the licence lines, the edit link, then every other language as a plain link with `hreflang` and `lang`,
  in the order of the list, working without JavaScript (spec 0018, Documents). The five links wrap at 375 px and keep
  the 44 px touch width of `.ac-footer a[hreflang]`.
- **Comparison:** the `<div class="ac-picks" style={{...}}>` of `compare.mdx` and its Polish twin becomes
  `<Picks>...</Picks>`, a component that renders the same `div` and sets `--ac-pick-label` and `--ac-instead-label`
  from `compare.*`. The CSS (`theme.css`, `content: var(--ac-pick-label)`) stays; the MDX is the same in every
  language.
- **License, English:** `license.md` and `footer.open` add `tools/i18n/` to the MIT folders (`clients/`, `samples/`,
  `docs/`, `site/`). This makes the Polish twins stale; they come up to date in the first `/translate` run, with the
  owner's yes on the Polish diff.
- **License and Pricing in `de`, `fr`, `es`, `uk`:** below the title, one note (owner, 2026-11-28), from
  `binding.*`: this page is a translation for convenience; the English page is binding, with links to the English page
  and to the repository's `LICENSE`. `PageTitle.astro` renders it for the slugs `license` and `pricing` in
  `BINDING_LOCALES`, so the MDX of the pages keeps the English structure. Polish and English show no note.
- **Versions:** the changelog bodies keep `lang="en"` on every non-English page.
- **404:** `404.mdx` at the root, outside the document set (`exclude`), one page for every language. Its body renders
  `NotFound.astro`, which lists `notFound` of each catalog in the order of the list, each line with its `lang`. The
  footer shows no language links on it, as now (`hasTwin` in `Footer.astro` stays).

#### Version summaries

`src/data/version-summaries.<locale>.json` for the six locales. The English is written by hand (spec 0018, Settled 5);
the other five are translations through the kit, so a missing or stale one fails `i18n check`. The site's own
`checkSummaries` keeps its rules (every server version present, no extra version, at most 300 characters) and runs over
the six files.

#### Font

Space Grotesk has no Cyrillic subset (it ships latin, latin-ext and vietnamese), so Ukrainian text would fall back to
a system font. A second family is added for Cyrillic only: its `cyrillic` subset files for weights 400, 500 and 700,
pinned exactly in `site/package.json`, placed after Space Grotesk in the font stack, so Latin letters keep Space
Grotesk and only Cyrillic letters use it. The family is Manrope (`@fontsource/manrope`): the owner left the choice
between Manrope and Onest to the plan (2026-11-28), and the plan took the smaller package. IBM Plex Mono has Cyrillic
already.

#### Prebuild and workflow

- `site/package.json`: `"i18n": "node ../tools/i18n/cli.mjs --config i18n/config.json"`; `prebuild` runs
  `node --test ../tools/i18n/test/*.test.mjs scripts/*.test.mjs` before `node scripts/prebuild.mjs`.
- `prebuild.mjs`: step 3 reads six summary files; step 4 (page parity) is replaced by the kit's `check`, called as a
  function, which covers pages, catalogs and summaries. `checkParity` and its tests go; the other site checks stay.
- Files that change: `scripts/checks.mjs` (`SUMMARY_FILES` from the list, `checkParity` goes),
  `src/lib/versions.mjs` (`MONTHS` goes, `formatDate(date, lang)` reads `date.*`), `src/lib/paths.mjs`,
  `src/lib/footnote-labels.mjs` (`PL_PATH` goes; every locale folder of the list), `src/lib/start-copy.mjs`, the
  components named under Copy catalogs, `astro.config.mjs`.
- Tests in `scripts/prebuild.test.mjs` that assume two languages are rewritten over the six: `formatDate`,
  `otherLanguagePath` (becomes `languagePaths`), the shape of `START_COPY` (becomes the shape of the catalogs), the
  footnote labels; the parity tests go with `checkParity`.
- A guard test fails on a `'pl'` or `"pl"` string literal in `site/src/` or `site/scripts/`, except
  `src/lib/locales.mjs`, `src/copy/`, `src/content/` and the test files.
- `.github/workflows/site.yml`: `tools/i18n/**` joins the `paths` of the push trigger. The checkout already holds the
  whole repository, so `../tools/i18n` is there for `withastro/action`.

### Documents

- Root `CLAUDE.md`, "Release condition": no tag until all six summary files carry the version: the English by hand,
  the other five through `/translate`, the Polish approved by the owner.
- `docs/operations/releases.md`, "Before the tag": the same, with the commands.
- Root `LICENSE` and `README.md` ("License"): `tools/i18n/` joins `clients/`, `samples/`, `docs/` and `site/` among the
  files under MIT, outside the Licensed Work.
- `tools/i18n/README.md`: as above, for a reader in another project.

## Acceptance criteria (Done when)

1. `node --test tools/i18n/test/*.test.mjs` passes; every check of the Checks section has a test that fails on a broken
   sample and passes on a good one (guard: one named test per check, 1 to 10, plus `edited` and `orphan`).
2. The end-to-end test runs `status`, `check`, `context`, `lock`, `confirm` and `remember` on `test/fixture/` and
   compares their output with expected files (guard: `cli.test.mjs`).
3. `lock` refuses a unit with a check error and leaves the lock file byte-identical (guard: a test).
4. A hand edit of a locked translation shows as `edited` in `status`, and is never reported as an error by `check`
   (guard: a test).
5. No file under `tools/i18n/` imports anything outside it, and `tools/i18n/` has no `package.json` dependency (guard: a
   test that scans the imports).
6. `cd site && npm ci && npm run build` passes from a clean clone on Windows (Git Bash) and in the Linux test container,
   with all six locales.
7. After the site's move to catalogs, and before the four new locales, the English and Polish pages render as before:
   the visible text, links, `lang` and `hreflang` of every built page in `dist/` are the same before and after (guard:
   a comparison script the verifier runs on both builds, not committed), and screenshots of every page at 1440 px in
   both themes match (guard: the verifier's side-by-side screenshots).
8. Each break fails the build with its cause (guard: the verifier does each once on the real site): an English sentence
   of `fit.mdx` changed; `de/compare.mdx` removed; `490` changed in `fr/pricing.mdx`; an internal link in
   `es/license.md` left without its locale; a footnote removed from `uk/compare.mdx`; the `uk` summary of the newest
   version removed; `Auth-Core` transliterated in a Ukrainian catalog string.
9. `i18n confirm` after a punctuation-only English edit makes the build pass again without touching any translation
   (guard: the verifier).
10. Every page exists at `/`, `/pl/`, `/de/`, `/fr/`, `/es/` and `/uk/` paths, with `lang` set on `<html>`; the footer
    of each links the five other languages without JavaScript (guard: the verifier loads each page with JavaScript off).
11. License and Pricing in `de`, `fr`, `es`, `uk` show the binding-English note with both links; in `en` and `pl` they
    do not (guard: the verifier).
12. Ukrainian text uses the chosen Cyrillic font, Latin text keeps Space Grotesk (guard: the computed font of a
    Cyrillic and a Latin word on `/uk/`, in the verifier's notes).
13. No request to another host and no cookie on any new page (spec 0018 rules 3 and 4; guard: the network log).
14. `axe` reports no violation on the Start, Pricing and Comparison pages of `de`, `fr`, `es` and `uk`, both themes.
15. The first `/translate` run ends with `check` green, no open reviewer finding, the lessons and glossary proposals
    listed, and the owner's yes on the Polish diff (there is none if no Polish unit changed) and on the report.
16. `remember` has filled `site/i18n/memory/{de,fr,es,uk}.jsonl` from the approved run, and `pl.jsonl` from the
    adopted Polish text; `tools/i18n/kb/` holds no memory folder and no sentence of the site (guard: a kit test that
    fails on a `memory/` folder under `kb/`).
17. Root `CLAUDE.md`, `docs/operations/releases.md`, `LICENSE` and `README.md` say what the Documents section says
    (guard: the verifier reads each section against it and greps each file for `tools/i18n/`).
18. `formatDate` gives the expected text for one date in each of the six locales; the footnote heading and back label,
    and the five sidebar labels, are the catalog's for each locale (guard: tests in `prebuild.test.mjs`).
19. The 404 page shows the six `notFound` lines, each with its `lang`, and no language links (guard: the verifier).
20. Every page carries `hreflang` alternates for the six locales, and the sitemap lists the pages of all six (guard:
    the verifier reads `dist/`).
21. No `'pl'` literal is left outside the allowed files (guard: the test of the Prebuild section).

## Decisions (owner, 2026-11-28)

1. **Reuse targets:** other Astro sites and docs, application UI (Toviq), README and docs in a repository. So the core
   knows only documents and catalogs, not Astro.
2. **Who translates:** Claude in a Claude Code session now; the format lets people correct translations later without
   a rebuild of the kit. Rejected for now: a script calling an API (a key, a cost), human translators only.
3. **Missing or stale fails the build**, as for Polish today. Rejected: an English fallback with a note; a split rule
   (facts strict, prose lenient).
4. **License and Pricing are translated with a binding-English note** in `de`, `fr`, `es`, `uk`. Rejected: no note;
   those pages in English only.
5. **Approach: an own kit with a lock file, deterministic checks and a skill.** Rejected: Lingo.dev CLI (needs its
   engine or an API key; none of our checks); PO or XLIFF segments assembled at build time (fragile for MDX, pages stop
   being readable files).
6. **A knowledge base with all four parts:** glossary, style guides, translation memory, lessons, shared across
   projects and extended by each.
7. **Where the kit lives:** left to the design ("depending on complexity"); Settled 1 records the choice.
8. **Polish becomes a target language** reviewed by the owner, adopted as it is, not translated again.
9. **Tone:** `de` Sie, `fr` vous, `es` tú, `uk` ви, `pl` Ty, as the style guides say.
10. **Footer** lists every other language as plain links.

### Settled in this spec

1. **The kit lives in `tools/i18n/` of this repository, MIT, standing alone** (Rule 5), and moves to its own repository
   when a second project uses it. A repository of its own now would be two repositories to release before anyone else
   uses it.
2. **The skill's text lives in the kit** (`tools/i18n/skill.md`); `.claude/skills/translate/` only points at it, so
   copying the folder carries the skill.
3. **The build does not read style guides, translation memory or lessons**, only the glossaries' `keep` lists (check
   9). In this repository the shared glossary is in the checkout; a project that pins the kit elsewhere names its path
   in `kb`.
4. **A document is one unit for freshness**, with the old English read back from git so the translator edits only
   what changed. Rejected: per-paragraph freshness, which needs stable paragraph ids in the English files.
5. **The translation memory aligns blocks by position**, which check 4 makes safe, so no ids are added to the pages.
6. **Room for human translators**: `by`, `reviewed`, `edited` and `/translate learn` are the whole of it now; an XLIFF
   export can be written later from the same units.
7. **Preferred glossary terms warn, `keep` terms fail.** Inflection makes an exact match of a preferred term wrong too
   often; a kept term never inflects.
8. **The 404 page stays outside the document set** and takes its six lines from the catalogs, so the kit still covers
   its text.
9. **`StartBento` and `VersionList` take their language from the route**, so their MDX pages are identical in every
   language and check 4 needs no exception for a `lang` prop. `Picks` does the same for the Comparison labels.
10. **The translation memory is per project; the shared layer holds language only.** This narrows Decision 6 for one
    reason: `tools/i18n/kb/` is public in this repository and moves with the kit, while a later project (Toviq) may be
    private, so no project's sentences may enter it. A project can still read another's memory through `memoryFrom`.

## Open questions for the owner

None. (The Cyrillic font, open here before, is Manrope: the owner left the choice to the plan, 2026-11-28.)

## Verification notes (for the local verifiers)

- Build from a clean clone on Windows (Git Bash) and in the Linux test container.
- Do each break of criterion 8 once, read the cause line, restore.
- Screenshots: every page of `en` and `pl` before and after the move to catalogs (1440 px, both themes); the Start page
  of each of the six locales at 1440 px and 375 px, dark theme; the Ukrainian Start in both candidate fonts.
- Load every page of `de`, `fr`, `es`, `uk` with JavaScript off and with the network log open.
- Run `axe` as criterion 14 says.

## To verify during implementation

1. The blob id computed by the kit equals `git hash-object` of a committed `.md`/`.mdx`/`.json` file on Windows with
   the repository's line-ending settings (no `.gitattributes` rule covers these types today).
2. The file names of Fontsource's per-subset CSS (`cyrillic-400.css` or the weight file with a `unicode-range`) for
   the chosen font.
3. `astro.config.mjs` can import the JSON catalogs (`with { type: 'json' }`) in Node 24.
4. The Sätteri factory context's `fileURL` gives the locale folder for `footnote-labels.mjs` on every locale, as it does
   for `pl/` now.
5. Starlight's `hreflang` alternates and Pagefind's per-language index cover the four new locales without settings.
6. The block reader reads every current page of the site; any construct it refuses is listed in the plan.
7. `Astro.locals.starlightRoute` is set in components rendered from an MDX body (`StartBento`, `VersionList`, `Picks`,
   `NotFound`), as it is in the `Hero` override.

## Appendix A: new English strings

Keys that do not exist on the site today. The English is written with this spec; the other five languages come from
the first `/translate` run.

| Key | English |
|---|---|
| `binding.note` | This page is a translation for convenience. The English page is binding. |
| `binding.english` | Read the English page |
| `binding.license` | LICENSE in the repository |
| `versions.note` | The details below are in English, as in the changelog. (The Polish exists today and is adopted.) |
