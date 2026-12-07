# The smoke test

One test module in the backend's own suite, skipped unless `AUTH_CORE_SMOKE_URL` is set. For Python it is named
`test_auth_core_smoke.py`. It holds no credential: everything comes from the environment.

```python
"""Signs in against a running Auth-Core and calls one protected endpoint of this product.

Skipped unless AUTH_CORE_SMOKE_URL is set (the development stack of an Auth-Core clone: http://localhost:8088).
"""

import json
import os
import urllib.request

import pytest
from fastapi.testclient import TestClient

SMOKE_URL = os.environ.get("AUTH_CORE_SMOKE_URL", "")
pytestmark = pytest.mark.skipif(not SMOKE_URL, reason="AUTH_CORE_SMOKE_URL is not set: start the Auth-Core development stack")

PROTECTED = "/api/invoices"  # one GET endpoint of this product that needs a person: change it to one of yours
KEY_ROUTE = "/api/invoices"  # one route with allow_keys=True: change it to one of yours (used only with AUTH_CORE_SMOKE_KEY)


def sign_in() -> str:
    body = json.dumps({"email": os.environ["AUTH_DEV_SEED_EMAIL"], "password": os.environ["AUTH_DEV_SEED_PASSWORD"]})
    request = urllib.request.Request(SMOKE_URL.rstrip("/") + "/auth/login", data=body.encode("utf-8"),
                                     headers={"Content-Type": "application/json"}, method="POST")
    with urllib.request.urlopen(request, timeout=10) as response:
        return json.load(response)["access_token"]


@pytest.fixture(scope="module")
def client() -> TestClient:
    from app.main import app  # the product's ASGI app: change the import to yours

    return TestClient(app)


def test_a_signed_in_person_gets_through(client: TestClient) -> None:
    answer = client.get(PROTECTED, headers={"Authorization": f"Bearer {sign_in()}"})
    assert answer.status_code < 400 or answer.status_code == 403, answer.text


def test_no_token_is_401(client: TestClient) -> None:
    assert client.get(PROTECTED).status_code == 401


@pytest.mark.skipif(not os.environ.get("AUTH_CORE_SMOKE_KEY"), reason="AUTH_CORE_SMOKE_KEY is not set")
def test_a_key_gets_through_a_key_route(client: TestClient) -> None:
    answer = client.get(KEY_ROUTE, headers={"Authorization": f"Bearer {os.environ['AUTH_CORE_SMOKE_KEY']}"})
    assert answer.status_code < 400 or answer.status_code == 403, answer.text
```

A `403` is accepted because the development stack runs the notes roles, which may lack a permission the product's route needs. Any other answer from 400 up (a wrong path, `503 auth_unavailable`) fails.

- Put it next to the backend's other tests. Change `PROTECTED`, `KEY_ROUTE` and the import of the app; nothing else.
- Run it with the variables of `auth-core.local.env.example` filled in (`.env`, git-ignored). Nothing loads `.env` into the test
  process by itself, so load it first, in the same shell: `set -a; . ./.env; set +a; python -m pytest -q -rs test_auth_core_smoke.py`
  (use the test's real path). When the three tests show `skipped`, `-rs` prints the reason: `AUTH_CORE_SMOKE_URL is not set`
  means `.env` was not loaded.
- For another stack, write the same three tests in its test framework, with the same names for the variables.
