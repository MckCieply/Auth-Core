#!/usr/bin/env bash
# The Node tests of the AI-agent kit (tests/skills-hooks/) on Linux, in the official Node 20 image on Debian bookworm, pinned by
# digest (spec 0014, criterion 28). The hooks run on the machine of every developer, and the tests are usually run on Windows: this
# run shows a difference of paths, line endings or file modes before a merge to main.
#
# What it does, from anywhere in the repository (a worktree too):
#   1. copies the files git knows (tracked, and untracked but not ignored) into a scratch directory, as scripts/test-linux.sh does:
#      the container never sees the rest of the working tree and never writes it;
#   2. runs `node tests/skills-hooks/run.mjs` there, in the container, as the image's unprivileged user node, with the copy mounted
#      read-only and no network, with an init process (--init) that reaps the killed git the deadline tests wait for; extra
#      arguments go to run.mjs (for example: scripts/test-skills-linux.sh secret-guard);
#   3. removes the scratch directory on exit.
#
# Needs docker (Docker Desktop or Docker Engine), tar and git. Exit code: that of run.mjs (0 all passed).
set -euo pipefail
# Git Bash: the paths below go to the native git and are converted only when path conversion is on; the docker call turns it off itself.
unset MSYS_NO_PATHCONV MSYS2_ARG_CONV_EXCL

# node:20-bookworm, read with `docker buildx imagetools inspect node:20-bookworm` on 2026-12-08 (Node v20.20.2, git 2.39.5).
IMAGE="node:20-bookworm@sha256:8f693eaa7e0a8e71560c9a82b55fd54c2ae920a2ba5d2cde28bac7d1c01c9ba5"
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

# The docker of a Windows machine wants Windows paths for what it mounts.
host_path() { if command -v cygpath > /dev/null 2>&1; then cygpath -m "$1"; else printf '%s' "$1"; fi; }

scratch="$(mktemp -d)"
trap 'rm -rf "$scratch"' EXIT
mkdir -p "$scratch/src"
if ! git -C "$root" ls-files -z -c -o --exclude-standard | tar --null --ignore-failed-read -C "$root" -T - -cf - 2> "$scratch/tar.err" \
  | tar -C "$scratch/src" -xf - 2>> "$scratch/tar.err"; then
  cat "$scratch/tar.err" >&2
  echo "FAIL could not copy the files of the working tree" >&2
  exit 1
fi

echo "Linux run of the skills tests: $IMAGE"
code=0
MSYS_NO_PATHCONV=1 docker run --rm --init --network none --user node \
  -v "$(host_path "$scratch/src"):/src:ro" \
  -w /src \
  "$IMAGE" \
  node tests/skills-hooks/run.mjs "$@" || code=$?

if [[ "$code" -eq 0 ]]; then
  echo "PASS the skills tests on Linux"
else
  echo "FAIL the skills tests on Linux (exit $code)" >&2
fi
exit "$code"
