from fastapi.testclient import TestClient

from app import db
from app.main import app

client = TestClient(app)


def setup_function() -> None:
    db.reset()


def test_health_is_public() -> None:
    assert client.get("/api/v1/health").json() == {"status": "ok"}


def test_an_invoice_is_listed_after_it_is_made() -> None:
    made = client.post("/api/v1/invoices", json={"number": "2026-001", "amount_cents": 12000})
    assert made.status_code == 201
    assert [row["number"] for row in client.get("/api/v1/invoices").json()] == ["2026-001"]


def test_customers_are_listed() -> None:
    with db.connect() as connection:
        db.add_customer(connection, "default", "First customer")
    assert [row["name"] for row in client.get("/api/v1/customers").json()] == ["First customer"]
