# Site Languages and Translation Kit Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

- **Plan:** 0019
- **Date:** 2026-11-28
- **Author:** Alex
- **Spec:** [`docs/superpowers/specs/0019-site-languages-and-translation-kit.md`](../specs/0019-site-languages-and-translation-kit.md) -
  the plan argues from the spec; where they disagree, **the spec wins** and the disagreement is a finding (see
  [`docs/workflow.md`](../../workflow.md)). The choices the spec leaves open are in "Decisions taken in this plan" at the end.
- **Based on:** `main` at `a14f0fe` plus the spec commit `8126138`. Every anchor below was checked on that tree on 2026-11-28.
- **Acceptance map:** [`0019-acceptance-map.md`](0019-acceptance-map.md).
- **Branch:** `claude/happy-lalande-c188de`, the branch of the spec. Every task commits on it; no PR. After Task 15 and the owner's yes,
  Task 16 merges it into `main` locally with `git merge --no-ff`.
- **Spec/code mismatches found while writing the plan (for reviewers; the plan follows the code):**

  1. (kit) The spec's config example excludes `404.mdx`, while the site has `site/src/content/docs/404.md` today. Task 9 renames it. The
     fixture uses the shape after Task 9 (`docs/404.mdx`, excluded by the config).
  2. (kit) The current site pages carry `lang` props (`<StartBento lang="en" />`, `<VersionList lang=...>`). compare also has
     `<div class="ac-picks" style={{...}}>` with Polish labels in the `pl` page's style. Check 4 compares tags and props, so
     it fails on these pages until Task 9 removes the `lang` props (verified against the site files). The kit fixture copies the pages in
     the shape the checks accept. The site part must not run `check` on the site before Task 9.
  3. (kit) The spec says the fixture has "two documents, one catalog". The fixture has three documents (`compare`, `index`, `pricing`) and
     one catalog, because the three site pages hold different reader shapes (tables, tags, footnotes, the Start page links).
  4. (kit) The spec's lock example lists entry keys unsorted, but the spec also says "sorted keys". The plan writes `version` first and
     sorts every other key at every level (`serialiseLock`), and the expected `lock.json` shows that order.
  5. (kit) The spec does not say where the count line goes in `check` and `lock` output. The plan prints the count line first, then one
     indented line per problem (`i18n check: 1 problems`, then `  <unit> [<locales>]: <cause>`).
  6. (kit) `englishThen` and `oldEnglishReadable` need `git` on PATH and a checkout git trusts (`safe.directory` in the Linux container).
     Without git, the old English is `null` and the status says it is not readable. The spec does not name this condition.
  7. (kit) A file saved with a byte-order mark gives a `blob` that differs from `git hash-object` of the same file. The kit hashes the LF
     text without the mark, as the spec requires. The test `hashes: the blob equals git hash-object of a CRLF and an LF working file`
     compares only files without a mark.
  8. (kit) Node 24's `node --test` reporter prints `ℹ tests N`, `ℹ pass N`, `ℹ fail N`, not TAP `# pass N`. Every expected output in this
     part uses the `ℹ` lines. A site-part step that greps for `# pass` finds nothing.
  9. (kit) The spec's commands table (line 192) says `check --no-lock` skips `unlocked`, `stale` and orphans. The plan also skips `edited`,
     because `edited` is a lock-state warning, and `lock` uses `--no-lock` to decide on a refusal.
  10. (kit) The spec's table says `remember` exits 0. The plan exits 1 on an unknown locale or a project with no memory folder, with the
      message `i18n remember: ...`, the same as every other command's errors.
  11. (site) **The 404 page is three pages in `dist/`, not one.** Starlight builds a fallback `<locale>/404/index.html` for every locale
     (today `pl/404/index.html`, route id `pl/404`), so the build counts 14 HTML files now (12 pages, `404.html`, `pl/404`) and 42 after
     Task 12 (36 pages, `404.html`, five fallbacks). The plan follows the build: `check-links ok: 14 pages` and `42 pages`; `slugOf` gives
     `404` for `pl/404`, so the footer shows no language links on the fallbacks either.
  12. (site) **Criterion 7 says the `lang` of every page is "the same before and after"**, but the spec's Pages section makes the 404 page mark
     each of its lines with its `lang`, which is new on `404.html` and `pl/404/index.html`. The plan follows the Pages section: the
     comparison expects exactly those two differences and nothing else (Task 9 Step 12, Task 15 Step 3).
  13. (site) **`footer.open` today names no folder** ("Clients, samples and docs: MIT.", without `site/`), while the spec says it adds
     `tools/i18n/` "to the MIT folders (`clients/`, `samples/`, `docs/`, `site/`)". The plan proposes an English wording and asks the
     owner before Task 11 (Open question 1).
  14. (site) **The spec names `pagePath(lang, slug)` and `formatDate(date, lang)`**; the plan names the argument `code`. All six locales have
     `code === lang`, so the values are the same; `languagePaths` returns both `code` and `lang`.
  15. (kit) **The spec's example cause of check 8, `the number 490 of the English is missing`, starts with an article**; every cause
     of the kit starts with its keyword (`number 490 of the English is missing`), because Task 11's classifier reads the first word.

## Goal

A translation kit in `tools/i18n/` (a Node tool with no dependencies, a knowledge base, the `/translate` skill) and, on top of it, the
project site in six languages: English at `/Auth-Core/`, Polish, German, French, Spanish and Ukrainian under `/Auth-Core/pl/`, `/de/`,
`/fr/`, `/es/`, `/uk/`. Met when:

```
node --test tools/i18n/test/*.test.mjs                       # -> pass, one named test per check 1-10, plus edited and orphan
cd site && npm ci && npm run build                           # -> exit 0, six locales, i18n check green
cd site && npm run i18n -- status                            # -> every unit ok in pl, de, fr, es, uk
```

and an English sentence changed in `site/src/content/docs/fit.mdx` makes `npm run build` fail with
`pages:fit.mdx [pl, de, fr, es, uk]: stale, ...` until `/translate` (or `i18n confirm` for a typo) has run.

## Architecture

The kit is two layers. `tools/i18n/lib/` holds pure functions: text normalisation and hashes, the config, the units (document files and
catalog string leaves by JSON Pointer), the line-based Markdown/MDX block reader, the checks, the lock and the states, the knowledge
base and the translation memory. `tools/i18n/cli.mjs` wraps them as six commands, and `tools/i18n/lib/api.mjs` gives the site's prebuild
the same check as a function. The site loses its two-language branches: one list of locales (`site/src/lib/locales.mjs`), one JSON
catalog of copy per locale (`site/src/copy/<locale>.json`) read by every component through the Starlight route, and the kit's `check`
in place of the old page parity. The translations themselves are made by the `/translate` skill in a Claude Code session (Task 12),
never by the build.

## Tech Stack

Node 24.19.0 (ES modules, `node:test`, `node:crypto`, `node:child_process` for `git cat-file` only), no npm dependency in `tools/i18n/`.
The site as in plan 0018: Astro 7.4.13, `@astrojs/starlight` 0.43.2, `starlight-links-validator` 0.27.1, Space Grotesk and IBM Plex Mono
from Fontsource 5.3.0; one Cyrillic font added in Task 13 (`@fontsource/manrope` or `@fontsource/onest`, exact pin chosen then).

## Global Constraints

Values copied from the spec, one line each; every task includes them.

- **Rule 1:** "English is the source. Every other language is a translation of the English text at its current version. The Polish text
  written in spec 0018 is adopted as it is (owner-reviewed), not translated again."
- **Rule 2:** "The build never translates. Translations are files in git. The build checks them and does not call a model or a network
  service. Rule 3 of spec 0018 (nothing from another host at run time) holds for the new fonts too."
- **Rule 3:** "Missing or stale fails the build ... stops the build with the file, the languages and the cause."
- **Rule 4:** "A translation is edited, never regenerated."
- **Rule 5:** "The kit stands alone. Nothing under `tools/i18n/` imports or reads a file outside it, except the files a project's config
  names. No npm dependency. Node 24, ES modules, `node:test`."
- **Hashes:** "a leading BOM is dropped, CRLF and CR become LF. `sha256` is the hex SHA-256 of the UTF-8 bytes. `blob` is the git blob id
  of the same bytes (SHA-1 of `blob <length>\0<bytes>`), computed without calling git."
- **Lock file:** "written with sorted keys and two-space indentation"; `by`: `machine` or `human`; `reviewed`: `agent`, `owner`, `human`
  or `none`; `date`: "today's date in UTC, or the value of `--date YYYY-MM-DD`".
- **Check output:** "one line per problem, `<unit> [<locales>]: <cause>`, then a count; `--json` gives the same as an array."
- **Unit ids:** document `pages:pricing.mdx`; catalog `copy:/start/benefits/0/title`, `summaries:/0.4.0` (RFC 6901 JSON Pointer).
- **Globs:** `*` and `**` only. Folders named like a target locale are skipped when a document set's source is read.
- **Summaries:** "every server version present, no extra version, at most 300 characters", over the six files.
- **Dates:** `formatDate` "stays free of `Date` and `Intl` (spec 0018)".
- **Binding note:** in `de`, `fr`, `es`, `uk` only, on License and Pricing, rendered by `PageTitle.astro`; Polish and English show none.
- **Changelog bodies** keep `lang="en"` on every non-English page.
- **Footer:** every other language as a plain link with `hreflang` and `lang`, in the order of the list, without JavaScript; the links
  wrap at 375 px and keep the 44 px touch width of `.ac-footer a[hreflang]`.
- **Tone:** `pl` Ty (capitalised), `de` Sie, `fr` vous, `es` tú, `uk` ви.
- **Commits:** `git -c user.name=Alex -c user.email=mwppl123@gmail.com commit`, the real date and time, no trailer lines of any kind
  (no `Co-Authored-By`, no `Signed-off-by`). One commit per task unless the task says otherwise.
- **This machine:** Windows 10, Git Bash, `core.autocrlf=true`, Node v24.19.0, npm 11.17.0. The working copy of a committed text file
  may hold CRLF; the hashes normalise it, so the lock is the same on Windows and Linux.
- **Writing files:** UTF-8 without a byte-order mark, LF line endings, a final newline. Files with Polish or Cyrillic letters are
  written with the Write tool, never through a shell heredoc. A backslash-u escape typed into the Write or Bash tool arrives as the
  decoded character: where a file must hold the escape as text, write a placeholder and replace it with a script that builds the
  backslash with `chr(92)`, then grep the file.
- **Clean start:** the plan and its acceptance map are committed before Task 1, so `git status --porcelain` prints nothing at the
  start of every task; a step that expects no line from it means no file changed outside the task's commit.
- **Scope:** no change to the service, its image, its API or its tests; nothing under `docs/` except the files Task 14 names.

## Review Focus

Inputs and failure modes the spec implies that a person is most likely to meet and no acceptance criterion names, most likely first;
each has its test in the task named.

1. **A working copy with CRLF line endings, or a file saved with a byte-order mark.** With `core.autocrlf=true` the owner's checkout
   holds CRLF while the Linux container holds LF: the same text must give the same `sha256` and `blob`, so a lock written on Windows
   passes in Linux, and the blob equals what `git hash-object` gives for the committed file (Task 1).
2. **A kept term with an ending, inside a longer word, or in another case.** `Docker` in `Dockerem` and `JWT` in `JWTs` pass;
   `Githubie` for `GitHub` fails; English `JWKS` alone does not require `JWT` (Task 3).
3. **Internal links of other shapes:** with an anchor (`/Auth-Core/pricing/#price` becomes `/Auth-Core/de/pricing/#price`), the Start
   page itself (`/Auth-Core/` becomes `/Auth-Core/de/`), a file that is not a page (`/Auth-Core/favicon.svg` stays equal), a link
   whose title is empty in the English (Task 3).
4. **The language links of the Start page.** Starlight gives the Start pages the ids `''` (English) and `pl`, `de`, ...: a naive
   prefix swap sends `/de/` to `/de/de/` or to nothing. `languagePaths` must give the other five Start pages from each Start page, and
   the other five inner pages from each inner page (Task 8).
5. **The two lists of languages drifting apart:** a locale added to `site/src/lib/locales.mjs` and not to `site/i18n/config.json`'s
   `targets` (or the other way round) would leave pages built but never checked. A site test keeps them equal (Task 10).

## File Structure

| File | Task | Responsibility |
| --- | --- | --- |
| `tools/i18n/LICENSE` | 1 | MIT licence of the kit (a copy of `docs/LICENSE`) |
| `tools/i18n/lib/text.mjs` | 1 | read and write text as LF without a byte-order mark; `sha256` and git `blob` of the LF text |
| `tools/i18n/lib/glob.mjs` | 1 | `*` and `**` patterns of `include` and `exclude` |
| `tools/i18n/lib/config.mjs` | 1 | strict reading of `i18n/config.json`: `root`, paths, locales, sets; refusals name the file |
| `tools/i18n/lib/units.mjs` | 1 | units of document sets (files outside locale folders) and catalog sets (JSON Pointer leaves) |
| `tools/i18n/test/helpers.mjs` | 1 | test helpers: paths from `import.meta.url`, temporary projects, `runCli`, `gitInit`, `lines` |
| `tools/i18n/test/text.test.mjs` | 1 | hashes, `writeText`, globs |
| `tools/i18n/test/config.test.mjs` | 1 | config reading and refusals |
| `tools/i18n/test/units.test.mjs` | 1 | unit lists, catalog leaves, translation files |
| `tools/i18n/lib/frontmatter.mjs` | 2 | the front matter subset: scalars, quotes, one level of nesting; refused constructs with their line |
| `tools/i18n/lib/blocks.mjs` | 2 | the block reader: blocks with `type`, `line`, `depth`, `raw`, `text`, `tokens`; tags, links, footnotes, code |
| `tools/i18n/test/fixture/docs/{pricing,compare,index}.mdx` | 2 | LF copies of the site's English pages, the shapes the reader must handle |
| `tools/i18n/test/fixture/docs/pl/{pricing,compare,index}.mdx` | 2 | LF copies of their Polish twins |
| `tools/i18n/test/blocks.test.mjs` | 2 | reader tests on the fixture pages and on small samples |
| `tools/i18n/lib/checks.mjs` | 3 | checks 2 to 10 and the term warnings; every cause starts with its keyword |
| `tools/i18n/test/checks.test.mjs` | 3 | one test per check 2 to 10, links and kept-term edge cases, the fixture pages pass |
| `tools/i18n/cli.mjs` | 4, 5 | the command line: parse, open the project, run a handler, exit 0, 1 or 2 (Task 5 adds `context`, `remember`) |
| `tools/i18n/lib/kb.mjs` | 4, 5 | glossaries (Task 4); style guides, lessons, memory paths (Task 5) |
| `tools/i18n/lib/lock.mjs` | 4 | the lock file: read, sorted keys with `version` first, entries, get, set, remove |
| `tools/i18n/lib/status.mjs` | 4 | check 1 causes, unit states, old English through `git cat-file blob`, orphans, twins, status rows |
| `tools/i18n/lib/project.mjs` | 4 | `openProject`: config, units, lock, parsed documents, glossary |
| `tools/i18n/lib/api.mjs` | 4 | `runCheck`, `filterProblem`, `collectProblems`: the programmatic API the site's build calls |
| `tools/i18n/lib/args.mjs` | 4 | the six commands, their options, `UsageError` |
| `tools/i18n/lib/commands.mjs` | 4 | handlers of `status`, `check`, `lock`, `confirm` |
| `tools/i18n/test/lock.test.mjs` | 4 | check 1, `edited`, `orphan`, status, lock refusal, skip, confirm, `runCheck` |
| `tools/i18n/test/args.test.mjs` | 4 | argument parsing and exit codes |
| `tools/i18n/lib/memory.mjs` | 5 | translation memory: pairs of a unit, merge rules, `remember` |
| `tools/i18n/lib/context.mjs` | 5 | the `context` bundle of one unit and locale |
| `tools/i18n/kb/glossary.json` | 5 | shared glossary (the spec's example) |
| `tools/i18n/kb/lessons.md` | 5 | shared lessons, one `## <locale>` section per locale |
| `tools/i18n/kb/style/{pl,de,fr,es,uk}.md` | 5 | shared style guides, written in English |
| `tools/i18n/test/kb.test.mjs` | 5 | no `memory/` under `kb/`, kb files only, glossary merge, style and lessons, memory, context, remember |
| `tools/i18n/test/fixture/i18n/{config.json,glossary.json,lessons.md,style/pl.md,memory/pl.jsonl,i18n.lock.json}` | 6 | the fixture project's own config and knowledge (`fixture-site`, targets `pl` and `de`) |
| `tools/i18n/test/fixture/kb/{glossary.json,lessons.md,style/pl.md}` | 6 | a shared knowledge base for the fixture, so the e2e test does not read the kit's own `kb/` |
| `tools/i18n/test/fixture/other/memory/pl.jsonl` | 6 | a memory file outside the project, proves `remember` writes only the configured folder |
| `tools/i18n/test/fixture/docs/404.mdx` | 6 | an excluded page: never a unit |
| `tools/i18n/test/fixture/copy/{en,pl}.json` | 6 | the fixture catalog and its Polish twin |
| `tools/i18n/test/fixture/expected/*` | 6 | expected outputs of `status`, `check`, `context`, `lock`, `confirm`, `remember` and the final lock |
| `tools/i18n/README.md` | 6 | how to use the kit in a project |
| `tools/i18n/test/cli.test.mjs` | 6 | the end-to-end test on the fixture |
| `tools/i18n/test/standalone.test.mjs` | 6 | the stand-alone guard: no import outside `tools/i18n/`, no dependencies |
| `tools/i18n/skill.md` | 7 | the `/translate` procedure: the eight steps of the spec, as kit commands |
| `.claude/skills/translate/SKILL.md` | 7 | the skill entry Claude Code finds; it points to `tools/i18n/skill.md` |
| `tools/i18n/test/skill.test.mjs` | 7 | every command in `skill.md` parses; the eight steps are there |
| `site/src/lib/locales.mjs` | 8, 11 | The one list of locales (`LOCALES`, `SOURCE`, `CODES`, `TARGETS`, `BINDING_LOCALES`); two locales in Task 8, six in Task 11 |
| `site/src/copy/en.json` | 8, 11 | Everything a component says, in English; `binding.*` and the new `footer.open` in Task 11 |
| `site/src/copy/pl.json` | 8, 12 | The Polish catalog; `binding.*` and `footer.open` from the first `/translate` run |
| `site/src/copy/{de,fr,es,uk}.json` | 12 | The four new catalogs (translations) |
| `site/src/lib/copy.mjs` | 8, 11, 12 | `CATALOGS`, `copyFor`, `cssString`; `BINDING_SLUGS`, `bindingNote` (Task 11); the four new imports (Task 12) |
| `site/src/lib/summaries.mjs` | 8, 12 | `SUMMARIES`, `summariesFor`; the four new imports (Task 12) |
| `site/src/lib/site-nav.mjs` | 9 | `NAV_SLUGS`, `starlightLocales`, `sidebarItems` for `astro.config.mjs` |
| `site/src/lib/paths.mjs` | 8, 9 | `pagePath`, `slugOf`, `langOf`, `languagePaths`, `REPO` over the list; `otherLanguagePath` removed in Task 9 |
| `site/src/lib/versions.mjs` | 8 | `formatDate(date, code)` reads `date.months` and `date.pattern`; `MONTHS` removed |
| `site/src/lib/footnote-labels.mjs` | 8 | Footnote heading and back label from the catalog of the page's folder; `localeOfFile` |
| `site/src/lib/start-copy.mjs` | 9 | Keeps only `QUICKSTART_URL` and `STEP_YAML` |
| `site/scripts/checks.mjs` | 8, 9, 10 | `summaryFile`, `SUMMARY_FILES` from the list; `checkParity` removed in Task 10 |
| `site/scripts/prebuild.mjs` | 9, 10 | Step 4 calls the kit's `runCheck` in place of the page parity |
| `site/scripts/prebuild.test.mjs` | 8-12 | The site's tests: 41 before, 52, 55, 49, 52 (one red), 55 |
| `site/astro.config.mjs` | 9, 13 | Locales and sidebar from `site-nav.mjs`; the Cyrillic subset CSS |
| `site/src/components/Hero.astro` | 9 | Language from the route, words from `copyFor` |
| `site/src/components/StartBento.astro` | 9 | Language from the route; no `lang` prop |
| `site/src/components/VersionList.astro` | 9 | Language from the route; changelog bodies `lang="en"` on every other locale, with the note |
| `site/src/components/Footer.astro` | 9 | Licence lines, edit link, every other language as a plain link in list order; none on 404 |
| `site/src/components/Picks.astro` | 9 | The Comparison table's `div` with the two labels from `compare.*` |
| `site/src/components/NotFound.astro` | 9 | The six `notFound` lines of the 404 page, each with its `lang` |
| `site/src/components/PageTitle.astro` | 11 | The binding-English note below the title of License and Pricing in `de`, `fr`, `es`, `uk` |
| `site/src/styles/theme.css` | 11, 13 | `.ac-binding` styles; `--sl-font` with the Cyrillic family |
| `site/src/content/docs/404.mdx` | 9 | The 404 page (renamed from `404.md`), body `<NotFound />` |
| `site/src/content/docs/{index,versions,compare}.mdx`, `pl/` twins | 9 | No `lang` prop; `<Picks>` on Comparison |
| `site/src/content/docs/license.md` | 11 | `tools/i18n/` in the MIT list |
| `site/src/content/docs/pl/license.md` | 12 | The same, translated |
| `site/src/content/docs/{de,fr,es,uk}/*` | 12 | The 24 translated pages |
| `site/src/data/version-summaries.{de,fr,es,uk}.json` | 12 | The four new summary files (translations) |
| `site/i18n/config.json` | 10, 11 | The kit's config for the site; `targets` `["pl"]`, then five |
| `site/i18n/glossary.json` | 10, 12 | Project glossary: `keep` of the product names, the `company` term; approved proposals in Task 12 |
| `site/i18n/lessons.md` | 10, 12 | Product lessons per locale |
| `site/i18n/i18n.lock.json` | 10, 12 | The lock: Polish adopted (Task 10), the first run (Task 12) |
| `site/i18n/memory/pl.jsonl` | 10, 12 | Translation memory of the adopted Polish |
| `site/i18n/memory/{de,fr,es,uk}.jsonl` | 12 | Translation memory of the approved run |
| `site/package.json`, `site/package-lock.json` | 10, 13 | The `i18n` script, the kit's tests in `prebuild`; the Cyrillic font pin |
| `site/CREDITS.md` | 13 | The Cyrillic font's credit |
| `.github/workflows/site.yml` | 10 | `tools/i18n/**` joins the push paths |
| `tools/i18n/kb/lessons.md`, `tools/i18n/kb/glossary.json` | 12 | Language lessons and approved general terms of the first run |
| `CLAUDE.md` | 14 | Release condition over six summary files |
| `docs/operations/releases.md` | 14 | "Before the tag" with `/translate` and the commands |
| `LICENSE` | 14 | `tools/i18n/` outside the Licensed Work |
| `README.md` | 14 | `tools/i18n/` in the MIT item of "License" |

## The tasks

| Task | Deliverable | Needs |
| --- | --- | --- |
| 1 | Kit core: `LICENSE`, text and hashes, globs, config, units | - |
| 2 | The block reader and front matter, with a fixture of the site's page shapes | 1 |
| 3 | Content checks 2 to 10 | 2 |
| 4 | Lock, states, check 1, `api.mjs`, CLI `status`, `check`, `lock`, `confirm` | 3 |
| 5 | Knowledge base and translation memory, CLI `context`, `remember` | 4 |
| 6 | End-to-end test, the stand-alone guard, the kit's `README.md` | 5 |
| 7 | The `/translate` skill | 6 |
| 8 | Site: one list of locales and the copy catalogs (`en`, `pl`), the pure functions over them | - |
| 9 | Site: components and config read the catalogs and the route; `Picks`, `404.mdx`, the footer's language links | 8 |
| 10 | Site on the kit: `site/i18n/`, prebuild and workflow, the Polish adopted and locked | 6, 9 |
| 11 | The four new locales, English side: the list, Appendix A strings, the binding note, the MIT list | 7, 10 |
| 12 | The first `/translate` run (the orchestrator, with the owner) | 11 |
| 13 | The Cyrillic font (the owner picks from screenshots) | 12 |
| 14 | The documents | 12 |
| 15 | Local verification (the verifier, not an implementer) | 13, 14 |
| 16 | Merge (the orchestrator; the owner's yes) | 15 |

Tasks 1 to 7 and Tasks 8 and 9 touch different files and may run side by side. Each task ends with its own verify commands green and
one commit; Task 11 is the one exception, it ends with `i18n check` red on exactly the causes it lists, which Task 12 clears. An
implementer stops and reports, instead of improvising, when a step's expected output does not come, when a fix would touch a file
outside the task's list, or when the spec and this plan disagree beyond a name.

## Interfaces between the kit and the site

Fixed here so the two halves agree; Task 4 writes the kit side, Task 10 the site side.

- **CLI:** `node tools/i18n/cli.mjs <command> --config <path> [options]`; in the site `npm run i18n -- <command> [options]`, where
  site/package.json has `"i18n": "node ../tools/i18n/cli.mjs --config i18n/config.json"` and the CLI accepts `--config` before or after
  the command.
- **`tools/i18n/lib/api.mjs`:**
  - `export async function runCheck(configPath, options = {})` with `options = { noLock = false, unit, locale }`, returns
    `{ errors: Problem[], warnings: Problem[] }` and never throws for a translation problem (a config it cannot read throws an `Error`
    naming the file).
  - `export function formatReport({ errors, warnings })` returns the text of the spec's output, the first line
    `i18n check: <n> problems` (or `i18n check: ok`), then one indented line per problem, errors before warnings.
  - `Problem = { unit: string, locales: string[], cause: string }`; problems with the same unit and cause are merged, their locales in
    the order of the config's `targets`.
- **Site config:** `site/i18n/config.json`, `root: ".."`, the spec's example as written except `targets`, which is `["pl"]` from Task 10
  and `["pl", "de", "fr", "es", "uk"]` from Task 11. A site test keeps `targets` equal to the codes of `site/src/lib/locales.mjs` without
  `SOURCE`, in the same order.
- **Site locales:** `site/src/lib/locales.mjs` exports `LOCALES` (array of `{ code, label, lang }`, `code` `'root'` is never used: the
  English entry has `code: 'en'` and is served at the root), `SOURCE = 'en'`, `CODES` (the six codes), `TARGETS` (`CODES` without
  `SOURCE`), `BINDING_LOCALES = ['de', 'fr', 'es', 'uk']`.

---

### Task 1: Kit core: LICENSE, text and hashes, globs, config, units

**Files:**
- Create: `tools/i18n/LICENSE` (a copy of `docs/LICENSE`, MIT), `tools/i18n/lib/text.mjs`, `tools/i18n/lib/glob.mjs`,
  `tools/i18n/lib/config.mjs`, `tools/i18n/lib/units.mjs`
- Test: `tools/i18n/test/helpers.mjs`, `tools/i18n/test/text.test.mjs`, `tools/i18n/test/config.test.mjs`,
  `tools/i18n/test/units.test.mjs`
- Must not touch: anything outside `tools/i18n/`.

**Interfaces:**
- Consumes: nothing (first task).
- Produces, for Tasks 2 to 7:
  - `lib/text.mjs`: `BOM` (the character U+FEFF, built with `String.fromCharCode`), `normalise(text) -> string` (drops one
    leading BOM, CRLF and CR become LF), `sha256(text) -> hex`, `gitBlob(text) -> hex` (SHA-1 of `blob <length>\0<bytes>` of
    the normalised UTF-8 bytes), `readText(file) -> string` (normalised), `writeText(file, text)` (creates folders, writes the
    normalised text, UTF-8 without BOM).
  - `lib/glob.mjs`: `globToRegExp(glob) -> RegExp`, `matchGlob(glob, path) -> boolean` (`*` inside one folder, `**` across
    folders, `**/` also matches no folder; every other character is literal).
  - `lib/config.mjs`: `loadConfig(configPath) -> Config` (relative paths resolve against `process.cwd()`), `abs(config, rel)`,
    `targetOf(set, locale)`, `LOCALE`. `Config = { file, project, root, source, targets, kb, lock, glossary, lessons, style,
    memory, memoryFrom, ownerLocales, models, sets }`: `file`, `root` and every path absolute (`null` when the key is absent,
    `memoryFrom` an array); `Set = { name, kind, source, target, include, exclude, frontMatter, props, linkBase, maxLength }`
    with defaults `['**/*']`, `[]`, `[]`, `{}`, `null`, `null`; `source` and `target` stay root-relative strings.
  - `lib/units.mjs`: `escapeKey`, `unescapeKey`, `kindOf(value)`, `walkCatalog(value) -> [{ pointer, value }]`,
    `nonStringCause(pointer, value)`, `getPointer(value, pointer) -> { found, value }`, `listDocumentFiles(config, set)`,
    `listTargetFiles(config, set, locale)`, `createFileCache() -> { text(file), json(file) }`,
    `listUnits(config, cache) -> { units: Unit[], problems: RawProblem[] }`, `englishFile(config, unit)`,
    `translationFile(config, unit, locale)`, `englishText(config, cache, unit)`, `translationText(config, cache, unit, locale)`,
    `rootRel(config, file)`. `Unit = { id, set, key }` (`pages:pricing.mdx` with key `pricing.mdx`; `copy:/start/headline` with
    key `/start/headline`). `RawProblem = { level: 'error' | 'warning', unit, locale, cause }` (one locale; Task 4 merges them).
  - `test/helpers.mjs`: `KIT`, `CLI`, `FIXTURE`, `writeFile`, `makeProject`, `removeProject`, `runCli`, `gitInit`, `listFiles`,
    `copyFixture`, `snapshot`, `lines`, `readExpected`, `SMALL_CONFIG`, `SMALL`, `smallProject`. Every path comes from
    `import.meta.url`, never from the cwd, so the site can run the kit tests from `site/` (`node --test ../tools/i18n/test/*.test.mjs`).

Stop and report, instead of improvising, when: an expected output below does not come; `git hash-object` disagrees with
`gitBlob` (Review Focus 1: that is a finding, not a test to loosen); a fix would touch a file outside the list.

- [ ] **Step 1: Copy the licence and write the test helpers, `tools/i18n/test/helpers.mjs`**

```bash
mkdir -p tools/i18n/lib tools/i18n/test
cp docs/LICENSE tools/i18n/LICENSE
head -1 tools/i18n/LICENSE
```

Expected: `MIT License`.

```js
// Test helpers of the i18n kit: temporary projects, the command line, the fixture. Every path comes from this file's URL,
// never from the cwd, so the tests run the same from the repository root and from site/.
import { mkdtempSync, mkdirSync, writeFileSync, rmSync, readdirSync, readFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
import { spawnSync, execFileSync } from 'node:child_process';
import { normalise } from '../lib/text.mjs';

export const KIT = fileURLToPath(new URL('..', import.meta.url));
export const CLI = join(KIT, 'cli.mjs');
export const FIXTURE = join(KIT, 'test', 'fixture');

// Writes one file under root; an object or array is written as JSON with two-space indentation and a final newline.
export function writeFile(root, rel, content) {
  const file = join(root, rel);
  mkdirSync(dirname(file), { recursive: true });
  const text = typeof content === 'string' ? content : JSON.stringify(content, null, 2) + '\n';
  writeFileSync(file, text, 'utf8');
  return file;
}

export function makeProject(files) {
  const root = mkdtempSync(join(tmpdir(), 'i18n-'));
  for (const [rel, content] of Object.entries(files)) writeFile(root, rel, content);
  return root;
}

export function removeProject(root) {
  rmSync(root, { recursive: true, force: true });
}

// Runs the kit's CLI with the running Node; output is normalised to LF.
export function runCli(args, cwd = KIT) {
  const result = spawnSync(process.execPath, [CLI, ...args], { cwd, encoding: 'utf8' });
  return { code: result.status, out: normalise(result.stdout), err: normalise(result.stderr) };
}

// A git repository that only holds the files in its index: enough for `git cat-file blob`, no commit, no identity needed.
export function gitInit(root) {
  execFileSync('git', ['init', '-q'], { cwd: root, stdio: 'pipe' });
  execFileSync('git', ['-c', 'core.autocrlf=false', 'add', '-A'], { cwd: root, stdio: 'pipe' });
}

// Every file under dir, as sorted paths with forward slashes.
export function listFiles(dir, prefix = '') {
  const out = [];
  for (const entry of readdirSync(dir, { withFileTypes: true })) {
    const rel = prefix + entry.name;
    if (entry.isDirectory()) out.push(...listFiles(join(dir, entry.name), rel + '/'));
    else if (entry.isFile()) out.push(rel);
  }
  return out.sort();
}

// A copy of test/fixture/ with LF line endings, without expected/.
export function copyFixture() {
  const root = mkdtempSync(join(tmpdir(), 'i18n-fixture-'));
  for (const rel of listFiles(FIXTURE)) {
    if (rel.startsWith('expected/')) continue;
    writeFile(root, rel, normalise(readFileSync(join(FIXTURE, rel), 'utf8')));
  }
  return root;
}

export function snapshot(root) {
  return Object.fromEntries(listFiles(root).map((rel) => [rel, readFileSync(join(root, rel), 'utf8')]));
}

export function lines(...rows) {
  return rows.join('\n') + '\n';
}

export function readExpected(name) {
  return normalise(readFileSync(join(FIXTURE, 'expected', name), 'utf8'));
}

// A small project: one page and one catalog string, in Polish and in the pseudo-locale xx (an identity copy of the English).
export const SMALL_CONFIG = {
  project: 'small',
  root: '..',
  source: 'en',
  targets: ['pl', 'xx'],
  lock: 'i18n/i18n.lock.json',
  glossary: 'i18n/glossary.json',
  memory: 'i18n/memory',
  sets: [
    {
      name: 'pages',
      kind: 'document',
      source: 'docs',
      target: 'docs/{locale}',
      include: ['**/*.md'],
      frontMatter: ['title'],
      props: { Card: ['title'] },
      linkBase: '/Auth-Core/',
    },
    { name: 'copy', kind: 'catalog', source: 'copy/en.json', target: 'copy/{locale}.json', maxLength: 60 },
  ],
};

const PRICE_EN = lines('---', 'title: Pricing', '---', '', 'EUR 490 a year per product, for any number of users.');
const PRICE_PL = lines('---', 'title: Cennik', '---', '', '490 EUR rocznie za produkt, dla dowolnej liczby użytkowników.');

export const SMALL = {
  'i18n/config.json': SMALL_CONFIG,
  'i18n/glossary.json': { keep: ['Auth-Core', 'Docker'], terms: [] },
  'docs/price.md': PRICE_EN,
  'docs/pl/price.md': PRICE_PL,
  'docs/xx/price.md': PRICE_EN,
  'copy/en.json': { fitButton: 'Check if it fits' },
  'copy/pl.json': { fitButton: 'Sprawdź, czy pasuje' },
  'copy/xx.json': { fitButton: 'Check if it fits' },
};

// SMALL with overrides; an override of null removes the file.
export function smallProject(overrides = {}) {
  const files = { ...SMALL, ...overrides };
  for (const [rel, content] of Object.entries(files)) if (content === null) delete files[rel];
  return makeProject(files);
}
```

- [ ] **Step 2: Write the failing tests, `tools/i18n/test/text.test.mjs`**

```js
// Tests of text normalisation and the hashes (spec 0019, "Hashes and the lock"; Review Focus 1).
import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { BOM, normalise, sha256, gitBlob, readText, writeText } from '../lib/text.mjs';
import { KIT, makeProject, removeProject } from './helpers.mjs';

test('hashes: CRLF, CR and a byte-order mark give the hashes of the LF text', () => {
  const lf = 'Production use.\nSecurity fixes.\n';
  for (const variant of ['Production use.\r\nSecurity fixes.\r\n', 'Production use.\rSecurity fixes.\r', BOM + 'Production use.\r\nSecurity fixes.\n']) {
    assert.equal(normalise(variant), lf);
    assert.equal(sha256(variant), sha256(lf));
    assert.equal(gitBlob(variant), gitBlob(lf));
  }
  // only a leading byte-order mark is dropped
  assert.equal(normalise('a' + BOM + 'b'), 'a' + BOM + 'b');
  assert.equal(BOM.codePointAt(0), 0xfeff);
});

test('hashes: known vectors of sha256 and the git blob', () => {
  assert.equal(sha256('hello\n'), '5891b5b522d5df086d0ff0b110fbd9d21bb4fc7163af34d08286a2e846f6be03');
  assert.equal(gitBlob('hello\n'), 'ce013625030ba8dba906f756967f9e9ca394464a');
  assert.equal(sha256(''), 'e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855');
  assert.equal(gitBlob(''), 'e69de29bb2d1d6434b8b29ae775ad8c2e48c5391');
  assert.equal(gitBlob('hello\r\n'), 'ce013625030ba8dba906f756967f9e9ca394464a');
});

test('hashes: the blob equals git hash-object of a CRLF and an LF working file', () => {
  const root = makeProject({
    'crlf.md': '- Użycie produkcyjne.\r\n- Poprawki bezpieczeństwa.\r\n',
    'lf.md': '- Użycie produkcyjne.\n- Poprawki bezpieczeństwa.\n',
  });
  try {
    const blobs = [];
    for (const name of ['crlf.md', 'lf.md']) {
      // core.autocrlf=true is how this machine commits: git stores the LF text of a CRLF working file
      const git = execFileSync('git', ['-c', 'core.autocrlf=true', 'hash-object', name], { cwd: root, encoding: 'utf8' }).trim();
      assert.equal(gitBlob(readFileSync(join(root, name), 'utf8')), git, name);
      blobs.push(git);
    }
    assert.equal(blobs[0], blobs[1]);
  } finally {
    removeProject(root);
  }
});

test('hashes: the blob of a kit file equals git hash-object in this checkout', () => {
  const file = join(KIT, 'LICENSE');
  // safe.directory=*: the Linux test container mounts this checkout, owned by another user, and git refuses it otherwise.
  // core.autocrlf=true: the Windows checkout holds CRLF; git hashes the LF text it commits.
  const git = execFileSync('git', ['-c', 'safe.directory=*', '-c', 'core.autocrlf=true', 'hash-object', file], {
    cwd: KIT,
    encoding: 'utf8',
  }).trim();
  assert.equal(gitBlob(readFileSync(file, 'utf8')), git);
});

test('writeText: creates folders and writes LF without a byte-order mark', () => {
  const root = makeProject({});
  try {
    const file = join(root, 'a', 'b', 'c.md');
    writeText(file, BOM + 'one\r\ntwo\r\n');
    assert.equal(readFileSync(file, 'utf8'), 'one\ntwo\n');
    assert.equal(readText(file), 'one\ntwo\n');
  } finally {
    removeProject(root);
  }
});
```

- [ ] **Step 3: Write the failing tests, `tools/i18n/test/config.test.mjs`**

```js
// Tests of globs and the config (spec 0019, "Config").
import test from 'node:test';
import assert from 'node:assert/strict';
import { join, relative } from 'node:path';
import { matchGlob } from '../lib/glob.mjs';
import { loadConfig, abs, targetOf } from '../lib/config.mjs';
import { SMALL_CONFIG, makeProject, removeProject } from './helpers.mjs';

const [PAGES, COPY] = SMALL_CONFIG.sets;

test('glob: * stays inside a folder, ** crosses folders', () => {
  assert.equal(matchGlob('*.md', 'a.md'), true);
  assert.equal(matchGlob('*.md', 'guide/a.md'), false);
  assert.equal(matchGlob('**/*.md', 'a.md'), true);
  assert.equal(matchGlob('**/*.md', 'guide/deep/a.md'), true);
  assert.equal(matchGlob('**/*.md', 'a.mdx'), false);
  assert.equal(matchGlob('guide/**', 'guide/a/b.md'), true);
  assert.equal(matchGlob('404.mdx', '404.mdx'), true);
  assert.equal(matchGlob('404.mdx', 'guide/404.mdx'), false);
  assert.equal(matchGlob('a.b', 'aXb'), false);
});

test('config: resolves root from the config folder and every path from root', () => {
  const root = makeProject({
    'site/i18n/config.json': {
      ...SMALL_CONFIG,
      kb: '../tools/i18n/kb',
      memoryFrom: ['../other/memory'],
      ownerLocales: ['pl'],
      models: { translator: 'sonnet' },
    },
  });
  try {
    const site = join(root, 'site');
    const file = join(site, 'i18n', 'config.json');
    for (const path of [file, relative(process.cwd(), file)]) {
      const config = loadConfig(path);
      assert.equal(config.file, file);
      assert.equal(config.root, site);
      assert.equal(config.lock, join(site, 'i18n', 'i18n.lock.json'));
      assert.equal(config.glossary, join(site, 'i18n', 'glossary.json'));
      assert.equal(config.memory, join(site, 'i18n', 'memory'));
      assert.equal(config.kb, join(root, 'tools', 'i18n', 'kb'));
      assert.deepEqual(config.memoryFrom, [join(root, 'other', 'memory')]);
      assert.equal(config.lessons, null);
      assert.equal(config.style, null);
      assert.deepEqual(config.targets, ['pl', 'xx']);
      assert.deepEqual(config.ownerLocales, ['pl']);
      assert.deepEqual(config.models, { translator: 'sonnet' });
    }
    const config = loadConfig(file);
    assert.deepEqual(config.sets[0], {
      name: 'pages', kind: 'document', source: 'docs', target: 'docs/{locale}', include: ['**/*.md'], exclude: [],
      frontMatter: ['title'], props: { Card: ['title'] }, linkBase: '/Auth-Core/', maxLength: null,
    });
    assert.deepEqual(config.sets[1], {
      name: 'copy', kind: 'catalog', source: 'copy/en.json', target: 'copy/{locale}.json', include: ['**/*'], exclude: [],
      frontMatter: [], props: {}, linkBase: null, maxLength: 60,
    });
    assert.equal(abs(config, 'docs'), join(site, 'docs'));
    assert.equal(targetOf(config.sets[0], 'pl'), 'docs/pl');
    assert.equal(targetOf(config.sets[1], 'xx'), 'copy/xx.json');
  } finally {
    removeProject(root);
  }
});

test('config: refuses unknown keys, bad locales, bad sets, naming the file', () => {
  const cases = [
    [{ extra: 1 }, 'unknown key "extra"'],
    [{ root: undefined }, 'the key "root" is required'],
    [{ project: '' }, '"project" must be a non-empty string'],
    [{ targets: ['pl', 'pl'] }, '"targets" lists a locale twice'],
    [{ targets: ['pl', 'en'] }, 'the source "en" cannot be a target'],
    [{ targets: ['Polish'] }, '"Polish" is not a locale code'],
    [{ ownerLocales: ['de'] }, '"ownerLocales" names "de", which is not a target'],
    [{ models: { writer: 'sonnet' } }, 'unknown model role "writer"'],
    [{ sets: [{ ...PAGES, kind: 'page' }] }, 'set "pages": "kind" must be "document" or "catalog"'],
    [{ sets: [{ ...PAGES, target: 'docs/pl' }] }, 'set "pages": "target" must contain {locale}'],
    [{ sets: [{ ...PAGES, linkBase: '/Auth-Core' }] }, 'set "pages": "linkBase" must start and end with "/"'],
    [{ sets: [{ ...COPY, maxLength: 0 }] }, 'set "copy": "maxLength" must be a positive whole number'],
    [{ sets: [{ ...COPY, frontMatter: ['title'] }] }, 'set "copy": unknown key "frontMatter"'],
    [{ sets: [PAGES, PAGES] }, 'the set name "pages" is used twice'],
  ];
  for (const [change, message] of cases) {
    const root = makeProject({ 'i18n/config.json': { ...SMALL_CONFIG, ...change } });
    const file = join(root, 'i18n', 'config.json');
    try {
      assert.throws(() => loadConfig(file), { message: `${file}: ${message}` });
    } finally {
      removeProject(root);
    }
  }
  const root = makeProject({ 'i18n/config.json': [1, 2] });
  const file = join(root, 'i18n', 'config.json');
  try {
    assert.throws(() => loadConfig(file), { message: `${file}: the config must be a JSON object` });
  } finally {
    removeProject(root);
  }
});

test('config: a file it cannot read or parse throws an Error naming the file', () => {
  const root = makeProject({ 'i18n/bad.json': '{ "project": ' });
  try {
    const missing = join(root, 'i18n', 'none.json');
    assert.throws(() => loadConfig(missing), { message: `${missing}: cannot read the config (ENOENT)` });
    const bad = join(root, 'i18n', 'bad.json');
    assert.throws(
      () => loadConfig(bad),
      (error) => error instanceof Error && error.message.startsWith(`${bad}: the config is not JSON (`),
    );
  } finally {
    removeProject(root);
  }
});
```

- [ ] **Step 4: Write the failing tests, `tools/i18n/test/units.test.mjs`**

```js
// Tests of units: document files, catalog leaves by JSON Pointer, the files and texts of a unit (spec 0019, "Units").
import test from 'node:test';
import assert from 'node:assert/strict';
import { join } from 'node:path';
import { loadConfig } from '../lib/config.mjs';
import {
  listDocumentFiles, listTargetFiles, listUnits, createFileCache, escapeKey, unescapeKey, getPointer,
  englishFile, translationFile, englishText, translationText,
} from '../lib/units.mjs';
import { SMALL_CONFIG, SMALL, makeProject, removeProject, smallProject } from './helpers.mjs';

const [PAGES, COPY] = SMALL_CONFIG.sets;

test('units: document files skip locale folders and follow include and exclude', () => {
  const root = makeProject({
    'i18n/config.json': { ...SMALL_CONFIG, sets: [{ ...PAGES, include: ['**/*.md', '**/*.mdx'], exclude: ['draft/**'] }] },
    'docs/index.mdx': 'x\n',
    'docs/guide/start.md': 'x\n',
    'docs/guide/404.mdx': 'x\n',
    'docs/guide/notes.txt': 'x\n',
    'docs/guide/pl/start.md': 'x\n',
    'docs/draft/new.md': 'x\n',
    'docs/pl/index.mdx': 'x\n',
    'docs/pl/only-polish.md': 'x\n',
  });
  try {
    const config = loadConfig(join(root, 'i18n', 'config.json'));
    assert.deepEqual(listDocumentFiles(config, config.sets[0]), ['guide/404.mdx', 'guide/start.md', 'index.mdx']);
    assert.deepEqual(listTargetFiles(config, config.sets[0], 'pl'), ['index.mdx', 'only-polish.md']);
    assert.deepEqual(listTargetFiles(config, config.sets[0], 'xx'), []);
  } finally {
    removeProject(root);
  }
});

test('units: catalog leaves by JSON Pointer, escaped keys, non-string leaves are problems', () => {
  const root = makeProject({
    'i18n/config.json': { ...SMALL_CONFIG, sets: [COPY] },
    'copy/en.json': {
      start: { headline: 'Sign-in for products used by many companies.', benefits: [{ title: 'Out of your API path.' }] },
      'a/b': 'slash',
      'm~n': 'tilde',
      '0.4.0': 'version',
      count: 3,
      flag: true,
      none: null,
    },
  });
  try {
    const config = loadConfig(join(root, 'i18n', 'config.json'));
    const { units, problems } = listUnits(config, createFileCache());
    assert.deepEqual(units.map((unit) => unit.id), [
      'copy:/start/headline', 'copy:/start/benefits/0/title', 'copy:/a~1b', 'copy:/m~0n', 'copy:/0.4.0',
    ]);
    assert.deepEqual(problems, [
      { level: 'error', unit: 'copy:/count', locale: 'en', cause: 'catalog, the value at /count is a number, only strings are allowed' },
      { level: 'error', unit: 'copy:/flag', locale: 'en', cause: 'catalog, the value at /flag is a boolean, only strings are allowed' },
      { level: 'error', unit: 'copy:/none', locale: 'en', cause: 'catalog, the value at /none is null, only strings are allowed' },
    ]);
    assert.equal(escapeKey('a/b~c'), 'a~1b~0c');
    assert.equal(unescapeKey('a~1b~0c'), 'a/b~c');
    assert.equal(unescapeKey('~01'), '~1');
    const doc = { 'a/b': ['x', 'y'] };
    assert.deepEqual(getPointer(doc, '/a~1b/1'), { found: true, value: 'y' });
    assert.deepEqual(getPointer(doc, '/a~1b/2'), { found: false });
    assert.deepEqual(getPointer(doc, '/a~1b/01'), { found: false });
    assert.deepEqual(getPointer({}, '/toString'), { found: false });
    assert.deepEqual(getPointer(doc, ''), { found: true, value: doc });
  } finally {
    removeProject(root);
  }
});

test('units: translation texts and files, missing ones are null', () => {
  const root = smallProject({ 'docs/xx/price.md': null, 'copy/xx.json': {} });
  try {
    const config = loadConfig(join(root, 'i18n', 'config.json'));
    const cache = createFileCache();
    const { units, problems } = listUnits(config, cache);
    assert.deepEqual(problems, []);
    assert.deepEqual(units.map((unit) => unit.id), ['pages:price.md', 'copy:/fitButton']);
    const [page, button] = units;
    assert.equal(page.key, 'price.md');
    assert.equal(button.key, '/fitButton');
    assert.equal(englishFile(config, page), join(root, 'docs', 'price.md'));
    assert.equal(translationFile(config, page, 'pl'), join(root, 'docs', 'pl', 'price.md'));
    assert.equal(englishFile(config, button), join(root, 'copy', 'en.json'));
    assert.equal(translationFile(config, button, 'pl'), join(root, 'copy', 'pl.json'));
    assert.equal(englishText(config, cache, page), SMALL['docs/price.md']);
    assert.equal(translationText(config, cache, page, 'pl'), SMALL['docs/pl/price.md']);
    assert.equal(translationText(config, cache, page, 'xx'), null);
    assert.equal(englishText(config, cache, button), 'Check if it fits');
    assert.equal(translationText(config, cache, button, 'pl'), 'Sprawdź, czy pasuje');
    assert.equal(translationText(config, cache, button, 'xx'), null);
    assert.equal(translationText(config, cache, button, 'de'), null);
  } finally {
    removeProject(root);
  }
});

test('units: a missing source folder or catalog throws naming the config', () => {
  const cases = [
    [{ 'docs/price.md': null, 'docs/pl/price.md': null, 'docs/xx/price.md': null }, 'set "pages": the source folder docs does not exist'],
    [{ 'copy/en.json': null }, 'set "copy": the catalog copy/en.json does not exist'],
    [{ 'copy/en.json': '"just text"\n' }, 'set "copy": the catalog copy/en.json must be an object or an array'],
  ];
  for (const [overrides, message] of cases) {
    const root = smallProject(overrides);
    const file = join(root, 'i18n', 'config.json');
    try {
      const config = loadConfig(file);
      assert.throws(() => listUnits(config, createFileCache()), { message: `${file}: ${message}` });
    } finally {
      removeProject(root);
    }
  }
  const root = smallProject({ 'copy/en.json': '{ "fitButton": ' });
  const file = join(root, 'i18n', 'config.json');
  try {
    assert.throws(
      () => listUnits(loadConfig(file), createFileCache()),
      (error) => error.message.startsWith(`${file}: set "copy": the catalog copy/en.json is not JSON (`),
    );
  } finally {
    removeProject(root);
  }
});
```

- [ ] **Step 5: Run the tests to see them fail**

```bash
node --test tools/i18n/test/*.test.mjs
```

Expected: FAIL. Each of the three test files fails to load with `ERR_MODULE_NOT_FOUND` (`tools/i18n/lib/text.mjs` and the other
modules do not exist yet); the summary ends with `ℹ fail 3`.

- [ ] **Step 6: Implement `tools/i18n/lib/text.mjs`**

```js
// Text normalisation and the two hashes of spec 0019 ("Hashes and the lock"): a leading BOM is dropped, CRLF and CR become LF;
// sha256 is the hex SHA-256 of the UTF-8 bytes; blob is the git blob id of the same bytes, computed without calling git.
import { createHash } from 'node:crypto';
import { readFileSync, writeFileSync, mkdirSync } from 'node:fs';
import { dirname } from 'node:path';

export const BOM = String.fromCharCode(0xfeff);

export function normalise(text) {
  const withoutBom = text.startsWith(BOM) ? text.slice(1) : text;
  return withoutBom.replace(/\r\n?/g, '\n');
}

export function sha256(text) {
  return createHash('sha256').update(normalise(text), 'utf8').digest('hex');
}

export function gitBlob(text) {
  const bytes = Buffer.from(normalise(text), 'utf8');
  return createHash('sha1').update('blob ' + bytes.length + '\0').update(bytes).digest('hex');
}

export function readText(file) {
  return normalise(readFileSync(file, 'utf8'));
}

export function writeText(file, text) {
  mkdirSync(dirname(file), { recursive: true });
  writeFileSync(file, normalise(text), 'utf8');
}
```

- [ ] **Step 7: Implement `tools/i18n/lib/glob.mjs`**

```js
// Globs of spec 0019 ("Config"): `*` and `**` only. `*` stays inside one folder, `**` crosses folders, `**/` also matches no
// folder at all; every other character is literal.
export function globToRegExp(glob) {
  let out = '';
  for (let i = 0; i < glob.length; i++) {
    const c = glob[i];
    if (c === '*' && glob[i + 1] === '*') {
      if (glob[i + 2] === '/') {
        out += '(?:[^/]+/)*';
        i += 2;
      } else {
        out += '.*';
        i += 1;
      }
    } else if (c === '*') {
      out += '[^/]*';
    } else {
      out += c.replace(/[.+?^${}()|[\]\\]/g, '\\$&');
    }
  }
  return new RegExp('^' + out + '$');
}

export function matchGlob(glob, path) {
  return globToRegExp(glob).test(path);
}
```

- [ ] **Step 8: Implement `tools/i18n/lib/config.mjs`**

```js
// The config of a project (spec 0019, "Config"): read, validated strictly, every path made absolute. `root` is relative to the
// config file's folder; every other path is relative to `root`. A relative config path resolves against process.cwd().
import { readFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { normalise } from './text.mjs';

const TOP_KEYS = ['project', 'root', 'source', 'targets', 'kb', 'lock', 'glossary', 'lessons', 'style', 'memory', 'memoryFrom',
  'ownerLocales', 'models', 'sets'];
const REQUIRED_KEYS = ['project', 'root', 'source', 'targets', 'lock', 'sets'];
const TEXT_KEYS = ['project', 'root', 'source', 'lock', 'kb', 'glossary', 'lessons', 'style', 'memory'];
const DOCUMENT_KEYS = ['name', 'kind', 'source', 'target', 'include', 'exclude', 'frontMatter', 'props', 'linkBase'];
const CATALOG_KEYS = ['name', 'kind', 'source', 'target', 'maxLength'];
const MODEL_ROLES = ['translator', 'reviewer'];
const SET_NAME = /^[A-Za-z0-9_-]+$/;
export const LOCALE = /^[a-z]{2,3}(-[A-Za-z0-9]{2,8})*$/;

export function loadConfig(configPath) {
  const file = resolve(configPath);
  let text;
  try {
    text = readFileSync(file, 'utf8');
  } catch (error) {
    throw new Error(`${file}: cannot read the config (${error.code})`);
  }
  let raw;
  try {
    raw = JSON.parse(normalise(text));
  } catch (error) {
    throw new Error(`${file}: the config is not JSON (${error.message})`);
  }
  let sets;
  try {
    sets = validate(raw);
  } catch (error) {
    throw new Error(`${file}: ${error.message}`);
  }
  const root = resolve(dirname(file), raw.root);
  const at = (rel) => (rel === undefined ? null : resolve(root, rel));
  return {
    file,
    project: raw.project,
    root,
    source: raw.source,
    targets: [...raw.targets],
    kb: at(raw.kb),
    lock: at(raw.lock),
    glossary: at(raw.glossary),
    lessons: at(raw.lessons),
    style: at(raw.style),
    memory: at(raw.memory),
    memoryFrom: (raw.memoryFrom ?? []).map(at),
    ownerLocales: [...(raw.ownerLocales ?? [])],
    models: { ...(raw.models ?? {}) },
    sets,
  };
}

export function abs(config, rel) {
  return resolve(config.root, rel);
}

export function targetOf(set, locale) {
  return set.target.replaceAll('{locale}', locale);
}

function isObject(value) {
  return value !== null && typeof value === 'object' && !Array.isArray(value);
}

function isText(value) {
  return typeof value === 'string' && value.length > 0;
}

function isTextList(value) {
  return Array.isArray(value) && value.every(isText);
}

function validate(raw) {
  if (!isObject(raw)) throw new Error('the config must be a JSON object');
  for (const key of Object.keys(raw)) if (!TOP_KEYS.includes(key)) throw new Error(`unknown key "${key}"`);
  for (const key of REQUIRED_KEYS) if (!(key in raw)) throw new Error(`the key "${key}" is required`);
  for (const key of TEXT_KEYS) if (key in raw && !isText(raw[key])) throw new Error(`"${key}" must be a non-empty string`);
  if (!LOCALE.test(raw.source)) throw new Error(`"${raw.source}" is not a locale code`);
  if (!isTextList(raw.targets) || raw.targets.length === 0) throw new Error('"targets" must be a non-empty list of locale codes');
  for (const locale of raw.targets) if (!LOCALE.test(locale)) throw new Error(`"${locale}" is not a locale code`);
  if (new Set(raw.targets).size !== raw.targets.length) throw new Error('"targets" lists a locale twice');
  if (raw.targets.includes(raw.source)) throw new Error(`the source "${raw.source}" cannot be a target`);
  if ('memoryFrom' in raw && !isTextList(raw.memoryFrom)) throw new Error('"memoryFrom" must be a list of non-empty strings');
  if ('ownerLocales' in raw) {
    if (!isTextList(raw.ownerLocales)) throw new Error('"ownerLocales" must be a list of locale codes');
    for (const locale of raw.ownerLocales) {
      if (!raw.targets.includes(locale)) throw new Error(`"ownerLocales" names "${locale}", which is not a target`);
    }
  }
  if ('models' in raw) {
    if (!isObject(raw.models)) throw new Error('"models" must be a JSON object');
    for (const [role, model] of Object.entries(raw.models)) {
      if (!MODEL_ROLES.includes(role)) throw new Error(`unknown model role "${role}"`);
      if (!isText(model)) throw new Error(`"models.${role}" must be a non-empty string`);
    }
  }
  if (!Array.isArray(raw.sets) || raw.sets.length === 0) throw new Error('"sets" must be a non-empty list');
  const names = new Set();
  return raw.sets.map((set) => validateSet(set, names));
}

function validateSet(set, names) {
  if (!isObject(set)) throw new Error('every set must be a JSON object');
  if (!isText(set.name) || !SET_NAME.test(set.name)) {
    throw new Error(`the set name ${JSON.stringify(set.name)} may hold only letters, digits, "-" and "_"`);
  }
  if (names.has(set.name)) throw new Error(`the set name "${set.name}" is used twice`);
  names.add(set.name);
  const where = `set "${set.name}": `;
  if (set.kind !== 'document' && set.kind !== 'catalog') throw new Error(`${where}"kind" must be "document" or "catalog"`);
  const allowed = set.kind === 'document' ? DOCUMENT_KEYS : CATALOG_KEYS;
  for (const key of Object.keys(set)) if (!allowed.includes(key)) throw new Error(`${where}unknown key "${key}"`);
  for (const key of ['source', 'target']) if (!isText(set[key])) throw new Error(`${where}"${key}" must be a non-empty string`);
  if (!set.target.includes('{locale}')) throw new Error(`${where}"target" must contain {locale}`);
  const out = {
    name: set.name,
    kind: set.kind,
    source: set.source,
    target: set.target,
    include: ['**/*'],
    exclude: [],
    frontMatter: [],
    props: {},
    linkBase: null,
    maxLength: null,
  };
  if (set.kind === 'document') {
    for (const key of ['include', 'exclude', 'frontMatter']) {
      if (!(key in set)) continue;
      if (!isTextList(set[key])) throw new Error(`${where}"${key}" must be a list of non-empty strings`);
      out[key] = [...set[key]];
    }
    if ('props' in set) {
      if (!isObject(set.props) || !Object.values(set.props).every(isTextList)) {
        throw new Error(`${where}"props" must map tag names to lists of prop names`);
      }
      out.props = Object.fromEntries(Object.entries(set.props).map(([tag, props]) => [tag, [...props]]));
    }
    if ('linkBase' in set) {
      if (!isText(set.linkBase) || !set.linkBase.startsWith('/') || !set.linkBase.endsWith('/')) {
        throw new Error(`${where}"linkBase" must start and end with "/"`);
      }
      out.linkBase = set.linkBase;
    }
  } else if ('maxLength' in set) {
    if (!Number.isInteger(set.maxLength) || set.maxLength < 1) throw new Error(`${where}"maxLength" must be a positive whole number`);
    out.maxLength = set.maxLength;
  }
  return out;
}
```

- [ ] **Step 9: Implement `tools/i18n/lib/units.mjs`**

```js
// Units of spec 0019 ("Units"): a document unit is one file of a document set; a catalog unit is one string leaf of a catalog,
// by its JSON Pointer (RFC 6901). Non-string leaves of the English catalog are problems, never units.
import { existsSync, statSync, readdirSync } from 'node:fs';
import { join, relative, sep } from 'node:path';
import { matchGlob } from './glob.mjs';
import { readText } from './text.mjs';
import { abs, targetOf } from './config.mjs';

export function escapeKey(key) {
  return String(key).replaceAll('~', '~0').replaceAll('/', '~1');
}

export function unescapeKey(token) {
  return token.replaceAll('~1', '/').replaceAll('~0', '~');
}

export function kindOf(value) {
  if (value === null) return 'null';
  if (Array.isArray(value)) return 'an array';
  if (typeof value === 'object') return 'an object';
  return 'a ' + typeof value;
}

export function walkCatalog(value, pointer = '', out = []) {
  if (Array.isArray(value)) {
    value.forEach((item, index) => walkCatalog(item, pointer + '/' + index, out));
  } else if (value !== null && typeof value === 'object') {
    for (const key of Object.keys(value)) walkCatalog(value[key], pointer + '/' + escapeKey(key), out);
  } else {
    out.push({ pointer, value });
  }
  return out;
}

export function nonStringCause(pointer, value) {
  return `catalog, the value at ${pointer} is ${kindOf(value)}, only strings are allowed`;
}

export function getPointer(value, pointer) {
  if (pointer === '') return { found: true, value };
  let current = value;
  for (const token of pointer.slice(1).split('/').map(unescapeKey)) {
    if (Array.isArray(current)) {
      if (!/^(0|[1-9]\d*)$/.test(token) || Number(token) >= current.length) return { found: false };
      current = current[Number(token)];
    } else if (current !== null && typeof current === 'object') {
      if (!Object.hasOwn(current, token)) return { found: false };
      current = current[token];
    } else {
      return { found: false };
    }
  }
  return { found: true, value: current };
}

function walkFiles(dir, prefix, skipFolders) {
  const out = [];
  for (const entry of readdirSync(dir, { withFileTypes: true })) {
    const rel = prefix + entry.name;
    if (entry.isDirectory()) {
      if (!skipFolders.has(entry.name)) out.push(...walkFiles(join(dir, entry.name), rel + '/', skipFolders));
    } else if (entry.isFile()) {
      out.push(rel);
    }
  }
  return out;
}

function selected(set, rel) {
  return set.include.some((glob) => matchGlob(glob, rel)) && !set.exclude.some((glob) => matchGlob(glob, rel));
}

// The English files of a document set, relative to its source folder; folders named like a target locale are skipped.
export function listDocumentFiles(config, set) {
  const base = abs(config, set.source);
  if (!existsSync(base) || !statSync(base).isDirectory()) {
    throw new Error(`${config.file}: set "${set.name}": the source folder ${set.source} does not exist`);
  }
  return walkFiles(base, '', new Set(config.targets)).filter((rel) => selected(set, rel)).sort();
}

// The files of a document set in one target locale, relative to the locale's folder; [] when the folder does not exist.
export function listTargetFiles(config, set, locale) {
  const base = abs(config, targetOf(set, locale));
  if (!existsSync(base) || !statSync(base).isDirectory()) return [];
  return walkFiles(base, '', new Set(config.targets)).filter((rel) => selected(set, rel)).sort();
}

// Reads each file once. text(file) is the normalised text or null; json(file) is { ok: true, value },
// { ok: false, missing: true } or { ok: false, missing: false, message }.
export function createFileCache() {
  const texts = new Map();
  const jsons = new Map();
  function text(file) {
    if (!texts.has(file)) texts.set(file, existsSync(file) ? readText(file) : null);
    return texts.get(file);
  }
  function json(file) {
    if (!jsons.has(file)) {
      const content = text(file);
      let result;
      if (content === null) {
        result = { ok: false, missing: true };
      } else {
        try {
          result = { ok: true, value: JSON.parse(content) };
        } catch (error) {
          result = { ok: false, missing: false, message: error.message };
        }
      }
      jsons.set(file, result);
    }
    return jsons.get(file);
  }
  return { text, json };
}

export function listUnits(config, cache) {
  const units = [];
  const problems = [];
  for (const set of config.sets) {
    if (set.kind === 'document') {
      for (const rel of listDocumentFiles(config, set)) units.push({ id: `${set.name}:${rel}`, set, key: rel });
      continue;
    }
    const where = `${config.file}: set "${set.name}": the catalog ${set.source}`;
    const json = cache.json(abs(config, set.source));
    if (!json.ok && json.missing) throw new Error(`${where} does not exist`);
    if (!json.ok) throw new Error(`${where} is not JSON (${json.message})`);
    if (json.value === null || typeof json.value !== 'object') throw new Error(`${where} must be an object or an array`);
    for (const leaf of walkCatalog(json.value)) {
      const id = `${set.name}:${leaf.pointer}`;
      if (typeof leaf.value === 'string') units.push({ id, set, key: leaf.pointer });
      else problems.push({ level: 'error', unit: id, locale: config.source, cause: nonStringCause(leaf.pointer, leaf.value) });
    }
  }
  return { units, problems };
}

export function englishFile(config, unit) {
  return unit.set.kind === 'document' ? join(abs(config, unit.set.source), unit.key) : abs(config, unit.set.source);
}

export function translationFile(config, unit, locale) {
  const target = abs(config, targetOf(unit.set, locale));
  return unit.set.kind === 'document' ? join(target, unit.key) : target;
}

function catalogString(cache, file, pointer) {
  const json = cache.json(file);
  if (!json.ok) return null;
  const found = getPointer(json.value, pointer);
  return found.found && typeof found.value === 'string' ? found.value : null;
}

export function englishText(config, cache, unit) {
  const file = englishFile(config, unit);
  return unit.set.kind === 'document' ? cache.text(file) : catalogString(cache, file, unit.key);
}

export function translationText(config, cache, unit, locale) {
  const file = translationFile(config, unit, locale);
  return unit.set.kind === 'document' ? cache.text(file) : catalogString(cache, file, unit.key);
}

// A path relative to the project root, with forward slashes (for import resolution and messages).
export function rootRel(config, file) {
  return relative(config.root, file).split(sep).join('/');
}
```

- [ ] **Step 10: Run the tests to see them pass**

```bash
node --test tools/i18n/test/*.test.mjs
```

Expected: PASS, the summary ends with `ℹ tests 13`, `ℹ pass 13`, `ℹ fail 0`.

- [ ] **Step 11: Teeth: the CR rule guards the hashes**

In `tools/i18n/lib/text.mjs` change `/\r\n?/g` to `/\r\n/g`, run `node --test tools/i18n/test/text.test.mjs`. Expected: FAIL in
`hashes: CRLF, CR and a byte-order mark give the hashes of the LF text` (the CR-only variant keeps its CRs). Restore `/\r\n?/g`
and run it again: `ℹ pass 5`, `ℹ fail 0`.

- [ ] **Step 12: Commit**

```bash
git add tools/i18n/LICENSE tools/i18n/lib/text.mjs tools/i18n/lib/glob.mjs tools/i18n/lib/config.mjs tools/i18n/lib/units.mjs \
  tools/i18n/test/helpers.mjs tools/i18n/test/text.test.mjs tools/i18n/test/config.test.mjs tools/i18n/test/units.test.mjs
git -c user.name=Alex -c user.email=mwppl123@gmail.com commit -m "feat: i18n kit core, hashes, globs, config and units"
```

### Task 2: The block reader and front matter, with a fixture of the site's page shapes

**Files:**
- Create: `tools/i18n/lib/frontmatter.mjs`, `tools/i18n/lib/blocks.mjs`
- Create (fixture): `tools/i18n/test/fixture/docs/pricing.mdx`, `tools/i18n/test/fixture/docs/pl/pricing.mdx` (LF copies of the
  site's pages), `tools/i18n/test/fixture/docs/compare.mdx`, `tools/i18n/test/fixture/docs/pl/compare.mdx`,
  `tools/i18n/test/fixture/docs/index.mdx`, `tools/i18n/test/fixture/docs/pl/index.mdx`
- Test: `tools/i18n/test/blocks.test.mjs`
- Must not touch: anything outside `tools/i18n/`; the site's pages are only read.

**Interfaces:**
- Consumes: `normalise` (`lib/text.mjs`), `FIXTURE`, `lines` (`test/helpers.mjs`).
- Produces, for Tasks 3 and 5:
  - `lib/frontmatter.mjs`: `readFrontMatter(lines: string[]) -> { entries: Entry[], bodyStart: number, errors: LineError[] }`,
    `Entry = { key, value, raw, line }` (`key` is `hero.title` for a nested key; `value` is the decoded string; `[...]` and `{...}`
    values stay as written), `bodyStart` the index of the first body line, `LineError = { line, message }` (line 1-based).
  - `lib/blocks.mjs`: `BT` (the backtick, from `String.fromCharCode(96)`), `readDocument(text) -> { frontMatter: Entry[], bodyStart,
    blocks: Block[], errors: LineError[] }` (errors sorted by line), `tokenize(text) -> { tokens: Token[], errors: string[] }`,
    `parseLink(text, start)`, `parseTagAt(text, start) -> { end, tag: { name, kind: 'open'|'close'|'self', props, raw } } | null`.
  - `Block = { type, line, depth, raw, text, tokens, ...extra }` with `type` one of `import` (`clause`, `from`), `code` (`info`),
    `heading` (`level`), `paragraph`, `item` (`marker` `-`/`*`/`+`/`1.`/`1)`, `level`), `row` (`cells: string[]`, `separator`),
    `footnote` (`id`), `rule`, `tag` (`kind`, `name`, `props`). `raw` is the block's source lines without their indentation;
    `text` is its prose (heading text, item text, the cells of a row joined by a newline, a footnote's text); `depth` is the number
    of open block tags around it.
  - `Prop = { name, kind: 'string', value } | { name, kind: 'expression', raw } | { name, kind: 'boolean' } | { kind: 'spread', raw }`.
  - `Token = { type: 'text', value } | { type: 'code', raw, value } | { type: 'tag', name, kind, props, raw } | { type: 'footref', id }
    | { type: 'link', image, text, children: Token[], target, title, raw } | { type: 'autolink', target, raw } | { type: 'url', target }`
    (`title` is `null` when the link has none, `''` when it is empty).

Stop and report, instead of improvising, when: the one-off reading of the site's pages (Step 8) reports any error (spec "To verify
during implementation" 6: the plan must list every construct the reader refuses, so a new one is a finding); a fixture page differs
from the site's in a line this task copies verbatim; an expected output below does not come.

- [ ] **Step 1: Write the fixture's pages**

Copy the pricing pages as they are, with LF line endings:

```bash
mkdir -p tools/i18n/test/fixture/docs/pl
tr -d '\r' < site/src/content/docs/pricing.mdx > tools/i18n/test/fixture/docs/pricing.mdx
tr -d '\r' < site/src/content/docs/pl/pricing.mdx > tools/i18n/test/fixture/docs/pl/pricing.mdx
wc -l tools/i18n/test/fixture/docs/pricing.mdx tools/i18n/test/fixture/docs/pl/pricing.mdx
```

Expected: `29` lines each.

Write `tools/i18n/test/fixture/docs/compare.mdx` (39 lines; the shape of the site's `compare.mdx` with two of its cards, three of
its table rows and four of its footnotes, and the table inside a `<Picks>` component as Task 9 makes it; lines 12-13, 15-16, 24 and
26-28 and the footnotes are the site's lines):

```mdx
---
title: Comparison
description: Why Auth-Core, and when another tool fits better, with a source for every claim about the others.
---

import { CardGrid, Card } from '@astrojs/starlight/components';
import Picks from '../../components/Picks.astro';

## Why Auth-Core

<CardGrid>
  <Card title="Your data, your server">
    No external identity provider and no per-user fees. It runs on a small x86-64 Linux VPS with Docker; sign-in with Google, Microsoft and GitHub is optional.
  </Card>
  <Card title="A flat price">
    EUR 490 a year per product, for any number of users. [See pricing](/Auth-Core/pricing/ "Pricing").
  </Card>
</CardGrid>

## When to pick which

<Picks>

|  | Pick it when | Auth-Core instead when |
|---|---|---|
| **Better Auth** | Your backend is TypeScript and you want auth as a library inside the app[^ba-docs], with 2FA[^ba-2fa] and passkeys[^ba-passkey]. | Your backend is in another language, or you want auth apart from the app, with its own database. |
| **Keycloak** | You need SSO across products, SAML or LDAP[^kc-home], or the broadest set of standards. | You want a small service for one product, with companies and roles built in. |
| **Auth-Core** | You want one self-hosted service per product, isolated from the app, any backend language. | |

</Picks>

Checked: 26 Nov 2026.

[^ba-docs]: Better Auth, documentation: https://www.better-auth.com/docs/introduction
[^ba-2fa]: Better Auth, two-factor plug-in: https://www.better-auth.com/docs/plugins/2fa
[^ba-passkey]: Better Auth, passkey plug-in: https://www.better-auth.com/docs/plugins/passkey
[^kc-home]: Keycloak, home page: https://www.keycloak.org/

[Is it for me?](/Auth-Core/fit/ "Is it for me?") lists what Auth-Core needs and where it stops.
```

Write `tools/i18n/test/fixture/docs/pl/compare.mdx` (39 lines, the same lines of the site's `pl/compare.mdx`; the heading of line 20
and the table header of line 24 are the labels the site's Polish page uses):

```mdx
---
title: Porównanie
description: Dlaczego Auth-Core i kiedy lepiej pasuje coś innego, ze źródłem każdego twierdzenia o innych.
---

import { CardGrid, Card } from '@astrojs/starlight/components';
import Picks from '../../../components/Picks.astro';

## Dlaczego Auth-Core

<CardGrid>
  <Card title="Twoje dane, Twój serwer">
    Bez zewnętrznego dostawcy tożsamości i bez opłat za użytkownika. Działa na małym VPS z Linuksem x86-64 i Dockerem; logowanie przez Google, Microsoft i GitHub jest opcjonalne.
  </Card>
  <Card title="Stała cena">
    490 EUR rocznie za produkt, dla dowolnej liczby użytkowników. [Zobacz cennik](/Auth-Core/pl/pricing/ "Cennik").
  </Card>
</CardGrid>

## Kiedy co wybrać

<Picks>

|  | Wybierz, gdy | Auth-Core zamiast tego, gdy |
|---|---|---|
| **Better Auth** | Twój backend jest w TypeScripcie i chcesz auth jako biblioteki w aplikacji[^ba-docs], z 2FA[^ba-2fa] i passkeys[^ba-passkey]. | Twój backend jest w innym języku albo chcesz auth osobno od aplikacji, z własną bazą. |
| **Keycloak** | Potrzebujesz SSO między produktami, SAML lub LDAP[^kc-home] albo najszerszego zestawu standardów. | Chcesz małej usługi dla jednego produktu, z wbudowanymi firmami i rolami. |
| **Auth-Core** | Chcesz jednej usługi hostowanej u siebie na produkt, odseparowanej od aplikacji, z backendem w dowolnym języku. | |

</Picks>

Sprawdzono: 26 lis 2026.

[^ba-docs]: Better Auth, dokumentacja: https://www.better-auth.com/docs/introduction
[^ba-2fa]: Better Auth, wtyczka two-factor: https://www.better-auth.com/docs/plugins/2fa
[^ba-passkey]: Better Auth, wtyczka passkey: https://www.better-auth.com/docs/plugins/passkey
[^kc-home]: Keycloak, strona główna: https://www.keycloak.org/

[Czy to dla mnie?](/Auth-Core/pl/fit/ "Czy to dla mnie?") mówi, czego Auth-Core potrzebuje i gdzie się kończy.
```

Before writing them, compare the copied lines with the site: `grep -c "Better Auth\*\*\|Keycloak\*\*\|^\[\^ba-\|^\[\^kc-" site/src/content/docs/compare.mdx site/src/content/docs/pl/compare.mdx`
gives `6` for each, and each of those lines must appear unchanged in the fixture (`grep -Fxf` of the site's lines finds them). The
Polish strings of lines 16, 24, 28, 32 and 39 come from the site's Polish pages and catalogs as they are on this branch; if a string
differs from the site's Polish (`grep -rn "Stała cena\|Wybierz, gdy\|Sprawdzono" site/src`), use the site's and note it in the report.

Write `tools/i18n/test/fixture/docs/index.mdx` (11 lines; the site's Start page with `<StartBento />` as Task 9 leaves it):

```mdx
---
title: Sign-in for products used by many companies.
description: "Self-hosted sign-in, companies and roles for B2B products with a backend in any language: one container and its own database, kept apart from your app, with sign-in screens in your own look."
template: splash
hero:
  title: Sign-in for products used by many companies.
---

import StartBento from '../../components/StartBento.astro';

<StartBento />
```

Write `tools/i18n/test/fixture/docs/pl/index.mdx` (11 lines):

```mdx
---
title: Logowanie dla produktów, z których korzysta wiele firm.
description: "Logowanie, firmy i role dla produktów B2B z backendem w dowolnym języku, na Twoim serwerze: jeden kontener i własna baza, z dala od Twojej aplikacji, z ekranami logowania w Twoim wyglądzie."
template: splash
hero:
  title: Logowanie dla produktów, z których korzysta wiele firm.
---

import StartBento from '../../../components/StartBento.astro';

<StartBento />
```

- [ ] **Step 2: Write the failing tests, `tools/i18n/test/blocks.test.mjs`**

```js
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
```

- [ ] **Step 3: Run the tests to see them fail**

```bash
node --test tools/i18n/test/*.test.mjs
```

Expected: FAIL. `blocks.test.mjs` fails to load with `ERR_MODULE_NOT_FOUND` (`lib/frontmatter.mjs` does not exist); the 13 tests of
Task 1 pass; the summary ends with `ℹ pass 13`, `ℹ fail 1`.

- [ ] **Step 4: Implement `tools/i18n/lib/frontmatter.mjs`**

```js
// Front matter of spec 0019 ("The block reader"): a YAML subset, scalars and one level of nesting, plain or quoted. Anything
// else (lists, block scalars, deeper nesting, tabs) is an error naming its line, never a silent pass.
const KEY = /^([A-Za-z_][\w.-]*):(?:[ ]+(.*))?\s*$/;

function parseValue(raw) {
  const text = raw.trim();
  if (/^[|>][+-]?\d*$/.test(text)) return { error: 'a block scalar (| or >) in the front matter is not supported' };
  if (text.startsWith('"')) {
    let value = '';
    for (let i = 1; i < text.length; i++) {
      const c = text[i];
      if (c === '\\' && (text[i + 1] === '"' || text[i + 1] === '\\')) {
        value += text[i + 1];
        i += 1;
      } else if (c === '"') {
        const rest = text.slice(i + 1).trim();
        return rest === '' || rest.startsWith('#') ? { value } : { error: 'the front matter line cannot be read' };
      } else {
        value += c;
      }
    }
    return { error: 'a double-quoted value is not closed' };
  }
  if (text.startsWith("'")) {
    let value = '';
    for (let i = 1; i < text.length; i++) {
      const c = text[i];
      if (c === "'" && text[i + 1] === "'") {
        value += "'";
        i += 1;
      } else if (c === "'") {
        const rest = text.slice(i + 1).trim();
        return rest === '' || rest.startsWith('#') ? { value } : { error: 'the front matter line cannot be read' };
      } else {
        value += c;
      }
    }
    return { error: 'a single-quoted value is not closed' };
  }
  if (text.startsWith('[') || text.startsWith('{')) return { value: text };
  return { value: text.replace(/\s+#.*$/, '') };
}

export function readFrontMatter(lines) {
  if (lines[0]?.trimEnd() !== '---') return { entries: [], bodyStart: 0, errors: [] };
  const close = lines.findIndex((line, index) => index > 0 && line.trimEnd() === '---');
  if (close === -1) {
    return { entries: [], bodyStart: lines.length, errors: [{ line: 1, message: 'the front matter is not closed' }] };
  }
  const entries = [];
  const errors = [];
  let parent = null;
  const addEntry = (key, raw, line) => {
    const parsed = parseValue(raw);
    if (parsed.error) errors.push({ line, message: parsed.error });
    else entries.push({ key, value: parsed.value, raw, line });
  };
  const closeParent = () => {
    if (parent && parent.children === 0) entries.push({ key: parent.key, value: '', raw: '', line: parent.line });
    parent = null;
  };
  for (let i = 1; i < close; i++) {
    const line = lines[i];
    const number = i + 1;
    if (line.trim() === '' || line.trimStart().startsWith('#')) continue;
    const fail = (message) => errors.push({ line: number, message });
    if (/^ *\t/.test(line)) {
      fail('a tab in the front matter is not supported');
      continue;
    }
    const indent = line.length - line.trimStart().length;
    const body = line.trim();
    if (body === '-' || body.startsWith('- ')) {
      fail('a list in the front matter is not supported');
      continue;
    }
    const match = KEY.exec(body);
    if (!match) {
      fail('the front matter line cannot be read');
      continue;
    }
    const [, key, value] = match;
    const empty = value === undefined || value.trim() === '';
    if (indent === 0) {
      closeParent();
      if (empty) parent = { key, indent: undefined, line: number, children: 0 };
      else addEntry(key, value, number);
      continue;
    }
    if (!parent) {
      fail('an indented front matter line belongs to no key');
      continue;
    }
    if (parent.indent === undefined) parent.indent = indent;
    if (indent !== parent.indent || empty) {
      fail('front matter nested deeper than one level is not supported');
      continue;
    }
    parent.children += 1;
    addEntry(`${parent.key}.${key}`, value, number);
  }
  closeParent();
  return { entries, bodyStart: close + 1, errors };
}
```

- [ ] **Step 5: Implement `tools/i18n/lib/blocks.mjs`**

```js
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
const HEADING = /^(#{1,6})[ \t]+(.*?)(?:[ \t]+#+)?$/;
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
      while (end > i && '.,;:!?)'.includes(text[end - 1])) end -= 1;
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
  const make = (type, line, body, content, extra = {}) => {
    const block = { type, line, depth: stack.length, ...extra, src: [body], content };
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
        current.src.push(body);
        current.content.push(body);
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
      make('heading', number, body, [heading[2]], { level: heading[1].length });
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
    if (item) {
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
      current.src.push(body);
      current.content.push(body);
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
```

- [ ] **Step 6: Run the tests to see them pass**

```bash
node --test tools/i18n/test/*.test.mjs
```

Expected: PASS, the summary ends with `ℹ tests 22`, `ℹ pass 22`, `ℹ fail 0`.

- [ ] **Step 7: Teeth: a refused construct is an error, not a paragraph**

In `tools/i18n/lib/blocks.mjs` delete the `if (body.startsWith('>')) { ... }` branch, run `node --test tools/i18n/test/blocks.test.mjs`.
Expected: FAIL in `blocks: refused constructs are errors naming the line` (the message names `"> quoted\n"`: the block quote became a
paragraph and `errors[0]` is `undefined`). Restore the branch and run it again: `ℹ pass 9`, `ℹ fail 0`.

- [ ] **Step 8: Read every page of the site once (spec "To verify during implementation" 6)**

```bash
node --input-type=module -e "
import { readdirSync, readFileSync } from 'node:fs';
import { readDocument } from './tools/i18n/lib/blocks.mjs';
const base = 'site/src/content/docs/';
const files = [...readdirSync(base).filter((f) => /\.mdx?$/.test(f)), ...readdirSync(base + 'pl').map((f) => 'pl/' + f)];
let count = 0;
for (const f of files) for (const e of readDocument(readFileSync(base + f, 'utf8')).errors) { count++; console.log(f + ':' + e.line + ': ' + e.message); }
console.log(count + ' errors in ' + files.length + ' files');
"
```

Expected: `0 errors in 13 files` (seven English pages including `404.md`, six Polish). The reader refuses nothing the site uses
today; the constructs it refuses are the ones of Step 2's table. Any error line is a stop (see the stop conditions); nothing is
committed from this step.

- [ ] **Step 9: Commit**

```bash
git add tools/i18n/lib/frontmatter.mjs tools/i18n/lib/blocks.mjs tools/i18n/test/blocks.test.mjs \
  tools/i18n/test/fixture/docs/pricing.mdx tools/i18n/test/fixture/docs/pl/pricing.mdx \
  tools/i18n/test/fixture/docs/compare.mdx tools/i18n/test/fixture/docs/pl/compare.mdx \
  tools/i18n/test/fixture/docs/index.mdx tools/i18n/test/fixture/docs/pl/index.mdx
git -c user.name=Alex -c user.email=mwppl123@gmail.com commit -m "feat: i18n kit block reader and front matter"
```

### Task 3: Content checks 2 to 10

**Files:**
- Create: `tools/i18n/lib/checks.mjs`
- Test: `tools/i18n/test/checks.test.mjs`
- Must not touch: anything outside `tools/i18n/`; `lib/blocks.mjs` and `lib/frontmatter.mjs` (a reader change needed here is a stop).

**Interfaces:**
- Consumes: `readDocument`, `BT` (`lib/blocks.mjs`); `escapeKey`, `kindOf`, `nonStringCause` (`lib/units.mjs`); `lines`, `FIXTURE`
  (`test/helpers.mjs`).
- Produces, for Tasks 4 and 5 (`lib/checks.mjs`):
  - `checkDocument(en, tr, ctx) -> { errors: string[], warnings: string[] }`, `en` and `tr` the results of `readDocument`,
    `ctx = { set, locale, keep: string[], terms: { en, translation }[], enRel, trRel }` (`enRel`/`trRel` the root-relative posix
    paths of the two files, for import resolution). Causes are deduplicated and carry no line suffix except where named below.
  - `checkCatalogShape(en, tr) -> string[]` (the translation catalog's shape against the English one; a key the translation lacks
    is not a cause here: Task 4 reports it per leaf as `missing`), `checkString(en, tr, ctx) -> { errors, warnings }`
    (`ctx = { set, keep, terms }`).
  - Helpers used by Task 5: `bodyBlocks(doc)` (the blocks without `import` lines), `prosePieces(block, set) -> string[]`,
    `textFrontMatterPairs(en, tr, set) -> [key, enValue, trValue][]` (text keys present and non-empty on both sides),
    `documentProse(doc, set) -> string`, `termRegExp(term)`, `escapeRegExp(text)`, `expectLink(target, linkBase, locale)`,
    `multisetDiff(expected, actual) -> { missing, extra }`, `tagSignature(tag, textProps)`, `blockSignature(block, set)`.
  - Every cause starts with its check's keyword: `reader`, `frontmatter`, `import`, `structure`, `code`, `link`, `footnote`, `number`,
    `keep`, `term`, `catalog`.

Stop and report, instead of improvising, when: the fixture test (`fixture: the pages pass every check against their Polish twins`)
reports a cause on a page this plan copied from the site (the site's Polish would then fail the build in Task 10: that is a finding
for the orchestrator, not a check to loosen); an expected output below does not come; a fix needs a change in `lib/blocks.mjs`.

- [ ] **Step 1: Write the failing tests, `tools/i18n/test/checks.test.mjs`**

```js
// Tests of the content checks 2 to 10 (spec 0019, "Checks"); check 1 and the warnings of the lock are in lock.test.mjs.
// The translations are the pseudo-locale xx (the English with the changes a test needs) or the fixture's Polish pages.
import test from 'node:test';
import assert from 'node:assert/strict';
import { join } from 'node:path';
import { readDocument, BT } from '../lib/blocks.mjs';
import { readText } from '../lib/text.mjs';
import {
  checkDocument, checkCatalogShape, checkString, checkKeptTerms, expectLink,
} from '../lib/checks.mjs';
import { FIXTURE, lines } from './helpers.mjs';

const SET = {
  name: 'pages', kind: 'document', source: 'docs', target: 'docs/{locale}', include: ['**/*.mdx'], exclude: [],
  frontMatter: ['title', 'description'], props: { Card: ['title'] }, linkBase: '/Auth-Core/', maxLength: null,
};

function run(en, tr, extra = {}) {
  const ctx = { set: SET, locale: 'xx', keep: [], terms: [], enRel: 'docs/page.mdx', trRel: 'docs/xx/page.mdx', ...extra };
  return checkDocument(readDocument(en), readDocument(tr), ctx);
}

test('check 2: front matter', () => {
  const en = lines('---', 'title: Pricing', 'template: splash', '---', '', 'Text.');
  assert.deepEqual(run(en, en), { errors: [], warnings: [] });
  assert.deepEqual(run(en, lines('---', 'title: Price list', 'template: doc', 'extra: 1', '---', '', 'Text.')).errors, [
    'frontmatter, the key template is not text and differs from the English: "doc" against "splash"',
    'frontmatter, the key extra is not in the English',
  ]);
  assert.deepEqual(run(en, lines('---', 'title: ""', '---', '', 'Text.')).errors, [
    'frontmatter, the key title is empty',
    'frontmatter, the key template is missing',
  ]);
});

test('check 3: imports', () => {
  const card = "import { Card } from '@astrojs/starlight/components';";
  const en = lines(card, "import Picks from '../components/Picks.astro';", '', 'Text.');
  assert.deepEqual(run(en, lines(card, "import Picks from '../../components/Picks.astro';", '', 'Text.')).errors, []);
  assert.deepEqual(run(en, lines(card, "import Picks from '../components/Picks.astro';", '', 'Text.')).errors, [
    'import, line 2 points at docs/components/Picks.astro, the English line 2 at components/Picks.astro',
  ]);
  assert.deepEqual(run(en, lines(card, "import Cards from '../../components/Picks.astro';", '', 'Text.')).errors, [
    'import, line 2 imports Cards, the English line 2 imports Picks',
  ]);
  assert.deepEqual(run(en, lines(card, '', 'Text.')).errors, ['import, the translation has 1 import lines, the English 2']);
});

test('check 4: structure', () => {
  const en = lines('<CardGrid>', '  <Card title="Free">', '    - One.', '    - Two.', '  </Card>', '</CardGrid>');
  assert.deepEqual(run(en, lines('<CardGrid>', '  <Card title="No fee">', '    - One.', '    - Two.', '  </Card>', '</CardGrid>')).errors, []);
  assert.deepEqual(run(en, lines('<CardGrid>', '  <Card title="Free">', '    - One.', '    - Two.', '    - Three.', '  </Card>', '</CardGrid>')).errors, [
    'structure differs from the English: line 5 of the English is tag </Card> at depth 1, line 5 of the translation is item - at level 0 at depth 2',
  ]);
  assert.deepEqual(run(en, lines('<CardGrid>', '  <Card title="Free" icon="star">', '    - One.', '    - Two.', '  </Card>', '</CardGrid>')).errors, [
    'structure differs from the English: line 2 of the English is tag <Card title=<text>> at depth 1, line 2 of the translation is tag <Card title=<text> icon="star"> at depth 1',
  ]);
  assert.deepEqual(run(en, lines('<CardGrid>', '  <Card title="">', '    - One.', '    - Two.', '  </Card>', '</CardGrid>')).errors, [
    'structure, the text prop title of <Card> on line 2 is empty',
  ]);
  assert.deepEqual(run(lines('## One', '', 'Two.'), lines('### One')).errors, [
    'structure differs from the English: line 1 of the English is heading 2 at depth 0, line 1 of the translation is heading 3 at depth 0',
  ]);
  assert.deepEqual(run(lines('One.', '', 'Two.'), lines('One.')).errors, [
    'structure differs from the English: line 3 of the English is paragraph at depth 0, the translation has ended',
  ]);
  assert.deepEqual(run(lines('One.', '', 'Two.'), lines('<div class="x">', '  One.', '</div>')).errors, [
    'structure differs from the English: line 1 of the English is paragraph at depth 0, line 1 of the translation is tag <div class="x"> at depth 0',
  ]);
  assert.deepEqual(run(en, lines('<CardGrid>', '  <Card title="Free">', '    - One.')).errors, [
    'reader, line 1 of the translation cannot be placed: the tag <CardGrid> is not closed',
    'reader, line 2 of the translation cannot be placed: the tag <Card> is not closed',
  ]);
});

test('check 5: code', () => {
  const fence = BT + BT + BT;
  const en = lines('Run ' + BT + 'npm test' + BT + ' and <CurrentVersion />.', '', fence + 'sh', 'npm ci', fence);
  assert.deepEqual(run(en, lines('Start ' + BT + 'npm test' + BT + ', then <CurrentVersion />.', '', fence + 'sh', 'npm ci', fence)).errors, []);
  assert.deepEqual(run(en, lines('Run ' + BT + 'npm run test' + BT + ' and <CurrentVersion lang="pl" />.', '', fence + 'sh', 'npm install', fence)).errors, [
    'code, ' + BT + 'npm test' + BT + ' of the English is missing',
    'code, <CurrentVersion /> of the English is missing',
    'code, ' + BT + 'npm run test' + BT + ' is not in the English',
    'code, <CurrentVersion lang="pl" /> is not in the English',
    'code, the code block on line 3 differs from the English one on line 3',
  ]);
});

test('check 6: links', () => {
  const en = lines('[See pricing](/Auth-Core/pricing/ "Pricing") and [GitHub](https://github.com/MckCieply/Auth-Core).');
  assert.deepEqual(run(en, lines('[Pricing](/Auth-Core/xx/pricing/ "Price list") and [GitHub](https://github.com/MckCieply/Auth-Core).')).errors, []);
  assert.deepEqual(run(en, lines('[See pricing](/Auth-Core/pricing/ "Pricing") and [GitHub](https://github.com/MckCieply/Auth-Core).')).errors, [
    'link /Auth-Core/pricing/ should be /Auth-Core/xx/pricing/',
  ]);
  assert.deepEqual(run(en, lines('[See pricing](/Auth-Core/xx/pricing/ "Pricing") and GitHub.')).errors, [
    'link https://github.com/MckCieply/Auth-Core of the English is missing',
  ]);
  assert.deepEqual(run(en, lines('[See pricing](/Auth-Core/xx/pricing/ "Pricing") and [GitHub](https://github.com/MckCieply/Auth-Core), [more](https://example.com).')).errors, [
    'link https://example.com is not in the English',
  ]);
  assert.deepEqual(run(en, lines('[See pricing](/Auth-Core/xx/pricing/) and [GitHub](https://github.com/MckCieply/Auth-Core "GitHub").')).errors, [
    'link /Auth-Core/xx/pricing/ has no title, the English has one',
    'link https://github.com/MckCieply/Auth-Core has a title, the English has none',
  ]);
});

test('links: an anchor, the Start page, a file and an empty title', () => {
  assert.equal(expectLink('/Auth-Core/pricing/#price', '/Auth-Core/', 'de'), '/Auth-Core/de/pricing/#price');
  assert.equal(expectLink('/Auth-Core/', '/Auth-Core/', 'de'), '/Auth-Core/de/');
  assert.equal(expectLink('/Auth-Core/favicon.svg', '/Auth-Core/', 'de'), '/Auth-Core/favicon.svg');
  assert.equal(expectLink('https://example.com/', '/Auth-Core/', 'de'), 'https://example.com/');
  assert.equal(expectLink('/Auth-Core/pricing/', null, 'de'), '/Auth-Core/pricing/');
  const en = lines('[Price](/Auth-Core/pricing/#price), [Start](/Auth-Core/), [icon](/Auth-Core/favicon.svg) and [a](/Auth-Core/fit/ "").');
  assert.deepEqual(run(en, lines('[Price](/Auth-Core/xx/pricing/#price), [Start](/Auth-Core/xx/), [icon](/Auth-Core/favicon.svg) and [a](/Auth-Core/xx/fit/ "").')).errors, []);
  assert.deepEqual(run(en, lines('[Price](/Auth-Core/pricing/#price), [Start](/Auth-Core/xx/), [icon](/Auth-Core/favicon.svg) and [a](/Auth-Core/xx/fit/ "").')).errors, [
    'link /Auth-Core/pricing/#price should be /Auth-Core/xx/pricing/#price',
  ]);
  assert.deepEqual(run(en, lines('[Price](/Auth-Core/xx/pricing/#price), [Start](/Auth-Core/), [icon](/Auth-Core/favicon.svg) and [a](/Auth-Core/xx/fit/ "").')).errors, [
    'link /Auth-Core/ should be /Auth-Core/xx/',
  ]);
  assert.deepEqual(run(en, lines('[Price](/Auth-Core/xx/pricing/#price), [Start](/Auth-Core/xx/), [icon](/Auth-Core/xx/favicon.svg) and [a](/Auth-Core/xx/fit/ "").')).errors, [
    'link /Auth-Core/xx/favicon.svg should be /Auth-Core/favicon.svg',
  ]);
  assert.deepEqual(run(en, lines('[Price](/Auth-Core/xx/pricing/#price), [Start](/Auth-Core/xx/), [icon](/Auth-Core/favicon.svg) and [a](/Auth-Core/xx/fit/ "Fit").')).errors, [
    'link /Auth-Core/xx/fit/ has a title, the English title is empty',
  ]);
});

test('check 7: footnotes', () => {
  const en = lines('A claim[^a] and another[^b].', '', '[^a]: Source A: https://example.com/a', '[^b]: Source B: https://example.com/b');
  assert.deepEqual(run(en, en).errors, []);
  assert.deepEqual(run(en, lines('A claim[^a] and another[^c].', '', '[^a]: Source A: https://example.com/a', '[^c]: Source B: https://example.com/b')).errors, [
    'structure differs from the English: line 4 of the English is footnote [^b] at depth 0, line 4 of the translation is footnote [^c] at depth 0',
    'footnote reference [^b] of the English is missing',
    'footnote reference [^c] is not in the English',
    'footnote definition [^b] of the English is missing',
    'footnote definition [^c] is not in the English',
  ]);
  assert.deepEqual(run(en, lines('A claim[^a] and another[^b].', '', '[^a]: Source A: https://example.com/a', '[^b]: Source B: https://example.com/c')).errors, [
    'footnote [^b] links https://example.com/c instead of https://example.com/b',
  ]);
  assert.deepEqual(run(en, lines('A claim[^a] and another.', '', '[^a]: Source A: https://example.com/a', '[^b]: Source B: https://example.com/b')).errors, [
    'footnote reference [^b] of the English is missing',
  ]);
});

test('check 8: numbers', () => {
  const en = lines('---', 'title: Version 0.4.0', '---', '', '**EUR 490** a year, 2.5 times, for 10 users.');
  assert.deepEqual(run(en, lines('---', 'title: Version 0.4.0', '---', '', '**490 EUR** a year, 2,5 times, for 10 users.')).errors, []);
  assert.deepEqual(run(en, lines('---', 'title: Version 0.4.0', '---', '', '**450 EUR** a year, 2,5 times, for 10 users.')).errors, [
    'number 490 of the English is missing',
    'number 450 is not in the English',
  ]);
  assert.deepEqual(run(en, lines('---', 'title: Version 0.4.1', '---', '', '**EUR 490** a year, 2.5 times, for 10 users.')).errors, [
    'number 0 of the English is missing',
    'number 1 is not in the English',
  ]);
  // footnote ids and link targets are not prose: ba-2fa and /v2/ carry no number
  assert.deepEqual(run(lines('With 2FA[^ba-2fa], see [docs](https://example.com/v2/).', '', '[^ba-2fa]: Two: https://example.com/2fa'),
    lines('With 2FA[^ba-2fa], see [the docs](https://example.com/v2/).', '', '[^ba-2fa]: Two: https://example.com/2fa')).errors, []);
});

test('check 9: kept terms', () => {
  const keep = ['Docker', 'GitHub'];
  const en = lines('---', 'title: Docker image', '---', '', 'It runs with Docker; sign in with GitHub.');
  assert.deepEqual(run(en, lines('---', 'title: Docker image', '---', '', 'It runs with Dockerem; sign in with GitHub.'), { keep }).errors, []);
  assert.deepEqual(run(en, lines('---', 'title: Docker image', '---', '', 'It runs with Docker; sign in with Githubie.'), { keep }).errors, [
    'keep, the term GitHub of the English is missing (it stays as written)',
  ]);
  assert.deepEqual(run(en, lines('---', 'title: Image', '---', '', 'It runs with Docker; sign in with GitHub.'), { keep }).errors, [
    'keep, the term Docker of the English is missing (it stays as written)',
  ]);
  const card = (title) => lines('<Card title="' + title + '">', '  Text.', '</Card>');
  assert.deepEqual(run(card('GitHub sign-in'), card('Sign-in'), { keep }).errors, [
    'keep, the term GitHub of the English is missing (it stays as written)',
  ]);
});

test('kept terms: an ending passes, inside a longer word or another case fails, JWKS alone needs no JWT', () => {
  const keep = ['Docker', 'GitHub', 'JWT'];
  const en = 'It runs on a small x86-64 Linux VPS with Docker; sign-in with Google, Microsoft and GitHub is optional.';
  const pl = 'Działa na małym VPS z Linuksem x86-64 i Dockerem; logowanie przez Google, Microsoft i GitHub jest opcjonalne.';
  assert.deepEqual(checkKeptTerms(en, pl, keep), []);
  assert.deepEqual(checkKeptTerms('Check the JWT.', 'Check the JWTs.', keep), []);
  assert.deepEqual(checkKeptTerms('Sign in with GitHub.', 'Sign in with MyGitHub.', keep), [
    'keep, the term GitHub of the English is missing (it stays as written)',
  ]);
  assert.deepEqual(checkKeptTerms('Sign in with GitHub.', 'Sign in with Githubie.', keep), [
    'keep, the term GitHub of the English is missing (it stays as written)',
  ]);
  assert.deepEqual(checkKeptTerms('Sign in with GitHub.', 'Sign in with github.', keep), [
    'keep, the term GitHub of the English is missing (it stays as written)',
  ]);
  assert.deepEqual(checkKeptTerms('Any library that reads a JWKS.', 'Any library.', keep), []);
  assert.deepEqual(checkKeptTerms('Auth-Core runs.', 'AuthCore runs.', ['Auth-Core']), [
    'keep, the term Auth-Core of the English is missing (it stays as written)',
  ]);
});

test('check 10: catalogs', () => {
  const en = { a: 'Hello {name}', list: ['x', 'y'], nested: { b: 'Price: 490' }, count: 'Three' };
  assert.deepEqual(checkCatalogShape(en, structuredClone(en)), []);
  assert.deepEqual(checkCatalogShape(en, { a: 'Hello' }), []);
  assert.deepEqual(checkCatalogShape(en, { a: 'Hello', list: ['x', 'y', 'z'], nested: 'flat', count: 3, extra: 'e' }), [
    'catalog, the key /list/2 is not in the English',
    'catalog, the value at /nested is a string, the English has an object',
    'catalog, the value at /count is a number, only strings are allowed',
    'catalog, the key /extra is not in the English',
  ]);
  assert.deepEqual(checkCatalogShape(en, { list: { 0: 'x' }, a: { b: 'c' } }), [
    'catalog, the value at /list is an object, the English has an array',
    'catalog, the value at /a is an object, the English has a string',
  ]);
  assert.deepEqual(checkCatalogShape(en, ['x']), ['catalog, the file must hold an object, it holds an array']);
  const ctx = { set: { maxLength: 20 }, keep: ['Auth-Core'], terms: [] };
  assert.deepEqual(checkString('Hello {name}', 'Hello {name}', ctx), { errors: [], warnings: [] });
  assert.deepEqual(checkString('Hello {name}', ' ', ctx).errors, ['catalog, the string is empty']);
  assert.deepEqual(checkString('Hello {name}', 'Hello {nam}', ctx).errors, [
    'catalog, the placeholder {name} of the English is missing',
    'catalog, the placeholder {nam} is not in the English',
  ]);
  assert.deepEqual(checkString('Short', 'A string far longer than twenty', ctx).errors, [
    'catalog, the string has 31 characters, more than 20',
  ]);
  // maxLength counts code points: 20 characters outside the BMP are 40 UTF-16 units and pass
  assert.deepEqual(checkString('Short', String.fromCodePoint(0x1d11e).repeat(20), ctx).errors, []);
  assert.deepEqual(checkString('Short', 'ł'.repeat(21), ctx).errors, ['catalog, the string has 21 characters, more than 20']);
  assert.deepEqual(checkString('Price: 490', 'Price: 450', ctx).errors, [
    'number 490 of the English is missing',
    'number 450 is not in the English',
  ]);
  assert.deepEqual(checkString('Auth-Core runs', 'Auth Core runs', ctx).errors, [
    'keep, the term Auth-Core of the English is missing (it stays as written)',
  ]);
  assert.deepEqual(checkString('Hello', 'Hello', { set: { maxLength: null }, keep: [], terms: [] }), { errors: [], warnings: [] });
});

test('terms: a preferred term not found is a warning', () => {
  const terms = [{ en: 'company', translation: 'firma' }];
  const en = lines('- A company evaluating Auth-Core before buying.');
  assert.deepEqual(run(en, lines('- Firma, która ocenia Auth-Core przed zakupem.'), { terms }), { errors: [], warnings: [] });
  assert.deepEqual(run(en, en, { terms }), {
    errors: [],
    warnings: ['term, the glossary term company is not translated as firma (a warning, the reviewer judges it)'],
  });
  assert.deepEqual(checkString('A company', 'A company', { set: { maxLength: null }, keep: [], terms }), {
    errors: [],
    warnings: ['term, the glossary term company is not translated as firma (a warning, the reviewer judges it)'],
  });
  // companies does not hold company: no warning for a term the English does not use
  assert.deepEqual(checkString('Many companies', 'Many companies', { set: { maxLength: null }, keep: [], terms }).warnings, []);
});

test('fixture: the pages pass every check against their Polish twins', () => {
  const set = { ...SET, frontMatter: ['title', 'description', 'hero.title'] };
  const keep = ['PostgreSQL', 'Docker', 'GitHub', 'JWT', 'JWKS', 'RS256', 'Auth-Core'];
  for (const name of ['compare.mdx', 'index.mdx', 'pricing.mdx']) {
    const en = readDocument(readText(join(FIXTURE, 'docs', name)));
    const pl = readDocument(readText(join(FIXTURE, 'docs', 'pl', name)));
    const ctx = { set, locale: 'pl', keep, terms: [], enRel: `docs/${name}`, trRel: `docs/pl/${name}` };
    assert.deepEqual(checkDocument(en, pl, ctx), { errors: [], warnings: [] }, name);
  }
});
```

- [ ] **Step 2: Run the tests to see them fail**

```bash
node --test tools/i18n/test/*.test.mjs
```

Expected: FAIL. `checks.test.mjs` fails to load with `ERR_MODULE_NOT_FOUND` (`lib/checks.mjs` does not exist); the summary ends with
`ℹ pass 22`, `ℹ fail 1`.

- [ ] **Step 3: Implement `tools/i18n/lib/checks.mjs`**

```js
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

export function tagSignature(tag, textProps = []) {
  if (tag.kind === 'close') return `</${tag.name}>`;
  const parts = tag.props.map((prop) => {
    if (prop.kind === 'spread') return prop.raw;
    if (prop.kind === 'boolean') return prop.name;
    if (prop.kind === 'string' && textProps.includes(prop.name)) return `${prop.name}=<text>`;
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
  else if (block.type === 'tag') what = 'tag ' + tagSignature(block, set.props[block.name] ?? []);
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
  for (const block of tr.blocks) {
    if (block.type !== 'tag') continue;
    const textProps = set.props[block.name] ?? [];
    for (const prop of block.props) {
      if (prop.kind === 'string' && textProps.includes(prop.name) && prop.value.trim() === '') {
        out.push(`structure, the text prop ${prop.name} of <${block.name}> on line ${block.line} is empty`);
      }
    }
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
        else if (token.type === 'tag') out.push(tagSignature(token, set.props[token.name] ?? []));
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

// Check 6, per block; a footnote's URLs are check 7.
export function checkLinks(enBlock, trBlock, set, locale) {
  if (enBlock.type === 'footnote') return [];
  const enLinks = enBlock.tokens.filter(isLink);
  const trLinks = trBlock.tokens.filter(isLink);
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
  const refs = (doc) => new Set(doc.blocks.flatMap((block) => block.tokens).filter((token) => token.type === 'footref').map((token) => token.id));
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
export function checkNumbers(enProse, trProse) {
  const { missing, extra } = multisetDiff(enProse.match(/\d+/g) ?? [], trProse.match(/\d+/g) ?? []);
  return [...missing.map((n) => `number ${n} of the English is missing`), ...extra.map((n) => `number ${n} is not in the English`)];
}

// Check 9.
export function checkKeptTerms(enProse, trProse, keep) {
  return keep
    .filter((term) => termRegExp(term).test(enProse) && !termRegExp(term).test(trProse))
    .map((term) => `keep, the term ${term} of the English is missing (it stays as written)`);
}

// The warning of a preferred glossary term, per unit, case-insensitive.
export function checkTerms(enProse, trProse, terms) {
  return terms
    .filter(({ en, translation }) => new RegExp(escapeRegExp(en), 'iu').test(enProse) && !new RegExp(escapeRegExp(translation), 'iu').test(trProse))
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
```

- [ ] **Step 4: Run the tests to see them pass**

```bash
node --test tools/i18n/test/*.test.mjs
```

Expected: PASS, the summary ends with `ℹ tests 35`, `ℹ pass 35`, `ℹ fail 0`.

- [ ] **Step 5: Teeth: the word boundary of a kept term (Review Focus 2)**

In `tools/i18n/lib/checks.mjs`, `termRegExp`, delete `'(?<![\\p{L}\\p{N}])' + `, run `node --test tools/i18n/test/checks.test.mjs`.
Expected: FAIL in `kept terms: an ending passes, inside a longer word or another case fails, JWKS alone needs no JWT` (`MyGitHub` now
holds `GitHub`). Restore the line.

- [ ] **Step 6: Teeth: the Start page gains the locale (Review Focus 3)**

In `expectLink` change `if (path === '' || path.endsWith('/'))` to `if (path.endsWith('/'))`, run
`node --test tools/i18n/test/checks.test.mjs`. Expected: FAIL in `links: an anchor, the Start page, a file and an empty title`
(`/Auth-Core/` is expected unchanged). Restore the line and run it again: `ℹ pass 13`, `ℹ fail 0`.

- [ ] **Step 7: Commit**

```bash
git add tools/i18n/lib/checks.mjs tools/i18n/test/checks.test.mjs
git -c user.name=Alex -c user.email=mwppl123@gmail.com commit -m "feat: i18n kit content checks"
```

### Task 4: Lock, states, check 1, `api.mjs`, CLI `status`, `check`, `lock`, `confirm`

**Files:**
- Create: `tools/i18n/cli.mjs`, `tools/i18n/lib/kb.mjs` (the glossaries; Task 5 adds to it), `tools/i18n/lib/lock.mjs`,
  `tools/i18n/lib/status.mjs`, `tools/i18n/lib/project.mjs`, `tools/i18n/lib/api.mjs`, `tools/i18n/lib/args.mjs`,
  `tools/i18n/lib/commands.mjs`
- Test: `tools/i18n/test/lock.test.mjs`, `tools/i18n/test/args.test.mjs`
- Must not touch: anything outside `tools/i18n/`; the files of Tasks 1 to 3 (a change needed there is a stop).

**Interfaces:**
- Consumes: `loadConfig`, `abs`, `targetOf`, `LOCALE` (`lib/config.mjs`); `createFileCache`, `listUnits`, `listTargetFiles`,
  `englishFile`, `translationFile`, `englishText`, `translationText`, `rootRel`, `getPointer` (`lib/units.mjs`); `sha256`, `gitBlob`,
  `normalise`, `readText`, `writeText` (`lib/text.mjs`); `readDocument` (`lib/blocks.mjs`); `checkDocument`, `checkString`,
  `checkCatalogShape` (`lib/checks.mjs`); the helpers of `test/helpers.mjs`.
- Produces, for Tasks 5 to 7 and for the site (Task 10):
  - `lib/api.mjs`: `runCheck(configPath, options = {}) -> Promise<{ errors: Problem[], warnings: Problem[] }>` with
    `options = { noLock = false, unit, locale }` (the interface fixed in the plan's "Interfaces between the kit and the site"; a
    relative `configPath` resolves against `process.cwd()`; a config it cannot read throws an `Error` naming the file; an unknown
    `unit` or `locale` throws `<config file>: no unit <u>` / `<config file>: no locale <l> in the targets`; it never throws for a
    translation problem), `formatReport({ errors, warnings }) -> string` (no final newline), `problemLine(problem) -> string`,
    `filterProblem(project, { unit, locale }) -> string | null`, `collectProblems(project, { noLock, units, locales, skipMissing })`.
    `Problem = { unit, locales, cause }`.
  - `lib/status.mjs`: `CAUSES` (the check 1 causes), `gitReadBlob(root, blob) -> string | null` (the only place that calls git),
    `oldEnglish(project, unit, entry) -> string | null`, `unitStates(project, unit, locale) -> string[]` (`['missing']`,
    `['unlocked']`, `['ok']`, or `stale` and/or `edited`), `orphanEntries(project)`, `twinlessTargets(project)`,
    `statusRows(project) -> [{ unit, locale, states, oldEnglishReadable }]`, `formatStatus(project, rows)`,
    `mergeLocales(rows, order) -> Problem[]`.
  - `lib/lock.mjs`: `readLock(file)`, `sortKeys(value)`, `serialiseLock(lock)`, `writeLock(file, lock)`, `lockEntry({...})`,
    `getEntry(lock, unitId, locale)`, `setEntry(lock, unitId, locale, entry)`, `removeEntry(lock, unitId, locale)`.
  - `lib/kb.mjs`: `loadGlossaries(config) -> { keep: string[], terms: Term[] }`, `termsFor(glossary, locale) -> { en, translation }[]`.
  - `lib/project.mjs`: `openProject(configPath) -> { config, cache, units, sourceProblems, lock, byId, doc(file), glossary }`.
  - `lib/args.mjs`: `UsageError`, `USAGE`, `COMMANDS` (all six commands, so Task 5 only adds handlers), `parseArgs(argv) ->
    { command, config, positionals, flags, values }`.
  - `lib/commands.mjs`: `today()`, `runStatus`, `runCheckCommand`, `runLock`, `runConfirm`, each `(project, parsed) -> { code, out }`.
  - `cli.mjs`: exit 0, 1 (an error or a refusal), 2 (a usage error or a config it cannot read; the message on stderr).
  - Every cause of check 1 starts with its keyword: `missing`, `unlocked`, `stale`, `edited`, `orphan`, `twin`.

Stop and report, instead of improvising, when: an expected output below does not come; `lock: refuses a unit with a check error and
leaves the lock file byte-identical` passes with its teeth in (the guard of criterion 3 would then guard nothing); a test needs a
change in `lib/checks.mjs` or `lib/blocks.mjs`; `git` is not on PATH (the status test needs it; say so rather than skip it).

- [ ] **Step 1: Write the failing tests, `tools/i18n/test/lock.test.mjs`**

```js
// Tests of the lock, check 1, status, lock and confirm (spec 0019, "Hashes and the lock", "Commands", check 1 and the warnings).
// Every project is a temporary copy of SMALL (test/helpers.mjs); the CLI gets an absolute --config, so no test depends on the cwd.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, rmSync, existsSync } from 'node:fs';
import { join } from 'node:path';
import { sha256, gitBlob } from '../lib/text.mjs';
import { serialiseLock } from '../lib/lock.mjs';
import { CAUSES } from '../lib/status.mjs';
import { runCheck, formatReport } from '../lib/api.mjs';
import { SMALL, SMALL_CONFIG, smallProject, makeProject, removeProject, runCli, writeFile, gitInit, lines } from './helpers.mjs';

const NEW_EN = lines('---', 'title: Pricing', '---', '', 'EUR 490 a year per product, for any number of its users.');
const HAND_EDIT = lines('---', 'title: Cennik', '---', '', '490 EUR rocznie za produkt, dowolna liczba użytkowników.');
const configOf = (root) => join(root, 'i18n', 'config.json');
const lockOf = (root) => join(root, 'i18n', 'i18n.lock.json');
const cli = (root, ...args) => runCli([...args, '--config', configOf(root)]);
const readLockFile = (root) => JSON.parse(readFileSync(lockOf(root), 'utf8'));
const OK = { errors: [], warnings: [] };

test('lock: entries hash the English and the translation, the file has sorted keys and version first', () => {
  const root = smallProject();
  try {
    assert.deepEqual(cli(root, 'lock', '--all', '--all', '--date', '2026-12-01'),
      { code: 0, out: lines('i18n lock: 4 locked, 0 skipped (missing), 0 pruned'), err: '' });
    const text = readFileSync(lockOf(root), 'utf8');
    const lock = JSON.parse(text);
    assert.deepEqual(Object.keys(lock), ['version', 'units']);
    assert.deepEqual(Object.keys(lock.units), ['copy:/fitButton', 'pages:price.md']);
    assert.deepEqual(Object.keys(lock.units['pages:price.md']), ['pl', 'xx']);
    assert.deepEqual(Object.keys(lock.units['pages:price.md'].pl), ['by', 'date', 'from', 'fromBlob', 'reviewed', 'target', 'targetBlob']);
    assert.deepEqual(lock.units['pages:price.md'].pl, {
      by: 'machine',
      date: '2026-12-01',
      from: sha256(SMALL['docs/price.md']),
      fromBlob: gitBlob(SMALL['docs/price.md']),
      reviewed: 'agent',
      target: sha256(SMALL['docs/pl/price.md']),
      targetBlob: gitBlob(SMALL['docs/pl/price.md']),
    });
    const copy = lock.units['copy:/fitButton'].pl;
    assert.equal(copy.from, sha256('Check if it fits'));
    assert.equal(copy.target, sha256('Sprawdź, czy pasuje'));
    assert.equal(copy.fromBlob, gitBlob(readFileSync(join(root, 'copy', 'en.json'), 'utf8')));
    assert.equal(copy.targetBlob, gitBlob(readFileSync(join(root, 'copy', 'pl.json'), 'utf8')));
    assert.equal(text, serialiseLock(lock));
    assert.equal(text.includes('\r'), false);
    assert.match(text, /^\{\n {2}"version": 1,\n {2}"units": \{\n {4}"copy:\/fitButton": \{\n {6}"pl": \{\n {8}"by": "machine",\n/);
    assert.ok(text.endsWith('}\n'));
  } finally {
    removeProject(root);
  }
});

test('check 1: completeness and freshness', async () => {
  const root = smallProject();
  try {
    assert.deepEqual(await runCheck(configOf(root)), {
      errors: [
        { unit: 'pages:price.md', locales: ['pl', 'xx'], cause: CAUSES.unlocked },
        { unit: 'copy:/fitButton', locales: ['pl', 'xx'], cause: CAUSES.unlocked },
      ],
      warnings: [],
    });
    assert.deepEqual(await runCheck(configOf(root), { noLock: true }), OK);
    assert.equal(cli(root, 'lock', '--all', '--all').code, 0);
    assert.deepEqual(await runCheck(configOf(root)), OK);

    writeFile(root, 'docs/price.md', NEW_EN);
    rmSync(join(root, 'docs', 'xx', 'price.md'));
    writeFile(root, 'docs/pl/only.md', SMALL['docs/pl/price.md']);
    rmSync(join(root, 'copy', 'pl.json'));
    writeFile(root, 'copy/xx.json', {});
    assert.deepEqual(await runCheck(configOf(root)), {
      errors: [
        { unit: 'pages:price.md', locales: ['pl'], cause: CAUSES.stale },
        { unit: 'pages:price.md', locales: ['xx'], cause: CAUSES.missing },
        { unit: 'copy:/fitButton', locales: ['pl', 'xx'], cause: CAUSES.missing },
        { unit: 'pages:only.md', locales: ['pl'], cause: CAUSES.twin },
      ],
      warnings: [],
    });
    const noLock = await runCheck(configOf(root), { noLock: true });
    assert.deepEqual(noLock.errors.map((problem) => problem.cause.split(',')[0]), ['missing', 'missing', 'twin']);
  } finally {
    removeProject(root);
  }
});

test('edited: a hand edit after the lock is a warning, never an error', async () => {
  const root = smallProject();
  try {
    cli(root, 'lock', '--all', '--all', '--date', '2026-12-01');
    writeFile(root, 'docs/pl/price.md', HAND_EDIT);
    assert.deepEqual(await runCheck(configOf(root)), {
      errors: [],
      warnings: [{ unit: 'pages:price.md', locales: ['pl'], cause: CAUSES.edited }],
    });
    assert.deepEqual(cli(root, 'check'), {
      code: 0,
      out: lines('i18n check: 1 problems', `  pages:price.md [pl]: ${CAUSES.edited}`),
      err: '',
    });
    writeFile(root, 'docs/price.md', NEW_EN);
    const both = await runCheck(configOf(root));
    assert.deepEqual(both.errors, [{ unit: 'pages:price.md', locales: ['pl', 'xx'], cause: CAUSES.stale }]);
    assert.deepEqual(both.warnings, [{ unit: 'pages:price.md', locales: ['pl'], cause: CAUSES.edited }]);
  } finally {
    removeProject(root);
  }
});

test('status: a hand edit shows as edited, a stale unit says whether git can read the old English', () => {
  const root = smallProject();
  try {
    cli(root, 'lock', '--all', '--all', '--date', '2026-12-01');
    writeFile(root, 'docs/pl/price.md', HAND_EDIT);
    assert.deepEqual(cli(root, 'status'), {
      code: 0,
      out: lines(
        'i18n status: 2 units, 2 locales',
        '  pages:price.md [pl]: edited',
        '  pages:price.md [xx]: ok',
        '  copy:/fitButton [pl, xx]: ok',
      ),
      err: '',
    });
    writeFile(root, 'docs/price.md', NEW_EN);
    assert.equal(cli(root, 'status').out, lines(
      'i18n status: 2 units, 2 locales',
      '  pages:price.md [pl]: stale (the old English is not readable from git), edited',
      '  pages:price.md [xx]: stale (the old English is not readable from git)',
      '  copy:/fitButton [pl, xx]: ok',
    ));
    writeFile(root, 'docs/price.md', SMALL['docs/price.md']);
    gitInit(root);
    writeFile(root, 'docs/price.md', NEW_EN);
    assert.equal(cli(root, 'status').out, lines(
      'i18n status: 2 units, 2 locales',
      '  pages:price.md [pl]: stale (the old English is readable from git), edited',
      '  pages:price.md [xx]: stale (the old English is readable from git)',
      '  copy:/fitButton [pl, xx]: ok',
    ));
    const rows = JSON.parse(cli(root, 'status', '--json').out);
    assert.deepEqual(rows, [
      { unit: 'pages:price.md', locale: 'pl', states: ['stale', 'edited'], oldEnglishReadable: true },
      { unit: 'pages:price.md', locale: 'xx', states: ['stale'], oldEnglishReadable: true },
      { unit: 'copy:/fitButton', locale: 'pl', states: ['ok'], oldEnglishReadable: null },
      { unit: 'copy:/fitButton', locale: 'xx', states: ['ok'], oldEnglishReadable: null },
    ]);
  } finally {
    removeProject(root);
  }
});

test('orphan: a lock entry for a unit that no longer exists', async () => {
  const root = smallProject();
  try {
    cli(root, 'lock', '--all', '--all', '--date', '2026-12-01');
    const lock = readLockFile(root);
    lock.units['pages:gone.md'] = { pl: lock.units['pages:price.md'].pl };
    lock.units['pages:price.md'].de = lock.units['pages:price.md'].pl;
    writeFile(root, 'i18n/i18n.lock.json', lock);
    assert.deepEqual(await runCheck(configOf(root)), {
      errors: [
        { unit: 'pages:gone.md', locales: ['pl'], cause: CAUSES.orphan },
        { unit: 'pages:price.md', locales: ['de'], cause: CAUSES.orphan },
      ],
      warnings: [],
    });
    assert.deepEqual(await runCheck(configOf(root), { noLock: true }), OK);
    assert.equal(cli(root, 'status').out, lines(
      'i18n status: 2 units, 2 locales',
      '  pages:price.md [pl, xx]: ok',
      '  copy:/fitButton [pl, xx]: ok',
      '  pages:gone.md [pl]: orphan',
      '  pages:price.md [de]: orphan',
    ));
    assert.deepEqual(cli(root, 'lock', 'pages:price.md', '--all', '--prune', '--date', '2026-12-01'),
      { code: 0, out: lines('i18n lock: 2 locked, 0 skipped (missing), 2 pruned'), err: '' });
    const pruned = readLockFile(root);
    assert.deepEqual(Object.keys(pruned.units), ['copy:/fitButton', 'pages:price.md']);
    assert.deepEqual(Object.keys(pruned.units['pages:price.md']), ['pl', 'xx']);
    assert.deepEqual(await runCheck(configOf(root)), OK);
  } finally {
    removeProject(root);
  }
});

test('lock: refuses a unit with a check error and leaves the lock file byte-identical', () => {
  const root = smallProject();
  try {
    cli(root, 'lock', '--all', '--all', '--date', '2026-12-01');
    const before = readFileSync(lockOf(root));
    writeFile(root, 'docs/pl/price.md', lines('---', 'title: Cennik', '---', '', '450 EUR rocznie za produkt, dla dowolnej liczby użytkowników.'));
    assert.deepEqual(cli(root, 'lock', 'pages:price.md', 'pl', '--date', '2026-12-02'), {
      code: 1,
      out: lines(
        'i18n lock: refused, the check reports errors; the lock file is unchanged',
        '  pages:price.md [pl]: number 490 of the English is missing',
        '  pages:price.md [pl]: number 450 is not in the English',
      ),
      err: '',
    });
    assert.deepEqual(readFileSync(lockOf(root)), before);
    rmSync(lockOf(root));
    assert.equal(cli(root, 'lock', '--all', '--all').code, 1);
    assert.equal(existsSync(lockOf(root)), false);
  } finally {
    removeProject(root);
  }
});

test('lock: skips a unit with no translation and lists it', () => {
  const root = smallProject({ 'copy/xx.json': {} });
  try {
    assert.deepEqual(cli(root, 'lock', '--all', '--all', '--date', '2026-12-01'), {
      code: 0,
      out: lines('i18n lock: 3 locked, 1 skipped (missing), 0 pruned', '  copy:/fitButton [xx]: missing, skipped'),
      err: '',
    });
    assert.deepEqual(Object.keys(readLockFile(root).units['copy:/fitButton']), ['pl']);
  } finally {
    removeProject(root);
  }
});

test("lock: the unit's own lock state is never a reason to refuse", async () => {
  const root = smallProject();
  try {
    assert.equal(cli(root, 'check').code, 1);
    assert.deepEqual(cli(root, 'lock', 'pages:price.md', 'pl', '--date', '2026-12-01'),
      { code: 0, out: lines('i18n lock: 1 locked, 0 skipped (missing), 0 pruned'), err: '' });
    cli(root, 'lock', '--all', '--all', '--date', '2026-12-01');
    writeFile(root, 'docs/price.md', NEW_EN);
    assert.equal(cli(root, 'check').code, 1);
    assert.equal(cli(root, 'lock', '--all', '--all', '--date', '2026-12-02').code, 0);
    assert.equal(cli(root, 'check').code, 0);
    writeFile(root, 'docs/pl/price.md', HAND_EDIT);
    assert.equal(cli(root, 'lock', 'pages:price.md', 'pl', '--by', 'human', '--reviewed', 'owner', '--date', '2026-12-03').code, 0);
    const entry = readLockFile(root).units['pages:price.md'].pl;
    assert.deepEqual([entry.by, entry.reviewed, entry.date, entry.from, entry.target],
      ['human', 'owner', '2026-12-03', sha256(NEW_EN), sha256(HAND_EDIT)]);
    assert.deepEqual(await runCheck(configOf(root)), OK);
  } finally {
    removeProject(root);
  }
});

test('confirm: an English edit with no change of meaning makes the translations fresh without touching them', async () => {
  const root = smallProject();
  try {
    cli(root, 'lock', '--all', '--all', '--date', '2026-12-01');
    const files = ['docs/pl/price.md', 'docs/xx/price.md', 'copy/pl.json', 'copy/xx.json'];
    const before = files.map((rel) => readFileSync(join(root, rel), 'utf8'));
    const typo = lines('---', 'title: Pricing', '---', '', 'EUR 490 a year per product; for any number of users.');
    writeFile(root, 'docs/price.md', typo);
    assert.deepEqual((await runCheck(configOf(root))).errors, [{ unit: 'pages:price.md', locales: ['pl', 'xx'], cause: CAUSES.stale }]);
    assert.deepEqual(cli(root, 'confirm', 'pages:price.md', '--reason', 'punctuation', '--date', '2026-12-04'),
      { code: 0, out: lines('i18n confirm: 2 confirmed, 0 skipped (no lock entry)'), err: '' });
    assert.deepEqual(await runCheck(configOf(root)), OK);
    assert.deepEqual(files.map((rel) => readFileSync(join(root, rel), 'utf8')), before);
    assert.deepEqual(readLockFile(root).units['pages:price.md'].xx, {
      by: 'machine',
      confirmed: 'punctuation',
      date: '2026-12-04',
      from: sha256(typo),
      fromBlob: gitBlob(typo),
      reviewed: 'agent',
      target: sha256(SMALL['docs/xx/price.md']),
      targetBlob: gitBlob(SMALL['docs/xx/price.md']),
    });

    const lock = readLockFile(root);
    delete lock.units['copy:/fitButton'].pl;
    writeFile(root, 'i18n/i18n.lock.json', lock);
    assert.deepEqual(cli(root, 'confirm', 'copy:/fitButton', '--reason', 'a typo', '--locales', 'pl,xx', '--date', '2026-12-04'), {
      code: 0,
      out: lines('i18n confirm: 1 confirmed, 1 skipped (no lock entry)', '  copy:/fitButton [pl]: no lock entry, skipped'),
      err: '',
    });
    assert.deepEqual(cli(root, 'confirm', 'pages:nope.md', '--reason', 'a typo'),
      { code: 1, out: lines('i18n confirm: no unit pages:nope.md'), err: '' });
    assert.deepEqual(cli(root, 'confirm', 'pages:price.md', '--reason', 'a typo', '--locales', 'de'),
      { code: 1, out: lines('i18n confirm: no locale de in the targets'), err: '' });
  } finally {
    removeProject(root);
  }
});

test('runCheck: merges locales in the order of the targets and puts errors before warnings', async () => {
  const root = smallProject({ 'i18n/config.json': { ...SMALL_CONFIG, targets: ['xx', 'pl'] } });
  try {
    cli(root, 'lock', 'pages:price.md', '--all', '--date', '2026-12-01');
    writeFile(root, 'docs/pl/price.md', HAND_EDIT);
    const result = await runCheck(configOf(root));
    assert.deepEqual(result, {
      errors: [{ unit: 'copy:/fitButton', locales: ['xx', 'pl'], cause: CAUSES.unlocked }],
      warnings: [{ unit: 'pages:price.md', locales: ['pl'], cause: CAUSES.edited }],
    });
    assert.equal(formatReport(result) + '\n', lines(
      'i18n check: 2 problems',
      `  copy:/fitButton [xx, pl]: ${CAUSES.unlocked}`,
      `  pages:price.md [pl]: ${CAUSES.edited}`,
    ));
    assert.deepEqual(await runCheck(configOf(root), { unit: 'pages:price.md', locale: 'xx' }), OK);
    assert.equal(formatReport(OK), 'i18n check: ok');
    await assert.rejects(runCheck(configOf(root), { unit: 'pages:nope.md' }), { message: `${configOf(root)}: no unit pages:nope.md` });
    await assert.rejects(runCheck(configOf(root), { locale: 'de' }), { message: `${configOf(root)}: no locale de in the targets` });
  } finally {
    removeProject(root);
  }
});

test('runCheck: a config it cannot read throws an Error naming the file', async () => {
  const root = makeProject({ 'i18n/config.json': '{ not json' });
  const file = configOf(root);
  const cwd = process.cwd();
  try {
    await assert.rejects(runCheck(file), (error) => error instanceof Error && error.message.startsWith(`${file}: the config is not JSON (`));
    await assert.rejects(runCheck(join(root, 'nope.json')), { message: `${join(root, 'nope.json')}: cannot read the config (ENOENT)` });
    process.chdir(root);
    await assert.rejects(runCheck(join('i18n', 'config.json')), (error) => error.message.startsWith(`${file}: the config is not JSON (`));
  } finally {
    process.chdir(cwd);
    removeProject(root);
  }
});
```

- [ ] **Step 2: Write the failing tests, `tools/i18n/test/args.test.mjs`**

```js
// Tests of the command line: the argument parser and the exit codes (spec 0019, "Commands"; the plan's CLI interface).
import test from 'node:test';
import assert from 'node:assert/strict';
import { join } from 'node:path';
import { parseArgs, UsageError } from '../lib/args.mjs';
import { CAUSES } from '../lib/status.mjs';
import { smallProject, removeProject, runCli, lines } from './helpers.mjs';

test('args: --config before or after the command, usage errors', () => {
  assert.deepEqual(parseArgs(['--config', 'i18n/config.json', 'check', '--locale', 'pl']),
    { command: 'check', config: 'i18n/config.json', positionals: [], flags: {}, values: { locale: 'pl' } });
  assert.deepEqual(parseArgs(['check', '--no-lock', '--json', '--config', 'i18n/config.json']),
    { command: 'check', config: 'i18n/config.json', positionals: [], flags: { 'no-lock': true, json: true }, values: {} });
  assert.deepEqual(parseArgs(['lock', '--all', '--all', '--by', 'human', '--reviewed', 'owner', '--prune', '--config', 'c.json']),
    { command: 'lock', config: 'c.json', positionals: ['--all', '--all'], flags: { prune: true }, values: { by: 'human', reviewed: 'owner' } });
  assert.deepEqual(parseArgs(['confirm', 'pages:a.md', '--reason', 'a typo', '--locales', 'pl,de', '--date', '2026-12-04', '--config', 'c.json']),
    { command: 'confirm', config: 'c.json', positionals: ['pages:a.md'], flags: {}, values: { reason: 'a typo', locales: 'pl,de', date: '2026-12-04' } });
  assert.deepEqual(parseArgs(['context', 'copy:/headline', 'pl', '--config', 'c.json']),
    { command: 'context', config: 'c.json', positionals: ['copy:/headline', 'pl'], flags: {}, values: {} });
  const cases = [
    [[], 'no command'],
    [['--config'], '--config needs a path'],
    [['status'], '--config is required'],
    [['translate', '--config', 'c.json'], 'unknown command translate'],
    [['status', '--unit', 'x', '--config', 'c.json'], 'unknown option --unit for status'],
    [['check', '--unit', '--config', 'c.json'], '--unit needs a value'],
    [['context', 'pages:a.md', '--config', 'c.json'], 'context takes 2 positional arguments, got 1'],
    [['confirm', 'pages:a.md', '--config', 'c.json'], 'confirm needs --reason'],
    [['lock', '--all', '--all', '--by', 'robot', '--config', 'c.json'], '--by must be machine or human'],
    [['lock', '--all', '--all', '--reviewed', 'nobody', '--config', 'c.json'], '--reviewed must be agent, owner, human or none'],
    [['lock', '--all', '--all', '--date', '2026-13-01', '--config', 'c.json'], '--date must be YYYY-MM-DD'],
    [['confirm', 'pages:a.md', '--reason', 'x', '--date', '2026-12-1', '--config', 'c.json'], '--date must be YYYY-MM-DD'],
  ];
  for (const [argv, message] of cases) {
    assert.throws(() => parseArgs(argv), (error) => error instanceof UsageError && error.message === message, argv.join(' '));
  }
});

test('cli: exit 0 on ok, 1 on an error, 2 on a usage error', () => {
  const root = smallProject();
  const config = join(root, 'i18n', 'config.json');
  try {
    assert.deepEqual(runCli(['--config', config, 'check', '--no-lock']), { code: 0, out: lines('i18n check: ok'), err: '' });
    assert.deepEqual(runCli(['check', '--config', config]), {
      code: 1,
      out: lines('i18n check: 2 problems', `  pages:price.md [pl, xx]: ${CAUSES.unlocked}`, `  copy:/fitButton [pl, xx]: ${CAUSES.unlocked}`),
      err: '',
    });
    const json = runCli(['check', '--json', '--config', config]);
    assert.equal(json.code, 1);
    assert.deepEqual(JSON.parse(json.out), [
      { level: 'error', unit: 'pages:price.md', locales: ['pl', 'xx'], cause: CAUSES.unlocked },
      { level: 'error', unit: 'copy:/fitButton', locales: ['pl', 'xx'], cause: CAUSES.unlocked },
    ]);
    assert.equal(runCli(['status', '--config', config]).code, 0);
    assert.deepEqual(runCli(['check', '--unit', 'pages:nope.md', '--config', config]),
      { code: 1, out: lines('i18n check: no unit pages:nope.md'), err: '' });
    const usage = runCli(['check', '--unit']);
    assert.equal(usage.code, 2);
    assert.equal(usage.out, '');
    assert.ok(usage.err.startsWith('i18n: --config is required\nusage: node tools/i18n/cli.mjs <command> --config <path> [options]\n'));
    const missing = join(root, 'nope.json');
    assert.deepEqual(runCli(['status', '--config', missing]),
      { code: 2, out: '', err: lines(`i18n: ${missing}: cannot read the config (ENOENT)`) });
  } finally {
    removeProject(root);
  }
});
```

- [ ] **Step 3: Run the tests to see them fail**

```bash
node --test tools/i18n/test/*.test.mjs
```

Expected: FAIL, the summary ends with `ℹ pass 35`, `ℹ fail 2`: both new files fail to load (`Cannot find module` for
`lib/lock.mjs` and `lib/args.mjs`); the 35 tests of Tasks 1 to 3 still pass.

- [ ] **Step 4: Implement `tools/i18n/lib/kb.mjs` (the glossaries)**

```js
// The knowledge base of spec 0019 ("The knowledge base"): the shared layer is config.kb (the kit's kb/ folder for the site), the
// project layer sits beside the config. A missing shared file reads as empty; a glossary the config names must exist.
import { existsSync } from 'node:fs';
import { join } from 'node:path';
import { readText } from './text.mjs';
import { LOCALE } from './config.mjs';

function readGlossary(file) {
  let raw;
  try {
    raw = JSON.parse(readText(file));
  } catch (error) {
    throw new Error(`${file}: the glossary is not JSON (${error.message})`);
  }
  if (raw === null || typeof raw !== 'object' || Array.isArray(raw)) throw new Error(`${file}: the glossary must be a JSON object`);
  for (const key of Object.keys(raw)) if (key !== 'keep' && key !== 'terms') throw new Error(`${file}: unknown key "${key}"`);
  const keep = raw.keep ?? [];
  const terms = raw.terms ?? [];
  if (!Array.isArray(keep) || !keep.every((term) => typeof term === 'string' && term !== '')) {
    throw new Error(`${file}: "keep" must be a list of non-empty strings`);
  }
  if (!Array.isArray(terms)) throw new Error(`${file}: "terms" must be a list`);
  terms.forEach((term, index) => {
    if (term === null || typeof term !== 'object' || Array.isArray(term)) throw new Error(`${file}: term ${index + 1} must be a JSON object`);
    if (typeof term.en !== 'string' || term.en === '') throw new Error(`${file}: term ${index + 1} needs a non-empty "en"`);
    for (const [key, value] of Object.entries(term)) {
      if (key === 'en') continue;
      if (key !== 'why' && !LOCALE.test(key)) throw new Error(`${file}: term "${term.en}": unknown key "${key}"`);
      if (typeof value !== 'string' || value === '') throw new Error(`${file}: term "${term.en}": "${key}" must be a non-empty string`);
    }
  });
  return { keep, terms };
}

// The shared glossary, then the project's: keep lists are joined in order; a project term with the same en replaces the shared
// one in its place. A term names only the locales it has a translation for.
export function loadGlossaries(config) {
  const layers = [];
  if (config.kb) {
    const shared = join(config.kb, 'glossary.json');
    if (existsSync(shared)) layers.push(readGlossary(shared));
  }
  if (config.glossary) {
    if (!existsSync(config.glossary)) throw new Error(`${config.file}: the glossary ${config.glossary} does not exist`);
    layers.push(readGlossary(config.glossary));
  }
  const keep = [];
  const terms = [];
  for (const layer of layers) {
    for (const term of layer.keep) if (!keep.includes(term)) keep.push(term);
    for (const term of layer.terms) {
      const index = terms.findIndex((known) => known.en === term.en);
      if (index === -1) terms.push(term);
      else terms[index] = term;
    }
  }
  return { keep, terms };
}

// The preferred terms of one locale, for the warning of check 9's neighbour (spec "Warnings").
export function termsFor(glossary, locale) {
  return glossary.terms
    .filter((term) => typeof term[locale] === 'string')
    .map((term) => ({ en: term.en, translation: term[locale] }));
}
```

- [ ] **Step 5: Implement `tools/i18n/lib/lock.mjs`**

```js
// The lock of spec 0019 ("Hashes and the lock"). The file holds "version" first, then "units" with every key sorted, two-space
// indentation and a final newline, so that its diffs stay small. A missing lock file is an empty lock.
import { existsSync } from 'node:fs';
import { readText, writeText, sha256, gitBlob } from './text.mjs';

const isObject = (value) => value !== null && typeof value === 'object' && !Array.isArray(value);

export function readLock(file) {
  if (!existsSync(file)) return { version: 1, units: {} };
  let raw;
  try {
    raw = JSON.parse(readText(file));
  } catch (error) {
    throw new Error(`${file}: the lock is not JSON (${error.message})`);
  }
  if (!isObject(raw) || raw.version !== 1 || !isObject(raw.units) || !Object.values(raw.units).every(isObject)) {
    throw new Error(`${file}: the lock must be {"version": 1, "units": {...}}`);
  }
  return raw;
}

export function sortKeys(value) {
  if (Array.isArray(value)) return value.map(sortKeys);
  if (isObject(value)) return Object.fromEntries(Object.keys(value).sort().map((key) => [key, sortKeys(value[key])]));
  return value;
}

export function serialiseLock(lock) {
  return JSON.stringify({ version: lock.version, units: sortKeys(lock.units) }, null, 2) + '\n';
}

export function writeLock(file, lock) {
  writeText(file, serialiseLock(lock));
}

// For a catalog unit the texts are the strings and the file texts the whole catalogs (spec: "fromBlob ... of the whole files").
export function lockEntry({ englishText, englishFileText, translationText, translationFileText, by, reviewed, date }) {
  return {
    from: sha256(englishText),
    fromBlob: gitBlob(englishFileText),
    target: sha256(translationText),
    targetBlob: gitBlob(translationFileText),
    by,
    reviewed,
    date,
  };
}

export function getEntry(lock, unitId, locale) {
  return lock.units[unitId]?.[locale] ?? null;
}

export function setEntry(lock, unitId, locale, entry) {
  lock.units[unitId] ??= {};
  lock.units[unitId][locale] = entry;
}

export function removeEntry(lock, unitId, locale) {
  const unit = lock.units[unitId];
  if (!unit) return;
  delete unit[locale];
  if (Object.keys(unit).length === 0) delete lock.units[unitId];
}
```

- [ ] **Step 6: Implement `tools/i18n/lib/status.mjs`**

```js
// The states of spec 0019 ("Commands", status) and the causes of check 1. git is called here only, to read an old English text
// back by its blob id; without git, or with a blob git does not hold, the old English is "not readable".
import { execFileSync } from 'node:child_process';
import { normalise, sha256 } from './text.mjs';
import { getEntry } from './lock.mjs';
import { englishText, translationText, listTargetFiles, getPointer } from './units.mjs';

export const CAUSES = {
  missing: 'missing, no translation',
  unlocked: 'unlocked, a translation with no lock entry (run i18n lock once the check passes)',
  stale: 'stale, the English changed after the translation (run /translate, or i18n confirm for a typo)',
  edited: 'edited, the translation changed after its lock entry (a warning: run /translate learn, then i18n lock)',
  orphan: 'orphan, a lock entry for a unit that no longer exists (run i18n lock --all --all --prune)',
  twin: 'twin, a translation with no English twin (the page exists only in this language)',
};

export function gitReadBlob(root, blob) {
  try {
    return execFileSync('git', ['cat-file', 'blob', blob], { cwd: root, encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'] });
  } catch {
    return null;
  }
}

// The English a lock entry was made from: the document, or the string at the unit's pointer in the old catalog.
export function oldEnglish(project, unit, entry) {
  if (!entry) return null;
  const text = gitReadBlob(project.config.root, entry.fromBlob);
  if (text === null) return null;
  if (unit.set.kind === 'document') return normalise(text);
  try {
    const found = getPointer(JSON.parse(normalise(text)), unit.key);
    return found.found && typeof found.value === 'string' ? found.value : null;
  } catch {
    return null;
  }
}

export function unitStates(project, unit, locale) {
  const { config, cache, lock } = project;
  const translation = translationText(config, cache, unit, locale);
  if (translation === null) return ['missing'];
  const entry = getEntry(lock, unit.id, locale);
  if (!entry) return ['unlocked'];
  const states = [];
  if (entry.from !== sha256(englishText(config, cache, unit))) states.push('stale');
  if (entry.target !== sha256(translation)) states.push('edited');
  return states.length ? states : ['ok'];
}

// Lock entries for a unit that no longer exists, or for a locale that is no longer a target; in sorted order.
export function orphanEntries(project) {
  const out = [];
  for (const id of Object.keys(project.lock.units).sort()) {
    for (const locale of Object.keys(project.lock.units[id]).sort()) {
      if (!project.byId.has(id) || !project.config.targets.includes(locale)) out.push({ unit: id, locale });
    }
  }
  return out;
}

// Target files of a document set with no English file of the same path.
export function twinlessTargets(project) {
  const { config } = project;
  const out = [];
  for (const set of config.sets) {
    if (set.kind !== 'document') continue;
    const english = new Set(project.units.filter((unit) => unit.set === set).map((unit) => unit.key));
    for (const locale of config.targets) {
      for (const rel of listTargetFiles(config, set, locale)) if (!english.has(rel)) out.push({ unit: `${set.name}:${rel}`, locale });
    }
  }
  return out;
}

export function statusRows(project) {
  const rows = [];
  for (const unit of project.units) {
    for (const locale of project.config.targets) {
      const states = unitStates(project, unit, locale);
      const readable = states.includes('stale') ? oldEnglish(project, unit, getEntry(project.lock, unit.id, locale)) !== null : null;
      rows.push({ unit: unit.id, locale, states, oldEnglishReadable: readable });
    }
  }
  for (const orphan of orphanEntries(project)) rows.push({ ...orphan, states: ['orphan'], oldEnglishReadable: null });
  return rows;
}

// Rows with the same unit and cause become one, in the order they first appear; their locales follow `order`, others last.
export function mergeLocales(rows, order) {
  const rank = (locale) => (order.includes(locale) ? order.indexOf(locale) : order.length);
  const merged = new Map();
  for (const row of rows) {
    const key = row.unit + '\n' + row.cause;
    if (!merged.has(key)) merged.set(key, { unit: row.unit, locales: [], cause: row.cause });
    const item = merged.get(key);
    if (!item.locales.includes(row.locale)) item.locales.push(row.locale);
  }
  const out = [...merged.values()];
  for (const item of out) item.locales.sort((a, b) => rank(a) - rank(b));
  return out;
}

export function formatStatus(project, rows) {
  const { config } = project;
  const describe = (row) => row.states
    .map((state) => (state === 'stale' ? `stale (the old English is ${row.oldEnglishReadable ? 'readable' : 'not readable'} from git)` : state))
    .join(', ');
  const merged = mergeLocales(rows.map((row) => ({ unit: row.unit, locale: row.locale, cause: describe(row) })), [config.source, ...config.targets]);
  return [
    `i18n status: ${project.units.length} units, ${config.targets.length} locales`,
    ...merged.map((item) => `  ${item.unit} [${item.locales.join(', ')}]: ${item.cause}`),
  ].join('\n');
}
```

- [ ] **Step 7: Implement `tools/i18n/lib/project.mjs`**

```js
// One project opened once per command: the config, its units, the lock, the glossaries, and each document read once.
import { loadConfig } from './config.mjs';
import { createFileCache, listUnits } from './units.mjs';
import { readLock } from './lock.mjs';
import { loadGlossaries } from './kb.mjs';
import { readDocument } from './blocks.mjs';

export function openProject(configPath) {
  const config = loadConfig(configPath);
  const cache = createFileCache();
  const { units, problems } = listUnits(config, cache);
  const docs = new Map();
  const doc = (file) => {
    if (!docs.has(file)) {
      const text = cache.text(file);
      docs.set(file, text === null ? null : readDocument(text));
    }
    return docs.get(file);
  };
  return {
    config,
    cache,
    units,
    sourceProblems: problems,
    lock: readLock(config.lock),
    byId: new Map(units.map((unit) => [unit.id, unit])),
    doc,
    glossary: loadGlossaries(config),
  };
}
```

- [ ] **Step 8: Implement `tools/i18n/lib/api.mjs`**

```js
// The check of spec 0019 ("Checks"): check 1 from the states, checks 2 to 10 from lib/checks.mjs, merged by unit and cause.
// runCheck and formatReport are the interface the site's prebuild uses (plan 0019, "Interfaces between the kit and the site").
import { resolve } from 'node:path';
import { abs, targetOf } from './config.mjs';
import { englishFile, translationFile, englishText, translationText, rootRel } from './units.mjs';
import { checkDocument, checkString, checkCatalogShape } from './checks.mjs';
import { termsFor } from './kb.mjs';
import { CAUSES, unitStates, orphanEntries, twinlessTargets, mergeLocales } from './status.mjs';
import { openProject } from './project.mjs';

export function filterProblem(project, { unit, locale } = {}) {
  if (unit != null && !project.byId.has(unit)) return `no unit ${unit}`;
  if (locale != null && !project.config.targets.includes(locale)) return `no locale ${locale} in the targets`;
  return null;
}

// units and locales narrow the check (null: all). Orphans, twins and the catalog files belong to no single unit, so a unit
// filter leaves them out. noLock drops unlocked, stale, edited and orphans; skipMissing drops missing (for lock's refusal check).
export function collectProblems(project, { noLock = false, units = null, locales = null, skipMissing = false } = {}) {
  const { config, cache } = project;
  const raw = [];
  const add = (level, unit, locale, cause) => raw.push({ level, unit, locale, cause });
  const targets = locales ?? config.targets;
  const chosen = units === null ? project.units : project.units.filter((unit) => units.includes(unit.id));
  const whole = units === null;

  for (const problem of project.sourceProblems) if (whole || units.includes(problem.unit)) raw.push(problem);
  const unreadable = new Set();
  for (const unit of chosen) {
    if (unit.set.kind !== 'document') continue;
    const en = project.doc(englishFile(config, unit));
    if (!en.errors.length) continue;
    unreadable.add(unit.id);
    for (const error of en.errors) add('error', unit.id, config.source, `reader, line ${error.line} of the English cannot be placed: ${error.message}`);
  }

  for (const unit of chosen) {
    for (const locale of targets) {
      for (const state of unitStates(project, unit, locale)) {
        if (state === 'ok') continue;
        if (state === 'missing') {
          if (!skipMissing) add('error', unit.id, locale, CAUSES.missing);
        } else if (!noLock) {
          add(state === 'edited' ? 'warning' : 'error', unit.id, locale, CAUSES[state]);
        }
      }
    }
  }

  if (whole && !noLock) {
    for (const orphan of orphanEntries(project)) {
      if (locales === null || locales.includes(orphan.locale)) add('error', orphan.unit, orphan.locale, CAUSES.orphan);
    }
  }
  if (whole) {
    for (const twin of twinlessTargets(project)) if (targets.includes(twin.locale)) add('error', twin.unit, twin.locale, CAUSES.twin);
    for (const set of config.sets) {
      if (set.kind !== 'catalog') continue;
      const english = cache.json(abs(config, set.source)).value;
      for (const locale of targets) {
        const json = cache.json(abs(config, targetOf(set, locale)));
        if (!json.ok && json.missing) continue;
        if (!json.ok) add('error', set.name, locale, `catalog, the file cannot be read as JSON: ${json.message}`);
        else for (const cause of checkCatalogShape(english, json.value)) add('error', set.name, locale, cause);
      }
    }
  }

  for (const unit of chosen) {
    if (unreadable.has(unit.id)) continue;
    for (const locale of targets) {
      const translation = translationText(config, cache, unit, locale);
      if (translation === null) continue;
      const ctx = { set: unit.set, locale, keep: project.glossary.keep, terms: termsFor(project.glossary, locale) };
      let result;
      if (unit.set.kind === 'document') {
        const enFile = englishFile(config, unit);
        const trFile = translationFile(config, unit, locale);
        result = checkDocument(project.doc(enFile), project.doc(trFile), { ...ctx, enRel: rootRel(config, enFile), trRel: rootRel(config, trFile) });
      } else {
        result = checkString(englishText(config, cache, unit), translation, ctx);
      }
      for (const cause of result.errors) add('error', unit.id, locale, cause);
      for (const cause of result.warnings) add('warning', unit.id, locale, cause);
    }
  }

  const order = [config.source, ...config.targets];
  return {
    errors: mergeLocales(raw.filter((problem) => problem.level === 'error'), order),
    warnings: mergeLocales(raw.filter((problem) => problem.level === 'warning'), order),
  };
}

export async function runCheck(configPath, options = {}) {
  const { noLock = false, unit = null, locale = null } = options;
  const project = openProject(resolve(configPath));
  const problem = filterProblem(project, { unit, locale });
  if (problem) throw new Error(`${project.config.file}: ${problem}`);
  return collectProblems(project, { noLock, units: unit === null ? null : [unit], locales: locale === null ? null : [locale] });
}

export function problemLine(problem) {
  return `  ${problem.unit} [${problem.locales.join(', ')}]: ${problem.cause}`;
}

// The spec's output: the count first ("problems" for any count), then errors, then warnings.
export function formatReport({ errors, warnings }) {
  const count = errors.length + warnings.length;
  if (count === 0) return 'i18n check: ok';
  return [`i18n check: ${count} problems`, ...errors.map(problemLine), ...warnings.map(problemLine)].join('\n');
}
```

- [ ] **Step 9: Implement `tools/i18n/lib/args.mjs`**

```js
// The arguments of the command line (spec 0019, "Commands"). --config may stand before or after the command; --all is a positional.
export class UsageError extends Error {}

export const USAGE = [
  'usage: node tools/i18n/cli.mjs <command> --config <path> [options]',
  '  status [--json]',
  '  check [--json] [--unit <unit>] [--locale <locale>] [--no-lock]',
  '  context <unit> <locale>',
  '  lock <unit or --all> <locale or --all> [--by machine|human] [--reviewed agent|owner|human|none] [--date YYYY-MM-DD] [--prune]',
  '  confirm <unit> --reason "<text>" [--locales a,b] [--date YYYY-MM-DD]',
  '  remember [--locale <locale>]',
].join('\n');

export const COMMANDS = {
  status: { positionals: 0, flags: ['json'], values: [] },
  check: { positionals: 0, flags: ['json', 'no-lock'], values: ['unit', 'locale'] },
  context: { positionals: 2, flags: [], values: [] },
  lock: { positionals: 2, flags: ['prune'], values: ['by', 'reviewed', 'date'] },
  confirm: { positionals: 1, flags: [], values: ['reason', 'locales', 'date'], required: ['reason'] },
  remember: { positionals: 0, flags: [], values: ['locale'] },
};

const BY = ['machine', 'human'];
const REVIEWED = ['agent', 'owner', 'human', 'none'];

function isDate(text) {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(text)) return false;
  const date = new Date(text + 'T00:00:00Z');
  return !Number.isNaN(date.getTime()) && date.toISOString().slice(0, 10) === text;
}

export function parseArgs(argv) {
  const rest = [];
  let config = null;
  for (let i = 0; i < argv.length; i++) {
    if (argv[i] !== '--config') {
      rest.push(argv[i]);
      continue;
    }
    const value = argv[i + 1];
    if (value === undefined || value === '' || value.startsWith('--')) throw new UsageError('--config needs a path');
    config = value;
    i++;
  }
  if (rest.length === 0) throw new UsageError('no command');
  const [command, ...args] = rest;
  if (!Object.hasOwn(COMMANDS, command)) throw new UsageError(`unknown command ${command}`);
  if (config === null) throw new UsageError('--config is required');
  const spec = COMMANDS[command];
  const positionals = [];
  const flags = {};
  const values = {};
  for (let i = 0; i < args.length; i++) {
    const arg = args[i];
    if (arg === '--all' || !arg.startsWith('--')) {
      positionals.push(arg);
      continue;
    }
    const name = arg.slice(2);
    if (spec.flags.includes(name)) {
      flags[name] = true;
    } else if (spec.values.includes(name)) {
      const value = args[i + 1];
      if (value === undefined || value.startsWith('--')) throw new UsageError(`--${name} needs a value`);
      values[name] = value;
      i++;
    } else {
      throw new UsageError(`unknown option --${name} for ${command}`);
    }
  }
  if (positionals.length !== spec.positionals) {
    throw new UsageError(`${command} takes ${spec.positionals} positional arguments, got ${positionals.length}`);
  }
  for (const name of spec.required ?? []) if (!(name in values)) throw new UsageError(`${command} needs --${name}`);
  if ('by' in values && !BY.includes(values.by)) throw new UsageError('--by must be machine or human');
  if ('reviewed' in values && !REVIEWED.includes(values.reviewed)) throw new UsageError('--reviewed must be agent, owner, human or none');
  if ('date' in values && !isDate(values.date)) throw new UsageError('--date must be YYYY-MM-DD');
  return { command, config, positionals, flags, values };
}
```

- [ ] **Step 10: Implement `tools/i18n/lib/commands.mjs`**

```js
// The commands status, check, lock and confirm (spec 0019, "Commands"). Each returns { code, out }; cli.mjs prints out.
import { sha256, gitBlob } from './text.mjs';
import { englishFile, translationFile, englishText, translationText } from './units.mjs';
import { writeLock, lockEntry, getEntry, setEntry, removeEntry } from './lock.mjs';
import { statusRows, formatStatus, orphanEntries, mergeLocales } from './status.mjs';
import { collectProblems, formatReport, problemLine, filterProblem } from './api.mjs';

export function today() {
  return new Date().toISOString().slice(0, 10);
}

const order = (config) => [config.source, ...config.targets];

export function runStatus(project, { flags }) {
  const rows = statusRows(project);
  return { code: 0, out: flags.json ? JSON.stringify(rows, null, 2) : formatStatus(project, rows) };
}

export function runCheckCommand(project, { flags, values }) {
  const problem = filterProblem(project, values);
  if (problem) return { code: 1, out: `i18n check: ${problem}` };
  const result = collectProblems(project, {
    noLock: Boolean(flags['no-lock']),
    units: values.unit === undefined ? null : [values.unit],
    locales: values.locale === undefined ? null : [values.locale],
  });
  const code = result.errors.length ? 1 : 0;
  if (!flags.json) return { code, out: formatReport(result) };
  const list = [
    ...result.errors.map((item) => ({ level: 'error', ...item })),
    ...result.warnings.map((item) => ({ level: 'warning', ...item })),
  ];
  return { code, out: JSON.stringify(list, null, 2) };
}

// Locks every unit and locale that has a translation; refuses, and writes nothing, when check --no-lock reports an error for one
// of them. The lock state of a unit (unlocked, stale, edited) is never a reason to refuse: noLock leaves it out.
export function runLock(project, { positionals, flags, values }) {
  const { config, cache, lock } = project;
  const [unitArg, localeArg] = positionals;
  const problem = filterProblem(project, { unit: unitArg === '--all' ? null : unitArg, locale: localeArg === '--all' ? null : localeArg });
  if (problem) return { code: 1, out: `i18n lock: ${problem}` };
  const units = unitArg === '--all' ? project.units : [project.byId.get(unitArg)];
  const locales = localeArg === '--all' ? config.targets : [localeArg];
  const candidates = [];
  const skipped = [];
  for (const unit of units) {
    for (const locale of locales) {
      if (translationText(config, cache, unit, locale) === null) skipped.push({ unit: unit.id, locale, cause: 'missing, skipped' });
      else candidates.push({ unit, locale });
    }
  }
  const check = collectProblems(project, {
    noLock: true,
    skipMissing: true,
    units: [...new Set(candidates.map((candidate) => candidate.unit.id))],
    locales,
  });
  if (check.errors.length) {
    return { code: 1, out: ['i18n lock: refused, the check reports errors; the lock file is unchanged', ...check.errors.map(problemLine)].join('\n') };
  }
  const by = values.by ?? 'machine';
  const reviewed = values.reviewed ?? 'agent';
  const date = values.date ?? today();
  for (const { unit, locale } of candidates) {
    setEntry(lock, unit.id, locale, lockEntry({
      englishText: englishText(config, cache, unit),
      englishFileText: cache.text(englishFile(config, unit)),
      translationText: translationText(config, cache, unit, locale),
      translationFileText: cache.text(translationFile(config, unit, locale)),
      by,
      reviewed,
      date,
    }));
  }
  let pruned = 0;
  if (flags.prune) {
    for (const orphan of orphanEntries(project)) {
      removeEntry(lock, orphan.unit, orphan.locale);
      pruned++;
    }
  }
  writeLock(config.lock, lock);
  return {
    code: 0,
    out: [
      `i18n lock: ${candidates.length} locked, ${skipped.length} skipped (missing), ${pruned} pruned`,
      ...mergeLocales(skipped, order(config)).map(problemLine),
    ].join('\n'),
  };
}

// After an English edit that changes no meaning: from and fromBlob take the current English, the translation stays as it is.
export function runConfirm(project, { positionals, values }) {
  const { config, cache, lock } = project;
  const [unitId] = positionals;
  const locales = values.locales === undefined ? config.targets : values.locales.split(',').map((locale) => locale.trim()).filter(Boolean);
  for (const locale of [null, ...locales]) {
    const problem = filterProblem(project, { unit: unitId, locale });
    if (problem) return { code: 1, out: `i18n confirm: ${problem}` };
  }
  const unit = project.byId.get(unitId);
  const from = sha256(englishText(config, cache, unit));
  const fromBlob = gitBlob(cache.text(englishFile(config, unit)));
  const date = values.date ?? today();
  let confirmed = 0;
  const skipped = [];
  for (const locale of locales) {
    const entry = getEntry(lock, unit.id, locale);
    if (!entry) {
      skipped.push({ unit: unit.id, locale, cause: 'no lock entry, skipped' });
      continue;
    }
    setEntry(lock, unit.id, locale, { ...entry, from, fromBlob, confirmed: values.reason, date });
    confirmed++;
  }
  if (confirmed) writeLock(config.lock, lock);
  return {
    code: 0,
    out: [
      `i18n confirm: ${confirmed} confirmed, ${skipped.length} skipped (no lock entry)`,
      ...mergeLocales(skipped, order(config)).map(problemLine),
    ].join('\n'),
  };
}
```

- [ ] **Step 11: Implement `tools/i18n/cli.mjs`**

```js
#!/usr/bin/env node
// The command line of the i18n kit (spec 0019, "Commands"): node tools/i18n/cli.mjs <command> --config <path> [options].
// Exit 0, 1 on an error or a refusal, 2 on a usage error or a config it cannot read (the message goes to stderr).
import { parseArgs, UsageError, USAGE } from './lib/args.mjs';
import { openProject } from './lib/project.mjs';
import { runStatus, runCheckCommand, runLock, runConfirm } from './lib/commands.mjs';

const HANDLERS = {
  status: runStatus,
  check: runCheckCommand,
  lock: runLock,
  confirm: runConfirm,
};

try {
  const parsed = parseArgs(process.argv.slice(2));
  const project = openProject(parsed.config);
  const { code, out } = HANDLERS[parsed.command](project, parsed);
  process.stdout.write(out + '\n');
  process.exitCode = code;
} catch (error) {
  process.stderr.write(error instanceof UsageError ? `i18n: ${error.message}\n${USAGE}\n` : `i18n: ${error.message}\n`);
  process.exitCode = 2;
}
```

- [ ] **Step 12: Run the tests to see them pass**

```bash
node --test tools/i18n/test/*.test.mjs
```

Expected: PASS, the summary ends with `ℹ tests 48`, `ℹ pass 48`, `ℹ fail 0`.

- [ ] **Step 13: Teeth: a refused lock writes nothing (criterion 3)**

In `runLock`, move the line `writeLock(config.lock, lock);` and the `for (const { unit, locale } of candidates)` loop above it to just
before `if (check.errors.length) {`, run `node --test tools/i18n/test/lock.test.mjs`. Expected: FAIL in
`lock: refuses a unit with a check error and leaves the lock file byte-identical` (the bytes differ, and the lock file exists after
the second refusal). Restore the order.

- [ ] **Step 14: Teeth: `edited` is a warning (criterion 4)**

In `collectProblems`, change `add(state === 'edited' ? 'warning' : 'error', unit.id, locale, CAUSES[state]);` to
`add('error', unit.id, locale, CAUSES[state]);`, run `node --test tools/i18n/test/lock.test.mjs`. Expected: FAIL in
`edited: a hand edit after the lock is a warning, never an error` and in
`runCheck: merges locales in the order of the targets and puts errors before warnings`. Restore the line and run it again:
`ℹ pass 11`, `ℹ fail 0`.

- [ ] **Step 15: Commit**

```bash
git add tools/i18n/cli.mjs tools/i18n/lib/kb.mjs tools/i18n/lib/lock.mjs tools/i18n/lib/status.mjs tools/i18n/lib/project.mjs \
  tools/i18n/lib/api.mjs tools/i18n/lib/args.mjs tools/i18n/lib/commands.mjs tools/i18n/test/lock.test.mjs tools/i18n/test/args.test.mjs
git -c user.name=Alex -c user.email=mwppl123@gmail.com commit -m "feat: i18n kit lock, status and check commands"
```

### Task 5: Knowledge base and translation memory, CLI `context`, `remember`

**Files:**
- Create: `tools/i18n/lib/memory.mjs`, `tools/i18n/lib/context.mjs`, `tools/i18n/kb/glossary.json`, `tools/i18n/kb/lessons.md`,
  `tools/i18n/kb/style/pl.md`, `tools/i18n/kb/style/de.md`, `tools/i18n/kb/style/fr.md`, `tools/i18n/kb/style/es.md`,
  `tools/i18n/kb/style/uk.md`
- Modify: `tools/i18n/lib/kb.mjs` (one import line after `import { LOCALE } from './config.mjs';`, four functions appended at the
  end), `tools/i18n/cli.mjs` (replaced whole: two more handlers)
- Test: `tools/i18n/test/kb.test.mjs`
- Must not touch: anything outside `tools/i18n/`; the other files of Tasks 1 to 4 (a change needed there is a stop); no file under
  `tools/i18n/kb/memory/` may ever exist.

**Interfaces:**
- Consumes: `loadGlossaries`, `termsFor` (`lib/kb.mjs`); `termRegExp`, `escapeRegExp`, `bodyBlocks`, `prosePieces`,
  `textFrontMatterPairs`, `structureDifference`, `documentProse` (`lib/checks.mjs`); `englishFile`, `translationFile`, `englishText`,
  `translationText` (`lib/units.mjs`); `getEntry` (`lib/lock.mjs`); `unitStates`, `oldEnglish` (`lib/status.mjs`); `filterProblem`
  (`lib/api.mjs`); `readText`, `writeText` (`lib/text.mjs`); `readDocument` (`lib/blocks.mjs`); `loadConfig` (`lib/config.mjs`);
  `parseArgs` already accepts `context <unit> <locale>` and `remember [--locale x]` (Task 4); the helpers of `test/helpers.mjs`.
- Produces, for Tasks 6 and 7:
  - `lib/kb.mjs` adds `styleGuides(config, locale) -> string[]` (absolute paths of the files that exist: shared
    `<kb>/style/<locale>.md`, then project `<style>/<locale>.md`), `readLessons(file, locale) -> string[]` (the `- ` lines of the
    `## <locale>` section, without the `- `; a `null` or missing file gives `[]`), `lessonsFor(config, locale) -> string[]` (shared
    `<kb>/lessons.md`, then the config's `lessons`), `glossaryFor(glossary, locale, prose) -> { keep: string[], terms: { en, why,
    translation }[] }` (the kept terms that occur in the prose as check 9 finds them; the terms with a `locale` translation whose
    English occurs in the prose, case-insensitive; `why` is `null` when the term has none).
  - `lib/memory.mjs`: `FIELDS` (`['en', 'text', 'by', 'reviewed', 'project', 'date']`), `LETTER` (`/\p{L}/u`), `collapse(text)`,
    `memoryFile(folder, locale)`, `readMemory(folder, locale) -> Map<en, Pair>` (a `null` folder or a missing file is an empty map),
    `writeMemory(folder, locale, map)`, `mergePair(map, pair) -> 'added' | 'kept' | 'replaced'`, `blockPieces(block, set) -> string[]`,
    `alignedPairs(en, tr, set) -> [en, text][]`, `alignedSources(en, set) -> { line, en }[]`, `unitPairs(project, unit, locale) ->
    [en, text][]`, `runRemember(project, parsed) -> { code, out }`. `Pair = { en, text, by, reviewed, project, date }`.
  - `lib/context.mjs`: `cwdRel(file)`, `contextBundle(project, unit, locale) -> Bundle`, `runContext(project, parsed) -> { code, out }`.
    `Bundle` keys in this order: `unit`, `locale`, `kind`, `files { english, translation }` (cwd-relative posix paths), `states`,
    `english`, `englishThen` (only when `states` holds `stale`; `null` when git cannot read it back), `translation` (`null` when
    missing), `rules` (`{ frontMatter, props, linkBase }` for a document, `{ maxLength }` for a catalog), `glossary`, `style`
    (cwd-relative paths), `lessons`, `memory` (`[{ line, en, matches: [{ source, text, by, reviewed, project, date }] }]`, only the
    blocks or strings with a match; `source` is `project` or the cwd-relative `memoryFrom` folder; `line` is `null` for a catalog).
  - `cli.mjs`: the six commands. `context` and `remember` exit 1 with `i18n <command>: no unit <u>` or
    `i18n <command>: no locale <l> in the targets`; `remember` also exits 1 with `i18n remember: the config names no memory folder`.
  - `tools/i18n/kb/`: `glossary.json` (the spec's example), `lessons.md` (an empty section per new locale and `pl`), `style/<locale>.md`
    for `pl`, `de`, `fr`, `es`, `uk`.

Stop and report, instead of improvising, when: an expected output below does not come; a pair count in `memory: blocks pair by
position, with front matter and text props` differs (the alignment is then not the one Task 6's expected files assume); a style
guide would need a sentence in German, French, Spanish or Ukrainian beyond the quote marks and the address words the spec gives (the
guides are in English; Task 12's lessons settle the rest); a test needs a change in the files of Tasks 1 to 4 other than the two
named above.

- [ ] **Step 1: Write the failing tests, `tools/i18n/test/kb.test.mjs`**

```js
// Tests of the knowledge base, the translation memory, context and remember (spec 0019, "The knowledge base", "Commands").
// Temporary projects come from test/helpers.mjs; the CLI gets an absolute --config or runs with cwd set to the project, so no test
// depends on the cwd it was started from.
import test from 'node:test';
import assert from 'node:assert/strict';
import { existsSync, readFileSync, rmSync } from 'node:fs';
import { join } from 'node:path';
import { readText } from '../lib/text.mjs';
import { loadConfig } from '../lib/config.mjs';
import { readDocument } from '../lib/blocks.mjs';
import { loadGlossaries, termsFor, glossaryFor, styleGuides, lessonsFor } from '../lib/kb.mjs';
import { collapse, readMemory, writeMemory, mergePair, alignedPairs, alignedSources } from '../lib/memory.mjs';
import {
  KIT, FIXTURE, SMALL, SMALL_CONFIG, makeProject, smallProject, removeProject, runCli, writeFile, gitInit, listFiles, lines,
} from './helpers.mjs';

const NEW_EN = lines('---', 'title: Pricing', '---', '', 'EUR 490 a year per product, for any number of its users.');
const HAND_EDIT = lines('---', 'title: Cennik', '---', '', '490 EUR rocznie za produkt, dowolna liczba użytkowników.');
const configOf = (root) => join(root, 'i18n', 'config.json');
const cli = (root, ...args) => runCli([...args, '--config', configOf(root)]);
const LESSON = /^- \d{4}-\d{2}-\d{2} \([a-z0-9-]+\): .+\. Why: .+\.$/;
const SET = {
  name: 'pages', kind: 'document', source: 'docs', target: 'docs/{locale}', include: ['**/*.mdx'], exclude: [],
  frontMatter: ['title', 'description', 'hero.title'], props: { Card: ['title'] }, linkBase: '/Auth-Core/', maxLength: null,
};
const fixtureDoc = (...path) => readDocument(readText(join(FIXTURE, 'docs', ...path)));
const pairLine = (pair) => JSON.stringify(pair);

test('kb: the shared knowledge base holds no memory folder', () => {
  const kb = join(KIT, 'kb');
  assert.equal(existsSync(join(kb, 'memory')), false, 'tools/i18n/kb/memory must not exist: the translation memory is per project');
  assert.deepEqual(listFiles(kb).filter((rel) => rel.endsWith('.jsonl')), []);
});

test('kb: the shared knowledge base holds only the files of the kit', () => {
  const kb = join(KIT, 'kb');
  assert.deepEqual(listFiles(kb), ['glossary.json', 'lessons.md', 'style/de.md', 'style/es.md', 'style/fr.md', 'style/pl.md', 'style/uk.md']);
  const lessons = readText(join(kb, 'lessons.md')).split('\n');
  assert.deepEqual(lessons.filter((line) => line.startsWith('## ')), ['## pl', '## de', '## fr', '## es', '## uk']);
  for (const line of lessons.filter((row) => row.startsWith('- '))) assert.match(line, LESSON);
  const glossary = loadGlossaries({ file: 'the kit test', kb, glossary: null });
  for (const term of ['PostgreSQL', 'Docker', 'GitHub', 'JWT', 'JWKS', 'RS256']) assert.ok(glossary.keep.includes(term), term);
  assert.ok(glossary.terms.some((term) => term.en === 'sign-in'));
  // No sentence of the site: no block of the fixture's pages (copied from the site) appears in a file of kb/.
  const kbText = listFiles(kb).map((rel) => readText(join(kb, rel))).join('\n');
  for (const name of ['compare.mdx', 'index.mdx', 'pricing.mdx']) {
    for (const { en } of alignedSources(fixtureDoc(name), SET)) {
      if (en.split(' ').length >= 4) assert.equal(kbText.includes(en), false, `kb/ quotes a sentence of the site: ${en}`);
    }
  }
});

test('glossary: a project term replaces the shared one, keep lists are joined, a term may name only some locales', () => {
  const root = makeProject({
    'i18n/config.json': { ...SMALL_CONFIG, kb: 'kb' },
    'kb/glossary.json': {
      keep: ['PostgreSQL', 'Docker'],
      terms: [
        { en: 'sign-in', why: 'the act', pl: 'logowanie', xx: 'sign-in-xx' },
        { en: 'password', xx: 'password-xx' },
      ],
    },
    'i18n/glossary.json': {
      keep: ['Auth-Core', 'Docker'],
      terms: [
        { en: 'sign-in', pl: 'logowanie' },
        { en: 'company', why: 'the customer organisation', pl: 'firma' },
      ],
    },
    'other/config.json': { ...SMALL_CONFIG, glossary: 'i18n/missing.json' },
  });
  try {
    const glossary = loadGlossaries(loadConfig(configOf(root)));
    assert.deepEqual(glossary, {
      keep: ['PostgreSQL', 'Docker', 'Auth-Core'],
      terms: [
        { en: 'sign-in', pl: 'logowanie' },
        { en: 'password', xx: 'password-xx' },
        { en: 'company', why: 'the customer organisation', pl: 'firma' },
      ],
    });
    // The project's sign-in replaced the shared one whole: it has no xx, so xx keeps only password.
    assert.deepEqual(termsFor(glossary, 'xx'), [{ en: 'password', translation: 'password-xx' }]);
    assert.deepEqual(termsFor(glossary, 'pl'), [
      { en: 'sign-in', translation: 'logowanie' },
      { en: 'company', translation: 'firma' },
    ]);
    assert.deepEqual(glossaryFor(glossary, 'pl', 'Sign-In for every Company on PostgreSQL, with Dockerfile.'), {
      keep: ['PostgreSQL', 'Docker'],
      terms: [
        { en: 'sign-in', why: null, translation: 'logowanie' },
        { en: 'company', why: 'the customer organisation', translation: 'firma' },
      ],
    });
    assert.deepEqual(glossaryFor(glossary, 'xx', 'No terms here.'), { keep: [], terms: [] });
    const bare = loadConfig(join(root, 'other', 'config.json'));
    assert.throws(() => loadGlossaries(bare), /other[\\/]config\.json: the glossary .*missing\.json does not exist/);
  } finally {
    removeProject(root);
  }
});

test('style and lessons: shared then project, a missing folder or file is empty', () => {
  const root = makeProject({
    'i18n/config.json': { ...SMALL_CONFIG, kb: 'kb', style: 'i18n/style', lessons: 'i18n/lessons.md' },
    'kb/style/pl.md': lines('# Polish'),
    'i18n/style/pl.md': lines('# Polish, this project'),
    'kb/lessons.md': lines(
      '# Lessons', '', '## pl', '',
      '- 2026-11-20 (small): Put the currency after the amount. Why: a review finding.',
      '', '## xx', '',
      '- 2026-11-20 (small): Keep the English as it is. Why: xx is a pseudo-locale.',
    ),
    'i18n/lessons.md': lines('## pl', '- 2026-11-21 (small): Address the reader as Ty. Why: a review finding.'),
    'other/config.json': { ...SMALL_CONFIG, kb: 'nokb', style: 'nostyle', lessons: 'none.md' },
  });
  try {
    const config = loadConfig(configOf(root));
    assert.deepEqual(styleGuides(config, 'pl'), [join(root, 'kb', 'style', 'pl.md'), join(root, 'i18n', 'style', 'pl.md')]);
    assert.deepEqual(styleGuides(config, 'xx'), []);
    assert.deepEqual(lessonsFor(config, 'pl'), [
      '2026-11-20 (small): Put the currency after the amount. Why: a review finding.',
      '2026-11-21 (small): Address the reader as Ty. Why: a review finding.',
    ]);
    assert.deepEqual(lessonsFor(config, 'xx'), ['2026-11-20 (small): Keep the English as it is. Why: xx is a pseudo-locale.']);
    assert.deepEqual(lessonsFor(config, 'de'), []);
    const bare = loadConfig(join(root, 'other', 'config.json'));
    assert.deepEqual(styleGuides(bare, 'pl'), []);
    assert.deepEqual(lessonsFor(bare, 'pl'), []);
    assert.equal(readMemory(join(root, 'nomemory'), 'pl').size, 0);
    assert.equal(readMemory(null, 'pl').size, 0);
  } finally {
    removeProject(root);
  }
});

test('memory: a human pair beats a machine pair, the newer wins between equals, the file is sorted by en', () => {
  const nbsp = String.fromCharCode(0x202f);
  assert.equal(collapse('  One\tprice,\n  per product.  '), 'One price, per product.');
  assert.equal(collapse(`Yes${nbsp}!`), `Yes${nbsp}!`);
  const map = new Map();
  const pair = (text, by, reviewed, date) => ({ en: 'Security fixes.', text, by, reviewed, project: 'small', date });
  assert.equal(mergePair(map, pair('A', 'machine', 'agent', '2026-11-20')), 'added');
  assert.equal(mergePair(map, pair('A', 'machine', 'agent', '2026-11-20')), 'kept');
  assert.equal(mergePair(map, pair('B', 'machine', 'agent', '2026-11-25')), 'replaced');
  assert.equal(mergePair(map, pair('C', 'machine', 'agent', '2026-11-22')), 'kept');
  assert.equal(mergePair(map, pair('D', 'human', 'owner', '2026-11-01')), 'replaced');
  assert.equal(mergePair(map, pair('E', 'machine', 'agent', '2026-12-01')), 'kept');
  assert.equal(map.get('Security fixes.').text, 'D');
  assert.equal(mergePair(map, { en: 'Production use.', text: 'P', by: 'machine', reviewed: 'agent', project: 'small', date: '2026-11-20' }), 'added');
  const root = makeProject({});
  try {
    const folder = join(root, 'i18n', 'memory');
    writeMemory(folder, 'xx', new Map());
    assert.equal(existsSync(join(folder, 'xx.jsonl')), false);
    writeMemory(folder, 'xx', map);
    assert.equal(readFileSync(join(folder, 'xx.jsonl'), 'utf8'), lines(
      '{"en":"Production use.","text":"P","by":"machine","reviewed":"agent","project":"small","date":"2026-11-20"}',
      '{"en":"Security fixes.","text":"D","by":"human","reviewed":"owner","project":"small","date":"2026-11-01"}',
    ));
    assert.deepEqual(readMemory(folder, 'xx'), map);
    writeFile(root, 'bad/xx.jsonl', lines(pairLine({ en: 'A', text: 'B', by: 'machine', reviewed: 'agent', project: 'p', date: '2026-11-20' }), 'not json'));
    assert.throws(() => readMemory(join(root, 'bad'), 'xx'), /bad[\\/]xx\.jsonl: line 2 is not JSON/);
    writeFile(root, 'odd/xx.jsonl', lines('{"en":"A"}'));
    assert.throws(() => readMemory(join(root, 'odd'), 'xx'), /odd[\\/]xx\.jsonl: line 1 is not a memory pair/);
  } finally {
    removeProject(root);
  }
});

test('memory: blocks pair by position, with front matter and text props', () => {
  const en = fixtureDoc('pricing.mdx');
  const pl = fixtureDoc('pl', 'pricing.mdx');
  assert.deepEqual(alignedPairs(en, pl, SET), [
    ['Pricing', 'Cennik'],
    ['EUR 490 a year per product, what it covers, what is free, and how to buy.', '490 EUR rocznie za produkt, co obejmuje, co jest za darmo i jak kupić.'],
    ['One price per product, for any number of users.', 'Jedna cena za produkt, dla dowolnej liczby użytkowników.'],
    ['Free', 'Bezpłatnie'],
    ['- Development, testing and evaluation.', '- Development, testy i ocena.'],
    ['- A personal, non-commercial project in production.', '- Osobisty projekt bez celów komercyjnych, produkcyjnie.'],
    ['- A non-profit organisation or an educational institution, for non-commercial purposes.', '- Organizacja non-profit albo instytucja edukacyjna, w celach niekomercyjnych.'],
    ['- A company evaluating Auth-Core before buying.', '- Firma, która ocenia Auth-Core przed zakupem.'],
    ['Commercial', 'Komercyjnie'],
    ['**EUR 490** a year per product, net of VAT, flat, for any number of users.', '**490 EUR** netto rocznie za produkt, stała cena, dowolna liczba użytkowników.'],
    ['- Production use.', '- Użycie produkcyjne.'],
    ['- Security fixes.', '- Poprawki bezpieczeństwa.'],
    ['- Best-effort email support, with a reply usually within two working days.', '- Wsparcie mailowe w miarę możliwości, z odpowiedzią zwykle w ciągu dwóch dni roboczych.'],
    ['<div class="ac-buy"><LinkButton href="mailto:kontakt@toviq.pl">Write to buy</LinkButton></div>', '<div class="ac-buy"><LinkButton href="mailto:kontakt@toviq.pl">Napisz, aby kupić</LinkButton></div>'],
    [
      'A company running Auth-Core in production, even for internal use, needs the commercial licence. The [License](/Auth-Core/license/ "License") page explains the licence terms.',
      'Firma, która używa Auth-Core produkcyjnie, nawet wewnętrznie, potrzebuje licencji komercyjnej. Strona [Licencja](/Auth-Core/pl/license/ "Licencja") objaśnia warunki licencji.',
    ],
  ]);
  assert.deepEqual(alignedSources(en, SET).map((source) => source.line), [2, 3, 8, 11, 12, 13, 14, 15, 17, 18, 20, 21, 22, 24, 28]);
  // A block without a letter in the English (a row of numbers) gives no pair; a table separator gives nothing.
  const a = readDocument(lines('## Prices', '', '| 2026 | 490 |', '|---|---|', '| EUR | 490 |'));
  const b = readDocument(lines('## Prices (xx)', '', '| 2026 | 490 |', '|---|---|', '| EUR | 490 |'));
  assert.deepEqual(alignedPairs(a, b, SET), [['## Prices', '## Prices (xx)'], ['| EUR | 490 |', '| EUR | 490 |']]);
  assert.deepEqual(alignedSources(a, SET), [{ line: 1, en: '## Prices' }, { line: 5, en: '| EUR | 490 |' }]);
});

test('context: the bundle of a stale unit', () => {
  const root = makeProject({
    ...SMALL,
    'i18n/config.json': { ...SMALL_CONFIG, kb: 'kb', lessons: 'i18n/lessons.md', style: 'i18n/style', memoryFrom: ['other/memory'] },
    'kb/glossary.json': { keep: ['PostgreSQL', 'EUR'], terms: [{ en: 'sign-in', pl: 'logowanie' }] },
    'i18n/glossary.json': { keep: ['Auth-Core', 'Docker'], terms: [{ en: 'product', pl: 'produkt' }] },
    'kb/style/pl.md': lines('# Polish'),
    'i18n/style/pl.md': lines('# Polish, this project'),
    'kb/lessons.md': lines('## pl', '', '- 2026-11-20 (small): Put the currency after the amount. Why: a review finding.'),
    'i18n/lessons.md': lines('## pl', '', '- 2026-11-21 (small): Address the reader as Ty. Why: a review finding.'),
    'i18n/memory/pl.jsonl': lines(
      pairLine({ en: 'Pricing', text: 'Cennik', by: 'machine', reviewed: 'agent', project: 'small', date: '2026-11-20' }),
    ),
    'other/memory/pl.jsonl': lines(
      pairLine({
        en: 'EUR 490 a year per product, for any number of users.', text: '490 EUR rocznie za produkt, dla dowolnej liczby użytkowników.',
        by: 'machine', reviewed: 'agent', project: 'other-site', date: '2026-11-20',
      }),
      pairLine({ en: 'Pricing', text: 'Cennik', by: 'human', reviewed: 'owner', project: 'other-site', date: '2026-11-25' }),
    ),
  });
  const run = (...args) => runCli([...args, '--config', 'i18n/config.json'], root);
  try {
    assert.equal(run('lock', '--all', '--all', '--date', '2026-12-01').code, 0);
    gitInit(root);
    writeFile(root, 'docs/price.md', NEW_EN);
    const result = run('context', 'pages:price.md', 'pl');
    assert.equal(result.code, 0);
    const bundle = JSON.parse(result.out);
    assert.deepEqual(Object.keys(bundle), [
      'unit', 'locale', 'kind', 'files', 'states', 'english', 'englishThen', 'translation', 'rules', 'glossary', 'style', 'lessons', 'memory',
    ]);
    assert.deepEqual(bundle, {
      unit: 'pages:price.md',
      locale: 'pl',
      kind: 'document',
      files: { english: 'docs/price.md', translation: 'docs/pl/price.md' },
      states: ['stale'],
      english: NEW_EN,
      englishThen: SMALL['docs/price.md'],
      translation: SMALL['docs/pl/price.md'],
      rules: { frontMatter: ['title'], props: { Card: ['title'] }, linkBase: '/Auth-Core/' },
      glossary: { keep: ['EUR'], terms: [{ en: 'product', why: null, translation: 'produkt' }] },
      style: ['kb/style/pl.md', 'i18n/style/pl.md'],
      lessons: [
        '2026-11-20 (small): Put the currency after the amount. Why: a review finding.',
        '2026-11-21 (small): Address the reader as Ty. Why: a review finding.',
      ],
      memory: [
        {
          line: 2,
          en: 'Pricing',
          matches: [
            { source: 'project', text: 'Cennik', by: 'machine', reviewed: 'agent', project: 'small', date: '2026-11-20' },
            { source: 'other/memory', text: 'Cennik', by: 'human', reviewed: 'owner', project: 'other-site', date: '2026-11-25' },
          ],
        },
      ],
    });
    assert.deepEqual(JSON.parse(run('context', 'copy:/fitButton', 'xx').out), {
      unit: 'copy:/fitButton',
      locale: 'xx',
      kind: 'catalog',
      files: { english: 'copy/en.json', translation: 'copy/xx.json' },
      states: ['ok'],
      english: 'Check if it fits',
      translation: 'Check if it fits',
      rules: { maxLength: 60 },
      glossary: { keep: [], terms: [] },
      style: [],
      lessons: [],
      memory: [],
    });
    rmSync(join(root, 'copy', 'xx.json'));
    const gone = JSON.parse(run('context', 'copy:/fitButton', 'xx').out);
    assert.equal(gone.translation, null);
    assert.deepEqual(gone.states, ['missing']);
    assert.deepEqual(run('context', 'pages:nope.md', 'pl'), { code: 1, out: lines('i18n context: no unit pages:nope.md'), err: '' });
    assert.deepEqual(run('context', 'pages:price.md', 'de'), { code: 1, out: lines('i18n context: no locale de in the targets'), err: '' });
  } finally {
    removeProject(root);
  }
});

test('remember: adds the pairs of every ok unit and skips the rest', () => {
  const root = smallProject();
  const memoryOf = (locale) => join(root, 'i18n', 'memory', `${locale}.jsonl`);
  const readPairs = (locale) => readFileSync(memoryOf(locale), 'utf8').trimEnd().split('\n').map((line) => JSON.parse(line));
  try {
    cli(root, 'lock', '--all', '--all', '--date', '2026-12-01');
    writeFile(root, 'docs/pl/price.md', HAND_EDIT);
    // pages:price.md [pl] is edited, not ok: only the catalog string of pl is remembered.
    assert.deepEqual(cli(root, 'remember'), {
      code: 0,
      out: lines(
        'i18n remember: pl: 1 pairs in memory, 1 added, 0 replaced',
        'i18n remember: xx: 3 pairs in memory, 3 added, 0 replaced',
      ),
      err: '',
    });
    assert.equal(readFileSync(memoryOf('pl'), 'utf8'), lines(
      '{"en":"Check if it fits","text":"Sprawdź, czy pasuje","by":"machine","reviewed":"agent","project":"small","date":"2026-12-01"}',
    ));
    assert.deepEqual(readPairs('xx').map((pair) => pair.en), [
      'Check if it fits', 'EUR 490 a year per product, for any number of users.', 'Pricing',
    ]);
    assert.equal(cli(root, 'remember').out, lines(
      'i18n remember: pl: 1 pairs in memory, 0 added, 0 replaced',
      'i18n remember: xx: 3 pairs in memory, 0 added, 0 replaced',
    ));
    cli(root, 'lock', 'pages:price.md', 'pl', '--by', 'human', '--reviewed', 'human', '--date', '2026-12-02');
    assert.equal(cli(root, 'remember', '--locale', 'pl').out, lines('i18n remember: pl: 3 pairs in memory, 2 added, 0 replaced'));
    const pairs = readPairs('pl');
    assert.deepEqual(pairs.map((pair) => pair.en), [
      'Check if it fits', 'EUR 490 a year per product, for any number of users.', 'Pricing',
    ]);
    assert.deepEqual(pairs[1], {
      en: 'EUR 490 a year per product, for any number of users.',
      text: '490 EUR rocznie za produkt, dowolna liczba użytkowników.',
      by: 'human',
      reviewed: 'human',
      project: 'small',
      date: '2026-12-02',
    });
    assert.deepEqual(cli(root, 'remember', '--locale', 'de'), { code: 1, out: lines('i18n remember: no locale de in the targets'), err: '' });
  } finally {
    removeProject(root);
  }
  const bare = smallProject({ 'i18n/config.json': { ...SMALL_CONFIG, memory: undefined } });
  try {
    assert.deepEqual(cli(bare, 'remember'), { code: 1, out: lines('i18n remember: the config names no memory folder'), err: '' });
  } finally {
    removeProject(bare);
  }
});
```

- [ ] **Step 2: Run the tests to see them fail**

```bash
node --test tools/i18n/test/*.test.mjs
```

Expected: FAIL, the summary ends with `ℹ pass 48`, `ℹ fail 1`: `kb.test.mjs` fails to load (`Cannot find module` for `lib/memory.mjs`,
or `lib/kb.mjs` does not provide an export named `glossaryFor`); the 48 tests of Tasks 1 to 4 still pass.

- [ ] **Step 3: Add the style guides, the lessons and the glossary for one unit to `tools/i18n/lib/kb.mjs`**

After the line `import { LOCALE } from './config.mjs';` add:

```js
import { termRegExp, escapeRegExp } from './checks.mjs';
```

Append at the end of the file:

```js

// The style guides of a locale that exist: shared first, then the project's. A missing folder or file is simply not listed.
export function styleGuides(config, locale) {
  const candidates = [];
  if (config.kb) candidates.push(join(config.kb, 'style', `${locale}.md`));
  if (config.style) candidates.push(join(config.style, `${locale}.md`));
  return candidates.filter((file) => existsSync(file));
}

// The lessons of one locale: the "- " lines of its "## <locale>" section, without the "- ". A null or missing file has none.
export function readLessons(file, locale) {
  if (!file || !existsSync(file)) return [];
  const out = [];
  let inside = false;
  for (const line of readText(file).split('\n')) {
    const heading = /^## (\S+)\s*$/.exec(line);
    if (heading) {
      inside = heading[1] === locale;
      continue;
    }
    if (inside && line.startsWith('- ')) out.push(line.slice(2).trim());
  }
  return out;
}

export function lessonsFor(config, locale) {
  return [...readLessons(config.kb ? join(config.kb, 'lessons.md') : null, locale), ...readLessons(config.lessons, locale)];
}

// The glossary entries of one unit (spec "Commands", context): kept terms found as check 9 finds them, and the terms with a
// translation for the locale whose English occurs in the prose, case-insensitive, as the warning finds them.
export function glossaryFor(glossary, locale, prose) {
  return {
    keep: glossary.keep.filter((term) => termRegExp(term).test(prose)),
    terms: glossary.terms
      .filter((term) => typeof term[locale] === 'string' && new RegExp(escapeRegExp(term.en), 'iu').test(prose))
      .map((term) => ({ en: term.en, why: term.why ?? null, translation: term[locale] })),
  };
}
```

- [ ] **Step 4: Implement `tools/i18n/lib/memory.mjs`**

```js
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

// One pair per en: a human pair replaces a machine one and is never replaced by one; between equals the newer date wins.
export function mergePair(map, pair) {
  const old = map.get(pair.en);
  if (!old) {
    map.set(pair.en, clean(pair));
    return 'added';
  }
  if (FIELDS.every((field) => old[field] === pair[field])) return 'kept';
  if (old.by === 'human' && pair.by === 'machine') return 'kept';
  if (old.by === pair.by && old.date > pair.date) return 'kept';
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

// remember [--locale x]: the pairs of every unit whose state is exactly ok, with by, reviewed and date of its lock entry.
export function runRemember(project, { values }) {
  const { config, lock } = project;
  const problem = filterProblem(project, { locale: values.locale });
  if (problem) return { code: 1, out: `i18n remember: ${problem}` };
  if (!config.memory) return { code: 1, out: 'i18n remember: the config names no memory folder' };
  const locales = values.locale === undefined ? config.targets : [values.locale];
  const out = [];
  for (const locale of locales) {
    const map = readMemory(config.memory, locale);
    let added = 0;
    let replaced = 0;
    for (const unit of project.units) {
      const states = unitStates(project, unit, locale);
      if (states.length !== 1 || states[0] !== 'ok') continue;
      const entry = getEntry(lock, unit.id, locale);
      for (const [en, text] of unitPairs(project, unit, locale)) {
        const result = mergePair(map, { en, text, by: entry.by, reviewed: entry.reviewed, project: config.project, date: entry.date });
        if (result === 'added') added++;
        if (result === 'replaced') replaced++;
      }
    }
    writeMemory(config.memory, locale, map);
    out.push(`i18n remember: ${locale}: ${map.size} pairs in memory, ${added} added, ${replaced} replaced`);
  }
  return { code: 0, out: out.join('\n') };
}
```

- [ ] **Step 5: Implement `tools/i18n/lib/context.mjs`**

```js
// The bundle of spec 0019's context command: what a translator or reviewer of one unit in one locale needs, as JSON. Paths are
// relative to the folder the command runs in, so a subagent started there opens them as given.
import { relative, sep } from 'node:path';
import { englishFile, translationFile, englishText, translationText } from './units.mjs';
import { documentProse } from './checks.mjs';
import { getEntry } from './lock.mjs';
import { unitStates, oldEnglish } from './status.mjs';
import { glossaryFor, styleGuides, lessonsFor } from './kb.mjs';
import { collapse, LETTER, readMemory, alignedSources } from './memory.mjs';
import { filterProblem } from './api.mjs';

export function cwdRel(file) {
  return relative(process.cwd(), file).split(sep).join('/');
}

// This project's memory first, then each memoryFrom folder in the order of the config.
function memories(config, locale) {
  const out = [];
  if (config.memory) out.push({ source: 'project', map: readMemory(config.memory, locale) });
  for (const folder of config.memoryFrom) out.push({ source: cwdRel(folder), map: readMemory(folder, locale) });
  return out;
}

const match = (source, pair) => ({ source, text: pair.text, by: pair.by, reviewed: pair.reviewed, project: pair.project, date: pair.date });

export function contextBundle(project, unit, locale) {
  const { config, cache, lock } = project;
  const set = unit.set;
  const states = unitStates(project, unit, locale);
  const english = englishText(config, cache, unit);
  const bundle = {
    unit: unit.id,
    locale,
    kind: set.kind,
    files: { english: cwdRel(englishFile(config, unit)), translation: cwdRel(translationFile(config, unit, locale)) },
    states,
    english,
  };
  if (states.includes('stale')) bundle.englishThen = oldEnglish(project, unit, getEntry(lock, unit.id, locale));
  bundle.translation = translationText(config, cache, unit, locale);
  let prose;
  let sources;
  if (set.kind === 'document') {
    const doc = project.doc(englishFile(config, unit));
    bundle.rules = { frontMatter: set.frontMatter, props: set.props, linkBase: set.linkBase };
    prose = documentProse(doc, set);
    sources = alignedSources(doc, set);
  } else {
    bundle.rules = { maxLength: set.maxLength };
    prose = english;
    sources = LETTER.test(english) ? [{ line: null, en: collapse(english) }] : [];
  }
  bundle.glossary = glossaryFor(project.glossary, locale, prose);
  bundle.style = styleGuides(config, locale).map(cwdRel);
  bundle.lessons = lessonsFor(config, locale);
  const folders = memories(config, locale);
  bundle.memory = sources
    .map(({ line, en }) => ({
      line,
      en,
      matches: folders.filter(({ map }) => map.has(en)).map(({ source, map }) => match(source, map.get(en))),
    }))
    .filter((item) => item.matches.length > 0);
  return bundle;
}

export function runContext(project, { positionals }) {
  const [unitId, locale] = positionals;
  const problem = filterProblem(project, { unit: unitId, locale });
  if (problem) return { code: 1, out: `i18n context: ${problem}` };
  return { code: 0, out: JSON.stringify(contextBundle(project, project.byId.get(unitId), locale), null, 2) };
}
```

- [ ] **Step 6: Replace `tools/i18n/cli.mjs`**

```js
#!/usr/bin/env node
// The command line of the i18n kit (spec 0019, "Commands"): node tools/i18n/cli.mjs <command> --config <path> [options].
// Exit 0, 1 on an error or a refusal, 2 on a usage error or a config it cannot read (the message goes to stderr).
import { parseArgs, UsageError, USAGE } from './lib/args.mjs';
import { openProject } from './lib/project.mjs';
import { runStatus, runCheckCommand, runLock, runConfirm } from './lib/commands.mjs';
import { runContext } from './lib/context.mjs';
import { runRemember } from './lib/memory.mjs';

const HANDLERS = {
  status: runStatus,
  check: runCheckCommand,
  context: runContext,
  lock: runLock,
  confirm: runConfirm,
  remember: runRemember,
};

try {
  const parsed = parseArgs(process.argv.slice(2));
  const project = openProject(parsed.config);
  const { code, out } = HANDLERS[parsed.command](project, parsed);
  process.stdout.write(out + '\n');
  process.exitCode = code;
} catch (error) {
  process.stderr.write(error instanceof UsageError ? `i18n: ${error.message}\n${USAGE}\n` : `i18n: ${error.message}\n`);
  process.exitCode = 2;
}
```

- [ ] **Step 7: Write the shared knowledge base, `tools/i18n/kb/`**

`tools/i18n/kb/glossary.json` (the spec's example, as written there):

```json
{
  "keep": ["PostgreSQL", "Docker", "GitHub", "JWT", "JWKS", "RS256"],
  "terms": [
    { "en": "sign-in", "why": "the act; the button verb is 'sign in'",
      "pl": "logowanie", "de": "Anmeldung", "fr": "connexion", "es": "inicio de sesión", "uk": "вхід" }
  ]
}
```

`tools/i18n/kb/lessons.md`:

```markdown
# Lessons

One section per locale, one line per lesson, in the form
`- YYYY-MM-DD (<project>): <the rule>. Why: <the finding it came from>.`
A lesson in this file is about the language only. It quotes at most the word or term it is about, never a sentence of a
project's text; a lesson about a product goes to that project's own lessons file.

## pl

## de

## fr

## es

## uk
```

`tools/i18n/kb/style/pl.md`:

```markdown
# Polish (pl)

The shared style guide of the i18n kit for Polish. A project's own guide (the `style` folder of its config) adds to it and wins
where both speak.

- **Address:** the reader is addressed as Ty, capitalised in every form (Twój, Twoje), as on the Auth-Core site.
- **Quotation marks:** „…” (low opening, high closing).
- **Prices:** the amount, then the currency: `490 EUR`.
- **Dates:** day, short month, year: `26 lis 2026`.
- **Numbers and kept terms:** every digit of the English and every kept term of the glossary stays as written; a Polish ending
  after a kept term is fine (`Dockerem`).
- **Tone:** plain and direct, short sentences, no marketing superlatives.
```

`tools/i18n/kb/style/de.md`:

```markdown
# German (de)

The shared style guide of the i18n kit for German. A project's own guide adds to it and wins where both speak.

- **Address:** Sie, in every form; the reader is a company that buys a licence.
- **Quotation marks:** „…“ (low opening, high closing).
- **Prices, dates and numbers:** keep every digit of the English; the written form is settled by a lesson when a review first
  meets it.
- **Kept terms:** every kept term of the glossary stays as written.
- **Tone:** plain and direct, short sentences, no marketing superlatives.
```

`tools/i18n/kb/style/fr.md`:

```markdown
# French (fr)

The shared style guide of the i18n kit for French. A project's own guide adds to it and wins where both speak.

- **Address:** vous.
- **Variety:** the French of France.
- **Punctuation:** a narrow no-break space (U+202F) before a colon, a semicolon, an exclamation mark and a question mark.
- **Quotation marks:** « … ».
- **Prices, dates and numbers:** keep every digit of the English; the written form is settled by a lesson when a review first
  meets it.
- **Kept terms:** every kept term of the glossary stays as written.
- **Tone:** plain and direct, short sentences, no marketing superlatives.
```

`tools/i18n/kb/style/es.md`:

```markdown
# Spanish (es)

The shared style guide of the i18n kit for Spanish. A project's own guide adds to it and wins where both speak.

- **Address:** tú.
- **Variety:** neutral international Spanish; no vosotros forms.
- **Quotation marks, prices, dates and numbers:** keep every digit of the English; the written form is settled by a lesson when a
  review first meets it.
- **Kept terms:** every kept term of the glossary stays as written.
- **Tone:** plain and direct, short sentences, no marketing superlatives.
```

`tools/i18n/kb/style/uk.md`:

```markdown
# Ukrainian (uk)

The shared style guide of the i18n kit for Ukrainian. A project's own guide adds to it and wins where both speak.

- **Address:** ви.
- **Quotation marks:** « … ».
- **Vocabulary:** Ukrainian words, no Russian calques.
- **Latin letters:** product names and the kept terms of the glossary stay in Latin letters, never transliterated (`Auth-Core`).
- **Prices, dates and numbers:** keep every digit of the English; the written form is settled by a lesson when a review first
  meets it.
- **Tone:** plain and direct, short sentences, no marketing superlatives.
```

- [ ] **Step 8: Run the tests to see them pass**

```bash
node --test tools/i18n/test/*.test.mjs
```

Expected: PASS, the summary ends with `ℹ tests 56`, `ℹ pass 56`, `ℹ fail 0`.

- [ ] **Step 9: Teeth: no memory folder in the shared layer (criterion 16)**

```bash
mkdir tools/i18n/kb/memory
node --test tools/i18n/test/kb.test.mjs
rmdir tools/i18n/kb/memory
```

Expected: FAIL in `kb: the shared knowledge base holds no memory folder` (`tools/i18n/kb/memory must not exist`), every other test
of the file passes. After `rmdir`, `ls tools/i18n/kb` lists `glossary.json  lessons.md  style`.

- [ ] **Step 10: Teeth: a machine pair never replaces a human one**

In `mergePair`, delete the line `if (old.by === 'human' && pair.by === 'machine') return 'kept';`, run
`node --test tools/i18n/test/kb.test.mjs`. Expected: FAIL in
`memory: a human pair beats a machine pair, the newer wins between equals, the file is sorted by en` (`'replaced'` against
`'kept'` for the pair `E`). Restore the line and run it again: `ℹ pass 8`, `ℹ fail 0`.

- [ ] **Step 11: Commit**

```bash
git add tools/i18n/lib/kb.mjs tools/i18n/lib/memory.mjs tools/i18n/lib/context.mjs tools/i18n/cli.mjs tools/i18n/kb/glossary.json \
  tools/i18n/kb/lessons.md tools/i18n/kb/style/pl.md tools/i18n/kb/style/de.md tools/i18n/kb/style/fr.md tools/i18n/kb/style/es.md \
  tools/i18n/kb/style/uk.md tools/i18n/test/kb.test.mjs
git -c user.name=Alex -c user.email=mwppl123@gmail.com commit -m "feat: i18n kit knowledge base, translation memory, context and remember"
```

### Task 6: End-to-end test, the stand-alone guard, the kit's `README.md`

**Files:**
- Create (fixture, beside the pages of Task 2): `tools/i18n/test/fixture/i18n/config.json`, `tools/i18n/test/fixture/i18n/glossary.json`,
  `tools/i18n/test/fixture/i18n/lessons.md`, `tools/i18n/test/fixture/i18n/style/pl.md`, `tools/i18n/test/fixture/i18n/memory/pl.jsonl`,
  `tools/i18n/test/fixture/i18n/i18n.lock.json` (generated in Step 5), `tools/i18n/test/fixture/kb/glossary.json`,
  `tools/i18n/test/fixture/kb/lessons.md`, `tools/i18n/test/fixture/kb/style/pl.md`, `tools/i18n/test/fixture/other/memory/pl.jsonl`,
  `tools/i18n/test/fixture/docs/404.mdx`, `tools/i18n/test/fixture/copy/en.json`, `tools/i18n/test/fixture/copy/pl.json`
- Create (expected outputs): `tools/i18n/test/fixture/expected/status-1.txt`, `check-1.txt`, `status-2.txt`, `check-2.txt`,
  `context-pricing-pl.json`, `lock-refused.txt`, `lock-all.txt`, `confirm.txt`, `lock.json`, `remember.txt` (all in that folder)
- Create: `tools/i18n/README.md`
- Test: `tools/i18n/test/cli.test.mjs`, `tools/i18n/test/standalone.test.mjs`
- Must not touch: anything outside `tools/i18n/`; every file under `tools/i18n/lib/`, `tools/i18n/cli.mjs` and the tests of Tasks 1 to 5
  (the end-to-end test only runs them; a change needed there is a stop); the six fixture pages of Task 2.

**Interfaces:**
- Consumes: the six commands of `cli.mjs`; `readText`, `sha256`, `gitBlob` (`lib/text.mjs`); `getPointer` (`lib/units.mjs`);
  `serialiseLock` (`lib/lock.mjs`); `FIXTURE`, `KIT`, `copyFixture`, `removeProject`, `runCli`, `gitInit`, `writeFile`, `snapshot`,
  `readExpected`, `listFiles`, `lines` (`test/helpers.mjs`); the fixture pages of Task 2.
- Produces: the fixture project `tools/i18n/test/fixture/` (project `fixture-site`, targets `pl` and `de`, ten units:
  `pages:compare.mdx`, `pages:index.mdx`, `pages:pricing.mdx`, `copy:/headline`, `copy:/fitButton`, `copy:/benefits/0/title`,
  `copy:/benefits/0/text`, `copy:/benefits/1/title`, `copy:/benefits/1/text`, `copy:/date/pattern`; every `pl` unit locked on
  2026-12-01, no `de` translation); the expected files; the guard of criterion 5. Nothing a later task imports.

Stop and report, instead of improvising, when: an output of a command differs from its expected file below (do not edit an expected
file to match: the expected files are the spec's behaviour, worked out by hand); the lock generation of Step 5 prints anything but
`i18n lock: 10 locked, 0 skipped (missing), 0 pruned`; the stand-alone guard finds a problem in a file of Tasks 1 to 5; a Polish string
of `copy/pl.json` differs from the site's `site/src/lib/start-copy.mjs` (`grep -n "Logowanie budujesz raz\|Twoje dane, Twój serwer\." site/src/lib/start-copy.mjs`
finds both).

- [ ] **Step 1: Write the failing end-to-end test, `tools/i18n/test/cli.test.mjs`**

```js
// The end-to-end test of spec 0019 (criterion 2): status, check, context, lock, confirm and remember on a temporary copy of
// test/fixture/, compared with test/fixture/expected/. Every command runs with its cwd in the copy, so paths in its output are
// relative to the copy, and the test does not depend on the cwd it was started from. The fixture itself is never written.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { readText, sha256, gitBlob } from '../lib/text.mjs';
import { getPointer } from '../lib/units.mjs';
import { serialiseLock } from '../lib/lock.mjs';
import { FIXTURE, copyFixture, removeProject, runCli, gitInit, writeFile, snapshot, readExpected, lines } from './helpers.mjs';

const TOKEN = /^<(sha256|blob):([^#>]+)(#[^>]*)?>$/;

// Replaces "<sha256:rel>", "<sha256:rel#/pointer>" and "<blob:rel>" in the expected lock with the hashes of the copy's files.
function resolveTokens(value, root) {
  if (Array.isArray(value)) return value.map((item) => resolveTokens(item, root));
  if (value !== null && typeof value === 'object') {
    return Object.fromEntries(Object.entries(value).map(([key, item]) => [key, resolveTokens(item, root)]));
  }
  const match = typeof value === 'string' ? TOKEN.exec(value) : null;
  if (!match) return value;
  const [, kind, rel, pointer] = match;
  const text = readText(join(root, rel));
  if (kind === 'blob') return gitBlob(text);
  if (pointer === undefined) return sha256(text);
  const found = getPointer(JSON.parse(text), pointer.slice(1));
  assert.ok(found.found && typeof found.value === 'string', `${rel}${pointer} is a string`);
  return sha256(found.value);
}

function replaceIn(root, rel, from, to) {
  const before = readText(join(root, rel));
  const after = before.replace(from, to);
  assert.notEqual(after, before, `${rel} holds ${from}`);
  writeFile(root, rel, after);
}

test('e2e: status, check, context, lock, confirm and remember on the fixture match the expected files', () => {
  const fixtureBefore = snapshot(FIXTURE);
  const root = copyFixture();
  const run = (...args) => runCli([...args, '--config', 'i18n/config.json'], root);
  const expectOut = (result, code, name) => assert.deepEqual(result, { code, out: readExpected(name), err: '' }, name);
  const lockFile = join(root, 'i18n', 'i18n.lock.json');
  try {
    gitInit(root);

    // 1. The fixture as committed: every pl unit locked and fresh, no de translation.
    expectOut(run('status'), 0, 'status-1.txt');
    expectOut(run('check'), 1, 'check-1.txt');

    // 2. An English sentence changes (pricing goes stale) and a Polish card title is edited by hand (compare is edited).
    replaceIn(root, 'docs/pricing.mdx', 'One price per product, for any number of users.', 'One price per product, whatever the number of users.');
    replaceIn(root, 'docs/pl/compare.mdx', '<Card title="Twoje dane, Twój serwer">', '<Card title="Twój serwer, Twoje dane">');
    assert.deepEqual(run('check', '--no-lock', '--locale', 'pl'), { code: 0, out: lines('i18n check: ok'), err: '' });
    expectOut(run('status'), 0, 'status-2.txt');
    expectOut(run('check'), 1, 'check-2.txt');

    // 3. The context of the stale unit: the texts are compared with the files, the rest with the expected bundle.
    const context = run('context', 'pages:pricing.mdx', 'pl');
    assert.equal(context.code, 0);
    const bundle = JSON.parse(context.out);
    assert.equal(bundle.english, readText(join(root, 'docs', 'pricing.mdx')));
    assert.equal(bundle.englishThen, readText(join(FIXTURE, 'docs', 'pricing.mdx')));
    assert.equal(bundle.translation, readText(join(root, 'docs', 'pl', 'pricing.mdx')));
    const expectedContext = JSON.parse(readExpected('context-pricing-pl.json'));
    const tokened = { ...bundle, english: '<english>', englishThen: '<englishThen>', translation: '<translation>' };
    assert.deepEqual(Object.keys(tokened), Object.keys(expectedContext));
    assert.deepEqual(tokened, expectedContext);

    // 4. A number changed in the Polish: lock refuses and leaves the lock file byte-identical (criterion 3).
    const lockBytes = readFileSync(lockFile);
    replaceIn(root, 'docs/pl/pricing.mdx', '**490 EUR**', '**450 EUR**');
    expectOut(run('lock', 'pages:pricing.mdx', 'pl'), 1, 'lock-refused.txt');
    assert.deepEqual(readFileSync(lockFile), lockBytes);
    replaceIn(root, 'docs/pl/pricing.mdx', '**450 EUR**', '**490 EUR**');

    // 5. Lock everything, relock the hand edit as a human's, confirm a punctuation-only English edit.
    expectOut(run('lock', '--all', '--all', '--date', '2026-12-02'), 0, 'lock-all.txt');
    assert.deepEqual(run('lock', 'pages:compare.mdx', 'pl', '--by', 'human', '--reviewed', 'human', '--date', '2026-12-03'), {
      code: 0,
      out: lines('i18n lock: 1 locked, 0 skipped (missing), 0 pruned'),
      err: '',
    });
    replaceIn(root, 'docs/pricing.mdx', 'per product, whatever', 'per product: whatever');
    expectOut(run('confirm', 'pages:pricing.mdx', '--reason', 'punctuation', '--date', '2026-12-04'), 0, 'confirm.txt');
    assert.deepEqual(run('check', '--locale', 'pl'), { code: 0, out: lines('i18n check: ok'), err: '' });
    assert.equal(readText(lockFile), serialiseLock(resolveTokens(JSON.parse(readExpected('lock.json')), root)));

    // 6. Remember: 43 aligned pairs, 2 of them repeats of a pair already added (the index's hero.title, the copy's headline).
    expectOut(run('remember', '--locale', 'pl'), 0, 'remember.txt');
    const pairs = readText(join(root, 'i18n', 'memory', 'pl.jsonl')).trimEnd().split('\n').map((line) => JSON.parse(line));
    assert.equal(pairs.length, 41);
    const keys = pairs.map((pair) => pair.en);
    assert.deepEqual(keys, [...keys].sort());
    const byEn = new Map(pairs.map((pair) => [pair.en, pair]));
    const pair = (en, text, by, reviewed, date) => ({ en, text, by, reviewed, project: 'fixture-site', date });
    // A human pair is never replaced by a machine one; between machine pairs the newer wins.
    assert.deepEqual(byEn.get('- Production use.'), pair('- Production use.', '- Użycie produkcyjne.', 'human', 'owner', '2026-11-26'));
    assert.deepEqual(byEn.get('Pricing'), pair('Pricing', 'Cennik', 'machine', 'agent', '2026-12-04'));
    assert.deepEqual(byEn.get('Your data, your server'), pair('Your data, your server', 'Twój serwer, Twoje dane', 'human', 'human', '2026-12-03'));
    assert.deepEqual(
      byEn.get('One price per product: whatever the number of users.'),
      pair('One price per product: whatever the number of users.', 'Jedna cena za produkt, dla dowolnej liczby użytkowników.', 'machine', 'agent', '2026-12-04'),
    );
    // A project reads another project's memory and never writes there.
    assert.equal(readText(join(root, 'other', 'memory', 'pl.jsonl')), readText(join(FIXTURE, 'other', 'memory', 'pl.jsonl')));
  } finally {
    removeProject(root);
  }
  assert.deepEqual(snapshot(FIXTURE), fixtureBefore);
});
```

- [ ] **Step 2: Write the stand-alone guard, `tools/i18n/test/standalone.test.mjs`**

```js
// Criterion 5 of spec 0019: no file under tools/i18n imports anything outside it, and tools/i18n has no package.json dependency.
// The kit is copied to other projects as a folder; anything it reaches outside that folder would not travel with it.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { dirname, isAbsolute, join, relative, resolve, sep } from 'node:path';
import { KIT, listFiles } from './helpers.mjs';

// The first capture of each pattern is a module specifier.
const PATTERNS = [
  /^\s*import\s+[\w${}\s,*]+?\s+from\s*['"]([^'"]+)['"]/gm,
  /^\s*export\s+[\w${}\s,*]+?\s+from\s*['"]([^'"]+)['"]/gm,
  /^\s*import\s*['"]([^'"]+)['"]/gm,
  /\bimport\s*\(\s*['"]([^'"]+)['"]/g,
  /\brequire\s*\(\s*['"]([^'"]+)['"]/g,
];
const CODE = /\.(mjs|js|cjs)$/;
const DEPENDENCY_KEYS = ['dependencies', 'devDependencies', 'peerDependencies', 'optionalDependencies'];

function specifiers(text) {
  return PATTERNS.flatMap((pattern) => [...text.matchAll(pattern)].map((match) => match[1]));
}

function insideKit(file, specifier) {
  const target = relative(KIT, resolve(dirname(file), specifier));
  return target !== '' && target !== '..' && !target.startsWith('..' + sep) && !isAbsolute(target);
}

test('standalone: no file under tools/i18n imports anything outside it, and no package.json has dependencies', () => {
  // The patterns themselves, on a sample built so that this file's own text holds no import of its own.
  const I = 'import';
  const E = 'export';
  const R = 'require';
  const sample = [
    `${I} a from 'x';`,
    `${I} { b,`,
    `  c } from "./y.mjs";`,
    `${E} { d } from '../z.mjs';`,
    `${I} 'side';`,
    `const e = await ${I}('dyn');`,
    `const f = ${R}('req');`,
    `${E} function g() { return 'from'; }`,
  ].join('\n');
  assert.deepEqual(specifiers(sample), ['x', './y.mjs', '../z.mjs', 'side', 'dyn', 'req']);

  const files = listFiles(KIT).filter((rel) => CODE.test(rel));
  assert.ok(files.length >= 20, `only ${files.length} code files found under ${KIT}`);
  const problems = [];
  for (const rel of files) {
    const file = join(KIT, rel);
    for (const specifier of specifiers(readFileSync(file, 'utf8'))) {
      if (specifier.startsWith('node:')) continue;
      if ((specifier.startsWith('./') || specifier.startsWith('../')) && insideKit(file, specifier)) continue;
      problems.push(`${rel}: ${specifier}`);
    }
  }
  for (const rel of listFiles(KIT).filter((name) => name === 'package.json' || name.endsWith('/package.json'))) {
    const json = JSON.parse(readFileSync(join(KIT, rel), 'utf8'));
    for (const key of DEPENDENCY_KEYS) if (json[key] && Object.keys(json[key]).length) problems.push(`${rel}: ${key}`);
  }
  assert.deepEqual(problems, []);
});
```

- [ ] **Step 3: Run the tests to see the end-to-end test fail**

```bash
node --test tools/i18n/test/*.test.mjs
```

Expected: FAIL, the summary ends with `ℹ tests 58`, `ℹ pass 57`, `ℹ fail 1`: the end-to-end test fails at its first comparison (the
fixture has no `i18n/config.json` and no `expected/` files yet: `ENOENT`); the stand-alone guard already passes.

- [ ] **Step 4: Write the fixture project's files**

`tools/i18n/test/fixture/i18n/config.json` (`404.mdx` is excluded and never read; `hero.title` is the Start page's nested key):

```json
{
  "project": "fixture-site",
  "root": "..",
  "source": "en",
  "targets": ["pl", "de"],
  "kb": "kb",
  "lock": "i18n/i18n.lock.json",
  "glossary": "i18n/glossary.json",
  "lessons": "i18n/lessons.md",
  "style": "i18n/style",
  "memory": "i18n/memory",
  "memoryFrom": ["other/memory"],
  "ownerLocales": ["pl"],
  "sets": [
    {
      "name": "pages",
      "kind": "document",
      "source": "docs",
      "target": "docs/{locale}",
      "include": ["**/*.md", "**/*.mdx"],
      "exclude": ["404.mdx"],
      "frontMatter": ["title", "description", "hero.title"],
      "props": { "Card": ["title"] },
      "linkBase": "/Auth-Core/"
    },
    { "name": "copy", "kind": "catalog", "source": "copy/en.json", "target": "copy/{locale}.json", "maxLength": 300 }
  ]
}
```

`tools/i18n/test/fixture/i18n/glossary.json` (the project's `sign-in` replaces the shared one, so `de` has no preferred term for it):

```json
{
  "keep": ["Auth-Core"],
  "terms": [
    { "en": "sign-in", "why": "in this product the act and the screen", "pl": "logowanie" },
    { "en": "company", "why": "the customer organisation, not a business in general", "pl": "firma", "de": "Unternehmen" }
  ]
}
```

`tools/i18n/test/fixture/i18n/lessons.md`:

```markdown
# Lessons of fixture-site

## pl

- 2026-11-21 (fixture-site): Address the reader as Ty, capitalised. Why: the owner's review of the Polish pages.
```

`tools/i18n/test/fixture/i18n/style/pl.md`:

```markdown
# Polish (pl), fixture-site

- **Prices:** as on the Polish pages of the site, the amount, then the currency.
```

`tools/i18n/test/fixture/i18n/memory/pl.jsonl` (two lines, sorted by `en`):

```
{"en":"- Production use.","text":"- Użycie produkcyjne.","by":"human","reviewed":"owner","project":"fixture-site","date":"2026-11-26"}
{"en":"Pricing","text":"Cennik","by":"machine","reviewed":"agent","project":"fixture-site","date":"2026-11-20"}
```

`tools/i18n/test/fixture/kb/glossary.json` (the shared layer of the fixture: the spec's example):

```json
{
  "keep": ["PostgreSQL", "Docker", "GitHub", "JWT", "JWKS", "RS256"],
  "terms": [
    { "en": "sign-in", "why": "the act; the button verb is 'sign in'",
      "pl": "logowanie", "de": "Anmeldung", "fr": "connexion", "es": "inicio de sesión", "uk": "вхід" }
  ]
}
```

`tools/i18n/test/fixture/kb/lessons.md`:

```markdown
# Lessons

## pl

- 2026-11-20 (fixture-site): Put the currency after the amount, as in 490 EUR. Why: the Polish pages of the site write prices that way.
```

`tools/i18n/test/fixture/kb/style/pl.md`:

```markdown
# Polish (pl)

- **Address:** Ty, capitalised.
```

`tools/i18n/test/fixture/other/memory/pl.jsonl` (another project's memory, read through `memoryFrom`):

```
{"en":"- Production use.","text":"- Użycie produkcyjne.","by":"machine","reviewed":"agent","project":"other-site","date":"2026-11-20"}
{"en":"- Security fixes.","text":"- Poprawki bezpieczeństwa.","by":"machine","reviewed":"agent","project":"other-site","date":"2026-11-20"}
```

`tools/i18n/test/fixture/docs/404.mdx` (excluded by the config, so it is never a unit and never read; status-1 lists no `pages:404.mdx`):

```mdx
---
title: '404'
template: splash
---

import NotFound from '../components/NotFound.astro';

<NotFound />
```

`tools/i18n/test/fixture/copy/en.json` (strings of `site/src/lib/start-copy.mjs`; `date.pattern` is a placeholder string of this fixture
only, the site has no such key):

```json
{
  "headline": "Sign-in for products used by many companies.",
  "fitButton": "Check if it fits",
  "benefits": [
    {
      "title": "Login you build once.",
      "text": "One container and a database give you sign-in, sessions, password reset, email verification, invitations, companies and roles. The same in every product."
    },
    {
      "title": "Your data, your server.",
      "text": "Users stay in your PostgreSQL database and you pay no per-user fee. Sign-in with Google, Microsoft and GitHub is there when you turn it on."
    }
  ],
  "date": { "pattern": "{d} {m} {y}" }
}
```

`tools/i18n/test/fixture/copy/pl.json`:

```json
{
  "headline": "Logowanie dla produktów, z których korzysta wiele firm.",
  "fitButton": "Sprawdź, czy pasuje",
  "benefits": [
    {
      "title": "Logowanie budujesz raz.",
      "text": "Jeden kontener i baza dają logowanie, sesje, reset hasła, weryfikację e-maila, zaproszenia, firmy i role. Tak samo w każdym produkcie."
    },
    {
      "title": "Twoje dane, Twój serwer.",
      "text": "Użytkownicy zostają w Twojej bazie PostgreSQL i nie płacisz za użytkownika. Logowanie przez Google, Microsoft i GitHub włączasz, kiedy chcesz."
    }
  ],
  "date": { "pattern": "{d} {m} {y}" }
}
```

- [ ] **Step 5: Generate the fixture's lock**

```bash
node tools/i18n/cli.mjs lock --all pl --date 2026-12-01 --config tools/i18n/test/fixture/i18n/config.json
node tools/i18n/cli.mjs check --locale pl --config tools/i18n/test/fixture/i18n/config.json
```

Expected: `i18n lock: 10 locked, 0 skipped (missing), 0 pruned`, then `i18n check: ok`. The new file
`tools/i18n/test/fixture/i18n/i18n.lock.json` has ten units, each with one `pl` entry (`"by": "machine"`, `"reviewed": "agent"`,
`"date": "2026-12-01"`). The hashes are of the LF text, so the file is the same on a CRLF checkout.

- [ ] **Step 6: Write the expected outputs, `tools/i18n/test/fixture/expected/`**

`status-1.txt` (21 lines):

```
i18n status: 10 units, 2 locales
  pages:compare.mdx [pl]: ok
  pages:compare.mdx [de]: missing
  pages:index.mdx [pl]: ok
  pages:index.mdx [de]: missing
  pages:pricing.mdx [pl]: ok
  pages:pricing.mdx [de]: missing
  copy:/headline [pl]: ok
  copy:/headline [de]: missing
  copy:/fitButton [pl]: ok
  copy:/fitButton [de]: missing
  copy:/benefits/0/title [pl]: ok
  copy:/benefits/0/title [de]: missing
  copy:/benefits/0/text [pl]: ok
  copy:/benefits/0/text [de]: missing
  copy:/benefits/1/title [pl]: ok
  copy:/benefits/1/title [de]: missing
  copy:/benefits/1/text [pl]: ok
  copy:/benefits/1/text [de]: missing
  copy:/date/pattern [pl]: ok
  copy:/date/pattern [de]: missing
```

`check-1.txt` (11 lines):

```
i18n check: 10 problems
  pages:compare.mdx [de]: missing, no translation
  pages:index.mdx [de]: missing, no translation
  pages:pricing.mdx [de]: missing, no translation
  copy:/headline [de]: missing, no translation
  copy:/fitButton [de]: missing, no translation
  copy:/benefits/0/title [de]: missing, no translation
  copy:/benefits/0/text [de]: missing, no translation
  copy:/benefits/1/title [de]: missing, no translation
  copy:/benefits/1/text [de]: missing, no translation
  copy:/date/pattern [de]: missing, no translation
```

`status-2.txt` (21 lines):

```
i18n status: 10 units, 2 locales
  pages:compare.mdx [pl]: edited
  pages:compare.mdx [de]: missing
  pages:index.mdx [pl]: ok
  pages:index.mdx [de]: missing
  pages:pricing.mdx [pl]: stale (the old English is readable from git)
  pages:pricing.mdx [de]: missing
  copy:/headline [pl]: ok
  copy:/headline [de]: missing
  copy:/fitButton [pl]: ok
  copy:/fitButton [de]: missing
  copy:/benefits/0/title [pl]: ok
  copy:/benefits/0/title [de]: missing
  copy:/benefits/0/text [pl]: ok
  copy:/benefits/0/text [de]: missing
  copy:/benefits/1/title [pl]: ok
  copy:/benefits/1/title [de]: missing
  copy:/benefits/1/text [pl]: ok
  copy:/benefits/1/text [de]: missing
  copy:/date/pattern [pl]: ok
  copy:/date/pattern [de]: missing
```

`check-2.txt` (13 lines; errors first, in the order of the units, then the warning):

```
i18n check: 12 problems
  pages:compare.mdx [de]: missing, no translation
  pages:index.mdx [de]: missing, no translation
  pages:pricing.mdx [pl]: stale, the English changed after the translation (run /translate, or i18n confirm for a typo)
  pages:pricing.mdx [de]: missing, no translation
  copy:/headline [de]: missing, no translation
  copy:/fitButton [de]: missing, no translation
  copy:/benefits/0/title [de]: missing, no translation
  copy:/benefits/0/text [de]: missing, no translation
  copy:/benefits/1/title [de]: missing, no translation
  copy:/benefits/1/text [de]: missing, no translation
  copy:/date/pattern [de]: missing, no translation
  pages:compare.mdx [pl]: edited, the translation changed after its lock entry (a warning: run /translate learn, then i18n lock)
```

`context-pricing-pl.json` (the three texts are tokens; the test compares them with the files):

```json
{
  "unit": "pages:pricing.mdx",
  "locale": "pl",
  "kind": "document",
  "files": { "english": "docs/pricing.mdx", "translation": "docs/pl/pricing.mdx" },
  "states": ["stale"],
  "english": "<english>",
  "englishThen": "<englishThen>",
  "translation": "<translation>",
  "rules": { "frontMatter": ["title", "description", "hero.title"], "props": { "Card": ["title"] }, "linkBase": "/Auth-Core/" },
  "glossary": {
    "keep": ["Auth-Core"],
    "terms": [{ "en": "company", "why": "the customer organisation, not a business in general", "translation": "firma" }]
  },
  "style": ["kb/style/pl.md", "i18n/style/pl.md"],
  "lessons": [
    "2026-11-20 (fixture-site): Put the currency after the amount, as in 490 EUR. Why: the Polish pages of the site write prices that way.",
    "2026-11-21 (fixture-site): Address the reader as Ty, capitalised. Why: the owner's review of the Polish pages."
  ],
  "memory": [
    {
      "line": 2,
      "en": "Pricing",
      "matches": [
        { "source": "project", "text": "Cennik", "by": "machine", "reviewed": "agent", "project": "fixture-site", "date": "2026-11-20" }
      ]
    },
    {
      "line": 20,
      "en": "- Production use.",
      "matches": [
        { "source": "project", "text": "- Użycie produkcyjne.", "by": "human", "reviewed": "owner", "project": "fixture-site", "date": "2026-11-26" },
        { "source": "other/memory", "text": "- Użycie produkcyjne.", "by": "machine", "reviewed": "agent", "project": "other-site", "date": "2026-11-20" }
      ]
    },
    {
      "line": 21,
      "en": "- Security fixes.",
      "matches": [
        { "source": "other/memory", "text": "- Poprawki bezpieczeństwa.", "by": "machine", "reviewed": "agent", "project": "other-site", "date": "2026-11-20" }
      ]
    }
  ]
}
```

`lock-refused.txt`:

```
i18n lock: refused, the check reports errors; the lock file is unchanged
  pages:pricing.mdx [pl]: number 490 of the English is missing
  pages:pricing.mdx [pl]: number 450 is not in the English
```

`lock-all.txt` (11 lines):

```
i18n lock: 10 locked, 10 skipped (missing), 0 pruned
  pages:compare.mdx [de]: missing, skipped
  pages:index.mdx [de]: missing, skipped
  pages:pricing.mdx [de]: missing, skipped
  copy:/headline [de]: missing, skipped
  copy:/fitButton [de]: missing, skipped
  copy:/benefits/0/title [de]: missing, skipped
  copy:/benefits/0/text [de]: missing, skipped
  copy:/benefits/1/title [de]: missing, skipped
  copy:/benefits/1/text [de]: missing, skipped
  copy:/date/pattern [de]: missing, skipped
```

`confirm.txt`:

```
i18n confirm: 1 confirmed, 1 skipped (no lock entry)
  pages:pricing.mdx [de]: no lock entry, skipped
```

`lock.json` (the lock at the end of step 5 of the test; `<sha256:rel>` is the SHA-256 of a file's LF text, `<sha256:rel#/pointer>` of
the string at a pointer, `<blob:rel>` the git blob id of a file; the test resolves them against the copy):

```json
{
  "version": 1,
  "units": {
    "copy:/benefits/0/text": {
      "pl": {
        "by": "machine",
        "date": "2026-12-02",
        "from": "<sha256:copy/en.json#/benefits/0/text>",
        "fromBlob": "<blob:copy/en.json>",
        "reviewed": "agent",
        "target": "<sha256:copy/pl.json#/benefits/0/text>",
        "targetBlob": "<blob:copy/pl.json>"
      }
    },
    "copy:/benefits/0/title": {
      "pl": {
        "by": "machine",
        "date": "2026-12-02",
        "from": "<sha256:copy/en.json#/benefits/0/title>",
        "fromBlob": "<blob:copy/en.json>",
        "reviewed": "agent",
        "target": "<sha256:copy/pl.json#/benefits/0/title>",
        "targetBlob": "<blob:copy/pl.json>"
      }
    },
    "copy:/benefits/1/text": {
      "pl": {
        "by": "machine",
        "date": "2026-12-02",
        "from": "<sha256:copy/en.json#/benefits/1/text>",
        "fromBlob": "<blob:copy/en.json>",
        "reviewed": "agent",
        "target": "<sha256:copy/pl.json#/benefits/1/text>",
        "targetBlob": "<blob:copy/pl.json>"
      }
    },
    "copy:/benefits/1/title": {
      "pl": {
        "by": "machine",
        "date": "2026-12-02",
        "from": "<sha256:copy/en.json#/benefits/1/title>",
        "fromBlob": "<blob:copy/en.json>",
        "reviewed": "agent",
        "target": "<sha256:copy/pl.json#/benefits/1/title>",
        "targetBlob": "<blob:copy/pl.json>"
      }
    },
    "copy:/date/pattern": {
      "pl": {
        "by": "machine",
        "date": "2026-12-02",
        "from": "<sha256:copy/en.json#/date/pattern>",
        "fromBlob": "<blob:copy/en.json>",
        "reviewed": "agent",
        "target": "<sha256:copy/pl.json#/date/pattern>",
        "targetBlob": "<blob:copy/pl.json>"
      }
    },
    "copy:/fitButton": {
      "pl": {
        "by": "machine",
        "date": "2026-12-02",
        "from": "<sha256:copy/en.json#/fitButton>",
        "fromBlob": "<blob:copy/en.json>",
        "reviewed": "agent",
        "target": "<sha256:copy/pl.json#/fitButton>",
        "targetBlob": "<blob:copy/pl.json>"
      }
    },
    "copy:/headline": {
      "pl": {
        "by": "machine",
        "date": "2026-12-02",
        "from": "<sha256:copy/en.json#/headline>",
        "fromBlob": "<blob:copy/en.json>",
        "reviewed": "agent",
        "target": "<sha256:copy/pl.json#/headline>",
        "targetBlob": "<blob:copy/pl.json>"
      }
    },
    "pages:compare.mdx": {
      "pl": {
        "by": "human",
        "date": "2026-12-03",
        "from": "<sha256:docs/compare.mdx>",
        "fromBlob": "<blob:docs/compare.mdx>",
        "reviewed": "human",
        "target": "<sha256:docs/pl/compare.mdx>",
        "targetBlob": "<blob:docs/pl/compare.mdx>"
      }
    },
    "pages:index.mdx": {
      "pl": {
        "by": "machine",
        "date": "2026-12-02",
        "from": "<sha256:docs/index.mdx>",
        "fromBlob": "<blob:docs/index.mdx>",
        "reviewed": "agent",
        "target": "<sha256:docs/pl/index.mdx>",
        "targetBlob": "<blob:docs/pl/index.mdx>"
      }
    },
    "pages:pricing.mdx": {
      "pl": {
        "by": "machine",
        "confirmed": "punctuation",
        "date": "2026-12-04",
        "from": "<sha256:docs/pricing.mdx>",
        "fromBlob": "<blob:docs/pricing.mdx>",
        "reviewed": "agent",
        "target": "<sha256:docs/pl/pricing.mdx>",
        "targetBlob": "<blob:docs/pl/pricing.mdx>"
      }
    }
  }
}
```

`remember.txt`:

```
i18n remember: pl: 41 pairs in memory, 39 added, 1 replaced
```

How the counts come about (for the reviewer; nothing to write): `compare.mdx` gives 18 pairs (two front matter keys, two headings, two
card titles, two card paragraphs, the table's header and three rows, the "Checked" line, four footnotes, the last paragraph),
`index.mdx` 3 (`title`, `description`, `hero.title`), `pricing.mdx` 15, the catalog 7: 43. Already in memory before: `Pricing`
(machine, 2026-11-20: replaced by the machine pair of 2026-12-04) and `- Production use.` (human: kept). Repeats of a pair added in the
same run, all fields equal, kept: the index's `hero.title` (the same as its `title`) and the copy's `headline` (the same English, the
same Polish, the same lock date). 43 - 1 replaced - 3 kept = 39 added; 2 + 39 = 41 pairs.

- [ ] **Step 7: Write `tools/i18n/README.md`**

````markdown
# i18n kit

A small tool that keeps the translations of a documentation site or an app honest: it knows which English texts each
translation was made from, refuses to lock a translation that drops a number, a link or a footnote, and gives a translator
(a person or an AI agent) everything needed for one page in one language. It runs on Node.js 24 with no dependencies.

The kit was written for the Auth-Core site and is built to be copied to other projects.

## Adopting it in a project

1. Copy the folder `tools/i18n/` into the project, unchanged. It imports nothing outside itself.
2. Write a config for the project, for example `i18n/config.json` (see "Formats" below).
3. Run `node tools/i18n/cli.mjs status --config i18n/config.json` and read what it reports.
4. For translations that exist and are good, run `node tools/i18n/cli.mjs lock --all --all --config i18n/config.json`
   once: every translation that passes the checks is recorded as made from today's English.
5. Run `node tools/i18n/cli.mjs check --config i18n/config.json` in the build, before the site is built. It exits 1 on an
   error.

## Commands

```
node tools/i18n/cli.mjs <command> --config <path> [options]
  status [--json]
  check [--json] [--unit <unit>] [--locale <locale>] [--no-lock]
  context <unit> <locale>
  lock <unit or --all> <locale or --all> [--by machine|human] [--reviewed agent|owner|human|none] [--date YYYY-MM-DD] [--prune]
  confirm <unit> --reason "<text>" [--locales a,b] [--date YYYY-MM-DD]
  remember [--locale <locale>]
```

- `status`: every unit in every target locale: `ok`, `missing`, `unlocked`, `stale` (the English changed), `edited` (the
  translation changed by hand after its lock), plus `orphan` lock entries.
- `check`: the ten checks; errors exit 1, warnings (`edited`, a glossary term not used) do not. `--no-lock` leaves out
  what depends on the lock (for a translator who has not locked yet).
- `context`: one unit in one locale as JSON: the texts, the old English of a stale unit, the rules, the glossary entries,
  the style guides, the lessons and the translation memory matches.
- `lock`: records the hashes of the English and the translation. It refuses, and writes nothing, when the check reports an
  error for a unit it would lock.
- `confirm`: after an English edit that changes no meaning (a typo, punctuation), marks the translations as made from the
  new English without touching them.
- `remember`: adds the pairs of every `ok` unit to the project's translation memory.

A unit is `<set>:<file>` for a document (`pages:pricing.mdx`) and `<set>:<JSON Pointer>` for a catalog string
(`copy:/fitButton`). Exit codes: 0 done, 1 an error or a refusal, 2 a usage error or a config that cannot be read.

## Formats

- **Config** (JSON): `project`, `root` (relative to the config's folder; every other path is relative to it), `source`,
  `targets`, `lock`, `sets`; optional `kb`, `glossary`, `lessons`, `style`, `memory`, `memoryFrom`, `ownerLocales`, `models`.
  A set is a `document` set (`source` folder, `target` with `{locale}`, `include`, `exclude`, `frontMatter` keys and
  component `props` to translate, `linkBase`) or a `catalog` set (`source` and `target` JSON files, `maxLength`). Unknown
  keys are an error.
- **Lock** (JSON, written by `lock` and `confirm`): `version`, then `units`, every key sorted; per unit and locale `from`
  and `target` (SHA-256 of the LF text), `fromBlob` and `targetBlob` (git blob ids, so git can give the old text back),
  `by`, `reviewed`, `date`, and `confirmed` after a `confirm`.
- **Glossary** (JSON): `keep` (terms that stay as written, a letter-only ending allowed) and `terms` (`en`, optional `why`,
  one key per locale). The shared glossary in `kb/glossary.json` comes first; a project term with the same `en` replaces it.
- **Lessons** (Markdown): one `## <locale>` section per locale, one line per lesson:
  `- YYYY-MM-DD (<project>): <the rule>. Why: <the finding it came from>.`
- **Translation memory** (JSON Lines, `<memory>/<locale>.jsonl`, project only): one approved pair per line, `en`, `text`,
  `by`, `reviewed`, `project`, `date`, sorted by `en`. A human pair is never replaced by a machine one.

`kb/` is the shared layer: what is true of a language, never a project's text. A project's glossary, lessons, style guides
and memory live beside its config.

## The `/translate` skill

`skill.md` is the procedure an AI agent follows to translate, review, lock and remember (in Claude Code, through
`.claude/skills/translate/SKILL.md`). It commits nothing.

## Tests

```
node --test tools/i18n/test/*.test.mjs
```

## Licence

MIT, see `LICENSE` in this folder.
````

- [ ] **Step 8: Run the tests to see them pass**

```bash
node --test tools/i18n/test/*.test.mjs
```

Expected: PASS, the summary ends with `ℹ tests 58`, `ℹ pass 58`, `ℹ fail 0`.

- [ ] **Step 9: Teeth: the stand-alone guard names an outside import**

Write `tools/i18n/lib/teeth.mjs` with the one line `import leftPad from 'left-pad';`, run
`node --test tools/i18n/test/standalone.test.mjs`. Expected: FAIL, the assertion shows `'lib/teeth.mjs: left-pad'`. Delete
`tools/i18n/lib/teeth.mjs` and run it again: `ℹ pass 1`, `ℹ fail 0`.

- [ ] **Step 10: Teeth: the end-to-end lock comparison sees a confirm that forgets the blob**

In `runConfirm` (`tools/i18n/lib/commands.mjs`), change `{ ...entry, from, fromBlob, confirmed: values.reason, date }` to
`{ ...entry, from, confirmed: values.reason, date }`, run `node --test tools/i18n/test/cli.test.mjs`. Expected: FAIL at the lock
comparison (`fromBlob` of `pages:pricing.mdx` differs). Restore the line, run it again: `ℹ pass 1`, `ℹ fail 0`, and
`git diff --stat tools/i18n/lib` prints nothing.

- [ ] **Step 11: Commit**

```bash
git add tools/i18n/test/cli.test.mjs tools/i18n/test/standalone.test.mjs tools/i18n/README.md \
  tools/i18n/test/fixture/i18n tools/i18n/test/fixture/kb tools/i18n/test/fixture/other tools/i18n/test/fixture/docs/404.mdx \
  tools/i18n/test/fixture/copy tools/i18n/test/fixture/expected
git -c user.name=Alex -c user.email=mwppl123@gmail.com commit -m "test: i18n kit end-to-end test, stand-alone guard and readme"
```

### Task 7: The `/translate` skill

**Files:**
- Create: `tools/i18n/skill.md`, `.claude/skills/translate/SKILL.md` (the repository's `.claude/skills/` folder; it is not git-ignored:
  `git check-ignore .claude/skills/translate/SKILL.md` prints nothing)
- Test: `tools/i18n/test/skill.test.mjs`
- Must not touch: every other file; in particular `tools/i18n/lib/`, `tools/i18n/cli.mjs`, the other tests and the fixture.

**Interfaces:**
- Consumes: `parseArgs`, `COMMANDS` (`lib/args.mjs`); `readText` (`lib/text.mjs`); `KIT` (`test/helpers.mjs`); the six commands and
  their outputs as Tasks 4 to 6 define them (`status --json` rows `{ unit, locale, states, oldEnglishReadable }`, the `context`
  bundle, the `check` report, the `lock` and `remember` lines).
- Produces: the procedure the site's Task 12 runs (`/translate`, `/translate learn`, `/translate --back <locale>`), and the skill entry
  Claude Code finds.

Stop and report, instead of improvising, when: the procedure would need a command or an option `lib/args.mjs` does not accept (a
change of the CLI is not this task's); a step of the spec (lines 313 to 342) cannot be written as a command of the kit plus an
instruction to the orchestrator; Claude Code does not list the skill after Step 6.

- [ ] **Step 1: Write the failing tests, `tools/i18n/test/skill.test.mjs`**

```js
// Tests of the /translate procedure (spec 0019, "The skill"): every command it tells an agent to run is one the CLI accepts, and
// it holds the spec's eight steps. skill.md is read inside each test, so a missing file fails both tests, not the file's loading.
import test from 'node:test';
import assert from 'node:assert/strict';
import { join } from 'node:path';
import { readText } from '../lib/text.mjs';
import { parseArgs, COMMANDS } from '../lib/args.mjs';
import { KIT } from './helpers.mjs';

const SKILL = join(KIT, 'skill.md');
const PLACEHOLDERS = [
  ['<config>', 'i18n/config.json'],
  ['<unit>', 'pages:pricing.mdx'],
  ['<locale>', 'pl'],
  ['<reason>', 'a typo'],
];
const STEPS = [
  '## 1. Find the work',
  '## 2. Translate',
  '## 3. Review',
  '## 4. Learn',
  '## 5. Lock',
  '## 6. Report to the owner, in Polish',
  '## 7. Hand edits',
  '## 8. Remember',
];

function commandsOf(text) {
  return [...text.matchAll(/node tools\/i18n\/cli\.mjs ([^`\n]+)/g)].map((match) => match[1].trim());
}

test('skill: every command in skill.md parses', () => {
  const commands = commandsOf(readText(SKILL));
  assert.ok(commands.length >= 10, `only ${commands.length} commands found`);
  const seen = new Set();
  for (const command of commands) {
    let line = command;
    for (const [placeholder, value] of PLACEHOLDERS) line = line.split(placeholder).join(value);
    assert.doesNotMatch(line, /<[a-z]+>/, `an unknown placeholder in: ${command}`);
    const argv = (line.match(/"[^"]*"|\S+/g) ?? []).map((token) => token.replace(/^"(.*)"$/, '$1'));
    let parsed;
    assert.doesNotThrow(() => {
      parsed = parseArgs(argv);
    }, command);
    seen.add(parsed.command);
  }
  assert.deepEqual([...seen].sort(), Object.keys(COMMANDS).sort());
});

test('skill: skill.md holds the eight steps of the spec', () => {
  const text = readText(SKILL);
  assert.deepEqual(text.split('\n').filter((line) => /^## \d\./.test(line)), STEPS);
  for (const phrase of ['commits nothing', '/translate learn', '--back <locale>', 'git cat-file blob', 'ownerLocales']) {
    assert.ok(text.includes(phrase), `skill.md says ${phrase}`);
  }
});
```

- [ ] **Step 2: Run the tests to see them fail**

```bash
node --test tools/i18n/test/*.test.mjs
```

Expected: FAIL, the summary ends with `ℹ tests 60`, `ℹ pass 58`, `ℹ fail 2`: both skill tests fail with `ENOENT` on
`tools/i18n/skill.md`; the 58 tests of Tasks 1 to 6 pass.

- [ ] **Step 3: Write the procedure, `tools/i18n/skill.md`**

````markdown
# /translate: translate, review, lock and remember with the i18n kit

You are the orchestrator of a translation run. You start the translator and reviewer subagents, run the kit's commands, and
report to the owner. The kit is `tools/i18n/`; its commands print what they found and exit 1 on an error.

`<config>` below is the path of the project's config (in Auth-Core: `site/i18n/config.json`). Run every command from the
repository root. Models: the config's `models.translator` and `models.reviewer` when it names them, otherwise the session's
default subagent model.

Three ways in:

- `/translate`: steps 1 to 8 for every unit that is `missing`, `stale` or `edited`.
- `/translate learn`: only step 7, for the `edited` units (hand edits of locked translations).
- `/translate --back <locale>`: a back-translation to Polish of the units of `<locale>` that this session changed, for the owner to
  read; it changes no file.

The skill commits nothing: the owner's usual commit rules apply. The report is your message to the owner, not a file in the
repository; what lasts is the lock, the lessons, the glossary and the memory.

## 1. Find the work

Run `node tools/i18n/cli.mjs status --json --config <config>`. Each row has a unit, a locale and its states. Group the rows with
`missing` or `stale` by locale: that is the translation work. Rows with `edited` go to step 7 first (a person's edit is never
overwritten). When no row is `missing`, `stale` or `edited`, tell the owner, in Polish, that there is nothing to translate, and
stop.

## 2. Translate

Start one translator subagent per target locale that has work, all in parallel: per locale, not per unit, because the units of
one locale share its glossary, address and tone, and one translator keeps them consistent. For each of its units, give it the
output of `node tools/i18n/cli.mjs context <unit> <locale> --config <config>` and these rules in short:

- Edit the target file in place (`files.translation` of the bundle); for a `stale` unit, change only what `englishThen` and
  `english` say has changed. For a catalog unit, change only the string at the unit's key.
- Keep the structure of the English: the same blocks in the same order, the same imports, code, link targets (internal links
  gain the locale), footnotes, numbers and kept terms. Translate the front matter keys and component props the bundle's
  `rules` names, nothing else. A catalog string stays within `rules.maxLength`.
- Use the glossary's translations, the style guides and the lessons of the bundle. Use an exact match of the translation memory
  unless the unit's context forbids it, and say so when it does not use one.
- After writing, run `node tools/i18n/cli.mjs check --unit <unit> --locale <locale> --config <config>` for each unit and fix its own
  errors, at most three rounds. A unit still failing after three rounds is reported, not locked. Before step 5 the lock is
  behind on purpose, so the translator may also run `node tools/i18n/cli.mjs check --no-lock --locale <locale> --config <config>`.

## 3. Review

Start one reviewer subagent per locale, fresh: it sees the bundles and the new translations, not the translator's reasoning. It
reports findings, one per line, each with the unit: a meaning that differs from the English, a glossary term not used, tone or
address against the style guide, typography (quotation marks, spaces, how prices and dates are written). Resume the translator
with the findings; it fixes them and runs the check again. At most two rounds; a finding still open becomes a question for the
owner.

## 4. Learn

Each fixed finding becomes one lesson, a line in the form `- YYYY-MM-DD (<project>): <the rule>. Why: <the finding it came from>.`
under the locale's `## <locale>` heading. A lesson about the language goes to the shared `tools/i18n/kb/lessons.md` and quotes at
most the word or term it is about, never a sentence of the project; a lesson about the product goes to the project's lessons file
(the config's `lessons`). A new term the run used becomes a proposed glossary entry: list it in the report, and write it to a
glossary only after the owner's yes.

## 5. Lock

For every unit that passes its check, run
`node tools/i18n/cli.mjs lock <unit> <locale> --by machine --reviewed agent --config <config>`. `lock` refuses, and writes nothing,
when the check still reports an error: then the unit goes to the report as failing.

## 6. Report to the owner, in Polish

Write the report as your message, in Polish. Per locale: the units changed, each reviewer finding and how it was fixed, the units
that failed, the open questions, the new lessons and the proposed glossary entries.

For each locale of the config's `ownerLocales` (in Auth-Core: Polish), show the full diff of the text of every changed unit, for
the owner's approval. On the owner's yes, relock those units with
`node tools/i18n/cli.mjs lock <unit> <locale> --by machine --reviewed owner --config <config>`. A correction the owner makes is a hand
edit: step 7. For the other locales give a back-translation to Polish only on request (`/translate --back <locale>`).

## 7. Hand edits

For each unit whose state is `edited` (also the whole of `/translate learn`): read the text that was locked with
`git cat-file blob <targetBlob>` (the `targetBlob` of the unit's lock entry in the config's lock file), and compare it with the
person's text in the target file. Turn each difference into a lesson (step 4's rules decide shared or project), and a difference in
a term into a glossary proposal. Then, when the check passes, lock the person's text:
`node tools/i18n/cli.mjs lock <unit> <locale> --by human --reviewed human --config <config>`, or for a locale of `ownerLocales`
`node tools/i18n/cli.mjs lock <unit> <locale> --by human --reviewed owner --config <config>`.

An English edit that changes no meaning (a typo, punctuation) needs no translation: on the owner's word, run
`node tools/i18n/cli.mjs confirm <unit> --reason "<reason>" --config <config>` instead.

## 8. Remember

After the owner approves the run, add its pairs to the translation memory, for each locale of the run:
`node tools/i18n/cli.mjs remember --locale <locale> --config <config>`. It reads only `ok` units, so a unit that failed is not
remembered.
````

- [ ] **Step 4: Write the skill entry, `.claude/skills/translate/SKILL.md`**

```markdown
---
name: translate
description: Translate, review, lock and remember the site's texts with the i18n kit in tools/i18n. Use for /translate, /translate learn and /translate --back <locale>.
---

Read `tools/i18n/skill.md` and follow it exactly.
```

Check it:

```bash
grep -c "Read \`tools/i18n/skill.md\` and follow it exactly." .claude/skills/translate/SKILL.md
git check-ignore .claude/skills/translate/SKILL.md
```

Expected: `1`, then nothing (exit 1: the file is not ignored).

- [ ] **Step 5: Run the tests to see them pass**

```bash
node --test tools/i18n/test/*.test.mjs
```

Expected: PASS, the summary ends with `ℹ tests 60`, `ℹ pass 60`, `ℹ fail 0`.

- [ ] **Step 6: Teeth: a command the CLI would refuse**

In `tools/i18n/skill.md`, step 5, change `--reviewed agent` to `--reviewed robot`, run `node --test tools/i18n/test/skill.test.mjs`.
Expected: FAIL in `skill: every command in skill.md parses` (`--reviewed must be agent, owner, human or none`). Restore it and run
again: `ℹ pass 2`, `ℹ fail 0`.

- [ ] **Step 7: Commit**

```bash
git add tools/i18n/skill.md tools/i18n/test/skill.test.mjs .claude/skills/translate/SKILL.md
git -c user.name=Alex -c user.email=mwppl123@gmail.com commit -m "feat: translate skill"
```

---

### Task 8: Site: one list of locales and the copy catalogs (`en`, `pl`), the pure functions over them

Moves every string a component says into `site/src/copy/en.json` and `site/src/copy/pl.json`, adds the one list of locales, and makes
the pure functions (`paths.mjs`, `versions.mjs`, `footnote-labels.mjs`, `checks.mjs`) read the list and the catalogs instead of
`'pl'` branches. The components still use their own strings until Task 9, so the site builds and renders exactly as before at the
end of this task; `START_COPY` and `otherLanguagePath` stay until Task 9 removes their last users (Hero, StartBento, Footer).

**Files:**
- Create: `site/src/lib/locales.mjs`
- Create: `site/src/lib/copy.mjs`
- Create: `site/src/lib/summaries.mjs`
- Create: `site/src/copy/en.json`
- Create: `site/src/copy/pl.json`
- Modify: `site/src/lib/paths.mjs` (whole file, lines 1-30)
- Modify: `site/src/lib/versions.mjs` (lines 1-5 and 12-21)
- Modify: `site/src/lib/footnote-labels.mjs` (whole file, lines 1-42)
- Modify: `site/scripts/checks.mjs` (lines 1-6, 29-52, 54)
- Test: `site/scripts/prebuild.test.mjs` (lines 4-7, after 22, after 68, 123-127, 222-239, 269-289, 310-329)

**Interfaces:**
- Consumes: nothing new (the current strings of `site/src/lib/start-copy.mjs`, `Footer.astro`, `VersionList.astro`,
  `footnote-labels.mjs`, `versions.mjs`, `astro.config.mjs`, `compare.mdx`, `404.md`).
- Produces:
  - `site/src/lib/locales.mjs`: `SOURCE = 'en'`; `LOCALES: { code: string, label: string, lang: string }[]` (here `en`, `pl`);
    `CODES: string[]`; `TARGETS: string[]` (`CODES` without `SOURCE`); `BINDING_LOCALES = ['de', 'fr', 'es', 'uk']`.
  - `site/src/lib/copy.mjs`: `CATALOGS: Record<code, Catalog>`; `copyFor(code): Catalog` (throws
    `copyFor: no catalog for the locale "<code>" (site/src/copy/<code>.json)`); `cssString(text): string`.
  - `site/src/lib/summaries.mjs`: `SUMMARIES: Record<code, Record<version, string>>`; `summariesFor(code)` (throws
    `summariesFor: no summaries for the locale "<code>" (site/src/data/version-summaries.<code>.json)`).
  - `site/src/lib/paths.mjs`: `BASE`, `REPO = 'https://github.com/MckCieply/Auth-Core/blob/main/'`, `withBase(path)`,
    `pagePath(code, slug)`, `slugOf(id, locales = LOCALES)`, `langOf(id, locales = LOCALES): code`,
    `languagePaths(id, locales = LOCALES): { code, lang, label, href }[]`; `otherLanguagePath(id)` kept for Task 9 to remove.
  - `site/src/lib/versions.mjs`: `formatDate(date, code)` reads `copyFor(code).date`.
  - `site/src/lib/footnote-labels.mjs`: `localeOfFile(fileURL): code`, `relabelHeading(node, ctx, sources)`,
    `relabelBackLink(node, ctx, sources)`, default export unchanged in shape.
  - `site/scripts/checks.mjs`: `summaryFile(code)`, `SUMMARY_FILES` built from `CODES`, `checkSummaries(versions, files)` over
    `Object.entries(files)`.
  - Catalog shape (`Catalog`), top-level keys in this order: `start`, `footer`, `versions`, `sources`, `date`, `nav`, `compare`,
    `notFound`; 87 string leaves.

**Stop conditions:** the `start copy equal` check of Step 4 fails (a string differs from `START_COPY`); a test outside the ones this
task names fails; the build of Step 10 does not print `check-links ok: 14 pages`; a change would touch a file outside the list.

- [ ] **Step 1: Install the site's packages if the worktree has none**

Run: `cd site && ( [ -d node_modules ] || npm ci ) && ls node_modules/@astrojs/starlight/package.json`
Expected: `node_modules/@astrojs/starlight/package.json` (after `added <n> packages` when `npm ci` ran).

- [ ] **Step 2: Write the failing tests**

Edit `site/scripts/prebuild.test.mjs` as follows (line numbers are those of the file at `a14f0fe`; apply the edits from the bottom
up so the numbers above stay valid, or match the quoted lines).

(a) Replace lines 310-329 (the test `footnote labels: the heading reads Sources or Źródła, only Polish pages relabel back links`)
with:

```js
function footnotesOn(url) {
  const heading = { type: 'element', tagName: 'h2', properties: { id: 'footnote-label', className: ['sr-only'] }, children: [{ type: 'text', value: 'Footnotes' }] };
  const link = { type: 'element', tagName: 'a', properties: { ariaLabel: 'Back to reference 1' }, children: [{ type: 'text', value: String.fromCharCode(0x21a9) }] };
  const plugin = footnoteLabels({ fileURL: new URL(url) });
  const ctx = {
    removeChildAt: (node, index) => node.children.splice(index, 1),
    appendChild: (node, child) => node.children.push(child),
    setProperty: (node, key, value) => { node.properties[key] = value; },
  };
  plugin.element[0].visit(heading, ctx);
  plugin.element[1].visit(link, ctx);
  assert.ok(!heading.properties.className.includes('sr-only'), 'heading must be visible');
  assert.equal(link.children.map((c) => c.value).join(''), String.fromCharCode(0x21a9, 0xfe0e));
  return { heading: heading.children.map((c) => c.value).join(''), label: link.properties.ariaLabel };
}

test('footnote labels: the heading and the back label are the catalog\'s for each locale', () => {
  for (const code of Object.keys(CATALOGS)) {
    const url = 'file:///C:/x/site/src/content/docs/' + (code === SOURCE ? '' : code + '/') + 'compare.mdx';
    const { heading, back } = copyFor(code).sources;
    assert.deepEqual(footnotesOn(url), { heading, label: back + ' 1' }, code);
  }
  assert.deepEqual(footnotesOn('file:///C:/x/site/src/content/docs/pl/compare.mdx'), { heading: 'Źródła', label: 'Powrót do odwołania 1' });
  assert.deepEqual(footnotesOn('file:///C:/x/site/src/content/docs/compare.mdx'), { heading: 'Sources', label: 'Back to reference 1' });
});

test('footnote labels: the locale comes from the folder of the page, with either slash', () => {
  const BS = String.fromCharCode(92);
  assert.equal(localeOfFile(new URL('file:///C:/x/site/src/content/docs/pl/fit.mdx')), 'pl');
  assert.equal(localeOfFile({ pathname: ['C:', 'x', 'site', 'src', 'content', 'docs', 'pl', 'fit.mdx'].join(BS) }), 'pl');
  assert.equal(localeOfFile(new URL('file:///C:/x/site/src/content/docs/fit.mdx')), 'en');
  assert.equal(localeOfFile(new URL('file:///C:/x/site/src/content/docs/plan.mdx')), 'en');
  assert.equal(localeOfFile(undefined), 'en');
});
```

The test `footnote labels: a back link keeps its children in order` (lines 331-343) stays as it is.

(b) Replace lines 269-289 (the `readText` import, the `START_COPY` import, `shapeOf` and the two tests `start copy: English and Polish
have the same keys and list lengths` and `start copy: the headline is the title of the Start page in both languages`) with:

```js
import { readFileSync as readText } from 'node:fs';
import { STEP_YAML } from '../src/lib/start-copy.mjs';

function shapeOf(value) {
  if (Array.isArray(value)) return value.map(shapeOf);
  if (value && typeof value === 'object') {
    return Object.fromEntries(Object.keys(value).sort().map((key) => [key, shapeOf(value[key])]));
  }
  return typeof value;
}

function leavesOf(value, path = '') {
  if (value && typeof value === 'object') return Object.entries(value).flatMap(([key, child]) => leavesOf(child, path + '/' + key));
  return [[path, value]];
}

test('copy: every catalog has the keys and list lengths of the English', () => {
  assert.equal(Object.keys(CATALOGS)[0], SOURCE);
  for (const [code, catalog] of Object.entries(CATALOGS)) assert.deepEqual(shapeOf(catalog), shapeOf(CATALOGS[SOURCE]), code);
});

test('copy: every leaf of the English catalog is a non-empty string, the top-level keys in order', () => {
  assert.deepEqual(Object.keys(CATALOGS[SOURCE]), ['start', 'footer', 'versions', 'sources', 'date', 'nav', 'compare', 'notFound']);
  const leaves = leavesOf(CATALOGS[SOURCE]);
  assert.equal(leaves.length, 87);
  for (const [path, value] of leaves) assert.ok(typeof value === 'string' && value.trim() !== '', path);
});

test('copy: a locale without a catalog throws, naming the file', () => {
  assert.throws(() => copyFor('xx'), /copyFor: no catalog for the locale "xx" \(site\/src\/copy\/xx\.json\)/);
  assert.equal(copyFor(SOURCE), CATALOGS[SOURCE]);
});

test('copy: cssString quotes a label for a CSS content property', () => {
  const BS = String.fromCharCode(92);
  assert.equal(cssString('Pick it when'), "'Pick it when'");
  assert.equal(cssString("l'heure"), "'l" + BS + "'heure'");
  assert.equal(cssString('a' + BS + 'b'), "'a" + BS + BS + "b'");
});

test('copy: the headline is the title and the hero title of the Start page in every catalog', () => {
  for (const code of Object.keys(CATALOGS)) {
    const file = 'src/content/docs/' + (code === SOURCE ? '' : code + '/') + 'index.mdx';
    const text = readText(file, 'utf8').replace(/\r\n/g, '\n');
    assert.equal(/^title: (.*)$/m.exec(text)?.[1], copyFor(code).start.headline, file);
    assert.equal(/^  title: (.*)$/m.exec(text)?.[1], copyFor(code).start.headline, file + ' hero.title');
  }
});

test('summaries: summariesFor gives the file of the locale and throws for another', () => {
  assert.equal(summariesFor(SOURCE), SUMMARIES[SOURCE]);
  assert.deepEqual(Object.keys(SUMMARIES), Object.keys(CATALOGS));
  assert.throws(() => summariesFor('xx'), /summariesFor: no summaries for the locale "xx" \(site\/src\/data\/version-summaries\.xx\.json\)/);
});
```

The test `start copy: the YAML of step 1 is the README example` (lines 291-295) stays as it is, after the new block.

(c) Replace lines 222-239 (the tests `language link: Start and inner pages, both ways` and `paths: pagePath and withBase add the base
path`) with:

```js
const hrefs = (id) => languagePaths(id, SIX).map((link) => link.href);
const START = { en: '/Auth-Core/', pl: '/Auth-Core/pl/', de: '/Auth-Core/de/', fr: '/Auth-Core/fr/', es: '/Auth-Core/es/', uk: '/Auth-Core/uk/' };

test('language links: from each Start page, the other five Start pages', () => {
  assert.deepEqual(hrefs(''), ['/Auth-Core/pl/', '/Auth-Core/de/', '/Auth-Core/fr/', '/Auth-Core/es/', '/Auth-Core/uk/']);
  assert.deepEqual(hrefs('index'), hrefs(''));
  assert.deepEqual(hrefs('de'), ['/Auth-Core/', '/Auth-Core/pl/', '/Auth-Core/fr/', '/Auth-Core/es/', '/Auth-Core/uk/']);
  assert.deepEqual(hrefs('de/index'), hrefs('de'));
  assert.deepEqual(hrefs('pl'), ['/Auth-Core/', '/Auth-Core/de/', '/Auth-Core/fr/', '/Auth-Core/es/', '/Auth-Core/uk/']);
  for (const { code } of SIX) {
    const others = SIX.filter((locale) => locale.code !== code).map((locale) => START[locale.code]);
    assert.deepEqual(hrefs(code === 'en' ? '' : code), others, code);
    assert.deepEqual(hrefs(code === 'en' ? 'index' : code + '/index'), others, code + '/index');
  }
});

test('language links: from each inner page, the same page in the other five', () => {
  assert.deepEqual(hrefs('fit'), ['/Auth-Core/pl/fit/', '/Auth-Core/de/fit/', '/Auth-Core/fr/fit/', '/Auth-Core/es/fit/', '/Auth-Core/uk/fit/']);
  assert.deepEqual(hrefs('de/fit'), ['/Auth-Core/fit/', '/Auth-Core/pl/fit/', '/Auth-Core/fr/fit/', '/Auth-Core/es/fit/', '/Auth-Core/uk/fit/']);
  assert.deepEqual(hrefs('uk/versions/'), ['/Auth-Core/versions/', '/Auth-Core/pl/versions/', '/Auth-Core/de/versions/', '/Auth-Core/fr/versions/', '/Auth-Core/es/versions/']);
  for (const { code } of SIX) {
    const others = SIX.filter((locale) => locale.code !== code).map((locale) => START[locale.code] + 'compare/');
    assert.deepEqual(hrefs(code === 'en' ? 'compare' : code + '/compare'), others, code);
  }
});

test('language links: each link carries the label and lang of its locale; the site list gives every other locale', () => {
  assert.deepEqual(languagePaths('fr/compare', SIX).map(({ code, lang, label }) => [code, lang, label]), [
    ['en', 'en', 'English'], ['pl', 'pl', 'Polski'], ['de', 'de', 'Deutsch'], ['es', 'es', 'Español'], ['uk', 'uk', 'Українська'],
  ]);
  assert.deepEqual(languagePaths('fit').map((link) => link.code), TARGETS);
  assert.deepEqual(languagePaths(TARGETS[0] + '/fit').map((link) => link.code), CODES.filter((code) => code !== TARGETS[0]));
});

test('paths: pagePath and withBase add the base path; slugOf and langOf read the locale folder', () => {
  assert.equal(BASE, '/Auth-Core/');
  assert.equal(pagePath('en', ''), '/Auth-Core/');
  assert.equal(pagePath('pl', ''), '/Auth-Core/pl/');
  assert.equal(pagePath('pl', 'license'), '/Auth-Core/pl/license/');
  assert.equal(pagePath('uk', 'fit'), '/Auth-Core/uk/fit/');
  assert.equal(withBase('/favicon.svg'), '/Auth-Core/favicon.svg');
  assert.equal(slugOf('pl/compare'), 'compare');
  assert.equal(slugOf('de/index', SIX), '');
  assert.equal(slugOf('404'), '404');
  assert.equal(slugOf('pl/404'), '404');
  assert.equal(langOf('pl/fit'), 'pl');
  assert.equal(langOf('fit'), 'en');
  assert.equal(langOf(''), 'en');
  assert.equal(langOf('uk/fit', SIX), 'uk');
});
```

(d) Replace lines 123-127 (the test `dates: a malformed date or language throws`) with:

```js
test('dates: a malformed date, or a locale without a catalog, throws', () => {
  assert.throws(() => formatDate('2026-1-5', 'en'), /expected YYYY-MM-DD/);
  assert.throws(() => formatDate('2026-13-01', 'en'), /no such date/);
  assert.throws(() => formatDate('2026-11-24', 'xx'), /copyFor: no catalog for the locale "xx"/);
});

test('dates: the pattern and the month names come from the catalog of the locale', () => {
  for (const code of Object.keys(CATALOGS)) {
    const { months, pattern } = copyFor(code).date;
    assert.equal(months.length, 12, code);
    assert.equal(formatDate('2026-11-24', code), pattern.replace('{d}', '24').replace('{m}', months[10]).replace('{y}', '2026'), code);
  }
});
```

The test `dates: every month in both languages, the day without a leading zero` (lines 110-121) stays as it is: its English and
Polish month names are literals, so it fails if a catalog's months change.

(e) After line 68 (the end of the test `summaries: a file that is not an object from version to text is named`), insert:

```js

test('summaries: one file per locale of the list', () => {
  assert.equal(summaryFile('de'), 'src/data/version-summaries.de.json');
  assert.deepEqual(Object.keys(SUMMARY_FILES), CODES);
  for (const code of CODES) assert.equal(SUMMARY_FILES[code], summaryFile(code));
});

test('summaries: a third language is checked like the others', () => {
  assert.deepEqual(checkSummaries(versions, { pl: goodPl, en: goodEn, de: { '0.2.0': 'X.' } }), [
    'src/data/version-summaries.de.json: no summary for 0.1.0',
  ]);
});
```

(f) After line 22 (`const both = (pl, en) => ({ pl, en });`), insert:

```js
const SIX = [
  { code: 'en', label: 'English', lang: 'en' },
  { code: 'pl', label: 'Polski', lang: 'pl' },
  { code: 'de', label: 'Deutsch', lang: 'de' },
  { code: 'fr', label: 'Français', lang: 'fr' },
  { code: 'es', label: 'Español', lang: 'es' },
  { code: 'uk', label: 'Українська', lang: 'uk' },
];

test('locales: English is the source and first, the targets are the rest in order', () => {
  assert.equal(SOURCE, 'en');
  assert.equal(LOCALES[0].code, SOURCE);
  assert.deepEqual(CODES, LOCALES.map((locale) => locale.code));
  assert.deepEqual(TARGETS, CODES.slice(1));
  assert.deepEqual(BINDING_LOCALES, ['de', 'fr', 'es', 'uk']);
  assert.deepEqual(LOCALES.slice(0, 2), SIX.slice(0, 2));
  for (const locale of LOCALES) assert.deepEqual(Object.keys(locale), ['code', 'label', 'lang']);
});
```

(g) Replace lines 4-7 (the four imports from `./checks.mjs`, `versions.mjs`, `paths.mjs` and `footnote-labels.mjs`) with:

```js
import { checkSummaries, checkParity, checkBodies, pickPython, outcomeOf, brokenLinks, SUMMARY_LIMIT, SUMMARY_FILES, summaryFile } from './checks.mjs';
import { formatDate, splitBody, firstSentence, findRawHtml, serverVersions } from '../src/lib/versions.mjs';
import { languagePaths, langOf, pagePath, withBase, slugOf, BASE } from '../src/lib/paths.mjs';
import footnoteLabels, { localeOfFile } from '../src/lib/footnote-labels.mjs';
import { BINDING_LOCALES, CODES, LOCALES, SOURCE, TARGETS } from '../src/lib/locales.mjs';
import { CATALOGS, copyFor, cssString } from '../src/lib/copy.mjs';
import { SUMMARIES, summariesFor } from '../src/lib/summaries.mjs';
```

- [ ] **Step 3: Run the tests to see them fail**

Run: `cd site && node --test --test-reporter=tap scripts/*.test.mjs 2>&1 | tail -12`
Expected: the run stops before any test with `ERR_MODULE_NOT_FOUND` for `site/src/lib/locales.mjs` (the file does not exist yet), and
`# fail 1` (the file counts as one failed test).

- [ ] **Step 4: Write the list of locales and the catalogs**

Create `site/src/lib/locales.mjs`:

```js
// The languages of the site (spec 0019, Locales and paths), in the order of the footer and the language picker.
// English is the source and is served at the root; every other code is the folder of its pages
// (src/content/docs/<code>/) and the first segment of its paths. This file and the catalogs are the only places in
// site/src/ and site/scripts/ that write a locale code as a string (guard: prebuild.test.mjs).
export const SOURCE = 'en';

export const LOCALES = [
  { code: 'en', label: 'English', lang: 'en' },
  { code: 'pl', label: 'Polski', lang: 'pl' },
];

export const CODES = LOCALES.map((locale) => locale.code);
export const TARGETS = CODES.filter((code) => code !== SOURCE);

// The locales whose License and Pricing pages show the binding-English note (spec 0019, Pages).
export const BINDING_LOCALES = ['de', 'fr', 'es', 'uk'];
```

Create `site/src/copy/en.json` (the `start` object is `START_COPY.en` of `site/src/lib/start-copy.mjs` as it is; `footer` and
`versions` are the `TEXT.en` objects of `Footer.astro` and `VersionList.astro` without `other` and `otherLang`; `versions.note` is
spec Appendix A; `sources` from `footnote-labels.mjs`; `date` from `versions.mjs`; `nav` from the sidebar of `astro.config.mjs`;
`compare` from `compare.mdx` line 32; `notFound` from `404.md` line 8):

```json
{
  "start": {
    "latest": "latest",
    "headline": "Sign-in for products used by many companies.",
    "subline": "Auth-Core is a .NET service that runs next to your product, at /auth on your domain. It handles sign-in, password reset, invitations, companies and roles. Your backend checks its tokens offline, in any language.",
    "fitButton": "Check if it fits",
    "quickstartButton": "Quickstart on GitHub",
    "factsLabel": "Facts",
    "facts": [
      ".NET 10",
      "PostgreSQL",
      "Docker, linux/amd64",
      "RS256 JWT + JWKS",
      "REST API, your own screens"
    ],
    "benefitsHeading": "What you get",
    "benefits": [
      {
        "title": "Login you build once.",
        "text": "One container and a database give you sign-in, sessions, password reset, email verification, invitations, companies and roles. The same in every product."
      },
      {
        "title": "Safe defaults.",
        "text": "The refresh token sits in an HttpOnly cookie and rotates on every use. The access token lasts 10 minutes and lives in memory only. Lockout, rate limits and an audit log are on from the start."
      },
      {
        "title": "Out of your API path.",
        "text": "Your backend checks each token against public keys it caches. Your API calls never pass through Auth-Core."
      },
      {
        "title": "Your data, your server.",
        "text": "Users stay in your PostgreSQL database and you pay no per-user fee. Sign-in with Google, Microsoft and GitHub is there when you turn it on."
      }
    ],
    "diagramHeading": "How it sits next to your product",
    "diagram": {
      "frontend": {
        "name": "Your frontend",
        "text": "draws the login, reset and invitation screens"
      },
      "proxy": {
        "name": "Your reverse proxy",
        "text": "HTTPS, one domain"
      },
      "auth": {
        "path": "/auth",
        "name": "Auth-Core",
        "text": "issues tokens, serves the keys, manages companies"
      },
      "api": {
        "path": "/api",
        "name": "your backend",
        "text": "checks the JWT offline"
      }
    },
    "licenceHeading": "License and price",
    "licenceText": "Source-available under the Business Source License 1.1. Free for development, testing and evaluation, for personal non-commercial projects, and for non-commercial use by non-profit or educational organisations. A company running it in production, even internally, needs a commercial licence: EUR 490 a year per product, net of VAT, any number of users. Each version becomes Apache 2.0 three years after it is published.",
    "licenceLink": "See pricing and what is free",
    "fitHeading": "Is it for me?",
    "goodFitHeading": "A good fit if",
    "goodFit": [
      "you build a product where companies, their members and roles matter",
      "your backend can check a JWT, in any language",
      "you can run a Linux server with Docker, a domain and an SMTP relay"
    ],
    "elsewhereHeading": "Look elsewhere if",
    "elsewhere": [
      "you want ready-made login screens: your frontend draws them",
      "you need MFA today: it is planned, with no date",
      "several products must share one pool of users",
      "you need SAML, SCIM or LDAP"
    ],
    "versionsHeading": "Latest versions",
    "versionsLink": "All versions and the changelog",
    "stepsHeading": "Three steps to the first sign-in",
    "steps": [
      {
        "title": "Declare permissions.",
        "text": "List the permissions your code checks and the roles a new company starts with, in one YAML file."
      },
      {
        "title": "Run it on your server.",
        "text": "A production compose file and a guide take you from a Linux server with Docker, a domain and an SMTP relay to a first sign-in."
      },
      {
        "title": "Create the first company.",
        "text": "One command creates the company, a second invites its admin. The admin invites the rest."
      }
    ]
  },
  "footer": {
    "server": "Server: BSL 1.1.",
    "open": "Clients, samples and docs: MIT.",
    "photo": "City photo: Unsplash License.",
    "edit": "Edit this page on GitHub"
  },
  "versions": {
    "latest": "Latest",
    "upgrading": "Upgrading",
    "release": "GitHub Release",
    "image": "Image",
    "python": "The Python package auth-core-fastapi has its own releases:",
    "pythonLink": "the python-v releases on GitHub",
    "note": "The details below are in English, as in the changelog."
  },
  "sources": {
    "heading": "Sources",
    "back": "Back to reference"
  },
  "date": {
    "months": ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"],
    "pattern": "{d} {m} {y}"
  },
  "nav": {
    "fit": "Is it for me?",
    "compare": "Comparison",
    "pricing": "Pricing",
    "license": "License",
    "versions": "Versions"
  },
  "compare": {
    "pickLabel": "Pick it when",
    "insteadLabel": "Auth-Core instead when"
  },
  "notFound": "This page does not exist. Use the menu or the search above."
}
```

Create `site/src/copy/pl.json` (the same sources, Polish side; `versions.note` is the Polish note that exists today, Appendix A):

```json
{
  "start": {
    "latest": "najnowsza",
    "headline": "Logowanie dla produktów, z których korzysta wiele firm.",
    "subline": "Auth-Core to usługa w .NET, która działa obok Twojego produktu, pod /auth w Twojej domenie. Obsługuje logowanie, reset hasła, zaproszenia, firmy i role. Twój backend sprawdza jej tokeny offline, w dowolnym języku.",
    "fitButton": "Sprawdź, czy pasuje",
    "quickstartButton": "Szybki start na GitHubie",
    "factsLabel": "Fakty",
    "facts": [
      ".NET 10",
      "PostgreSQL",
      "Docker, linux/amd64",
      "RS256 JWT + JWKS",
      "REST API, Twoje ekrany"
    ],
    "benefitsHeading": "Co dostajesz",
    "benefits": [
      {
        "title": "Logowanie budujesz raz.",
        "text": "Jeden kontener i baza dają logowanie, sesje, reset hasła, weryfikację e-maila, zaproszenia, firmy i role. Tak samo w każdym produkcie."
      },
      {
        "title": "Bezpieczne od startu.",
        "text": "Refresh token siedzi w ciasteczku HttpOnly i zmienia się przy każdym użyciu. Access token żyje 10 minut, tylko w pamięci. Blokada konta, limity zapytań i log audytu działają od pierwszego dnia."
      },
      {
        "title": "Poza ścieżką Twojego API.",
        "text": "Twój backend sprawdza każdy token kluczami publicznymi z cache. Wywołania Twojego API nie przechodzą przez Auth-Core."
      },
      {
        "title": "Twoje dane, Twój serwer.",
        "text": "Użytkownicy zostają w Twojej bazie PostgreSQL i nie płacisz za użytkownika. Logowanie przez Google, Microsoft i GitHub włączasz, kiedy chcesz."
      }
    ],
    "diagramHeading": "Jak to stoi obok Twojego produktu",
    "diagram": {
      "frontend": {
        "name": "Twój frontend",
        "text": "rysuje ekrany logowania, resetu i zaproszeń"
      },
      "proxy": {
        "name": "Twój reverse proxy",
        "text": "HTTPS, jedna domena"
      },
      "auth": {
        "path": "/auth",
        "name": "Auth-Core",
        "text": "wydaje tokeny, udostępnia klucze, zarządza firmami"
      },
      "api": {
        "path": "/api",
        "name": "Twój backend",
        "text": "sprawdza JWT offline"
      }
    },
    "licenceHeading": "Licencja i cena",
    "licenceText": "Kod dostępny na licencji Business Source License 1.1. Za darmo do developmentu, testów i oceny, do projektów osobistych bez celów komercyjnych oraz do niekomercyjnego użytku organizacji non-profit i edukacyjnych. Firma, która uruchamia go produkcyjnie, nawet wewnętrznie, potrzebuje licencji komercyjnej: 490 EUR netto rocznie za produkt, dowolna liczba użytkowników. Każda wersja przechodzi na Apache 2.0 trzy lata po publikacji.",
    "licenceLink": "Cennik i co jest za darmo",
    "fitHeading": "Czy to dla mnie?",
    "goodFitHeading": "Pasuje, jeśli",
    "goodFit": [
      "budujesz produkt, w którym liczą się firmy, ich członkowie i role",
      "Twój backend umie sprawdzić JWT, w dowolnym języku",
      "możesz utrzymać serwer z Linuksem, Dockerem, domeną i SMTP"
    ],
    "elsewhereHeading": "Szukaj gdzie indziej, jeśli",
    "elsewhere": [
      "chcesz gotowych ekranów logowania: rysuje je Twój frontend",
      "potrzebujesz MFA już dziś: jest w planach, bez daty",
      "kilka produktów ma dzielić jedną pulę użytkowników",
      "potrzebujesz SAML, SCIM albo LDAP"
    ],
    "versionsHeading": "Najnowsze wersje",
    "versionsLink": "Wszystkie wersje i changelog",
    "stepsHeading": "Trzy kroki do pierwszego logowania",
    "steps": [
      {
        "title": "Zadeklaruj uprawnienia.",
        "text": "W jednym pliku YAML wypisz uprawnienia, które sprawdza Twój kod, i role, z którymi startuje nowa firma."
      },
      {
        "title": "Uruchom na swoim serwerze.",
        "text": "Gotowy plik compose i przewodnik prowadzą od serwera z Linuksem, Dockerem, domeną i SMTP do pierwszego logowania."
      },
      {
        "title": "Załóż pierwszą firmę.",
        "text": "Jedno polecenie tworzy firmę, drugie zaprasza jej admina. Admin zaprasza resztę."
      }
    ]
  },
  "footer": {
    "server": "Serwer: BSL 1.1.",
    "open": "Klienty, przykłady i dokumentacja: MIT.",
    "photo": "Zdjęcie miasta: licencja Unsplash.",
    "edit": "Edytuj tę stronę na GitHubie"
  },
  "versions": {
    "latest": "Najnowsza",
    "upgrading": "Aktualizacja",
    "release": "Wydanie na GitHubie",
    "image": "Obraz",
    "python": "Pakiet Pythona auth-core-fastapi ma własne wydania:",
    "pythonLink": "wydania python-v na GitHubie",
    "note": "Szczegóły poniżej są po angielsku, jak w changelogu."
  },
  "sources": {
    "heading": "Źródła",
    "back": "Powrót do odwołania"
  },
  "date": {
    "months": ["sty", "lut", "mar", "kwi", "maj", "cze", "lip", "sie", "wrz", "paź", "lis", "gru"],
    "pattern": "{d} {m} {y}"
  },
  "nav": {
    "fit": "Czy to dla mnie?",
    "compare": "Porównanie",
    "pricing": "Cennik",
    "license": "Licencja",
    "versions": "Wersje"
  },
  "compare": {
    "pickLabel": "Wybierz, gdy",
    "insteadLabel": "Auth-Core zamiast tego, gdy"
  },
  "notFound": "Ta strona nie istnieje. Skorzystaj z menu albo wyszukiwania powyżej."
}
```

Both files: UTF-8 without a byte-order mark, LF, a final newline, written with the Write tool. Then prove the `start` objects are the
current `START_COPY` (a typo here would change the Start page):

Run:
```bash
cd site && node --input-type=module -e "
import assert from 'node:assert/strict';
import { START_COPY } from './src/lib/start-copy.mjs';
import en from './src/copy/en.json' with { type: 'json' };
import pl from './src/copy/pl.json' with { type: 'json' };
assert.deepEqual(en.start, START_COPY.en);
assert.deepEqual(pl.start, START_COPY.pl);
console.log('start copy equal');"
```
Expected: `start copy equal`. Any `AssertionError` is a stop: fix the catalog string it names, never `START_COPY`.

- [ ] **Step 5: Write `copy.mjs` and `summaries.mjs`**

Create `site/src/lib/copy.mjs`:

```js
// The copy catalogs (spec 0019, Copy catalogs): everything a component says, one nested JSON file per locale with the
// same keys (src/copy/<code>.json). Components and the Starlight config read them through copyFor; the i18n kit checks
// them as the set "copy".
import en from '../copy/en.json' with { type: 'json' };
import pl from '../copy/pl.json' with { type: 'json' };

export const CATALOGS = { en, pl };

export function copyFor(code) {
  if (!Object.hasOwn(CATALOGS, code)) {
    throw new Error('copyFor: no catalog for the locale ' + JSON.stringify(code) + ' (site/src/copy/' + code + '.json)');
  }
  return CATALOGS[code];
}

// A label as a CSS string, for a custom property that a content declaration reads (Pick it when -> 'Pick it when').
const BACKSLASH = String.fromCharCode(92);
export function cssString(text) {
  return "'" + String(text).split(BACKSLASH).join(BACKSLASH + BACKSLASH).split("'").join(BACKSLASH + "'") + "'";
}
```

Create `site/src/lib/summaries.mjs`:

```js
// The version summaries per locale (spec 0019, Version summaries): src/data/version-summaries.<code>.json. The English is
// written by hand; the other files are translations that the i18n kit checks as the set "summaries".
import en from '../data/version-summaries.en.json' with { type: 'json' };
import pl from '../data/version-summaries.pl.json' with { type: 'json' };

export const SUMMARIES = { en, pl };

export function summariesFor(code) {
  if (!Object.hasOwn(SUMMARIES, code)) {
    throw new Error('summariesFor: no summaries for the locale ' + JSON.stringify(code) + ' (site/src/data/version-summaries.' + code + '.json)');
  }
  return SUMMARIES[code];
}
```

- [ ] **Step 6: Rewrite `paths.mjs`**

Replace the whole of `site/src/lib/paths.mjs` (lines 1-30) with:

```js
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
```

- [ ] **Step 7: `formatDate` reads the catalog**

In `site/src/lib/versions.mjs`, replace lines 1-5 (the header comment and `MONTHS`) with:

```js
// Pure functions over versions.json (the output of release-notes.py --all-json). Shared by the components and the tests.
import { copyFor } from './copy.mjs';
```

and replace lines 12-21 (the comment above `formatDate` and the function) with:

```js
// '2026-11-24' -> '24 Nov 2026' in English, '24 lis 2026' in Polish: the month names and the pattern come from the
// locale's catalog (date.months, date.pattern). From the string, never through Date or Intl.
export function formatDate(date, code) {
  const found = /^(\d{4})-(\d{2})-(\d{2})$/.exec(String(date));
  if (!found) throw new Error('formatDate: expected YYYY-MM-DD, got ' + JSON.stringify(date));
  const { months, pattern } = copyFor(code).date;
  const month = Number(found[2]);
  const day = Number(found[3]);
  if (month < 1 || month > 12 || day < 1 || day > 31) throw new Error('formatDate: no such date ' + date);
  return pattern.replace('{d}', () => String(day)).replace('{m}', () => months[month - 1]).replace('{y}', () => found[1]);
}
```

(The replacer functions keep a `$` in a month name from being read as a replacement pattern.)

- [ ] **Step 8: The footnote labels read the catalog of the page's folder**

Replace the whole of `site/src/lib/footnote-labels.mjs` (lines 1-42) with:

```js
// Satteri hast plugin: the footnote heading reads the catalog's sources.heading on every page, and the back links' labels
// start with sources.back. The locale comes from the page's folder (src/content/docs/<code>/), the source at the root.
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

export default function footnoteLabels(factoryContext) {
  const sources = copyFor(localeOfFile(factoryContext?.fileURL)).sources;
  const element = [
    { filter: ['h2'], visit: (node, ctx) => relabelHeading(node, ctx, sources) },
    { filter: ['a'], visit: (node, ctx) => relabelBackLink(node, ctx, sources) },
  ];
  return { name: 'footnote-labels', element };
}
```

- [ ] **Step 9: The summary files come from the list**

In `site/scripts/checks.mjs`:

(a) Replace lines 1-6 with:

```js
// The checks of the prebuild and postbuild steps. Pure functions (no file system, no process), tested in prebuild.test.mjs.
import { splitBody, findRawHtml, serverVersions } from '../src/lib/versions.mjs';
import { CODES } from '../src/lib/locales.mjs';

export const PYTHONS = [['python3'], ['python'], ['py', '-3']];
export const SUMMARY_LIMIT = 300;
export const summaryFile = (code) => 'src/data/version-summaries.' + code + '.json';
export const SUMMARY_FILES = Object.fromEntries(CODES.map((code) => [code, summaryFile(code)]));
```

(b) Replace lines 29-52 (the comment above `checkSummaries` and the function; after (a) they are lines 31-54) with:

```js
// versions: the entries of versions.json; files: { <code>: the parsed JSON of src/data/version-summaries.<code>.json }.
export function checkSummaries(versions, files) {
  const server = serverVersions(versions).map((entry) => entry.version);
  const problems = [];
  for (const [code, summaries] of Object.entries(files)) {
    const name = summaryFile(code);
    if (summaries === null || typeof summaries !== 'object' || Array.isArray(summaries)
      || Object.values(summaries).some((text) => typeof text !== 'string')) {
      problems.push(name + ': not an object from version to text');
      continue;
    }
    for (const version of server) {
      if (!Object.hasOwn(summaries, version)) problems.push(name + ': no summary for ' + version);
    }
    for (const [version, text] of Object.entries(summaries)) {
      const length = [...text].length;
      if (!server.includes(version)) problems.push(name + ': ' + version + ' is not a server version of CHANGELOG.md');
      else if (!text.trim()) problems.push(name + ': the summary of ' + version + ' is empty');
      else if (length > SUMMARY_LIMIT) problems.push(name + ': the summary of ' + version + ' has ' + length + ' characters, more than ' + SUMMARY_LIMIT);
    }
  }
  return problems;
}
```

(c) Replace the comment line above `checkParity` (line 54 at `a14f0fe`, which quotes the folder name) with:

```js
// paths: every entry under src/content/docs/, relative to it, with forward slashes (fit.mdx, pl/fit.mdx and the folder pl).
```

`site/scripts/prebuild.mjs` needs no change: its step 3 already loops over `Object.entries(SUMMARY_FILES)`, now two entries from the
list.

- [ ] **Step 10: Run the tests and the build to see them pass**

Run: `cd site && node --test --test-reporter=tap scripts/*.test.mjs 2>&1 | tail -9`
Expected: `# tests 52`, `# pass 52`, `# fail 0`.

Run: `cd site && npm run build 2>&1 | grep -E "prebuild ok|check-links|error" ; echo "exit ${PIPESTATUS[0]}"`
Expected: `prebuild ok: python, 7 versions (6 server), summaries and page parity checked` (`py -3` in place of `python` when that is
the interpreter that passes), `check-links ok: 14 pages, <n> links`, `exit 0`.

- [ ] **Step 11: Teeth: the Start pages of other locales, and a catalog string**

1. In `site/src/lib/paths.mjs`, change `if (parts[parts.length - 1] === 'index') parts.pop();` to a comment (`// if (...)`). Run
   `cd site && node --test --test-reporter=tap scripts/*.test.mjs 2>&1 | grep -E "^not ok"`. Expected: `not ok` lines for
   `language links: from each Start page, the other five Start pages` and
   `paths: pagePath and withBase add the base path; slugOf and langOf read the locale folder`. Restore with
   `git checkout -- site/src/lib/paths.mjs`.
2. In `site/src/lib/paths.mjs`, change `const parts = [code === SOURCE ? '' : code, slug]` to `const parts = [code, slug]`. Expected
   `not ok` for the three `language links:` tests and the `paths:` test. Restore the same way.
3. In `site/src/copy/pl.json`, change `"heading": "Źródła"` to `"heading": "Zrodla"`. Expected `not ok` for
   `footnote labels: the heading and the back label are the catalog's for each locale`. Restore with
   `git checkout -- site/src/copy/pl.json` only after Step 12 has added the file, or by undoing the edit by hand now (the file is
   new and untracked).
4. In `site/src/copy/pl.json`, delete the last month `"gru"` (and its comma). Expected `not ok` for
   `copy: every catalog has the keys and list lengths of the English`,
   `dates: every month in both languages, the day without a leading zero` and
   `dates: the pattern and the month names come from the catalog of the locale`. Undo the edit by hand.

Then the full run again: `# pass 52`, `# fail 0`.

- [ ] **Step 12: Commit**

```bash
git add site/src/lib/locales.mjs site/src/lib/copy.mjs site/src/lib/summaries.mjs site/src/copy/en.json site/src/copy/pl.json \
  site/src/lib/paths.mjs site/src/lib/versions.mjs site/src/lib/footnote-labels.mjs site/scripts/checks.mjs site/scripts/prebuild.test.mjs
git -c user.name=Alex -c user.email=mwppl123@gmail.com commit -m "refactor: site copy in catalogs over one list of locales"
git status --porcelain -- site
```

Expected: the commit, then no line from `git status` (nothing under `site/` left uncommitted). Task 9 and Task 15 find this commit by
its subject, so the subject is exactly as written.

---

### Task 9: Site: components and config read the catalogs and the route; `Picks`, `404.mdx`, the footer's language links

Every component takes its language from `Astro.locals.starlightRoute` and its words from `copyFor`; the `lang` props go, so the MDX
bodies of `index.mdx` and `versions.mdx` are the same in both languages; the Comparison labels move into `Picks.astro`; the 404 page
becomes `404.mdx` with `NotFound.astro`; the Starlight locales and the sidebar come from the list and the catalogs. The built site is
the same as before this task and Task 8, page by page, except the `lang` of the two 404 lines (criterion 7).

**Files:**
- Create: `site/src/lib/site-nav.mjs`
- Create: `site/src/components/Picks.astro`
- Create: `site/src/components/NotFound.astro`
- Create (by `git mv` from `site/src/content/docs/404.md`): `site/src/content/docs/404.mdx`
- Modify: `site/astro.config.mjs` (lines 1-5, 16-19, 37-43)
- Modify: `site/src/components/Hero.astro` (lines 1-10)
- Modify: `site/src/components/StartBento.astro` (lines 1-21)
- Modify: `site/src/components/VersionList.astro` (lines 1-51, 62, 65, 68, 69)
- Modify: `site/src/components/Footer.astro` (whole file, lines 1-44)
- Modify: `site/src/lib/start-copy.mjs` (lines 1-2 and 11-178: `START_COPY` goes)
- Modify: `site/src/lib/paths.mjs` (the `otherLanguagePath` function at the end goes)
- Modify: `site/src/content/docs/index.mdx` (line 11), `site/src/content/docs/pl/index.mdx` (line 11)
- Modify: `site/src/content/docs/versions.mdx` (line 9), `site/src/content/docs/pl/versions.mdx` (line 9)
- Modify: `site/src/content/docs/compare.mdx` (lines 6, 32, 42), `site/src/content/docs/pl/compare.mdx` (lines 6, 32, 42)
- Modify: `site/scripts/prebuild.mjs` (line 62: the skip `'404.md'` becomes `'404.mdx'`)
- Modify: `site/scripts/checks.mjs` (the comment line `// skip: ...` above `checkParity`)
- Test: `site/scripts/prebuild.test.mjs` (imports; three new tests at the end)

**Interfaces:**
- Consumes (Task 8): `LOCALES`, `SOURCE`, `TARGETS`, `copyFor`, `cssString`, `CATALOGS`, `summariesFor`, `langOf`, `slugOf`,
  `languagePaths`, `pagePath`, `REPO`.
- Produces:
  - `site/src/lib/site-nav.mjs`: `NAV_SLUGS = ['fit', 'compare', 'pricing', 'license', 'versions']`;
    `starlightLocales(locales = LOCALES)` -> `{ root: { label, lang }, <code>: { label, lang }, ... }` in list order;
    `sidebarItems(targets = TARGETS, locales = LOCALES)` -> `{ slug, label, translations: { <lang>: label } }[]`.
  - `Picks.astro` (no props; a default slot), `NotFound.astro` (no props).
  - Components without a `lang` prop: `StartBento`, `VersionList`.

**Stop conditions:** the comparison of Step 12 prints any line other than the two expected ones; the build fails with
`Astro.locals.starlightRoute` undefined in a component rendered from an MDX body (spec "To verify" 7: report it, do not pass the
language as a prop again); a `'pl'` literal the guard finds in a file this task does not list.

- [ ] **Step 1: Write the failing tests**

In `site/scripts/prebuild.test.mjs`, add after the `summaries.mjs` import line (added in Task 8):

```js
import { NAV_SLUGS, sidebarItems, starlightLocales } from '../src/lib/site-nav.mjs';
import { readdirSync } from 'node:fs';
```

and append at the end of the file:

```js
test('sidebar: the five labels are the catalog\'s for each locale', () => {
  const targets = Object.keys(CATALOGS).filter((code) => code !== SOURCE);
  const langOfCode = (code) => LOCALES.find((locale) => locale.code === code).lang;
  const items = sidebarItems(targets);
  assert.deepEqual(NAV_SLUGS, ['fit', 'compare', 'pricing', 'license', 'versions']);
  assert.deepEqual(items.map((item) => item.slug), NAV_SLUGS);
  for (const item of items) {
    assert.deepEqual(Object.keys(item), ['slug', 'label', 'translations']);
    assert.equal(item.label, copyFor(SOURCE).nav[item.slug]);
    assert.deepEqual(Object.keys(item.translations), targets.map(langOfCode));
    for (const code of targets) assert.equal(item.translations[langOfCode(code)], copyFor(code).nav[item.slug], code + ' ' + item.slug);
  }
  assert.equal(items[0].label, 'Is it for me?');
  assert.equal(items[0].translations.pl, 'Czy to dla mnie?');
  assert.equal(items[4].translations.pl, 'Wersje');
});

test('starlight locales: the root is the source, every other locale by its code, in order', () => {
  const locales = starlightLocales(SIX);
  assert.deepEqual(Object.keys(locales), ['root', 'pl', 'de', 'fr', 'es', 'uk']);
  assert.deepEqual(locales.root, { label: 'English', lang: 'en' });
  assert.deepEqual(locales.pl, { label: 'Polski', lang: 'pl' });
  assert.deepEqual(locales.uk, { label: 'Українська', lang: 'uk' });
  assert.deepEqual(Object.keys(starlightLocales()), ['root', ...TARGETS]);
});

test('locales: no pl string literal in site/src or site/scripts outside the allowed files', () => {
  const allowed = (path) => path === 'src/lib/locales.mjs' || path.startsWith('src/copy/') || path.startsWith('src/content/')
    || path.endsWith('.test.mjs');
  const found = [];
  for (const folder of ['src', 'scripts']) {
    for (const name of readdirSync(folder, { recursive: true })) {
      const path = folder + '/' + String(name).split(String.fromCharCode(92)).join('/');
      if (!/\.(mjs|js|ts|astro|css)$/.test(path) || allowed(path)) continue;
      readText(path, 'utf8').split('\n').forEach((line, index) => {
        if (/(['"])pl\1/.test(line)) found.push(path + ':' + (index + 1));
      });
    }
  }
  assert.deepEqual(found, []);
});
```

- [ ] **Step 2: Run the tests to see them fail**

Run: `cd site && node --test --test-reporter=tap scripts/*.test.mjs 2>&1 | tail -9`
Expected: `ERR_MODULE_NOT_FOUND` for `site/src/lib/site-nav.mjs`, `# fail 1`. (After Step 3 the guard test still fails until Step 6,
listing `src/components/Footer.astro:7`, `src/components/Hero.astro:9`, `src/components/StartBento.astro:11`, ... as found by the
grep at the time of writing: Footer 7 and 15, Hero 9, StartBento 11 and 16, VersionList 13, 38, 65, 68, 69.)

- [ ] **Step 3: Write `site-nav.mjs` and use it in the config**

Create `site/src/lib/site-nav.mjs`:

```js
// The Starlight locales and the sidebar, built from the list of locales and the catalogs' nav labels (spec 0019, Locales
// and paths). Read by astro.config.mjs; pure functions, tested in prebuild.test.mjs.
import { copyFor } from './copy.mjs';
import { LOCALES, SOURCE, TARGETS } from './locales.mjs';

export const NAV_SLUGS = ['fit', 'compare', 'pricing', 'license', 'versions'];

// { root: { label: 'English', lang: 'en' }, <code>: { label, lang }, ... }, in the order of the list.
export function starlightLocales(locales = LOCALES) {
  return Object.fromEntries(
    locales.map((locale) => [locale.code === SOURCE ? 'root' : locale.code, { label: locale.label, lang: locale.lang }]),
  );
}

// The five sidebar items: the English label, and one translation per target locale, keyed by its lang (Starlight's rule).
export function sidebarItems(targets = TARGETS, locales = LOCALES) {
  const langOfCode = (code) => locales.find((locale) => locale.code === code).lang;
  return NAV_SLUGS.map((slug) => ({
    slug,
    label: copyFor(SOURCE).nav[slug],
    translations: Object.fromEntries(targets.map((code) => [langOfCode(code), copyFor(code).nav[slug]])),
  }));
}
```

In `site/astro.config.mjs`:

(a) after line 6 (`import footnoteLabels from './src/lib/footnote-labels.mjs';`) insert
`import { sidebarItems, starlightLocales } from './src/lib/site-nav.mjs';`;

(b) replace lines 17-20 (`locales: {` ... `},`; line 16 `defaultLocale: 'root',` stays) with `      locales: starlightLocales(),`;

(c) replace lines 38-44 (`sidebar: [` ... `],`) with `      sidebar: sidebarItems(),`.

The rest of the file stays (line numbers above are those of `a14f0fe`; apply (c) before (b), or match the quoted lines).

- [ ] **Step 4: Hero and StartBento read the route and the catalog**

In `site/src/components/Hero.astro`, replace lines 1-12 (the front matter, from the opening `---` to the closing `---`) with:

```astro
---
// The Start page hero (spec 0018, Start, item 1): a glass card with the version badge, the headline, the subline, two
// buttons and the facts row. Replaces Starlight's Hero, which renders only on pages with "hero" in the front matter.
// The language comes from the route, the words from the catalog (spec 0019).
import versions from '../data/versions.json';
import { formatDate, serverVersions } from '../lib/versions.mjs';
import { copyFor } from '../lib/copy.mjs';
import { langOf, pagePath } from '../lib/paths.mjs';
import { QUICKSTART_URL } from '../lib/start-copy.mjs';

const lang = langOf(Astro.locals.starlightRoute.id);
const c = copyFor(lang).start;
const latest = serverVersions(versions)[0];
---
```

Lines 13-30 (the markup) stay.

In `site/src/components/StartBento.astro`, replace lines 1-21 (the front matter, up to and including `const d = c.diagram;` and the
closing `---` on line 22 stays) with:

```astro
---
// The Start page bento (spec 0018, Start, item 2), in the order of the spec. 12 columns from 64rem, one column below.
// The language comes from the route, so the MDX of every Start page is the same (spec 0019, Settled 9).
import versions from '../data/versions.json';
import { firstSentence, formatDate, serverVersions } from '../lib/versions.mjs';
import { copyFor } from '../lib/copy.mjs';
import { langOf, pagePath } from '../lib/paths.mjs';
import { summariesFor } from '../lib/summaries.mjs';
import { STEP_YAML } from '../lib/start-copy.mjs';

const lang = langOf(Astro.locals.starlightRoute.id);
const c = copyFor(lang).start;
const summaries: Record<string, string> = summariesFor(lang);
const latestThree = serverVersions(versions).slice(0, 3).map((entry) => ({
  label: 'v' + entry.version + ' · ' + formatDate(entry.date, lang),
  sentence: firstSentence(summaries[entry.version]),
}));
const d = c.diagram;
```

The closing `---` and the markup (lines 22-91) stay.

- [ ] **Step 5: VersionList reads the route and the catalog**

In `site/src/components/VersionList.astro`, replace lines 1-51 (the front matter up to the closing `});` of `entries`; the closing
`---` on line 52 stays) with:

```astro
---
// The Versions page (spec 0018, Versions): every server version of versions.json, newest first. The bodies are the
// repository's own changelog (absolute links from --all-json; the prebuild refuses raw HTML in them), so they are
// rendered with marked and not sanitised. The labels come from the catalog of the route's locale; the bodies stay
// English and carry lang on every other locale, with the note that says so (spec 0019, Pages).
import { Aside } from '@astrojs/starlight/components';
import { marked } from 'marked';
import versions from '../data/versions.json';
import { copyFor } from '../lib/copy.mjs';
import { SOURCE } from '../lib/locales.mjs';
import { langOf } from '../lib/paths.mjs';
import { summariesFor } from '../lib/summaries.mjs';
import { formatDate, serverVersions, splitBody } from '../lib/versions.mjs';

const lang = langOf(Astro.locals.starlightRoute.id);
const t = copyFor(lang).versions;
const bodyLang = lang === SOURCE ? undefined : SOURCE;
const summaries: Record<string, string> = summariesFor(lang);
const entries = serverVersions(versions).map((entry, index) => {
  const parts = splitBody(entry.body);
  return {
    version: entry.version,
    id: 'v' + entry.version.replaceAll('.', '-'),
    date: formatDate(entry.date, lang),
    latest: index === 0,
    summary: summaries[entry.version],
    upgrading: parts.upgrading ? marked.parse(parts.upgrading, { async: false }) : '',
    rest: marked.parse(parts.rest, { async: false }),
    fullChangelog: marked.parseInline(parts.fullChangelog, { async: false }),
  };
});
```

Then, in the markup:
- line 62 `{t.note && <p class="ac-note">{t.note}</p>}` becomes `{bodyLang && <p class="ac-note">{t.note}</p>}`;
- lines 65, 68 and 69: `lang={lang === 'pl' ? 'en' : undefined}` becomes `lang={bodyLang}` (three times).

`SOURCE` is the code `en`, which is also its `lang` (`LOCALES[0]`), so `bodyLang` is a valid `lang` value.

- [ ] **Step 6: The footer lists every other language**

Replace the whole of `site/src/components/Footer.astro` (lines 1-44) with:

```astro
---
// The footer of every page (spec 0018, Start, item 3, and Documents; spec 0019, Pages): the licence lines, the edit link
// and the same page in every other language as plain links in the order of the list, which work without JavaScript.
import { copyFor } from '../lib/copy.mjs';
import { langOf, languagePaths, pagePath, REPO, slugOf } from '../lib/paths.mjs';

const route = Astro.locals.starlightRoute;
const lang = langOf(route.id);
const t = copyFor(lang).footer;
// The 404 page holds every language on one page, so it has no twin to link to.
const hasTwin = slugOf(route.id) !== '404';
const others = hasTwin ? languagePaths(route.id) : [];
---

<footer class="ac-footer not-content">
  <ul>
    <li><a href={REPO + 'LICENSE'}>{t.server}</a></li>
    <li><a href={pagePath(lang, 'license')}>{t.open}</a></li>
    <li><a href={REPO + 'site/CREDITS.md'}>{t.photo}</a></li>
  </ul>
  {(route.editUrl || others.length > 0) && (
    <p>
      {route.editUrl && <a href={route.editUrl.href}>{t.edit}</a>}
      {others.map((other) => <a href={other.href} hreflang={other.lang} lang={other.lang}>{other.label}</a>)}
    </p>
  )}
</footer>
```

The CSS needs no change: `.ac-footer p` already wraps (`flex-wrap: wrap`) and `.ac-footer a[hreflang]` keeps every link at least
44 px wide (theme.css lines 95-102 and 484-489).

- [ ] **Step 7: `Picks`, `NotFound` and `404.mdx`**

Create `site/src/components/Picks.astro`:

```astro
---
// The "When to pick which" table of the Comparison page (spec 0019, Pages): the div of the phone layout, whose two column
// labels (theme.css: content: var(--ac-pick-label)) come from the catalog of the route's locale, so the MDX of every
// Comparison page is the same.
import { copyFor, cssString } from '../lib/copy.mjs';
import { langOf } from '../lib/paths.mjs';

const c = copyFor(langOf(Astro.locals.starlightRoute.id)).compare;
---

<div class="ac-picks" style={{ '--ac-pick-label': cssString(c.pickLabel), '--ac-instead-label': cssString(c.insteadLabel) }}><slot /></div>
```

Create `site/src/components/NotFound.astro`:

```astro
---
// The body of the 404 page (spec 0019, Pages; Settled 8): one page for every language, so it shows the notFound line of
// each catalog in the order of the list, each with its lang.
import { copyFor } from '../lib/copy.mjs';
import { LOCALES } from '../lib/locales.mjs';
---

{LOCALES.map((locale) => <p lang={locale.lang}>{copyFor(locale.code).notFound}</p>)}
```

Run: `git mv site/src/content/docs/404.md site/src/content/docs/404.mdx`, then replace the whole file with:

```mdx
---
title: '404'
template: splash
editUrl: false
pagefind: false
---

import NotFound from '../../components/NotFound.astro';

<NotFound />
```

In `site/scripts/prebuild.mjs` line 62, change `['404.md']` to `['404.mdx']`. In `site/scripts/checks.mjs`, the comment line
`// skip: names of pages that have no twin by design (404.md is one page for both languages).` becomes
`// skip: names of pages that have no twin by design (404.mdx is one page for every language).`

- [ ] **Step 8: The pages lose their `lang` props and use `Picks`**

1. `site/src/content/docs/index.mdx` line 11 and `site/src/content/docs/pl/index.mdx` line 11: `<StartBento lang="en" />` and
   `<StartBento lang="pl" />` both become `<StartBento />`.
2. `site/src/content/docs/versions.mdx` line 9 and `site/src/content/docs/pl/versions.mdx` line 9: `<VersionList lang="en" />` and
   `<VersionList lang="pl" />` both become `<VersionList />`.
3. `site/src/content/docs/compare.mdx`: after line 6 (`import { CardGrid, Card } from '@astrojs/starlight/components';`) insert
   `import Picks from '../../components/Picks.astro';`; line 32 (now 33),
   `<div class="ac-picks" style={{ '--ac-pick-label': "'Pick it when'", '--ac-instead-label': "'Auth-Core instead when'" }}>`,
   becomes `<Picks>`; line 42 (now 43), `</div>`, becomes `</Picks>`. The blank lines around the table stay.
4. `site/src/content/docs/pl/compare.mdx`: the same three edits, with `import Picks from '../../../components/Picks.astro';` and the
   Polish `<div class="ac-picks" style={{ '--ac-pick-label': "'Wybierz, gdy'", '--ac-instead-label': "'Auth-Core zamiast tego, gdy'" }}>`
   on line 32.

Use the Edit tool for these files (it keeps the line endings of the working copy).

- [ ] **Step 9: Remove what has no user left**

1. `site/src/lib/start-copy.mjs`: replace lines 1-2 (the header comment) with

   ```js
   // The two Start page values that are not copy (spec 0019, Copy catalogs): the quickstart link and the YAML of step 1.
   // Everything the Start page says is in src/copy/<code>.json, under start.
   ```

   and delete from the blank line 11 to the end (line 178: `START_COPY`). The file ends with the `].join('\n');` line of `STEP_YAML`
   and a final newline.
2. `site/src/lib/paths.mjs`: delete the last function, `otherLanguagePath`, with its comment line and the blank line before it.

Run: `grep -rn "START_COPY\|otherLanguagePath\|isPolishPage" site/src site/scripts`
Expected: no output.

- [ ] **Step 10: Run the tests to see them pass**

Run: `cd site && node --test --test-reporter=tap scripts/*.test.mjs 2>&1 | tail -9`
Expected: `# tests 55`, `# pass 55`, `# fail 0`.

- [ ] **Step 11: Build**

Run: `cd site && npm run build 2>&1 | grep -E "prebuild ok|check-links|rror" ; echo "exit ${PIPESTATUS[0]}"`
Expected: `prebuild ok: python, 7 versions (6 server), summaries and page parity checked` (or `py -3`), `check-links ok: 14 pages, <n>
links`, `exit 0`. A successful build also settles spec "To verify" 3 (the config imports `site-nav.mjs`, which imports the JSON
catalogs) and 7 (`StartBento`, `VersionList`, `Picks` and `NotFound` read `Astro.locals.starlightRoute` from an MDX body).

- [ ] **Step 12: Compare the built site with the build before Task 8 (criterion 7)**

Write the comparison script into a scratch folder outside the repository (it is never committed; Task 15 runs it again):

```bash
CMP="$(mktemp -d)"
echo "$CMP"
```

Create `$CMP/compare-builds.mjs` with the Write tool:

```js
// compare-builds.mjs: the visible text, links, lang, hreflang and the --ac- styles of every page of two builds
// (spec 0019, criterion 7). Run: node compare-builds.mjs <dist before> <dist after>. Not committed.
import { readdirSync, readFileSync } from 'node:fs';
import { join, sep } from 'node:path';

const [before, after] = process.argv.slice(2);
const pagesOf = (dist) => readdirSync(dist, { recursive: true })
  .map((name) => String(name).split(sep).join('/'))
  .filter((name) => name.endsWith('.html'))
  .sort();

const ENTITIES = { amp: '&', lt: '<', gt: '>', quot: '"', apos: "'", nbsp: String.fromCharCode(0xa0) };
const decode = (text) => text.replace(/&(#x[0-9a-f]+|#[0-9]+|[a-z]+);/gi, (all, name) => {
  if (name[0] !== '#') return ENTITIES[name.toLowerCase()] ?? all;
  return String.fromCodePoint(name[1] === 'x' || name[1] === 'X' ? parseInt(name.slice(2), 16) : Number(name.slice(1)));
});
const values = (html, pattern) => [...html.matchAll(pattern)].map((found) => decode(found[1]));

function factsOf(html) {
  const visible = html.replace(/<script\b[\s\S]*?<\/script>/gi, ' ').replace(/<style\b[\s\S]*?<\/style>/gi, ' ').replace(/<[^>]*>/g, ' ');
  return {
    text: [decode(visible).replace(/\s+/g, ' ').trim()],
    href: values(html, /\shref="([^"]*)"/g).map((href) => href.replace(/(\/_astro\/[^"]*?\.)[A-Za-z0-9_-]{8}(\.[a-z0-9]+)$/, '$1HASH$2')),
    lang: values(html, /\slang="([^"]*)"/g),
    hreflang: values(html, /\shreflang="([^"]*)"/g),
    style: values(html, /\sstyle="([^"]*)"/g).filter((style) => style.includes('--ac-')),
  };
}

function multisetDiff(a, b) {
  const count = new Map();
  for (const value of a) count.set(value, (count.get(value) ?? 0) + 1);
  for (const value of b) count.set(value, (count.get(value) ?? 0) - 1);
  const onlyBefore = [];
  const onlyAfter = [];
  for (const [value, n] of count) {
    for (let i = 0; i < n; i++) onlyBefore.push(value);
    for (let i = 0; i < -n; i++) onlyAfter.push(value);
  }
  return { onlyBefore, onlyAfter };
}

const pagesBefore = pagesOf(before);
const pagesAfter = pagesOf(after);
console.log('pages: ' + pagesBefore.length + ' before, ' + pagesAfter.length + ' after');
let differences = 0;
for (const page of [...new Set([...pagesBefore, ...pagesAfter])].sort()) {
  if (!pagesBefore.includes(page) || !pagesAfter.includes(page)) {
    console.log(page + ': only ' + (pagesBefore.includes(page) ? 'before' : 'after'));
    differences++;
    continue;
  }
  const a = factsOf(readFileSync(join(before, page), 'utf8'));
  const b = factsOf(readFileSync(join(after, page), 'utf8'));
  for (const fact of Object.keys(a)) {
    if (fact === 'text') {
      if (a.text[0] !== b.text[0]) {
        let at = 0;
        while (a.text[0][at] === b.text[0][at]) at++;
        console.log(page + ' text: differs at ' + at + ': before ' + JSON.stringify(a.text[0].slice(at, at + 60))
          + ' after ' + JSON.stringify(b.text[0].slice(at, at + 60)));
        differences++;
      }
      continue;
    }
    const { onlyBefore, onlyAfter } = multisetDiff(a[fact], b[fact]);
    if (onlyBefore.length || onlyAfter.length) {
      console.log(page + ' ' + fact + ': only before ' + JSON.stringify([...onlyBefore].sort()) + ' only after ' + JSON.stringify([...onlyAfter].sort()));
      differences++;
    }
  }
}
console.log('differences: ' + differences);
```

Then build the parent of the Task 8 commit in a clean clone and compare it with this worktree's `site/dist`:

```bash
TASK8=$(git log --format=%H --grep='^refactor: site copy in catalogs over one list of locales$' -n 1)
BEFORE_REV=$(git rev-parse "$TASK8^")
git clone -q --no-local "$(git rev-parse --show-toplevel)" "$CMP/before"
git -C "$CMP/before" checkout -q "$BEFORE_REV"
(cd "$CMP/before/site" && npm ci --silent && npm run build > "$CMP/before-build.log" 2>&1); echo "before build exit $?"
node "$CMP/compare-builds.mjs" "$CMP/before/site/dist" site/dist
```

Expected:

```
before build exit 0
pages: 14 before, 14 after
404.html lang: only before [] only after ["en","pl"]
pl/404/index.html lang: only before [] only after ["en","pl"]
differences: 2
```

The two lines are the wanted change: the 404 page now marks each of its lines with its language (spec, Pages, 404). Any other line
is a stop: report it as printed (it names the page and the fact that changed). Keep `$CMP` for the screenshots of Task 15 Step 3;
note its path in the report.

- [ ] **Step 13: Teeth: the guard of criterion 21**

Add the line `const probe = 'pl';` after `const lang = langOf(route.id);` in `site/src/components/Footer.astro`. Run
`cd site && node --test --test-reporter=tap scripts/*.test.mjs 2>&1 | grep -E "^not ok|Footer"`. Expected: `not ok` for
`locales: no pl string literal in site/src or site/scripts outside the allowed files`, and the diff naming
`'src/components/Footer.astro:9'`. Restore with `git checkout -- site/src/components/Footer.astro` (after the commit of Step 14) or
remove the line by hand now. Run the tests again: `# pass 55`.

- [ ] **Step 14: Commit**

```bash
git add site/src/lib/site-nav.mjs site/src/components/Picks.astro site/src/components/NotFound.astro \
  site/src/content/docs/404.md site/src/content/docs/404.mdx site/astro.config.mjs site/src/components/Hero.astro \
  site/src/components/StartBento.astro site/src/components/VersionList.astro site/src/components/Footer.astro \
  site/src/lib/start-copy.mjs site/src/lib/paths.mjs site/src/content/docs/index.mdx site/src/content/docs/pl/index.mdx \
  site/src/content/docs/versions.mdx site/src/content/docs/pl/versions.mdx site/src/content/docs/compare.mdx \
  site/src/content/docs/pl/compare.mdx site/scripts/prebuild.mjs site/scripts/checks.mjs site/scripts/prebuild.test.mjs
git -c user.name=Alex -c user.email=mwppl123@gmail.com commit -m "refactor: site components read the catalogs and the route"
git status --porcelain -- site
```

Expected: the commit (git shows `rename site/src/content/docs/{404.md => 404.mdx}`), then no line from `git status`.

---

### Task 10: Site on the kit: `site/i18n/`, prebuild and workflow, the Polish adopted and locked

The site's build calls the kit's `check` as a function in place of the page parity; the config's `targets` are `["pl"]` for now
(Decision 2); the Polish text the site has today is checked against the English, locked as human and owner-reviewed, and written into
the project's translation memory. At the end the build is green with the same 14 pages, and an English edit fails it with `stale`.

**Files:**
- Create: `site/i18n/config.json`
- Create: `site/i18n/glossary.json`
- Create: `site/i18n/lessons.md`
- Create (by the kit's `lock`): `site/i18n/i18n.lock.json`
- Create (by the kit's `remember`): `site/i18n/memory/pl.jsonl`
- Modify: `site/package.json` (the `scripts` block, lines 7-14)
- Modify: `site/scripts/prebuild.mjs` (lines 1-7, 60-66)
- Modify: `site/scripts/checks.mjs` (the comment lines above `checkParity` and the function, lines 56-70 after Task 8)
- Modify: `.github/workflows/site.yml` (after line 14)
- Test: `site/scripts/prebuild.test.mjs` (the `checkParity` import; `const pages` and the seven `parity:` tests, lines 70-108 at
  `a14f0fe`; one new test)

**Interfaces:**
- Consumes: the kit (Tasks 1-6): `runCheck(configPath, { noLock, unit, locale })` and `formatReport({ errors, warnings })` from
  `tools/i18n/lib/api.mjs`; the CLI `node ../tools/i18n/cli.mjs --config i18n/config.json <command>` with `check [--no-lock]
  [--locale l] [--unit u]`, `lock <unit|--all> <locale|--all> [--by] [--reviewed]`, `confirm <unit> --reason`, `remember [--locale]`.
  Task 8: `SOURCE`, `TARGETS`, `summaryFile`, `SUMMARY_LIMIT`.
- Produces: `npm run i18n -- <command>` in `site/`; `site/i18n/config.json` with `targets: ["pl"]` (Task 11 makes it five); the
  prebuild's step 4, which prints `prebuild failed at the translations:` and the kit's report, then exits 1, on any error; the success
  line `prebuild ok: <python>, 7 versions (6 server), summaries and translations checked`.

**Stop conditions:** Step 6 prints anything but `i18n check: ok` (a Polish page or string that fails a structural, code, link,
number or kept-term check: report the lines as printed; the spec says such a page is brought to the English structure with no change
of meaning, and the owner sees that diff, so the orchestrator decides the edit, not the implementer); a kit test fails when run from
`site/`; the lock count of Step 8 differs from the expected line.

- [ ] **Step 1: Write the failing test and drop the parity tests**

In `site/scripts/prebuild.test.mjs`:

(a) In the import line from `./checks.mjs` (line 4), remove `checkParity, ` so it reads:

```js
import { checkSummaries, checkBodies, pickPython, outcomeOf, brokenLinks, SUMMARY_LIMIT, SUMMARY_FILES, summaryFile } from './checks.mjs';
```

(b) Delete `const pages = ['index.mdx', 'fit.mdx', 'compare.md', 'pl/index.mdx', 'pl/fit.mdx', 'pl/compare.md'];` and the seven tests
that follow it, from `test('parity: complete pages pass', ...` to the end of
`test('parity: a skip does not hide any other missing page', ...` (lines 70-108 at `a14f0fe`), with the blank line after them.

(c) Append at the end of the file:

```js
test('i18n config: the targets are the locales of the list without the source, in order', () => {
  const config = JSON.parse(readText('i18n/config.json', 'utf8'));
  assert.equal(config.project, 'auth-core-site');
  assert.equal(config.root, '..');
  assert.equal(config.source, SOURCE);
  assert.deepEqual(config.targets, TARGETS);
  assert.deepEqual(config.ownerLocales, ['pl']);
  assert.deepEqual(config.sets.map((set) => set.name), ['pages', 'copy', 'summaries']);
  const [pages, copy, summaries] = config.sets;
  assert.equal(pages.source, 'src/content/docs');
  assert.equal(copy.source, 'src/copy/' + SOURCE + '.json');
  assert.equal(summaries.source, summaryFile(SOURCE));
  for (const code of TARGETS) {
    assert.equal(pages.target.replace('{locale}', code), 'src/content/docs/' + code);
    assert.equal(copy.target.replace('{locale}', code), 'src/copy/' + code + '.json');
    assert.equal(summaries.target.replace('{locale}', code), summaryFile(code));
  }
  assert.deepEqual(pages.exclude, ['404.mdx']);
  assert.equal(pages.linkBase, BASE);
  assert.equal(summaries.maxLength, SUMMARY_LIMIT);
});
```

- [ ] **Step 2: Run the tests to see the new one fail**

Run: `cd site && node --test --test-reporter=tap scripts/*.test.mjs 2>&1 | grep -E "^not ok|^# (tests|pass|fail)"`
Expected: `not ok <n> - i18n config: the targets are the locales of the list without the source, in order` (ENOENT: no
`i18n/config.json` yet), `# tests 49`, `# pass 48`, `# fail 1`.

- [ ] **Step 3: Write the config, the glossary and the lessons**

Create `site/i18n/config.json` (the spec's example, Config, with `targets: ["pl"]`, Decision 2):

```json
{
  "project": "auth-core-site",
  "root": "..",
  "source": "en",
  "targets": ["pl"],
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

Create `site/i18n/glossary.json` (the project layer: the three product names of the spec's example, and the product meaning of
"company" the spec names under Glossary):

```json
{
  "keep": ["Auth-Core", "BSL 1.1", "Toviq"],
  "terms": [
    {
      "en": "company",
      "why": "the customer organisation that uses a product (Auth-Core's tenant), not a firm in general",
      "de": "Unternehmen"
    }
  ]
}
```

Create `site/i18n/lessons.md`:

```markdown
# Lessons of the Auth-Core site

Product lessons of this project, one section per locale, one line per lesson (format: `tools/i18n/README.md`). Lessons about a
language belong in `tools/i18n/kb/lessons.md`.

## pl

## de

## fr

## es

## uk
```

`site/i18n/style/` is not created: the kit reads a missing style folder as empty, and the site has no project style guide yet.

- [ ] **Step 4: The prebuild calls the kit; the workflow watches it**

(a) `site/package.json`: replace the `scripts` block (lines 7-14) with

```json
  "scripts": {
    "predev": "node scripts/prebuild.mjs",
    "dev": "astro dev",
    "prebuild": "node --test ../tools/i18n/test/*.test.mjs scripts/*.test.mjs && node scripts/prebuild.mjs",
    "build": "astro build",
    "postbuild": "node scripts/check-links.mjs",
    "preview": "astro preview",
    "i18n": "node ../tools/i18n/cli.mjs --config i18n/config.json"
  },
```

(b) `site/scripts/prebuild.mjs`: replace lines 1-7 with

```js
// prebuild (spec 0018, 0019): the parser's self-test, versions.json, the changelog bodies, the version summaries and the
// translations (the i18n kit's check over pages, copy and summaries). Each failure prints its cause and exits 1. npm runs
// it before astro dev and astro build (site/package.json).
import { spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { formatReport, runCheck } from '../../tools/i18n/lib/api.mjs';
import { checkBodies, checkSummaries, pickPython, SUMMARY_FILES } from './checks.mjs';
```

and replace the old step 4 and the success line (lines 60-66 at `a14f0fe`, from `// 4. the page parity` to the end) with

```js
// 4. the translations: every target locale of i18n/config.json complete, fresh and passing the kit's checks
const report = await runCheck(join(site, 'i18n', 'config.json'));
if (report.errors.length) {
  console.error('prebuild failed at the translations:\n' + formatReport(report));
  process.exit(1);
}
if (report.warnings.length) console.log('i18n: ' + report.warnings.length + ' warnings, shown by npm run i18n -- check');

const server = versions.filter((entry) => entry.kind === 'server').length;
console.log('prebuild ok: ' + python.join(' ') + ', ' + versions.length + ' versions (' + server + ' server), summaries and translations checked');
```

(c) `site/scripts/checks.mjs`: delete the two comment lines above `checkParity` (`// paths: ...` and `// skip: ...`), the function
`checkParity` and the blank line after it.

(d) `.github/workflows/site.yml`: after line 14 (`      - .github/workflows/site.yml`) insert

```yaml
      - 'tools/i18n/**'
```

Run: `grep -rn "checkParity\|page parity" site/scripts site/src`
Expected: no output.

- [ ] **Step 5: Run the tests to see them pass**

Run: `cd site && node --test --test-reporter=tap scripts/*.test.mjs 2>&1 | grep -E "^# (tests|pass|fail)"`
Expected: `# tests 49`, `# pass 49`, `# fail 0`.

Run: `cd site && node --test --test-reporter=tap ../tools/i18n/test/*.test.mjs 2>&1 | grep -E "^# (pass|fail)"`
Expected: `# fail 0` (the kit's own count; the kit's tests pass from `site/` as from the repository root).

- [ ] **Step 6: Check the Polish against the English before anything is locked**

Run: `cd site && npm run --silent i18n -- check --no-lock --locale pl`
Expected: `i18n check: ok`, exit 0. Any problem line is a stop (see Stop conditions).

- [ ] **Step 7: Adopt the Polish (Rule 1: locked as human, reviewed by the owner)**

Run: `cd site && npm run --silent i18n -- lock --all pl --by human --reviewed owner; echo "exit $?"`
Expected: the kit's lock summary, no unit listed as missing or refused, `exit 0`; `site/i18n/i18n.lock.json` exists.

- [ ] **Step 8: Count the lock entries**

Run:
```bash
cd site && node --input-type=module -e "
import lock from './i18n/i18n.lock.json' with { type: 'json' };
const counts = {};
let other = 0;
for (const [unit, locales] of Object.entries(lock.units)) {
  const set = unit.slice(0, unit.indexOf(':'));
  for (const [code, entry] of Object.entries(locales)) {
    if (code !== 'pl') throw new Error('unexpected locale ' + code + ' in ' + unit);
    counts[set] = (counts[set] ?? 0) + 1;
    if (entry.by !== 'human' || entry.reviewed !== 'owner') other++;
  }
}
console.log(JSON.stringify(counts), 'not human/owner: ' + other);"
```
Expected: `{"copy":87,"pages":6,"summaries":6} not human/owner: 0` (the 87 leaves of the catalog, the six pages without `404.mdx`,
the six server versions; the key order follows the lock's sorted unit ids, `copy:` before `pages:` before `summaries:`).

- [ ] **Step 9: The full check is green**

Run: `cd site && npm run --silent i18n -- check; echo "exit $?"`
Expected: `i18n check: ok`, `exit 0`.

- [ ] **Step 10: Write the Polish into the translation memory**

Run: `cd site && npm run --silent i18n -- remember --locale pl; echo "exit $?"`
Expected: `exit 0`; `site/i18n/memory/pl.jsonl` exists.

Run:
```bash
cd site && node --input-type=module -e "
import { readFileSync } from 'node:fs';
const lines = readFileSync('i18n/memory/pl.jsonl', 'utf8').split('\n').filter(Boolean);
const pairs = lines.map((line) => JSON.parse(line));
const bad = pairs.filter((p) => p.by !== 'human' || p.reviewed !== 'owner' || p.project !== 'auth-core-site'
  || typeof p.en !== 'string' || !p.en.trim() || typeof p.text !== 'string' || !p.text.trim());
const sorted = pairs.every((p, i) => i === 0 || pairs[i - 1].en <= p.en);
console.log('pl memory: ' + pairs.length + ' pairs, ' + bad.length + ' bad, sorted ' + sorted);"
```
Expected: `pl memory: <n> pairs, 0 bad, sorted true`, with `<n>` above 87 (every catalog string plus the page blocks; one pair per
English text, so repeated strings such as `PostgreSQL` count once). `git status --porcelain -- tools/i18n/kb` prints nothing: the
shared layer got no sentence of the site (spec, Settled 10).

- [ ] **Step 11: Build**

Run: `cd site && npm run build 2>&1 | grep -E "prebuild ok|prebuild failed|check-links|^ℹ fail" ; echo "exit ${PIPESTATUS[0]}"`
Expected: two `ℹ fail 0` lines (the kit's tests, then the site's), `prebuild ok: python, 7 versions (6 server), summaries and
translations checked` (or `py -3`), `check-links ok: 14 pages, <n> links`, `exit 0`.

- [ ] **Step 12: Teeth: a stale page and the drifting lists**

1. In `site/src/content/docs/fit.mdx`, change one English word of a prose paragraph (no digit, no kept term). Run
   `cd site && npm run build 2>&1 | grep -A3 "prebuild failed"`. Expected: `prebuild failed at the translations:`, then
   `i18n check: 1 problems` and `  pages:fit.mdx [pl]: stale, ...`. Restore with `git checkout -- site/src/content/docs/fit.mdx`.
2. In `site/i18n/config.json`, change `"targets": ["pl"]` to `"targets": ["pl", "de"]`. Run
   `cd site && node --test --test-reporter=tap scripts/*.test.mjs 2>&1 | grep "^not ok"`. Expected:
   `not ok <n> - i18n config: the targets are the locales of the list without the source, in order`. Undo the edit by hand (the file
   is not committed yet).

- [ ] **Step 13: Commit**

```bash
git add site/i18n/config.json site/i18n/glossary.json site/i18n/lessons.md site/i18n/i18n.lock.json site/i18n/memory/pl.jsonl \
  site/package.json site/scripts/prebuild.mjs site/scripts/checks.mjs site/scripts/prebuild.test.mjs .github/workflows/site.yml
git -c user.name=Alex -c user.email=mwppl123@gmail.com commit -m "feat: site checks its translations with the i18n kit, polish adopted"
git status --porcelain
```

Expected: the commit, then no line from `git status` (`site/src/data/versions.json` is git-ignored, as today).

---

### Task 11: The four new locales, English side: the list, Appendix A strings, the binding note, the MIT list

Adds `de`, `fr`, `es` and `uk` to the list and the config, the three `binding.*` strings of Appendix A to the English catalog, the
binding-English note to `PageTitle.astro`, and `tools/i18n/` to the MIT list of `license.md` and `footer.open`. No translation is
written here (Decision 3). This is the one task that ends red: `i18n check` fails on exactly the causes Step 9 lists, the site tests
fail on exactly one test, and the build stops; Task 12 clears all three.

**Files:**
- Modify: `site/src/lib/locales.mjs` (the `LOCALES` array)
- Modify: `site/i18n/config.json` (`targets`)
- Modify: `site/src/copy/en.json` (`footer.open`; a new `binding` object after `compare`)
- Modify: `site/src/content/docs/license.md` (line 22)
- Modify: `site/src/lib/copy.mjs` (imports; `BINDING_SLUGS` and `bindingNote` at the end)
- Modify: `site/src/components/PageTitle.astro` (whole file, lines 1-9)
- Modify: `site/src/styles/theme.css` (after line 468, the end of `.ac-title-band`)
- Test: `site/scripts/prebuild.test.mjs` (imports; the `copy: every leaf ...` test; three new tests)

**Interfaces:**
- Consumes: Task 8 (`LOCALES`, `SOURCE`, `BINDING_LOCALES`, `copyFor`, `pagePath`, `REPO`, `langOf`, `slugOf`), Task 10 (the config,
  `npm run i18n`), Task 7 (the skill exists; it runs in Task 12).
- Produces:
  - `LOCALES` with six entries, `TARGETS = ['pl', 'de', 'fr', 'es', 'uk']`; the config's `targets` equal.
  - `copy.mjs`: `BINDING_SLUGS = ['license', 'pricing']`;
    `bindingNote(code, slug, copy?)` -> `null`, or
    `{ note, english, englishHref, englishLang, license, licenseHref }` (strings; `copy` defaults to `copyFor(code)` and is read only
    when the code and slug match).
  - The catalog's `binding` object: `note`, `english`, `license`; 90 string leaves.
  - CSS classes `.ac-binding` and `.ac-binding a`.

**Stop conditions:** the
classifier of Step 9 prints other counts, a warning kind other than `term`, or `unexpected` above 0 (`<n>`, the count of
`term` warnings, is not fixed: the shared glossary's preferred terms warn on inflected Polish, Decision 36) (report its output as printed: the kit and the
site disagree on a cause, which the orchestrator settles); a test other than
`copy: every catalog has the keys and list lengths of the English` fails at Step 8.

- [ ] **Step 1: Write the failing tests**

In `site/scripts/prebuild.test.mjs`:

(a) Change the import from `../src/lib/copy.mjs` to

```js
import { BINDING_SLUGS, CATALOGS, bindingNote, copyFor, cssString } from '../src/lib/copy.mjs';
```

(b) In the test `copy: every leaf of the English catalog is a non-empty string, the top-level keys in order`, change the key list
and the count:

```js
  assert.deepEqual(Object.keys(CATALOGS[SOURCE]), ['start', 'footer', 'versions', 'sources', 'date', 'nav', 'compare', 'binding', 'notFound']);
  const leaves = leavesOf(CATALOGS[SOURCE]);
  assert.equal(leaves.length, 90);
```

(c) Append at the end of the file:

```js
test('locales: the six of the spec, in order', () => {
  assert.deepEqual(LOCALES, SIX);
  assert.deepEqual(CODES, ['en', 'pl', 'de', 'fr', 'es', 'uk']);
  assert.deepEqual(TARGETS, ['pl', 'de', 'fr', 'es', 'uk']);
});

test('binding note: License and Pricing in the binding locales, with both links', () => {
  const english = copyFor(SOURCE);
  assert.deepEqual(BINDING_SLUGS, ['license', 'pricing']);
  assert.deepEqual(bindingNote('de', 'license', english), {
    note: 'This page is a translation for convenience. The English page is binding.',
    english: 'Read the English page',
    englishHref: '/Auth-Core/license/',
    englishLang: 'en',
    license: 'LICENSE in the repository',
    licenseHref: 'https://github.com/MckCieply/Auth-Core/blob/main/LICENSE',
  });
  for (const code of BINDING_LOCALES) {
    for (const slug of BINDING_SLUGS) {
      const note = bindingNote(code, slug, english);
      assert.equal(note.englishHref, pagePath(SOURCE, slug), code + ' ' + slug);
      assert.equal(note.note, english.binding.note);
    }
  }
});

test('binding note: none in English and Polish, and none on other pages', () => {
  for (const slug of BINDING_SLUGS) {
    assert.equal(bindingNote('en', slug), null);
    assert.equal(bindingNote('pl', slug), null);
  }
  for (const code of BINDING_LOCALES) {
    for (const slug of ['', 'fit', 'compare', 'versions', '404']) assert.equal(bindingNote(code, slug), null, code + ' ' + slug);
  }
});
```

The second test passes the English catalog as `copy`, because the four new catalogs exist only after Task 12; Task 12 adds the test
over the real catalogs. The third test calls `bindingNote` without `copy`, so it also proves the catalog is not read when no note is
shown (a `de` page without a `de` catalog does not throw).

- [ ] **Step 2: Run the tests to see them fail**

Run: `cd site && node --test --test-reporter=tap scripts/*.test.mjs 2>&1 | tail -9`
Expected: `SyntaxError: The requested module '../src/lib/copy.mjs' does not provide an export named 'BINDING_SLUGS'`, `# fail 1`.

- [ ] **Step 3: The English strings**

In `site/src/copy/en.json`:

(a) `"open": "Clients, samples and docs: MIT."` becomes the wording the owner confirmed; the proposal is
`"open": "Clients, samples, docs and the translation kit: MIT."` (spec, Pages, "License, English": `footer.open` adds `tools/i18n/`).

(b) After the `compare` object (`"insteadLabel": "Auth-Core instead when"` and its `},`), insert, before `"notFound"`:

```json
  "binding": {
    "note": "This page is a translation for convenience. The English page is binding.",
    "english": "Read the English page",
    "license": "LICENSE in the repository"
  },
```

(spec Appendix A, verbatim).

In `site/src/content/docs/license.md`, line 22,
``- `clients/`, `samples/`, `docs/` and `site/` are under the MIT License, with a `LICENSE` file in each.`` becomes:

```markdown
- `clients/`, `samples/`, `docs/`, `site/` and `tools/i18n/` are under the MIT License, with a `LICENSE` file in each.
```

`site/src/copy/pl.json` and `site/src/content/docs/pl/license.md` are not touched: the Polish of these changes comes from the first
`/translate` run, with the owner's yes on the Polish diff (spec, Copy catalogs and Pages).

- [ ] **Step 4: Six locales, five targets**

In `site/src/lib/locales.mjs`, the `LOCALES` array becomes:

```js
export const LOCALES = [
  { code: 'en', label: 'English', lang: 'en' },
  { code: 'pl', label: 'Polski', lang: 'pl' },
  { code: 'de', label: 'Deutsch', lang: 'de' },
  { code: 'fr', label: 'Français', lang: 'fr' },
  { code: 'es', label: 'Español', lang: 'es' },
  { code: 'uk', label: 'Українська', lang: 'uk' },
];
```

In `site/i18n/config.json`, `"targets": ["pl"]` becomes `"targets": ["pl", "de", "fr", "es", "uk"]`.

Starlight ships the UI strings of the four (spec, Locales and paths). Run:
`ls site/node_modules/@astrojs/starlight/dist/translations/{de,fr,es,uk}.js`
Expected: the four files listed, no `No such file`. So `site/src/content/i18n/` gets no new file.

- [ ] **Step 5: `bindingNote`**

In `site/src/lib/copy.mjs`, after the two catalog imports, add

```js
import { BINDING_LOCALES, LOCALES, SOURCE } from './locales.mjs';
import { pagePath, REPO } from './paths.mjs';
```

and append at the end of the file:

```js
// The binding-English note of the License and Pricing pages (spec 0019, Pages; owner, 2026-11-28): shown only in the
// binding locales, below the title, with a link to the English page and one to the repository's LICENSE. null elsewhere.
// copy: the catalog to read, read only when the note is shown (default: the catalog of the locale).
export const BINDING_SLUGS = ['license', 'pricing'];

export function bindingNote(code, slug, copy) {
  if (!BINDING_LOCALES.includes(code) || !BINDING_SLUGS.includes(slug)) return null;
  const binding = (copy ?? copyFor(code)).binding;
  return {
    note: binding.note,
    english: binding.english,
    englishHref: pagePath(SOURCE, slug),
    englishLang: LOCALES.find((locale) => locale.code === SOURCE).lang,
    license: binding.license,
    licenseHref: REPO + 'LICENSE',
  };
}
```

`paths.mjs` imports only `locales.mjs`, so `copy.mjs -> paths.mjs` makes no import cycle.

- [ ] **Step 6: `PageTitle.astro` shows the note**

Replace the whole of `site/src/components/PageTitle.astro` (lines 1-9) with:

```astro
---
// The title of the inner pages, moved below the 280 px photo band (spec 0018, Look; Settled 9). The Start page has a
// hero, so Starlight does not render a PageTitle there. Below the title, on License and Pricing in the binding locales,
// the binding-English note (spec 0019, Pages), so the MDX of those pages keeps the English structure.
import Default from '@astrojs/starlight/components/PageTitle.astro';
import { bindingNote } from '../lib/copy.mjs';
import { langOf, slugOf } from '../lib/paths.mjs';

const route = Astro.locals.starlightRoute;
const note = bindingNote(langOf(route.id), slugOf(route.id));
---

<div class="ac-title-band">
  <Default />
  {note && (
    <p class="ac-binding">
      {note.note} <a href={note.englishHref} hreflang={note.englishLang}>{note.english}</a> · <a href={note.licenseHref}>{note.license}</a>
    </p>
  )}
</div>
```

- [ ] **Step 7: The note's style**

In `site/src/styles/theme.css`, after line 468 (the `}` that closes `.ac-title-band`), insert:

```css
/* The binding-English note under the title of License and Pricing in de, fr, es and uk (spec 0019, Pages). The links
   keep the 44 px touch height of spec 0018, criterion 18. */
.ac-binding {
  margin: 0.75rem 0 0;
  color: var(--ac-muted);
  font-size: var(--sl-text-sm);
}
.ac-binding a {
  display: inline-flex;
  align-items: center;
  min-height: 44px;
  color: var(--ac-muted);
  text-decoration: underline;
  text-underline-offset: 0.2em;
}
```

- [ ] **Step 8: Run the tests: one expected failure**

Run: `cd site && node --test --test-reporter=tap scripts/*.test.mjs 2>&1 | grep -E "^not ok|^# (tests|pass|fail)"`
Expected: `not ok <n> - copy: every catalog has the keys and list lengths of the English` (the Polish catalog has no `binding` yet),
`# tests 52`, `# pass 51`, `# fail 1`. Any other `not ok` line is a stop.

- [ ] **Step 9: Classify the open problems of `i18n check`**

Run:
```bash
cd site && node --input-type=module -e "
import { runCheck } from '../tools/i18n/lib/api.mjs';
const { errors, warnings } = await runCheck('i18n/config.json');
const counts = { missing: 0, binding: 0, stale: 0, code: 0 };
const unexpected = [];
const ALL = 'pl,de,fr,es,uk';
const NEW = 'de,fr,es,uk';
for (const p of errors) {
  const locales = p.locales.join(',');
  if (p.unit.startsWith('copy:/binding/') && /^missing/.test(p.cause) && locales === ALL) counts.binding++;
  else if (/^missing/.test(p.cause) && locales === NEW) counts.missing++;
  else if (/^stale/.test(p.cause) && locales === 'pl' && ['copy:/footer/open', 'pages:license.md'].includes(p.unit)) counts.stale++;
  else if (p.unit === 'pages:license.md' && locales === 'pl' && /code|tools\/i18n/.test(p.cause)) counts.code++;
  else unexpected.push(p.unit + ' [' + locales + ']: ' + p.cause);
}
console.log(JSON.stringify(counts));
const kinds = {};
for (const w of warnings) { const k = w.cause.split(/[ ,]/)[0]; kinds[k] = (kinds[k] || 0) + 1; }
for (const k of Object.keys(kinds)) if (k !== 'term') unexpected.push('warning ' + k + ': ' + kinds[k]);
console.log('warnings: ' + JSON.stringify(kinds));
console.log('unexpected: ' + unexpected.length);
for (const line of unexpected) console.log('  ' + line);"
```
Expected:

```
{"missing":99,"binding":3,"stale":2,"code":1}
warnings: {"term":<n>}
unexpected: 0
```

Why these numbers: the four new locales miss every unit, merged into one problem per unit: 6 pages + 87 old catalog strings + 6
summaries = 99; the three `binding.*` strings miss in all five targets (the Polish too); `footer.open` and `license.md` changed in
English after the Polish lock (stale); and the Polish `license.md` lacks the new code span `` `tools/i18n/` `` (check 5). The causes
are matched by their first word (`missing`, `stale`) as the kit's report writes them (spec, Checks: the example line
`pages:pricing.mdx [de, fr]: stale, the English changed ...`). This is the red state Task 12 starts from.

- [ ] **Step 10: Commit (red on purpose)**

```bash
git add site/src/lib/locales.mjs site/i18n/config.json site/src/copy/en.json site/src/content/docs/license.md \
  site/src/lib/copy.mjs site/src/components/PageTitle.astro site/src/styles/theme.css site/scripts/prebuild.test.mjs
git -c user.name=Alex -c user.email=mwppl123@gmail.com commit -m "feat: site english side of four new languages and the binding note"
git status --porcelain
```

Expected: the commit, then no line from `git status`. The build is not run: it stops in the prebuild's tests (Step 8), and after them
at the version summaries (`src/data/version-summaries.de.json: the file is missing`). Task 12 follows on the same branch before any
merge or push.

---

### Task 12: The first `/translate` run (the orchestrator, with the owner)

Not an implementer task: the session that orchestrates runs the skill (spec, The skill: "The session that runs the skill is the
orchestrator"), the owner approves the Polish diff and the report. The task ends when `i18n check` is green, the owner has said yes,
the memory holds the approved pairs, and the code imports the four new catalogs and summary files.

**Files:**
- Create (by the translators): `site/src/content/docs/{de,fr,es,uk}/{index.mdx,fit.mdx,compare.mdx,pricing.mdx,license.md,versions.mdx}`
  (24 files), `site/src/copy/{de,fr,es,uk}.json`, `site/src/data/version-summaries.{de,fr,es,uk}.json`
- Modify (by the translators): `site/src/copy/pl.json` (`binding.*`, `footer.open`), `site/src/content/docs/pl/license.md` (line 22)
- Modify (by the skill): `site/i18n/i18n.lock.json`, `site/i18n/lessons.md`, `tools/i18n/kb/lessons.md`; and, only after the owner's
  yes on each proposal, `site/i18n/glossary.json` and `tools/i18n/kb/glossary.json`
- Create (by `remember`): `site/i18n/memory/{de,fr,es,uk}.jsonl`; Modify: `site/i18n/memory/pl.jsonl`
- Modify (by hand, Step 7): `site/src/lib/copy.mjs` (imports, `CATALOGS`), `site/src/lib/summaries.mjs` (imports, `SUMMARIES`)
- Test: `site/scripts/prebuild.test.mjs` (three new tests)

**Interfaces:**
- Consumes: the skill `/translate` (Task 7, `tools/i18n/skill.md`), the CLI (Tasks 4-5), the red state of Task 11.
- Produces: `CATALOGS` and `SUMMARIES` with the six codes; the site in six languages; `i18n check: ok`; 42 built HTML files.

**Stop conditions:** the skill reports a unit still failing after its rounds, or an open reviewer finding (each goes to the owner as
a question; nothing is locked or committed for it); the owner has not said yes to the Polish diff and to the report; the classifier of
Step 1 differs from Task 11 Step 9; a translator changed an English file (`git diff --stat -- site/src/content/docs/*.md*
site/src/copy/en.json site/src/data/version-summaries.en.json` prints anything).

- [ ] **Step 1: Re-run the classifier of Task 11 Step 9**

Expected: the same three lines. Anything else: stop (something changed between the tasks).

- [ ] **Step 2: Run `/translate`**

Run the skill in the orchestrating session. Add these site pitfalls to each translator's brief (they come from the site's own tests
and checks, not from the skill's general rules):

1. In `index.mdx`, `title` and `hero.title` equal the catalog's `start.headline` of the same locale, character for character (test
   `copy: the headline is the title and the hero title of the Start page in every catalog`).
2. `date.pattern` keeps the three placeholders `{d}`, `{m}`, `{y}` (check 10); German writes `"{d}. {m} {y}"` (spec, Copy catalogs).
   `date.months` holds twelve short month names of the locale.
3. Every internal link and every `href` prop to a page carries the locale: `/Auth-Core/pricing/` becomes `/Auth-Core/de/pricing/`
   (check 6); a link to a file that is not a page stays equal.
4. `Auth-Core`, `BSL 1.1` and `Toviq` stay in Latin letters, also in Ukrainian (check 9, the project's `keep` list).
5. The changelog bodies are not translated (they come from `CHANGELOG.md`); only `versions.*` and the summaries are.
6. `compare.pickLabel` and `compare.insteadLabel` are shown by CSS `content`; any quote character in them is fine (`cssString`
   escapes it).

Expected at the end of the skill: its report in Polish, per locale (spec, The skill, step 6), with `check` green, the lessons
written, the glossary proposals listed and not yet written.

- [ ] **Step 3: The owner approves the Polish diff and the report**

Show the owner `git diff -- site/src/copy/pl.json site/src/content/docs/pl/license.md` (the Polish units the run changed: the three
`binding.*` strings, `footer.open` and `license.md`) and the skill's report. Stop until the owner says yes; a correction the owner
makes is a hand edit, handled by `/translate learn` (spec, The skill, step 7). On the yes the skill relocks the Polish units with
`--reviewed owner`. Ask separately about each glossary proposal; write only the approved ones.

- [ ] **Step 4: Check the Polish lock entries**

Run:
```bash
cd site && node --input-type=module -e "
import lock from './i18n/i18n.lock.json' with { type: 'json' };
const pl = Object.entries(lock.units).filter(([, locales]) => locales.pl);
const notOwner = pl.filter(([, locales]) => locales.pl.reviewed !== 'owner');
console.log(pl.length + ' pl entries, ' + notOwner.length + ' not reviewed by the owner');
console.log(pl.filter(([, locales]) => locales.pl.by === 'machine').map(([unit]) => unit).sort().join('\n'));"
```
Expected:

```
102 pl entries, 0 not reviewed by the owner
copy:/binding/english
copy:/binding/license
copy:/binding/note
copy:/footer/open
pages:license.md
```

(6 pages + 90 strings + 6 summaries; the five machine-made Polish units are the ones the owner approved in Step 3, the rest stay as
adopted in Task 10.)

- [ ] **Step 5: Remember the approved run**

Run: `cd site && npm run --silent i18n -- remember; echo "exit $?"`
Expected: `exit 0`; `ls site/i18n/memory` lists `de.jsonl  es.jsonl  fr.jsonl  pl.jsonl  uk.jsonl`;
`ls tools/i18n/kb` lists no `memory` entry (criterion 16).

- [ ] **Step 6: Write the failing tests**

Append to `site/scripts/prebuild.test.mjs`:

```js
test('copy: a catalog and a summary file for every locale of the list', () => {
  assert.deepEqual(Object.keys(CATALOGS), CODES);
  assert.deepEqual(Object.keys(SUMMARIES), CODES);
  for (const item of sidebarItems()) assert.deepEqual(Object.keys(item.translations), TARGETS, item.slug);
});

test('dates: one date in each of the six locales', () => {
  assert.equal(formatDate('2026-11-24', 'en'), '24 Nov 2026');
  assert.equal(formatDate('2026-11-24', 'pl'), '24 lis 2026');
  assert.equal(copyFor('de').date.pattern, '{d}. {m} {y}');
  assert.equal(formatDate('2026-11-24', 'de'), '24. ' + copyFor('de').date.months[10] + ' 2026');
  for (const code of ['fr', 'es', 'uk']) {
    const { months, pattern } = copyFor(code).date;
    assert.deepEqual(pattern.match(/\{[dmy]\}/g).sort(), ['{d}', '{m}', '{y}'], code);
    assert.equal(formatDate('2026-11-24', code), pattern.replace('{d}', '24').replace('{m}', months[10]).replace('{y}', '2026'), code);
  }
});

test('binding note: the real catalogs of the binding locales', () => {
  for (const code of BINDING_LOCALES) {
    for (const slug of BINDING_SLUGS) {
      const note = bindingNote(code, slug);
      assert.equal(note.note, copyFor(code).binding.note, code);
      assert.equal(note.english, copyFor(code).binding.english, code);
      assert.equal(note.license, copyFor(code).binding.license, code);
      assert.equal(note.englishHref, '/Auth-Core/' + slug + '/');
      assert.notEqual(note.note, copyFor(SOURCE).binding.note, code + ': the note is translated');
    }
  }
});
```

The German pattern is a literal (the spec names it); the month names of the four new locales and the French, Spanish and Ukrainian
patterns come from the translators, so the test reads them from the catalogs and proves the pattern and the month index.

Run: `cd site && node --test --test-reporter=tap scripts/*.test.mjs 2>&1 | grep -E "^not ok|^# (tests|pass|fail)"`
Expected: `not ok` for `copy: a catalog and a summary file for every locale of the list` and `dates: one date in each of the six
locales` (`copyFor: no catalog for the locale "de"`), and for `binding note: the real catalogs of the binding locales`;
`# tests 55`, `# pass 52`, `# fail 3`. (The shape test of Task 11 passes now: `pl.json` has `binding`.)

- [ ] **Step 7: The code imports the four new catalogs and summary files**

`site/src/lib/copy.mjs`: after `import pl from '../copy/pl.json' with { type: 'json' };` add

```js
import de from '../copy/de.json' with { type: 'json' };
import fr from '../copy/fr.json' with { type: 'json' };
import es from '../copy/es.json' with { type: 'json' };
import uk from '../copy/uk.json' with { type: 'json' };
```

and `export const CATALOGS = { en, pl };` becomes `export const CATALOGS = { en, pl, de, fr, es, uk };`.

`site/src/lib/summaries.mjs`: after `import pl from '../data/version-summaries.pl.json' with { type: 'json' };` add

```js
import de from '../data/version-summaries.de.json' with { type: 'json' };
import fr from '../data/version-summaries.fr.json' with { type: 'json' };
import es from '../data/version-summaries.es.json' with { type: 'json' };
import uk from '../data/version-summaries.uk.json' with { type: 'json' };
```

and `export const SUMMARIES = { en, pl };` becomes `export const SUMMARIES = { en, pl, de, fr, es, uk };`.

Run: `cd site && node --test --test-reporter=tap scripts/*.test.mjs 2>&1 | grep -E "^not ok|^# (tests|pass|fail)"`
Expected: `# tests 55`, `# pass 55`, `# fail 0`.

- [ ] **Step 8: Check and build**

Run: `cd site && npm run --silent i18n -- check; echo "exit $?"`
Expected: `i18n check: ok`, `exit 0`.

Run: `cd site && npm run build 2>&1 | grep -E "prebuild ok|prebuild failed|check-links|^ℹ fail" ; echo "exit ${PIPESTATUS[0]}"`
Expected: two `ℹ fail 0` lines, `prebuild ok: python, 7 versions (6 server), summaries and translations checked` (or `py -3`),
`check-links ok: 42 pages, <n> links`, `exit 0`. The 42 HTML files are 36 pages, `404.html` and Starlight's five fallback 404 pages
(`pl/404/`, `de/404/`, `fr/404/`, `es/404/`, `uk/404/`).

Run:
```bash
cd site && node --input-type=module -e "
import { readFileSync } from 'node:fs';
import entry from './dist/pagefind/pagefind-entry.json' with { type: 'json' };
console.log('pagefind: ' + Object.keys(entry.languages).sort().join(','));
console.log('sitemap: ' + (readFileSync('dist/sitemap-0.xml', 'utf8').match(/<loc>/g) ?? []).length + ' loc');"
```
Expected: `pagefind: de,en,es,fr,pl,uk` and `sitemap: 36 loc` (spec "To verify" 5: Starlight and Pagefind cover the four new locales
without settings).

- [ ] **Step 9: Commit**

Run first: `git status --porcelain` and compare it with the list below; a file outside the list is a stop.

```bash
git add site/src/content/docs/de site/src/content/docs/fr site/src/content/docs/es site/src/content/docs/uk \
  site/src/copy/de.json site/src/copy/fr.json site/src/copy/es.json site/src/copy/uk.json site/src/copy/pl.json \
  site/src/data/version-summaries.de.json site/src/data/version-summaries.fr.json site/src/data/version-summaries.es.json \
  site/src/data/version-summaries.uk.json site/src/content/docs/pl/license.md site/i18n/i18n.lock.json site/i18n/lessons.md \
  site/i18n/memory/pl.jsonl site/i18n/memory/de.jsonl site/i18n/memory/fr.jsonl site/i18n/memory/es.jsonl site/i18n/memory/uk.jsonl \
  tools/i18n/kb/lessons.md site/src/lib/copy.mjs site/src/lib/summaries.mjs site/scripts/prebuild.test.mjs
git status --porcelain
```

Add `site/i18n/glossary.json` and `tools/i18n/kb/glossary.json` to the `git add` only when the owner approved a proposal for that
file in Step 3; `tools/i18n/kb/lessons.md` only when the run wrote a language lesson. `git status --porcelain` must then show only
staged lines (`A ` or `M `), 24 of them under `site/src/content/docs/{de,fr,es,uk}/`.

```bash
git -c user.name=Alex -c user.email=mwppl123@gmail.com commit -m "feat: site in german, french, spanish and ukrainian"
git status --porcelain
```

Expected: the commit, then no line from `git status`.

---

### Task 13: The Cyrillic font (the owner picks from screenshots)

Space Grotesk has no Cyrillic, so Ukrainian text falls back to a system font. Both candidates are installed only inside this task
(Decision 4), the Ukrainian Start page is shot in each, the owner picks, and the other one is removed before the commit. Only the
`cyrillic` subset files of weights 400, 500 and 700 are loaded, after Space Grotesk in the stack, so Latin letters keep Space
Grotesk.

**Files:**
- Modify: `site/package.json` (`dependencies`: one new exact pin)
- Modify: `site/package-lock.json` (by npm)
- Modify: `site/astro.config.mjs` (`customCss`: three lines after `'@fontsource/ibm-plex-mono/500.css',`)
- Modify: `site/src/styles/theme.css` (line 37, `--sl-font`)
- Modify: `site/CREDITS.md` (the `## Fonts` list: one new item)

**Interfaces:**
- Consumes: the built site of Task 12 (`/Auth-Core/uk/` exists).
- Produces: the family `'Manrope'` or `'Onest'` (the owner's pick, called FONT below) in `--sl-font` after `'Space Grotesk'`;
  `@fontsource/manrope@5.3.0` or `@fontsource/onest@5.3.1` pinned exactly.

**Stop conditions:** the owner has not said yes to the download (Step 1) or has not picked (Step 6); a candidate's
`cyrillic-400.css`, `cyrillic-500.css` or `cyrillic-700.css` is missing, or names another family (Step 3); `check-pins.py` fails; the
check of Step 11 gives any `false`.

- [ ] **Step 1: Ask the owner for the download**

Run: `npm view @fontsource/manrope@5.3.0 license dist.unpackedSize && npm view @fontsource/onest@5.3.1 license dist.unpackedSize`
Expected (read from the registry when the plan was written): `OFL-1.1` and `728396` for Manrope, `OFL-1.1` and `1405422` for Onest.
Ask the owner: "Download the npm packages `@fontsource/manrope@5.3.0` (0.7 MB unpacked) and `@fontsource/onest@5.3.1` (1.4 MB
unpacked) from registry.npmjs.org into `site/node_modules`, to shoot the Ukrainian Start page in each?" Stop until the answer.

- [ ] **Step 2: Install both, exactly pinned**

Run: `cd site && npm install --save-exact @fontsource/manrope@5.3.0 @fontsource/onest@5.3.1 && grep -n "fontsource" package.json`
Expected: `added 2 packages`, then the four `@fontsource/...` lines of `package.json`, the two new ones as `"5.3.0"` and `"5.3.1"`
(no `^`).

- [ ] **Step 3: The subset files and their family names**

Run:
```bash
cd site && for font in manrope onest; do for weight in 400 500 700; do
  file="node_modules/@fontsource/$font/cyrillic-$weight.css"
  echo "$file: $(grep -o "font-family: '[^']*'" "$file" | sort -u) $(grep -c "unicode-range" "$file") $(grep -o 'url([^)]*woff2)' "$file" | head -1)"
done; done
```
Expected six lines: the three Manrope files with `font-family: 'Manrope'`, the three Onest files with `font-family: 'Onest'`, each
`0` (no `unicode-range`: the per-subset file holds only Cyrillic glyphs, and the stack order keeps Latin on Space Grotesk) and a
relative `url(./files/...-cyrillic-<weight>-normal.woff2)`. A relative URL is served from the site's own host (spec 0018, rule 3).

- [ ] **Step 4: Build and shoot with Manrope**

In `site/astro.config.mjs`, after `'@fontsource/ibm-plex-mono/500.css',` insert:

```js
        '@fontsource/manrope/cyrillic-400.css',
        '@fontsource/manrope/cyrillic-500.css',
        '@fontsource/manrope/cyrillic-700.css',
```

In `site/src/styles/theme.css` line 37, `--sl-font: 'Space Grotesk', system-ui, sans-serif;` becomes
`--sl-font: 'Space Grotesk', 'Manrope', system-ui, sans-serif;`.

Run: `cd site && npm run build 2>&1 | grep -E "check-links|prebuild failed" ; echo "exit ${PIPESTATUS[0]}"`
Expected: `check-links ok: 42 pages, <n> links`, `exit 0`.

Start `npm run preview` in `site/` as a background command. In the session's browser, open
`http://localhost:4321/Auth-Core/uk/` at 1440 x 900, run `localStorage.setItem('starlight-theme', 'dark')`, reload, and take a
full-width screenshot of the first screen: `uk-start-manrope-1440-dark`. Stop the preview.

- [ ] **Step 5: Build and shoot with Onest**

In the three lines of Step 4 in `site/astro.config.mjs`, `manrope` becomes `onest`; in `theme.css` line 37, `'Manrope'` becomes
`'Onest'`. Build as in Step 4 (same expected lines), start the preview, shoot the same view: `uk-start-onest-1440-dark`. Stop the
preview.

- [ ] **Step 6: The owner picks**

Report both screenshots to the orchestrator, who shows them to the owner with the question "Manrope or Onest for the Ukrainian
text?" (spec, Open questions 1). Stop until the pick. Below, FONT is the picked family (`Manrope` or `Onest`) and `font` its package
name (`manrope` or `onest`).

- [ ] **Step 7: Keep the picked font only**

1. If the pick is Manrope: restore the Manrope lines of Step 4 in `astro.config.mjs` and `theme.css`, then run
   `cd site && npm uninstall @fontsource/onest`.
2. If the pick is Onest: leave the files as Step 5 left them, then run `cd site && npm uninstall @fontsource/manrope`.

Run: `cd site && grep -n "fontsource" package.json astro.config.mjs && grep -n "\-\-sl-font:" src/styles/theme.css`
Expected: in `package.json` three `@fontsource` pins (IBM Plex Mono, the picked font, Space Grotesk); in `astro.config.mjs` the five
old CSS lines and the three `cyrillic-` lines of the picked font; line 37 of `theme.css` naming `'Space Grotesk', 'FONT', system-ui,
sans-serif`. `grep -c "fontsource/<the other font>" package-lock.json` prints `0`.

- [ ] **Step 8: The credit**

In `site/CREDITS.md`, append to the `## Fonts` list one item in the shape of the two above it, with the font's name, its author as
the first `Copyright` line of `site/node_modules/@fontsource/<font>/LICENSE` names it, `under the SIL Open Font License 1.1`, the
project URL that the same line gives, and `Served from the site through the npm package` followed by the package name, the
Cyrillic letters only:

```markdown
- <FONT>, by <the authors of the Copyright line>, under the SIL Open Font License 1.1: <the URL of the Copyright line>. Served
  from the site through the npm package `@fontsource/<font>`, for Cyrillic letters only.
```

Run: `head -5 site/node_modules/@fontsource/<font>/LICENSE` first and copy the names and the URL from it; write nothing that line does
not say.

- [ ] **Step 9: The pin rules**

Run: `py -3 scripts/check-pins.py`
Expected: `every image is pinned by digest, every workflow action by commit SHA, the site's packages by exact version, ...` (the
script's success line), exit 0.

- [ ] **Step 10: Build**

Run: `cd site && npm run build 2>&1 | grep -E "prebuild ok|check-links|^ℹ fail" ; echo "exit ${PIPESTATUS[0]}"`
Expected: two `ℹ fail 0` lines, `prebuild ok: ...`, `check-links ok: 42 pages, <n> links`, `exit 0`.

- [ ] **Step 11: The font of a Cyrillic and a Latin word (criterion 12)**

Start the preview, open `http://localhost:4321/Auth-Core/uk/`, and run in the page (set `FONT` to the pick first):

```js
const FONT = 'Manrope';
await document.fonts.ready;
const h1 = document.querySelector('h1');
const style = getComputedStyle(h1);
const word = h1.textContent.match(/\p{Script=Cyrillic}+/u)[0];
const ctx = document.createElement('canvas').getContext('2d');
const width = (family, text) => { ctx.font = style.fontWeight + ' 48px ' + family; return ctx.measureText(text).width; };
({
  word,
  stack: style.fontFamily,
  cyrillicInFont: width(style.fontFamily, word) === width("'" + FONT + "'", word),
  cyrillicNotSystem: width(style.fontFamily, word) !== width('system-ui', word),
  latinInSpaceGrotesk: width(style.fontFamily, 'PostgreSQL') === width("'Space Grotesk'", 'PostgreSQL'),
  loaded: document.fonts.check(style.fontWeight + " 48px '" + FONT + "'", word),
});
```

Expected: `stack` naming `"Space Grotesk", FONT, system-ui, sans-serif` and the four booleans `true`. In the network log, the
`...-cyrillic-<weight>-normal.woff2` file comes from `localhost:4321`. Stop the preview. The output goes into the task report (and the
verifier repeats it in Task 15).

- [ ] **Step 12: Commit**

```bash
git add site/package.json site/package-lock.json site/astro.config.mjs site/src/styles/theme.css site/CREDITS.md
git -c user.name=Alex -c user.email=mwppl123@gmail.com commit -m "feat: site cyrillic font for ukrainian"
git status --porcelain
```

Expected: the commit, then no line from `git status`.

---

### Task 14: The documents

The release rule and the MIT list follow the six languages and the kit (spec, Documents). `tools/i18n/README.md` is the kit part's
(Task 6); `site/src/content/docs/license.md` and `footer.open` changed in Task 11.

**Files:**
- Modify: `CLAUDE.md` (lines 3-12, "Release condition")
- Modify: `docs/operations/releases.md` (line 9, under "Before the tag")
- Modify: `LICENSE` (lines 9-12, the `Licensed Work` parameter)
- Modify: `README.md` (line 240, the `**MIT:**` item of "License")

**Interfaces:**
- Consumes: `tools/i18n/skill.md` (Task 7), the six summary files (Task 12), `npm run i18n` (Task 10).
- Produces: nothing for code.

**Stop conditions:** `check-docs.py` fails on a line this task wrote and the fix would change what the spec's Documents section
says; any other line of these files would need a change.

- [ ] **Step 1: `CLAUDE.md`, "Release condition"**

Replace lines 3-12 (from `## Release condition` to `"Before the tag".`) with:

```markdown
## Release condition

Do not create a version tag until all six site summary files carry that version:

- `site/src/data/version-summaries.en.json`
- `site/src/data/version-summaries.pl.json`
- `site/src/data/version-summaries.de.json`
- `site/src/data/version-summaries.fr.json`
- `site/src/data/version-summaries.es.json`
- `site/src/data/version-summaries.uk.json`

The English is one to two sentences per version, written by hand. The other five are translated from the English with
`/translate` (the procedure is `tools/i18n/skill.md`); the owner approves the Polish. Without them the site's build fails on the
next push to `main`. The full order of a release is in [`docs/operations/releases.md`](docs/operations/releases.md),
"Before the tag".
```

- [ ] **Step 2: `docs/operations/releases.md`, "Before the tag"**

Replace line 9 (`Add the version's summary, in Polish and in English, ...`) with:

```markdown
Every version needs its summary in the six languages of the site, or the site's build fails:

1. Write the English summary, one to two sentences, in `site/src/data/version-summaries.en.json`.
2. Run `/translate` in a Claude Code session (the procedure is `tools/i18n/skill.md`). It translates the summary into the other five
   files, `site/src/data/version-summaries.pl.json`, `site/src/data/version-summaries.de.json`,
   `site/src/data/version-summaries.fr.json`, `site/src/data/version-summaries.es.json` and
   `site/src/data/version-summaries.uk.json`, checks them and locks them.
3. Approve the Polish summary: the skill shows its diff and waits for the owner's yes.
4. In `site/`, run `npm run i18n -- check` (it prints `i18n check: ok`) and `npm run build`.
```

- [ ] **Step 3: `LICENSE`, the files outside the Licensed Work**

Replace lines 9-12 (from `                      The files under clients/, samples/, docs/ and site/ are` to `                      directories).`)
with these four lines, each indented with 22 spaces like the lines around them:

```text
                      The files under clients/, samples/, docs/, site/ and
                      tools/i18n/ are not part of the Licensed Work; they are
                      licensed under the MIT License (see the LICENSE file in
                      each of those directories).
```

`tools/i18n/LICENSE` exists (the kit part, Task 1).

- [ ] **Step 4: `README.md`, "License"**

Line 240, ``- **MIT:** `clients/`, `samples/`, `docs/` and `site/` are under the MIT License (see the `LICENSE` file in each).``,
becomes:

```markdown
- **MIT:** `clients/`, `samples/`, `docs/`, `site/` and `tools/i18n/` are under the MIT License (see the `LICENSE` file in each).
```

- [ ] **Step 5: Verify**

Run: `py -3 scripts/check-docs.py && py -3 scripts/check-docs.py docs/operations/releases.md CLAUDE.md`
Expected: `all links, paths, files and tests resolve` twice (the second run covers the two files the default list skips).

Run: `grep -c "tools/i18n/" CLAUDE.md docs/operations/releases.md LICENSE README.md site/src/content/docs/license.md`
Expected: `CLAUDE.md:1`, `docs/operations/releases.md:1`, `LICENSE:1`, `README.md:1`, `site/src/content/docs/license.md:1`.

Run: `for f in CLAUDE.md docs/operations/releases.md; do echo "$f:$(grep -o "version-summaries\.\(en\|pl\|de\|fr\|es\|uk\)\.json" $f | sort -u | wc -l)"; done`
Expected: `CLAUDE.md:6`, `docs/operations/releases.md:6` (six different file names in each).

- [ ] **Step 6: Commit**

```bash
git add CLAUDE.md docs/operations/releases.md LICENSE README.md
git -c user.name=Alex -c user.email=mwppl123@gmail.com commit -m "docs: release rule and mit list for six languages and the i18n kit"
git status --porcelain
```

Expected: the commit, then no line from `git status`.

---

### Task 15: Local verification (the verifier, not an implementer)

Run by a verifier. Everything happens in clean clones outside the worktree, in one scratch folder `$V`; every break is undone with
`git checkout -- .` (or `git checkout HEAD -- .` after a removal) in the clone, and the folder is deleted at the end. Nothing is
committed. Each step names the criteria it guards; the report has one line per step (PASS or FAIL with the decisive output line).

**Files:** none in the repository. **Interfaces:** the branch `claude/happy-lalande-c188de` after Task 14.

**Stop conditions:** none stops the run; a FAIL is reported with its output and the run goes on, except Step 1 (no build, nothing
else can run) and the owner's no to the axe download (Step 11.1 is then reported as not run).

- [ ] **Step 1: Clean clone, Windows (criterion 6)**

```bash
V="$(mktemp -d)"
echo "$V"
git clone -q --no-local --branch claude/happy-lalande-c188de "$(git rev-parse --show-toplevel)" "$V/repo"
cd "$V/repo/site" && npm ci && npm run build; echo "exit $?"
```

Expected: two `ℹ fail 0` lines (the kit's tests, then the 55 site tests); `prebuild ok: python, 7 versions (6 server), summaries and
translations checked` (or `py -3`); the links validator's success line; `check-links ok: 42 pages, <n> links`; `exit 0`.

- [ ] **Step 2: Clean clone, Linux container (criterion 6)**

```bash
MSYS_NO_PATHCONV=1 docker run --rm -v "$(cygpath -w "$V/repo")":/repo -w /repo/site node:24-bookworm \
  bash -c "rm -rf node_modules dist .astro && npm ci && npm run build"; echo "exit $?"
```

Expected: the lines of Step 1, with `python3` as the interpreter; `exit 0`. Then rebuild on Windows for the steps below:
`cd "$V/repo/site" && rm -rf node_modules dist .astro && npm ci --silent && npm run build > /dev/null 2>&1; echo "exit $?"`, `exit 0`.

- [ ] **Step 3: English and Polish as before the catalogs (criterion 7)**

The comparison is between the parent of the Task 8 commit and the Task 10 commit (the last commit before the new locales):

```bash
cd "$V/repo"
TASK8=$(git log --format=%H --grep='^refactor: site copy in catalogs over one list of locales$' -n 1)
TASK10=$(git log --format=%H --grep='^feat: site checks its translations with the i18n kit, polish adopted$' -n 1)
for name in before after; do git clone -q --no-local "$V/repo" "$V/$name"; done
git -C "$V/before" checkout -q "$TASK8^"
git -C "$V/after" checkout -q "$TASK10"
for name in before after; do (cd "$V/$name/site" && npm ci --silent && npm run build > "$V/$name.log" 2>&1; echo "$name exit $?"); done
```

Create `$V/compare-builds.mjs` with the code of Task 9 Step 12, unchanged, then run
`node "$V/compare-builds.mjs" "$V/before/site/dist" "$V/after/site/dist"`.

Expected:

```
before exit 0
after exit 0
pages: 14 before, 14 after
404.html lang: only before [] only after ["en","pl"]
pl/404/index.html lang: only before [] only after ["en","pl"]
differences: 2
```

The two lines are the 404 page's per-line `lang` (spec, Pages, 404). Then the screenshots: run `npx astro preview --port 4322` in
`$V/before/site` and `npx astro preview --port 4323` in `$V/after/site` (both in the background). For each of the twelve pages
(`/Auth-Core/`, `fit/`, `compare/`, `pricing/`, `license/`, `versions/`, and the same six under `/Auth-Core/pl/`), in each theme
(`localStorage.setItem('starlight-theme', 'dark')` or `'light'`, then a reload), at 1440 x 900, shoot the first screen on both
ports: 48 screenshots, named `<before|after>-<en|pl>-<page>-<theme>`. Put each pair side by side in the report; any visible
difference is a FAIL with its page. Stop both previews.

- [ ] **Step 4: Each break fails the build with its cause (criterion 8)**

In `$V/repo/site`, one break at a time; after each, `npm run build 2>&1 | grep -A4 "prebuild failed"`, note the decisive line, and
restore with `git checkout -- .` (Break 2: `git checkout HEAD -- .`).

| # | Break (run in `$V/repo/site`) | Expected line |
|---|---|---|
| 1 | `sed -i 's/Users belong to companies/Users are part of companies/' src/content/docs/fit.mdx` | `  pages:fit.mdx [pl, de, fr, es, uk]: stale, ...` |
| 2 | `git rm -q src/content/docs/de/compare.mdx` | `  pages:compare.mdx [de]: missing...` |
| 3 | `sed -i '0,/490/s//450/' src/content/docs/fr/pricing.mdx` | a `pages:pricing.mdx [fr]:` line naming `490` |
| 4 | `sed -i '0,/\/Auth-Core\/es\/pricing\//s//\/Auth-Core\/pricing\//' src/content/docs/es/license.md` | `  pages:license.md [es]: link /Auth-Core/pricing/ should be /Auth-Core/es/pricing/` |
| 5 | `sed -i '/^\[\^ba-docs\]:/d' src/content/docs/uk/compare.mdx` | a `pages:compare.mdx [uk]:` line naming `ba-docs` |
| 6 | the Python below, "newest" | `prebuild failed at the version summaries:` and `  src/data/version-summaries.uk.json: no summary for 0.4.0` |
| 7 | the Python below, "transliterated" | a `copy:/start/subline [uk]:` line naming `Auth-Core` |

Break 1 also fails nothing else: the sentence has no digit and no kept term. Break 4 relies on the Spanish License page linking the
Spanish Pricing page, as the English line 18 links `/Auth-Core/pricing/`; if `grep -c "/Auth-Core/es/pricing/"
src/content/docs/es/license.md` is `0`, the translator broke check 6 and Task 12 would not have passed: report it.

Break 6 ("newest": the summary of the first, newest version of the English file is deleted from the Ukrainian file):

```bash
py -3 - <<'EOF'
import json, pathlib
newest = next(iter(json.loads(pathlib.Path("src/data/version-summaries.en.json").read_text(encoding="utf-8"))))
path = pathlib.Path("src/data/version-summaries.uk.json")
data = json.loads(path.read_text(encoding="utf-8"))
del data[newest]
path.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
print("removed", newest)
EOF
```

Expected: `removed 0.4.0`, then the build line of the table (the site's own summary check runs before the kit, prebuild step 3).

Break 7 ("transliterated": `Auth-Core` written in Cyrillic letters in the Ukrainian subline; the letters are built from code points so
the plan holds no Cyrillic for this):

```bash
py -3 - <<'EOF'
import json, pathlib
cyrillic = "".join(chr(c) for c in [0x410, 0x443, 0x442, 0x445, 0x2d, 0x41a, 0x43e, 0x440])
path = pathlib.Path("src/copy/uk.json")
data = json.loads(path.read_text(encoding="utf-8"))
assert "Auth-Core" in data["start"]["subline"], "the Ukrainian subline has no Auth-Core"
data["start"]["subline"] = data["start"]["subline"].replace("Auth-Core", cyrillic)
path.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
print("transliterated")
EOF
```

Expected: `transliterated`, then the build line of the table (check 9, the project's `keep` list).

- [ ] **Step 5: `confirm` after a punctuation edit (criterion 9)**

In `$V/repo/site`:

```bash
sed -i 's/Users belong to companies, with members/Users belong to companies with members/' src/content/docs/fit.mdx
npm run build > /dev/null 2>&1; echo "before confirm exit $?"
npm run --silent i18n -- confirm pages:fit.mdx --reason "punctuation"; echo "confirm exit $?"
npm run build 2>&1 | grep -E "prebuild ok|check-links"; echo "after confirm exit ${PIPESTATUS[0]}"
git -C .. status --porcelain
git checkout -- . && git -C .. status --porcelain
```

Expected: `before confirm exit 1`; `confirm exit 0`; the `prebuild ok` and `check-links ok: 42 pages` lines and
`after confirm exit 0`; then exactly ` M site/i18n/i18n.lock.json` and ` M site/src/content/docs/fit.mdx` (no translation touched);
after the restore, nothing.

- [ ] **Step 6: Pages, `lang`, footer links, alternates, binding note, 404 and sitemap (criteria 10, 11, 19, 20)**

Create `$V/read-dist.mjs`:

```js
// read-dist.mjs: criteria 10, 11, 19 and 20 of spec 0019 over a built dist/. Run: node read-dist.mjs <site folder>.
import { readFileSync } from 'node:fs';
import { join } from 'node:path';

const site = process.argv[2];
const LOCALES = [['en', 'English'], ['pl', 'Polski'], ['de', 'Deutsch'], ['fr', 'Français'], ['es', 'Español'], ['uk', 'Українська']];
const SLUGS = ['', 'fit', 'compare', 'pricing', 'license', 'versions'];
const BINDING = ['de', 'fr', 'es', 'uk'];
const path = (code, slug) => '/Auth-Core/' + [code === 'en' ? '' : code, slug].filter(Boolean).map((part) => part + '/').join('');
const problems = [];
let pages = 0;

for (const [code] of LOCALES) {
  for (const slug of SLUGS) {
    const url = path(code, slug);
    const file = join(site, 'dist', url.slice('/Auth-Core/'.length), 'index.html');
    let html;
    try { html = readFileSync(file, 'utf8'); } catch { problems.push(url + ': no page'); continue; }
    pages++;
    const lang = /<html[^>]*\slang="([^"]+)"/.exec(html)?.[1];
    if (lang !== code) problems.push(url + ': html lang ' + lang);
    const footer = /<footer class="ac-footer[\s\S]*?<\/footer>/.exec(html)?.[0] ?? '';
    const links = [...footer.matchAll(/<a href="([^"]+)" hreflang="([^"]+)" lang="([^"]+)"[^>]*>([^<]*)<\/a>/g)]
      .map((found) => found.slice(1, 5).join(' '));
    const want = LOCALES.filter(([other]) => other !== code).map(([other, label]) => [path(other, slug), other, other, label].join(' '));
    if (JSON.stringify(links) !== JSON.stringify(want)) problems.push(url + ': footer links ' + JSON.stringify(links));
    const alternates = [...html.matchAll(/<link rel="alternate" hreflang="([^"]+)" href="([^"]+)"/g)].map((found) => found[1] + ' ' + found[2]);
    const wantAlternates = [...LOCALES.map(([other]) => other + ' https://mckcieply.github.io' + path(other, slug)),
      'x-default https://mckcieply.github.io' + path('en', slug)];
    if (JSON.stringify(alternates) !== JSON.stringify(wantAlternates)) problems.push(url + ': alternates ' + JSON.stringify(alternates));
    const binding = /<p class="ac-binding"[^>]*>([\s\S]*?)<\/p>/.exec(html)?.[1];
    const wantBinding = BINDING.includes(code) && (slug === 'license' || slug === 'pricing');
    if (Boolean(binding) !== wantBinding) problems.push(url + ': binding note ' + (binding ? 'shown' : 'missing'));
    if (binding) {
      if (!binding.includes('href="' + path('en', slug) + '" hreflang="en"')) problems.push(url + ': binding note without the English link');
      if (!binding.includes('href="https://github.com/MckCieply/Auth-Core/blob/main/LICENSE"')) problems.push(url + ': binding note without the LICENSE link');
    }
  }
}

const notFound = readFileSync(join(site, 'dist', '404.html'), 'utf8');
const lines = [...notFound.matchAll(/<p lang="([^"]+)"[^>]*>([^<]+)<\/p>/g)].map((found) => found[1]);
if (JSON.stringify(lines) !== JSON.stringify(LOCALES.map(([code]) => code))) problems.push('404.html: notFound lines ' + JSON.stringify(lines));
const notFoundFooter = /<footer class="ac-footer[\s\S]*?<\/footer>/.exec(notFound)?.[0] ?? '';
if (/hreflang=/.test(notFoundFooter)) problems.push('404.html: the footer has language links');

const locs = [...readFileSync(join(site, 'dist', 'sitemap-0.xml'), 'utf8').matchAll(/<loc>([^<]+)<\/loc>/g)].map((found) => found[1]).sort();
const wantLocs = LOCALES.flatMap(([code]) => SLUGS.map((slug) => 'https://mckcieply.github.io' + path(code, slug))).sort();
if (JSON.stringify(locs) !== JSON.stringify(wantLocs)) problems.push('sitemap: ' + locs.length + ' loc, not the 36 pages');

console.log('pages: ' + pages + ', 404 lines: ' + lines.length + ', sitemap: ' + locs.length + ' loc');
console.log(problems.length ? problems.join('\n') : 'dist ok');
```

Run: `node "$V/read-dist.mjs" "$V/repo/site"`
Expected: `pages: 36, 404 lines: 6, sitemap: 36 loc` and `dist ok`.

Then the same without JavaScript (criterion 10): the pages are static HTML, so what a reader without JavaScript gets is what the
server sends. Start `npx astro preview` in `$V/repo/site` (background) and run:

```bash
for page in "" de/ fr/fit/ es/compare/ uk/pricing/ pl/license/ uk/versions/; do
  html=$(curl -s "http://localhost:4321/Auth-Core/$page")
  echo "/$page $(echo "$html" | grep -o '<html[^>]*lang="[^"]*"' | grep -o 'lang="[^"]*"') $(echo "$html" | grep -o 'hreflang="[a-z]*" lang=' | wc -l)"
done
```

Expected: seven lines, each with the page's `lang` and `5` (the five footer links in the HTML itself). Keep the preview for Steps 7
to 11.

- [ ] **Step 7: The Cyrillic font (criterion 12)**

On `http://localhost:4321/Auth-Core/uk/`, run the script of Task 13 Step 11 with `FONT` set to the family in `site/src/styles/theme.css`
line 37. Expected: the four booleans `true`. Put the output in the report.

- [ ] **Step 8: No other host, no cookie (criterion 13)**

In `$V/repo/site`:

```bash
py -3 - <<'EOF'
import pathlib, re
problems = []
for path in pathlib.Path("dist").rglob("*"):
    if path.suffix == ".html":
        for tag in re.findall(r"<(?:script|img|link)\b[^>]*>", path.read_text(encoding="utf-8"), re.I):
            link = re.search(r"\b(?:src|href)=\"(https?:)?//", tag)
            rel = re.search(r"\brel=\"([^\"]*)\"", tag)
            if link and (not tag.lower().startswith("<link") or (rel and set(rel.group(1).split()) & {"stylesheet", "preload", "modulepreload", "icon"})):
                problems.append(str(path) + ": " + tag[:120])
    elif path.suffix == ".css":
        problems += [str(path) + ": " + m for m in re.findall(r"url\(\s*['\"]?(?:https?:)?//[^)]*\)", path.read_text(encoding="utf-8"))]
print("\n".join(problems) or "no request to another host")
EOF
curl -sI http://localhost:4321/Auth-Core/uk/ | grep -ci "set-cookie"
```

Expected: `no request to another host`; `0`. (The `alternate` links and the canonical URL name `https://mckcieply.github.io`, but
they are not requests: the script checks only `stylesheet`, `preload`, `modulepreload` and `icon` links.) Then load the Start,
Pricing and License pages of `de`, `fr`, `es` and `uk` with the browser's network log open: every request goes to `localhost:4321`,
and `document.cookie` is `''` on each.

- [ ] **Step 9: Screenshots of the six Start pages**

At 1440 x 900 and at 375 x 812, dark theme, shoot the first screen of `/Auth-Core/`, `/pl/`, `/de/`, `/fr/`, `/es/` and `/uk/`: 12
screenshots, named `start-<code>-<width>-dark`. At 375 px, on each of the six, run
`document.documentElement.scrollWidth <= innerWidth` (expected `true`: the five footer links wrap) and scroll to the footer for one
more screenshot of `start-uk-375-footer`.

- [ ] **Step 10: The documents (criteria 17, 21)**

1. Criterion 17: read root `CLAUDE.md` "Release condition", `docs/operations/releases.md` "Before the tag", `LICENSE` lines 9-12
   and `README.md` "License" against the spec's Documents section, one line each in the report. Then
   `grep -c "tools/i18n/" CLAUDE.md docs/operations/releases.md LICENSE README.md`: each at least `1`.
2. Criterion 21: `grep -n "no pl string literal" site/scripts/prebuild.test.mjs` names the guard test, and its `✔` line is in the
   build output of Step 1 (the prebuild uses the default reporter).

- [ ] **Step 11: Accessibility (criterion 14)**

1. **axe (owner's yes first):** the download is the npm package `axe-core` (one tarball from registry.npmjs.org, about 0.5 MB; the
   version is the one `npm view axe-core version` prints, named in the report). After the yes:

```bash
AXE="$V/axe"
mkdir -p "$AXE" && (cd "$AXE" && npm pack "axe-core@$(npm view axe-core version)" && tar -xzf axe-core-*.tgz)
py -3 -m http.server 8765 --bind 127.0.0.1 --directory "$AXE/package"
```

   (the server runs in the background). On the Start, Pricing and Comparison pages of `de`, `fr`, `es` and `uk`, in each theme, run in
   the page:

```js
await new Promise((ok, no) => { const s = document.createElement('script'); s.src = 'http://127.0.0.1:8765/axe.min.js'; s.onload = ok; s.onerror = no; document.head.append(s); });
(await axe.run(document, { resultTypes: ['violations'] })).violations.map((v) => v.impact + ' ' + v.id + ': ' + v.nodes.length);
```

   Expected `[]` on all 24 runs. The axe script is the only request to another origin here, and it is the verifier's, not the site's.
   A violation the same page shows in English too is reported as such (it is not new in this spec, but it still fails criterion 14).

2. **Touch targets:** on the Start, Pricing, License and Comparison pages of `de` and `uk` at 375 px run:

```js
[...document.querySelectorAll('a, button, select, summary, input')].filter((e) => e.offsetParent !== null).filter((e) => !(e.closest('.sl-markdown-content') && e.closest('p, li, td, th') && !e.matches('.ac-target, .ac-button, .ac-version-links a'))).map((e) => [e.textContent.trim().slice(0, 30) || e.getAttribute('aria-label'), Math.round(e.getBoundingClientRect().width), Math.round(e.getBoundingClientRect().height)]).filter(([, w, h]) => w < 44 || h < 44);
```

   Expected `[]`. The two links of the binding note (in the title band, outside `.sl-markdown-content`) and the five footer links are
   among the elements checked. A listed element is reported with its selector; the fix is a CSS line in `site/src/styles/theme.css`
   on this branch, made by an implementer before the merge.

- [ ] **Step 12: The translation run and the memory (criteria 15, 16, 18)**

1. Criterion 15: the orchestrator's notes of Task 12 hold `i18n check: ok`, no open reviewer finding, the lessons and glossary
   proposals listed, and the owner's yes on the Polish diff and on the report. The verifier quotes the line of each from the run-state
   or the session (it does not re-run the skill).
2. Criterion 16 (the site's half): `ls "$V/repo/site/i18n/memory"` prints `de.jsonl  es.jsonl  fr.jsonl  pl.jsonl  uk.jsonl`; each
   file's lines parse as JSON with `project` `auth-core-site`; `ls "$V/repo/tools/i18n/kb"` lists no `memory`.
3. Criterion 18: the build output of Step 1 holds the `✔` lines of `dates: one date in each of the six locales`,
   `footnote labels: the heading and the back label are the catalog's for each locale` and
   `sidebar: the five labels are the catalog's for each locale`
   (`npm run build 2>&1 | grep -E "✔ .*(dates: one date|footnote labels: the heading|sidebar: the five)"` in `$V/repo/site`: three
   lines).

- [ ] **Step 13: Report and clean up**

Stop the preview and the `http.server`; `rm -rf "$V"`. The report: one line per step 1 to 12 (PASS or FAIL with the decisive
output), the 48 side-by-side screenshots of Step 3 and the 13 of Step 9, the font output of Step 7, the axe version, and any owner
question that came up.

---

### Task 16: Merge (the orchestrator; the owner's yes)

Run by the orchestrator. **Each step that changes `main` or the remote needs the owner's yes, asked for that step alone.** Before
Step 1 the verifier's report of Task 15 is all PASS, or every FAIL is fixed on this branch and verified again.

- [ ] **Step 1: Merge into `main` (owner yes needed)**

The main checkout is `C:\Users\mwppl\code\Auth-Core` (on `main`). With the real date and time:

```bash
git -C /c/Users/mwppl/code/Auth-Core status --porcelain
git -C /c/Users/mwppl/code/Auth-Core branch --show-current
git -C /c/Users/mwppl/code/Auth-Core -c user.name=Alex -c user.email=mwppl123@gmail.com merge --no-ff claude/happy-lalande-c188de \
  -m "merge: site in six languages and a reusable translation kit"
git -C /c/Users/mwppl/code/Auth-Core log --oneline -3
```

Expected: an empty status and `main` before; the merge commit on top of `main`, with no trailer line.

- [ ] **Step 2: The checks in the main checkout**

```bash
cd /c/Users/mwppl/code/Auth-Core && py -3 scripts/check-docs.py && py -3 scripts/check-docs.py docs/operations/releases.md CLAUDE.md \
  && py -3 scripts/check-pins.py && (cd site && npm ci && npm run build 2>&1 | grep -E "prebuild ok|check-links"); echo "exit $?"
```

Expected: `all links, paths, files and tests resolve` twice, the `check-pins.py` success line, `prebuild ok: ...`,
`check-links ok: 42 pages, <n> links`, `exit 0`.

- [ ] **Step 3: Push `main` (a separate owner yes)**

Run: `git -C /c/Users/mwppl/code/Auth-Core push origin main`
Expected: `main -> main`. The push starts the workflow `site` (it changes `site/**` and `tools/i18n/**`).

- [ ] **Step 4: Wait for the run, on a signal**

```bash
RUN=$(gh run list -R MckCieply/Auth-Core --workflow site.yml --branch main --limit 1 --json databaseId --jq '.[0].databaseId')
gh run watch "$RUN" -R MckCieply/Auth-Core --exit-status
```

The watch is one background command (the Bash tool with `run_in_background: true`), never a loop of turns. Expected: both jobs green.
If `build` fails, read `gh run view "$RUN" -R MckCieply/Auth-Core --log-failed`, take the first failing line, and report it; a fix is a
new branch, not a change on `main`.

- [ ] **Step 5: The live site**

```bash
for page in "" de/ fr/ es/ uk/ uk/license/; do curl -sI "https://mckcieply.github.io/Auth-Core/$page" | head -1; done
curl -s https://mckcieply.github.io/Auth-Core/uk/ | grep -o '<html[^>]*lang="uk"' | wc -l
```

Expected: `HTTP/2 200` six times, then `1`. No tag is made: the site has no version of its own, and no service version changed.

---

---

## Decisions taken in this plan

Choices the spec leaves open, taken here so that no implementer reopens them.

1. **The branch** is the spec's, `claude/happy-lalande-c188de`, merged into `main` locally with `--no-ff` at the end, as in plan 0018.
2. **The config's `targets` grow in two steps:** `["pl"]` while the site has two languages (Task 10), all five when the new locales
   come (Task 11). So every task before Task 11 ends with a green build.
3. **The translations are not in this plan.** Task 12 is the skill's first run; the plan fixes only the English strings (spec
   Appendix A) and the procedure.
4. **Both Cyrillic font candidates are installed only inside Task 13**; the one the owner does not pick is removed in the same task, so
   no commit carries both.
5. **The HTML text comparison of criterion 7** is a script in the verifier's scratch folder, not in the repository; Task 9 gives its
   code.
6. **Strict config.** An unknown key, a bad locale code or a bad set is an error naming the file (exit 2), never ignored.
7. **The lock file order.** `version` comes first; every other key is sorted at every level. An entry holds `from` and `fromBlob` (the `sha256` and git `blob` of the English),
   `target` and `targetBlob` (the same of the translation), `by`, `reviewed`, `date`, and `confirmed` after a `confirm`.
8. **Token-filled expected lock.** `expected/lock.json` holds `<sha256:rel>`, `<sha256:rel#/pointer>` and `<blob:rel>` tokens;
   `resolveTokens` in `cli.test.mjs` replaces them with the hashes of the copied fixture files, so the expected file does not
   change when a fixture page changes by one byte.
9. **The `xx` pseudo-locale.** Unit tests use a second target `xx` beside `pl`, so no test holds invented text in a real language.
10. **Temporary git repositories use only `git add`.** `gitInit` adds files to the index with no commit, so no test needs a git
   identity; `git cat-file blob` reads the added blobs.
11. **`confirm` updates the date.** `confirm` writes the new `from` and `fromBlob`, `confirmed: <reason>` and today's date (or
   `--date`), and leaves `target`, `targetBlob`, `by` and `reviewed` as they were.
12. **Error messages and exit codes.** Exit 1 messages start with `i18n <command>: `; exit 2 is for a usage error or a config the kit
   cannot read, with the message on stderr.
13. **Context glossary.** The `context` bundle lists only the glossary entries the unit's prose holds: kept terms found as check 9
   finds them, and terms with a translation for the locale whose English occurs case-insensitive (`glossaryFor`).
14. **Memory pairs are collapsed.** A pair holds the block text with runs of whitespace collapsed to one space; markdown markers
   stay in the text. `collapse` does not use `trim()`, so no-break spaces survive.
15. **`remember` takes only `ok` units.** A unit whose state is exactly `['ok']` gives pairs; `stale`, `edited`, `unlocked` and
    `missing` units are skipped (not counted in the output).
16. **Catalog pairs need a letter.** A catalog leaf with no letter (a date pattern, a number) gives no memory pair.
17. **The date pattern is a fixture-only unit.** `copy:/date/pattern` exists only in the fixture, to test the no-letter rule.
18. **The e2e test runs `remember --locale pl`.** The fixture has no `de` translation, so `remember` for all targets would add
    nothing more.
19. **`unitPairs` gives `[]` for documents it cannot pair.** An unreadable document, or one whose structure differs from the
    English, gives no pairs.
20. **Paths in the context bundle are relative to the cwd**, so the skill can open them directly.
21. **`englishThen` is present only when the unit is stale.**
22. **The shared kb holds only the spec's terms.** `kb/glossary.json` holds the spec's example (`sign-in`); lessons for `de`, `fr`,
    `es`, `uk` are left to Task 12, and the style guides are written in English, so this part invents no text in those languages.
23. **The skill's `<config>` placeholder.** `skill.md` writes every command with `--config <config>`; the skill test fills in
    `<config>`, `<unit>`, `<locale>` and `<reason>` and parses each command with `parseArgs`.
24. **`loadGlossaries` is in Task 4**, not Task 5, because check 9 and the term warnings need the glossary before the
    knowledge base exists.
25. **The trim of `start-copy.mjs` and the removal of `otherLanguagePath` are in Task 9, not Task 8.** Hero, StartBento and Footer
   still use them until Task 9 rewrites them, and Task 8 must end with a green build.
26. **The `'pl'` guard scans code files only** (`.mjs`, `.js`, `.ts`, `.astro`, `.css` under `site/src` and `site/scripts`), with the
   spec's exceptions (`src/lib/locales.mjs`, `src/copy/`, `src/content/`, test files). Generated `src/data/versions.json` and the JSON
   summaries hold text, not code.
27. **`versions.note` gets its English in Task 8**, from Appendix A, so the Polish is locked against an existing English in Task 10
   (spec, Pages: "its English is written first").
28. **The Polish adoption stops on any check problem** (Task 10 Step 6): the spec allows bringing a Polish page to the English
   structure "with no change of meaning", and the owner sees that diff, so the orchestrator makes that edit with the owner, not the
   implementer.
29. **`bindingNote(code, slug, copy)` takes the catalog as an optional third argument and returns `englishLang`.** The catalog is read
   only when the note is shown, so Task 11's tests run before the new catalogs exist, and the English link carries `hreflang="en"`.
30. **The project glossary's `company` term names German only** (`Unternehmen`, the spec's example). No other translation of it exists
   yet; the first run proposes the others.
31. **The Cyrillic font uses Fontsource's per-subset files** (`cyrillic-{400,500,700}.css`), which carry no `unicode-range`; the font
   stack order (`'Space Grotesk', FONT, system-ui`) keeps Latin on Space Grotesk. The `cyrillic-ext` subset is left out: the Ukrainian
   alphabet is in the basic Cyrillic block.
32. **Task 11's red state is proven by a classifier** that counts the kit's problems by their first word and their locales
   (`missing` 99, `binding` 3, `stale` 2, `code` 1, nothing else), so Task 12 starts from a known state and an unexpected cause stops
   the run.
33. **The criterion 7 baseline is the parent of the Task 8 commit, compared with the Task 10 commit** (the last before the new locales),
   both found by their commit subjects; Task 9 runs the same comparison against its own build as an early check.
34. **`site/CREDITS.md` gets the Cyrillic font's credit**, copied from the package's `LICENSE` copyright line, as for the two fonts
    already listed.
35. **The footer's licence line** reads "Clients, samples, docs and the translation kit: MIT." (owner, 2026-11-28), in Task 11.
36. **Term warnings stay out of the build log.** The shared glossary's `sign-in` -> `logowanie` warns on Polish text that inflects it
   (`logowania`); the spec keeps such warnings for the reviewer ("status and the skill show them"), so the prebuild prints only
   their count and Task 11's classifier accepts `term` warnings in any number.

## Open questions for the owner

1. **The Cyrillic font, Manrope or Onest** (Task 13; spec open question 1), from the two screenshots.
