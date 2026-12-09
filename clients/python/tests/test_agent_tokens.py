"""Agent tokens (Auth-Core spec 0023): who takes them, who refuses them, and the two helpers of an MCP server."""

from dataclasses import fields

import pytest
from fastapi import Depends, FastAPI
from fastapi.testclient import TestClient

from auth_core_fastapi import AuthCore, JwksCache, Principal, bearer_challenge, protected_resource_metadata
from helpers import ISSUER, JWKS_URL, MISSING, assert_unauthorized, bearer

RESOURCE_A = "http://localhost:8088/mcp"
RESOURCE_B = "http://localhost:8088/mcp-b"
METADATA_A = "http://localhost:8088/.well-known/oauth-protected-resource/mcp"


def agent(signer, **overrides) -> str:
    """An agent's token for RESOURCE_A, as Auth-Core issues it: no roles, a client and a grant."""
    claims = {"aud": RESOURCE_A, "roles": [], "client_id": "client-1", "grant_id": "grant-1", "scope": "notes:read notes:write"}
    claims.update(overrides)
    return signer.token(**claims)


def person(signer, **overrides) -> str:
    """A person's token whose audience is the MCP server: only `current_agent` must tell it apart."""
    return signer.token(aud=RESOURCE_A, **overrides)


def view(principal: Principal) -> dict:
    return {
        "kind": principal.kind,
        "sub": principal.sub,
        "client_id": principal.client_id,
        "grant_id": principal.grant_id,
        "permissions": sorted(principal.permissions),
    }


def resource_app(auth: AuthCore) -> FastAPI:
    app = FastAPI()
    auth.install(app)

    @app.get("/user")
    def user(principal: Principal = Depends(auth.current_user)):
        return view(principal)

    @app.get("/caller")
    def caller(principal: Principal = Depends(auth.current_caller)):
        return view(principal)

    @app.get("/agent")
    def only_agents(principal: Principal = Depends(auth.current_agent)):
        return view(principal)

    @app.get("/both")
    def both(principal: Principal = Depends(auth.caller(allow_agents=True))):
        return view(principal)

    @app.get("/read")
    def read(principal: Principal = Depends(auth.require_permission("notes:read", allow_agents=True))):
        return view(principal)

    @app.get("/write-agents")
    def write_agents(principal: Principal = Depends(auth.require_permission("notes:write", allow_agents=True))):
        return view(principal)

    @app.get("/write-people")
    def write_people(principal: Principal = Depends(auth.require_permission("notes:write"))):
        return view(principal)

    return app


def resource_auth(jwks, clock, audience: str = RESOURCE_A) -> AuthCore:
    return AuthCore(ISSUER, audience, JWKS_URL, jwks_cache=JwksCache(JWKS_URL, clock=clock, fetch=jwks))


@pytest.fixture
def mcp(jwks, clock) -> TestClient:
    return TestClient(resource_app(resource_auth(jwks, clock)))


def test_an_agent_token_is_an_agent_principal(mcp, key1):
    response = mcp.get("/agent", headers=bearer(agent(key1)))

    assert response.status_code == 200
    assert response.json() == {
        "kind": "agent", "sub": "user-1", "client_id": "client-1", "grant_id": "grant-1",
        "permissions": ["notes:read", "notes:write"],
    }


def test_current_user_refuses_an_agent(mcp, key1):
    assert_unauthorized(mcp.get("/user", headers=bearer(agent(key1))))


def test_current_caller_refuses_an_agent(mcp, key1):
    assert_unauthorized(mcp.get("/caller", headers=bearer(agent(key1))))


@pytest.mark.parametrize("path", ["/user?allow_agents=true", "/caller?allow_agents=true", "/write-people?allow_agents=true"])
def test_allow_agents_in_the_query_string_does_not_let_an_agent_in(mcp, key1, path):
    """M15: a parameter of a dependency is read from the query string; the switch is a factory argument, never a parameter."""
    assert_unauthorized(mcp.get(path, headers=bearer(agent(key1))))


def test_current_agent_refuses_a_person(mcp, key1):
    assert_unauthorized(mcp.get("/agent", headers=bearer(person(key1))))


def test_caller_with_allow_agents_takes_a_person_and_an_agent(mcp, key1):
    assert mcp.get("/both", headers=bearer(person(key1))).json()["kind"] == "person"
    assert mcp.get("/both", headers=bearer(agent(key1))).json()["kind"] == "agent"


def test_require_permission_takes_an_agent_only_when_allowed(mcp, key1):
    assert mcp.get("/read", headers=bearer(agent(key1))).status_code == 200
    assert_unauthorized(mcp.get("/write-people", headers=bearer(agent(key1))))


def test_an_agent_without_the_permission_is_forbidden(mcp, key1):
    response = mcp.get("/write-agents", headers=bearer(agent(key1, permissions=["notes:read"])))

    assert response.status_code == 403
    assert response.json() == {"error": "forbidden"}


def test_a_token_for_resource_a_is_refused_by_resource_b(jwks, clock, key1):
    """Criterion 19, the package side: the audience is compared exactly."""
    server_b = TestClient(resource_app(resource_auth(jwks, clock, RESOURCE_B)))

    assert_unauthorized(server_b.get("/agent", headers=bearer(agent(key1))))
    assert server_b.get("/agent", headers=bearer(agent(key1, aud=RESOURCE_B))).status_code == 200


@pytest.mark.parametrize(
    "overrides",
    [
        {"client_id": ""},
        {"client_id": None},
        {"client_id": 5},
        {"client_id": ["client-1"]},
        {"grant_id": MISSING},
        {"grant_id": ""},
        {"grant_id": None},
        {"client_id": MISSING},  # a grant without a client is no token Auth-Core issues
    ],
)
def test_a_broken_agent_claim_is_a_401(mcp, key1, overrides):
    assert_unauthorized(mcp.get("/both", headers=bearer(agent(key1, **overrides))))


def test_the_principal_keeps_org_kind_last_and_the_positional_order():
    names = [field.name for field in fields(Principal)]

    assert names[:4] == ["sub", "org_id", "roles", "permissions"]
    assert names[-1] == "org_kind"
    built = Principal("user-1", "org-1", (), frozenset())
    assert built.is_agent is False
    assert built.client_id is None and built.grant_id is None


def test_protected_resource_metadata_is_the_document_of_the_spec():
    assert protected_resource_metadata(RESOURCE_A, ISSUER, ["notes:read", "notes:write"]) == {
        "resource": "http://localhost:8088/mcp",
        "authorization_servers": ["http://localhost:8088/auth"],
        "scopes_supported": ["notes:read", "notes:write"],
        "bearer_methods_supported": ["header"],
    }


def test_bearer_challenge_without_and_with_an_error():
    assert bearer_challenge(METADATA_A, "notes:read") == (
        'Bearer resource_metadata="http://localhost:8088/.well-known/oauth-protected-resource/mcp", scope="notes:read"'
    )
    assert bearer_challenge(METADATA_A, "notes:write", error="insufficient_scope") == (
        'Bearer error="insufficient_scope", scope="notes:write", '
        'resource_metadata="http://localhost:8088/.well-known/oauth-protected-resource/mcp"'
    )


@pytest.mark.parametrize("bad", [chr(34), chr(92), chr(10), chr(13), chr(0), chr(127), chr(233)])
def test_bearer_challenge_refuses_a_value_that_would_break_the_header(bad):
    with pytest.raises(ValueError):
        bearer_challenge(METADATA_A + bad, "notes:read")
    with pytest.raises(ValueError):
        bearer_challenge(METADATA_A, "notes:read" + bad)
    with pytest.raises(ValueError):
        bearer_challenge(METADATA_A, "notes:read", error="insufficient_scope" + bad)


@pytest.mark.parametrize("call", [lambda: protected_resource_metadata("", ISSUER, []), lambda: protected_resource_metadata(RESOURCE_A, "", [])])
def test_protected_resource_metadata_refuses_an_empty_resource_or_issuer(call):
    with pytest.raises(ValueError):
        call()
