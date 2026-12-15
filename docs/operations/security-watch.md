# Security watch

Dependabot cannot warn about the .NET side of Auth-Core. GitHub's dependency graph shows the NuGet packages without versions (central package management), and the .NET runtime inside the Docker image is not a NuGet package. So the workflow [`.github/workflows/security-watch.yml`](../../.github/workflows/security-watch.yml) checks it (issue #41). npm and pip stay with Dependabot.

## What is checked

Every 2 hours, on GitHub-hosted runners, for `main` and for the latest release tag:

- **NuGet packages**, direct and transitive. `scripts/security-watch.py nuget` restores the solution and runs `dotnet list package --vulnerable --include-transitive`. It names the project, package, version, severity and advisory.
- **The .NET runtime of the image.** `scripts/security-watch.py runtime` reads the base image pinned by digest in `src/Auth.Server/Dockerfile`, finds its runtime version, and compares it with Microsoft's release metadata. Any newer release that fixes a security issue is a finding. A newer release without a security fix is only a note.

For the latest release only, a third job scans the published image `ghcr.io/mckcieply/auth-core:<version>` with Trivy (HIGH and CRITICAL, only issues that have a fix).

## The alarm

A failed run is the alarm. GitHub mails the owner when a scheduled run fails. The summary of the run lists the findings. Exit status 1 of the script means a finding, 2 means the check itself broke (a tool or the network); both fail the run.

To clear an alarm, fix it: move the package or the base image digest to the patched version, then release. Waiting does not clear a real finding. A run broken by a network error (exit 2) clears itself on the next run.

## Accepting a finding for a limited time

When a finding has no fix yet (for example the base image is not rebuilt), the alarm would fire every 2 hours with nothing to do. Then add the finding to [`.trivyignore.yaml`](../../.trivyignore.yaml) with a `statement` that says why it is safe and an `expired_at` date, one week ahead at most. The image scan reads that file. On the `expired_at` date the entry stops working, the alarm returns by itself, and the finding must be fixed or accepted again on purpose. This covers the Trivy scan only; the NuGet and runtime checks have no such file.

## Run it by hand

```
gh workflow run security-watch.yml -f ref=v0.6.0
```

With `ref` set, only that tag, branch or commit is checked, and the image scan is skipped. The scripts also run locally: `python scripts/security-watch.py nuget .` and `python scripts/security-watch.py runtime .` (the second needs Docker).

## When it stops

GitHub turns off scheduled workflows in a public repository after 60 days without repository activity. Then the alarm is silent. Re-enable the workflow in the Actions tab.
