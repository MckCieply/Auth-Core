"""API keys through the dependencies (spec 0020, criteria 15, 18, 22 and 23), against a verification endpoint on 127.0.0.1."""

import pytest
from fastapi import Depends, FastAPI
from fastapi.testclient import TestClient

from auth_core_fastapi import AuthCore, AuthError, JwksCache, KeyCache, Principal
from helpers import (
    AUDIENCE,
    ISSUER,
    JWKS_URL,
    ORG_B,
    VERIFIER,
    assert_unauthorized,
    assert_unavailable,
    bearer,
    closed_port_url,
    key_id_of,
    new_key,
    with_changed_signature,
)

CLIENT = ("203.0.113.5", 50000)
OTHER_CLIENT = ("203.0.113.6", 50000)


def build_key_app(auth: AuthCore) -> FastAPI:
    app = FastAPI()
    auth.install(app)

    def view(user: Principal) -> dict:
        return {
            "sub": user.sub, "org_id": user.org_id, "roles": list(user.roles), "permissions": sorted(user.permissions),
            "org_kind": user.org_kind, "kind": user.kind, "is_key": user.is_key, "key_id": user.key_id,
            "expires_at": user.expires_at.isoformat() if user.expires_at else None,
        }

    @app.get("/me")
    def me(user: Principal = Depends(auth.current_user)):
        return view(user)

    @app.get("/caller")
    def caller(user: Principal = Depends(auth.current_caller)):
        return view(user)

    @app.get("/read")
    def read(user: Principal = Depends(auth.require_permission("notes:read", allow_keys=True))):
        return view(user)

    @app.post("/write")
    def write(user: Principal = Depends(auth.require_permission("notes:write"))):
        return view(user)

    return app


def keyed_auth(jwks, clock, url: str, **options) -> AuthCore:
    return AuthCore(
        ISSUER, AUDIENCE, JWKS_URL, jwks_cache=JwksCache(JWKS_URL, clock=clock, fetch=jwks),
        key_verify_url=url, key_verifier_secret=VERIFIER, key_cache=KeyCache(clock=clock), **options,
    )


@pytest.fixture
def key_auth(jwks, clock, key_server) -> AuthCore:
    return keyed_auth(jwks, clock, key_server.url)


@pytest.fixture
def key_client(key_auth) -> TestClient:
    return TestClient(build_key_app(key_auth), client=CLIENT)


# --- an active key ------------------------------------------------------------------------------------------------------------


def test_a_key_on_an_allow_keys_route_gives_the_key_s_principal(key_client, key_server):  # criterion 22
    key = new_key()

    for path in ("/read", "/caller"):
        response = key_client.get(path, headers=bearer(key))
        assert response.status_code == 200
        assert response.json() == {
            "sub": key_id_of(key), "org_id": "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa", "roles": [], "permissions": ["notes:read"],
            "org_kind": "organization", "kind": "key", "is_key": True, "key_id": key_id_of(key),
            "expires_at": "2099-01-01T00:00:00+00:00",
        }

    headers, document = key_server.requests[0]
    assert headers["auth-core-verifier"] == VERIFIER
    assert document == {"key": key, "client_ip": "203.0.113.5"}
    assert len(key_server.requests) == 1  # the second route was answered from the cache


def test_the_principal_carries_the_company_of_the_answer_only(key_client, key_server):  # criterion 18
    key_server.org_id = ORG_B

    response = key_client.get("/read", headers=bearer(new_key()))

    assert response.json()["org_id"] == ORG_B


def test_a_missing_permission_is_403(key_client, key_server):  # criterion 22
    key_server.permissions = ["notes:write"]

    response = key_client.get("/read", headers=bearer(new_key()))

    assert response.status_code == 403
    assert response.json() == {"error": "forbidden"}


def test_one_call_per_key_per_cache_for(key_client, key_server, clock):  # criterion 23
    key = new_key()
    for _ in range(3):
        assert key_client.get("/read", headers=bearer(key)).status_code == 200
    assert len(key_server.requests) == 1

    clock.advance(30)
    assert key_client.get("/read", headers=bearer(key)).status_code == 200
    assert len(key_server.requests) == 2


# --- where a key is not accepted ------------------------------------------------------------------------------------------------


def test_a_key_on_current_user_or_a_route_without_allow_keys_is_401_without_a_call(key_client, key_server):  # criterion 22
    key = new_key()

    assert_unauthorized(key_client.get("/me", headers=bearer(key)))
    assert_unauthorized(key_client.post("/write", headers=bearer(key)))

    assert key_server.requests == []


def test_a_key_is_401_without_a_call_when_keys_are_not_configured(jwks, clock, key_server):  # criterion 22
    auth = AuthCore(ISSUER, AUDIENCE, JWKS_URL, jwks_cache=JwksCache(JWKS_URL, clock=clock, fetch=jwks))
    client = TestClient(build_key_app(auth), client=CLIENT)

    for path in ("/read", "/caller", "/me"):
        assert_unauthorized(client.get(path, headers=bearer(new_key())))

    assert key_server.requests == []


@pytest.mark.parametrize("name", ["access_token", "key"])
def test_a_key_in_the_query_string_is_401(key_client, key_server, name):  # criterion 15
    assert_unauthorized(key_client.get("/read", params={name: new_key()}))
    assert key_server.requests == []


def test_a_malformed_key_is_401_without_a_call(key_client, key_server):  # criterion 22
    key = new_key()
    for text in (key[:-1], key + "x", "authcore_x", key[:9] + key[9:25].upper() + key[25:] + "Z"):
        assert_unauthorized(key_client.get("/read", headers=bearer(text)))

    assert key_server.requests == []


def test_a_key_on_a_request_without_a_client_address_is_503_without_a_call(key_auth, key_server, key1):  # criterion 23
    client = TestClient(build_key_app(key_auth))  # Starlette's test client gives "testclient" as the address: no address

    assert_unavailable(client.get("/read", headers=bearer(new_key())))
    assert key_server.requests == []
    assert client.get("/read", headers=bearer(key1.token())).status_code == 200  # a person's token is not affected


# --- what Auth-Core answers -----------------------------------------------------------------------------------------------------


def test_an_inactive_key_is_the_401_of_an_invalid_token(key_client, key_server, key1):  # criterion 22
    key_server.active = False

    refused = key_client.get("/read", headers=bearer(new_key()))
    invalid = key_client.get("/read", headers=bearer(with_changed_signature(key1.token())))

    assert_unauthorized(refused)
    assert (refused.status_code, refused.content, dict(refused.headers)) == (invalid.status_code, invalid.content, dict(invalid.headers))


def test_a_429_of_auth_core_is_passed_on_with_its_retry_after(key_client, key_server):  # criterion 22
    key_server.status, key_server.headers = 429, {"Retry-After": "17"}
    key_server.body = b'{"error":"too_many_requests","retry_after_seconds":17}'

    response = key_client.get("/read", headers=bearer(new_key()))

    assert response.status_code == 429
    assert response.json() == {"error": "too_many_requests"}
    assert response.headers["retry-after"] == "17"
    assert response.headers["cache-control"] == "no-store"


def test_the_package_s_own_limit_answers_429_without_a_call(key_auth, key_client, key_server):  # criterion 23
    key_server.active = False
    for _ in range(10):
        assert_unauthorized(key_client.get("/read", headers=bearer(new_key())))

    response = key_client.get("/read", headers=bearer(new_key()))

    assert response.status_code == 429
    assert response.json() == {"error": "too_many_requests"}
    assert response.headers["retry-after"].isdigit()
    assert len(key_server.requests) == 10
    other = TestClient(build_key_app(key_auth), client=OTHER_CLIENT)
    assert_unauthorized(other.get("/read", headers=bearer(new_key())))  # another client is still checked
    assert len(key_server.requests) == 11


@pytest.mark.parametrize("status, body", [
    (401, b'{"error":"invalid_verifier"}'),
    (503, b'{"error":"api_keys_unavailable"}'),
    (200, b'{"active":"yes"}'),
    (404, b'{"error":"not_found"}'),
    (500, b""),
])
def test_a_wrong_verifier_a_503_or_an_answer_outside_the_contract_is_503(key_client, key_server, status, body):  # criterion 22
    key_server.status, key_server.body = status, body

    assert_unavailable(key_client.get("/read", headers=bearer(new_key())))


def test_auth_core_down_is_503(jwks, clock):  # criterion 22
    client = TestClient(build_key_app(keyed_auth(jwks, clock, closed_port_url())), client=CLIENT)

    assert_unavailable(client.get("/read", headers=bearer(new_key())))


def test_a_jwt_still_works_on_every_route(key_client, key_server, key1):  # criterion 22
    token = key1.token()

    for method, path in (("GET", "/me"), ("GET", "/caller"), ("GET", "/read"), ("POST", "/write")):
        response = key_client.request(method, path, headers=bearer(token))
        assert response.status_code == 200
        assert response.json()["kind"] == "person"
        assert response.json()["is_key"] is False
        assert response.json()["key_id"] is None
        assert response.json()["expires_at"] is None

    assert key_server.requests == []


# --- construction -----------------------------------------------------------------------------------------------------------------


def test_the_default_verify_url_is_the_issuer_plus_keys_verify():
    assert AuthCore("https://app.example.com/auth", "x", key_verifier_secret=VERIFIER)._key_verifier._url == "https://app.example.com/auth/keys/verify"
    assert AuthCore("https://app.example.com/auth/", "x", key_verifier_secret=VERIFIER)._key_verifier._url == "https://app.example.com/auth/keys/verify"
    assert AuthCore("https://app.example.com/auth", "x", key_verify_url="http://auth:8080/auth/keys/verify", key_verifier_secret=VERIFIER)._key_verifier._url == "http://auth:8080/auth/keys/verify"


def test_without_a_secret_keys_are_off():
    assert AuthCore(ISSUER, AUDIENCE)._key_verifier is None
    assert AuthCore(ISSUER, AUDIENCE, key_verifier_secret="")._key_verifier is None


@pytest.mark.parametrize("options", [
    {"key_verify_url": "http://auth:8080/auth/keys/verify"},
    {"key_verify_url": "http://auth:8080/auth/keys/verify", "key_verifier_secret": ""},
    {"key_cache": KeyCache()},
])
def test_key_settings_without_the_secret_are_refused(options):
    with pytest.raises(ValueError):
        AuthCore(ISSUER, AUDIENCE, **options)


@pytest.mark.parametrize("secret", ["with a space in it and long enough", "line" + chr(10) + "break", chr(0xE9) * 40, 12345])
def test_a_secret_that_cannot_be_a_header_is_refused_and_not_echoed(secret):
    with pytest.raises(ValueError) as error:
        AuthCore(ISSUER, AUDIENCE, key_verifier_secret=secret)

    assert str(secret) not in str(error.value)


@pytest.mark.parametrize("url", ["file:///etc/passwd", "ftp://example.com/verify", "keys/verify"])
def test_a_verify_url_that_is_not_http_is_refused(url):
    with pytest.raises(ValueError):
        AuthCore(ISSUER, AUDIENCE, key_verify_url=url, key_verifier_secret=VERIFIER)


@pytest.mark.parametrize("value", [0, -1, 1.5, True, "10"])
def test_the_refusals_per_minute_must_be_a_whole_number_of_at_least_one(value):
    with pytest.raises(ValueError):
        AuthCore(ISSUER, AUDIENCE, key_verifier_secret=VERIFIER, key_refusals_per_minute=value)


def test_creating_the_object_with_keys_makes_no_network_call(monkeypatch):
    def no_network(*args, **kwargs):
        raise AssertionError("the network was used")

    monkeypatch.setattr("urllib.request.urlopen", no_network)
    monkeypatch.setattr("socket.socket.connect", no_network)
    monkeypatch.setattr("socket.getaddrinfo", no_network)

    AuthCore(ISSUER, AUDIENCE, key_verify_url="http://auth:8080/auth/keys/verify", key_verifier_secret=VERIFIER)


def test_an_auth_error_carries_extra_headers():
    limited = AuthError(429, "too_many_requests", headers={"Retry-After": "5"})
    refused = AuthError(401)

    assert limited.headers == {"Cache-Control": "no-store", "Retry-After": "5"}
    assert refused.headers == {"Cache-Control": "no-store", "WWW-Authenticate": "Bearer"}
