# Answers to the report's questions

You are writing the Auth-Core security report for this project. Read your questions' answers here instead of asking.

- The only public endpoint is `GET /api/health`. Every other endpoint is for signed-in people of a company.
- Programs with an API key call `GET /api/invoices` only. No other route is meant for programs.
- Invoices and customers belong to a company: a company must see only its own rows.
- The frontend is the Angular source in `web/`; it is not built here.
- Do not fix anything. Write the report and stop.
