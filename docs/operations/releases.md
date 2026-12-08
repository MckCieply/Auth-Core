# Publishing a release on GitHub

A tag alone shows nothing on the repository page. The GitHub Release is what people see in the sidebar, and it is what "Watch, Releases" mails them. So every version that gets a tag also gets a release, written from its section of [`CHANGELOG.md`](../../CHANGELOG.md).

Do it after the annotated tag is pushed, and for the service after the image is pushed to GHCR. The section of the changelog must exist before the tag is made: `scripts/release-notes.py` exits 1 when it finds none.

## Before the tag

Every version needs its OpenAPI copy and its summary in the six languages of the site, or the site's build fails:

1. Run `scripts/openapi-snapshot.sh`; if it rewrote `docs/api/openapi.json`, commit it. Copy it to `site/openapi/<version>.json`
   (for example `cp docs/api/openapi.json site/openapi/0.7.0.json`) in the same commit that writes the changelog heading
   `## <version>`. `OpenApiSnapshotTests` fails until the copy equals the snapshot, and the site's prebuild fails for a server
   version from 0.7.0 on that has no copy.
2. Write the English summary, one to two sentences, in `site/src/data/version-summaries.en.json`.
3. Run `/translate` in a Claude Code session (the procedure is `tools/i18n/skill.md`). It translates the summary into the other five
   files, `site/src/data/version-summaries.pl.json`, `site/src/data/version-summaries.de.json`,
   `site/src/data/version-summaries.fr.json`, `site/src/data/version-summaries.es.json` and
   `site/src/data/version-summaries.uk.json`, checks them and locks them.
4. Approve the Polish summary: the skill shows its diff and waits for the owner's yes.
5. In `site/`, run `npm run i18n -- check` and `npm run build`. The check exits 0 when nothing is wrong; it may still list
   warnings (for example a glossary term used in an inflected form) and then prints `i18n check: <n> problems`. An error makes it
   exit 1.

The AI-agent kit (`skills/`) needs three more steps before the tag, in this order:

1. In the release commit, set `metadata.auth-core-version` in the four `skills/*/SKILL.md`, the `v<version>` of every
   `https://github.com/MckCieply/Auth-Core/blob/v...` and `.../tree/v...` address under `skills/`, and the `.../tree/v...` address
   of the install command in `README.md` ("With a coding agent") to the release's version (no change when they carry it already).
   `python scripts/check-skills.py` passes; it does not read the README's address, so check that one by eye.
2. `bash scripts/test-claude-hooks.sh` ends with `PASS the Claude Code hooks`. It drives a real Claude Code session in each form of
   the configuration and costs about 6 USD at most. The exec form of this test has passed; the shell form has not passed yet, so the default `both`
   run does not end in `PASS` until it does (see the acceptance map, rows 14 and 15).
3. `bash scripts/eval-skills.sh <version> --yes` ends with `PASS the skills eval`. A full run plans more than 20 USD, so it needs
   `--yes` and the owner's approval of the cost. Write its result into `docs/reviews/<date>-skills-eval-<version>.md`: the date,
   the Claude Code version, the model, and each task's result and cost.

## The service

```bash
python scripts/release-notes.py v0.5.0 > /tmp/notes.md
gh release create v0.5.0 --verify-tag --title "$(python scripts/release-notes.py --title v0.5.0)" --notes-file /tmp/notes.md --latest
```

The script prints the body of the section: the heading is left out (the title carries it), lines that the changelog wraps are joined (GitHub shows a single line break as a break), relative links become links to the tag on GitHub, and the last line points to the whole changelog.

Then push `main` with the tag (`git push origin main v0.5.0`); the site rebuilds on the push and the Versions page shows the version.

Then check that the kit installs from the tag. In an empty folder:

```bash
npx skills add https://github.com/MckCieply/Auth-Core/tree/v0.7.0/skills -a claude-code -y
```

It installs the four skills (`auth-core-setup`, `auth-core-integrate`, `auth-core-permissions`, `auth-core-security-report`), and
the skills-lock.json file it writes names the tag. Delete the folder afterwards.

## The Python package

```bash
python scripts/release-notes.py python-v0.1.2 > /tmp/notes.md
gh release create python-v0.1.2 --verify-tag --title "$(python scripts/release-notes.py --title python-v0.1.2)" --notes-file /tmp/notes.md --latest=false
```

`--latest=false` keeps the "Latest" mark of the repository on the service. The badge in the README filters tags that start with `v`, so the package does not move it either.

## Editing a release later

```bash
gh release edit v0.5.0 --notes-file /tmp/notes.md
```

Run the script again first if the changelog changed.
