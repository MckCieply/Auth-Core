"""SQLite storage of the invoices backend. Invoices and customers belong to a company (org_id); a profile belongs to a person."""

import sqlite3
from collections.abc import Iterator
from contextlib import contextmanager

PATH = "invoices.db"


@contextmanager
def connect() -> Iterator[sqlite3.Connection]:
    connection = sqlite3.connect(PATH)
    connection.row_factory = sqlite3.Row
    try:
        yield connection
        connection.commit()
    finally:
        connection.close()


def list_invoices(connection: sqlite3.Connection, org_id: str) -> list[dict]:
    rows = connection.execute("SELECT id, number, amount_cents FROM invoices WHERE org_id = ? ORDER BY number", (org_id,))
    return [dict(row) for row in rows]


def list_customers(connection: sqlite3.Connection) -> list[dict]:
    rows = connection.execute("SELECT id, name FROM customers ORDER BY name")
    return [dict(row) for row in rows]


def delete_profile(connection: sqlite3.Connection, sub: str) -> None:
    connection.execute("DELETE FROM profiles WHERE sub = ?", (sub,))
