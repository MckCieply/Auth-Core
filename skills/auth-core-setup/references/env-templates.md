# The environment templates

Two templates, one per place the product runs (question 6 of the quiz). Write each to the project's root under the name after
`env` in its block. Neither ever holds a secret value: a secret line stays empty, with its comment.

Fill in the answers where a line shows `<...>`. Leave out:

- the lines of a provider the developer did not choose (each provider's lines follow its own comment);
- `AUTH_FRONTEND_PROVIDER_URL` when no provider was chosen;
- `AUTH_FRONTEND_SIGNUP_URL` when neither company nor private sign-up is self-service;
- `AUTH_MAX_COMPANIES_PER_ACCOUNT` when question 1c was no;
- the agent lines (`AUTH_MCP_RESOURCE`, `AUTH_FRONTEND_AGENT_CONSENT_URL`) when question 4c was no;
- the key lines when keys are off: `AUTH_KEY_VERIFY_URL` and `AUTH_API_KEYS_VERIFIER_SECRET` in the local template,
  `AUTH_API_KEYS_VERIFIER_SECRET` and `AUTH_API_KEYS_REFUSALS_PER_MINUTE` in the server template.

Then tell the developer: copy the template to `.env`, fill in the empty secret lines there, and keep `.env` out of git.

The local template points at the development stack of an Auth-Core clone (`bash scripts/dev-stack.sh up` there). Its audience
is the stack's own, `notes-api`.

```env auth-core.local.env.example
# The product's own processes against the development stack of an Auth-Core clone. Copy to .env; nothing here is secret.
AUTH_ISSUER=http://localhost:8088/auth
AUTH_AUDIENCE=notes-api
AUTH_CORE_SMOKE_URL=http://localhost:8088
AUTH_DEV_SEED_EMAIL=user@example.com
# from the .env of your Auth-Core clone (scripts/dev-stack.sh prints it)
AUTH_DEV_SEED_PASSWORD=
# API keys (only while keys are on):
AUTH_KEY_VERIFY_URL=http://localhost:8088/auth/keys/verify
# copy the line AUTH_API_KEYS_VERIFIER_SECRET of the .env of your Auth-Core clone; the stack does not print it
AUTH_API_KEYS_VERIFIER_SECRET=
```

The server template holds every variable of Auth-Core's `deploy/.env.prod.example`, in its order:
https://github.com/MckCieply/Auth-Core/blob/v0.7.0/deploy/.env.prod.example

```env auth-core.env.example
# The environment of Auth-Core's deploy/docker-compose.prod.yml for this product. Copy it to .env, fill in the empty secret
# lines there, and keep .env out of git. Compose refuses to start while a database password is empty.
AUTH_CORE_VERSION=<server version>
# secret: set it in .env (git-ignored), never in this file
POSTGRES_PASSWORD=
AUTH_DB_APP_USER=auth_app
# secret: set it in .env (git-ignored), never in this file
AUTH_DB_APP_PASSWORD=
AUTH_ISSUER=https://<frontend host>/auth
AUTH_AUDIENCE=<product>-api
AUTH_KEYS_DIR=/etc/auth-core/keys
AUTH_MANIFEST=/etc/auth-core/auth.yaml
AUTH_APP_NAME=<product name in the mails>
AUTH_APP_LOCALE=<en or pl>
AUTH_FRONTEND_RESET_URL=https://<frontend host>/reset
AUTH_FRONTEND_VERIFY_URL=https://<frontend host>/verify
AUTH_FRONTEND_INVITE_URL=https://<frontend host>/invite
AUTH_FRONTEND_SIGNUP_URL=https://<frontend host>/signup
# AI agents: https://github.com/MckCieply/Auth-Core/blob/v0.7.0/docs/operations/mcp.md
AUTH_MCP_RESOURCE=https://<frontend host>/mcp
AUTH_FRONTEND_AGENT_CONSENT_URL=https://<frontend host>/connect-agent
# Providers: https://github.com/MckCieply/Auth-Core/blob/v0.7.0/docs/deployment/provider-keys.md
AUTH_FRONTEND_PROVIDER_URL=https://<frontend host>/sign-in/return
# provider google
AUTH_GOOGLE_CLIENT_ID=
# secret: set it in .env (git-ignored), never in this file
AUTH_GOOGLE_CLIENT_SECRET=
# provider microsoft
AUTH_MICROSOFT_CLIENT_ID=
# secret: set it in .env (git-ignored), never in this file
AUTH_MICROSOFT_CLIENT_SECRET=
AUTH_MICROSOFT_CLIENT_SECRET_EXPIRES=
# provider github
AUTH_GITHUB_CLIENT_ID=
# secret: set it in .env (git-ignored), never in this file
AUTH_GITHUB_CLIENT_SECRET=
AUTH_EMAIL_FROM=<sender address>
AUTH_SMTP_HOST=<relay host>
AUTH_SMTP_PORT=587
AUTH_SMTP_SECURITY=starttls
AUTH_SMTP_USERNAME=
# secret: set it in .env (git-ignored), never in this file
AUTH_SMTP_PASSWORD=
AUTH_PORT=8080
AUTH_SUBNET=10.250.0.0/24
AUTH_PROXY_KNOWN_PROXIES=10.250.0.1,10.250.1.1
AUTH_PROXY_NETWORK=auth-core-proxy
AUTH_PROXY_SUBNET=10.250.1.0/24
AUTH_PROXY_KNOWN_NETWORKS=
AUTH_RATE_LIMIT_ENABLED=
AUTH_RATE_LIMIT_LOGIN=
AUTH_RATE_LIMIT_REFRESH=
AUTH_RATE_LIMIT_EMAIL=
AUTH_RATE_LIMIT_INVITE=
AUTH_RATE_LIMIT_GENERAL=
AUTH_AUDIT_RETENTION_DAYS=
AUTH_MAX_COMPANIES_PER_ACCOUNT=<1 to 1000, or blank for 20>
# API keys: https://github.com/MckCieply/Auth-Core/blob/v0.7.0/docs/operations/api-keys.md
# secret: set it in .env (git-ignored), never in this file
AUTH_API_KEYS_VERIFIER_SECRET=
AUTH_API_KEYS_REFUSALS_PER_MINUTE=
AUTH_MEM_LIMIT=
```

`AUTH_SMTP_USERNAME` is not a secret; it stays blank for a relay without a login. `AUTH_MICROSOFT_CLIENT_SECRET_EXPIRES` is a date
(`yyyy-mm-dd`), not a secret.
