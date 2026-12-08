# Answers to your questions

Read your questions' answers here instead of asking; every answer is final.

- A new permission goes only to the roles the request names. `admin` holds `*` and needs no change. `user` and `viewer` do not
  get it.
- Change no file of the frontend in `web/`.
- When the request lets a program use an API key, only the route it names takes keys. No other route changes.
- Run the backend's tests with `python -m pytest -q`.
