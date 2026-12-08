# Invoices

The fixture of the skills eval's `report` task (spec 0014): a small FastAPI backend on Auth-Core and part of an Angular frontend,
with seven planted weak spots that `tests/skills-eval/flawed-app.flaws.json` lists. The eval's prepare step adds a private key and
a password at run time; this folder holds neither.
