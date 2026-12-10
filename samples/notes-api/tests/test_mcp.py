"""The notes service's MCP endpoint (Auth-Core spec 0023, criterion 30): the challenge, the metadata, both revisions, both tools, the
Origin check, CORS, and the agent's token kept out of /api."""

import base64
import json
import time

import jwt
import pytest
from auth_core_fastapi import AuthCore, JwksCache
from fastapi.testclient import TestClient

from conftest import AUDIENCE, COMPANY_A, COMPANY_B, ISSUER, JWKS_URL, headers
from notes_api.app import create_app
from notes_api.mcp import CURRENT, LEGACY
from notes_api.settings import Settings

RESOURCE = "http://localhost:8088/mcp"
METADATA = "http://localhost:8088/.well-known/oauth-protected-resource/mcp"
ALLOWED = "http://localhost:8088"
VERSION_KEY = "io.modelcontextprotocol/protocolVersion"
CHALLENGE = f'Bearer resource_metadata="{METADATA}", scope="notes:read"'
REFUSED = f'Bearer error="invalid_token", scope="notes:read", resource_metadata="{METADATA}"'


def agent_token(signer, org_id=COMPANY_A, permissions=("notes:read", "notes:write"), audience=RESOURCE, drop=(), **extra) -> str:
    """Signed with the conftest `Signer`'s key and kid `k1`. Not `Signer.token`: that one fixes `aud` to `AUDIENCE` and has no `client_id`."""
    now = int(time.time())
    claims = {
        "iss": ISSUER, "aud": audience, "sub": "user-1", "org_id": org_id, "org_kind": "organization", "roles": [],
        "permissions": list(permissions), "scope": " ".join(permissions), "client_id": "client-1", "grant_id": "grant-1",
        "iat": now, "exp": now + 600,
    }
    claims.update(extra)
    for name in drop:
        claims.pop(name)
    return jwt.encode(claims, signer.key, algorithm="RS256", headers={"kid": "k1", "typ": "at+jwt"})


@pytest.fixture
def mcp_settings() -> Settings:
    return Settings(
        auth_issuer=ISSUER, auth_audience=AUDIENCE, auth_jwks_url=None, database_url="sqlite://",
        auth_mcp_resource=RESOURCE, mcp_allowed_origins=(ALLOWED,),
    )


@pytest.fixture
def mcp(mcp_settings, engine, auth, signer) -> TestClient:
    cache = JwksCache(JWKS_URL, fetch=lambda url, timeout: {"keys": [signer.jwk]})
    mcp_auth = AuthCore(ISSUER, RESOURCE, JWKS_URL, jwks_cache=cache)
    return TestClient(create_app(mcp_settings, engine=engine, auth=auth, mcp_auth=mcp_auth, migrate=False))


def call(client, method, params=None, *, token=None, version=CURRENT, request_id=1, extra=None, drop=()):
    """A request of the 2026-07-28 revision: the version in `_meta` and in the header, the method (and the tool) in headers too."""
    params = dict(params or {})
    params["_meta"] = {VERSION_KEY: version}
    body = {"jsonrpc": "2.0", "method": method, "params": params}
    if request_id is not None:
        body["id"] = request_id
    sent = {"Content-Type": "application/json", "MCP-Protocol-Version": version, "Mcp-Method": method}
    if method == "tools/call":
        sent["Mcp-Name"] = params.get("name", "")
    if token is not None:
        sent["Authorization"] = "Bearer " + token
    sent.update(extra or {})
    for name in drop:
        sent.pop(name, None)
    return client.post("/mcp", content=json.dumps(body), headers=sent)


def legacy(client, method, params=None, *, token, request_id=1, version=LEGACY):
    body = {"jsonrpc": "2.0", "method": method, "params": params or {}}
    if request_id is not None:
        body["id"] = request_id
    sent = {"Content-Type": "application/json", "Authorization": "Bearer " + token}
    if method != "initialize":
        sent["MCP-Protocol-Version"] = version
    return client.post("/mcp", content=json.dumps(body), headers=sent)


def structured(response) -> dict:
    result = response.json()["result"]
    assert result["isError"] is False
    assert json.loads(result["content"][0]["text"]) == result["structuredContent"]
    return result["structuredContent"]


def test_no_token_is_a_401_with_the_challenge(mcp):
    response = call(mcp, "tools/list")

    assert response.status_code == 401
    assert response.headers["www-authenticate"] == CHALLENGE
    assert response.content == b""
    assert response.headers["cache-control"] == "no-store"


def test_a_persons_token_is_refused_with_invalid_token(mcp, signer):
    response = call(mcp, "tools/list", extra=headers(signer))

    assert response.status_code == 401
    assert response.headers["www-authenticate"] == REFUSED


def test_a_persons_token_for_the_mcp_audience_is_refused_with_invalid_token(mcp, signer):
    # The audience is right; only the missing client_id makes it a person's token, so this test fails if the agent check is gone.
    response = call(mcp, "tools/list", token=agent_token(signer, drop=("client_id", "grant_id")))

    assert response.status_code == 401
    assert response.headers["www-authenticate"] == REFUSED


def test_a_token_for_another_resource_is_refused_with_invalid_token(mcp, signer):
    response = call(mcp, "tools/list", token=agent_token(signer, audience="http://localhost:8088/mcp-b"))

    assert response.status_code == 401
    assert response.headers["www-authenticate"] == REFUSED


def test_an_expired_token_is_refused_with_invalid_token(mcp, signer):
    now = int(time.time())
    response = call(mcp, "tools/list", token=agent_token(signer, iat=now - 1200, exp=now - 600))

    assert response.status_code == 401
    assert response.headers["www-authenticate"] == REFUSED


def test_a_garbage_token_is_refused_with_invalid_token(mcp):
    response = call(mcp, "tools/list", token="not-a-jwt")

    assert response.status_code == 401
    assert response.headers["www-authenticate"] == REFUSED


def test_a_request_that_sent_no_token_gets_no_error_attribute(mcp):
    for extra in (None, {"Authorization": "Basic dXNlcjpwYXNz"}):
        response = call(mcp, "tools/list", extra=extra)

        assert response.status_code == 401
        assert "error" not in response.headers["www-authenticate"]
        assert response.headers["www-authenticate"] == CHALLENGE


@pytest.mark.parametrize(
    "authorization, expected",
    [
        (["bearer abc"], REFUSED),
        (["Bearer abc", "Bearer def"], REFUSED),
        (["Basic dXNlcjpwYXNz", "Bearer abc"], REFUSED),
        (["Bearer"], CHALLENGE),
        (["Basic dXNlcjpwYXNz", "Basic dXNlcjpwYXNz"], CHALLENGE),
    ],
)
def test_the_error_attribute_follows_whether_a_bearer_credential_was_sent(mcp, authorization, expected):
    sent = [("Content-Type", "application/json"), ("MCP-Protocol-Version", CURRENT), ("Mcp-Method", "tools/list")]
    sent += [("Authorization", value) for value in authorization]
    body = json.dumps({"jsonrpc": "2.0", "id": 1, "method": "tools/list", "params": {"_meta": {VERSION_KEY: CURRENT}}})
    response = mcp.post("/mcp", content=body, headers=sent)

    assert response.status_code == 401
    assert response.headers["www-authenticate"] == expected


def test_the_metadata_is_the_document_of_the_spec(mcp):
    response = mcp.get("/.well-known/oauth-protected-resource/mcp")

    assert response.status_code == 200
    assert response.json() == {
        "resource": "http://localhost:8088/mcp",
        "authorization_servers": ["http://localhost:8088/auth"],
        "scopes_supported": ["notes:read", "notes:write"],
        "bearer_methods_supported": ["header"],
    }


def test_discover_names_both_revisions_and_the_tools_capability(mcp, signer):
    response = call(mcp, "server/discover", token=agent_token(signer))

    assert response.status_code == 200
    result = response.json()["result"]
    assert result["resultType"] == "complete"
    assert result["supportedVersions"] == [CURRENT, LEGACY, "2025-06-18"]
    assert result["capabilities"] == {"tools": {}}
    assert result["_meta"]["io.modelcontextprotocol/serverInfo"] == {"name": "notes", "version": "1.0.0"}
    assert isinstance(result["ttlMs"], int) and isinstance(result["cacheScope"], str)


def test_tools_list_names_both_tools(mcp, signer):
    response = call(mcp, "tools/list", token=agent_token(signer))

    result = response.json()["result"]
    assert [tool["name"] for tool in result["tools"]] == ["list_notes", "create_note"]
    assert result["resultType"] == "complete"


def test_list_notes_returns_the_notes_of_the_agents_company_only(mcp, signer):
    assert mcp.post("/api/notes", json={"text": "of A"}, headers=headers(signer, COMPANY_A)).status_code == 201
    assert mcp.post("/api/notes", json={"text": "of B"}, headers=headers(signer, COMPANY_B)).status_code == 201

    response = call(mcp, "tools/call", {"name": "list_notes", "arguments": {}}, token=agent_token(signer, COMPANY_A))

    assert response.status_code == 200
    assert [note["text"] for note in structured(response)["notes"]] == ["of A"]


def test_create_note_adds_a_note_under_the_person(mcp, signer):
    response = call(mcp, "tools/call", {"name": "create_note", "arguments": {"text": "from the agent"}}, token=agent_token(signer))

    note = structured(response)["note"]
    assert note["text"] == "from the agent" and note["author_sub"] == "user-1"
    listed = mcp.get("/api/notes", headers=headers(signer, COMPANY_A)).json()
    assert [n["text"] for n in listed] == ["from the agent"]


def test_create_note_with_a_bad_text_is_a_tool_error(mcp, signer):
    for arguments in ({"text": ""}, {"text": "x" * 1001}, {"text": 5}, {}, {"text": "ok", "more": 1}):
        response = call(mcp, "tools/call", {"name": "create_note", "arguments": arguments}, token=agent_token(signer))
        assert response.status_code == 200
        assert response.json()["result"]["isError"] is True
    assert mcp.get("/api/notes", headers=headers(signer, COMPANY_A)).json() == []


def test_a_missing_permission_is_403_insufficient_scope(mcp, signer):
    token = agent_token(signer, permissions=("notes:read",))

    response = call(mcp, "tools/call", {"name": "create_note", "arguments": {"text": "no"}}, token=token)

    assert response.status_code == 403
    assert response.headers["www-authenticate"] == f'Bearer error="insufficient_scope", scope="notes:write", resource_metadata="{METADATA}"'
    assert response.json() == {"error": "insufficient_scope"}


def test_an_unknown_tool_is_32602(mcp, signer):
    response = call(mcp, "tools/call", {"name": "drop_notes", "arguments": {}}, token=agent_token(signer))

    assert response.status_code == 200
    assert response.json()["error"]["code"] == -32602


@pytest.mark.parametrize("name", [["list_notes"], {"a": 1}, 7, None])
def test_a_tool_name_that_is_not_a_string_is_32602_on_the_older_revision(mcp, signer, name):
    response = legacy(mcp, "tools/call", {"name": name, "arguments": {}}, token=agent_token(signer))

    assert response.status_code == 200
    assert response.json()["error"]["code"] == -32602


def notes_of(mcp, signer) -> list:
    return structured(call(mcp, "tools/call", {"name": "list_notes", "arguments": {}}, token=agent_token(signer)))["notes"]


def test_a_message_without_an_id_does_not_run_on_the_older_revision(mcp, signer):
    before = len(notes_of(mcp, signer))

    response = legacy(mcp, "tools/call", {"name": "create_note", "arguments": {"text": "no id"}}, token=agent_token(signer), request_id=None)

    assert response.status_code == 202
    assert response.content == b""
    assert len(notes_of(mcp, signer)) == before


@pytest.mark.parametrize("bad_id", [{"x": 1}, 1.5, True, ["a"]])
@pytest.mark.parametrize("revision", ["older", "current"])
def test_an_id_that_is_not_a_string_or_number_is_32600_and_runs_nothing(mcp, signer, bad_id, revision):
    before = len(notes_of(mcp, signer))
    params = {"name": "create_note", "arguments": {"text": "bad id"}}

    response = (
        legacy(mcp, "tools/call", params, token=agent_token(signer), request_id=bad_id)
        if revision == "older"
        else call(mcp, "tools/call", params, token=agent_token(signer), request_id=bad_id)
    )

    assert response.status_code == 400
    assert response.json()["error"]["code"] == -32600
    assert response.json()["id"] is None
    assert len(notes_of(mcp, signer)) == before


def test_an_id_that_is_null_runs_nothing_and_is_32600(mcp, signer):
    before = len(notes_of(mcp, signer))
    body = {"jsonrpc": "2.0", "id": None, "method": "tools/call", "params": {"name": "create_note", "arguments": {"text": "null id"}}}
    sent = {"Content-Type": "application/json", "Authorization": "Bearer " + agent_token(signer)}

    older = mcp.post("/mcp", content=json.dumps(body), headers=sent)
    body["params"]["_meta"] = {VERSION_KEY: CURRENT}
    current = mcp.post("/mcp", content=json.dumps(body), headers={**sent, "MCP-Protocol-Version": CURRENT, "Mcp-Method": "tools/call", "Mcp-Name": "create_note"})

    for response in (older, current):
        assert response.status_code == 400
        assert response.json()["error"]["code"] == -32600
    assert len(notes_of(mcp, signer)) == before


def test_a_foreign_origin_is_refused_before_the_token(mcp):
    response = call(mcp, "tools/list", extra={"Origin": "http://evil.example"})

    assert response.status_code == 403
    assert response.json() == {"error": "forbidden_origin"}
    assert "access-control-allow-origin" not in response.headers


@pytest.mark.parametrize("origin", ["null", "http://localhost:8088.evil.example", "HTTP://LOCALHOST:8088"])
def test_an_origin_that_only_looks_allowed_is_refused(mcp, signer, origin):
    assert call(mcp, "tools/list", token=agent_token(signer), extra={"Origin": origin}).status_code == 403


def test_an_allowed_origin_gets_cors_and_never_credentials(mcp, signer):
    preflight = mcp.options("/mcp", headers={"Origin": ALLOWED, "Access-Control-Request-Method": "POST"})
    response = call(mcp, "tools/list", extra={"Origin": ALLOWED})

    assert preflight.status_code == 204
    assert preflight.headers["access-control-allow-origin"] == ALLOWED
    assert preflight.headers["access-control-allow-methods"] == "POST, OPTIONS"
    assert "mcp-method" in preflight.headers["access-control-allow-headers"].lower()
    assert response.status_code == 401
    assert response.headers["access-control-allow-origin"] == ALLOWED
    assert response.headers["access-control-expose-headers"] == "WWW-Authenticate"
    assert "Origin" in response.headers["vary"]
    for answer in (preflight, response):
        assert "access-control-allow-credentials" not in answer.headers


def test_no_origin_passes(mcp, signer):
    response = call(mcp, "tools/list", token=agent_token(signer))

    assert response.status_code == 200
    assert "access-control-allow-origin" not in response.headers


@pytest.mark.parametrize(
    "extra, drop",
    [
        ({}, ("Mcp-Method",)),
        ({"Mcp-Method": "tools/list"}, ()),
        ({"MCP-Protocol-Version": LEGACY}, ()),
        ({}, ("MCP-Protocol-Version",)),
        ({}, ("Mcp-Name",)),
        ({"Mcp-Name": "create_note"}, ()),
        ({"Mcp-Name": "=?base64?bm90IGJhc2U2NA?="}, ()),
    ],
)
def test_a_header_that_does_not_match_the_body_is_32020(mcp, signer, extra, drop):
    response = call(mcp, "tools/call", {"name": "list_notes", "arguments": {}}, token=agent_token(signer), extra=extra, drop=drop)

    assert response.status_code == 400
    assert response.json()["error"]["code"] == -32020


def test_a_base64_tool_name_is_decoded(mcp, signer):
    encoded = "=?base64?" + base64.b64encode(b"list_notes").decode() + "?="

    response = call(mcp, "tools/call", {"name": "list_notes", "arguments": {}}, token=agent_token(signer), extra={"Mcp-Name": encoded})

    assert response.status_code == 200


def test_an_unsupported_version_is_32022(mcp, signer):
    response = call(mcp, "tools/list", token=agent_token(signer), version="2099-01-01")

    assert response.status_code == 400
    error = response.json()["error"]
    assert error["code"] == -32022
    assert error["data"] == {"supported": [CURRENT, LEGACY, "2025-06-18"], "requested": "2099-01-01"}


def test_an_unknown_method_is_404_32601(mcp, signer):
    response = call(mcp, "resources/list", token=agent_token(signer))

    assert response.status_code == 404
    assert response.json()["error"]["code"] == -32601


def test_a_notification_is_202(mcp, signer):
    response = call(mcp, "notifications/cancelled", token=agent_token(signer), request_id=None)

    assert response.status_code == 202
    assert response.content == b""


@pytest.mark.parametrize("raw, code", [(b"{", -32700), (b"[]", -32600), (b'{"jsonrpc":"2.0","id":1}', -32600), (b"x" * 17000, -32700)])
def test_a_broken_body_is_a_json_rpc_error(mcp, signer, raw, code):
    sent = {"Content-Type": "application/json", "Authorization": "Bearer " + agent_token(signer)}

    response = mcp.post("/mcp", content=raw, headers=sent)

    assert response.status_code == 400
    assert response.json()["error"]["code"] == code


def test_the_older_revision_initializes_and_calls_without_a_session(mcp, signer):
    token = agent_token(signer)

    started = legacy(mcp, "initialize", {"protocolVersion": LEGACY, "capabilities": {}, "clientInfo": {"name": "t", "version": "1"}}, token=token)
    initialized = legacy(mcp, "notifications/initialized", token=token, request_id=None)
    listed = legacy(mcp, "tools/list", token=token)
    called = legacy(mcp, "tools/call", {"name": "list_notes", "arguments": {}}, token=token)

    assert started.json()["result"] == {"protocolVersion": LEGACY, "capabilities": {"tools": {}}, "serverInfo": {"name": "notes", "version": "1.0.0"}}
    assert "mcp-session-id" not in started.headers
    assert initialized.status_code == 202
    assert [tool["name"] for tool in listed.json()["result"]["tools"]] == ["list_notes", "create_note"]
    assert structured(called) == {"notes": []}


def test_the_older_revision_refuses_a_version_header_it_does_not_serve(mcp, signer):
    response = legacy(mcp, "tools/list", token=agent_token(signer), version="2024-11-05")

    assert response.status_code == 400
    assert response.json()["error"]["code"] == -32022


@pytest.mark.parametrize("method", ["GET", "DELETE"])
def test_get_and_delete_are_405(mcp, signer, method):
    response = mcp.request(method, "/mcp", headers={"Authorization": "Bearer " + agent_token(signer)})

    assert response.status_code == 405
    assert response.headers["allow"] == "POST"


def test_the_notes_api_refuses_an_agents_token(mcp, signer):
    """The agent's token is for /mcp only: with the MCP audience it fails the audience check of /api, and with the notes audience it is
    still an agent's, which /api does not take."""
    for audience in (RESOURCE, AUDIENCE):
        token = agent_token(signer, audience=audience)
        response = mcp.get("/api/notes", headers={"Authorization": "Bearer " + token})
        assert response.status_code == 401
        assert response.headers["www-authenticate"] == "Bearer"


def test_without_a_resource_there_is_no_mcp(client, signer):
    assert client.post("/mcp", json={}, headers={"Authorization": "Bearer " + agent_token(signer)}).status_code == 404
    assert client.get("/.well-known/oauth-protected-resource/mcp").status_code == 404


def test_the_settings_read_the_mcp_variables():
    env = {"AUTH_ISSUER": ISSUER, "AUTH_AUDIENCE": AUDIENCE, "DATABASE_URL": "sqlite://"}

    assert Settings.from_env(env).auth_mcp_resource is None
    assert Settings.from_env(env).mcp_allowed_origins == ()
    full = Settings.from_env({**env, "AUTH_MCP_RESOURCE": RESOURCE, "MCP_ALLOWED_ORIGINS": " http://a.test ,http://b.test,, "})
    assert full.auth_mcp_resource == RESOURCE
    assert full.mcp_allowed_origins == ("http://a.test", "http://b.test")
