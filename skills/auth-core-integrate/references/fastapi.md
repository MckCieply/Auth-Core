# FastAPI

From the guide at the skill's tag: https://mckcieply.github.io/Auth-Core/developers/python-fastapi.md
(source: https://github.com/MckCieply/Auth-Core/blob/v0.7.0/docs/integration/python-fastapi.md).

## Install

Add this line to the backend's dependencies (`requirements.txt`, or `dependencies` of `pyproject.toml`), exactly:

```text
auth-core-fastapi @ git+https://github.com/MckCieply/Auth-Core@python-v0.3.0#subdirectory=clients/python
```

## Configure

Read three values from the environment, as the sample does
(https://github.com/MckCieply/Auth-Core/blob/v0.7.0/samples/notes-api/src/notes_api/settings.py):

- `AUTH_ISSUER`: the `iss` of the tokens, the origin the users see plus `/auth`. Required.
- `AUTH_AUDIENCE`: the `aud`. Required.
- `AUTH_JWKS_URL`: optional; unset means the issuer plus `/.well-known/jwks.json`. A backend that reaches Auth-Core over an
  internal network sets it.

Create one object when the application starts and let it answer for the dependencies:

```python
from auth_core_fastapi import AuthCore

auth = AuthCore(issuer=settings.auth_issuer, audience=settings.auth_audience, jwks_url=settings.auth_jwks_url)
auth.install(app)  # the 401, 403, 429 and 503 of the dependencies
```

Call `auth.install(...)` on each mounted sub-app too.

## Guard the endpoints

```python
from fastapi import Depends
from auth_core_fastapi import Principal

@app.get("/api/me")
def me(user: Principal = Depends(auth.current_user)): ...

@app.post("/api/invoices")
def add(user: Principal = Depends(auth.require_permission("invoices:create"))): ...
```

- Every endpoint that reads or changes a company's data takes `require_permission("<a permission of the manifest>")`.
- `require_permission` checks the token's `permissions` only; it never calls Auth-Core.

## Every table a company owns gets `org_id`

- Add an `org_id` column (a UUID, not null, indexed) to every table whose rows belong to a company.
- Set it from `uuid.UUID(user.org_id)` when a row is created, never from the request body or a query parameter.
- Filter every query by it: `select(Invoice).where(Invoice.org_id == uuid.UUID(user.org_id))`. A row of another company is a
  `404`, not a `403`.
- `user.org_kind` is `organization` or `personal` (a private person's own space).

## Tests sign their own tokens

When `tests/` has no `__init__.py` (as the sample's), tests import helpers from the conftest as `from conftest import ...` (as
`tests/test_api_keys.py` does), never as `from tests.conftest import ...`: that loads the conftest twice, with two signing keys, and every
test with a signed token answers `401`. When `tests/` is a package, import every helper one way only, as `tests.conftest`.

The product's tests need no Auth-Core: generate an RSA key in the test, sign tokens with it, and give the package a key cache
that serves its public half
(https://github.com/MckCieply/Auth-Core/blob/v0.7.0/samples/notes-api/tests/conftest.py):

```python
from auth_core_fastapi import AuthCore, JwksCache

cache = JwksCache(jwks_url, fetch=lambda url, timeout: {"keys": [public_jwk]})
auth = AuthCore(issuer, audience, jwks_url, jwks_cache=cache)
```

`jwks_cache` is the package's one public way to swap the keys: an `AuthCore` takes it only in its constructor. So when the
product builds `auth` at import (`auth = AuthCore(...)` at the top of `main.py`), a test cannot change that object. The way out
is an app factory that takes the `auth` as an optional argument, as the sample's `create_app(settings, auth=...)` does
(https://github.com/MckCieply/Auth-Core/blob/v0.7.0/samples/notes-api/src/notes_api/app.py). That restructures the developer's
code: the routes and `auth.install(app)` move inside the factory. **Ask the developer before you do it**, and say why: without
it the guard tests cannot sign their own tokens. If they say no, say that you wrote no guard test and why. Default when no one answers: make the factory, and say why in the final message.

```python
def create_app(settings, *, auth: AuthCore | None = None) -> FastAPI:
    # keep every argument the product passes to AuthCore today (key_verify_url, key_verifier_secret, ...)
    auth = auth or AuthCore(settings.auth_issuer, settings.auth_audience, settings.auth_jwks_url)
    app = FastAPI()
    auth.install(app)
    ...  # declare every route here, so that each uses this `auth`
    return app
```

and the test calls `create_app(settings, auth=auth)` with the `auth` built above. Never assign to an attribute of `auth`
(`auth._keys` is private).

A token carries `typ: at+jwt` and a `kid` in its header, and `iss`, `aud`, `sub`, `org_id`, `roles`, `permissions`, `iat` and
`exp` in its claims. Write one test per permission rule: a token with the permission gets in, one without it gets `403`, and a
token of another `org_id` never sees the first company's rows.

The package's own `401` and `403` bodies carry no `docs_url`; only Auth-Core's do.
