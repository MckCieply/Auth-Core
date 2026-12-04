"""The service against SQLite in memory (the real migration builds the table) and keys made here: no Docker."""

import base64
import json
import os
import secrets
import string
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

import jwt
import pytest
from auth_core_fastapi import AuthCore, JwksCache
from cryptography.hazmat.primitives.asymmetric import rsa
from fastapi.testclient import TestClient
from sqlalchemy import create_engine, text
from sqlalchemy.pool import StaticPool

from notes_api.app import create_app
from notes_api.db import upgrade_database
from notes_api.settings import Settings

ISSUER = "http://localhost:8088/auth"
AUDIENCE = "notes-api"
JWKS_URL = "http://auth.test/auth/.well-known/jwks.json"

COMPANY_A = "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa"
COMPANY_B = "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb"


def _b64url(number: int) -> str:
    raw = number.to_bytes((number.bit_length() + 7) // 8, "big")
    return base64.urlsafe_b64encode(raw).rstrip(b"=").decode()


class Signer:
    def __init__(self) -> None:
        self.key = rsa.generate_private_key(public_exponent=65537, key_size=2048)
        numbers = self.key.public_key().public_numbers()
        self.jwk = {"kty": "RSA", "use": "sig", "alg": "RS256", "kid": "k1", "n": _b64url(numbers.n), "e": _b64url(numbers.e)}

    def token(self, org_id: str, permissions: list[str], sub: str = "user-1", org_kind: str | None = None) -> str:
        now = int(time.time())
        claims = {
            "iss": ISSUER, "aud": AUDIENCE, "sub": sub, "org_id": org_id, "roles": [],
            "permissions": permissions, "iat": now, "exp": now + 600,
        }
        if org_kind is not None:  # without it the token is a company member's, as Auth-Core's was before spec 0010
            claims["org_kind"] = org_kind
        return jwt.encode(claims, self.key, algorithm="RS256", headers={"kid": "k1", "typ": "at+jwt"})


@pytest.fixture(scope="session")
def signer() -> Signer:
    return Signer()


@pytest.fixture
def engine():
    """SQLite in memory. With NOTES_TEST_DATABASE_URL set (an empty PostgreSQL database), the same tests run there."""
    url = os.environ.get("NOTES_TEST_DATABASE_URL")
    if url:
        engine = create_engine(url)
        _drop_everything(engine)
    else:
        engine = create_engine("sqlite://", poolclass=StaticPool, connect_args={"check_same_thread": False})
    upgrade_database(engine)  # the real migration builds the table
    yield engine
    if url:
        _drop_everything(engine)
    engine.dispose()


def _drop_everything(engine) -> None:
    with engine.begin() as connection:
        connection.execute(text("DROP TABLE IF EXISTS notes, alembic_version"))


@pytest.fixture
def settings() -> Settings:
    return Settings(auth_issuer=ISSUER, auth_audience=AUDIENCE, auth_jwks_url=None, database_url="sqlite://")


@pytest.fixture
def auth(signer) -> AuthCore:
    cache = JwksCache(JWKS_URL, fetch=lambda url, timeout: {"keys": [signer.jwk]})
    return AuthCore(ISSUER, AUDIENCE, JWKS_URL, jwks_cache=cache)


@pytest.fixture
def client(settings, engine, auth) -> TestClient:
    return TestClient(create_app(settings, engine=engine, auth=auth, migrate=False))


def headers(
    signer: Signer, org_id: str = COMPANY_A, permissions=("notes:read", "notes:write"), sub: str = "user-1", org_kind: str | None = None
) -> dict:
    return {"Authorization": "Bearer " + signer.token(org_id, list(permissions), sub, org_kind)}


# --- API keys (spec 0020) ----------------------------------------------------------------------------------------------

VERIFIER = secrets.token_urlsafe(32)  # made at run time: no verifier secret is written in a file
END_CLIENT = ("203.0.113.5", 50000)  # the address of the end client, as uvicorn gives it behind the proxy


class VerifyStandIn:
    """Auth-Core's POST /auth/keys/verify over real HTTP on 127.0.0.1: active for the keys it issued, `active: false` for any other.

    It keeps every request's headers (names in lower case) and JSON body. A wrong or missing verifier header is the
    `401 invalid_verifier` of the contract."""

    def __init__(self) -> None:
        self.answers: dict[str, dict] = {}
        self.requests: list[tuple[dict[str, str], dict]] = []
        stand_in = self

        class Handler(BaseHTTPRequestHandler):
            def log_message(self, *args):
                pass

            def do_POST(self):
                raw = self.rfile.read(int(self.headers.get("Content-Length", "0")))
                document = json.loads(raw) if raw else {}
                stand_in.requests.append(({name.lower(): value for name, value in self.headers.items()}, document))
                if self.headers.get("Auth-Core-Verifier") != VERIFIER:
                    status, body = 401, b'{"error":"invalid_verifier"}'
                else:
                    status, body = 200, json.dumps(stand_in.answers.get(document.get("key"), {"active": False})).encode()
                self.send_response(status)
                self.send_header("Content-Type", "application/json")
                self.send_header("Content-Length", str(len(body)))
                self.end_headers()
                self.wfile.write(body)

        self._server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        self.url = f"http://127.0.0.1:{self._server.server_address[1]}/auth/keys/verify"
        self._thread = threading.Thread(target=self._server.serve_forever, daemon=True)
        self._thread.start()

    def issue(self, org_id: str, permissions: tuple[str, ...]) -> tuple[str, str]:
        """A key of Auth-Core's pattern, made at run time, that this stand-in answers as active: (key, key id)."""
        key_id = "".join(secrets.choice(string.ascii_lowercase + string.digits) for _ in range(16))
        key = "authcore_" + key_id + "_" + "".join(secrets.choice(string.ascii_letters + string.digits) for _ in range(43))
        self.answers[key] = {
            "active": True, "key_id": key_id, "org_id": org_id, "permissions": list(permissions),
            "expires_at": "2099-01-01T00:00:00Z", "cache_for": 30,
        }
        return key, key_id

    def close(self) -> None:
        self._server.shutdown()
        self._server.server_close()


@pytest.fixture
def verify():
    stand_in = VerifyStandIn()
    yield stand_in
    stand_in.close()


@pytest.fixture
def key_auth(signer, verify) -> AuthCore:
    cache = JwksCache(JWKS_URL, fetch=lambda url, timeout: {"keys": [signer.jwk]})
    return AuthCore(ISSUER, AUDIENCE, JWKS_URL, jwks_cache=cache, key_verify_url=verify.url, key_verifier_secret=VERIFIER)


@pytest.fixture
def key_client(settings, engine, key_auth) -> TestClient:
    """The service with keys configured, called from END_CLIENT."""
    return TestClient(create_app(settings, engine=engine, auth=key_auth, migrate=False), client=END_CLIENT)


def key_headers(key: str) -> dict:
    return {"Authorization": "Bearer " + key}
