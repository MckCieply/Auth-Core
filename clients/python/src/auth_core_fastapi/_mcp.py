"""Two helpers for a backend that is an MCP server (Auth-Core spec 0023): its protected resource metadata (RFC 9728) and the
`WWW-Authenticate` value of its 401 and 403 (MCP authorization 2026-07-28)."""

import re
from collections.abc import Iterable

# A value inside a quoted string of the header: printable ASCII without the quote and the backslash, so it needs no escaping.
_UNSAFE = re.compile(r'[^ -~]|["\\]')


def protected_resource_metadata(resource: str, issuer: str, scopes: Iterable[str]) -> dict:
    """The document an MCP server serves at /.well-known/oauth-protected-resource<path of the resource>.

    `resource` is the server's canonical URI, the audience of its agent tokens; `issuer` is Auth-Core's `iss`; `scopes` are the
    permissions an agent may ask for. The token goes in the Authorization header only.
    """
    if not resource or not issuer:
        raise ValueError("resource and issuer must not be empty")
    return {
        "resource": resource,
        "authorization_servers": [issuer],
        "scopes_supported": list(scopes),
        "bearer_methods_supported": ["header"],
    }


def bearer_challenge(resource_metadata_url: str, scope: str, error: str | None = None) -> str:
    """The `WWW-Authenticate` value: without `error` for a 401 (no token, or a token refused), with `error="insufficient_scope"` and
    the permission that is missing for a 403."""
    for value in (resource_metadata_url, scope, "" if error is None else error):
        if _UNSAFE.search(value):
            raise ValueError("a challenge value must be printable ASCII without a quote or a backslash")
    if error is None:
        return f'Bearer resource_metadata="{resource_metadata_url}", scope="{scope}"'
    return f'Bearer error="{error}", scope="{scope}", resource_metadata="{resource_metadata_url}"'
