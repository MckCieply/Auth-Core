# A development stack in one command

`scripts/dev-stack.sh up` starts everything a second consumer app needs to try Auth-Core on one machine, seeds test accounts and an API
key, and prints them. It needs Docker with Compose, `curl`, `openssl` and Bash (Git Bash on Windows).

## Start it

```bash
git clone https://github.com/MckCieply/Auth-Core.git
cd Auth-Core
scripts/dev-stack.sh up
```

The first run copies `.env.example` to `.env`, makes development keys in `.secrets/` with `scripts/dev-keys.sh`, builds the images
and waits until Auth-Core and the notes sample answer. It ends with a block like this:

```text
Development values from .env; never use them elsewhere.
  App          http://localhost:8088/
  Auth-Core    http://localhost:8088/auth   (OpenAPI http://localhost:8088/auth/openapi/v1.json)
  Mail         http://localhost:8025/
  admin        user@example.com / change-me-Dev-1   admin of "Development", member of "Beta"
  member       member@example.com / Dev-Member-Passw0rd   role "user" in "Development"
  unverified   new@example.com / Dev-Unverified-Passw0rd   cannot sign in until the address is confirmed
  API key      authcore_<kid>_<secret>   notes:read,notes:write in "Development", expires <the day 90 days after the key was made>
```

## What it starts

The script runs one Compose project, `auth-core-dev`, from four files: `deploy/docker-compose.yml`,
`samples/notes-api/compose.yml`, `samples/notes-web/compose.yml` and `tests/Auth.FakeOidc/compose.yml`.
If `COMPOSE_PROJECT_NAME` is set in your shell, the script uses it only when it is `auth-core-dev` or starts with `auth-core-dev-`; any
other name (`auth-core` and the names of other projects included) is refused before Docker is called, so that `down` and `reset` never
touch a stack that is not this one.

| Address | What answers |
| --- | --- |
| http://localhost:8088/ | Caddy: the notes app. `/auth` goes to Auth-Core, `/api` to the notes service. |
| https://localhost:8443/ | The same app over HTTPS, with a certificate a browser does not trust. |
| http://localhost:8080/ | Auth-Core directly, without Caddy. |
| http://localhost:8025/ | Mailpit: every mail Auth-Core sends lands here. |
| http://localhost:8099/ | The fake OpenID provider, for sign-in with a provider. |

PostgreSQL runs inside the project and has no port on the host.

## The accounts

| Account | `.env` lines | What it can do |
| --- | --- | --- |
| admin | `AUTH_DEV_SEED_EMAIL`, `AUTH_DEV_SEED_PASSWORD` | Admin of the company "Development". Plain member of the company in `AUTH_DEV_SEED_SECOND_ORG_NAME` ("Beta"); leave that line blank for no second company. |
| member | `AUTH_DEV_SEED_MEMBER_EMAIL`, `AUTH_DEV_SEED_MEMBER_PASSWORD` | Role "user" in "Development". |
| unverified | `AUTH_DEV_SEED_UNVERIFIED_EMAIL`, `AUTH_DEV_SEED_UNVERIFIED_PASSWORD` | Cannot sign in until the address is confirmed. Leave the lines blank for no such account. |

The member gets the first default role of the notes manifest that has neither `*` nor `members:manage`. That role is "user".

A seed password must keep the password rules (8 characters, an upper-case letter, a lower-case letter, a digit). When one does not, the start stops with one message that names the setting and the rule, and no account is created.

The seed runs only when the environment is Development and `Auth__DevSeed__Enabled` is `"true"`. `deploy/docker-compose.yml` sets
both. The same setting in any other environment stops the server at startup.

## The API key

`.secrets/dev-api-key` holds the key and nothing else. The key has the permissions `notes:read,notes:write` in "Development" and
expires after 90 days. `up` reuses the key while `admin list-keys` shows it active, and makes a new one otherwise.

Call the notes service with it:

```bash
curl -H "Authorization: Bearer $(cat .secrets/dev-api-key)" http://localhost:8088/api/notes
```

## Other commands

- `scripts/dev-stack.sh accounts` prints the block again. It starts nothing.
- `scripts/dev-stack.sh down` stops the stack. The database and its accounts stay.
- `scripts/dev-stack.sh reset` removes the stack with its database and deletes `.secrets/dev-api-key`. The next `up` seeds again.

## When a port is taken

`up` stops with "another stack or program holds port <n>: stop it first" and starts nothing. The other stacks of the clone use the
same ports: the plain development stack (`auth-core`), the notes stack (`auth-core-notes`) and the stacks of the e2e scripts. Find
the container that holds the port:

```bash
docker ps --filter publish=<n>
```

Stop that stack with the `down` of the script or the compose files that started it. Then run `up` again.

## Rules

- Never reuse a development volume or `.env` for anything else: the seeded accounts have the public passwords of `.env.example`.
- The script prints passwords and the key. A terminal's scrollback or a CI log keeps them; never run it against a `.env` that holds
  real secrets.
