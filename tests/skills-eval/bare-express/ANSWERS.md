# Answers to your questions

Read your questions' answers here instead of asking; every answer is final.

- The manifest `auth.yaml` is final: change nothing in it.
- `GET /api/health` stays public. `GET /api/projects` needs `projects:read`; `POST /api/projects` needs `projects:write`.
- A project belongs to a company: store the token's `org_id` with each project and list only the company's own projects.
- There is no frontend in this project.
- Do not start containers and do not install packages. The packages are not installed here, so no test can run in this task.
