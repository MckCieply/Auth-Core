# API keys for programs

Spec 0020. A company's program (a script, a scheduled job, an MCP client) calls your product's backend with a long-lived
API key instead of a person's sign-in. You issue the key from the CLI, for one company, with the permissions it needs and
an expiry, and hand it to the company. Your backend asks Auth-Core whether the key is active and learns the company, the
permissions and the expiry ([ADR 0005](../adr/0005-api-keys-verified-by-introspection.md)). A key reaches only the
endpoints of your product whose code accepts keys; Auth-Core's own endpoints refuse it.

Off unless your manifest turns it on. Off, Auth-Core answers exactly as 0.4.0 did.

`$C` below is the compose command of the [deployment guide](../deployment/vps.md):
`docker compose -p auth-core-prod -f deploy/docker-compose.prod.yml --env-file .env`.

## Turn it on

1. In your manifest:

   ```yaml
   api_keys:
     enabled: true
     max_lifetime_days: 90    # optional: the longest --days a key may get, 1 to 365; 90 when absent
   ```

2. In `.env`, the **verifier secret**: what your backend presents when it asks Auth-Core about a key.

   ```bash
   openssl rand -base64 48    # put the output after AUTH_API_KEYS_VERIFIER_SECRET=
   ```

   Give your backend the same value (the Python package's `key_verifier_secret`). It must be at least 32 characters
   with at least 16 different ones, printable, with no spaces. Keep it like a database password: it is in Auth-Core's
   `.env` and your backend's environment, nowhere else.
3. Run `$C up -d` (a restart does not read `.env` again). `/auth/health` answers `Healthy`. With keys on and no valid
   verifier secret it answers `Degraded`, the log names the setting, and every verification answers
   `503 {"error":"api_keys_unavailable"}`. People's sign-in is not affected either way.
4. Configure your backend: [the FastAPI guide](../integration/python-fastapi.md), "API keys for programs (spec 0020)".
   It calls Auth-Core on its internal address (in compose, `http://auth:8080/auth/keys/verify`), not through the proxy.

`AUTH_API_KEYS_REFUSALS_PER_MINUTE` is how many refused keys one end-client address may present a minute before it gets
`429` (blank means 10; a whole number from 1 to 10000; any other value stops the start).

## Issue a key

```bash
$C run --rm -T --no-deps auth admin create-key --org <company id> --label "nightly import" --permissions notes:read,notes:write --days 90
```

It prints three lines, and the key only this once:

```
id k3v9q2m8x1c7d4f0
key authcore_k3v9q2m8x1c7d4f0_...
expires 2027-03-04T10:00:00Z
```

- **Always `--rm`.** Without it the stopped container keeps its output, the key included, in its log until the
  container is removed. If you forgot it, remove the container (`docker ps -a` lists it, then `docker rm`), or revoke
  the key and issue another.
- The permissions are names of your manifest's catalog, comma-separated. The four built-in ones (`members:manage`,
  `roles:manage`, `org:manage`, `org:delete`) and `"*"` cannot be given: they guard Auth-Core's own API, which never
  accepts a key.
- A key belongs to one company. A personal space cannot have one.
- Refusals (on stderr, exit code `1`): `api_keys_disabled` (the manifest has keys off), `not_found` (no such company,
  or a personal space), `invalid_label`, `invalid_permissions`, `invalid_lifetime` (`--days` from 1 to
  `max_lifetime_days`). A refused command writes nothing.

## Hand it over

Give the key to the company the way you would give a password: a password manager's share, or a channel that does not
keep it. Not in a ticket, a chat history or a mail you keep. The company's program sends it in one header,
`Authorization: Bearer <key>`, and never in a URL: a URL lands in access logs (the product refuses a key there, but the
log line stays). A lost key is not recoverable: Auth-Core keeps only its SHA-256. Issue a new one and revoke the old.

## List the keys of a company

```bash
$C run --rm -T --no-deps auth admin list-keys --org <company id>
```

One line per key, newest first, separated by tabs: the key id, the label, the permissions, the expiry and the state
(`active`, `expired` or `revoked`). Never the key or its hash. It works with the feature off too.

## Revoke a key

```bash
$C run --rm -T --no-deps auth admin revoke-key --key <key id>
```

It prints `revoked <key id>`; a second time it prints `already revoked <key id>` and writes nothing. It works with the
feature off too, so you can always stop a key. Give the key id, never the whole key: a whole key is `not_found` (and is
not printed), but it is now in your shell's history.

## What your backend sees, and when a change reaches it

For an active key the answer holds the key id, the company id, the permissions, the expiry and `cache_for`: how many
seconds the backend may reuse the answer (30 at most, fewer near the expiry).

- **Revoked:** refused at Auth-Core at once, and at your backend **within 30 seconds**.
- **Expired:** refused at its expiry; the backend never reuses an answer past it. The audit row `api_key.expired` is
  written within about a minute.
- **A permission removed from the manifest** stops being granted to every key at the next verification after
  `$C restart auth`; the keys stay active with the permissions that are left.
- **Feature turned off** (`enabled: false` and `$C restart auth`): every key stops at once; they stay listed. The verify
  path is then unmapped, so a backend that uses the package answers `503 auth_unavailable` to a key, not `401`. Turning it
  on again restores the keys that have not expired or been revoked, so revoke the ones you no longer want first.

## Find a leaked key

Every key matches this regular expression, so a secret scanner can find one:

```
authcore_[a-z0-9]{16}_[A-Za-z0-9]{43}
```

This repository's scanner has it as a rule (`.gitleaks.toml`); add it to your own. A key found where it should not be:
revoke it at once (its id is the 16 characters after `authcore_`), issue a new one, and read the audit rows of the old
one.

## The audit trail

With `auth_psql` from the [backup runbook](backup.md):

```sql
SELECT occurred_at, kind, org_id, client_ip, details
FROM audit_events
WHERE kind LIKE 'api_key.%'
ORDER BY occurred_at DESC LIMIT 200;
```

`api_key.created`, `api_key.revoked` and `api_key.expired` carry `details.key_id`. `api_key.verification_refused` has the
end client's address in `client_ip`, your backend's in `details.caller_ip`, and the reason in `details.reason`
(`malformed`, `unknown`, `wrong_secret`, `revoked`, `expired` or `invalid_verifier`); your backend never sees the reason.
Many `wrong_secret` rows for one key id mean someone holds the id and is guessing; many `revoked` rows mean a program
still uses a revoked key.

## Change the verifier secret

Generate a new one, put it in Auth-Core's `.env` and in your backend's environment, then run `$C up -d` and restart the
backend. Between the two, Auth-Core answers your backend `401 invalid_verifier` and the backend answers programs `503`:
keep the gap short. People are not affected.
