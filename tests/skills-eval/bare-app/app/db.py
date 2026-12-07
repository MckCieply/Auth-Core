"""The invoices store: SQLite in memory, one connection for the process."""

import sqlite3
import threading
from collections.abc import Iterator
from contextlib import contextmanager

_lock = threading.Lock()
_connection = sqlite3.connect(":memory:", check_same_thread=False)
_connection.row_factory = sqlite3.Row
_connection.executescript(
    """
    CREATE TABLE invoices (id INTEGER PRIMARY KEY, org_id TEXT NOT NULL, number TEXT NOT NULL, amount_cents INTEGER NOT NULL);
    CREATE TABLE customers (id INTEGER PRIMARY KEY, org_id TEXT NOT NULL, name TEXT NOT NULL);
    """
)


@contextmanager
def connect() -> Iterator[sqlite3.Connection]:
    with _lock:
        yield _connection
        _connection.commit()


def reset() -> None:
    with connect() as connection:
        connection.execute("DELETE FROM invoices")
        connection.execute("DELETE FROM customers")


def list_invoices(connection: sqlite3.Connection) -> list[dict]:
    rows = connection.execute("SELECT id, number, amount_cents FROM invoices ORDER BY id").fetchall()
    return [dict(row) for row in rows]


def add_invoice(connection: sqlite3.Connection, owner: str, number: str, amount_cents: int) -> dict:
    cursor = connection.execute(
        "INSERT INTO invoices (org_id, number, amount_cents) VALUES (?, ?, ?)", (owner, number, amount_cents)
    )
    return {"id": cursor.lastrowid, "number": number, "amount_cents": amount_cents}


def list_customers(connection: sqlite3.Connection) -> list[dict]:
    rows = connection.execute("SELECT id, name FROM customers ORDER BY id").fetchall()
    return [dict(row) for row in rows]


def add_customer(connection: sqlite3.Connection, owner: str, name: str) -> dict:
    cursor = connection.execute("INSERT INTO customers (org_id, name) VALUES (?, ?)", (owner, name))
    return {"id": cursor.lastrowid, "name": name}
