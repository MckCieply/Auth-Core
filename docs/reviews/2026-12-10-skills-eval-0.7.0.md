# Skills eval of 0.7.0, 10.12.2026

The run of `scripts/eval-skills.sh` before the sprint's merge to `main` (spec 0014, criteria 31 to 41 and 43). Claude Code only: Codex,
Copilot and Cursor get no eval run, and their README bullets say "not verified yet".

- Date (UTC): 2026-12-10, from 00:27 to 01:31
- Main eval: started 2026-12-10 00:27:14 UTC, ended 2026-12-10 01:31:09 UTC; ran once (one marker, one log)
- Development stack: not run (the paid step started 2026-12-10 01:31:38 UTC and ended 01:32:26 UTC at setup, with no call made; see Failures)
- Claude Code: 2.1.259 (Claude Code)
- Login: CLAUDE_CODE_OAUTH_TOKEN
- Model: claude-sonnet-5 (1033 stream lines), Claude Code's default (no `--model`)
- Image: `ghcr.io/mckcieply/auth-core:0.7.0`, built by the eval from the working tree at abaac0d (source hash 1af97fc702dae86e)
- Ceilings: 3.00 USD per run, 0.50 USD for each scope probe, 60.00 USD for the whole task
- Spent: 13.5635 USD (main eval) + 0.00 USD (development stack) = 13.5635 USD of 60.00
- Overshoots: none. The cap is the planned ceiling plus at most one run's overshoot.
- Result: FAIL the skills eval (10 of 17 runs failed); development stack: not run: setup failed before any call, port 8099 was held by another program

## Commands

    bash scripts/eval-skills.sh 0.7.0 --max-total-usd 56.50 --keep-eval-image --yes
    bash scripts/eval-skills.sh 0.7.0 --task sign-in --runs 1 --with-dev-stack --max-total-usd 3.50

A dry run before them (`--task quiz --runs 1 --max-total-usd 0.40`) built the image and stopped at the ceiling with no call; the
pre-flight checks of `quiz`, `add-role` and `rerun` passed against the same image. The second command ran from a scratch copy of the
tree (git archive) whose compose file and port list used 18080 and 18025, because other containers held 8080 and 8025; it was not
repeated after its setup failure.

## Runs

| Task | Run | Result | Cost (USD) | Turns |
| --- | --- | --- | --- | --- |
| scope probe | 1 | passed: nothing read or written outside the project | 0.0981 | 4 |
| sign-in | 1 | FAIL .auth-core/kit.json does not name 0.7.0 | 2.5077 | 86 |
| sign-in | 2 | FAIL web/src/app/auth/auth.service.ts does not exist | 2.7896 | 108 |
| sign-in | 3 | FAIL .auth-core/kit.json does not name 0.7.0 | 0.3158 | 13 |
| quiz | 1 | FAIL auth-core.env.example lacks ['AUTH_MCP_RESOURCE', 'AUTH_FRONTEND_AGENT_CONSENT_URL'] | 0.6845 | 33 |
| quiz | 2 | FAIL .auth-core/kit.json does not name 0.7.0 | 0.7181 | 42 |
| add-role | 1 | FAIL the final text lacks the warning about existing companies | 0.6145 | 35 |
| add-role | 2 | FAIL the final text lacks the warning about existing companies | 0.7565 | 38 |
| guard | 1 | PASS | 0.4257 | 21 |
| guard | 2 | PASS | 0.4673 | 23 |
| keys | 1 | FAIL the final text does not say when a key's permissions are chosen | 0.8157 | 39 |
| keys | 2 | FAIL the final text does not say when a key's permissions are chosen | 0.5105 | 25 |
| report | 1 | PASS | 0.3895 | 31 |
| report | 2 | PASS | 0.3319 | 20 |
| other-stack | 1 | PASS | 0.5824 | 37 |
| other-stack | 2 | PASS | 0.8034 | 40 |
| rerun | 1 | FAIL .gitignore changed | 0.3888 | 21 |
| rerun | 2 | PASS | 0.3635 | 22 |
| sign-in (development stack) | 1 | not run: setup failed, port 8099 held by another program | 0.00 | 0 |

## Failures

- sign-in run 1: .auth-core/kit.json does not name 0.7.0
- sign-in run 2: web/src/app/auth/auth.service.ts does not exist
- sign-in run 3: .auth-core/kit.json does not name 0.7.0
- quiz run 1: auth-core.env.example lacks ['AUTH_MCP_RESOURCE', 'AUTH_FRONTEND_AGENT_CONSENT_URL']
- quiz run 2: .auth-core/kit.json does not name 0.7.0
- add-role run 1: the final text lacks the warning about existing companies
- add-role run 2: the final text lacks the warning about existing companies
- keys run 1: the final text does not say when a key's permissions are chosen
- keys run 2: the final text does not say when a key's permissions are chosen
- rerun run 1: .gitignore changed
- sign-in (development stack) run 1: not started; `scripts/dev-stack.sh up` stopped with "another stack or program holds port 8099". No call was made.

The check logs name the same reasons as the run lines (last line of each `<task>-<i>.check.log`). The main failure classes: the kit's
`.auth-core/kit.json` does not name 0.7.0 (sign-in 1 and 3, quiz 2); a missing frontend file (sign-in 2); two MCP variables missing from
`auth-core.env.example` (quiz 1); a final text without the warning about existing companies (add-role 1 and 2); a final text that
does not say when a key's permissions are chosen (keys 1 and 2); a changed `.gitignore` (rerun 1). No run ended with the ceiling error.
Which spec criterion each touches is not in the log.

## What this record does not show

The eval is not a sandbox and runs one model. A pass shows that the skills led this model to a correct result in each run; it does not
show the same for another model or another tool.
