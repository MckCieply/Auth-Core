---
name: auth-core-security-report
description: >-
  Reads a product built on Auth-Core and writes auth-core-security-report.md at its root: secrets in files git tracks,
  key files, unguarded endpoints, queries without the company filter, tokens in browser storage, CORS, API keys on the
  wrong routes, risky roles and production settings, each with its place, its severity and the fix. Use when the user
  asks for a security report, a security review or an audit of the Auth-Core integration, or asks what is unsafe.
license: MIT
compatibility: Auth-Core server 0.7.0. Needs git and Node 20 or newer for the secret scan.
metadata:
  auth-core-version: "0.7.0"
---

# Auth-Core security report

This skill reads the project and writes `auth-core-security-report.md` at its root. It changes no other file, apart from one
line of `.gitignore`, until the developer asks for a fix.

## Before you start

1. This skill's version is its `metadata.auth-core-version`: 0.7.0.
2. Find the project's server version, in this order; stop at the first that gives one:
   - `server_version` in `.auth-core/kit.json`;
   - `AUTH_CORE_VERSION` in a file of the project named `auth-core*.env.example` (never read `.env`: it holds secrets);
   - the tag of an `image: ghcr.io/mckcieply/auth-core:<tag>` line in a compose file of the project. A tag written with
     `${AUTH_CORE_VERSION:-<v>}` means `<v>`, the default after `:-`; without a default it means `AUTH_CORE_VERSION` of the
     second source;
   - the version the developer stated in the request;
   - else write "unknown" in the report's header and list check 16 under "Not checked".
3. Compare them. Drop a leading `v` from each. A version is three numbers, `MAJOR.MINOR.PATCH`, with an optional suffix after a
   hyphen (`0.7.0-rc.1`). The report needs no answer from the developer: a server older than 0.7.0 is finding 16 of
   [the checks](references/checks.md); a newer server, or text that is not a version (`latest`, `main`, a digest, a local tag,
   an unresolved `${...}`), goes in the report's header as it is, with one sentence that the checks are those of 0.7.0.

## Steps

When the developer said not to ask questions, or to work on their own, ask nothing. Take each answer from the request, then the
files the developer named, then the project's own code and docs (README, `docs/`, the existing routes and models), then the
default the question names ("Default when no one answers: ..."). Never stop to ask. End the final message with "Chosen without
asking:", one line per default you took, each with where to change it (the manifest key, the file, or the skill to run again). A
question with no default named takes the choice that changes the least and turns nothing on; list it the same way.

1. **Git.** Run `git status --porcelain=v2 --branch`. Its line `# branch.oid <hash>` gives the commit (write the first 12
   characters; `(initial)` means no commit yet). When git says the folder is not a git work tree: say that you add no
   `.gitignore` line and cannot run the secret scan, put checks 1, 2 and 14 under "Not checked" with that reason, and go on
   with the others. When git itself fails (an error such as an unsafe directory, not "not a git repository"): say that git
   failed, with the error's first line, never that the folder is not a repository; do the same for checks 1, 2 and 14.
2. **Keep the report out of git.** In a git work tree, read `.gitignore` at the root. When it has no line
   `/auth-core-security-report.md`, add that line at its end (create the file when there is none); when the line is there,
   add nothing. Say in one sentence: "I added /auth-core-security-report.md to .gitignore so that the report, which lists
   weak spots, is not committed by accident; remove that line when you decide to commit the report."
3. **The secret scan.** From the project's root run `node <this skill's folder>/scripts/scan-tracked.mjs`, the folder written
   relative to the root; in Claude Code that is `node .claude/skills/auth-core-security-report/scripts/scan-tracked.mjs`.
   Each line `<path>:<line>: <detector>` is a Critical finding (check 1). Exit 2: the findings it printed before the stop are
   still findings, keep them; put check 1 under "Not checked" for the rest, with the scanner's last two lines. A
   `skipped (too large, over 1 MiB)`, `skipped (unreadable)` or `skipped (link or submodule)` line: name the file under "Not
   checked". A line `run from the folder <f>`: say that only that folder was scanned and put the rest of the project under
   "Not checked". Files under a folder named `.git`
   or `node_modules` are never scanned: when the project has such a folder with tracked files, name the folder under
   "Not checked". A file with NUL bytes is scanned with the NULs removed; the `binary` count on the last line says how many. Do not open the reported line to quote it.
4. **Key files.** `git ls-files -co --exclude-standard -- "*.key" "*.pem" "*.p12" "*.pfx"`: each file listed is a Critical
   finding at line 1 (check 2), unless the scan already reported it as `private key`.
5. **The other checks**, in the order of [the checks](references/checks.md). Read only the files that
   `git ls-files -co --exclude-standard` lists; when unsure about one, `git check-ignore -q <path>` (exit 0 means ignored: do
   not open it). Endpoints the developer named as public, in the request or in a file they pointed to, are public; when they
   named none, only a health endpoint is, and the report says so.
6. **Write the report**, `auth-core-security-report.md` at the root, in the form below. One finding per place: a check that
   fails at three places gives three findings.
7. **End** with the report's path, the counts per severity, and the worst three findings, one line each. Offer to fix them;
   change no file before the developer says which.

## The report

```markdown
# Auth-Core security report

- Date: <yyyy-mm-dd>
- Commit: <12 characters, or "no commit", or "not a git work tree">
- Server version: <the version found, or "unknown">
- Skill version: 0.7.0

## Counts

| Critical | High | Medium | Low |
| --- | --- | --- | --- |
| <n> | <n> | <n> | <n> |

## Findings

### ACS-1: <title>

- Severity: <Critical|High|Medium|Low>
- Location: `<path>:<line>`
- Why it matters: <one or two sentences>
- Fix: <what to change>

## Checked and found nothing

- <check number and title>, one line each

## Not checked

- <check number and title>: <the reason>
```

Findings go worst first (Critical, High, Medium, Low), numbered from `ACS-1` in that order. Every check of
[the checks](references/checks.md) appears once: with its findings, under "Checked and found nothing", or under "Not checked".

## Never

- Write a secret value into the report or the chat: name the file, the line and the detector, nothing more.
- Open a file git ignores, `.env` included.
- Change a file before the developer asks, apart from the report and the one `.gitignore` line.
- Run the product, start containers or call a server.
