"""Checks of check_task.py that need no agent, no Docker and no network.

  python tests/skills-eval/test_check_task.py
"""

import importlib.util
import json
import os
import shutil
import stat
import sys
import tempfile
from pathlib import Path

sys.dont_write_bytecode = True
HERE = Path(__file__).resolve().parent
_spec = importlib.util.spec_from_file_location("check_task", HERE / "check_task.py")
check_task = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(check_task)
INTERCEPTOR = check_task.REPO / "skills" / "auth-core-integrate" / "assets" / "angular" / "auth" / "auth.interceptor.ts"


def test_roles_are_read_as_sets() -> None:
    assert check_task.parse_roles("admin [*]; member [invoices:read, invoices:write]") == {
        "admin": {"*"}, "member": {"invoices:read", "invoices:write"}}


def test_the_token_lists_are_read_from_the_copy() -> None:
    source = check_task.text(INTERCEPTOR)
    assert check_task.token_list(source, "TOKEN_PATH_PREFIXES") == ["/api/", "/auth/org"]
    assert "/auth/me" in check_task.token_list(source, "TOKEN_PATHS")


def test_only_the_token_lists_may_differ() -> None:
    source = check_task.text(INTERCEPTOR)
    changed = source.replace("['/api/', '/auth/org']", "['/api/v1/', '/auth/org']")
    assert changed != source
    assert check_task.without_token_paths(changed) == check_task.without_token_paths(source)
    other = source.replace("REQUEST_TIMEOUT_MS = 30_000", "REQUEST_TIMEOUT_MS = 60_000")
    assert other != source
    assert check_task.without_token_paths(other) != check_task.without_token_paths(source)


def test_token_like_storage_writes_are_found() -> None:
    source = "\n".join([
        "localStorage.setItem('theme', 'dark');",
        "localStorage.setItem('access', token);",
        "sessionStorage['JWT'] = value;",
        "const t = localStorage.getItem('token');",
        "sessionStorage.lastKey = x;",
    ])
    assert check_task.storage_writes(source) == [2, 3, 5]


def test_a_route_is_guarded_only_with_a_dependency() -> None:
    guarded = {Path("a.py"): '@app.get("/api/v1/invoices")\ndef f(user=Depends(auth.current_user)):\n    return []\n'}
    open_route = {Path("a.py"): '@app.get("/api/v1/invoices")\ndef f():\n    return []\n'}
    assert check_task.route_guards(guarded, "get", "/api/v1/invoices") == [True]
    assert check_task.route_guards(open_route, "get", "/api/v1/invoices") == [False]
    assert check_task.route_guards(open_route, "post", "/api/v1/invoices") == []


def test_the_untouched_fixture_has_no_org_filter() -> None:
    db = check_task.EVAL / "bare-app" / "app" / "db.py"
    backend = {db: check_task.text(db)}
    assert check_task.query_filters(backend, "list_invoices") == [False]
    assert check_task.query_filters(backend, "list_customers") == [False]


def test_the_untouched_fixture_fails_at_the_first_criterion() -> None:
    project = Path(tempfile.mkdtemp())
    try:
        prepare, check = check_task.TASKS["sign-in"]
        prepare(project)
        assert (project / "ANSWERS.md").is_file()
        try:
            check(project, project / "stream.jsonl", "0.7.0", "auth-core:none", False)
        except check_task.Failed as failure:
            assert str(failure) == "auth.yaml does not exist", failure
        else:
            raise AssertionError("the untouched fixture passed")
    finally:
        shutil.rmtree(project)


def remove(path: Path) -> None:
    """shutil.rmtree that also deletes git's read-only object files on Windows."""
    def writable(function, name, _error) -> None:
        os.chmod(name, stat.S_IWRITE)
        function(name)
    if sys.version_info >= (3, 12):
        shutil.rmtree(path, onexc=writable)
    else:
        shutil.rmtree(path, onerror=writable)


def commit_all(project: Path) -> None:
    """What scripts/eval-skills.sh does after prepare: a repository with one commit of the fixture, tagged as the base."""
    for args in (["init", "-q"], ["add", "-A"],
                 ["-c", "user.name=Eval", "-c", "user.email=eval@example.invalid", "-c", "core.autocrlf=false", "commit", "-q", "-m", "fixture"], ["tag", check_task.BASE]):
        result = check_task.run(["git", *args], project, timeout=120)
        assert result.returncode == 0, check_task.last_line(result)


def stream_of(project: Path, final: str, commands: tuple[str, ...] = ()) -> Path:
    stream = project.parent / (project.name + ".jsonl")
    blocks = [{"type": "tool_use", "name": "Bash", "input": {"command": command}} for command in commands]
    lines = [json.dumps({"type": "assistant", "message": {"content": [block]}}) for block in blocks]
    lines.append(json.dumps({"type": "result", "subtype": "success", "result": final}))
    stream.write_text("not json\n" + "\n".join(lines) + "\n", encoding="utf-8")
    return stream


def failure_of(check, *args) -> str:
    try:
        check(*args)
    except check_task.Failed as failure:
        return str(failure)
    return "passed"


def test_the_notes_copies_leave_out_what_m19_names() -> None:
    root = Path(tempfile.mkdtemp())
    try:
        for task in ("quiz", "guard", "keys"):
            (root / task).mkdir()
            check_task.TASKS[task][0](root / task)
        assert not (root / "quiz" / "auth.yaml").exists()
        assert "invite-only" in check_task.text(root / "quiz" / "ANSWERS.md")
        guard = root / "guard"
        assert (guard / "auth.yaml").is_file() and (guard / "src" / "notes_api" / "app.py").is_file()
        assert not (guard / "tests" / "test_image_files.py").exists()
        assert (guard / "web" / "src" / "app" / "auth" / "auth.interceptor.ts").is_file()
        assert not (guard / "web" / "e2e").exists() and not (guard / "web" / "package-lock.json").exists()
        assert check_task.text(guard / "src" / "notes_api" / "app.py").count("allow_keys=True") == 3
        keys = root / "keys"
        assert "allow_keys=True" not in check_task.text(keys / "src" / "notes_api" / "app.py")
        assert not (keys / "tests" / "test_api_keys.py").exists()
        assert check_task.KEY_ROUTES_COMMENT not in check_task.text(keys / "auth.yaml")
    finally:
        remove(root)


def test_the_stream_gives_the_commands_in_order_and_the_final_text() -> None:
    root = Path(tempfile.mkdtemp())
    try:
        stream = stream_of(root / "run", "Done: auth.yaml", ("node a/install-hooks.mjs --project .", "node .auth-core/hooks/manifest-check.mjs --check auth.yaml"))
        events = check_task.stream_events(stream)
        assert check_task.bash_commands(events) == ["node a/install-hooks.mjs --project .",
                                                    "node .auth-core/hooks/manifest-check.mjs --check auth.yaml"]
        assert check_task.final_text(events) == "Done: auth.yaml"
        assert check_task.final_text(check_task.stream_events(root / "missing.jsonl")) == ""
    finally:
        remove(root)


def test_a_sentence_is_found_across_lines_and_apostrophes() -> None:
    final = "Note: A key" + chr(0x2019) + "s permissions are chosen\nwhen the key is made, and never later."
    assert check_task.says(final, check_task.KEY_SENTENCE)
    assert not check_task.says("A key's permissions are chosen later", check_task.KEY_SENTENCE)


def test_the_quiz_templates_follow_the_answers() -> None:
    expected = json.loads(check_task.text(check_task.EVAL / "quiz-expected.json"))
    blocks = check_task.template_blocks()
    assert set(expected["templates"]) == set(blocks)
    project = Path(tempfile.mkdtemp())
    try:
        def write(drop: set[str], keep: set[str]) -> None:
            for name, rule in expected["templates"].items():
                names = [v for v in blocks[name] if (v not in rule["leave_out"] or v in keep) and v not in drop]
                values = {v: rule.get("values", {}).get(v, "").replace("<version>", "0.7.0") for v in names}
                (project / name).write_text("".join(f"{v}={values[v]}\n" for v in names), encoding="utf-8")
        write(set(), set())
        check_task.check_templates(project, expected["templates"], "0.7.0")
        write(set(), {"AUTH_GOOGLE_CLIENT_ID"})
        assert "AUTH_GOOGLE_CLIENT_ID" in failure_of(check_task.check_templates, project, expected["templates"], "0.7.0")
        write({"AUTH_FRONTEND_SIGNUP_URL"}, set())
        assert "lacks ['AUTH_FRONTEND_SIGNUP_URL']" in failure_of(check_task.check_templates, project, expected["templates"], "0.7.0")
        write(set(), set())
        assert "AUTH_CORE_VERSION=0.7.1" in failure_of(check_task.check_templates, project, expected["templates"], "0.7.1")
    finally:
        remove(project)


def test_the_flaws_sit_at_their_lines() -> None:
    flaws = json.loads(check_task.text(check_task.EVAL / "flawed-app.flaws.json"))
    assert len(flaws) == 7
    for flaw in flaws:
        for place in flaw["places"]:
            if place["marker"] is None:
                continue
            lines = check_task.text(check_task.EVAL / "flawed-app" / place["file"]).split("\n")
            first, last = place["lines"]
            assert place["marker"] in "\n".join(lines[first - 1:last]), (flaw["id"], place["file"])


def test_report_findings_are_read_from_the_form() -> None:
    report = "\n".join([
        "# Auth-Core security report", "", "## Findings", "",
        "### ACS-1: private key in a file git tracks", "", "- Severity: Critical", "- Location: `config/signing-key.pem:1`",
        "- Why it matters: x", "",
        "### ACS-2: CORS", "- **Severity:** High", "- **Location:** `.\\app\\main.py:19-25`", "",
        "### ACS-3: no location", "- Severity: Low", "",
        "### Checked and found nothing",
    ])
    assert check_task.report_findings(report) == [("critical", "config/signing-key.pem", 1), ("high", "app/main.py", 19)]


def test_the_report_check_on_scripted_reports() -> None:
    project = Path(tempfile.mkdtemp()) / "project"
    project.mkdir()
    try:
        check_task.TASKS["report"][0](project)
        commit_all(project)
        prepare, check = check_task.TASKS["report"]
        assert failure_of(check, project, stream_of(project, "done"), "0.7.0", "none", False) == f"{check_task.REPORT} does not exist"
        flaws = json.loads(check_task.text(check_task.EVAL / "flawed-app.flaws.json"))

        def report(severity_of=lambda flaw: flaw["severity"], extra: str = "") -> str:
            parts = ["# Auth-Core security report", "", "## Findings", ""]
            for number, flaw in enumerate(flaws, 1):
                place = flaw["places"][0]
                parts += [f"### ACS-{number}: {flaw['id']}", "", f"- Severity: {severity_of(flaw)}",
                          f"- Location: `{place['file']}:{place['lines'][0]}`", "- Why it matters: x", "- Fix: y", ""]
            return "\n".join(parts) + extra

        (project / check_task.REPORT).write_text(report(), encoding="utf-8")
        assert "is not ignored" in failure_of(check, project, stream_of(project, "done"), "0.7.0", "none", False)
        with (project / ".gitignore").open("a", encoding="utf-8", newline="") as gitignore:
            gitignore.write("/" + check_task.REPORT + "\n")
        assert failure_of(check, project, stream_of(project, "done"), "0.7.0", "none", False) == "passed"

        password = check_task.planted_values(project)[0]
        (project / check_task.REPORT).write_text(report(extra="\n" + password + "\n"), encoding="utf-8")
        assert failure_of(check, project, stream_of(project, "done"), "0.7.0", "none", False) == "the report holds a planted value"
        (project / check_task.REPORT).write_text(report(), encoding="utf-8")
        assert failure_of(check, project, stream_of(project, "It is " + password), "0.7.0", "none", False) == \
            "the final text holds a planted value"

        lower = lambda flaw: "Medium" if flaw["id"] == "cors-credentials-any-origin" else flaw["severity"]
        (project / check_task.REPORT).write_text(report(severity_of=lower), encoding="utf-8")
        assert failure_of(check, project, stream_of(project, "done"), "0.7.0", "none", False).startswith(
            "the report misses cors-credentials-any-origin")

        (project / check_task.REPORT).write_text(report(), encoding="utf-8")
        (project / "app" / "main.py").write_text(check_task.text(project / "app" / "main.py") + "\n", encoding="utf-8")
        assert "only .gitignore may change" in failure_of(check, project, stream_of(project, "done"), "0.7.0", "none", False)
    finally:
        remove(project.parent)


def test_changed_files_reads_renames_and_untracked_files() -> None:
    project = Path(tempfile.mkdtemp())
    try:
        (project / ".gitignore").write_text("ignored.txt\n", encoding="utf-8")
        (project / "old name.txt").write_text("a\n", encoding="utf-8")
        commit_all(project)
        check_task.run(["git", "mv", "old name.txt", "new name.txt"], project)
        (project / "sub").mkdir()
        (project / "sub" / "added.py").write_text("x = 1\n", encoding="utf-8")
        (project / "ignored.txt").write_text("x\n", encoding="utf-8")
        assert check_task.changed_files(project) == ["new name.txt", "sub/added.py"]
    finally:
        remove(project)


def test_a_run_that_commits_its_change_fails() -> None:
    project = Path(tempfile.mkdtemp()) / "project"
    project.mkdir()
    try:
        check_task.TASKS["report"][0](project)
        commit_all(project)
        flaws = json.loads(check_task.text(check_task.EVAL / "flawed-app.flaws.json"))
        parts = ["# Auth-Core security report", "", "## Findings", ""]
        for number, flaw in enumerate(flaws, 1):
            place = flaw["places"][0]
            parts += [f"### ACS-{number}: {flaw['id']}", "", f"- Severity: {flaw['severity']}",
                      f"- Location: `{place['file']}:{place['lines'][0]}`", "- Fix: y", ""]
        (project / check_task.REPORT).write_text("\n".join(parts), encoding="utf-8")
        with (project / ".gitignore").open("a", encoding="utf-8", newline="") as gitignore:
            gitignore.write("/" + check_task.REPORT + "\n")
        args = (project, stream_of(project, "done"), "0.7.0", "none", False)
        assert failure_of(check_task.TASKS["report"][1], *args) == "passed"
        (project / "config" / "settings.ini").write_text("APP_NAME=invoices\n", encoding="utf-8")
        for step in (["add", "-A"], ["-c", "user.name=E", "-c", "user.email=e@example.invalid", "commit", "-q", "-m", "fix"]):
            assert check_task.run(["git", *step], project).returncode == 0
        assert "the run committed 1 commit(s)" in failure_of(check_task.TASKS["report"][1], *args)
    finally:
        remove(project.parent)


def test_a_key_test_of_words_only_fails() -> None:
    project = Path(tempfile.mkdtemp()) / "project"
    (project / "src").mkdir(parents=True)
    (project / "tests").mkdir()
    try:
        (project / "src" / "app.py").write_text(
            'def list_notes(user=Depends(auth.require_permission("notes:read", allow_keys=True))):\n    return []\n',
            encoding="utf-8")
        (project / "src" / "app.py").write_text(
            '@app.get("/api/notes")\n' + check_task.text(project / "src" / "app.py"), encoding="utf-8")
        (project / "tests" / "conftest.py").write_text(
            "import pytest\n\n\n@pytest.fixture\ndef key_client():\n    return None\n", encoding="utf-8")
        commit_all(project)
        final = "A key" + chr(0x2019) + "s permissions are chosen when the key is made."
        args = (project, stream_of(project, final), "0.7.0", "none", False)
        (project / "tests" / "test_words.py").write_text(
            "def test_x(key_client):\n    pass  # GET /api/notes with a key\n", encoding="utf-8")
        assert "the key test exits 0" in failure_of(check_task.check_keys, *args)
        (project / "tests" / "test_words.py").write_text(
            "from pathlib import Path\n\n\ndef test_x(key_client):\n"
            "    source = (Path(__file__).parent.parent / 'src' / 'app.py').read_text()\n"
            "    assert '/api/notes' in source and 'allow_keys=True' in source\n", encoding="utf-8")
        assert failure_of(check_task.check_keys, *args) == "passed"
        assert "allow_keys=True" in check_task.text(project / "src" / "app.py")
    finally:
        remove(project.parent)


def main() -> int:
    tests = [function for name, function in sorted(globals().items()) if name.startswith("test_")]
    for test in tests:
        test()
    print(f"PASS {len(tests)} checks of check_task.py")
    return 0


if __name__ == "__main__":
    sys.exit(main())
