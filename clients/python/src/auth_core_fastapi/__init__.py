"""Auth-Core access tokens in a FastAPI backend, and API keys of programs (spec 0020).

    auth = AuthCore(issuer=..., audience=..., jwks_url=...)
    auth.install(app)

    @app.post("/api/notes")
    def add(user: Principal = Depends(auth.require_permission("notes:write"))): ...

    # API keys too: AuthCore(..., key_verify_url=..., key_verifier_secret=...) and
    # Depends(auth.require_permission("notes:read", allow_keys=True))

    # An MCP server (spec 0023): AuthCore(issuer=..., audience=<the server's resource>) and Depends(auth.current_agent), or
    # Depends(auth.require_permission("notes:read", allow_agents=True)); protected_resource_metadata() and bearer_challenge().
"""

from ._core import AuthCore
from ._errors import AuthError
from ._jwks import JwksCache
from ._keys import KeyCache
from ._mcp import bearer_challenge, protected_resource_metadata
from ._principal import Principal

__version__ = "0.3.0"

__all__ = [
    "AuthCore",
    "AuthError",
    "JwksCache",
    "KeyCache",
    "Principal",
    "__version__",
    "bearer_challenge",
    "protected_resource_metadata",
]
