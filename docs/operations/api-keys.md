# API keys for programs

Spec 0020. A company's program (a script, a scheduled job, an MCP client) calls your product's backend with a long-lived
API key instead of a person's sign-in. You issue the key from the CLI, for one company, with the permissions it needs and
an expiry, and hand it to the company. Your backend asks Auth-Core whether the key is active and learns the company, the
permissions and the expiry ([ADR 0005](../adr/0005-api-keys-verified-by-introspection.md)). A key reaches only the
endpoints of your product whose code accepts keys; Auth-Core's own endpoints refuse it.

Since 0.6.0 a company's own admins can also issue, list and revoke the company's keys over HTTP, from a screen of your product
([below](#company-admins-manage-their-own-keys)).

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
- The permissions are names of your manifest's catalog, comma-separated. The built-in ones (`members:manage`,
  `roles:manage`, `org:manage`, `org:delete`, and `keys:manage` while keys are on) and `"*"` cannot be given: they guard
  Auth-Core's own API, which never accepts a key.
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

## Company admins manage their own keys

Spec 0021. While keys are on, a member of a company who holds the built-in permission `keys:manage` lists, issues and
revokes the company's keys at `/auth/org/keys`, from a screen of your product (the notes sample's is `/keys`). You no
longer need to issue every key from the CLI.

- **Who holds it.** `keys:manage` is in the catalog only while keys are on. A role that holds `"*"` (the admin role of
  the shipped manifests) holds it at once. If your admin role lists its permissions one by one, add `keys:manage` to that
  default role for new companies; in an existing company, a member whose role holds `"*"` adds it to a role. A company
  with no member holding `"*"` cannot give it to anyone: you issue and revoke its keys with the CLI. With keys off the
  permission does not exist: tokens, `GET /auth/me` and the roles API do not name it, and a role that stores it grants
  nothing until keys are on again (check the roles before you turn keys off and on again).
- **The reserved name.** While keys are off, a manifest that lists `keys:manage` under `permissions` is invalid, and the
  last valid one stays active (`/auth/health` says `Degraded`). While keys are on, listing it there changes nothing.
- **What a member may give.** Only product permissions that the member holds at that moment, read again from the
  database; never a built-in one or `"*"`. The lifetime is 1 to `max_lifetime_days` days, as for `create-key`.
- **Confirming it's them.** Creating a key needs the 5-minute confirmation window of spec 0012: a sign-in or a
  confirmation ("Confirm it's you") in the last five minutes. Listing and revoking do not.
- **The bound.** Members make at most 100 active keys per company; the 101st is refused with `409 key_limit_reached`
  until one is revoked or expires. Your CLI is not bound: a company to which you issue more than 100 active keys gets
  them all, and its members can make none until it has fewer than 100. The list shows every active key and the newest
  100 others.
- **Who made it.** The list shows `created_via` (`cli` or `api`) and, for a key a member made, that member while they
  are still a member of the company. A key stays when its maker leaves the company, loses the permission or deletes
  their account: it belongs to the company. After the removal or the deletion the list names no maker and the screen
  says "A former member" made it. Revoke it if the company wants it gone.
- **`list-keys`** shows the keys the members made too, with the same columns as before; it has no creator column.
  `revoke-key` stops any key of any company, whoever made it.
- **The key's user** sees nothing different: a key made over HTTP is the same key, verified the same way.

## The audit trail

With `auth_psql` from the [backup runbook](backup.md):

```sql
SELECT occurred_at, kind, org_id, client_ip, details
FROM audit_events
WHERE kind LIKE 'api_key.%'
ORDER BY occurred_at DESC LIMIT 200;
```

`api_key.created`, `api_key.revoked` and `api_key.expired` carry `details.key_id`. `api_key.created` and
`api_key.revoked` also carry `details.via`: `cli` for your commands, `api` for a member's, whose account id is then in
`actor_user_id`. `api_key.verification_refused` has the
end client's address in `client_ip`, your backend's in `details.caller_ip`, and the reason in `details.reason`
(`malformed`, `unknown`, `wrong_secret`, `revoked`, `expired` or `invalid_verifier`); your backend never sees the reason.
Many `wrong_secret` rows for one key id mean someone holds the id and is guessing; many `revoked` rows mean a program
still uses a revoked key.

## Change the verifier secret

Generate a new one, put it in Auth-Core's `.env` and in your backend's environment, then run `$C up -d` and restart the
backend. Between the two, Auth-Core answers your backend `401 invalid_verifier` and the backend answers programs `503`:
keep the gap short. People are not affected.
