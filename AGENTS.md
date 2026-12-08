# Auth-Core: instructions for coding agents

These instructions are for agents working in a clone of Auth-Core. To add Auth-Core to a product, install the skills of
`skills/` in that product instead (README.md, "With a coding agent").

## What the repository holds

- `src/`: the server (ASP.NET Core host, endpoints, OpenIddict, the operator CLI, the `validate-manifest` command) and its EF Core
  model and migrations.
- `tests/`: the .NET integration suite (Testcontainers) and its fake OpenID provider, the Node tests of the kit's hooks
  (`tests/skills-hooks/`) and the fixtures of the kit's eval (`tests/skills-eval/`).
- `clients/python/`: auth-core-fastapi, the package for FastAPI backends.
- `samples/`: the notes product, a FastAPI backend (`samples/notes-api/`) and its Angular frontend (`samples/notes-web/`).
- `deploy/`: the development and production compose files and the example manifest `deploy/auth.yaml`.
- `docs/`: the design brief, ADRs, integration guides, deployment, operations, security, specs, plans and reviews.
- `site/`: the project site (Astro Starlight), in six languages.
- `skills/`: the AI-agent kit, four Agent Skills for products built on Auth-Core, under the MIT License.
- `scripts/`: the development stack, the end-to-end checks and the repository's checks.
- `tools/i18n/`: the translation kit of the site.

## How to run things

- A running stack with seeded accounts: `scripts/dev-stack.sh up` (`accounts` prints them again, `down` stops the stack, `reset`
  wipes it; `docs/integration/dev-stack.md`).
- The .NET suite (Docker must run): `dotnet build -warnaserror`, then `dotnet test --project tests/Auth.IntegrationTests`.
- The Python package and the sample backend, after the installs of the README's "Develop it":
  `(cd clients/python && python -m pytest -q) && (cd samples/notes-api && python -m pytest -q)`.
- The Angular sample: `cd samples/notes-web && npx ng test --watch=false`.
- Before a merge: every check of "Before merging to `main`" in `docs/workflow.md`.

## Rules

- The repository is public. No personal data and no secret value in any file; tests build secret-shaped values at run time.
- Specs live in `docs/superpowers/specs/`, the plans built from them in `docs/superpowers/plans/`, the owner's decisions in
  `docs/decisions-log.md`. Existing contracts (endpoints, the manifest, settings, the token's claims) change only when a spec says so.
- A change to the API or the manifest updates `skills/` and `docs/api/openapi.json` in the same merge.
- Markdown outside `docs/superpowers/` names an image only with its digest (`scripts/check-pins.py`): write "Node 20", never an
  image tag of Node.

## The kit

`skills/` is what developers of products install with `npx skills add MckCieply/Auth-Core`. It is not for working on this
repository: do not install it here, and do not follow its instructions for this repository's own code.

## Releases

Follow `docs/operations/releases.md`. No version tag before the six site summary files carry the version; CLAUDE.md lists them.
