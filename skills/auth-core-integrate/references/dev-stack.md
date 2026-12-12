# Testing against the development stack

The development stack of an Auth-Core clone runs Auth-Core, a notes sample and a mail catcher on this machine:
https://mckcieply.github.io/Auth-Core/developers/dev-stack.md

1. Ask before you start containers. Default when no one answers: no; the smoke test stays skipped, and the final message says how to run it. Then, in a folder outside the product:
   `git clone --branch v<server version> https://github.com/MckCieply/Auth-Core.git` and, in the clone,
   `bash scripts/dev-stack.sh up`. Never change tracked files of the clone (`up` itself writes its git-ignored `.env` and
   `.secrets/` there).
2. What it prints:
   - the app at `http://localhost:8088/` and Auth-Core at `http://localhost:8088/auth`;
   - Mailpit at `http://localhost:8025/`;
   - the accounts: the admin `user@example.com` (admin of "Development", member of "Beta"), the member `member@example.com`,
     the unverified `new@example.com`, and their password;
   - an API key with `notes:read,notes:write`.
3. Copy the product's `auth-core.local.env.example` to the backend's test environment (`.env`, git-ignored) and fill in the two
   empty values. The password: from what the stack printed. The verifier secret: the stack does not print it; copy the line without showing it:
   `grep '^AUTH_API_KEYS_VERIFIER_SECRET=' <clone>/.env >> .env` (never open or print the clone's `.env`). Never make one up: a different value makes every key fail with
   `503 auth_unavailable`. Check that both files hold the same line without showing it:
   `[ "$(grep '^AUTH_API_KEYS_VERIFIER_SECRET=' <clone>/.env)" = "$(grep '^AUTH_API_KEYS_VERIFIER_SECRET=' .env)" ] && echo same || echo different`.
4. Run the smoke test (`test_auth_core_smoke.py`). With keys on, set `AUTH_CORE_SMOKE_KEY` to the printed key: the smoke test
   then calls a route with `allow_keys=True`.

The stack runs the notes sample's manifest, so its tokens carry the notes permissions, not the product's. The smoke test proves
sign-in and the token check. The product's permission rules are proven by its own tests with signed test tokens.

`bash scripts/dev-stack.sh accounts` prints the accounts again; `down` stops the stack; `reset` deletes its data (ask first).
