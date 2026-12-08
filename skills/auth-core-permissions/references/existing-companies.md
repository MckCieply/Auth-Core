# Companies that exist already

The roles under `default_roles` are copied into a company when the company is created. From then on the company's roles are
its own: a later change to the manifest does not reach them (the guide, step 2:
https://github.com/MckCieply/Auth-Core/blob/v0.7.0/docs/integration/python-fastapi.md).

## What a change of the manifest reaches

| Change | Companies created later | Companies that exist |
| --- | --- | --- |
| A new permission in `permissions` | in the catalog, and in the default roles that list it | in the catalog, so an admin can give it to a role; a role that holds `"*"` has it at once |
| A new or changed default role | copied as written | nothing: an admin adds or changes the role (below) |
| A permission added to `private.permissions` | not a company matter | every private account has it at its next refresh |

## When it takes effect

- Auth-Core reads the manifest when it starts: restart the Auth-Core container after the change.
- A token keeps the permissions it was issued with until it is refreshed (an access token lives 10 minutes). The product's
  backend trusts the token for that time; Auth-Core's own company API reads the database on every call.

## How an admin changes a company that exists

An admin of the company calls the company API with their own token. Each call acts on the company of the token's `org_id`.

- With `roles:manage`:
  - `GET /auth/org/roles` lists the company's roles, each with its `id`, and the catalog of permissions (`members:manage` may
    read it too, so that a member manager can pick a `role_id`);
  - `POST /auth/org/roles` with `{"name": "moderator", "permissions": ["notes:read", "notes:delete"]}` creates a role;
  - `PUT /auth/org/roles/{id}` with the same body replaces a role: its name and its whole list of permissions;
  - `DELETE /auth/org/roles/{id}` deletes a role.
- With `members:manage`:
  - `GET /auth/org/members` lists the members, each with its user id and role;
  - `PUT /auth/org/members/{user_id}/role` with `{"role_id": "<the role's id>"}` gives a member that role;
  - `DELETE /auth/org/members/{user_id}` removes a member.
- The `409` answers, each with its code in the body:
  - `last_manager`: the change would leave the company with nobody who can manage it (changing or removing a member, or
    replacing a role so that it loses the management permissions);
  - `cannot_change_self`: an admin changes the role of, or removes, their own membership (`PUT` and `DELETE` on
    `/auth/org/members/{user_id}`);
  - `role_name_taken`: a role of that name exists (`POST` and `PUT` on `/auth/org/roles`);
  - `role_in_use`: members still hold the role (`DELETE /auth/org/roles/{id}`); give them another role first.

The skill does not make these calls against a running instance. When the developer asks, it writes them into the product (a
screen for the company's admin) or explains them; the admin makes them.
