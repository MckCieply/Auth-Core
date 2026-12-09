# Connecting an Angular app to Auth-Core

This guide takes an Angular 21 app from "no login" to "people sign in, keep the session when the page is reloaded, reset a
forgotten password, confirm their email and join a company from an invitation, and see only what their role allows", in seven
steps. It points at a small working app in this repository, the **notes** frontend in
[`samples/notes-web/`](../../samples/notes-web/), and every file it names exists there: when a step is unclear, read the file.

What you get: four files that you copy (a service, an interceptor, a guard and the account API they use) and the screens that the links in Auth-Core's mails
open. The access token lives in memory only; the refresh token is Auth-Core's `HttpOnly` cookie
([ADR 0004](../adr/0004-same-origin-cookie-refresh.md)), which the app never sees. The app does not decode the token: it asks
`GET /auth/me` who the person is and what they may do. Your backend checks the token itself
([`python-fastapi.md`](python-fastapi.md) is the guide for a Python one).

Needs: Angular 21 (standalone components; zoneless or not), `HttpClient`, the router, and Auth-Core mounted at `/auth`
([ADR 0002](../adr/0002-headless-rest-api.md)).

## 1. Put the app, `/auth` and `/api` on one origin

The refresh cookie is `Secure`, `SameSite=Strict` and set for the path `/auth`, so the browser sends it only to the origin that set
it. There is no CORS: the app, Auth-Core and your API are on one origin behind a proxy, and the app calls them with relative URLs
(`/auth/...`, `/api/...`).

The sample's proxy is Caddy: [`samples/notes-web/Caddyfile`](../../samples/notes-web/Caddyfile) sends `/auth/*` to Auth-Core,
`/api/*` to the product's service and every other path to the built app, with `index.html` as the answer to a path with no file
extension (the router owns those paths). A path with an extension that is not in the build (`/missing.js`) is a `404`: a broken
build then shows as an error, and a browser never runs HTML as a script. The rule looks at the last segment of the path: a route of your
app whose last segment has a dot (`/notes/john.doe`) is a `404` too, so keep dots out of the last segment of a route (put the value in
a query, `/notes?name=john.doe`, or end the path in a slash); a dot in an earlier segment (`/a.b/c`) is fine. `/auth` and `/api` are
matched in lower case only. The sample's proxy answers only to the host names it is reached by (`localhost` and `127.0.0.1`) and turns
off the file server's canonical-URI redirects, which could be made to redirect to another site; your proxy should answer only to the
names of your product, and not redirect on a path it has rewritten. The compose overlay that builds and runs it is
[`samples/notes-web/compose.yml`](../../samples/notes-web/compose.yml).

While you work on the screens, `ng serve` can stand in for the proxy:
[`samples/notes-web/proxy.conf.json`](../../samples/notes-web/proxy.conf.json) sends `/auth` and `/api` from the dev server to the
stack, so the browser still sees one origin.

**WebKit (Safari) and plain HTTP.** WebKit keeps a `Secure` cookie set over `http://localhost` but never sends it back, so on a
developer machine a session cannot survive a reload there. The sample's Caddyfile therefore also serves `https://localhost:8443`
with a certificate from Caddy's own authority; a browser warns about it, and the end-to-end tests accept it. In production you have
real HTTPS and this does not arise.

## 2. Copy `samples/notes-web/src/app/auth/` and register the initializer, the interceptor and the guard

Copy the files of [`samples/notes-web/src/app/auth/`](../../samples/notes-web/src/app/auth/) into your app:
`auth.service.ts` (the token, the session, `login`, `completeSignup`, `logout`, `refresh`), `auth.interceptor.ts` and `auth.guard.ts`,
and a fourth file, [`account-api.ts`](../../samples/notes-web/src/app/account-api.ts), from the folder above them into the folder
above your `auth/`. The service and the account API import each other by relative path (`auth.service.ts` imports
`'../account-api'` and `account-api.ts` imports `'./auth/auth.service'`), so keep that layout or change both imports. The four
files depend on nothing else of the sample. Register them in your application config
([`app.config.ts`](../../samples/notes-web/src/app/app.config.ts)):

```ts
export const appConfig: ApplicationConfig = {
  providers: [
    provideRouter(routes),
    provideHttpClient(withInterceptors([authInterceptor])),
    // Before the first route is resolved: is there a session to resume? (POST /auth/refresh with the cookie)
    provideAppInitializer(() => inject(AuthService).start()),
  ],
};
```

and put the guard on every route that needs a person
([`app.routes.ts`](../../samples/notes-web/src/app/app.routes.ts)):

```ts
{ path: 'notes', component: NotesPage, canActivate: [authGuard] },
```

How it behaves:

- **At start** the app calls `POST /auth/refresh` once. `200` keeps the token and asks `GET /auth/me`; `401` means nobody is
  signed in; anything else (or no network, or no answer within 10 seconds) also leaves nobody signed in, and the bar says the server
  cannot be reached.
- **A screen** reads `AuthService.me()` (email, company, `org_kind`, roles, permissions) and `AuthService.token()` (a signal: `null` when nobody is
  signed in). Show a control only when `me().permissions` lists what it needs; the server still checks.
- **Sign-in** is `await auth.login(email, password)`, which answers `{ ok: true }` or `{ ok: false, failure }`; on success go to
  `safeReturnUrl(returnUrl)` (the guard file exports it: it follows only a path of your own app, never `//host`, `https://host` or
  a slash written as `%2f`). Give the result to `router.navigateByUrl`, never to `location.href` or `window.open`.
  See [`pages/login.ts`](../../samples/notes-web/src/app/pages/login.ts). A self-service sign-up ends in the same state: `await auth.completeSignup(token, password, companyName)` posts to `POST /auth/signup/complete`, which Auth-Core answers as it answers a login (the access token in the body and the refresh cookie), and it answers `{ ok: true }` or `{ ok: false, failure }` like `login`. On success open your product (the sample goes to `/notes`, replacing the screen of the used link, so that Back does not return to it). A private sign-up (spec 0010) names no company: pass `null` as the company name and the body holds the token and the password only.
- **Sign-out** is `await auth.logout()` and then `/login`; the token is dropped whatever the server answers
  ([`pages/notes.ts`](../../samples/notes-web/src/app/pages/notes.ts)).
- There is no refresh ahead of expiry: a token is renewed only after a `401`, which costs one extra request about every 10 minutes.

## 3. Say which paths get the token

The token goes only to your app's own origin, and only to paths on two lists at the top of `auth.interceptor.ts`:

```ts
export const TOKEN_PATH_PREFIXES: readonly string[] = ['/api/', '/auth/org/', '/auth/account/agents/', '/auth/oauth/requests/'];
export const TOKEN_PATHS: readonly string[] = [
  '/auth/me', '/auth/org', '/auth/orgs', '/auth/account', '/auth/account/confirm', '/auth/providers/connect',
  '/auth/account/logins/unlink', '/auth/account/password', '/auth/account/agents',
];
```

`/auth/account` is the self-deletion of a private account (spec 0010): it needs the token too. The company paths are `/auth/org/` as a
prefix and `/auth/org` and `/auth/orgs` as exact entries, because a bare prefix `/auth/org` would also match look-alike paths such as
`/auth/organizations` and send them the token.

Edit them to the paths of your own backend (`/api/` is the sample's). It never adds the token to another origin or to the other
`/auth` endpoints (`/auth/login`, `/auth/refresh`, `/auth/switch`, the mail-link endpoints, `/auth/options`, `/auth/signup`), and a path that only looks like one after `..` is
resolved does not count. [`samples/notes-web/src/app/auth/auth.interceptor.spec.ts`](../../samples/notes-web/src/app/auth/auth.interceptor.spec.ts)
shows the cases.

## 4. Build the screens for the mail links, and point Auth-Core at them

Auth-Core's mails carry a link to your app; you build the screens, it sends the mails. Six screens (four of them open from a mail
link), and the settings that say where the links go (`Auth:App:FrontendUrls:ResetPassword`, `VerifyEmail` and `AcceptInvite`, and, only if your
product lets visitors start a company on their own, `CompleteSignup`; as environment variables `Auth__App__FrontendUrls__ResetPassword` and so on,
see the `auth` service in [`compose.yml`](../../samples/notes-web/compose.yml)). Each link is that URL plus `?token=<43 characters>`. Outside Development the
URLs must be `https`. Self-service sign-up is off until the product's manifest says `signup: self-service` **and** `CompleteSignup` is set
([`docs/deployment/vps.md`](../deployment/vps.md)); the sign-in screen asks `GET /auth/options` and offers "Create an account" when the answer says `self-service` for `signup` or for `private_signup` (for example `{"signup":"self-service","private_signup":"off"}`
for a product with company sign-up only), so a product does not repeat its manifest in its frontend. `private_signup` says whether a private person may sign up alone (spec 0010); the sign-up screen draws the choice "Organization / Private person" only when both are on. The sample waits at most 10 seconds for this call and reads a slower one as "off", so a hung call never leaves the sign-up screen empty.

| Route | The screen | Calls |
| --- | --- | --- |
| `/reset?token=` | new password, twice; the rules it did not meet; "link used up" | `POST /auth/password/reset` |
| `/verify?token=` | confirms on opening; a form to ask for a new link when it is used up | `POST /auth/email/verify`, `POST /auth/email/verify/request` |
| `/invite?token=` | "Join {company} as {role}" and, for an address with no account (the preview's `has_account` `false`), the email and the password, twice; for an address that has an account of any kind (`has_account` `true`) the line "You already have an account with {email}. Accepting adds {company} to it; everything else stays as it is." and one button, "Accept the invitation", which sends the token alone and no password; below it the provider buttons | `POST /auth/invites/preview`, `POST /auth/invites/accept` |
| `/signup` | "Organization / Private person" when `GET /auth/options` says both are on (with one on, that one); the email, and for an organization the company name; always "Check your inbox"; the wait on a `429`; "closed" on `signup_disabled` | `POST /auth/signup` (`kind` `private` for a private person, with no `company_name`) |
| `/complete-signup?token=` | the address (read-only); for an organization the company name (editable); the password, twice; the rules it did not meet; "link used up" with a way to sign up again; "an account already exists" with a way to sign in; on success the person is signed in and the notes screen opens | `POST /auth/signup/preview` (it says `kind`), `POST /auth/signup/complete` (answers as `POST /auth/login` does: the access token and the refresh cookie) |
| `/forgot` | email; always the same answer | `POST /auth/password/forgot` |

The screens are in [`samples/notes-web/src/app/pages/`](../../samples/notes-web/src/app/pages/); the calls are in
[`samples/notes-web/src/app/account-api.ts`](../../samples/notes-web/src/app/account-api.ts); the words are all in
[`samples/notes-web/src/app/texts.ts`](../../samples/notes-web/src/app/texts.ts), so that a product changes them (or translates them) in one place.

Three rules the sample follows, and you should too:

- **The token leaves the address bar at once.** A screen reads `token` from the URL once and removes it with a router navigation that replaces the
  history entry (`replaceUrl`, [`pages/token-from-url.ts`](../../samples/notes-web/src/app/pages/token-from-url.ts)), so it stays out of
  the browser's history, of what a person copies and of the router's own copy of the address (`router.url`). The navigation lands on the
  same route, so the router keeps the screen and it makes no second call. The page that is served has `Referrer-Policy: no-referrer` (step 6), so the token is not sent on as a
  referrer either. The token stays in memory, so after a server error the verify, invite and complete-signup screens offer "Try again" with it: a reload
  would find no token in the address bar and call the link used up.
- **Password rules are Auth-Core's.** A `weak_password` answer names the rules not met (`too_short`, `requires_upper`,
  `requires_lower`, `requires_digit`); show one line each, and do not repeat the policy in your app. The reset, invite and complete-signup screens
  share one list of lines, [`pages/password-rules.ts`](../../samples/notes-web/src/app/pages/password-rules.ts).
- **Do not put an email in the URL.** After an invitation is accepted the sample opens `/login` with the address filled in, passed in
  the router's navigation state. The same holds after a sign-up is completed: the completion signs the person in (Auth-Core answers as it answers a login) and the screen opens the notes in place of itself, so the address is in no URL and no sign-in screen is shown; the password was chosen at the link, never on the sign-up form.

**Mind the logs.** The address bar and the referrer are covered, but the request itself, `GET /reset?token=...`, still reaches your
proxy and your web server, and most of them write the whole line to an access log, token included. Keep the proxy's and the server's
access logs off for `/reset`, `/verify`, `/invite`, `/complete-signup`, `/auth/providers/*/start` and `/auth/providers/*/callback` (spec 0011: the start's query holds an invitation
token as `invite=`, the callback's holds `code=` and `state=`), or have them scrub the query string from what they write (`token=` on the first four paths, the
whole query on the provider paths), and keep any log
that does hold one as private as a password. A token is single-use and expires, but one that is still valid in a log is a way into
someone's account. (The sample's Caddy writes no access log.)

## 5. Handle the answers in the interceptor's table

The interceptor handles the answers to the requests that carry the token:

| Answer | Reaction |
| --- | --- |
| `401` | One refresh, then the request again, once. Requests that get `401` while a refresh runs wait for that refresh instead of starting another. |
| `401` from that refresh | The token is dropped; the person goes to `/login?returnUrl=<the current path>`. |
| `403 {"error":"forbidden"}` | The message "You don't have access to this." No refresh. |
| `403 {"error":"permissions_changed"}` | One refresh, so that the new token carries the current role, then the request again, once. The person's details are asked again too. |
| `503 {"error":"auth_unavailable"}` | A bar: "Try again shortly." The person stays signed in. |

Every other answer reaches the screen that asked, untouched: no refresh, and the person stays signed in. That includes the notes
service's own errors (`503 {"error":"database_unavailable"}` means "try again later", also `500`, `404` and `405`); the notes screen
shows the common "Something went wrong. Try again." for a list or a save that failed. A call to your own origin that is not answered within 30
seconds (`REQUEST_TIMEOUT_MS` in `auth.interceptor.ts`) fails the same way, so that no screen waits for ever; raise it for calls that
take longer, such as an upload. Giving up cancels the request in flight and ends the whole chain (no second try; a refresh that was
already running goes on, and if it ends the session the person still goes to `/login`): the interceptor is built from observables, not promises, for that reason; keep it so if you change it.

Every error body of Auth-Core also carries `docs_url`, the address of the code's section of the [error page](errors.md), for example
`{"error":"no_membership","docs_url":"https://mckcieply.github.io/Auth-Core/developers/errors/#no_membership"}`. Show `error`, or the
message your table maps it to; log `docs_url` or put it behind a "details" link; never parse it or branch on it. Only `error` and the status
are the contract.

The `403 permissions_changed` and `503 auth_unavailable` answers are what Auth-Core's company API and a product's backend (the Python
package, for one) answer; see the specs [0005](../superpowers/specs/0005-tenancy-and-rbac.md) and
[0006](../superpowers/specs/0006-python-consumer-package.md). The messages are drawn by the shell
([`samples/notes-web/src/app/app.ts`](../../samples/notes-web/src/app/app.ts)) from `AuthService.notice()`; the bar has no timer.

## 6. Set the headers on the app's responses

The app's own responses (not `/auth` and `/api`, which set theirs) carry:

| Header | Value |
| --- | --- |
| `Content-Security-Policy` | `default-src 'self'; script-src 'self'; style-src 'self' 'nonce-<n>'; connect-src 'self'; img-src 'self' data:; frame-ancestors 'none'; base-uri 'self'; form-action 'self'` |
| `Referrer-Policy` | `no-referrer`, because the mail links carry a token in the URL |
| `X-Content-Type-Options` | `nosniff` |
| `Cache-Control` | `no-cache` on every response that is `index.html`, including the answer to an unknown path; hashed `.js` and `.css` files may be cached |

`<n>` must be new for every response: Angular adds component styles as `<style>` elements while it runs, and they carry the nonce.
Three things make that work, all in the sample:

- `index.html` has `<app-root ngCspNonce="...">`, and the server writes the same nonce into that attribute and into the header
  ([`samples/notes-web/src/index.html`](../../samples/notes-web/src/index.html)). The sample's Caddy does it with its `templates` directive and the
  request's own id ([`Caddyfile`](../../samples/notes-web/Caddyfile)). Note the backticks in the template inside the attribute: the
  Angular build rewrites double quotes there.
- The build does not inline critical CSS, which would put an `onload` and a `<style>` into `index.html`
  (`optimization.styles.inlineCritical: false` in [`angular.json`](../../samples/notes-web/angular.json)), so `index.html` holds no
  inline script, style or event handler.
- `'self'` stays next to the nonce in `style-src`: the build's stylesheet is a file of the app. There is no `'unsafe-inline'`.

The test that checks all of it in a real browser is
[`e2e/07-headers.spec.ts`](../../samples/notes-web/e2e/07-headers.spec.ts).

## 7. Check on a real phone, once deployed

The sample's tests run WebKit with a phone's screen, not a phone. Once your app is deployed with a **real certificate**, check this
once on a real phone (iOS Safari and Android Chrome), because cookie handling differs between engines:

- [ ] Open the app and sign in. You land on the page you asked for (or the default page).
- [ ] Reload the page. You are still signed in, and the sign-in screen does not flash.
- [ ] Close the browser completely and open the app again. You are still signed in (the refresh cookie outlives the browser).
- [ ] Open a link from a reset mail (and an invitation, a verification mail and a sign-up mail). The screen opens and the address bar does not show
  the token.
- [ ] Sign out. A reload shows the sign-in screen.
- [ ] Wait out the access token (10 minutes) with the page open, then do something that calls your API. You stay signed in: one
  refresh happens and the request goes through.
- [ ] **On iOS, also from the home screen:** add the app to the home screen, open it from there, and sign in, reload and sign out. An
  app opened from the home screen can have cookies of its own on iOS.

Known limits, in the spec's words: another open tab keeps its token until it expires (up to 10 minutes) after a sign-out in one tab,
because tabs are not synchronised; and a token in memory can be read by script running in the page, which the
`Content-Security-Policy` of step 6 limits to your own files.

## Several companies (spec 0015)

One account can belong to several companies (and at most one personal space), each with its own role. Every session works in one of them,
the **session's company**: the access token's `org_id` names it, a refresh keeps it, and the other devices of the person keep theirs. A
product that never switches sees no change. Today a second membership comes from the development seed (`Auth:DevSeed:SecondOrgName`, which puts
the first seed user in a second company as a plain member), from tests, from `POST /auth/orgs` ("Creating another company" below) and, since spec 0017, from an invitation to an account that already exists ("Private accounts" below).

- **Listing:** `GET /auth/orgs` with the access token answers `{"orgs":[{"id","name","kind","role":{"id","name"},"current"}]}`: every
  space of the person, ordered by name (ignoring case), then id; `current` is `true` for the one named by the token's `org_id`. A personal space
  is listed as `private` with `kind` `personal`: hide the entries of that kind if your product has no use for them. `/auth/orgs` starts with
  `/auth/org`, so the interceptor's list of step 3 already sends the token to it. After a removal from the token's company no entry is `current`.
- **Switching:** `POST /auth/switch` with `{"org_id": "<id>"}` and the refresh cookie (no access token) answers as `POST /auth/refresh` does:
  a new access token in the body and a new cookie, for the chosen space. Keep the token as the same session, ask `GET /auth/me` again and
  reload your data. `404 not_found` means the id is not one of the person's spaces (read the list again; the cookie still works); `401` is a
  refresh that failed (`invalid_grant`): open `/login`, and do not run the refresh-and-retry of step 5, because the switch is itself a refresh;
  `400` is a body that is not `{"org_id": "<uuid>"}` sent as `application/json` (a form post is `400`), `415` is a JSON body declared in a charset other than UTF-8; `503` keeps the session, as at a refresh. The sample's `auth.service.ts` has `orgs`
  (the last list), `loadOrgs()` and `switchTo(orgId)`, and `pages/notes.ts` draws the picker in the account bar when the list has more than
  one entry: each company by name, the personal space as "Private", the current one marked.
- **The sample's walk-through** of the picker, the switch and its failures, and the tests that cover them, is in the
  [README of `samples/notes-web`](../../samples/notes-web/README.md).
- **The company used last:** a sign-in lands in the company the person used last (set by a sign-in or a switch; a refresh does not write
  it), so a person who never switched lands where they always did.
- **Reload per-company data when `org_id` changes.** Your product keeps its data under the token's `org_id`, so everything on screen that
  belongs to a company must be read again after a switch **and after a refresh that returns another `org_id`**: the cookie is shared by
  every tab of the browser, so a switch in one tab moves the others at their next refresh, and within the 15-second grace window a
  tab that refreshes with the old cookie can put the device back in the old company (after the window the old cookie is a used-up token again: reuse detection, `refresh.reuse_detected`, ends the session). After every refresh the sample reads `GET /auth/me`, and when
  `org_id` changed it reloads the notes and shows "Switched to {name} in another tab."
- **A removal signs out only the devices that work in that company.** Removing a person from a company ends the sessions whose
  company it was, at their next refresh or switch (`401 invalid_grant`); the person's sessions in other companies go on, and a new sign-in lands
  in the company used last among the rest. Their access token still works at your backend until it expires (at most 10 minutes), while
  `GET /auth/me` and the company API refuse it at once with `403 permissions_changed`.

## Creating another company (spec 0016)

A signed-in person can start another company. It is off until your manifest says `org_creation: self-service`; an instance that does not
opt in sees no change.

- **Offer it from `GET /auth/options`.** The answer has `org_creation`, `self-service` or `off`: show "New company..." only for
  `self-service`. The sample reads it once when the notes page starts (`pages/notes.ts`, through `account-api.ts`) and adds "New company..." as
  the last entry of the picker, also for a person who has only one space; the entry opens a small form with the name.
- **Create:** `POST /auth/orgs` with the access token and `{"name": "<1 to 100 characters>"}` as `application/json`. The answer is `201` with
  the entry of `GET /auth/orgs` for the new company (`id`, `name`, `kind` `organization`, `role`, `current` `false`). The person is its first
  admin and the company has a copy of the default roles. Any signed-in account may create, a private one included; its personal space stays.
  Creating does not move the session: the token and the cookie are unchanged.
- **Switch after the `201`.** Call `POST /auth/switch` with the new `id`, as the picker does, then ask `GET /auth/me` and reload. The sample's
  `createCompany(name)` in `auth.service.ts` does both. If the switch fails after the `201`, the company exists and the next `GET /auth/orgs`
  lists it.
- **The product's data in the new company starts empty.** Your product keeps its rows under the token's `org_id`, and the new company has none:
  show the empty state (the sample shows no notes), and write nothing for it until the person adds something.
- **The answers.** `403 org_creation_disabled`: the switch is off (hide the entry, as the sample does, with "Creating companies is turned
  off."); `409 company_limit_reached`: the account is in as many companies as `Auth:Tenancy:MaxCompaniesPerAccount` allows (20 by default; the
  personal space is not counted); `400 invalid_request`: a name or a body that breaks the rules; `403 permissions_changed`: the account is gone
  or has no membership any more, so read the list again; `401`: refresh as for any call. `415` is a JSON body declared in another charset.
  The per-IP `invite` limit counts it.
- **Deleting an account that is still in a company.** `DELETE /auth/account` answers `403 company_member` to an account that holds its
  personal space and a company, whichever space the token names: no company is deleted with an account and none loses its admin. Tell the
  person to delete their companies (`DELETE /auth/org`, which an admin does with the company's token) or to ask their admins to remove them, then to
  delete the account. The sample's section is on `/settings` (spec 0012), not on the notes screen; it reads `GET /auth/orgs` and, when a company is
  listed, shows "You are still a member of {names}. Delete those companies or ask their admins to remove you, then delete your account." and no
  button, so nothing is deleted; the server's
  `403 company_member` stays the guard for a company created in another tab in between (then the notes are already gone, as after a wrong
  password).

## Private accounts (spec 0010)

When your manifest says `private.signup: self-service`, a person can sign up alone. Your screens tell the two kinds apart by `me().org_kind`:
`personal` for a private account (its `org_name` is `private` and its role `private`), `organization` for a company member. The sample shows
"Private account" and no company or role to a private account, and "Team" only to a company member who holds `members:manage`
([`pages/notes.ts`](../../samples/notes-web/src/app/pages/notes.ts)).

- **"Delete account"** is for a private account only. Delete your product's data first, with an endpoint of your own backend that deletes
  what belongs to the token's `org_id` (the sample's `DELETE /api/me`), and call `auth.deleteAccount(password)` (`DELETE /auth/account`) only
  after its `204`: Auth-Core does not tell your product that an account is gone. Warn first ("This deletes your account and all your notes. It
  cannot be undone."), ask for the password on the same screen, and on `403 wrong_password` say what happened: the data is gone, the account
  is not. A `429 too_many_attempts` is the lockout: show the wait. On success open the sign-in screen.
- **An invitation to an address that has an account** (spec 0017), a private account or a company member's: the preview answers
  `has_account` `true` (and `org_id`, the invited company's id). Show one line saying the company is added to the account and
  nothing else changes, with one button that sends `{"token"}` and no password; a `password` that is sent is not used. The acceptance
  adds the membership and nothing more: the account keeps its password, its other companies, its personal space and its sessions, and
  the new company is in `GET /auth/orgs` at once with `current` `false`. After the `204` move only the same person, and only
  with `POST /auth/switch` and the preview's `org_id`: the sample does it when `GET /auth/me` names the invited address (equal up to
  ASCII case) and otherwise opens `/login` with the address, because the open session may be another person's. `409 already_member`
  now means a member of the invited company only. `leave_private_account: true` is still accepted for a screen built for spec 0010: it
  deletes the personal space on purpose, and the sample no longer sends it
  ([`pages/invite.ts`](../../samples/notes-web/src/app/pages/invite.ts)). The server no longer answers `409 private_account_exists`; the
  sample keeps the string for an older server and shows the generic error for it.
- **Removing a member deletes the account only with its last space** (spec 0015), and deleting a company does the same for every member, the
  admin included: a person who is a member of another space keeps the account. Say so in the confirmation of your own team screen, with the
  sample's sentence: "This person loses access to this company. Their account is deleted if this company is their last."
  ([`pages/team.ts`](../../samples/notes-web/src/app/pages/team.ts)). A person whose account is deleted can be invited again, as a new
  account.
- **Personal data after deletion:** Auth-Core deletes the account and what it holds of it, keeps the audit rows that name it (its id, its
  address and the client addresses) for their 90 days by default on the legitimate interest of security, and backups keep everything until they are
  rotated ([threat model](../security/threat-model.md), "Account deletion and personal data"). Your product's data is yours to delete.

## Google, Microsoft and GitHub (specs 0011 and 0012)

When `GET /auth/options` lists `providers` (`["google","microsoft","github"]`, in the manifest's order), draw one button per name, first on the
sign-in, sign-up and invitation screens, then "or" and the form. **A button is a link, not a call**: `<a href="/auth/providers/google/start">`
(on `/invite` with `?invite=<the token>`). The browser leaves for the provider and comes back
to your return screen ([`pages/provider-buttons.ts`](../../samples/notes-web/src/app/pages/provider-buttons.ts)).

- **The return screen** (the sample's `/provider-return`, the address of `Auth:App:FrontendUrls:ProviderReturn`) reads the fragment once,
  `#ticket=...&purpose=...` or `#error=...&purpose=...`, and removes it from the address bar with a navigation that replaces the history
  entry **before** it calls anything; when it cannot remove it, it sends nothing and says that the sign-in failed
  ([`pages/provider-return.ts`](../../samples/notes-web/src/app/pages/provider-return.ts)). The errors are `cancelled`, `invalid_state`,
  `provider_unavailable` and `provider_error`: each gets a sentence and the way back to the sign-in screen, and a value you do not know is
  read as `provider_error`. Keep the ticket in memory and in the router's navigation state only: never in a URL, `localStorage` or
  `sessionStorage`. The router keeps that state in the browser's history entry of the next screen, so a screen that has spent the ticket, or
  no longer needs it, replaces its entry without the state (the sample's notes screen does for a `reauth` ticket). The sample keeps one
  thing in `sessionStorage`: the name of the provider the person chose (the fragment does not carry it), for the sentence of the link
  screen; and, only after a button that starts a round trip whose ticket comes back to the app ("Confirm with {provider}", "Connect"), a one-shot
  flag (`notes-web.reauth`, `<target>:<the time it was set>`, the target being `delete_account`, `delete_company`, `confirm`, `confirm_keys` or `connect`) that the
  return screen reads and clears: it hands a ticket on only when a flag of the fitting target is there and not older than 10 minutes (the life of
  the state of the round trip), and otherwise goes to the sign-in screen and sends nothing, so that a forged link `#ticket=...&purpose=reauth`
  cannot open the delete section, also after a confirmation that was abandoned. Never the ticket, the address or the kinds.
- **The exchange.** `POST /auth/providers/exchange` `{"ticket"}` answers as a login does (the token and the refresh cookie), or
  `{"next":"link","email","email_verified"}` (open the link screen), or `{"next":"finish_signup","email","kinds"}` (open the finish
  screen), or an error that the sample words one by one: `invalid_ticket` (too late, used, or another browser: start again), `no_email`,
  `no_account`, `already_registered`, `no_membership`, and for an invitation `invalid_token`, `address_mismatch`, `already_member`
  (a member of the invited company), `already_registered` (spec 0017: the address has an account and the provider's identity is not one of its
  logins; the person accepts with the button of `/invite` and signs in) and `provider_already_linked`. When the identity is one of the
  account's logins, an invitation joins the company and signs the person in to it, with the answer of a login. A `429` keeps the ticket and shows "Try again". The cookie `auth_pt` goes along by
  itself; the call needs no access token, so leave the provider paths out of the interceptor's token paths.
- **The link screen** asks the password of the existing account once (`POST /auth/providers/link`); when `email_verified` is `false` it
  says so and adds a link to sign-up above the same password form, because the provider did not prove the address and the person may have
  no account ([`pages/provider-link.ts`](../../samples/notes-web/src/app/pages/provider-link.ts)). A wrong password is `401` and the ticket stays
  usable for a retry; after ten failed attempts at the sign-in and the link together the address answers `429 too_many_attempts`. **The finish screen** shows the
  address read-only, the choice when `kinds` holds both, the company name for an organization, and no password
  (`POST /auth/providers/finish`, [`pages/provider-finish.ts`](../../samples/notes-web/src/app/pages/provider-finish.ts)).
- **"Delete account" without a password.** `GET /auth/me` says `has_password` and `linked_providers`. For `has_password: false` show one
  "Confirm with {provider}" link per linked provider to `start?purpose=reauth` (and remember in the tab that you started one, for 10 minutes: see the flag
  above); back with the ticket (purpose `reauth`) and that memory, delete your data
  and then call `DELETE /auth/account` with `{"provider_ticket"}` (the ticket is good for 5 minutes and once). `reauth_failed` means
  confirm again; `password_required` and `reauth_required` mean the account changed: ask `GET /auth/me` again and redraw
  ([`pages/delete-account.ts`](../../samples/notes-web/src/app/pages/delete-account.ts); since spec 0012 the section is on `/settings`). A
  private-only account deletes as before; an account that is in any company shows "You are still a member of ..." and no button (the
  `403 company_member` of spec 0016 stays the last guard).
- A person who signed up with a provider has no password; "Forgot your password?" sets one.
- **Deleting a company** (spec 0012). `DELETE /auth/org` takes `{"name","password"}` or, for an admin without a password,
  `{"name","provider_ticket"}` with a `reauth` ticket (the round trip armed for the team screen). The sample compares the typed name with
  `org_name` of `GET /auth/me` first, confirms the password with `POST /auth/account/confirm` before any data goes, then deletes its own data
  (`DELETE /api/org` of notes-api) and only after its `204` calls `DELETE /auth/org`, then signs out
  ([`pages/delete-company.ts`](../../samples/notes-web/src/app/pages/delete-company.ts)). **Warning (risk 51):** a product's own deletion of a
  company's data must be limited to holders of `org:delete` and should confirm the person first; an admin without a password, or a ticket
  that expires between your deletion and Auth-Core's, still leaves a company with no data.

## The settings screen (spec 0012)

The sample's `/settings` ([`pages/settings.ts`](../../samples/notes-web/src/app/pages/settings.ts)) shows the person's sign-in methods (the
password, and one row per provider: "Connected" with "Disconnect", or "Connect"), the password ("Change password", or "Set a password" with
"Send me a link", which calls `POST /auth/password/forgot` with the account's address) and "Delete account".

- **The four endpoints** need the access token **and** the refresh cookie: `POST /auth/account/confirm` (`{"password"}` or
  `{"provider_ticket"}`), `POST /auth/providers/connect` (`{"ticket"}` of a round trip with `purpose=connect`), `POST
  /auth/account/logins/unlink` (`{"provider"}`) and `POST /auth/account/password` (`{"current_password","new_password"}`). Add the four
  paths to the interceptor's exact token paths (step 3). The refresh cookie goes along by itself (`Path=/auth`).
- **The window.** `GET /auth/me` says `confirmed_until`: the end of the 5-minute confirmation window of this device's session, or `null`.
  Before a connect or a disconnect, read it; when it is `null` or past, open "Confirm it's you" ([`pages/confirm-dialog.ts`](../../samples/notes-web/src/app/pages/confirm-dialog.ts)):
  the password, or one "Confirm with {Provider}" per linked offered provider (the round trip comes back to `/settings` with the window open,
  and the person clicks again), or, with neither, "Set a password first" and "Send me a link". A `403 confirmation_required` (the window
  closed meanwhile) opens the dialog too; a connect ticket refused that way is sent again after a password confirmation.
- **The renewed session.** The unlink and the password change answer as a login answers: store the new access token (the refresh cookie is
  already the new one). While one of them is in flight, send no other request with the refresh cookie (no refresh, no other settings call):
  the sample's interceptor holds every request to `/auth/` until it settles ([`auth/auth.interceptor.ts`](../../samples/notes-web/src/app/auth/auth.interceptor.ts)).
- **The company.** A settings endpoint acts in the company of the access token's `org_id`; after an unlink or a password change the new
  token is in the same company, with the same window. A client must not call a settings endpoint while a switch is on its way (they share the
  refresh cookie): the sample's `AuthService` waits.
- **`401 session_required`** means the session of this device is over: sign the person out to the sign-in screen ("Your session ended. Sign
  in again.") and do not refresh.
- **The answers**, one sentence each: `409 last_login`, `409 provider_in_use`, `409 provider_already_linked`, `403 address_mismatch`,
  `403 email_not_verified`, `403 no_email`, `400 invalid_ticket`, `403 reauth_failed`, `403 wrong_password`, `429` with the wait, `400
  weak_password` with the rules; `403 password_not_set` redraws from a fresh `GET /auth/me`. The link screen gains `409 provider_in_use`.
- **The return screen** handles `purpose=connect` (it sends the connect and opens `/settings` with the sentence) and a `reauth` return for the
  settings screen (it sends the confirmation and opens `/settings`), each only with the flag of its target.

## API keys (spec 0021)

With keys on (the manifest's `api_keys` block), a member who holds `keys:manage` can manage the company's API keys from your app. The
sample's `/keys` ([`pages/keys.ts`](../../samples/notes-web/src/app/pages/keys.ts)) lists the keys with "Revoke", and has a form "Create a
key".

- **When to show the way in.** `GET /auth/me` says `org_kind` `organization` and its `permissions` hold `keys:manage`. With keys off the
  permission does not exist, so no other call is needed.
- **The three endpoints**, under the company API's prefix `/auth/org`, which the interceptor already gives the token (step 3):
  `GET /auth/org/keys` (`{"keys":[...],"max_lifetime_days":n,"active_limit":n}`, each key with its `id`, `label`, `permissions`, `state`,
  `created_at`, `expires_at`, `revoked_at`, `created_via` and `created_by`: `{"user_id","email"}` while the maker is a member of the
  company, else `null`, as for the operator's keys, a removed member's and a deleted account's),
  `POST /auth/org/keys` (`{"label","permissions","days"}`, answering `201` with the `key`) and `DELETE /auth/org/keys/{id}` (`204`, also
  for a key that is already revoked).
- **The window.** The creation needs the refresh cookie too (it goes along by itself, `Path=/auth`) and the confirmation window of the
  settings screen: read `GET /auth/me` first, and when `confirmed_until` is `null` or past, open "Confirm it's you"
  ([`pages/confirm-dialog.ts`](../../samples/notes-web/src/app/pages/confirm-dialog.ts)). After a password the creation goes on at once;
  after "Confirm with {Provider}" the browser comes back to `/keys` with the window open, and the person clicks "Create" again. A `403
  confirmation_required` opens the dialog too. Listing and revoking need no window.
- **The key, once.** Show the `key` of the `201` with "Copy this key now. You will not see it again." Keep it in the component's memory
  only: never in storage, a cookie, the URL, the router's navigation state or the history entry. "Done", leaving the screen or a reload
  drops it. While the key is on show the sample hides the form, so a second creation cannot replace it before "Done"; if the browser
  refuses the clipboard, the sample says to select the key and copy it by hand.
- **The form.** Offer as checkboxes the product permissions the member holds (their `permissions` without the five built-in ones), and a
  lifetime from 1 to `max_lifetime_days`. When the list holds `active_limit` active keys, show "This company has the most active keys it
  may have. Revoke one first." instead of the form.
- **The answers**, one sentence each, shown above the list: `400 invalid_label`, `400 invalid_permissions`, `400 invalid_lifetime`, `403
  permission_not_held` (read `GET /auth/me` again), `409 key_limit_reached` (read the list again); `401 session_required` signs the person
  out as on the settings screen; `403 permissions_changed`, `403 forbidden` and `404 not_found` as on the team screen; `429` with the wait.
  When reading the list fails, the sample keeps the list it had and offers "Try again".
- **The return screen** gains the target `confirm_keys`: a `reauth` return with its flag sends the confirmation and opens `/keys`, and
  nothing else.

## Agent consent screen (spec 0023)

With MCP on (the manifest's `mcp` block, [the integration guide](mcp.md)), a person connects an AI agent to your product on a
screen of your app. Auth-Core serves no page ([ADR 0006](../adr/0006-agent-consent-in-the-consumer-app.md)). The sample's
`/connect-agent` ([`pages/connect-agent.ts`](../../samples/notes-web/src/app/pages/connect-agent.ts)) is the consent screen, and
`/agents` ([`pages/agents.ts`](../../samples/notes-web/src/app/pages/agents.ts)) lists the connected agents.

- **The route.** `/connect-agent` is the value of `Auth:App:FrontendUrls:AgentConsent` (`AUTH_FRONTEND_AGENT_CONSENT_URL` in
  production). It has no sign-in guard. With `?error=<code>` it shows one fixed sentence per code and nothing else, signed in or not,
  so nobody signs in only to read an error. The codes are `invalid_client`, `invalid_redirect_uri`, `unsupported_response_type`,
  `invalid_request`, `invalid_target`, `invalid_scope`, `temporarily_unavailable` and `login_required`; show a general sentence for
  any other code, and never echo a parameter. With `?request=<handle>` and nobody signed in, send the browser to the sign-in page
  with the full address in `returnUrl`.
- **The same origin and the binding cookie.** `GET /auth/oauth/authorize` sets a cookie `auth_ar_<label>` for the request, scoped to
  `/auth/oauth`. The approval API refuses a call without it. So the page must be served on the issuer's origin, behind the same proxy
  as `/auth`, so that the browser sends the cookie with your calls.
- **The request.** `GET /auth/oauth/requests/{handle}` (the person's token) answers the `client` (`id`, `name`, `method`
  `dynamic`, `operator` or `metadata_document`, `verified_host`, `redirect_host`, `local`), the `resource`, the
  `requested_permissions`, the `companies` the person belongs to (`org_id`, `name`, `kind`, `current`, `holds`) and `expires_at`.
- **What the screen must show.** The client's name as plain text, never as HTML, with "unverified" unless `verified_host` is set;
  the verified host or, otherwise, the redirect host; for a `local` client the warning "Approve only if you just started this from a
  program on this computer"; the resource; a company picker with the current company first; and the permissions as checkboxes, the
  held ones checked and the others disabled.
- **Approve.** `POST /auth/oauth/requests/{handle}/approve` with `{"org_id", "permissions"}` answers `{"redirect_to"}`. Load it
  (`location.assign`) only when it starts with the issuer's authorize address. It ends at the agent. **Deny** is
  `POST /auth/oauth/requests/{handle}/deny`, with no body, and answers `redirect_to` the same way; it needs no confirmation window.
- **The confirmation window.** Approving needs the confirmation window of the settings screen (spec 0012). A `403
  confirmation_required` opens "Confirm it's you" and the call is sent again; `401 session_required` signs the person out as
  elsewhere. A person who has no password confirms with a provider: the page keeps the handle in `sessionStorage` under
  `notes-web.agent-request` for 10 minutes, the provider round trip returns to `/connect-agent`, and the page reads the key back.
- **The answers.** `404 not_found` (unknown, expired or decided) and `403 request_not_yours` (no cookie, or the request is bound
  to another account) show "This request has expired or was started elsewhere. Start again from the agent." Also `403
  no_membership` and `403 permission_not_held` (read the request again) and `400 invalid_permissions`.
- **The agents screen.** `GET /auth/account/agents` lists the person's agents in every company (`{"agents":[...]}`), and
  `DELETE /auth/account/agents/{id}` disconnects one (`204`, no confirmation window). A member who holds `members:manage` also
  lists the company's agents with `GET /auth/org/agents` and disconnects one with `DELETE /auth/org/agents/{id}`. Show the link
  only when the first call answers `200`: with the feature off the path does not exist.

## The limits and an outage (spec 0008)

Auth-Core limits requests per address (30 sign-ins, 60 refreshes, 10 requests for a mail, 20 for invitation and sign-up link requests and 300 others a minute; the start and the callback of a provider round trip, and its exchange, link and finish, count as sign-ins) and
answers `429 {"error":"too_many_requests","retry_after_seconds":n}` with `Retry-After` when a limit is reached. The sample's interceptor
shows "Try again in N s." for such an answer from any endpoint of your origin and **does not sign the person out**: only a `401 invalid_grant`
from the refresh ends the session. During a database outage a refresh answers `503 temporarily_unavailable` with `Retry-After: 5` instead of
`401`; the cookie is neither cleared nor rotated, so the same cookie works once the database is back, and the sample keeps the session too.
Keep both rules in your own interceptor: a `429` or a `503` is never a reason to sign out. People behind one shared address (a NAT) share these
limits. The lockout of one account after repeated wrong passwords (`429 too_many_attempts`, spec 0003) is a different answer, which the sign-in screen words itself.
