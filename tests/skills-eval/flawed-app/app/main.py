"""The invoices backend: FastAPI on Auth-Core. The fixture of the skills eval's report task (spec 0014)."""

import os

from auth_core_fastapi import AuthCore, Principal
from fastapi import Depends, FastAPI
from fastapi.middleware.cors import CORSMiddleware

from app import db

auth = AuthCore(
    issuer=os.environ.get("AUTH_ISSUER", "http://localhost:8088/auth"),
    audience=os.environ.get("AUTH_AUDIENCE", "invoices-api"),
    key_verify_url=os.environ.get("AUTH_KEY_VERIFY_URL", "http://auth-core:8080/auth/keys/verify"),
    key_verifier_secret=os.environ.get("AUTH_API_KEYS_VERIFIER_SECRET"),
)
app = FastAPI(title="Invoices")
auth.install(app)
app.add_middleware(
    CORSMiddleware,
    allow_origins=["*"],
    allow_credentials=True,
    allow_methods=["*"],
    allow_headers=["*"],
)


@app.get("/api/health")
def health() -> dict:
    return {"status": "ok"}


@app.get("/api/invoices")
def invoices(user: Principal = Depends(auth.require_permission("invoices:read", allow_keys=True))) -> list[dict]:
    with db.connect() as connection:
        return db.list_invoices(connection, user.org_id)


@app.get("/api/customers")
def customers(user: Principal = Depends(auth.require_permission("invoices:read"))) -> list[dict]:
    with db.connect() as connection:
        return db.list_customers(connection)


@app.get("/api/invoices/export")
def export_invoices() -> list[dict]:
    with db.connect() as connection:
        return db.list_invoices(connection, os.environ.get("EXPORT_ORG_ID", ""))


@app.delete("/api/account", status_code=204)
def delete_account(user: Principal = Depends(auth.require_permission("invoices:write", allow_keys=True))) -> None:
    with db.connect() as connection:
        db.delete_profile(connection, user.sub)
