---
name: auth-core-setup
description: >-
  Sets up Auth-Core sign-in for this project: asks who gets an account, which sign-in buttons to show, what the
  app protects, who may do what and whether programs use API keys, then writes auth.yaml, environment templates and
  the Auth-Core hooks. Use when the user wants to add login, sign-in, accounts, companies, roles, API keys or
  Auth-Core, or to change auth.yaml.
license: MIT
compatibility: Auth-Core server 0.7.0. The hooks need Node 20 or newer; the manifest check needs Docker.
metadata:
  auth-core-version: "0.7.0"
---

# Auth-Core setup

This skill sets up sign-in with Auth-Core for the project: the manifest `auth.yaml` (who gets an account, the sign-in buttons,
the permissions, the roles, API keys), the environment templates, and the hooks that keep secrets out of git and check the
manifest after each edit. Every reason the server gives for refusing a manifest is in the rules below.

## Before you start

1. This skill's version is its `metadata.auth-core-version`: 0.7.0.
2. Find the project's server version, in this order; stop at the first that gives one:
   - `server_version` in `.auth-core/kit.json`;
   - `AUTH_CORE_VERSION` in a file of the project named `auth-core*.env.example` (never read `.env`: it holds secrets);
   - the tag of an `image: ghcr.io/mckcieply/auth-core:<tag>` line in a compose file of the project. A tag written with
     `${AUTH_CORE_VERSION:-<v>}` means `<v>`, the default after `:-`; without a default it means `AUTH_CORE_VERSION` of the
     second source;
   - the version the developer stated in the request;
   - else ask question 7 of [the quiz](references/quiz.md).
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

1. **Find the manifest.** The project's manifest is, in this order: the paths in `manifests` of `.auth-core/kit.json`; else a
   file named `auth.yaml` that has `default_roles`; else none. If one exists, follow "Re-run" below instead of the quiz.
2. **Ask the quiz**, one question at a time, in the words of [the quiz](references/quiz.md). Do not ask what the developer
   already answered, in the request or in a file they named.
3. **Check the answers** against "Rules" below. Refuse with the server's own words; ask again.
4. **Write the manifest**: `auth.yaml` at the project's root, or the path the developer names. Start it with a comment block
   that says in plain words what each key does (as
   https://github.com/MckCieply/Auth-Core/blob/v0.7.0/deploy/auth.yaml does), then the keys in this order: `permissions`,
   `signup`, `org_creation`, `private`, `providers`, `default_roles`, `api_keys`, `mcp`. Leave out a key that stays at its default.
   At most 64 KiB. The six files of `examples/` show finished manifests:
   [invite-only](examples/invite-only.yaml), [company sign-up](examples/company-self-service.yaml),
   [private persons](examples/private-persons.yaml), [both, with the buttons](examples/companies-private-and-providers.yaml),
   [several companies and keys](examples/several-companies-and-keys.yaml),
   [AI agents (MCP)](examples/mcp-agents.yaml).
5. **Write the environment templates** of question 6 from [the templates](references/env-templates.md): no secret value,
   ever; a secret line stays empty with its comment.
6. **Keep `.env` out of git.** Run `git check-ignore -q .env`. When it fails, ask whether to add the line `.env` to
   `.gitignore`, and say why: the secret guard refuses a secret value in any file git does not ignore, `.env` included. To ask is
   to ask and then wait for the answer: write nothing to `.gitignore` before a yes, and write the line when the yes comes. Do not
   let the question stop the work: go on to step 7, and when no answer has come by the end, ask again in your final message.
   Default when no one answers: add the line `.env` to `.gitignore`. This replaces the wait for a yes only when the developer
   said not to ask or to work on their own.
7. **Run the installer** from the project's root, as one command on its own, in the form relative to the project that this
   line prints, where `<skill>` is the folder this `SKILL.md` was loaded from, relative to the project root, or its absolute
   path when it lies outside the project (for Claude Code `.claude/skills/auth-core-setup`):
   `node <skill>/scripts/install-hooks.mjs --project . --server-version <v> --manifest <path>`
   (quote a path only when it has a space).
   - Never write `.auth-core/`, the hook configurations or the Auth-Core section of `AGENTS.md` by hand: only the installer
     writes them. A refused shell command is not a refused installer: when another command was refused, try this line exactly as
     written. If this line is refused too, stop and tell the developer to run it, and say that the hooks are not installed.
   - When the project has a `CLAUDE.md` without the line `@AGENTS.md`, ask whether to add it, and say why: Claude Code
     reads `CLAUDE.md`, not `AGENTS.md`, and the import line brings `AGENTS.md` in (https://code.claude.com/docs/en/memory).
     Pass `--claude-md add` only on a yes. Do not stop the other steps while you wait: run the installer without the flag, and
     on a yes run it again with the flag. Default when no one answers: add it.
   - It copies the hooks into `.auth-core/hooks/`, writes `.auth-core/kit.json`, merges the hook configuration of each tool,
     writes the Auth-Core section of `AGENTS.md`, and prints one line per file and one per tool. Exit 1 or 2: show its last
     line and stop.
8. **The image.** When the installer printed `image <image> is not on this machine; run: docker pull <image>`, offer to run
   that command, and run it only on a yes. For `build or pull <image> yourself` or `Docker is not available`, pass the line on.
9. **Check the manifest once**: `node .auth-core/hooks/manifest-check.mjs --check <manifest>`. Say what it printed. When it
   says the manifest is invalid (a role name the server refuses, for one), fix the file from the server's reason against
   "Rules" and check again. On a first run no hook has checked it yet: the installer ran after the manifest was written, and
   Codex runs a project's hooks only after its `/hooks` trust step.
10. **End** with the list of the files you wrote or changed, one line each on what it is, then what the installer printed about
    each tool. Ask "Shall I connect your backend and frontend now?" and start `auth-core-integrate` on a yes. When the request
    was to add sign-in (or another request to connect the app, not only to configure it), do not ask: say that you go on with
    the integration, and start it. Default when no one answers: yes when the request was to add sign-in or to connect the app; no when it was only to configure.

## Rules

Check every answer before you write. When one breaks a rule, say the server's reason (in quotes below) and ask again.

- A permission is 1-64 characters of lowercase letters, digits, `_`, `-` and `:`, starting with a letter; at most 500. Name them
  `resource:action`. Server: "permission '<p>' must be 1-64 lowercase letters, digits, '_', '-' or ':', starting with a letter".
- `members:manage`, `roles:manage`, `org:manage` and `org:delete` are built in: never list them in `permissions`. `keys:manage`
  is built in while keys are on; with keys off: "permission 'keys:manage' is reserved for API keys: list it only with
  api_keys.enabled: true".
- Between 1 and 100 default roles: "default_roles must hold between 1 and 100 roles". A role name is unique without regard to
  case. A role name is 1-100 characters, with no space at its start or end and no control, format or invisible character (a
  zero-width space, a right-to-left mark): "default role name '<n>' is not a valid name". A role holds permissions of the catalog or `"*"`: "default role '<n>' holds '<p>', which is not in the catalog".
- At least one role holds `members:manage` or `"*"`: "at least one default role must hold 'members:manage' or '*', so that the
  first admin of a company can manage it".
- `"*"` includes `org:delete`, the right to delete the whole company, and with keys on `keys:manage`. When the developer gives
  `"*"` to a role other than the first admin's, say so in one sentence and ask once. With keys on and no `"*"` role, ask which
  role gets `keys:manage` and list it there.
- `private.permissions` holds only permissions of the catalog, never `"*"` and never a built-in one: "private.permissions may not
  hold '<p>': a private account manages no company".
- `api_keys.max_lifetime_days` is a whole number from 1 to 365; absent means 90.
- `mcp` holds only `enabled`, `self_registration` and `dynamic_registration`, each `true` or `false`; `dynamic_registration: true`
  needs `self_registration: true`. A manifest that breaks this is invalid. The block is read only while `enabled` is `true`.
- When the answers turn these on, say what each needs, and write the variables into the templates:
  - company or private sign-up: `AUTH_FRONTEND_SIGNUP_URL`; without it sign-up stays off and `/auth/health` says `Degraded`;
  - a provider: its two keys and `AUTH_FRONTEND_PROVIDER_URL`;
  - agents: `AUTH_MCP_RESOURCE` and `AUTH_FRONTEND_AGENT_CONSENT_URL` in Auth-Core; without them `/auth/health` says `Degraded` and
    the feature does not exist;
  - keys: `AUTH_API_KEYS_VERIFIER_SECRET` in Auth-Core and the same value in the product's backend; without it `/auth/health`
    says `Degraded` and no key works;
  - `org_creation` needs no address.

## Re-run

With a manifest already there:

1. Read it. Say in plain words what it holds now: who gets an account, whether people may start more companies, the sign-in
   buttons, the permissions, the roles, keys on or off.
2. Ask "What do you want to change?" and ask only the questions that change touches.
3. Edit the manifest in place. Keep its comments and the order of its keys and roles. Show the difference.
4. Say that the default roles are copied when a company is created: companies that exist keep their own roles
   (`auth-core-permissions` handles them).
5. Run the installer again; it changes only what differs. Do not edit `.gitignore` or `CLAUDE.md` on a re-run, and do not pass
   `--claude-md add`, unless the developer says yes to that change. If `.env` is not ignored (`git check-ignore -q .env`
   fails), or `CLAUDE.md` still lacks `@AGENTS.md`, ask at the end of your final message.
6. If `.auth-core/kit.json` names an image whose tag is not the server version (a local build), ask whether to keep it, and
   pass `--keep-image` on a yes.

## Never

- Write a secret value into any file, a template included.
- Generate signing keys, or start, stop or reset containers, without asking.
- Turn on sign-up, `org_creation`, a provider or keys the developer did not choose.
- Write a manifest the rules above refuse.
