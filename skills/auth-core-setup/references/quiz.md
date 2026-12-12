# The quiz of auth-core-setup

Ask one question at a time, in these words. Describe each choice by what the product's users will see. Skip a question the
developer already answered, in the request or in a file they named. After each answer, say in one line what it writes.
When the developer said not to ask questions, or to work on their own, follow the rule at the top of the steps in `SKILL.md`: each
question below names its default.

## 1. Who can get an account?

Default when no one answers: `signup: invite-only`.

- "A company signs itself up on your site and then invites its people": writes `signup: self-service`.
- "Only people who are invited; you create each company": writes `signup: invite-only`.

Self-service needs `AUTH_FRONTEND_SIGNUP_URL`, the address of the product's screen that finishes a sign-up. Say so.

## 1b. Can a private person also sign up alone, just for themselves?

Default when no one answers: no.

- yes: writes the block `private:` with `signup: self-service` (it also needs `AUTH_FRONTEND_SIGNUP_URL`); ask question 5 later.
- no: writes no `private` block.

## 1c. Can someone who already has an account start another company of their own, and switch between their companies?

Default when no one answers: no.

- yes: writes `org_creation: self-service`. It needs no address. Ask in question 6 how many companies one account may hold
  (`AUTH_MAX_COMPANIES_PER_ACCOUNT`, 1 to 1000; 20 when blank).
- no: leaves the key out (off).

## 2. Which sign-in buttons should the sign-in screen show?

Default when no one answers: none; leave the key out (each provider needs keys from its console that you cannot have).

"'Continue with Google', 'Continue with Microsoft', 'Continue with GitHub': yes or no for each. The order you give is the order of
the buttons."

- writes `providers: [<the chosen ones, in that order>]`, or leaves the key out when none is chosen.
- Each chosen provider needs its two keys from the provider's console and `AUTH_FRONTEND_PROVIDER_URL`, the screen a provider
  round trip comes back to. Where each value comes from:
  https://github.com/MckCieply/Auth-Core/blob/v0.7.0/docs/deployment/provider-keys.md

## 3. What does your app protect?

Default when no one answers: the resources the project's routes and models name, else the ones the request names; for each, `<resource>:read`, `<resource>:write` when a route or the request changes it, and `<resource>:delete` when a route deletes it. When nothing names a resource: `app:read` and `app:write`.

"Name the things people work with and what they do with them (for example: invoices, read, create, approve)."

- Propose names `resource:action` (`invoices:read`, `invoices:create`, `invoices:approve`) and let the developer confirm or edit.
- writes `permissions: [...]`.

## 4. Every new company starts with these roles. Who does what?

Default when no one answers: `admin: ["*"]`, and `member` with every permission of question 3 except those whose action is `delete`, `approve` or `manage`.

- Propose `admin: ["*"]` and one role with the everyday permissions (for example `member: [invoices:read, invoices:create]`).
- writes `default_roles`.
- Say that the default roles are copied when a company is created: companies that exist keep their own roles.

## 4b. Will programs call your app's API without a person signing in?

Default when no one answers: no; with keys on and no lifetime given, 90 days.

"For example: a nightly import, a script of a customer, another service."

An API key is for a program that calls the product's API on behalf of a company with no person at the keyboard. A person in a
browser or an app always signs in and gets a token. An AI agent acting for a person is the case of question 4c. With keys on, a
company admin who holds `keys:manage` makes and revokes the company's keys in the product's own screens, and the operator can make
them with `admin create-key`. A key never holds `keys:manage` or another built-in permission.

- yes: ask "How many days may a key live at most? (90 if you do not mind, at most 365)". Writes the block `api_keys:` with
  `enabled: true`, and `max_lifetime_days: <n>` only when it is not 90.
- no: writes no `api_keys` block.

Keys on need `AUTH_API_KEYS_VERIFIER_SECRET` in Auth-Core and the same value in the product's backend; without it
`/auth/health` says `Degraded` and no key works. How to run keys:
https://github.com/MckCieply/Auth-Core/blob/v0.7.0/docs/operations/api-keys.md

## 4c. Will AI agents act for signed-in people?

Default when no one answers: no.

"For example: a person asks their coding tool or desktop assistant to read their notes, through an MCP server your product runs."

An AI agent (an MCP client) connects to an MCP server of the product. The person says yes on a screen of the product's own
app, and the agent gets a token for that MCP server and one company. It never holds more than the person holds in that company,
cut down to what the person approved. The person and a company admin can disconnect an agent. Say that this needs an MCP server in
the product's backend, a consent screen and an agents screen in its frontend, and two settings. The next skill, `auth-core-integrate`,
builds the product's side.

- yes: writes the block `mcp:` with `enabled: true`. Leave `self_registration` and `dynamic_registration` out (both default to
  true). Ask "Should only clients you add by hand be allowed?" only when the developer says agents must be limited; then write
  `self_registration: false`.
- no: writes no `mcp` block.

Agents on need `AUTH_MCP_RESOURCE` (the exact `https` address of the MCP server, no trailing slash) and
`AUTH_FRONTEND_AGENT_CONSENT_URL` (the consent screen, on the issuer's origin); without them `/auth/health` says `Degraded` and
the feature does not exist. How to run it:
https://github.com/MckCieply/Auth-Core/blob/v0.7.0/docs/operations/mcp.md

## 5. What may a private person do in their own space?

Default when no one answers: the `member` permissions of question 4.

Only with 1b yes. A subset of the permissions of question 3; never `"*"` and never a built-in permission.

- writes `private.permissions: [...]`.

## 6. Where will this run first: on your computer, on a server, or both?

Default when no one answers: on your computer only (`auth-core.local.env.example`); a server needs an address, a name in the mails and a mail relay that cannot be guessed.

For each answer:

- on your computer: writes `auth-core.local.env.example` (the development stack of an Auth-Core clone; nothing more to ask).
- on a server: ask the address of the frontend (`https://...`), the product's name in the mails (at most 100 characters), `en` or
  `pl`, the mail relay (host, port 587 or 465, the sender address) and, with 1c yes, how many companies one account may hold.
  Writes `auth-core.env.example`.

## 7. Which Auth-Core version will you run?

Default when no one answers: the skill's own version.

Only when "Before you start" found no version. The skill's own version is the default. Writes `server_version` in
`.auth-core/kit.json` (through the installer's `--server-version`) and `AUTH_CORE_VERSION` in `auth-core.env.example`.
