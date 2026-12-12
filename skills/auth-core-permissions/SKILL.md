---
name: auth-core-permissions
description: >-
  Changes who may do what in a product built on Auth-Core: adds or changes permissions and roles in the manifest
  (auth.yaml), guards a backend endpoint with a permission, adds the test that the endpoint refuses a token without it,
  and shows a frontend control only to people who hold it. Use when the user wants to add a role, add a permission,
  protect or guard an endpoint, change what a role may do, or let a role manage API keys.
license: MIT
compatibility: Auth-Core server 0.7.0. Guards and tests are written for FastAPI and Angular; other stacks are best effort.
metadata:
  auth-core-version: "0.7.0"
---

# Auth-Core permissions

This skill changes who may do what: the permissions and roles of the manifest, the guards of the backend's endpoints, the
tests of those guards, and the controls of the frontend. One request may ask for all of them, for example "add a role that
may approve invoices, and guard the approve endpoint".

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

Do the steps the request needs, in this order. "Add a role" needs steps 1 to 4; "guard this endpoint" needs steps 1 to 7
when the permission is new (step 4 only when step 2 changed a role's `default_roles`, which giving the permission to a role
does), and steps 5 to 7 when it is in the manifest already.

1. **Find the manifest**: the paths in `manifests` of `.auth-core/kit.json`; else a file named `auth.yaml` that has
   `default_roles`. When the project has no `.auth-core/` folder, say that the manifest check is not installed, skip step 3,
   and offer `auth-core-setup`, which installs it.
2. **Edit the manifest.** Keep its comments and the order of its keys and roles. Show the difference.
   - A new permission joins `permissions`. It is 1-64 characters of lowercase letters, digits, `_`, `-` and `:`, starting with
     a letter; name it `resource:action`; at most 500. Never list a built-in permission there: `members:manage`,
     `roles:manage`, `org:manage`, `org:delete`, and `keys:manage` while keys are on.
   - Give a new permission to the roles the developer names; when they named none, ask which. Default when no one answers: no role other than the ones that hold `"*"`. A role that holds `"*"` has it
     already.
   - A new or changed role goes under `default_roles`, as `name: [permission, ...]`. A role name is unique without regard to
     case, 1-100 characters, with no space at its start or end and no control, format or invisible character (the server:
     "default role name '<n>' is not a valid name"); at most 100 roles; a role holds permissions of `permissions`, built-in
     ones, or `"*"`. At least one role keeps `members:manage` or `"*"`.
   - A permission joins `private.permissions` only when the developer says a private person should have it. Never `"*"` and
     never a built-in permission there: a private account manages no company.
   - To remove a permission, first search the backend and the frontend for it (`require_permission("<permission>"`,
     `permissions.includes('<permission>')`). When a guard still uses it, name each file and line, and ask before you remove it.
3. **Check the manifest**: `node .auth-core/hooks/manifest-check.mjs --check <manifest>`, and say what it printed. Claude Code
   and Cursor ran the check after the edit already; Codex and Copilot may not have. When it says the manifest is invalid, fix
   the file from the server's reason and check again.
4. **Warn about the companies that exist**, every time step 2 changed `default_roles`, in these words: "Roles in the manifest
   are copied into a company only when the company is created. Companies that exist already keep their own roles." Copy these
   two sentences exactly, without rewording them. Then say, in two or three sentences that fit the change, how those companies
   change, from [existing companies](references/existing-companies.md). Say the two sentences again, exactly, in your final
   message (step 10).
5. **Guard the endpoint.** FastAPI:

   ```python
   from fastapi import Depends
   from auth_core_fastapi import Principal

   @app.post("/api/invoices/{invoice_id}/approve")
   def approve(invoice_id: str, user: Principal = Depends(auth.require_permission("invoices:approve"))): ...
   ```

   - The endpoint still filters every query by the token's `org_id`: a row of another company is a `404`.
   - Add `allow_keys=True` (`auth.require_permission("<permission>", allow_keys=True)`) only when the developer says that
     programs call this endpoint and the manifest says `api_keys: enabled: true`. Then say: "A key's permissions are chosen
     when the key is made, and a key never holds a built-in permission." Never on a route that serves a person's own data or
     account, and never on every route of the app.
   - Another stack: say this before you change a file: "This is an untested path: Auth-Core has no sample for <stack>, so I
     am working from the API description and the FastAPI and Angular samples. Review what I write and test it before you
     rely on it." Then guard the endpoint with that stack's check of the token's `permissions`.
6. **Test the guard.** Add a test that the endpoint answers `403` with `{"error":"forbidden"}` to a valid token of the same
   company without the permission, and does not answer `403` to one with it. The tests sign their own tokens. When the
   project's tests have a fixture that makes an RSA key and a helper that builds the `Authorization` header (the sample's
   `signer` and `headers`), use them; otherwise add them as the sample does
   (https://github.com/MckCieply/Auth-Core/blob/v0.7.0/samples/notes-api/tests/conftest.py; the guide:
   https://mckcieply.github.io/Auth-Core/developers/python-fastapi.md). With the sample's helpers:

   ```python
   from conftest import headers


   def test_approving_an_invoice_needs_invoices_approve(client, signer):
       created = client.post("/api/invoices", json={"number": "1"}, headers=headers(signer, permissions=("invoices:write",)))
       path = f"/api/invoices/{created.json()['id']}/approve"

       refused = client.post(path, headers=headers(signer, permissions=("invoices:read", "invoices:write")))
       assert refused.status_code == 403
       assert refused.json() == {"error": "forbidden"}

       allowed = client.post(path, headers=headers(signer, permissions=("invoices:approve",)))
       assert allowed.status_code not in (401, 403) and allowed.status_code < 500
   ```

   Run the project's tests (`python -m pytest -q`). A new route can change what other tests expect (a `405` answer lists the
   methods a path allows): fix such a test only when the change is the one you made, and say which test you changed and why.
   Write no guard test in one case only: the product builds its `AuthCore` at import and the developer said no to the factory
   that `auth-core-integrate` (its FastAPI reference) asks about. Then say so in your final message with the reason.
7. **The frontend**, Angular: show the control only when `me().permissions` lists the permission, as the sample's pages do
   (https://github.com/MckCieply/Auth-Core/blob/v0.7.0/samples/notes-web/src/app/pages/notes.ts):

   ```typescript
   protected readonly canApprove = computed(() => this.me()?.permissions.includes('invoices:approve') ?? false);
   ```

   and `@if (canApprove()) { ... }` around the control. Say that this only hides the control: the server still decides, by
   the guard of step 5.
8. **`keys:manage`.** When the developer asks to let a role manage API keys, check that the manifest says
   `api_keys: enabled: true`; with keys off the server refuses a role that holds `keys:manage`, so ask whether to turn keys on
   first. Give `keys:manage` to that role, and say: "Whoever holds keys:manage can make keys for the company with any product
   permission they hold themselves."
9. **Agents.** With the manifest's `mcp: enabled: true`, an AI agent acts for a person in one company. It never holds more than
   the person holds in that company, and only the permissions the person approved on the consent screen: the intersection of the
   two, checked again at each refresh. So giving a role a permission does not give it to every agent, and taking one from a role
   takes it from the agent's next token. An agent never holds a built-in permission. Say this when a developer asks what an agent
   may do. A route takes an agent only with `allow_agents=True` (see `auth-core-integrate`).
10. **End** with the list of the files you changed, one line each, and the command that runs the tests. When step 4 applied,
    the final message also holds, copied exactly: "Roles in the manifest are copied into a company only when the company is
    created. Companies that exist already keep their own roles." When step 5 added `allow_keys=True`, it holds, copied exactly:
    "A key's permissions are chosen when the key is made, and a key never holds a built-in permission."

## Never

- Give `"*"` or `keys:manage` to a role the developer did not ask for.
- Remove a permission a guard still uses without naming each guard that uses it.
- Change the roles of a company in a running instance: that is for an admin of the company, through the company API.
- Write a secret value into any file git tracks.
