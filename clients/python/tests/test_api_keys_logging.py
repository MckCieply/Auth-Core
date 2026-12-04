"""Criterion 21, the package's part: no key, no secret part, no key hash and no verifier secret in the logs, at any level."""

import hashlib
import logging

from fastapi.testclient import TestClient

from auth_core_fastapi import AuthCore, JwksCache, KeyCache
from helpers import AUDIENCE, ISSUER, JWKS_URL, VERIFIER, bearer, closed_port_url, new_key
from test_api_keys_core import CLIENT, build_key_app


def _everything_logged(caplog) -> str:
    return "\n".join(
        " ".join([record.name, record.getMessage(), str(record.args), str(record.exc_info), str(record.exc_text)])
        for record in caplog.records
    )


def _client(jwks, clock, url: str) -> TestClient:
    auth = AuthCore(
        ISSUER, AUDIENCE, JWKS_URL, jwks_cache=JwksCache(JWKS_URL, clock=clock, fetch=jwks),
        key_verify_url=url, key_verifier_secret=VERIFIER, key_cache=KeyCache(clock=clock),
    )
    return TestClient(build_key_app(auth), client=CLIENT)


def test_no_key_and_no_verifier_secret_is_logged_at_any_level(jwks, clock, key_server, caplog):  # criterion 21
    caplog.set_level(logging.DEBUG)
    client = _client(jwks, clock, key_server.url)
    keys = []

    def send(path: str = "/read", method: str = "GET") -> None:
        key = new_key()
        keys.append(key)
        client.request(method, path, headers=bearer(key))

    send()                                        # active
    send("/me")                                   # a key where people only are taken
    send("/write", "POST")                        # a route without allow_keys
    key_server.permissions = ["other"]
    send()                                        # 403
    key_server.active = False
    for _ in range(11):
        send()                                    # refused, then the package's own 429
    clock.advance(60)
    key_server.active = True
    key_server.status, key_server.headers, key_server.body = 429, {"Retry-After": "5"}, b'{"error":"too_many_requests"}'
    send()                                        # Auth-Core's 429
    clock.advance(5)
    key_server.status, key_server.headers, key_server.body = 401, {}, b'{"error":"invalid_verifier"}'
    send()                                        # wrong verifier secret
    key_server.status, key_server.body = 503, b'{"error":"api_keys_unavailable"}'
    send()                                        # not configured on Auth-Core
    key_server.status, key_server.body = 200, b'{"active":"yes"}'
    send()                                        # outside the contract
    client.get("/read", headers=bearer(keys[0][:-1]))  # malformed
    _client(jwks, clock, closed_port_url()).get("/read", headers=bearer(keys[0]))  # Auth-Core down

    logged = _everything_logged(caplog)

    assert logged  # the flows above did log: the search below looks at something
    for key in keys:
        assert key not in logged
        assert key[26:] not in logged  # the secret part on its own
        assert hashlib.sha256(key.encode()).hexdigest() not in logged
    assert VERIFIER not in logged
    assert "authcore_" not in logged


def test_a_wrong_verifier_and_a_503_log_an_error_naming_the_setting(jwks, clock, key_server, caplog):  # criterion 22
    caplog.set_level(logging.INFO, logger="auth_core_fastapi")
    client = _client(jwks, clock, key_server.url)

    key_server.status, key_server.body = 401, b'{"error":"invalid_verifier"}'
    client.get("/read", headers=bearer(new_key()))
    key_server.status, key_server.body = 503, b'{"error":"api_keys_unavailable"}'
    client.get("/read", headers=bearer(new_key()))

    errors = [record.getMessage() for record in caplog.records if record.levelno == logging.ERROR]
    assert len(errors) == 2
    assert "key_verifier_secret" in errors[0]
    assert "Auth:ApiKeys:VerifierSecret" in errors[1]


def test_a_refused_key_is_logged_at_debug_by_reason_only(jwks, clock, key_server, caplog):  # criterion 21
    caplog.set_level(logging.DEBUG, logger="auth_core_fastapi")
    client = _client(jwks, clock, key_server.url)
    key_server.active = False

    client.get("/read", headers=bearer(new_key()))
    client.get("/read", headers=bearer(new_key()[:-1]))
    client.get("/me", headers=bearer(new_key()))

    messages = [(record.levelno, record.getMessage()) for record in caplog.records if record.name.startswith("auth_core")]
    assert (logging.DEBUG, "api key refused: inactive") in messages
    assert (logging.DEBUG, "api key refused: malformed") in messages
    assert (logging.DEBUG, "token rejected: api_key") in messages
    assert all(level == logging.DEBUG for level, _ in messages)
