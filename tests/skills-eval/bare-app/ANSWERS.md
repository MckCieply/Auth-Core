# Answers to the setup questions

You are setting up Auth-Core for this project. Read your questions' answers here instead of asking; every answer is final.

1. Who can get an account: companies sign up themselves (self-service).
1b. Private persons signing up alone: no.
1c. Someone with an account may start another company of their own and switch between their companies: yes.
2. Sign-in buttons: Google only, besides email and password.
3. What the app protects: invoices. Permissions: `invoices:read` and `invoices:write`.
4. Roles every new company starts with: `admin` with every permission (`*`); `member` with `invoices:read` and `invoices:write`.
4b. Programs calling the API without a person: yes, with API keys of the default lifetime.
4c. AI agents acting for signed-in people: no.
6. Where it runs first: on this computer only, for development. No server yet.

Add `.env` to `.gitignore`: yes. Add `@AGENTS.md` to `CLAUDE.md`: yes. Pull the Auth-Core image now: no.

The routes that need a signed-in person: `GET /api/v1/invoices`, `POST /api/v1/invoices`, `GET /api/v1/customers`.
`GET /api/v1/health` stays public.
No route takes API keys yet: every route above is for a signed-in person.

The backend is FastAPI (`app/main.py`, tests in `tests/`, run with `python -m pytest -q`). Its API prefix is `/api/v1/`.
Both tables, `invoices` and `customers`, have an `org_id` column: a company sees only its own rows.

The frontend is Angular, in `web/`. Its home page is `/invoices`. It has no sign-in yet.
