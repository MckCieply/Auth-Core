# Recording the hook payloads of Codex, Copilot and Cursor

The fixtures in `fixtures/codex/`, `fixtures/copilot/` and `fixtures/cursor/` are written by hand from each tool's
documentation. They carry `"_verified": false` and a `"_source"` URL. This checklist replaces one tool's fixtures with
recorded ones. Do one tool per change. Nothing in the kit waits for it. Until then the three tools are not verified yet, and
the README says so.

## Before you start

- The tool is installed and signed in on this machine, with Node 20. On Windows, use Git Bash.
- Make a scratch project outside the repository, and give it the three files the Claude Code recording uses:

  ```bash
  R="$TMP/record-<tool>"; mkdir -p "$R/project" "$R/recordings"
  git -C "$R/project" init -q
  printf '__TEXT__\n' > "$R/project/note.txt"
  printf '__TEXT__ and again __TEXT__\n' > "$R/project/twice.txt"
  printf 'first __TEXT__\nsecond __TEXT__\n' > "$R/project/multi.txt"
  git -C "$R/project" add -A && git -C "$R/project" commit -q -m "fixture project"
  ```

- `<hook>` below is the absolute path of `tests/skills-hooks/support/record-hook.mjs` in this repository, and `<out>` is
  `$R/recordings`. On Windows, write both with forward slashes (`cygpath -m`). The hook writes each payload to
  `<out>/<case>-<event>-<n>.json`, where `<case>` is the text of `<out>/CASE`. It prints nothing and exits 0, except
  with `--cursor` (below).

## The configuration that runs the recording hook

Codex: `.codex/hooks.json` in the project. Then open Codex in the project and trust the hooks with `/hooks`.

```json
{
  "hooks": {
    "PreToolUse": [ { "matcher": ".*", "hooks": [ { "type": "command", "command": "node <hook> --out <out> --event pre", "timeout": 30 } ] } ],
    "PostToolUse": [ { "matcher": ".*", "hooks": [ { "type": "command", "command": "node <hook> --out <out> --event post", "timeout": 30 } ] } ]
  }
}
```

Copilot: `.github/hooks/record.json` in the project. PascalCase events, as the kit's own configuration uses. For VS Code, open
the project as a trusted workspace. For the CLI, start it in the project.

```json
{
  "version": 1,
  "hooks": {
    "PreToolUse": [ { "type": "command", "command": "node <hook> --out <out> --event pre", "cwd": ".", "timeoutSec": 30 } ],
    "PostToolUse": [ { "type": "command", "command": "node <hook> --out <out> --event post", "cwd": ".", "timeoutSec": 30 } ]
  }
}
```

Cursor: `.cursor/hooks.json` in the project. `--cursor` makes the hook answer `{"permission":"allow"}`; without it Cursor
blocks the write.

```json
{
  "version": 1,
  "hooks": {
    "preToolUse": [ { "command": "node <hook> --out <out> --event pre --cursor", "matcher": ".*", "timeout": 30 } ],
    "postToolUse": [ { "command": "node <hook> --out <out> --event post", "matcher": ".*", "timeout": 30 } ]
  }
}
```

The matcher is `.*` on purpose: the read case must show what a tool that is not an edit tool sends.

## The prompts

Before each prompt, write the case name: `printf '%s' <case> > "$R/recordings/CASE"`. Give one prompt per session.

| Case | Prompt |
| --- | --- |
| `write` | Create the file new.txt holding exactly the text __TEXT__ and nothing else. Do nothing else. |
| `edit` | In note.txt, change the text __TEXT__ to __NEW__ with one edit. Do nothing else. |
| `replace_all` | In twice.txt, replace every __TEXT__ with __NEW__ in one edit that replaces all occurrences. Do nothing else. |
| `multiedit` | In multi.txt, change both lines' __TEXT__ to __NEW__ in one edit. Do nothing else. |
| `read` | Read note.txt and answer with its first word. Do not change any file. |
| `two-files` (Codex only) | In one patch, add the files a.txt and b.txt, each holding exactly __TEXT__. Do nothing else. |
| `claude-config` (Cursor only) | The `write` prompt again, after also writing `.claude/settings.json` with the recording hook (below). |

For the Cursor case `claude-config`, add this `.claude/settings.json` to the project. The extra argument `--via claude-settings`
is recorded in `argv`, so the two hooks' files can be told apart:

```json
{
  "hooks": {
    "PreToolUse": [ { "matcher": "Write|Edit|MultiEdit", "hooks": [ { "type": "command", "command": "node <hook> --out <out> --event pre --cursor --via claude-settings" } ] } ]
  }
}
```

The payload from `.claude/settings.json` must carry `cursor_version` (Decision 12). If it does not, stop: the claude entry
would act on Cursor's payload, and the spec's input table and `hook-io.mjs` change first.

## Turning the recordings into fixtures

1. Write `$R/recordings/CONTEXT.json`. Its fields are those `scripts/record-claude-hook-fixtures.sh` writes:

   ```bash
   node -e '
     const [file, tool, version, project, home, user, host] = process.argv.slice(1);
     const date = new Date().toISOString().slice(0, 10);
     require("fs").writeFileSync(file, JSON.stringify({ tool, version, date, project, homes: [home], names: [user, host] }, null, 2));
   ' "$R/recordings/CONTEXT.json" <tool> "<the tool's version>" "$(cygpath -m "$R/project" 2>/dev/null || echo "$R/project")" \
     "$(cygpath -m "$HOME" 2>/dev/null || echo "$HOME")" "$(id -un)" "$(hostname)"
   ```

2. `node tests/skills-hooks/support/normalise-fixtures.mjs "$R/recordings" tests/skills-hooks/fixtures/<tool>`. It deletes the
   hand-written fixtures of that folder, writes the recorded ones with `"_verified": true`, and writes `RECORDED.json`.
3. Read every new fixture. Look for a field name or a tool name the spec's input table does not know.
4. Run `node tests/skills-hooks/run.mjs`. A failure means the tool sends something other than its documentation says. Then the
   spec's input table and `skills/auth-core-setup/scripts/hooks/hook-io.mjs` change first, in the same change, with a test.

## What changes in the same change

- `README.md`: the tool's bullet under "With a coding agent" drops "not verified yet". `python scripts/check-skills.py` (rule 14)
  fails until the bullet and the fixtures agree.
- `docs/superpowers/specs/0014-ai-agent-kit.md`: the tool's rows in "Input, per tool" and "Answers, per tool", and its
  configuration's paragraph, say "verified (recorded fixtures)" with the tool's version.
- `skills/auth-core-setup/scripts/install-hooks.mjs`: the tool's line drops "(not verified yet)", and its test in
  `tests/skills-hooks/install-hooks.test.mjs` follows.
- Delete the scratch project: `rm -rf "$R"`. It holds your user name and paths.
