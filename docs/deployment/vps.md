# Deploying Auth-Core on a server

From nothing to a first sign-in on a small Linux server (a VPS), from the published image. It is written for a server that runs Docker and a
reverse proxy; the proxy gives you HTTPS. Most of it is tried on a throwaway stack by `scripts/e2e-prod.sh` (the production compose
file, an SMTP relay that requires STARTTLS, a proxy in a container with HTTPS, the backup and the restore); the Caddyfile for a proxy on the host and the address
it arrives from are checked on your own server, in step 8.

Every compose command below names the project, `auth-core-prod`, the same as the `name:` of the file. The name finds the stack and its volume
(`auth-core-prod_postgres-data`), so use it every time and never the name of another stack on the same host. The commands are run from the
directory that holds `deploy/` and `.env`, and `$C` stands for

```bash
C="docker compose -p auth-core-prod -f deploy/docker-compose.prod.yml --env-file .env"
```

## What you need

- A Linux server with Docker and the Compose plugin (`docker compose version`), and `openssl`. The server must be x86-64 (amd64): the image is built for `linux/amd64` only, so an ARM server (a Raspberry Pi, an Ampere or Graviton instance) cannot run it.
- A domain name for the product, say `app.example.com`, pointing at the server. Auth-Core lives at `/auth` of **that** origin, next to your product's
  backend at `/api` and its frontend ([ADR 0004](../adr/0004-same-origin-cookie-refresh.md)).
- An SMTP relay that offers TLS (STARTTLS on 587 or TLS on 465) and a sender address on a domain you control (SPF, DKIM and DMARC are the relay's and
  the domain's business). Auth-Core refuses to start with a relay that does not use TLS.
- A reverse proxy that ends TLS on ports 80 and 443; this guide uses Caddy 2.5 or newer. Install it as Caddy's own documentation says for your distribution (the
  official package, [caddyserver.com/docs/install](https://caddyserver.com/docs/install)), or run the pinned container image of "A proxy in a container" in step 6.
- A manifest for your product: its permissions and the default roles of a new company ([`docs/integration/python-fastapi.md`](../integration/python-fastapi.md), step 2).

## 1. Get the files

You need three files and nothing else from the repository: the compose file, the script that makes Auth-Core's database role, and the example of its environment. At a tag:

```bash
sudo mkdir -p /srv/auth-core && cd /srv/auth-core
sudo chown "$USER" /srv/auth-core
mkdir -p deploy/postgres-init
curl -fsSL https://raw.githubusercontent.com/MckCieply/Auth-Core/v0.6.0/deploy/docker-compose.prod.yml -o deploy/docker-compose.prod.yml
curl -fsSL https://raw.githubusercontent.com/MckCieply/Auth-Core/v0.6.0/deploy/postgres-init/10-auth-app-role.sh -o deploy/postgres-init/10-auth-app-role.sh
chmod 644 deploy/postgres-init/10-auth-app-role.sh
curl -fsSL https://raw.githubusercontent.com/MckCieply/Auth-Core/v0.6.0/deploy/.env.prod.example -o .env
chmod 600 .env
```

(Or clone the repository at the tag and use its `deploy/` directory.) The image `ghcr.io/mckcieply/auth-core:0.6.0` is public; `docker compose` pulls it.

## 2. The keys

Make the two RSA keys as [`docs/operations/key-rotation.md`](../operations/key-rotation.md) says ("Generating production keys"), into `/etc/auth-core/keys`, owned by
uid `1654` (the container's user), the private keys readable by it only. Run both blocks of that runbook from `/srv/auth-core` (the first makes `keys-new` there, the
second sets its owner and modes with `keys-new/...` paths), then move the directory into place from the same place:
`sudo mkdir -p /etc/auth-core && sudo mv keys-new /etc/auth-core/keys`. Put a copy somewhere safe, apart from the server. The certificates have an end date:
write it in your calendar and rotate before it.

## 3. The manifest

Copy your product's `auth.yaml` to `/etc/auth-core/auth.yaml` and make it readable by the container's user (uid `1654`), for example `sudo chmod 0644 /etc/auth-core/auth.yaml`:
a file that cannot be read does not stop the service, see "`Degraded`" in step 5. At least one default role must hold `members:manage` or `"*"`, so that the first admin of a
company can manage it. (`deploy/auth.yaml` in the repository is a development example; it also says `signup: self-service` and, since spec 0010, `private.signup: self-service`; either one turns sign-up on and makes `/auth/health` say `Degraded` unless `AUTH_FRONTEND_SIGNUP_URL` is set, so do not copy those lines without the address; to keep sign-up off, write `signup: invite-only` (or drop the line) and `private.signup: off` (or drop the `private` block).) The built-in permissions are `members:manage`, `roles:manage`,
`org:manage` and `org:delete`, and a fifth, `keys:manage`, while `api_keys` is on; a role with `"*"` holds all of them, **including the right to delete the company**.
The optional key `signup: self-service` (the default is `invite-only`, and a manifest without the key behaves as in `0.1.0`) lets a visitor start a company of
their own: see "Self-service sign-up" in step 7.

The compose file mounts the key directory and the manifest from the paths in `.env` and never creates a missing one: a path that is not there stops the start
with "bind source path does not exist", instead of leaving the service on a directory that Docker made empty.

## 4. The environment

Edit `.env`. Every variable is explained in the file; these you must set:

| Variable | What |
| --- | --- |
| `POSTGRES_PASSWORD` | a long random value, letters and digits only (`openssl rand -hex 32`): the password of the superuser, which only you use (backups, restores). Empty in the example: compose refuses to start until you fill it |
| `AUTH_DB_APP_PASSWORD` | a second long random value, letters and digits only, at least 16 (`openssl rand -hex 32` again): the password of the database role Auth-Core connects as (`AUTH_DB_APP_USER`, `auth_app`; leave it). Empty in the example too |
| `AUTH_CORE_VERSION` | `0.6.0` |
| `AUTH_ISSUER` | `https://app.example.com/auth`: the origin your users see plus `/auth`. Your backend's package must be given the same value |
| `AUTH_AUDIENCE` | the audience your backend checks, for example `my-product-api` |
| `AUTH_KEYS_DIR`, `AUTH_MANIFEST` | the two paths above |
| `AUTH_APP_NAME`, `AUTH_APP_LOCALE` | the product's name in the mails, and `pl` or `en` |
| `AUTH_FRONTEND_RESET_URL`, `AUTH_FRONTEND_VERIFY_URL`, `AUTH_FRONTEND_INVITE_URL` | the three screens of **your frontend** that the mails link to, https |
| `AUTH_EMAIL_FROM`, `AUTH_SMTP_HOST`, `AUTH_SMTP_PORT`, `AUTH_SMTP_SECURITY`, `AUTH_SMTP_USERNAME`, `AUTH_SMTP_PASSWORD` | the relay |

**Two database roles.** Auth-Core connects to PostgreSQL as a role of its own that is not a superuser and owns only its database; the superuser stays for you. Both are
created when the volume is first made, from `.env`. They are **not** created later: if the first start stops with a message that starts `AUTH_DB_APP_USER must be`
(it names the rule, never the password), the volume already counts as made and a second start skips the step, so remove the volume, which holds nothing yet
(`docker compose -p auth-core-prod -f deploy/docker-compose.prod.yml --env-file .env down -v`), correct `.env` and start again. Start from an empty volume: a volume made by anything else has no such role.

The two SMTP credentials must both be **present** in `.env`: compose refuses to start when either line is missing. Leave both blank for a relay without
authentication.

**Optional.** `AUTH_FRONTEND_SIGNUP_URL` is the https address of the screen of your frontend that finishes a self-service sign-up. Leave it blank and sign-up
stays off (the default; nothing changes for you). See "Self-service sign-up" in step 7. The eight provider variables (`AUTH_FRONTEND_PROVIDER_URL`,
`AUTH_GOOGLE_CLIENT_ID`, `AUTH_GOOGLE_CLIENT_SECRET`, `AUTH_MICROSOFT_CLIENT_ID`, `AUTH_MICROSOFT_CLIENT_SECRET`, `AUTH_MICROSOFT_CLIENT_SECRET_EXPIRES`, `AUTH_GITHUB_CLIENT_ID`, `AUTH_GITHUB_CLIENT_SECRET`)
stay blank unless you turn on sign-in with a provider: see "Sign-in with Google, Microsoft and GitHub" in step 7. (spec 0012 adds the two GitHub variables.)

**API keys (optional, spec 0020).** `AUTH_API_KEYS_VERIFIER_SECRET` is the secret your product backend presents when it asks Auth-Core about an
API key: generate it with `openssl rand -base64 48` and give your backend the same value. Leave it blank while your manifest has no
`api_keys` block. With keys on and no valid value (at least 32 characters, 16 different ones, printable, no spaces) `/auth/health` says
`Degraded` and every verification answers `503`. `AUTH_API_KEYS_REFUSALS_PER_MINUTE` is how many refused keys one end-client address may
present a minute (blank means 10; a whole number from 1 to 10000; any other value stops the start and the log names the setting). See
"API keys for programs" in step 7.

`AUTH_MEM_LIMIT` is the memory ceiling of the `auth` container (`512m` when blank; Docker's units, `1g`). The .NET garbage collector reads the ceiling and keeps its heap under 75% of it, so no other setting is needed; the ceiling covers swap too (the file sets `memswap_limit` to the same value), and a container that goes over is killed (exit code 137) and restarted by Docker (`docker events --filter event=oom`, or the kernel log, shows the kill). Keep some room above what the service needs: the health check starts a second, short .NET process inside the same ceiling. Raise it if the kills happen. To change the 75% share, add `DOTNET_GCHeapHardLimitPercent` to the `environment:` of the `auth` service; it is an optional knob and the file does not set it. Its value is read as **hexadecimal**: `32` means 50%, `4B` means 75%.

### Who may tell Auth-Core the client address

Auth-Core limits and records requests per client address. It believes `X-Forwarded-For` only from the proxies you name, and by default the compose file names two:
`AUTH_PROXY_KNOWN_PROXIES` is `10.250.0.1,10.250.1.1`, the gateways (the first addresses) of its two networks, `10.250.0.0/24` (`AUTH_SUBNET`) and
`10.250.1.0/24` (`AUTH_PROXY_SUBNET`). A reverse proxy that runs **on this host** reaches the published port from the gateway of whichever of the two
networks Docker uses for it, so it is trusted without any change. If you change a subnet, change the address that names its gateway with it. If the proxy
runs in a container, see "A proxy in a container" under step 6.

- **Leaving the variable out keeps the default; writing `AUTH_PROXY_KNOWN_PROXIES=` with nothing after it trusts no proxy.** (This differs from the rate-limit
  variables, where blank means the default.) The example file has the default written out.
- **If no proxy is trusted, no forwarded header is read and every client looks like the proxy: all of them then share one set of rate limits** and the audit
  log records one address.
- The entries are written plainly: IPv4 as four decimal numbers, IPv6 without a `%scope`, a network as its base address and a prefix length of 1 or more
  (`10.250.1.0/24`). No short, hexadecimal or octal form, no IPv4-mapped IPv6 address, no `/0`. The service refuses to start otherwise and names the setting, never
  the value. A wide range such as `0.0.0.0/1` plus `128.0.0.0/1` is accepted and trusts every client: do not write one.
- **Do not set `ASPNETCORE_FORWARDEDHEADERS_ENABLED`.** It makes the framework trust every sender; the service refuses to start with it set.
- Which gateway a proxy on the host arrives from depends on the Docker engine. On a Linux server it is one of the two; `scripts/e2e-prod.sh` (step 6) prints it for
  the machine it runs on. Step 8 below shows what your own server records.
- A process on the host can reach the published port from a trusted gateway and so choose the address that is recorded for its own requests. The host is part of
  the trusted base ([`threat-model.md`](../security/threat-model.md), residual risks).

### The subnets

The two networks of the compose file have fixed subnets so that the trusted proxy can be named. They lie outside the ranges Docker takes its own networks from
(`172.17.0.0/16` to `172.31.0.0/16` and `192.168.0.0/16`): a fixed subnet taken from those can overlap a network Docker has already made, and Compose then stops
with "Pool overlaps". If `10.250.0.0/24` or `10.250.1.0/24` clashes with a network of yours (a VPN, an office network), change `AUTH_SUBNET`, `AUTH_PROXY_SUBNET` and
the addresses that name them (`AUTH_PROXY_KNOWN_PROXIES`, and the fixed address of a proxy in a container) together.

## 5. Start it

```bash
$C up -d
$C logs -f auth                                      # until you see it listening; Ctrl-C leaves the logs
curl -s -w ' %{http_code}\n' http://127.0.0.1:8080/auth/health      # Healthy 200 (use your AUTH_PORT when it is not 8080)
```

**`Healthy 200` is the answer you want; `Degraded 200` is not.** `Degraded` still has the status 200, and means the service could not use your manifest file (it does not exist,
it cannot be read by uid `1654`, it is too large or it is not valid) and runs on the built-in roles or the last valid manifest it stored. Read why in the log, and fix the file
before you create the first company: `$C logs auth | grep "was not used"` prints a line that names the path and the reason. Restart the service (`$C restart auth`) after the fix.

`Degraded` also means that your manifest says `signup: self-service` while `AUTH_FRONTEND_SIGNUP_URL` is empty: `$C logs auth | grep "sign-up is off"` prints the line; set the address in `.env` and run `$C up -d`.

And it means that your manifest lists a provider whose keys or `AUTH_FRONTEND_PROVIDER_URL` are blank (`$C logs auth | grep -i provider`), or that the Microsoft secret lapses within 30 days (`AUTH_MICROSOFT_CLIENT_SECRET_EXPIRES`; [`microsoft-secret.md`](../operations/microsoft-secret.md)).

The service migrates its database on its own at start (PostgreSQL creates it, owned by Auth-Core's role, at the first start). **`/auth/health` does not reach the database**, so a `200` there does not prove it is up. A login
does: it writes the attempt, so it is `500` until the database answers and `401` after. Ask with an address nobody has, until it says `401`:

```bash
curl -s -o /dev/null -w '%{http_code}\n' -X POST -H 'Content-Type: application/json' \
  -d "{\"email\":\"nobody-$(date +%s)@example.invalid\",\"password\":\"not-a-password\"}" http://127.0.0.1:8080/auth/login
```

`000` or `500` means the service or the database does not answer yet: ask again every few seconds ([`backup.md`](../operations/backup.md), step 5 of the restore, has the
same check). A `429` (`too_many_requests`) means more than 30 logins a minute came from this host: wait the seconds in `Retry-After`, then ask again. When it says
`401` the service is ready; the first company is next. If the service does not start, `$C logs auth` names the setting that is wrong or
missing (it never prints a value): a key file that cannot be read, a mail relay without TLS, an `http` frontend URL, a missing issuer, a proxy entry written in a
form that is not accepted.

## 6. The reverse proxy and HTTPS

Auth-Core speaks plain HTTP on `127.0.0.1:8080` and expects TLS to end at your proxy. With Caddy (it gets and renews the certificate itself) a
`Caddyfile` for the product looks like this; it sends HSTS and the headers, and removes the `Server` header:

```
app.example.com {
	encode gzip
	header {
		Strict-Transport-Security "max-age=31536000"
		X-Content-Type-Options nosniff
		X-Frame-Options DENY
		Referrer-Policy no-referrer
		Permissions-Policy "camera=(), microphone=(), geolocation=(), payment=()"
		-Server
	}
	handle /auth/* {
		# Auth-Core limits and records requests per client address. Caddy (2.5 or newer) sets X-Forwarded-For to the address it saw and
		# X-Forwarded-Proto to the scheme, and drops what a client wrote into them, because this file names no trusted_proxies: do not
		# add header_up lines for them (they only produce a warning). Auth-Core believes Caddy's header because Caddy's address is in
		# AUTH_PROXY_KNOWN_PROXIES. Hand the path on exactly as the browser wrote it (no rewrite, no case folding, no decoding of %XX): the
		# authorization endpoint of the agents' sign-in accepts only the spelling /auth/oauth/authorize.
		reverse_proxy 127.0.0.1:8080
	}
	handle /api/* {
		reverse_proxy 127.0.0.1:8000        # your product's backend
	}
	handle {
		root * /srv/app                     # your frontend, built
		try_files {path} /index.html
		file_server
	}
}
```

Put the file where your installation reads its Caddyfile (the package's service reads `/etc/caddy/Caddyfile`) and reload Caddy as [its documentation](https://caddyserver.com/docs/running) says.

Auth-Core sends no `Strict-Transport-Security` itself: the proxy does. A frontend needs its own `Content-Security-Policy` (the Angular sample's `Caddyfile` is an example;
the sample's headers and its client address rules are in the comments of its two `Caddyfile`s).
The mails' links open `AUTH_FRONTEND_*_URL`: they must be routes of your frontend. If another proxy or a CDN sits in front of Caddy, Caddy sees that proxy's address:
name it in Caddy's `trusted_proxies` so that Caddy hands on the real client's address (see Caddy's documentation), and never trust a range you do not control.

### A proxy in a container

A proxy that runs on this host (as above) needs nothing more. A proxy that runs in a container joins a network that the compose file of Auth-Core creates:
the network named by `AUTH_PROXY_NETWORK` (default `auth-core-proxy`), with the subnet `AUTH_PROXY_SUBNET` (default `10.250.1.0/24`). Declare it as an
**external** network in the proxy's own compose file, give the proxy a **fixed address** in that subnet, and use the service name `auth` as the address of
Auth-Core:

```yaml
# the proxy's own compose file
services:
  caddy:
    image: caddy:2.11.7@sha256:f2a1290d0463aad60660d4ec134943f183ee2a5f6c3eb7bf32dd984f2f020772   # the image of the samples; change both parts together
    networks:
      auth-core-proxy:
        ipv4_address: 10.250.1.10     # inside AUTH_PROXY_SUBNET, and not its gateway (10.250.1.1)
    # ... ports 80 and 443, the Caddyfile, a volume for /data
networks:
  auth-core-proxy:
    external: true
    name: auth-core-proxy     # the value of AUTH_PROXY_NETWORK
```

In the Caddyfile use `reverse_proxy auth:8080` (the rest is as above). In `.env` of Auth-Core trust that one address and nothing else:

```
AUTH_PROXY_KNOWN_PROXIES=10.250.1.10
AUTH_PROXY_KNOWN_NETWORKS=
```

An explicit value replaces the default, so the two gateways are no longer trusted (a proxy on the host would not be believed any more: this stack has one kind of proxy).
This is the pattern of the sample overlays, whose proxy has a fixed address too. **Do not trust the whole subnet** (`AUTH_PROXY_KNOWN_NETWORKS=10.250.1.0/24`): a
trusted subnet includes its gateway, which is the address a process on the host reaches the published port from, and such a process could then choose the address that
is recorded for its own requests (the residual risk of the threat model). Start Auth-Core first: the network exists once its compose file has been brought up, and
the proxy's compose file refuses an external network that does not exist.

## 7. The first company and its admin

```bash
$C run --rm -T --no-deps auth admin create-org --name "Acme"                              # prints the company id
$C run --rm -T --no-deps auth admin invite --org <id> --email boss@acme.example --role admin
$C run --rm -T --no-deps auth admin list-orgs
```

(`admin` is a role of your manifest that holds `members:manage` or `"*"`.) The invitation is mailed at the server's next poll, within a minute, and only while the
service runs. The admin follows the link to your frontend's invitation screen, chooses a password and signs in. Other members are invited from the company API
(`POST /auth/org/invites`) by anyone who holds `members:manage`. The commands never migrate the database: run them after step 5 says `401`.

### Self-service sign-up (optional)

Off unless you turn it on, and then it needs **two** things: `signup: self-service` in your manifest, and `AUTH_FRONTEND_SIGNUP_URL` in `.env`, the https address of
the screen of your frontend that finishes a sign-up (`https://app.example.com/complete-signup`; the sample's is `/complete-signup`). After changing `.env` run `$C up -d`
(a restart does not read it again); after changing the manifest run `$C restart auth`. A visitor then gives an email address and a company name; the mail holds a link to your screen, where the person chooses a password and
confirms the company's name; the company is made and the person is its first admin, with the first default role of your manifest that holds `"*"` (else the
first that holds `members:manage`), and is signed in at once: `POST /auth/signup/complete` answers as a login does (the access token and the refresh cookie), so your screen
opens the product and not the sign-in screen. Any account under the address, of either kind, gets a mail that says so, with no link; every address gets the same answer. The block `private` of the manifest (`signup: self-service` and `permissions`) turns private sign-up on (spec 0010): a person signs up alone, with an email address only, into a space nobody else joins; it needs the same `AUTH_FRONTEND_SIGNUP_URL`. Removing a member, or deleting a company, deletes the account of each person concerned who loses their last space (spec 0010); a person who belongs to another space keeps the account (spec 0015).
`GET /auth/options` tells your screens whether to offer it. A manifest that asks for `self-service` without the address leaves sign-up off, logs a warning
at start and makes `/auth/health` say `Degraded`. Sign-up mails any well-formed address that passes the invitation rule, with the company name the visitor
typed in the body: it is limited to one mail a minute and five an hour per address and, counted with the other mail requests of a client address, ten a minute by default, there is no CAPTCHA, and the
risk that remains is in [`threat-model.md`](../security/threat-model.md). Keep the access logs of `/reset`, `/verify`, `/invite` and `/complete-signup` off, or scrub `token=` from them: their
query holds a token.

### Sign-in with Google, Microsoft and GitHub (optional)

Off unless you turn it on (spec 0011). It needs your manifest to list the providers (`providers: [google, microsoft, github]`), the https address of
your frontend's return screen in `AUTH_FRONTEND_PROVIDER_URL` (`https://app.example.com/provider-return`; the sample's is `/provider-return`),
and each provider's two keys in `.env`. [`provider-keys.md`](provider-keys.md) gets the keys step by step. At each provider you register the
**callback address**: the origin of `AUTH_FRONTEND_PROVIDER_URL` followed by `/auth/providers/google/callback` (or `/microsoft/callback`, `/github/callback`: GitHub's "Authorization callback URL"),
for example `https://app.example.com/auth/providers/google/callback`; Auth-Core builds it from that setting only. Set
`AUTH_MICROSOFT_CLIENT_SECRET_EXPIRES` to the Microsoft secret's lapse date, and keep [`microsoft-secret.md`](../operations/microsoft-secret.md)
at hand for the rotation. After changing `.env` run `$C up -d`; after changing the manifest `$C restart auth`. A listed provider without its
keys or the return address is not offered, the start logs a warning naming the missing settings, and `/auth/health` says `Degraded`. Keep the
access logs of `/auth/providers/*/start` and `/auth/providers/*/callback` off, or scrub their query strings: they hold an invitation token, a
code and a state.

### API keys for programs (optional)

Off unless your manifest has `api_keys:` with `enabled: true` (spec 0020); it needs `AUTH_API_KEYS_VERIFIER_SECRET` (step 4). A key lets a
company's program call your backend; you issue it for one company, with the permissions it needs and an expiry:

```bash
$C run --rm -T --no-deps auth admin create-key --org <id> --label "nightly import" --permissions notes:read --days 90   # prints the key once
$C run --rm -T --no-deps auth admin list-keys --org <id>
$C run --rm -T --no-deps auth admin revoke-key --key <key id>
```

Always with `--rm`: a stopped container keeps the printed key in its log. Handing the key over, what your backend sees, the 30-second
revocation delay and the regex for a secret scanner are in [`api-keys.md`](../operations/api-keys.md).


## 8. Check it

```bash
curl -s -D - -o /dev/null https://app.example.com/auth/health    # 200, the security headers, Strict-Transport-Security from the proxy, no Server header
curl -s  https://app.example.com/auth/.well-known/jwks.json         # the public keys
curl -s  https://app.example.com/auth/openapi/v1.json | head -c 200  # the API description (the interactive reference is not served in Production)
```

Then check that the proxy is trusted: fail one login through the proxy and read the address that was recorded. It must be your own address, not `10.250.0.1` or
`10.250.1.1`:

```bash
curl -s -o /dev/null -X POST -H 'Content-Type: application/json' \
  -d '{"email":"probe@example.invalid","password":"not-a-password"}' https://app.example.com/auth/login
$C exec -T postgres psql -U auth -d auth -c "SELECT occurred_at, client_ip FROM audit_events WHERE kind = 'login.failed' ORDER BY occurred_at DESC LIMIT 1"
```

If it shows a gateway, the proxy's address is not in `AUTH_PROXY_KNOWN_PROXIES` (or the proxy runs in a container and its fixed address is not in `AUTH_PROXY_KNOWN_PROXIES`, or it has no fixed address): see "When
something is wrong". Then sign in through your frontend and call one product endpoint with the token.

## Running it

- **Limits.** 30 logins, 60 refreshes, 10 mail requests, 20 invitation and sign-up link requests and 300 other requests a minute per client address, answered `429 too_many_requests`
  with `Retry-After`. An office behind one NAT shares them: raise `AUTH_RATE_LIMIT_LOGIN` for it. A person who fails ten times is locked for a minute or more
  (`429 too_many_attempts`).
- **Companies per account.** `AUTH_MAX_COMPANIES_PER_ACCOUNT` (setting `Auth:Tenancy:MaxCompaniesPerAccount`) is how many companies an account may belong to before it can create another (joined ones count too); a whole number from 1 to 1000, blank means 20. Any other value stops the start and the log names the setting.
- **API keys** (when on): issue, list and revoke them as in [`api-keys.md`](../operations/api-keys.md). A revoked key stops at your backend within 30 seconds; the audit rows `api_key.*` show every key's life.
- **Backups.** A nightly dump and a restore that you have tried: [`docs/operations/backup.md`](../operations/backup.md).
- **The audit log** is the table `audit_events`, kept 90 days by default (`AUTH_AUDIT_RETENTION_DAYS`) and read with SQL: the queries are in the backup runbook.
- **The health check.** The `auth` container has one: `docker compose ps` shows `healthy` after 30 to 60 seconds. The image has no shell and no curl, so the check runs the binary with `--health-probe` (`dotnet Auth.Server.dll --health-probe`): one request to `/auth/health` on the container's own loopback address and port, exit code 0 for a `2xx` (`200`). It is liveness only: `Degraded` (see step 5) still passes, and a database that is down does not show in it (a login does; step 5). `unhealthy` therefore means the process does not answer; Docker only marks it, and `$C logs auth` says why.
- **Keys** change only by a rotation that signs everyone out: [`docs/operations/key-rotation.md`](../operations/key-rotation.md).
- **What can still go wrong** is listed in [`docs/security/threat-model.md`](../security/threat-model.md).

## Upgrading to a new version

1. Read the [changelog](../../CHANGELOG.md) for the version, and compare the `deploy/.env.prod.example` and `deploy/docker-compose.prod.yml` of its tag with your own
   files: a new required variable makes compose stop and name it. A version that adds a table or a manifest key does not need you to change anything unless you turn the feature on; the changelog says so.
   0.7.0: a host outside Development now refuses to start when any `Auth__DevSeed__*` value is set, `Auth__DevSeed__Enabled=false`
   included. The message names the key; remove it from the environment.
2. **Back up** ([`backup.md`](../operations/backup.md)): a new version may migrate the database, and there is no downgrade of a migration. The first start of the version of spec 0010 also deletes, once, every account that belongs to no company or space (one that an earlier version kept after a removal or a company deletion; see the changelog), whether or not you turn any sign-up on. That cannot be undone: the backup is the only way back.
3. Set `AUTH_CORE_VERSION` in `.env` to the new version and:

   ```bash
   $C pull auth
   $C up -d
   ```

   The service migrates the database at start. People stay signed in: the keys and the database are the same.
4. Wait for a login to answer `401` (step 5), then run `admin list-orgs` and sign in.
5. **Rolling back** is not a downgrade: restore the backup of step 2 with the old `AUTH_CORE_VERSION` ([`backup.md`](../operations/backup.md), "Restore").

## When something is wrong

| What you see | Why, and what to do |
| --- | --- |
| The `auth` container exits at start | `$C logs auth`: it names the setting (a key file, the relay's security, a frontend URL, the issuer or audience, a proxy entry, the database) |
| The `auth` container exits at start and the log says it could not delete an account that has no space (level Critical, with the account id) | The start-up step of spec 0010 failed on that account: read the exception above the line in `$C logs auth`, remove its cause and start again, or restore the backup of the upgrade (step 2) |
| It says the setting `ASPNETCORE_FORWARDEDHEADERS_ENABLED` trusts every sender | Remove it from the `environment:` of the `auth` service (in `deploy/docker-compose.prod.yml` or an override file you added) or from a `run -e`; list the proxies in `AUTH_PROXY_KNOWN_PROXIES` and `AUTH_PROXY_KNOWN_NETWORKS` instead |
| `password authentication failed for user "auth_app"` in the log of `auth`, or `role "auth_app" does not exist` | The volume was made without the role: the first start of `postgres` stopped in its script and was restarted, or the volume is older than this version. On a server whose database is empty: `down -v` and start again; otherwise restore the dump into a new volume as in [`backup.md`](../operations/backup.md) |
| `/auth/health` says `Degraded` (still status 200), or a new company has the built-in roles instead of your product's | The manifest file was not used: `$C logs auth \| grep "was not used"` names the path and the reason (missing, not readable by uid `1654`, too large, not valid). Fix the file (`sudo chmod 0644 /etc/auth-core/auth.yaml` for the permission), then `$C restart auth` |
| `/auth/health` says `Degraded` after you turned sign-up on | The manifest says `signup: self-service` but `AUTH_FRONTEND_SIGNUP_URL` is empty: `$C logs auth \| grep "sign-up is off"`. Set the address in `.env` and `$C up -d` |
| `/auth/health` says `Degraded` after you listed providers | A listed provider is missing a key or `AUTH_FRONTEND_PROVIDER_URL`: `$C logs auth \| grep -i provider` names the settings; or the Microsoft secret lapses within 30 days ([`microsoft-secret.md`](../operations/microsoft-secret.md)) |
| A Microsoft, Google or GitHub sign-in comes back with `#error=provider_error` | A wrong client secret, or the Microsoft secret lapsed: `$C logs auth \| grep callback` shows `provider_error` with the OAuth error `invalid_client`; see the table of [`provider-keys.md`](provider-keys.md) |
| The `auth` container is killed now and then (exit code 137) | It probably went over its memory ceiling (`docker events --filter event=oom` shows it): raise `AUTH_MEM_LIMIT` in `.env` and `$C up -d` |
| `docker compose ps` shows the `auth` container `unhealthy` | The process does not answer on its port: `$C logs auth`, and run the probe by hand with `$C exec auth dotnet Auth.Server.dll --health-probe; echo $?` (0 is healthy; the reason is on stderr) |
| `docker compose` says "required variable ... is missing" | A variable of `.env` has no default on purpose |
| "bind source path does not exist" | `AUTH_KEYS_DIR` or `AUTH_MANIFEST` names a path that is not there (compose never creates it), or `deploy/postgres-init/10-auth-app-role.sh` is missing (step 1) |
| "Pool overlaps" | A subnet of the compose file clashes with a network of the host: see "The subnets" |
| Everybody gets `429 too_many_requests` | The proxy is not trusted: every client looks like the proxy and shares its limits. Check `AUTH_PROXY_KNOWN_PROXIES` (the fixed address of a proxy in a container: see "A proxy in a container"), and that the proxy sets `X-Forwarded-For` |
| Refresh is `503 temporarily_unavailable` | The database cannot be reached; the cookie is kept. Look at `$C ps` and the logs of `postgres` |
| Mails do not arrive | `$C logs auth` shows each failed attempt (the dispatcher retries); check the relay's host, port, security, credentials and the sender's domain. The service verifies the relay's certificate against its chain **and for revocation**: the container needs outbound HTTP to the address of the certificate authority's revocation list (or OCSP responder), which is in the relay's certificate; a relay certificate that names no revocation list or OCSP responder may be refused (MailKit checks revocation, and such a certificate gives an unknown status; this has not been tried against a real relay); the read-only container cannot cache the list, so it fetches it at each connection |
| Signed-in people are asked to sign in again | The keys changed, or the database was restored from before their session |
| The recorded client address is always the same | The proxy is not trusted, or does not send `X-Forwarded-For`; see "Who may tell Auth-Core the client address" |
