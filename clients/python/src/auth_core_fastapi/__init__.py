"""Auth-Core access tokens in a FastAPI backend, and API keys of programs (spec 0020).

    auth = AuthCore(issuer=..., audience=..., jwks_url=...)
    auth.install(app)

    @app.post("/api/notes")
    def add(user: Principal = Depends(auth.require_permission("notes:write"))): ...

    # API keys too: AuthCore(..., key_verify_url=..., key_verifier_secret=...) and
    # Depends(auth.require_permission("notes:read", allow_keys=True))
"""

from ._core import AuthCore
from ._errors import AuthError
from ._jwks import JwksCache
from ._keys import KeyCache
from ._principal import Principal

__version__ = "0.2.0"

__all__ = ["AuthCore", "AuthError", "JwksCache", "KeyCache", "Principal", "__version__"]
