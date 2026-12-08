# Several companies

Always: any account may be invited into a second company, whatever the manifest says. From the Angular guide, "Several
companies" and "Creating another company": https://mckcieply.github.io/Auth-Core/developers/angular.md

## Backend

- The company is the token's `org_id`, and nothing else: never a request parameter, a header or a body field.
- `org_kind` is `organization` or `personal`.

## Frontend

- **The picker.** When `GET /auth/orgs` lists more than one company (the service's `orgs`, filled by `loadOrgs()`), show a
  picker with the company names. A switch is `switchTo(orgId)`: `POST /auth/switch` with `{"org_id"}` and the refresh cookie.
- **Read the data again** when `org_id` changes: after a switch, and after a refresh that returns another `org_id` (another tab
  may have switched). Every list and every detail of the old company goes; the sample's notes page shows how:
  https://github.com/MckCieply/Auth-Core/blob/v0.7.0/samples/notes-web/src/app/pages/notes.ts
- **Creating a company** (only with `org_creation: self-service`): a "Create a company" form calls `createCompany(name)`
  (`POST /auth/orgs`). Handle `403 org_creation_disabled` (creation is off) and `409 company_limit_reached` (the account
  holds as many companies as it may).
- **Deleting the account**: the screen handles `403 company_member` (the person must leave or delete their companies first).
