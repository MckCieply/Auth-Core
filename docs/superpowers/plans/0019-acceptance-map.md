# Acceptance map - plan 0019

Every acceptance criterion of [spec 0019](../specs/0019-site-languages-and-translation-kit.md) ("Done when") and the test(s) that
guard it, with the task of [the plan](0019-site-languages-and-translation-kit.md) that writes them. The kit's tests are in
`tools/i18n/test/`; the site's in `site/scripts/prebuild.test.mjs`; both run in `npm run build` through `prebuild`. A criterion with
no automated test names its manual check and why. "Teeth" means the implementer breaks the guarded line, sees the test fail and
restores it.

| # | Criterion | Guarding test(s) |
| --- | --- | --- |
| 1 | `node --test tools/i18n/test/*.test.mjs` passes; one named test per check 1 to 10 plus `edited` and `orphan` | `node --test tools/i18n/test/*.test.mjs` ends `ℹ tests 60`, `ℹ fail 0` [Task 7]; `check 1: completeness and freshness` [Task 4]; `check 2: front matter`, `check 3: imports`, `check 4: structure`, `check 5: code`, `check 6: links`, `check 7: footnotes`, `check 8: numbers`, `check 9: kept terms`, `check 10: catalogs` [Task 3]; `edited: a hand edit after the lock is a warning, never an error` [Task 4]; `orphan: a lock entry for a unit that no longer exists` [Task 4] |
| 2 | the e2e test runs the six commands on `test/fixture/` against expected files | `e2e: status, check, context, lock, confirm and remember on the fixture match the expected files` [Task 6] |
| 3 | `lock` refuses a unit with a check error, lock file byte-identical | `lock: refuses a unit with a check error and leaves the lock file byte-identical` [Task 4]; the `lock-refused.txt` step of `e2e: status, check, context, lock, confirm and remember on the fixture match the expected files` [Task 6] |
| 4 | a hand edit shows as `edited` in `status`, never an error in `check` | `edited: a hand edit after the lock is a warning, never an error` [Task 4]; `status: a hand edit shows as edited, a stale unit says whether git can read the old English` [Task 4]; the `status-2.txt` and `check-2.txt` steps of the e2e test [Task 6] |
| 5 | no import outside `tools/i18n/`, no `package.json` dependency | `standalone: no file under tools/i18n imports anything outside it, and no package.json has dependencies` [Task 6] |
| 6 | Clean clone builds on Windows and in Linux, six locales | [Task 15] Steps 1 and 2 (verifier); every build step of Tasks 8-13 |
| 7 | English and Polish render as before the catalogs | [Task 9] Step 12 and [Task 15] Step 3: `compare-builds.mjs` (not committed), exactly the two 404 `lang` differences; 48 side-by-side screenshots |
| 8 | Seven breaks fail the build with their cause | [Task 15] Step 4 (verifier, seven breaks); [Task 10] Step 12 teeth (stale `fit.mdx`) |
| 9 | `confirm` after a punctuation edit, no translation touched | [Task 15] Step 5 (verifier) |
| 10 | Every page in six paths, `html lang`, five footer links without JavaScript | [Task 8] `language links: from each Start page, the other five Start pages`, `language links: from each inner page, the same page in the other five`, `language links: each link carries the label and lang of its locale; the site list gives every other locale`; [Task 15] Step 6 (`read-dist.mjs`, `curl`) |
| 11 | Binding note in `de`, `fr`, `es`, `uk` on License and Pricing only | [Task 11] `binding note: License and Pricing in the binding locales, with both links`, `binding note: none in English and Polish, and none on other pages`; [Task 12] `binding note: the real catalogs of the binding locales`; [Task 15] Step 6 |
| 12 | Cyrillic in the chosen font, Latin in Space Grotesk | [Task 13] Step 11 and [Task 15] Step 7 (canvas widths and `document.fonts.check`) |
| 13 | No other host, no cookie | [Task 15] Step 8 (dist scan, `set-cookie`, network log) |
| 14 | `axe` clean on Start, Pricing, Comparison of four locales, both themes | [Task 15] Step 11 (24 runs, after the owner's yes; touch targets) |
| 15 | First `/translate` run green, owner's yes | [Task 12] Steps 2-4 and 8 (`i18n check: ok`, the lock count); [Task 15] Step 12.1 |
| 16 (kb half) | `tools/i18n/kb/` holds no memory folder and no sentence of the site | `kb: the shared knowledge base holds no memory folder` [Task 5]; `kb: the shared knowledge base holds only the files of the kit` [Task 5] (also checks that no 4-word piece of the fixture's site pages appears in the kb). The site half (memory files filled by `remember`) belongs to Task 12 and the verifier. |
| 16 | (site half) `site/i18n/memory/*.jsonl` filled | [Task 10] Step 10 (pl memory check); [Task 12] Step 5; [Task 15] Step 12.2 |
| 17 | `CLAUDE.md`, `releases.md`, `LICENSE`, `README.md` per Documents | [Task 14] Step 5 (`check-docs.py` twice, `grep -c "tools/i18n/"`); [Task 15] Step 10.1 |
| 18 | `formatDate` in six locales; footnote labels and sidebar from the catalogs | [Task 8] `dates: the pattern and the month names come from the catalog of the locale`, `footnote labels: the heading and the back label are the catalog's for each locale`, `footnote labels: the locale comes from the folder of the page, with either slash`; [Task 9] `sidebar: the five labels are the catalog's for each locale`; [Task 12] `dates: one date in each of the six locales`, `copy: a catalog and a summary file for every locale of the list` |
| 19 | 404: six `notFound` lines with `lang`, no language links | [Task 15] Step 6 (`read-dist.mjs`: `404 lines: 6`, no `hreflang` in its footer) |
| 20 | `hreflang` alternates for six locales; sitemap of all six | [Task 12] Step 8 (`sitemap: 36 loc`, Pagefind languages); [Task 15] Step 6 (7 alternates per page, 36 `<loc>`) |
| 21 | No `'pl'` literal outside the allowed files | [Task 9] `locales: no pl string literal in site/src or site/scripts outside the allowed files` (teeth: Step 13) |

## Review Focus tests

| # | Input or failure mode | Test |
| --- | --- | --- |
| 1 | CRLF working copy, byte-order mark: same `sha256` and `blob`; blob equals `git hash-object` | `hashes: CRLF, CR and a byte-order mark give the hashes of the LF text`, `hashes: known vectors of sha256 and the git blob`, `hashes: the blob equals git hash-object of a CRLF and an LF working file`, `hashes: the blob of a kit file equals git hash-object in this checkout` [Task 1] |
| 2 | kept term with an ending, inside a longer word, another case; `JWKS` alone | `kept terms: an ending passes, inside a longer word or another case fails, JWKS alone needs no JWT` [Task 3] |
| 3 | internal links with an anchor, the Start page, a file, an empty title | `links: an anchor, the Start page, a file and an empty title` [Task 3] |
| 4 | The language links of the Start page (`''`, `index`, `pl`, `de/index`, ...) | [Task 8] `language links: from each Start page, the other five Start pages`, `language links: from each inner page, the same page in the other five`, `paths: pagePath and withBase add the base path; slugOf and langOf read the locale folder` (teeth: Step 11.1 and 11.2) |
| 5 | The config's `targets` drifting from `locales.mjs` | [Task 10] `i18n config: the targets are the locales of the list without the source, in order` (teeth: Step 12.2) |
