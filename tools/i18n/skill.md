# /translate: translate, review, lock and remember with the i18n kit

You are the orchestrator of a translation run. You start the translator and reviewer subagents, run the kit's commands, and
report to the owner. The kit is `tools/i18n/`; its commands print what they found and exit 1 on an error.

`<config>` below is the path of the project's config (in Auth-Core: `site/i18n/config.json`). Run every command from the
repository root. Models: the config's `models.translator` and `models.reviewer` when it names them, otherwise the session's
default subagent model.

Three ways in:

- `/translate`: steps 1 to 8 for every unit that is `missing`, `stale` or `edited`.
- `/translate learn`: only step 7, for the `edited` units (hand edits of locked translations). A unit that is also `stale` is not locked: record
  its lessons and tell the owner, in Polish, that it still needs `/translate`.
- `/translate --back <locale>`: a back-translation to Polish of the units of `<locale>` that this session changed, for the owner to
  read; it changes no file.

The skill commits nothing: the owner's usual commit rules apply. The report is your message to the owner, not a file in the
repository; what lasts is the lock, the lessons, the glossary and the memory.

## 1. Find the work

Run `node tools/i18n/cli.mjs status --json --config <config>`. Each row has a unit, a locale and its states. Group the rows with
`missing` or `stale` by locale: that is the translation work. Rows with `edited` go to step 7 first (a person's edit is never
overwritten). A row that is both `edited` and `stale` goes to step 7 for the lessons only, and then to the translation work of
its locale (step 2 on). When no row is `missing`, `stale` or `edited`, tell the owner, in Polish, that there is nothing to translate, and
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

A unit that is both `edited` and `stale` is not locked here: a lock rewrites `from` and would clear `stale` without translating
the English change. Record its lessons and glossary proposals only. The translator (step 2) then edits the person's text in
place and changes only what `englishThen` and `english` say has changed; the unit is checked, reviewed and locked like any
translated unit (step 5, `--by machine --reviewed agent`). In `/translate learn`, which stops after this step, tell the owner, in
Polish, that the unit still needs `/translate`.

An English edit that changes no meaning (a typo, punctuation) needs no translation: on the owner's word, run
`node tools/i18n/cli.mjs confirm <unit> --reason "<reason>" --config <config>` instead. `confirm` keeps each entry's `by` and
`reviewed`, refuses a unit whose English cannot be read, skips a locale that has no lock entry, and without `--locales`
confirms every target locale.

## 8. Remember

After the owner approves the run, add its pairs to the translation memory, for each locale of the run:
`node tools/i18n/cli.mjs remember --locale <locale> --config <config>`. It reads only `ok` units, so a unit that failed is not
remembered.
