"""Spec 0020, Sample backend: a program's API key on the notes routes, against a stand-in for POST /auth/keys/verify.

GET /api/notes, GET /api/notes/{id} and POST /api/notes take keys; DELETE /api/me and DELETE /api/org stay people only
(criteria 18 and 24)."""

import re
from pathlib import Path

from fastapi.testclient import TestClient
from sqlalchemy import func, select
from sqlalchemy.orm import Session

from conftest import AUDIENCE, COMPANY_A, COMPANY_B, END_CLIENT, ISSUER, VERIFIER, headers, key_headers
from notes_api.app import create_app
from notes_api.db import Note
from notes_api.settings import Settings

SAMPLE = Path(__file__).resolve().parent.parent
READER = ("notes:read",)
WRITER = ("notes:read", "notes:write")


def add_as_person(client, signer, org_id, text):
    response = client.post("/api/notes", json={"text": text}, headers=headers(signer, org_id=org_id))
    assert response.status_code == 201
    return response.json()


def count_notes(engine) -> int:
    with Session(engine) as session:
        return session.scalar(select(func.count()).select_from(Note))


# --- what a key reaches ---------------------------------------------------------------------------------------------------


def test_a_key_lists_the_notes_of_its_company_only(key_client, signer, verify):
    mine = add_as_person(key_client, signer, COMPANY_A, "of A")
    add_as_person(key_client, signer, COMPANY_B, "of B")
    key, _ = verify.issue(COMPANY_A, READER)

    response = key_client.get("/api/notes", headers=key_headers(key))

    assert response.status_code == 200
    assert [note["id"] for note in response.json()] == [mine["id"]]


def test_a_key_reads_a_note_of_its_company_and_another_company_s_note_is_a_404(key_client, signer, verify):
    mine = add_as_person(key_client, signer, COMPANY_A, "of A")
    theirs = add_as_person(key_client, signer, COMPANY_B, "of B")
    key, _ = verify.issue(COMPANY_A, READER)

    assert key_client.get(f"/api/notes/{mine['id']}", headers=key_headers(key)).json()["text"] == "of A"
    refused = key_client.get(f"/api/notes/{theirs['id']}", headers=key_headers(key))
    assert (refused.status_code, refused.json()) == (404, {"error": "not_found"})


def test_a_key_with_notes_write_adds_a_note_under_its_company_and_its_key_id(key_client, verify):
    key, key_id = verify.issue(COMPANY_B, WRITER)

    response = key_client.post("/api/notes", json={"text": "from a program", "org_id": COMPANY_A}, headers=key_headers(key))

    assert response.status_code == 201
    assert response.json()["author_sub"] == key_id  # the key id goes where a person's sub would go
    listed = key_client.get("/api/notes", headers=key_headers(key)).json()
    assert [note["text"] for note in listed] == ["from a program"]  # stored under the key's company, whatever the body says


def test_a_key_without_notes_write_cannot_add_a_note(key_client, engine, verify):
    key, _ = verify.issue(COMPANY_A, READER)

    response = key_client.post("/api/notes", json={"text": "x"}, headers=key_headers(key))

    assert (response.status_code, response.json()) == (403, {"error": "forbidden"})
    assert count_notes(engine) == 0


def test_a_key_on_the_people_only_endpoints_is_a_401_and_auth_core_is_not_asked(key_client, signer, engine, verify):
    add_as_person(key_client, signer, COMPANY_A, "of A")
    key, _ = verify.issue(COMPANY_A, WRITER)

    for path in ("/api/me", "/api/org"):
        response = key_client.delete(path, headers=key_headers(key))
        assert response.status_code == 401, path
        assert response.content == b""
        assert response.headers["www-authenticate"] == "Bearer"

    assert verify.requests == []
    assert count_notes(engine) == 1


def test_a_key_auth_core_does_not_know_is_the_401_of_an_invalid_token(key_client, verify):
    key, _ = verify.issue(COMPANY_A, READER)
    del verify.answers[key]  # revoked, expired or never issued: Auth-Core answers active: false alike

    response = key_client.get("/api/notes", headers=key_headers(key))

    assert response.status_code == 401
    assert response.content == b""
    assert response.headers["www-authenticate"] == "Bearer"


def test_the_service_sends_the_verifier_and_the_end_client_s_address(key_client, verify):
    key, _ = verify.issue(COMPANY_A, READER)

    key_client.get("/api/notes", headers=key_headers(key))

    sent_headers, sent_body = verify.requests[0]
    assert sent_headers["auth-core-verifier"] == VERIFIER
    assert sent_body == {"key": key, "client_ip": END_CLIENT[0]}


def test_a_person_s_token_works_on_every_route_as_before_and_auth_core_is_not_asked(key_client, signer, verify):
    note = add_as_person(key_client, signer, COMPANY_A, "of A")

    assert key_client.get("/api/notes", headers=headers(signer)).status_code == 200
    assert key_client.get(f"/api/notes/{note['id']}", headers=headers(signer)).status_code == 200
    assert verify.requests == []


# --- the settings and the wiring ------------------------------------------------------------------------------------------


def test_the_settings_read_the_two_key_variables_and_never_print_the_secret():
    settings = Settings.from_env({
        "AUTH_ISSUER": "i", "AUTH_AUDIENCE": "a", "DATABASE_URL": "d",
        "AUTH_KEY_VERIFY_URL": " http://auth:8080/auth/keys/verify ", "AUTH_API_KEYS_VERIFIER_SECRET": VERIFIER,
    })

    assert settings.auth_key_verify_url == "http://auth:8080/auth/keys/verify"
    assert settings.auth_api_keys_verifier_secret == VERIFIER
    assert VERIFIER not in repr(settings)


def test_blank_key_variables_are_not_set():
    settings = Settings.from_env(
        {"AUTH_ISSUER": "i", "AUTH_AUDIENCE": "a", "DATABASE_URL": "d", "AUTH_KEY_VERIFY_URL": " ", "AUTH_API_KEYS_VERIFIER_SECRET": ""}
    )

    assert settings.auth_key_verify_url is None
    assert settings.auth_api_keys_verifier_secret is None


def test_the_service_built_from_its_settings_takes_keys(engine, verify):
    settings = Settings(
        auth_issuer=ISSUER, auth_audience=AUDIENCE, auth_jwks_url=None, database_url="sqlite://",
        auth_api_keys_verifier_secret=VERIFIER, auth_key_verify_url=verify.url,
    )
    client = TestClient(create_app(settings, engine=engine, migrate=False), client=END_CLIENT)
    key, _ = verify.issue(COMPANY_A, READER)

    response = client.get("/api/notes", headers=key_headers(key))

    assert response.status_code == 200
    assert len(verify.requests) == 1


def test_the_service_without_the_secret_refuses_keys_and_asks_nobody(settings, engine, verify):
    client = TestClient(create_app(settings, engine=engine, migrate=False), client=END_CLIENT)
    key, _ = verify.issue(COMPANY_A, READER)

    assert client.get("/api/notes", headers=key_headers(key)).status_code == 401
    assert verify.requests == []


# --- the files of the image and of the overlay ----------------------------------------------------------------------------


def test_uvicorn_takes_the_client_address_from_the_proxy_only():
    dockerfile = (SAMPLE / "Dockerfile").read_text(encoding="utf-8")
    compose = (SAMPLE / "compose.yml").read_text(encoding="utf-8")

    command = re.search(r"^CMD (\[.*\])$", dockerfile, re.MULTILINE)
    assert command and '"--proxy-headers"' in command.group(1)
    assert "FORWARDED_ALLOW_IPS: ${NOTES_PROXY_IP:-10.250.2.10}" in compose  # the proxy's one address, as Auth-Core trusts it


def test_the_overlay_gives_the_sample_the_verify_address_and_the_secret():
    compose = (SAMPLE / "compose.yml").read_text(encoding="utf-8")

    assert "AUTH_KEY_VERIFY_URL: http://auth:8080/auth/keys/verify" in compose
    assert "AUTH_API_KEYS_VERIFIER_SECRET: ${AUTH_API_KEYS_VERIFIER_SECRET:?" in compose


def test_the_manifest_turns_keys_on():
    manifest = (SAMPLE / "auth.yaml").read_text(encoding="utf-8")

    assert "\napi_keys:\n  enabled: true\n" in manifest
    assert "\n# api_keys " in manifest
