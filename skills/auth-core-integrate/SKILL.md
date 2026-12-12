---
name: auth-core-integrate
description: >-
  Connects a product's backend and frontend to Auth-Core: token checks and permissions in FastAPI, sign-in, the session and
  the mail-link screens in Angular, several companies, API keys for programs, and a smoke test against the development
  stack. Use when the user wants to add sign-in to the app, protect endpoints, show a company picker, accept API keys, or
  connect another stack to Auth-Core.
license: MIT
compatibility: Auth-Core server 0.7.0. The official paths are FastAPI and Angular; other stacks are best effort.
metadata:
  auth-core-version: "0.7.0"
---

# Auth-Core integration

This skill connects the product's backend and frontend to Auth-Core, from the guides and samples at the skill's tag. Run
`auth-core-setup` first: it writes the manifest this skill reads.

## Before you start

1. This skill's version is its `metadata.auth-core-version`: 0.7.0.
2. Find the project's server version, in this order; stop at the first that gives one:
   - `server_version` in `.auth-core/kit.json`;
   - `AUTH_CORE_VERSION` in a file of the project named `auth-core*.env.example` (never read `.env`: it holds secrets);
   - the tag of an `image: ghcr.io/mckcieply/auth-core:<tag>` line in a compose file of the project. A tag written with
     `${AUTH_CORE_VERSION:-<v>}` means `<v>`, the default after `:-`; without a default it means `AUTH_CORE_VERSION` of the
     second source;
   - the version the developer stated in the request;
   - else ask the developer which version they run; this skill's version is the default.
3. Compare them. Drop a leading `v` from each. A version is three numbers, `MAJOR.MINOR.PATCH`, with an optional suffix after a
   hyphen (`0.7.0-rc.1`).
   - The same text: go on.
   - Two different versions: say in one sentence which two differ, give the install command of the server's version
     (`npx skills add https://github.com/MckCieply/Auth-Core/tree/v<server version>/skills`), and ask whether to go on anyway.
   - A server older than 0.7.0 (the three numbers compared one by one, the suffix ignored): say that it has no skills of its
     own version and that the manifest check cannot run against it, and ask whether to go on.
   - Text that is not a version (`latest`, `main`, a digest, a local tag, an unresolved `${...}`): say that you cannot
     compare it and ask whether to go on.
   - Default when no one answers: do not go on; stop, and say which kit to install and how (for the cases above that ask whether to go on).

## Steps

When the developer said not to ask questions, or to work on their own, ask nothing. Take each answer from the request, then the
files the developer named, then the project's own code and docs (README, `docs/`, the existing routes and models), then the
default the question names ("Default when no one answers: ..."). Never stop to ask. End the final message with "Chosen without
asking:", one line per default you took, each with where to change it (the manifest key, the file, or the skill to run again). A
question with no default named takes the choice that changes the least and turns nothing on; list it the same way.

1. **Read the manifest** (the paths in `manifests` of `.auth-core/kit.json`, else `auth.yaml`). Note: self-service sign-up
   (company or private), `org_creation`, `providers`, `api_keys`, `mcp`. Without a manifest, run `auth-core-setup` first.
2. **Find the stack.** FastAPI: `fastapi` in `pyproject.toml` or a `requirements*.txt`. Angular: an `angular.json`. Anything
   else: read [other stacks](references/other-stacks.md) and, before you change a file, say: "This is an untested path:
   Auth-Core has no sample for <stack>, so I am working from the API description and the FastAPI and Angular samples. Review what
   I write and test it before you rely on it." (with the stack's name for `<stack>`).
   Default when no one answers: a project with no code yet and a free choice of stack gets FastAPI and Angular, the official paths.
3. **Backend**, for FastAPI: follow [FastAPI](references/fastapi.md). With an Angular frontend, do the copy of step 4 before
   you write the backend's tests: a failing test setup can use up the session.
4. **Frontend**, for Angular: follow [Angular](references/angular.md).
5. **Several companies**, always (any account may be invited into a second company): follow
   [several companies](references/companies.md).
6. **API keys**, only when the manifest says `api_keys: enabled: true`: follow [API keys](references/api-keys.md). Ask which
   routes are program routes; no other route takes a key. When you add `allow_keys=True` to a route, say in your final
   message, copied exactly:
   "A key's permissions are chosen when the key is made, and a key never holds a built-in permission."
   Write the keys screen whenever the manifest turns keys on, even when no route takes a key yet: a company's admin makes keys
   there. Default when no one answers: none; the keys screen is still written.
7. **AI agents**, only when the manifest says `mcp: enabled: true`: follow [AI agents (MCP)](references/mcp.md). Ask which
   tools the MCP server offers and which permission each needs; the product's `/api` routes keep refusing agent tokens. Default when no one answers: one read-only tool for each `:read` permission; the MCP address, when none is given, is `https://app.example.com/mcp` in the environment template.
8. **Errors**: follow [errors and documentation](references/errors-and-docs.md). When you meet an Auth-Core error while you
   work, read its section before you change code.
9. **The smoke test**: write it from [the smoke test](references/smoke-test.md).
10. **Test against the development stack**: follow [the development stack](references/dev-stack.md). Ask before you start
   containers. Default when no one answers: no; the smoke test stays skipped, and the final message says how to run it.
11. **End**: first run the product's tests (`python -m pytest -q` for FastAPI, the stack's own test command for another) and fix what fails; a test the product already had may
    now get `401` and needs a signed token. Then end with the list of the files you wrote or changed, one line each, the commands
    that run the product's tests and the smoke test, and the backend's stack in words (for example "FastAPI on Python", "Express on
    Node.js"). When step 6 added `allow_keys=True`, the final message also holds, copied exactly:
    "A key's permissions are chosen when the key is made, and a key never holds a built-in permission."

## Never

- Put the access token anywhere but memory: never in `localStorage`, `sessionStorage`, a cookie of the app or a URL.
- Add the token to a request for another origin.
- Turn on CORS with credentials for `/auth`.
- Write a secret value into any file git tracks.
- Take a company id from anywhere but the token's `org_id`.
- Let a key reach a route the developer did not name.
- Let an agent's token reach `/api`, or forward it to another service.
- Change files of an Auth-Core clone.
