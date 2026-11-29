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
6. Create `.claude/skills/translate/SKILL.md` with a front matter (`name: translate`, a `description`) and one line that tells
   the agent to read `tools/i18n/skill.md` and follow it exactly. Without this pointer `/translate` does not exist in the project.

## Commands

```
node tools/i18n/cli.mjs <command> --config <path> [options]
  status [--json]
  check [--json] [--unit <unit>] [--locale <locale>] [--no-lock]
  context <unit> <locale>
  lock <unit or --all> <locale or --all> [--by machine|human] [--reviewed agent|owner|human|none] [--date YYYY-MM-DD] [--prune]
  confirm <unit> --reason "<text>" [--locales a,b] [--date YYYY-MM-DD]
  remember [--locale <locale>]
an option value cannot start with "--".
```

- `status`: every unit in every target locale: `ok`, `missing`, `unlocked`, `stale` (the English changed), `edited` (the
  translation changed by hand after its lock), plus `orphan` lock entries.
- `check`: the ten checks; errors exit 1, warnings (`edited`, a preferred glossary term not used in the translation) do not. `--no-lock` leaves out
  what depends on the lock (for a translator who has not locked yet).
- `context`: one unit in one locale as JSON: the texts, the old English of a stale unit, the rules, the glossary entries,
  the style guides, the lessons and the translation memory matches.
- `lock`: records the hashes of the English and the translation. It refuses, and writes nothing, when the check reports an
  error for a unit it would lock. `--by` (default `machine`) and `--reviewed` (default `agent`; `none` means nobody
  reviewed it) are recorded in the entry, and `--date` (default today in UTC) is its date. `--prune` also removes lock
  entries whose unit or locale no longer exists.
- `confirm`: after an English edit that changes no meaning (a typo, punctuation), marks the translations as made from the
  new English without touching them. The entry keeps its `by` and `reviewed`; `confirm` has no `--by` or `--reviewed`.
  `--date` (default today in UTC) is the new date, and `--reason` is stored as `confirmed`.
- `remember`: adds the pairs of every `ok` unit to the project's translation memory.

A unit is `<set>:<file>` for a document (`pages:pricing.mdx`) and `<set>:<JSON Pointer>` for a catalog string
(`copy:/fitButton`). Exit codes: 0 done, 1 an error or a refusal, 2 a usage error or a config that cannot be read.

## Formats

- **Config** (JSON): `project`, `root` (relative to the config's folder; every other path is relative to it), `source`,
  `targets`, `lock`, `sets`; optional `kb`, `glossary`, `lessons`, `style`, `memory`, `memoryFrom`, `ownerLocales`, `models`.
  A set is a `document` set (`source` folder, `target` with `{locale}`, `include`, `exclude`, `frontMatter` keys and
  component `props` to translate, `linkBase`) or a `catalog` set (`source` and `target` JSON files, `maxLength`). Unknown
  keys are an error. Limit of the link check: an internal page link's `#fragment` must stay as in the English, so a translated
  heading's anchor cannot be reached by a translated fragment; link to the page without a fragment, or keep the English
  heading id.
- **Lock** (JSON, written by `lock` and `confirm`): `version`, then `units`, every key sorted; per unit and locale `from`
  and `target` (SHA-256 of the LF text), `fromBlob` and `targetBlob` (git blob ids, so git can give the old text back),
  `by`, `reviewed`, `date`, and `confirmed` after a `confirm`.
- **Glossary** (JSON): `keep` (terms that stay as written, a letter-only ending allowed) and `terms` (`en`, optional `why`,
  one key per locale). The shared glossary in `kb/glossary.json` comes first; a project term with the same `en` replaces it.
- **Lessons** (Markdown): one `## <locale>` section per locale, one line per lesson:
  `- YYYY-MM-DD (<project>): <the rule>. Why: <the finding it came from>.`
- **Translation memory** (JSON Lines, `<memory>/<locale>.jsonl`, project only): one approved pair per line, `en`, `text`,
  `by`, `reviewed`, `project`, `date`, sorted by `en`. A human pair is never replaced by a machine one.

`kb/` is the shared layer: what is true of a language, never a project's text. It holds `kb/glossary.json`,
`kb/lessons.md` and `kb/style/<locale>.md`, and the config's `kb` key names the folder (for the Auth-Core site, the kit's own
`kb/`; a project may leave `kb` out). A project's glossary, lessons, style guides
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
