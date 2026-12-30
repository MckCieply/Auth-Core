# Security watch

Dependabot cannot warn about the .NET side of Auth-Core. GitHub's dependency graph shows the NuGet packages without versions (central package management), and the .NET runtime inside the Docker image is not a NuGet package. So the workflow [`.github/workflows/security-watch.yml`](../../.github/workflows/security-watch.yml) checks it (issue #41). npm and pip stay with Dependabot.

## What is checked

Every 2 hours, on GitHub-hosted runners, for `main` and for the latest release tag:

- **NuGet packages**, direct and transitive. `scripts/security-watch.py nuget` restores the solution and runs `dotnet list package --vulnerable --include-transitive`. It names the project, package, version, severity and advisory.
- **The .NET runtime of the image.** `scripts/security-watch.py runtime` reads the base image pinned by digest in `src/Auth.Server/Dockerfile`, finds its runtime version, and compares it with Microsoft's release metadata. Any newer release that fixes a security issue is a finding. A newer release without a security fix is only a note.

For the latest release only, a third job scans the published image `ghcr.io/mckcieply/auth-core:<version>` with Trivy (HIGH and CRITICAL, only issues that have a fix).

## The alarm

The alarm is a GitHub issue with the label `security-watch`, written in Polish for the owner, with a mention; it is not assigned, because the assignment can send a second mail. The job `alarm` runs `scripts/security-alarm.py` on the results of the checks. A new finding sends one mail, then there is silence while it stays. The fix is the second and last mail: its pull request, which closes the issue when the owner merges it. All new findings of one run go into one issue. For each component it has a short description, the severity, the state of the fix (being prepared, waiting in a pull request, failed, only a release is missing, none yet, or not checked because the advisory could not be read) and a link to the details. The description is one of a few ready sentences on what an attacker can do, chosen by the impact and the type in the GitHub advisory, so it does not tell how the attack works; without that data the mail says that there is no description. Where the finding was seen is in the run and in the hidden state. The word `security-watch` stays in the text of every issue, comment and pull request, because mail filters look for it. When a fix appears for a finding that had none, the issue gets one comment. The check does not judge whether the server can be attacked.

Findings are matched by id, so the same CVE seen by two checks does not alarm twice. Each CVE of a .NET release counts on its own, so one CVE that is already known does not silence the others. Only issues with the label that `github-actions[bot]` wrote are read; the state is in a hidden comment of the issue body, so do not edit it.

- **Resolve.** When a run in which every check gave a result finds none of the ids of an issue any more, the workflow closes it and writes the reason at the top of the issue: fixed, or, when the findings were seen only in the image, fixed or accepted for a time. This is for an issue that no merge closed, such as a fix made by hand. GitHub sends a mail about such a closing and this cannot be turned off; there is no comment, which would be a second mail, and the title stays, so that the mail is in the thread of the alarm. If the same id comes back later, it alarms again.
- **Mute.** Closing the issue by hand while the finding is still there mutes its ids: no new mail for them. When they are gone, the issue is marked resolved without a mail.
- **A red run** means only that a check, the `alarm` job or the automatic fix itself broke (a tool or the network, exit status 2). A fix that does not pass its tests is not a red run: the comment on the issue says so. Such a run can still open an issue for what the other checks found, but it resolves nothing. A network error clears itself on the next run.

To clear an alarm, fix it: move the package or the base image digest to the patched version, then release. Waiting does not clear a real finding.

## The automatic fix

When a vulnerability on `main` has a patched version, the workflow prepares the version change, tests it and opens a pull request. The owner merges it and releases; the automation does neither. It runs after the `alarm` job, and `scripts/security-fix.py` does the work. It only acts on findings of an open, unresolved issue: closing an issue by hand also stops its fixes.

**What it changes.** Only `Directory.Packages.props`, the two Dockerfiles and `docs/design.md`.

- A NuGet package moves to the highest first patched version of its advisories. A transitive package gets a new pinned line. `Microsoft.*` and `System.*` packages that had the same version move with it, when that version exists on nuget.org, because one that stays behind breaks the restore (NU1109). No version is ever lowered. A package with an advisory that has no patched version, or one that could not be read, is left alone.
- A .NET runtime finding moves the `sdk` and `aspnet` digests to what the same tags point to now, if that image runs a patched runtime.
- An operating system finding of the published image is first looked up in the base image that `main` pins (same Trivy image and flags). If it is not there, `main` is already fixed. If it is, and it is gone in the image that the tag points to now, the digests move. Otherwise there is no fix yet.
- A library finding of the image scan is not planned: the NuGet and runtime checks cover `main`.

**What it checks**, before anything is published: restore and build with warnings as errors, the whole test suite (run again once if it fails), the NuGet and runtime checks (the planned ids must be gone), the build of the server image, `check-pins.py` and `check-docs.py`. The job that does this (`fix-test`) has no write access and no secrets, because new library code runs in it. Nothing it produces is used later: the job `fix-pr` applies the same plan again itself, and builds and runs nothing.

**Three outcomes.**

1. A pull request from the branch `security-watch/<key>`. It is the only mail; the issue gets no comment.
2. The tests pass but GitHub does not let Actions create pull requests: the branch is pushed, and a comment on the issue gives the link that opens the pull request. To get pull requests, turn on Settings > Actions > General > "Allow GitHub Actions to create and approve pull requests".
3. The fix does not pass: no branch and no pull request, one comment on the issue with the stage that failed. Make the fix by hand. When a tool or the network broke instead, the same plan is tried up to three times and the comment comes after the third.

**Merge is not a release.** The pull request has a closing keyword, so the merge closes the issue. The owner did it, so GitHub sends the owner no mail about it, unless "Include your own updates" is on in the notification settings. The published version still has the vulnerability until the release, and nothing reminds of it: the closed issue counts as muted until a run no longer finds its ids. An issue that also has findings which the pull request does not fix gets no keyword and stays open, and so does every issue when the base is not `main`.

**One attempt per plan.** The key of a plan is made from the base branch, the packages and the images; its result is kept in the hidden state of the issue, under `fix`. A plan with a result is not tried again; a different set of versions or digests is a new plan. No new plan is made while an open pull request or a pushed branch of an earlier one covers all of its ids. To try again by hand, remove the label `security-watch` from the issue (and close it), and delete the branch `security-watch/<key>` if there is one: the next run opens a new issue and plans again.

**By hand** with `-f ref=<branch> -f alarm=true`, the fix is made for that branch (a pull request against it). A tag or a commit gets no fix.

## Accepting a finding for a limited time

When a finding has no fix yet (for example the base image is not rebuilt), there is nothing to do but to know about it. One issue says so once, and closing it mutes it for good. To accept a finding for a limited time instead, add it to [`.trivyignore.yaml`](../../.trivyignore.yaml) with a `statement` that says why it is safe and an `expired_at` date, one week ahead at most. The image scan reads that file. An accepted finding that only the image scan sees counts as gone, so its issue is closed and says that it is fixed or accepted for a time. On the `expired_at` date the entry stops working, a new issue is opened, and the finding must be fixed or accepted again on purpose. This covers the Trivy scan only; the NuGet and runtime checks have no such file.

## Run it by hand

```
gh workflow run security-watch.yml                                  # everything, like the scheduled run
gh workflow run security-watch.yml -f ref=v0.6.0                    # that ref only; a finding makes the run red, no issue is touched
gh workflow run security-watch.yml -f ref=v0.6.0 -f alarm=true      # that ref only; opens an issue for new findings, closes none
```

With `ref` set, only that tag, branch or commit is checked, and the image scan is skipped. The scripts also run locally: `python scripts/security-watch.py nuget .` and `python scripts/security-watch.py runtime .` (the second needs Docker). `security-alarm.py <directory with the --json files> --dry-run` prints what it would do and writes nothing; the variables it reads are in its docstring.

## When it stops

GitHub turns off scheduled workflows in a public repository after 60 days without repository activity. Then the alarm is silent. Re-enable the workflow in the Actions tab.
