from dataclasses import dataclass, field
from datetime import datetime


@dataclass(frozen=True, slots=True)
class Principal:
    """The caller of a request: who, in which space, with what rights.

    `org_kind` is "organization" for a member of a company and "personal" for a private account, whose space nobody else can join
    (Auth-Core spec 0010). A token of an Auth-Core before that has no such claim, and is a company member's.

    `kind` is "person" for an access token and "key" for an API key of a program (spec 0020). For a key, `sub` and `key_id` are
    the key id, `org_id` is its company, `roles` is empty, `permissions` are those Auth-Core granted it, and `expires_at` is
    when it stops working (aware, UTC). The three are keyword-only, so that code that builds a `Principal` by position keeps
    working: the positional order stays sub, org_id, roles, permissions, org_kind.

    `kind` is "agent" for the access token of an agent that a person connected (spec 0023): `sub` is that person, `org_id` the
    company they chose, `roles` empty, `permissions` those granted to the agent, `client_id` the agent's client and `grant_id` the
    grant a person or an admin can disconnect. Both are keyword-only, like `kind`.
    """

    sub: str
    org_id: str
    roles: tuple[str, ...]
    permissions: frozenset[str]
    kind: str = field(default="person", kw_only=True)
    key_id: str | None = field(default=None, kw_only=True)
    expires_at: datetime | None = field(default=None, kw_only=True)
    client_id: str | None = field(default=None, kw_only=True)
    grant_id: str | None = field(default=None, kw_only=True)
    org_kind: str = "organization"

    @property
    def is_key(self) -> bool:
        return self.kind == "key"

    @property
    def is_agent(self) -> bool:
        return self.kind == "agent"
