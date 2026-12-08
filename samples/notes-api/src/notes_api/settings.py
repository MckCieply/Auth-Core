import os
from collections.abc import Mapping
from dataclasses import dataclass, field


@dataclass(frozen=True)
class Settings:
    """What the service is told by its environment."""

    auth_issuer: str  # the `iss` of the tokens, e.g. http://localhost:8088/auth
    auth_audience: str  # their `aud`
    auth_jwks_url: str | None  # where the keys are; unset means issuer + /.well-known/jwks.json
    database_url: str = field(repr=False)  # it holds the password: whatever prints the settings must not print it
    # API keys of programs (Auth-Core spec 0020). Both unset: the service takes people's tokens only.
    auth_api_keys_verifier_secret: str | None = field(default=None, repr=False)  # a secret: never printed
    auth_key_verify_url: str | None = None  # Auth-Core's POST /auth/keys/verify; unset means issuer + /keys/verify
    # MCP (Auth-Core spec 0023). Unset: the service has no /mcp and no metadata document.
    auth_mcp_resource: str | None = None  # the MCP server's canonical URI: the `aud` of agent tokens, as Auth:Mcp:Resources lists it
    mcp_allowed_origins: tuple[str, ...] = ()  # the browser origins that may call /mcp; any other Origin is a 403

    @classmethod
    def from_env(cls, env: Mapping[str, str] = os.environ) -> "Settings":
        def required(name: str) -> str:
            value = env.get(name, "").strip()
            if not value:
                raise RuntimeError(f"the environment variable {name} must be set")
            return value

        def optional(name: str) -> str | None:
            return env.get(name, "").strip() or None

        def listed(name: str) -> tuple[str, ...]:
            return tuple(part.strip() for part in env.get(name, "").split(",") if part.strip())

        return cls(
            auth_issuer=required("AUTH_ISSUER"),
            auth_audience=required("AUTH_AUDIENCE"),
            auth_jwks_url=optional("AUTH_JWKS_URL"),
            database_url=required("DATABASE_URL"),
            auth_api_keys_verifier_secret=optional("AUTH_API_KEYS_VERIFIER_SECRET"),
            auth_key_verify_url=optional("AUTH_KEY_VERIFY_URL"),
            auth_mcp_resource=optional("AUTH_MCP_RESOURCE"),
            mcp_allowed_origins=listed("MCP_ALLOWED_ORIGINS"),
        )
