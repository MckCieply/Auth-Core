# The AGENTS.md section

The installer (`scripts/install-hooks.mjs`) writes the block below into the project's `AGENTS.md`, between its two markers, with
`<server_version>` and `<manifest path>` filled in. Do not write it by hand: run the installer, which replaces the text between the
markers on every run and changes nothing else in the file.

```markdown
<!-- auth-core:begin (written by the auth-core-setup skill; run it again to change this section) -->
## Auth-Core

This project signs people in with Auth-Core <server_version>. Its manifest is `<manifest path>`.

- Permissions are named `resource:action`. Every endpoint that reads or changes a company's data checks a permission and
  filters by the token's `org_id` (in FastAPI, `auth.require_permission(...)` of the Auth-Core package).
- A person may belong to several companies; the token names one, `org_id`. Data on screen is read again when it changes.
- An endpoint takes API keys only when it says so (`allow_keys=True`); a key never reaches an endpoint for people only.
- The default roles of the manifest are copied when a company is created. Existing companies keep their own roles.
- Never write a secret value (a password, a client secret, a private key, an API key, the verifier secret) into a file
  git tracks. Secrets go in `.env`, which git ignores; tracked files hold placeholders.
- Tokens stay in memory: never in localStorage, sessionStorage, a cookie of the app or a URL.
- An Auth-Core error body is `{"error":"<code>","docs_url":"<page>"}`: decide on `error`; read `docs_url` to fix it.
- Skills: auth-core-setup, auth-core-integrate, auth-core-permissions, auth-core-security-report.
- The hooks in `.auth-core/hooks/` refuse secret values in tracked files and check the manifest after each edit. If your
  tool does not run them, run them by hand: after you edit the manifest,
  `node .auth-core/hooks/manifest-check.mjs --check <manifest path>`; before you finish, for each file you wrote,
  `node .auth-core/hooks/secret-guard.mjs --check <file>`.
<!-- auth-core:end -->
```
