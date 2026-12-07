"""The invoices backend. It has no sign-in yet: every company's rows go to one owner."""

from fastapi import FastAPI
from pydantic import BaseModel

from . import db

app = FastAPI(title="Invoices")
OWNER = "default"


class NewInvoice(BaseModel):
    number: str
    amount_cents: int


@app.get("/api/v1/health")
def health() -> dict:
    return {"status": "ok"}


@app.get("/api/v1/invoices")
def invoices() -> list[dict]:
    with db.connect() as connection:
        return db.list_invoices(connection)


@app.post("/api/v1/invoices", status_code=201)
def create_invoice(body: NewInvoice) -> dict:
    with db.connect() as connection:
        return db.add_invoice(connection, OWNER, body.number, body.amount_cents)


@app.get("/api/v1/customers")
def customers() -> list[dict]:
    with db.connect() as connection:
        return db.list_customers(connection)
