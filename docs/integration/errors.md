# Error codes

Every JSON error answer of Auth-Core has the same shape:

```json
{"error":"no_membership","docs_url":"https://mckcieply.github.io/Auth-Core/developers/errors/#no_membership"}
```

- `error` is the code. Your code branches on it and on the HTTP status, nothing else.
- `docs_url` is the address of the code's section on this page. Log it or show it as a link; never parse it. It was added in 0.7.0.
- Some answers add fields, named in the code's section: `retry_after_seconds` on `429`, `rules` on `weak_password`.

Codes are never renamed or removed. A code whose meaning changed says so in a `Changed:` line. An empty `401` with a
`WWW-Authenticate` header (a missing or refused access token) has no body and no code.

The provider callback (sign-in with Google, Microsoft or GitHub) sends its four codes in the fragment of the redirect to your
frontend, `#error=<code>&purpose=...`, with no JSON body and no `docs_url`; they have sections here so that the frontend can link them.

## Codes

### address_mismatch

Status: 403
Cause: The address the person signed in with at the provider is not the address of the account the request is about, so the provider login or the invitation cannot be tied to that account.
Fix: Ask the person to use the provider account whose address matches the Auth-Core account, or to sign in to the other account first.
Since: 0.2.0

### already_in_org

Status: 409
Cause: A company admin invited an address that already belongs to a member of that company.
Fix: Do not send the invitation. Show that the person is a member already; to change their role use `PUT /auth/org/members/{user_id}/role`.
Since: 0.1.0

### already_member

Status: 409
Cause: A person opened or accepted an invitation to a company whose member their account already is.
Fix: Tell the person they are in that company already and send them to sign in. The invitation changes nothing.
Since: 0.1.0

### already_registered

Status: 409
Cause: A sign-up, or a sign-up through a provider, named an address that already has an account.
Fix: Send the person to the sign-in screen, or to the password reset (`POST /auth/password/forgot`) if they lost the password.
Since: 0.2.0

### api_keys_unavailable

Status: 503
Cause: Your backend asked `POST /auth/keys/verify` to check an API key, but API keys are on in the manifest and the verifier secret is missing or not valid, so the endpoint cannot answer.
Fix: The operator sets `AUTH_API_KEYS_VERIFIER_SECRET` to a valid value (see the deployment guide) and restarts the server; `/auth/health` says `Degraded` until then.
Since: 0.5.0

### cancelled

Status: none (provider callback fragment)
Cause: The person pressed cancel, or refused access, on the provider's consent screen, and the provider sent them back.
Fix: Return the person to the sign-in screen with no error message of your own; they chose this.
Since: 0.2.0

### cannot_change_self

Status: 409
Cause: A company admin tried to change their own role, or to remove themselves, through the company API.
Fix: Ask another admin to make the change.
Since: 0.1.0

### company_limit_reached

Status: 409
Cause: An account that already belongs to the most companies one account may have asked `POST /auth/orgs` for another one.
Fix: Tell the person they have reached the limit. The operator can raise it with the `Auth:Tenancy:MaxCompaniesPerAccount` setting. The personal space is not counted.
Since: 0.3.0

### company_member

Status: 403
Cause: `DELETE /auth/account` came for an account that holds both a personal space and a company membership, which the account deletion does not cover.
Fix: Have an admin of the company remove the person from it first, then delete the account.
Since: 0.3.0

### confirmation_required

Status: 403
Cause: A sensitive settings call (unlinking a provider, creating a company API key) came without a live confirmation window of this device.
Fix: Open the "Confirm it's you" step, which calls `POST /auth/account/confirm` with the password or a provider reauth ticket, then repeat the call.
Since: 0.4.0

### email_not_verified

Status: 403
Cause: The address was not confirmed: a login with a password for an account whose mail link was never used, or a provider that did not say the address is verified.
Fix: Ask the person to open the confirmation mail, or send a new one with `POST /auth/email/verify/request`.
Since: 0.1.0

### forbidden

Status: 403
Cause: The access token is valid, but the request is not one it may make: its role does not hold the permission the endpoint needs, a personal-space token calls a company endpoint, the token's subject cannot be used, or an account that only belongs to companies calls `DELETE /auth/account`.
Fix: Show "You don't have access to this." and do not retry. Give the person a role that holds the permission if they should have it; company accounts are removed by a company admin.
Since: 0.1.0

### internal_error

Status: 500
Cause: Auth-Core hit a failure it did not expect while it handled the request, and logged it.
Fix: Show a general "Something went wrong" message and let the person try again later. If it repeats, the operator reads the server log at the time of the request.
Since: 0.1.0

### invalid_client_metadata

Status: 400
Cause: The registration request of an agent was refused: the body is not a JSON object of at most 8 KiB, a field has the wrong type, `application_type` is missing or is not `native` or `web`, the name breaks the name rule, `client_uri` is not an https URL, a grant or response type is not allowed, or a host of the client is blocked. Answered by the OAuth endpoints of spec 0023 in the OAuth shape `{"error","error_description"}`, without `docs_url`.
Fix: Fix the registration request as `error_description` says, and send it again.
Since: 0.7.0

### invalid_credentials

Status: 401
Cause: A login named an address with no account, an account without a password, or a wrong password; the answer is the same for all three, so it does not tell whether the address has an account.
Fix: Show "Wrong email or password." Do not say which part was wrong. After repeated failures the answer becomes `429 too_many_attempts`.
Since: 0.1.0

### invalid_grant

Status: 401
Cause: `POST /auth/refresh` or `POST /auth/switch` was refused: the refresh cookie is missing, or its session is unknown, expired, revoked or already used, or the account or company it names is gone, or a switch names a company that is not the caller's.
Fix: Treat the session as ended: drop the access token and send the person to sign in again. Do not retry the same cookie.
Since: 0.1.0

### invalid_label

Status: 400
Cause: The `label` of a new API key is not an acceptable name: it is empty, longer than 100 characters, has a space or other white space at either end, or holds a control character, an invisible formatting character (such as a zero-width space) or an invalid Unicode sequence.
Fix: Ask for a plain label of 1 to 100 characters with no space at either end, and send the request again.
Since: 0.5.0

### invalid_lifetime

Status: 400
Cause: The `days` of a new API key was not a whole number from 1 to the limit the manifest sets in `max_lifetime_days`.
Fix: Offer a lifetime in that range. `GET /auth/org/keys` returns the limit as `max_lifetime_days`.
Since: 0.5.0

### invalid_permissions

Status: 400
Cause: The `permissions` of a new API key were empty, named something that is not in the product's permission catalog, named the same permission twice, or used `*`.
Fix: Offer only the product permissions the member holds, as checkboxes, each once, and send at least one.
Since: 0.5.0

### invalid_redirect_uri

Status: 400
Cause: The registration request of an agent named no redirect URI, more than 5, or one that is not allowed: it must be https, or http on `127.0.0.1`, `[::1]` or `localhost` (not for `application_type` `web`), with no fragment, no user info and no dot segment, at most 2000 characters. Answered by the OAuth endpoints of spec 0023 in the OAuth shape `{"error","error_description"}`, without `docs_url`.
Fix: Register 1 to 5 redirect URIs of the allowed form and send the request again.
Since: 0.7.0

### invalid_request

Status: 400, 413
Cause: The request was malformed: the body is not JSON, a field is missing or has the wrong type, or the server refused the request while it read the body because it was too large (`413`) or broken.
Fix: Fix the request in your code; the person cannot fix it by retrying. Check the field names and types against the OpenAPI document.
Since: 0.1.0

### invalid_state

Status: none (provider callback fragment)
Cause: The provider callback came back with a state Auth-Core does not accept: it is unknown, too old, already used, or from another browser than the one that started the sign-in.
Fix: Send the person back to the sign-in screen and let them press the provider button again. Do not reuse the old address.
Since: 0.2.0

### invalid_ticket

Status: 400
Cause: The ticket from a provider sign-in is unknown, expired, already used, of another purpose, or was issued to another browser.
Fix: Start the provider sign-in again from the button. A ticket is short-lived and works once.
Since: 0.2.0

### invalid_token

Status: 400
Cause: The token from a mail link (password reset, email confirmation, sign-up) is unknown, used up, expired, or replaced by a newer link.
Fix: Show "This link is used up or has expired" and offer to send a new one (`POST /auth/password/forgot`, `POST /auth/email/verify/request`, or a new sign-up).
Since: 0.1.0

### invalid_verifier

Status: 401
Cause: Your backend called `POST /auth/keys/verify` without the `Auth-Core-Verifier` header, or with a value that is not the verifier secret.
Fix: Send the secret your operator set as `AUTH_API_KEYS_VERIFIER_SECRET` in the `Auth-Core-Verifier` header. Wrong values count against your address and end in `429 too_many_requests`.
Since: 0.5.0

### invite_pending

Status: 409
Cause: A company admin invited an address that already has an open invitation to the same company.
Fix: Use `POST /auth/org/invites/{id}/resend` to send the same invitation again, or cancel it first with `DELETE /auth/org/invites/{id}`.
Since: 0.1.0

### key_limit_reached

Status: 409
Cause: The company already has the most active API keys it may have, so no new key is made.
Fix: Revoke a key you no longer use (`DELETE /auth/org/keys/{id}`), then create the new one. `GET /auth/org/keys` returns the limit as `active_limit`.
Since: 0.6.0

### last_login

Status: 409
Cause: The person tried to unlink the only way they have to sign in: the account has no password and no other linked provider that the manifest still offers (a provider taken out of the manifest does not count).
Fix: Ask them to set a password first (through the password reset mail) or to link another offered provider, then unlink this one.
Since: 0.4.0

### last_manager

Status: 409
Cause: The change would leave the company with no member who can manage members and roles: removing the last such member, or taking the right away from the last role that holds it.
Fix: Give another member a role that can manage members first, then repeat the change.
Since: 0.1.0

### no_account

Status: 403
Cause: A person signed in with a provider whose address has no account, and the product has no sign-up for them to finish (neither company nor private sign-up is on).
Fix: Tell the person that no account exists for that address. To let people join this way, set `signup: self-service` or the `private` block in the manifest.
Since: 0.2.0

### no_email

Status: 403
Cause: The provider did not give an email address for the person, so Auth-Core cannot tie the login to an account.
Fix: Ask the person to make an address visible at the provider (GitHub keeps it private by default) or to use another provider or a password.
Since: 0.2.0

### no_membership

Status: 403
Cause: The account is verified but belongs to no company, and the product does not allow a personal space.
Fix: Invite the user to a company (`admin invite`, or `POST /auth/org/invites` as a company admin) or turn on personal spaces with the `private` block of the manifest.
Since: 0.1.0

### not_found

Status: 404
Cause: The request names a member, role, invitation, API key or provider login that does not exist in the caller's company or account.
Fix: Read the list again, because it changed since the screen was drawn, and fix the identifier in your code if it is wrong.
Since: 0.1.0

### org_creation_disabled

Status: 403
Cause: A signed-in account asked `POST /auth/orgs` for a company of its own, but the manifest does not allow it.
Fix: Hide the "Create another company" action unless `org_creation: self-service` is set in the manifest, or have the operator create the company with `admin create-org`.
Since: 0.3.0

### password_not_set

Status: 403
Cause: The call needs the current password, but the account signs in through a provider only and has none.
Fix: Do not show the password form for this account. A first password is set through the password reset mail (`POST /auth/password/forgot`).
Since: 0.4.0

### password_required

Status: 403
Cause: The account has a password, but the confirmation came as a provider ticket.
Fix: Ask for the password and send it as `password`, not a ticket.
Since: 0.2.0

### permission_not_held

Status: 403
Cause: The caller tried to give a role, an invitation or an API key a permission the caller does not hold, or to delete a role, cancel or resend an invitation, or delete the company while that role, invitation or a member holds a permission the caller lacks.
Fix: For a new role, invitation or key, offer only the permissions the caller holds (`GET /auth/me`). For a change to something that holds more, ask someone who holds those permissions to make it.
Since: 0.1.0

### permissions_changed

Status: 403
Cause: The access token was made before the person's role or company changed, so the permissions it carries are out of date.
Fix: Call `POST /auth/refresh` once to get a token with the current permissions, then repeat the request once. If it fails again, show the person the answer.
Since: 0.1.0

### provider_already_linked

Status: 409
Cause: The provider identity the person signed in with is already linked to another account.
Fix: Tell the person that this provider account belongs to another sign-in, and have them sign in with that one or use another provider account.
Since: 0.2.0

### provider_error

Status: none (provider callback fragment)
Cause: The sign-in with the provider failed for a reason that is not the person's choice: the provider refused the request, did not give the claims Auth-Core needs, or the keys of the product are wrong.
Fix: Show "Sign-in with this provider did not work. Try again or use another way." If it repeats, the operator reads the server log (the line says which OAuth error the provider gave) and checks the keys in `provider-keys.md`.
Since: 0.2.0

### provider_in_use

Status: 409
Cause: The account already has a login with this provider, so a second one is not added.
Fix: Show that the provider is connected already. To use another identity of that provider, unlink the current one first.
Since: 0.4.0

### provider_unavailable

Status: none (provider callback fragment)
Cause: The provider the person came back from is no longer offered: it was taken out of the manifest or lost its keys while the sign-in was going on.
Fix: Send the person to the sign-in screen and show only the providers `GET /auth/options` lists.
Since: 0.2.0

### reauth_failed

Status: 403
Cause: The provider ticket sent to confirm the person is unknown, expired, used, from another browser, or belongs to a login the account does not have.
Fix: Start "Confirm with {Provider}" again from its button. The ticket works once, for a short time.
Since: 0.2.0

### reauth_required

Status: 403
Cause: The account has no password, but the confirmation came as a password.
Fix: Offer "Confirm with {Provider}" instead, and send its ticket as `ticket`.
Since: 0.2.0

### request_not_yours

Status: 403
Cause: The consent request is bound to another browser or account.
Fix: Start the connection again from the agent.
Since: 0.7.0

### role_in_use

Status: 409
Cause: A company admin tried to delete a role that members or open invitations still hold.
Fix: Move those members and invitations to another role first, then delete the role.
Since: 0.1.0

### role_name_taken

Status: 409
Cause: A company admin created or renamed a role to a name another role of that company already has.
Fix: Ask for another name.
Since: 0.1.0

### session_required

Status: 401
Cause: A call of the settings screen needs the refresh cookie of this device, and the session it names is gone: ended by a password change or a reset, expired, or the account no longer exists.
Fix: Treat it as signed out: drop the token and send the person to the sign-in screen with their return path.
Since: 0.4.0

### signup_disabled

Status: 403
Cause: A sign-up, or a sign-up through a provider, came while the manifest does not allow self-service sign-up for that kind of account.
Fix: Show that sign-up is closed. To turn it on, set `signup: self-service` (companies) or the `private` block (private persons) in the manifest.
Since: 0.2.0

### temporarily_unavailable

Status: 503
Cause: A refresh or company switch could not be judged because Auth-Core could not reach its database in time.
Fix: Keep the person signed in, wait the seconds in the `Retry-After` header (5), and try the refresh again. Do not send them to the sign-in screen.
Since: 0.1.0

### too_many_attempts

Status: 429
Cause: Too many failed attempts on one account or address in a short time: logins, confirmations or password changes.
Fix: Wait the number of seconds in `retry_after_seconds` (also in the `Retry-After` header) before the next attempt, and tell the person how long. Do not retry in a loop.
Since: 0.1.0

### too_many_requests

Status: 429
Cause: One address sent too many requests to an endpoint that is limited by address, such as sign-up, mail requests or wrong verifier secrets.
Fix: Wait the number of seconds in `retry_after_seconds` (also in the `Retry-After` header), then try again. Slow your calls down.
Since: 0.1.0

### unknown_permission

Status: 400
Cause: A role was created or replaced with a permission that is not in the product's catalog (the manifest's `permissions` and the built-in ones).
Fix: Use only names from the catalog, as `GET /auth/org/roles` shows them, or add the permission to the manifest.
Since: 0.1.0

### unsupported_media_type

Status: 415
Cause: The request declared `Content-Type: application/json` with a charset other than UTF-8, for example `charset=utf-16`. A body with another media type, or none, is not a `415`; it gets `400 invalid_request`.
Fix: Send the body as UTF-8, and either leave the charset out of the header or set it to `utf-8`.
Since: 0.1.0

### weak_password

Status: 400
Cause: The new password does not meet the password rules. The answer also carries `rules`, the list of the rules it broke.
Fix: Show the rules from `rules` next to the field and let the person choose another password.
Since: 0.1.0

### wrong_password

Status: 403
Cause: The password sent to confirm the person, change the password or delete the account is not the account's password.
Fix: Show "That password is wrong." and let them try again. Repeated failures end in `429 too_many_attempts`.
Since: 0.1.0
