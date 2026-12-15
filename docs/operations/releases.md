# Publishing a release on GitHub

A tag alone shows nothing on the repository page. The GitHub Release is what people see in the sidebar, and it is what "Watch, Releases" mails them. So every version that gets a tag also gets a release, written from its section of [`CHANGELOG.md`](../../CHANGELOG.md).

Do it after the annotated tag is pushed, and for the service after the image is pushed to GHCR. The section of the changelog must exist before the tag is made: `scripts/release-notes.py` exits 1 when it finds none.

## Before the tag

Every version needs its summary in the six languages of the site, or the site's build fails:

1. Write the English summary, one to two sentences, in `site/src/data/version-summaries.en.json`.
2. Run `/translate` in a Claude Code session (the procedure is `tools/i18n/skill.md`). It translates the summary into the other five
   files, `site/src/data/version-summaries.pl.json`, `site/src/data/version-summaries.de.json`,
   `site/src/data/version-summaries.fr.json`, `site/src/data/version-summaries.es.json` and
   `site/src/data/version-summaries.uk.json`, checks them and locks them.
3. Approve the Polish summary: the skill shows its diff and waits for the owner's yes.
4. In `site/`, run `npm run i18n -- check` and `npm run build`. The check exits 0 when nothing is wrong; it may still list
   warnings (for example a glossary term used in an inflected form) and then prints `i18n check: <n> problems`. An error makes it
   exit 1.

## The service

```bash
python scripts/release-notes.py v0.5.0 > /tmp/notes.md
gh release create v0.5.0 --verify-tag --title "$(python scripts/release-notes.py --title v0.5.0)" --notes-file /tmp/notes.md --latest
```

The script prints the body of the section: the heading is left out (the title carries it), lines that the changelog wraps are joined (GitHub shows a single line break as a break), relative links become links to the tag on GitHub, and the last line points to the whole changelog.

Then push `main` with the tag (`git push origin main v0.5.0`); the site rebuilds on the push and the Versions page shows the version.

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

## After the release

The [security watch](security-watch.md) scans the image of the latest release every 2 hours, so a new advisory against it mails the owner.
