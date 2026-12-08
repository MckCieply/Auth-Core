import logging
import re
from collections.abc import Callable
from urllib.parse import urlsplit

from fastapi import Depends, FastAPI, Request

from ._errors import AuthError, handle_auth_error
from ._jwks import JwksCache, KeysUnavailable, KeyUnknown
from ._keys import KEY_PREFIX, REFUSALS_PER_MINUTE, KeyCache, KeyCheckUnavailable, KeyLimited, KeyRefused, KeyVerifier
from ._principal import Principal
from ._verify import TokenRejected, bearer_token, verify_token

log = logging.getLogger(__name__)

_HEADER_VALUE = re.compile(r"[!-~]+")  # printable ASCII without spaces: what Auth-Core takes as a verifier secret


class AuthCore:
    """One per product, created at startup. Creating it makes no network call.

    `issuer` must equal the `iss` of the tokens, `audience` their `aud`. `jwks_url` defaults to
    `issuer + "/.well-known/jwks.json"`; a backend that reaches Auth-Core over an internal network sets it.
    Use HTTPS or an address on a network you trust: whoever controls that address controls who is let in.

    `jwks_cache` replaces the key cache: a test hands in `JwksCache(url, fetch=...)` that serves keys made in the test.

    API keys of programs (spec 0020) are taken only when `key_verifier_secret` is given: the value of
    `Auth:ApiKeys:VerifierSecret` of Auth-Core. `key_verify_url` defaults to `issuer + "/keys/verify"`; set it to Auth-Core's
    internal address. `key_cache` replaces the answer cache (a test hands in `KeyCache(clock=...)`), and
    `key_refusals_per_minute` is the package's own limit of refused keys per client (10, as Auth-Core's).
    """

    def __init__(
        self,
        issuer: str,
        audience: str,
        jwks_url: str | None = None,
        *,
        jwks_cache: JwksCache | None = None,
        key_verify_url: str | None = None,
        key_verifier_secret: str | None = None,
        key_cache: KeyCache | None = None,
        key_refusals_per_minute: int = REFUSALS_PER_MINUTE,
    ) -> None:
        if not issuer or not audience:
            raise ValueError("issuer and audience must not be empty")
        url = jwks_url or issuer.rstrip("/") + "/.well-known/jwks.json"
        if urlsplit(url).scheme not in ("http", "https"):
            raise ValueError("jwks_url must be an http or https URL")
        self._issuer = issuer
        self._audience = audience
        self._keys = jwks_cache if jwks_cache is not None else JwksCache(url)
        self._key_verifier = _key_verifier(issuer, key_verify_url, key_verifier_secret, key_cache, key_refusals_per_minute)

    def install(self, app: FastAPI) -> None:
        """Make the 401, 403, 429 and 503 of the dependencies the responses of the contract."""
        app.add_exception_handler(AuthError, handle_auth_error)

    def current_user(self, request: Request) -> Principal:
        """FastAPI dependency: the person calling, or 401, or 503 when the key cannot be had.

        People only: an API key is a 401 here, and Auth-Core is not called. A route that takes keys uses `current_caller` or
        `require_permission(..., allow_keys=True)`. A plain `def`, so FastAPI runs it in its thread pool: fetching the keys
        never blocks the event loop.
        """
        return self._person(self._bearer(request))

    def current_caller(self, request: Request) -> Principal:
        """FastAPI dependency: the person or, when keys are configured, the program calling; or 401, 429 or 503.

        A plain `def` too: checking a key with Auth-Core blocks a thread of the pool, never the event loop.
        """
        token = self._bearer(request)
        if self._key_verifier is None or not token.startswith(KEY_PREFIX):
            return self._person(token)
        return self._program(token, request)

    def current_agent(self, request: Request) -> Principal:
        """FastAPI dependency: the agent calling (spec 0023), or 401, or 503 when the key cannot be had.

        Agents only: a person's token is a 401 here, and so is an API key. An MCP server builds its `AuthCore` with its resource
        as the audience and uses this. A plain `def`, as `current_user`.
        """
        return self._agent(self._bearer(request))

    def caller(self, allow_keys: bool = False, allow_agents: bool = False) -> Callable[[Request], Principal]:
        """A FastAPI dependency for the callers asked for: a person always; an API key with `allow_keys=True` (when keys are
        configured); an agent with `allow_agents=True`.

        The choice is made here, when the route is declared, and never by the request: a dependency's own parameters are filled from
        the query string, so `current_caller` takes no switch (plan 0023, M15).
        """

        def dependency(request: Request) -> Principal:
            token = self._bearer(request)
            if allow_keys and self._key_verifier is not None and token.startswith(KEY_PREFIX):
                return self._program(token, request)
            principal = self._verified(token)
            if principal.is_agent and not allow_agents:
                log.debug("token rejected: an agent's token on a route that does not take agents")
                raise AuthError(401)
            return principal

        return dependency

    def require_permission(
        self, permission: str, allow_keys: bool = False, allow_agents: bool = False
    ) -> Callable[..., Principal]:
        """FastAPI dependency: the caller, if it holds `permission`; else 401 or 403 (or 429 or 503 for a key).

        A person's token is read only; Auth-Core is never called for it. With `allow_keys=True` the caller may also be an
        API key, when keys are configured: Auth-Core checks it, and its answer is kept for up to 30 seconds. With
        `allow_agents=True` it may also be an agent (spec 0023); its permissions are those granted to it.
        """
        if not permission:
            raise ValueError("permission must not be empty")
        caller = self.caller(allow_keys, allow_agents)

        async def dependency(user: Principal = Depends(caller)) -> Principal:
            if permission not in user.permissions:
                log.debug("permission refused")
                raise AuthError(403, "forbidden")
            return user

        return dependency

    def _bearer(self, request: Request) -> str:
        try:
            return bearer_token(request.headers.getlist("authorization"))
        except TokenRejected as rejected:
            log.debug("token rejected: %s", rejected.reason)
            raise AuthError(401) from None

    def _person(self, token: str) -> Principal:
        principal = self._verified(token)
        if principal.is_agent:
            log.debug("token rejected: an agent's token where a person is wanted")
            raise AuthError(401)
        return principal

    def _agent(self, token: str) -> Principal:
        principal = self._verified(token)
        if not principal.is_agent:
            log.debug("token rejected: a person's token where an agent is wanted")
            raise AuthError(401)
        return principal

    def _verified(self, token: str) -> Principal:
        try:
            if token.startswith(KEY_PREFIX):
                raise TokenRejected("api_key")  # not where keys are taken: refused, and Auth-Core is not called
            return verify_token(token, self._keys, self._issuer, self._audience)
        except TokenRejected as rejected:
            log.debug("token rejected: %s", rejected.reason)
            raise AuthError(401) from None
        except KeyUnknown:
            log.debug("token rejected: the key is not in the key set")
            raise AuthError(401) from None
        except KeysUnavailable:
            log.debug("token not checked: the key is not held and the key set cannot be fetched")
            raise AuthError(503, "auth_unavailable") from None

    def _program(self, key: str, request: Request) -> Principal:
        assert self._key_verifier is not None
        client = request.client
        try:
            answer = self._key_verifier.verify(key, client.host if client is not None else None)
        except KeyRefused as refused:
            log.debug("api key refused: %s", refused.reason)
            raise AuthError(401) from None
        except KeyLimited as limited:
            log.debug("api key not checked: the client is over the refusal limit")
            raise AuthError(429, "too_many_requests", headers={"Retry-After": str(limited.retry_after)}) from None
        except KeyCheckUnavailable as unavailable:
            log.debug("api key not checked: %s", unavailable.reason)
            raise AuthError(503, "auth_unavailable") from None
        return Principal(
            sub=answer.key_id,
            org_id=answer.org_id,
            roles=(),
            permissions=frozenset(answer.permissions),
            org_kind="organization",
            kind="key",
            key_id=answer.key_id,
            expires_at=answer.expires_at,
        )


def _key_verifier(
    issuer: str, url: str | None, secret: str | None, cache: KeyCache | None, refusals_per_minute: int
) -> KeyVerifier | None:
    if isinstance(refusals_per_minute, bool) or not isinstance(refusals_per_minute, int) or refusals_per_minute < 1:
        raise ValueError("key_refusals_per_minute must be a whole number of at least 1")
    if secret is None or secret == "":
        if url is not None or cache is not None:
            raise ValueError("key_verify_url and key_cache need key_verifier_secret")
        return None
    if not isinstance(secret, str) or not _HEADER_VALUE.fullmatch(secret):
        raise ValueError("key_verifier_secret must be printable ASCII without spaces")  # the value is never repeated
    url = url or issuer.rstrip("/") + "/keys/verify"
    if urlsplit(url).scheme not in ("http", "https"):
        raise ValueError("key_verify_url must be an http or https URL")
    return KeyVerifier(url, secret, cache if cache is not None else KeyCache(), refusals_per_minute)
