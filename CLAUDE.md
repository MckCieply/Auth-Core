@AGENTS.md

# Auth-Core: instructions for Claude

## Release condition

Do not create a version tag until all six site summary files carry that version:

- `site/src/data/version-summaries.en.json`
- `site/src/data/version-summaries.pl.json`
- `site/src/data/version-summaries.de.json`
- `site/src/data/version-summaries.fr.json`
- `site/src/data/version-summaries.es.json`
- `site/src/data/version-summaries.uk.json`

A server version from 0.7.0 on also needs `site/openapi/<version>.json`, a copy of `docs/api/openapi.json` made in the same commit as
the changelog heading `## <version>`. Without it the site's build fails on the next push to `main`, as with a missing summary.

The English is one to two sentences per version, written by hand. The other five are translated from the English with
`/translate` (the procedure is `tools/i18n/skill.md`); the owner approves the Polish. Without them the site's build fails on the
next push to `main`. The full order of a release is in [`docs/operations/releases.md`](docs/operations/releases.md),
"Before the tag".
