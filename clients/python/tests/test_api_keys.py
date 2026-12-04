"""API keys by themselves (spec 0020, criteria 22 and 23): the pattern, the cache, the refusal limit, the answer, the call."""

import hashlib
import json
import threading
import time
import urllib.error
from datetime import datetime, timezone

import pytest

from auth_core_fastapi import _keys
from auth_core_fastapi._jwks import post_json
from auth_core_fastapi._keys import (
    ClientLimits,
    KeyAnswer,
    KeyCache,
    KeyCheckUnavailable,
    KeyLimited,
    KeyRefused,
    KeyVerifier,
    read_answer,
)
from helpers import EXPIRES_AT, MISSING, ORG_A, ORG_B, VERIFIER, VERIFY_URL, FakeVerify, KeyServer, key_id_of, new_key

CLIENT = "203.0.113.5"
OTHER_CLIENT = "198.51.100.7"
KEY_ID = "0123456789abcdef"
EXPIRY = datetime(2099, 1, 1, tzinfo=timezone.utc)


def verifier(fake: FakeVerify, clock, per_minute: int = 10) -> KeyVerifier:
    return KeyVerifier(VERIFY_URL, VERIFIER, KeyCache(clock=clock), per_minute, call=fake)


def active(**changes) -> bytes:
    answer = {"active": True, "key_id": KEY_ID, "org_id": ORG_A, "permissions": ["notes:read"], "expires_at": EXPIRES_AT, "cache_for": 30}
    answer.update(changes)
    return json.dumps({name: value for name, value in answer.items() if value is not MISSING}).encode()


# --- the key pattern --------------------------------------------------------------------------------------------------------


def test_the_defaults_are_the_rules_of_the_spec():
    assert _keys.CACHE_SECONDS == 30
    assert _keys.MAX_ENTRIES == 10_000
    assert _keys.REFUSALS_PER_MINUTE == 10
    assert _keys.TIMEOUT_SECONDS == 5.0
    assert _keys.MAX_ANSWER_BYTES == 65_536
    assert _keys.VERIFIER_HEADER == "Auth-Core-Verifier"


def test_a_key_matches_the_pattern_and_nothing_near_it_does():
    key = new_key()
    assert len(key) == 69
    assert _keys.KEY_PATTERN.fullmatch(key)

    near = [
        key[:-1], key + "a", " " + key, key + "\n", key.replace("authcore_", "authcorf_"),
        key[:9] + key[9:25].upper() + key[25:] if key[9:25] != key[9:25].upper() else key[:9] + "A" + key[10:],
        key[:30] + "-" + key[31:], key[:25] + "-" + key[26:], key[:30] + chr(0x661) + key[31:],
    ]
    for text in near:
        assert not _keys.KEY_PATTERN.fullmatch(text), text[:12]


def test_a_malformed_key_is_refused_without_a_call(clock):
    fake = FakeVerify()
    v = verifier(fake, clock)

    for text in (new_key()[:-1], new_key() + "x", "authcore_", "authcore_x_y"):
        with pytest.raises(KeyRefused) as refused:
            v.verify(text, CLIENT)
        assert refused.value.reason == "malformed"
    with pytest.raises(KeyRefused):
        v.verify(new_key()[:-1], None)  # the pattern comes first, the client address after

    assert fake.calls == []


# --- the client address -----------------------------------------------------------------------------------------------------


@pytest.mark.parametrize("host", [None, "", "testclient", "unix:/run/notes.sock", "203.0.113"])
def test_a_request_without_a_client_address_is_unavailable_without_a_call(clock, host):  # criterion 23
    fake = FakeVerify()

    with pytest.raises(KeyCheckUnavailable) as unavailable:
        verifier(fake, clock).verify(new_key(), host)

    assert unavailable.value.reason == "no_client_address"
    assert fake.calls == []


@pytest.mark.parametrize("host, sent", [
    ("203.0.113.5", "203.0.113.5"),
    ("::ffff:203.0.113.5", "203.0.113.5"),
    ("2001:db8::1", "2001:db8::1"),
    ("2001:0db8:0000::0001", "2001:db8::1"),
    ("fe80::1%eth0", "fe80::1"),
])
def test_the_client_ip_sent_is_the_request_s_client_address(clock, host, sent):  # criterion 23
    fake = FakeVerify()
    key = new_key()

    verifier(fake, clock).verify(key, host)

    assert fake.calls == [(VERIFY_URL, {"key": key, "client_ip": sent}, {"Auth-Core-Verifier": VERIFIER})]


# --- the cache --------------------------------------------------------------------------------------------------------------


def test_an_active_key_is_one_call_and_then_the_cache_for_cache_for_seconds(clock):  # criterion 23
    fake = FakeVerify()
    v = verifier(fake, clock)
    key = new_key()

    answer = v.verify(key, CLIENT)
    assert answer == KeyAnswer(key_id_of(key), ORG_A, ("notes:read",), EXPIRY, 30)
    clock.advance(29.5)
    assert v.verify(key, CLIENT) == answer
    assert len(fake.calls) == 1

    clock.advance(0.5)
    v.verify(key, CLIENT)
    assert len(fake.calls) == 2


def test_the_time_counts_from_when_the_request_was_sent(clock):  # criterion 23
    fake = FakeVerify()
    fake.during = lambda: clock.advance(10)  # the answer takes 10 seconds to come
    v = verifier(fake, clock)
    key = new_key()

    v.verify(key, CLIENT)  # sent at 1000, answered at 1010: kept until 1030
    fake.during = None
    clock.advance(19.5)
    v.verify(key, CLIENT)
    assert len(fake.calls) == 1

    clock.advance(0.5)
    v.verify(key, CLIENT)
    assert len(fake.calls) == 2


@pytest.mark.parametrize("cache_for, kept", [(3600, 30), (31, 30), (5, 5), (1, 1)])
def test_an_answer_is_kept_for_its_cache_for_and_never_longer_than_30_seconds(clock, cache_for, kept):  # criterion 23
    fake = FakeVerify()
    fake.cache_for = cache_for
    v = verifier(fake, clock)
    key = new_key()

    v.verify(key, CLIENT)
    clock.advance(kept - 0.5)
    v.verify(key, CLIENT)
    assert len(fake.calls) == 1

    clock.advance(0.5)
    v.verify(key, CLIENT)
    assert len(fake.calls) == 2


def test_an_answer_past_its_time_is_not_used_when_auth_core_is_down(clock):  # criterion 23
    fake = FakeVerify()
    v = verifier(fake, clock)
    key = new_key()
    v.verify(key, CLIENT)

    fake.fails = OSError("down")
    clock.advance(30)

    with pytest.raises(KeyCheckUnavailable):
        v.verify(key, CLIENT)


def test_the_cache_is_keyed_by_the_hash_of_the_key_and_holds_no_key(clock):  # criterion 23
    fake = FakeVerify()
    cache = KeyCache(clock=clock)
    key = new_key()

    KeyVerifier(VERIFY_URL, VERIFIER, cache, call=fake).verify(key, CLIENT)

    assert cache.digests() == [hashlib.sha256(key.encode()).digest()]
    held = repr(list(cache._entries.items()))
    assert key not in held
    assert key[26:] not in held


def test_one_cache_shared_by_two_verifiers_does_not_carry_an_answer_across_instances(clock):  # review finding: cache scope
    fake_a, fake_b = FakeVerify(), FakeVerify()
    cache = KeyCache(clock=clock)
    verify_a = KeyVerifier("https://a.example/auth/keys/verify", VERIFIER, cache, call=fake_a)
    verify_b = KeyVerifier("https://b.example/auth/keys/verify", VERIFIER, cache, call=fake_b)
    key = new_key()
    fake_b.active = False

    assert verify_a.verify(key, CLIENT).key_id == key_id_of(key)

    with pytest.raises(KeyRefused):
        verify_b.verify(key, CLIENT)
    assert len(fake_b.calls) == 1
    assert len(fake_a.calls) == 1


def test_the_cache_holds_at_most_ten_thousand_answers_and_the_oldest_goes_first(clock):  # criterion 23
    cache = KeyCache(clock=clock)
    answer = KeyAnswer(KEY_ID, ORG_A, (), EXPIRY, 30)

    for number in range(10_001):
        cache.put(number.to_bytes(32, "big"), answer, clock() + 30)

    assert len(cache) == 10_000
    assert cache.get((0).to_bytes(32, "big")) is None
    assert cache.get((1).to_bytes(32, "big")) is answer
    assert cache.get((10_000).to_bytes(32, "big")) is answer


def test_an_inactive_answer_is_a_refusal_and_is_not_cached(clock):  # criterion 22
    fake = FakeVerify()
    fake.active = False
    v = verifier(fake, clock)
    key = new_key()

    for _ in range(2):
        with pytest.raises(KeyRefused) as refused:
            v.verify(key, CLIENT)
        assert refused.value.reason == "inactive"

    assert len(fake.calls) == 2


def test_concurrent_misses_for_one_key_make_one_call(clock):  # criterion 23
    fake = FakeVerify()
    entered, release = threading.Event(), threading.Event()

    def during():
        entered.set()
        assert release.wait(10)

    fake.during = during
    v = verifier(fake, clock)
    key = new_key()
    answers = []
    threads = [threading.Thread(target=lambda: answers.append(v.verify(key, CLIENT))) for _ in range(20)]
    for thread in threads:
        thread.start()
    assert entered.wait(10)
    time.sleep(0.2)  # the other requests reach the call that is running, and wait for it
    release.set()
    for thread in threads:
        thread.join(10)

    assert len(answers) == 20
    assert len(fake.calls) == 1


def test_a_request_waiting_on_a_call_that_was_limited_makes_its_own(clock):
    fake = FakeVerify()
    fake.script = [(429, {"retry-after": "30"}, b'{"error":"too_many_requests","retry_after_seconds":30}')]
    entered, release = threading.Event(), threading.Event()

    def during():
        if not entered.is_set():
            entered.set()
            assert release.wait(10)

    fake.during = during
    v = verifier(fake, clock)
    key = new_key()
    outcomes = {}

    def ask(host):
        try:
            outcomes[host] = v.verify(key, host)
        except Exception as exc:
            outcomes[host] = exc

    first = threading.Thread(target=ask, args=(CLIENT,))
    first.start()
    assert entered.wait(10)
    second = threading.Thread(target=ask, args=(OTHER_CLIENT,))
    second.start()
    time.sleep(0.2)  # the second request waits on the first one's call
    release.set()
    first.join(10)
    second.join(10)

    assert isinstance(outcomes[CLIENT], KeyLimited)
    assert isinstance(outcomes[OTHER_CLIENT], KeyAnswer)  # the 429 was the first client's, not this one's
    assert len(fake.calls) == 2


# --- the package's refusal limit ----------------------------------------------------------------------------------------------


def test_the_eleventh_refusal_from_one_client_is_a_429_without_a_call(clock):  # criterion 23
    fake = FakeVerify()
    fake.active = False
    v = verifier(fake, clock)
    for _ in range(10):
        with pytest.raises(KeyRefused):
            v.verify(new_key(), CLIENT)

    with pytest.raises(KeyLimited) as limited:
        v.verify(new_key(), CLIENT)
    assert limited.value.retry_after == 60
    assert len(fake.calls) == 10

    fake.active = True
    with pytest.raises(KeyLimited):
        v.verify(new_key(), CLIENT)  # a valid key too: the client is over its limit
    assert len(fake.calls) == 10
    assert v.verify(new_key(), OTHER_CLIENT).org_id == ORG_A  # another client is not affected

    clock.advance(60)
    assert v.verify(new_key(), CLIENT).org_id == ORG_A


def test_successes_do_not_count(clock):  # criterion 23
    fake = FakeVerify()
    v = verifier(fake, clock)
    for _ in range(9):
        fake.active = False
        with pytest.raises(KeyRefused):
            v.verify(new_key(), CLIENT)
        fake.active = True
        v.verify(new_key(), CLIENT)

    fake.active = False
    with pytest.raises(KeyRefused):
        v.verify(new_key(), CLIENT)  # the tenth refusal is still checked
    with pytest.raises(KeyLimited):
        v.verify(new_key(), CLIENT)
    assert len(fake.calls) == 19


def test_an_ipv6_client_counts_by_its_64_network(clock):  # criterion 23
    fake = FakeVerify()
    fake.active = False
    v = verifier(fake, clock)
    for number in range(1, 11):
        with pytest.raises(KeyRefused):
            v.verify(new_key(), f"2001:db8::{number:x}")

    with pytest.raises(KeyLimited):
        v.verify(new_key(), "2001:db8::ffff")
    with pytest.raises(KeyRefused):
        v.verify(new_key(), "2001:db8:0:1::1")  # the next /64 is another client


def test_a_mapped_address_counts_as_its_ipv4_address(clock):  # criterion 23
    fake = FakeVerify()
    fake.active = False
    v = verifier(fake, clock)
    for _ in range(10):
        with pytest.raises(KeyRefused):
            v.verify(new_key(), CLIENT)

    with pytest.raises(KeyLimited):
        v.verify(new_key(), "::ffff:" + CLIENT)


def test_a_429_of_auth_core_is_passed_on_and_remembered_for_that_client_until_its_retry_after(clock):  # criterion 23
    fake = FakeVerify()
    fake.script = [(429, {"retry-after": "7"}, b'{"error":"too_many_requests","retry_after_seconds":7}')]
    v = verifier(fake, clock)
    key = new_key()

    with pytest.raises(KeyLimited) as limited:
        v.verify(key, CLIENT)
    assert limited.value.retry_after == 7
    assert v.verify(key, OTHER_CLIENT).org_id == ORG_A  # another client calls, and its answer is cached
    assert len(fake.calls) == 2

    clock.advance(6.5)
    with pytest.raises(KeyLimited) as limited:
        v.verify(key, CLIENT)  # not even from the cache: this client waits
    assert limited.value.retry_after == 1
    assert len(fake.calls) == 2

    clock.advance(0.5)
    assert v.verify(new_key(), CLIENT).org_id == ORG_A
    assert len(fake.calls) == 3


def test_the_refusal_counters_are_bounded(clock):  # criterion 23
    limits = ClientLimits(1, clock, max_entries=3)
    for number in range(4):
        limits.take(f"198.51.100.{number}")
    assert len(limits._slots) == 3

    limits.take("198.51.100.0")  # its counter was the oldest and was dropped: it has a slot again
    for number in range(4):
        limits.block(f"198.51.100.{number}", 30)
    assert len(limits._blocked) == 3


# --- the answer ---------------------------------------------------------------------------------------------------------------


def test_the_active_answer_is_read():
    assert read_answer(KEY_ID, 200, {}, active()) == KeyAnswer(KEY_ID, ORG_A, ("notes:read",), EXPIRY, 30)
    assert read_answer(KEY_ID, 200, {}, active(permissions=[])).permissions == ()
    assert read_answer(KEY_ID, 200, {}, active(org_id=ORG_B)).org_id == ORG_B


@pytest.mark.parametrize("body", [b'{"active":false}', b'{"active":false,"key_id":"0123456789abcdef"}'])
def test_an_inactive_answer_is_a_refusal(body):
    with pytest.raises(KeyRefused):
        read_answer(KEY_ID, 200, {}, body)


@pytest.mark.parametrize("value, seconds", [("7", 7), ("0", 1), ("60", 60), ("3600", 60)])
def test_a_429_gives_its_retry_after_between_one_second_and_a_minute(value, seconds):
    with pytest.raises(KeyLimited) as limited:
        read_answer(KEY_ID, 429, {"retry-after": value}, b'{"error":"too_many_requests"}')

    assert limited.value.retry_after == seconds


@pytest.mark.parametrize("status, body, reason", [
    (401, b'{"error":"invalid_verifier"}', "invalid_verifier"),
    (503, b'{"error":"api_keys_unavailable"}', "unavailable"),
    (503, b"", "unavailable"),
])
def test_a_wrong_verifier_and_a_503_are_unavailable(status, body, reason):  # criterion 22
    with pytest.raises(KeyCheckUnavailable) as unavailable:
        read_answer(KEY_ID, status, {}, body)

    assert unavailable.value.reason == reason


@pytest.mark.parametrize("status, headers, body", [
    (200, {}, b"not json"),
    (200, {}, b"[]"),
    (200, {}, b"{}"),
    (200, {}, active(active="true")),
    (200, {}, active(active=1)),
    (200, {}, active(key_id="fedcba9876543210")),
    (200, {}, active(key_id=MISSING)),
    (200, {}, active(org_id="")),
    (200, {}, active(org_id=7)),
    (200, {}, active(permissions="notes:read")),
    (200, {}, active(permissions=[1])),
    (200, {}, active(permissions=MISSING)),
    (200, {}, active(expires_at="2099-01-01T00:00:00+00:00")),
    (200, {}, active(expires_at="2099-01-01T00:00:00.5Z")),
    (200, {}, active(expires_at="2099-02-30T00:00:00Z")),
    (200, {}, active(cache_for=0)),
    (200, {}, active(cache_for="30")),
    (200, {}, active(cache_for=True)),
    (200, {}, active(cache_for=1.5)),
    (400, {}, b'{"error":"invalid_request"}'),
    (401, {}, b'{"error":"unauthorized"}'),
    (404, {}, b'{"error":"not_found"}'),
    (500, {}, b""),
    (429, {}, b'{"error":"too_many_requests"}'),
    (429, {"retry-after": "soon"}, b""),
])
def test_an_answer_outside_the_contract_is_unavailable(status, headers, body):  # criterion 22
    with pytest.raises(KeyCheckUnavailable) as unavailable:
        read_answer(KEY_ID, status, headers, body)

    assert unavailable.value.reason == "contract"


def test_a_call_that_fails_is_unavailable(clock):  # criterion 22
    for failure in (OSError("refused"), TimeoutError("late"), ValueError("too large"), urllib.error.URLError("x")):
        fake = FakeVerify()
        fake.fails = failure
        with pytest.raises(KeyCheckUnavailable):
            verifier(fake, clock).verify(new_key(), CLIENT)


# --- the call over HTTP ---------------------------------------------------------------------------------------------------------


def test_the_call_posts_json_with_the_verifier_header_and_reads_any_status(key_server):
    key = new_key()

    status, headers, body = post_json(key_server.url, {"key": key, "client_ip": CLIENT}, {"Auth-Core-Verifier": VERIFIER}, 5, 65_536)

    assert status == 200
    assert json.loads(body)["key_id"] == key_id_of(key)
    sent_headers, document = key_server.requests[0]
    assert sent_headers["auth-core-verifier"] == VERIFIER
    assert sent_headers["content-type"] == "application/json"
    assert document == {"key": key, "client_ip": CLIENT}

    key_server.status, key_server.headers, key_server.body = 429, {"Retry-After": "9"}, b'{"error":"too_many_requests"}'
    status, headers, body = post_json(key_server.url, {"key": key}, {"Auth-Core-Verifier": VERIFIER}, 5, 65_536)
    assert (status, headers["retry-after"], body) == (429, "9", b'{"error":"too_many_requests"}')


def test_a_redirect_is_not_followed(key_server):
    with KeyServer() as elsewhere:
        key_server.redirect_to = elsewhere.url

        with pytest.raises(urllib.error.HTTPError):
            post_json(key_server.url, {"key": new_key()}, {"Auth-Core-Verifier": VERIFIER}, 5, 65_536)

        assert elsewhere.requests == []


def test_the_deadline_is_for_the_whole_exchange(key_server):
    key_server.delay = 3.0
    started = time.perf_counter()

    with pytest.raises(TimeoutError):
        post_json(key_server.url, {"key": new_key()}, {"Auth-Core-Verifier": VERIFIER}, 1.0, 65_536)

    assert time.perf_counter() - started < 2.5


def test_an_answer_over_64_kib_is_refused(key_server):
    key_server.body = b'"' + b"a" * 65_536 + b'"'

    with pytest.raises(ValueError, match="too large"):
        post_json(key_server.url, {"key": new_key()}, {"Auth-Core-Verifier": VERIFIER}, 5, 65_536)


@pytest.mark.parametrize("variable", ["HTTP_PROXY", "http_proxy", "ALL_PROXY"])
def test_the_call_ignores_proxy_environment_variables(key_server, monkeypatch, variable):
    for name in ("NO_PROXY", "no_proxy"):
        monkeypatch.delenv(name, raising=False)
    monkeypatch.setenv(variable, "http://127.0.0.1:9")  # a proxy nobody listens at

    status, _, _ = post_json(key_server.url, {"key": new_key()}, {"Auth-Core-Verifier": VERIFIER}, 5, 65_536)

    assert status == 200
