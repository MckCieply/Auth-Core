# API keys for programs

Only when the manifest says `api_keys: enabled: true`. From the FastAPI guide, "API keys for programs", and the Angular guide,
"API keys": https://mckcieply.github.io/Auth-Core/developers/api-keys.md

A key is for a program that calls the product's API for a company with no person at the keyboard. A person always signs in.

## Backend

Extend the `AuthCore` object of [FastAPI](fastapi.md); do not create a second one. It keeps `jwks_url` (a backend on an internal
network sets `AUTH_JWKS_URL`) and gains the two key arguments:

```python
import os
from auth_core_fastapi import AuthCore

auth = AuthCore(
    issuer=os.environ["AUTH_ISSUER"],
    audience=os.environ["AUTH_AUDIENCE"],
    jwks_url=os.environ.get("AUTH_JWKS_URL") or None,
    key_verify_url=os.environ.get("AUTH_KEY_VERIFY_URL") or None,
    key_verifier_secret=os.environ.get("AUTH_API_KEYS_VERIFIER_SECRET") or None,
)
```

- The verifier secret is read from the environment only; it has the value of Auth-Core's `AUTH_API_KEYS_VERIFIER_SECRET`.
- Ask the developer which routes are program routes. Only those take `require_permission("<p>", allow_keys=True)` (or
  `current_caller`). Every other route stays people-only: a key there is a `401`. Default when no one answers: none.
- Routes that act for a person (deleting one's own data, deleting the company) never take a key.
- For a key, `caller.is_key` is true, `caller.key_id` names it and `caller.expires_at` is its expiry: log those, never the key.
- Filter by `caller.org_id` exactly as for a person.
- When you add `allow_keys=True` to a route, say in your final message, copied exactly: "A key's permissions are chosen when the key is made, and a key never holds a built-in permission."

## Frontend: the keys screen

Write this screen whenever the manifest turns keys on, even when no route takes a key yet, because a company's admin makes keys
there.

Show an "API keys" screen when `GET /auth/me` says `org_kind` `organization` and its `permissions` hold `keys:manage`. Model it
on https://github.com/MckCieply/Auth-Core/blob/v0.7.0/samples/notes-web/src/app/pages/keys.ts and write the product's own
screen (the sample's depends on its `texts.ts` and `confirm-dialog`):

- the list: `GET /auth/org/keys`;
- "Revoke": `DELETE /auth/org/keys/{id}`;
- "Create a key": `POST /auth/org/keys` with `{"label","permissions","days"}`;
- when the answer asks for a fresh sign-in, the confirmation window: `POST /auth/account/confirm`, then the request again;
- the new key is shown once, with a copy button, and never stored by the app.
