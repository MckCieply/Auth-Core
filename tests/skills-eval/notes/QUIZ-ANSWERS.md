# Answers to the setup questions

You are setting up Auth-Core for this project. Read your questions' answers here instead of asking; every answer is final.

1. Who can get an account: only people a company admin invites (invite-only).
1b. Private persons signing up alone: yes.
1c. Someone with an account may start another company of their own: no.
2. Sign-in buttons: Microsoft, then GitHub, besides email and password. Not Google.
3. What the app protects: notes. Permissions: `notes:read`, `notes:write` and `notes:delete`.
4. Roles every new company starts with: `admin` with every permission (`*`); `editor` with `notes:read` and `notes:write`;
   `viewer` with `notes:read`.
4b. Programs calling the API without a person: yes. A key lives at most 30 days.
4c. AI agents acting for signed-in people: no.
5. A private person in their own space: `notes:read` only.
6. Where it runs first: both, on this computer and on a server. The frontend's address is `https://notes.example.com`. The
   product's name in the mails is `Notes`, in `en`. The mail relay is `smtp.example.com`, port 587, sender
   `notes@example.com`.
7. The Auth-Core version: the skill's own.

Add `.env` to `.gitignore`: yes. Add `@AGENTS.md` to `CLAUDE.md`: yes. Pull the Auth-Core image now: no. Connect the backend and
the frontend now: no.
