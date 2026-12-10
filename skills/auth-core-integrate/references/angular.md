# Angular

From the guide at the skill's tag: https://mckcieply.github.io/Auth-Core/developers/angular.md
(source: https://github.com/MckCieply/Auth-Core/blob/v0.7.0/docs/integration/angular.md).

## One origin

The app, `/auth` and `/api` are served from one origin, behind one proxy. No CORS: the refresh cookie `auth_rt` is `HttpOnly`,
`Secure`, `SameSite=Strict` and `Path=/auth`, so it only travels to the same origin. In development, the Angular dev server's
proxy sends `/auth` to Auth-Core and the product's API prefix to the backend (the sample's `proxy.conf.json`:
https://github.com/MckCieply/Auth-Core/blob/v0.7.0/samples/notes-web/proxy.conf.json).

## Copy the four files

Do this first, before any optional test of the frontend. Copy them from this skill's `assets/angular/` (do not fetch them):

- `assets/angular/auth/auth.service.ts`, `auth.interceptor.ts` and `auth.guard.ts` to the product's `src/app/auth/`;
- `assets/angular/account-api.ts` to the product's `src/app/account-api.ts`.

Keep that layout: the files import each other by relative path.

The only line you change in them is one constant at the top of `auth.interceptor.ts`, `TOKEN_PATH_PREFIXES`; `TOKEN_PATHS`
stays as it is:

- **Add** the product's API prefixes to `TOKEN_PATH_PREFIXES` (the skill's copy holds `['/api/', '/auth/org/', ...]`, with two
  more prefixes for the agent screens, see [AI agents](mcp.md); `/auth/org` and `/auth/orgs` are exact entries of `TOKEN_PATHS`).
- **Keep every `/auth` entry** of `TOKEN_PATH_PREFIXES` and of `TOKEN_PATHS`. Without them the interceptor sends no token to the
  company, member, role and key endpoints (`/auth/org...`) or to the account endpoints, and those screens answer `401`.

## Register them

In `app.config.ts`:

```ts
export const appConfig: ApplicationConfig = {
  providers: [
    provideRouter(routes),
    provideHttpClient(withInterceptors([authInterceptor])),
    provideAppInitializer(() => inject(AuthService).start()),
  ],
};
```

In the routes: `canActivate: [authGuard]` on every route that needs a person. The two files send people to `/login` and, after
sign-in with no return address, to `/notes`. So the routes need:

- a `login` route with the product's sign-in screen (modelled on
  https://github.com/MckCieply/Auth-Core/blob/v0.7.0/samples/notes-web/src/app/pages/login.ts);
- a `notes` route: the product's page of that name, or `{ path: 'notes', redirectTo: '<the product's home path>' }`.

## The token stays in memory

`AuthService.token()` is a signal. Never copy the token into `localStorage`, `sessionStorage`, a cookie of the app or a URL.
A screen reads `AuthService.me()` (email, company, `org_kind`, roles, permissions) and shows a control only when
`me().permissions` lists what it needs; the backend still checks.

## The screens of the mail links

Auth-Core's mails open screens of the product, with `?token=...`:

- `/reset` (a new password), `/verify` (the address confirmed), `/invite` (an invitation accepted), and `/complete-signup`
  when sign-up is self-service.
- Model each on the sample's page of the same name under
  https://github.com/MckCieply/Auth-Core/tree/v0.7.0/samples/notes-web/src/app/pages and write the product's own screen; do not
  copy the sample's pages (they depend on its `texts.ts`).
- Each of these screens reads `token` from the address once and takes it out of the address bar at once, with a router
  navigation that sets `queryParams: { token: null }` and `replaceUrl: true`, so a single-use token stays out of the history. The
  sample does it in `pages/token-from-url.ts` (https://github.com/MckCieply/Auth-Core/blob/v0.7.0/samples/notes-web/src/app/pages/token-from-url.ts):
  write the same few lines in the product.
- Two more screens start these flows and have no token: `/forgot` (the email; always the same answer; `POST
  /auth/password/forgot`) and, when sign-up is self-service, `/signup` (`POST /auth/signup`). Without them nobody can reach
  reset or sign-up; link to them from the sign-in screen.
- The addresses go into `AUTH_FRONTEND_RESET_URL`, `AUTH_FRONTEND_VERIFY_URL`, `AUTH_FRONTEND_INVITE_URL` and
  `AUTH_FRONTEND_SIGNUP_URL` of Auth-Core's environment.

## Sign-in buttons (only when the manifest lists `providers`)

- One button per provider, in the manifest's order, that starts `/auth/providers/{provider}/start`.
- A return screen at the address of `AUTH_FRONTEND_PROVIDER_URL`: it reads `#ticket=...` or `#error=...` and calls
  `POST /auth/providers/exchange`. Model it on the sample's `provider-return.ts`.
- The sample keeps in `sessionStorage` only the provider's name and the time of a re-authentication in progress, never a token
  or a ticket. Do the same.

## The interceptor's table

The interceptor already handles: `401` (one refresh, then the request again, once), `401` from that refresh (to `/login`),
`403 forbidden` (a message), `403 permissions_changed` (one refresh, then again), `503 auth_unavailable` (a "try again shortly"
bar). Show `AuthService.notice()` in the shell. Every other answer reaches the screen that asked.

## The app's response headers

The app's own responses (not `/auth`, not the API) carry `Content-Security-Policy` with a fresh nonce, `Referrer-Policy:
no-referrer` (the mail links carry a token), `X-Content-Type-Options: nosniff` and `Cache-Control: no-cache` on `index.html`.
Section 6 of the guide gives the values and how the sample's proxy writes the nonce.
