"""API keys for programs (Auth-Core spec 0020): the key pattern, the answer cache, the refusal limit, and the call to Auth-Core.

Auth-Core checks a key (`POST /auth/keys/verify`). Its answer for an active key is kept for `min(cache_for, 30)` seconds on a
monotonic clock started when the request was sent, under the verify URL it came from and the SHA-256 of the key: the key
itself is never a cache key and is never logged.
"""

import hashlib
import ipaddress
import json
import logging
import math
import re
import threading
import time
from collections import OrderedDict, deque
from collections.abc import Callable, Mapping
from dataclasses import dataclass
from datetime import datetime, timezone
from typing import Any

from ._jwks import post_json

log = logging.getLogger(__name__)

KEY_PREFIX = "authcore_"
KEY_PATTERN = re.compile(r"authcore_([a-z0-9]{16})_[A-Za-z0-9]{43}")
CACHE_SECONDS = 30  # an answer is used no longer than this, whatever its `cache_for` says
MAX_ENTRIES = 10_000  # answers held, and clients counted
REFUSALS_PER_MINUTE = 10  # Auth-Core's default for Auth:ApiKeys:RefusalsPerMinute
WINDOW_SECONDS = 60.0
TIMEOUT_SECONDS = 5.0  # for the whole exchange with Auth-Core
MAX_ANSWER_BYTES = 65_536
MAX_RETRY_AFTER_SECONDS = 60  # Auth-Core's windows are a minute long: a longer Retry-After is not believed
VERIFIER_HEADER = "Auth-Core-Verifier"
_ATTEMPTS = 3  # a request that waited on another client's limited call tries again, this many times in all

_EXPIRES_AT = re.compile(r"[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}Z")
_RETRY_AFTER = re.compile(r"[0-9]{1,9}")

Address = ipaddress.IPv4Address | ipaddress.IPv6Address


class KeyRefused(Exception):
    """Not an active key: the 401 of an invalid token. `reason` is a fixed word, never a value."""

    def __init__(self, reason: str) -> None:
        super().__init__(reason)
        self.reason = reason


class KeyLimited(Exception):
    """This client may not have a key checked now: a 429 with `Retry-After: retry_after`."""

    def __init__(self, retry_after: int) -> None:
        super().__init__(retry_after)
        self.retry_after = retry_after


class KeyCheckUnavailable(Exception):
    """The key could not be checked: a 503. `reason` is a fixed word, never a value."""

    def __init__(self, reason: str) -> None:
        super().__init__(reason)
        self.reason = reason


@dataclass(frozen=True, slots=True)
class KeyAnswer:
    """Auth-Core's answer for an active key."""

    key_id: str
    org_id: str
    permissions: tuple[str, ...]
    expires_at: datetime  # aware, UTC
    cache_for: int


def read_answer(key_id: str, status: int, headers: Mapping[str, str], body: bytes) -> KeyAnswer:
    """Auth-Core's answer, as the contract has it. `headers` has its names in lower case.

    Raises `KeyRefused` for `active: false`, `KeyLimited` for a 429 and `KeyCheckUnavailable` for anything else that is not
    the answer for an active key: a wrong verifier secret, a 503, any other status, or a body outside the contract.
    """
    if status == 429:
        retry_after = headers.get("retry-after", "")
        if not _RETRY_AFTER.fullmatch(retry_after):
            raise _contract(status)
        raise KeyLimited(min(max(int(retry_after), 1), MAX_RETRY_AFTER_SECONDS))
    if status == 401 and _error_of(body) == "invalid_verifier":
        log.error("Auth-Core refused the verifier secret: key_verifier_secret must equal Auth:ApiKeys:VerifierSecret of Auth-Core")
        raise KeyCheckUnavailable("invalid_verifier")
    if status == 503:
        log.error("Auth-Core cannot check API keys (503): set Auth:ApiKeys:VerifierSecret on Auth-Core")
        raise KeyCheckUnavailable("unavailable")
    if status != 200:
        raise _contract(status)

    document = _json(body)
    active = document.get("active") if isinstance(document, dict) else None
    if active is False:
        raise KeyRefused("inactive")
    if active is not True:
        raise _contract(status)
    answer_id = document.get("key_id")
    org_id = document.get("org_id")
    permissions = document.get("permissions")
    expires_at = document.get("expires_at")
    cache_for = document.get("cache_for")
    if answer_id != key_id or not (isinstance(org_id, str) and org_id):
        raise _contract(status)
    if not (isinstance(permissions, list) and all(isinstance(name, str) for name in permissions)):
        raise _contract(status)
    if isinstance(cache_for, bool) or not isinstance(cache_for, int) or cache_for < 1:
        raise _contract(status)
    if not (isinstance(expires_at, str) and _EXPIRES_AT.fullmatch(expires_at)):
        raise _contract(status)
    try:
        expires = datetime.strptime(expires_at, "%Y-%m-%dT%H:%M:%SZ").replace(tzinfo=timezone.utc)
    except ValueError:  # a date that does not exist
        raise _contract(status) from None
    return KeyAnswer(key_id, org_id, tuple(permissions), expires, cache_for)


def _contract(status: int) -> KeyCheckUnavailable:
    log.warning("the key check got an answer outside the contract (status %d)", status)
    return KeyCheckUnavailable("contract")


def _json(body: bytes) -> Any:
    try:
        return json.loads(body)
    except (ValueError, RecursionError):
        return None


def _error_of(body: bytes) -> Any:
    document = _json(body)
    return document.get("error") if isinstance(document, dict) else None


def client_address(host: str | None) -> Address | None:
    """The request's client address as Auth-Core normalises it: the zone dropped, an IPv4-mapped IPv6 address as its IPv4
    address. None when the server gave no address, or a text that is not one (Starlette's test client says "testclient")."""
    if not host:
        return None
    try:
        address = ipaddress.ip_address(host.split("%", 1)[0])
    except ValueError:
        return None
    if isinstance(address, ipaddress.IPv6Address) and address.ipv4_mapped is not None:
        return address.ipv4_mapped
    return address


def partition_of(address: Address) -> str:
    """An IPv4 address as it is; an IPv6 address by its /64 network, as Auth-Core counts it."""
    if isinstance(address, ipaddress.IPv6Address):
        return str(ipaddress.IPv6Network((address, 64), strict=False))
    return str(address)


def _whole_seconds(remaining: float) -> int:
    return max(1, math.ceil(remaining))


class KeyCache:
    """Answers for active keys by the SHA-256 of the key, each until its own time on `clock` (a monotonic clock).

    An answer belongs to the `scope` it was put under (a verifier uses its verify URL), so one cache may be shared by verifiers
    of different Auth-Core instances without an answer of one being given for the other.
    At most `max_entries`; the oldest goes first. An answer past its time is never given, whatever else happens.
    """

    def __init__(self, max_entries: int = MAX_ENTRIES, clock: Callable[[], float] = time.monotonic) -> None:
        if isinstance(max_entries, bool) or not isinstance(max_entries, int) or max_entries < 1:
            raise ValueError("max_entries must be a whole number of at least 1")
        self.clock = clock
        self._max_entries = max_entries
        self._entries: OrderedDict[tuple[str, bytes], tuple[KeyAnswer, float]] = OrderedDict()
        self._lock = threading.Lock()

    def __len__(self) -> int:
        with self._lock:
            return len(self._entries)

    def get(self, digest: bytes, scope: str = "") -> KeyAnswer | None:
        now = self.clock()
        with self._lock:
            entry = self._entries.get((scope, digest))
            if entry is None:
                return None
            answer, until = entry
            if now >= until:
                del self._entries[(scope, digest)]
                return None
            return answer

    def put(self, digest: bytes, answer: KeyAnswer, until: float, scope: str = "") -> None:
        with self._lock:
            self._entries[(scope, digest)] = (answer, until)
            self._entries.move_to_end((scope, digest))
            while len(self._entries) > self._max_entries:
                self._entries.popitem(last=False)

    def digests(self) -> list[bytes]:
        """What the cache is keyed by, oldest first: hashes, never keys."""
        with self._lock:
            return [digest for _, digest in self._entries]


class ClientLimits:
    """The package's own refusal limit, per client partition: at most `per_minute` refusals in any 60 seconds, and a client
    that Auth-Core answered 429 waits for its Retry-After. A slot is taken for each call and given back unless the answer was
    a refusal. At most `max_entries` clients are counted in each table; the one used longest ago goes first."""

    def __init__(self, per_minute: int, clock: Callable[[], float], max_entries: int = MAX_ENTRIES) -> None:
        self._per_minute = per_minute
        self._clock = clock
        self._max_entries = max_entries
        self._slots: OrderedDict[str, deque[float]] = OrderedDict()
        self._blocked: OrderedDict[str, float] = OrderedDict()
        self._lock = threading.Lock()

    def check(self, partition: str) -> None:
        """Raises `KeyLimited` when this client may not have a key checked now."""
        now = self._clock()
        with self._lock:
            self._refuse_if_limited(partition, now)

    def take(self, partition: str) -> float:
        """A slot for one call, or `KeyLimited`. The slot's time is returned, for `give_back`."""
        now = self._clock()
        with self._lock:
            slots = self._refuse_if_limited(partition, now)
            if slots is None:
                slots = self._slots[partition] = deque()
            self._slots.move_to_end(partition)
            self._trim(self._slots)
            slots.append(now)
            return now

    def give_back(self, partition: str, taken_at: float) -> None:
        with self._lock:
            slots = self._slots.get(partition)
            if slots is not None and taken_at in slots:
                slots.remove(taken_at)

    def block(self, partition: str, seconds: int) -> None:
        with self._lock:
            self._blocked[partition] = self._clock() + seconds
            self._blocked.move_to_end(partition)
            self._trim(self._blocked)

    def _refuse_if_limited(self, partition: str, now: float) -> deque[float] | None:  # called with `_lock` held
        until = self._blocked.get(partition)
        if until is not None:
            if now < until:
                raise KeyLimited(_whole_seconds(until - now))
            del self._blocked[partition]
        slots = self._slots.get(partition)
        if slots is not None:
            while slots and now - slots[0] >= WINDOW_SECONDS:
                slots.popleft()
            if len(slots) >= self._per_minute:
                raise KeyLimited(_whole_seconds(slots[0] + WINDOW_SECONDS - now))
        return slots

    def _trim(self, table: OrderedDict) -> None:  # called with `_lock` held
        while len(table) > self._max_entries:
            table.popitem(last=False)


class _Flight:
    """One call to Auth-Core for one key hash; requests that miss the same key meanwhile wait for its outcome."""

    __slots__ = ("done", "outcome")

    def __init__(self) -> None:
        self.done = threading.Event()
        self.outcome: KeyAnswer | Exception | None = None


class KeyVerifier:
    """Checks keys with Auth-Core through the cache and the refusal limit, one call per key hash at a time."""

    def __init__(
        self,
        url: str,
        secret: str,
        cache: KeyCache,
        refusals_per_minute: int = REFUSALS_PER_MINUTE,
        call: Callable[..., tuple[int, Mapping[str, str], bytes]] = post_json,
    ) -> None:
        self._url = url
        self._headers = {VERIFIER_HEADER: secret}
        self._cache = cache
        self._clock = cache.clock
        self._limits = ClientLimits(refusals_per_minute, cache.clock)
        self._call = call
        self._lock = threading.Lock()
        self._flights: dict[tuple[str, bytes], _Flight] = {}  # by verify URL and key hash

    def __repr__(self) -> str:
        return f"KeyVerifier({self._url!r})"  # never the secret

    def verify(self, key: str, host: str | None) -> KeyAnswer:
        """The answer for an active key. Raises `KeyRefused` (401), `KeyLimited` (429) or `KeyCheckUnavailable` (503)."""
        match = KEY_PATTERN.fullmatch(key)
        if match is None:
            raise KeyRefused("malformed")
        address = client_address(host)
        if address is None:
            # The refusal limit could not tell such clients apart: the key is not checked at all.
            raise KeyCheckUnavailable("no_client_address")
        partition = partition_of(address)
        self._limits.check(partition)
        digest = hashlib.sha256(key.encode("ascii")).digest()
        for _ in range(_ATTEMPTS):
            cached = self._cache.get(digest, self._url)
            if cached is not None:
                return cached
            with self._lock:
                flight = self._flights.get((self._url, digest))
                leads = flight is None
                if flight is None:
                    flight = self._flights[(self._url, digest)] = _Flight()
            if leads:
                return self._lead(flight, digest, key, match.group(1), str(address), partition)
            if not flight.done.wait(TIMEOUT_SECONDS + 1):
                raise KeyCheckUnavailable("timeout")
            outcome = flight.outcome
            if isinstance(outcome, KeyAnswer):
                return outcome
            if isinstance(outcome, KeyRefused):
                raise KeyRefused(outcome.reason)
            if not isinstance(outcome, KeyLimited):
                raise KeyCheckUnavailable("unavailable")
            # That call's client was over its limit, not this one: try again, with a call of this request's own if need be.
        raise KeyCheckUnavailable("busy")

    def _lead(self, flight: _Flight, digest: bytes, key: str, key_id: str, client_ip: str, partition: str) -> KeyAnswer:
        try:
            answer = self._check(digest, key, key_id, client_ip, partition)
        except Exception as exc:
            flight.outcome = exc
            raise
        else:
            flight.outcome = answer
            return answer
        finally:
            with self._lock:
                del self._flights[(self._url, digest)]
            flight.done.set()

    def _check(self, digest: bytes, key: str, key_id: str, client_ip: str, partition: str) -> KeyAnswer:
        taken_at = self._limits.take(partition)  # KeyLimited: no call
        refused = False
        try:
            sent_at = self._clock()  # the answer's time counts from here, not from when it comes
            try:
                status, headers, body = self._call(
                    self._url, {"key": key, "client_ip": client_ip}, self._headers, TIMEOUT_SECONDS, MAX_ANSWER_BYTES
                )
            except Exception as exc:  # a timeout, a refused connection, a redirect, an answer too large
                log.warning("the key check failed (%s)", type(exc).__name__)
                raise KeyCheckUnavailable("call") from None
            try:
                answer = read_answer(key_id, status, headers, body)
            except KeyRefused:
                refused = True
                raise
            except KeyLimited as limited:
                self._limits.block(partition, limited.retry_after)
                raise
            self._cache.put(digest, answer, sent_at + min(answer.cache_for, CACHE_SECONDS), self._url)
            return answer
        finally:
            if not refused:
                self._limits.give_back(partition, taken_at)
