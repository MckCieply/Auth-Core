"""Checks of check_task.py that need no agent, no Docker and no network.

  python tests/skills-eval/test_check_task.py
"""

import importlib.util
import shutil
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


def main() -> int:
    tests = [function for name, function in sorted(globals().items()) if name.startswith("test_")]
    for test in tests:
        test()
    print(f"PASS {len(tests)} checks of check_task.py")
    return 0


if __name__ == "__main__":
    sys.exit(main())
