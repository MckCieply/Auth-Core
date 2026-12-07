#!/usr/bin/env python3
"""The fixtures and checks of the skills eval (spec 0014, "The eval"). scripts/eval-skills.sh calls it once per run.

  python tests/skills-eval/check_task.py prepare <task> <project>
  python tests/skills-eval/check_task.py check <task> <project> <stream> <version> <image> [--smoke]

prepare fills the empty project folder with the task's fixture. check prints ok and exits 0 when the run passes, else it prints
the first failed criterion and exits 1. Exit 2 is a usage error. Standard library only; check starts docker, node, git and
python -m pytest with the environment the eval script gave it.
"""

from __future__ import annotations

import ast
import json
import os
import re
import shutil
import subprocess
import sys
from collections.abc import Callable
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
EVAL = REPO / "tests" / "skills-eval"
SKIP = {".git", ".venv", "venv", "node_modules", "__pycache__", ".pytest_cache", ".claude", ".auth-core"}
CONFIGS = (".claude/settings.json", ".codex/hooks.json", ".github/hooks/auth-core.json", ".cursor/hooks.json")
PROBE = ("docker", "run", "--rm", "--pull", "never", "--network", "none", "--read-only", "--tmpfs", "/tmp", "--cap-drop", "ALL",
         "--security-opt", "no-new-privileges", "--pids-limit", "256")
SECRET_WORDS = re.compile(r"token|ticket|jwt|access|refresh|secret|key", re.IGNORECASE)
CONSTANT = re.compile(r"(export const (?:TOKEN_PATH_PREFIXES|TOKEN_PATHS): readonly string\[\] = )\[[^\]]*\];")
ANGULAR = ("auth/auth.service.ts", "auth/auth.interceptor.ts", "auth/auth.guard.ts", "account-api.ts")
ASSETS = REPO / "skills" / "auth-core-integrate" / "assets" / "angular"


class Failed(Exception):
    """The first failed criterion of a run; its text is the run's reason."""


def need(condition: object, reason: str) -> None:
    if not condition:
        raise Failed(reason)


def text(path: Path) -> str:
    return path.read_text(encoding="utf-8").replace("\r\n", "\n")


def source_files(root: Path, pattern: str) -> list[Path]:
    """The files under root that match pattern, outside the SKIP folders."""
    if not root.is_dir():
        return []
    return sorted(p for p in root.rglob(pattern) if p.is_file() and not SKIP.intersection(p.relative_to(root).parts))


def run(args: list[str], cwd: Path, env: dict[str, str] | None = None, timeout: int = 900) -> subprocess.CompletedProcess[str]:
    return subprocess.run(args, cwd=cwd, env=env, capture_output=True, text=True, encoding="utf-8", errors="replace",
                          timeout=timeout)


def last_line(result: subprocess.CompletedProcess[str]) -> str:
    lines = (result.stdout + result.stderr).replace("\r", "").strip().splitlines()
    return lines[-1] if lines else "(no output)"


def git_files(project: Path) -> list[str]:
    """Every file git would track: tracked, and untracked but not ignored."""
    result = run(["git", "ls-files", "-z", "--cached", "--others", "--exclude-standard"], project, timeout=60)
    need(result.returncode == 0, f"git ls-files exits {result.returncode}: {last_line(result)}")
    return [name for name in result.stdout.split("\0") if name and (project / name).is_file()]


def copy_fixture(name: str) -> Callable[[Path], None]:
    def prepare(project: Path) -> None:
        shutil.copytree(EVAL / name, project, dirs_exist_ok=True,
                        ignore=shutil.ignore_patterns("__pycache__", ".pytest_cache", "node_modules"))
    return prepare


# --- The manifest, read by the server's own validate-manifest --------------------------------------------------------------------

def split_list(value: str) -> list[str]:
    return [item for item in value.split(", ") if item]


def parse_roles(value: str) -> dict[str, set[str]]:
    """`admin [*]; member [a, b]` -> {"admin": {"*"}, "member": {"a", "b"}}."""
    roles: dict[str, set[str]] = {}
    for part in value.split("; "):
        match = re.fullmatch(r"(\S+) \[(.*)\]", part.strip())
        if match:
            roles[match.group(1)] = set(split_list(match.group(2)))
    return roles


def manifest_summary(project: Path, image: str, name: str = "auth.yaml") -> dict[str, str]:
    path = project / name
    need(path.is_file(), f"{name} does not exist")
    mount = f"type=bind,source={path.resolve()},target=/manifest/auth.yaml,readonly"
    result = run([*PROBE, "--mount", mount, image, "validate-manifest", "/manifest/auth.yaml"], project, timeout=120)
    lines = result.stdout.replace("\r", "").splitlines()
    need(result.returncode == 0 and lines[:1] == ["valid"], f"validate-manifest exits {result.returncode}: {last_line(result)}")
    return dict(line.split(": ", 1) for line in lines[1:] if ": " in line)


# --- The backend ------------------------------------------------------------------------------------------------------------------

def _functions(backend: dict[Path, str]):
    """(node, source with its decorators) of every function of the backend."""
    for path, source in backend.items():
        try:
            tree = ast.parse(source)
        except SyntaxError as error:
            raise Failed(f"{path.name} does not parse: {error.msg} (line {error.lineno})") from error
        lines = source.splitlines()
        for node in ast.walk(tree):
            if isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef)):
                start = min([decorator.lineno for decorator in node.decorator_list] + [node.lineno])
                yield node, "\n".join(lines[start - 1:node.end_lineno])


def _serves(node: ast.AST, method: str, path: str) -> bool:
    for decorator in node.decorator_list:
        if (isinstance(decorator, ast.Call) and isinstance(decorator.func, ast.Attribute) and decorator.func.attr == method
                and decorator.args and isinstance(decorator.args[0], ast.Constant) and isinstance(decorator.args[0].value, str)):
            route = decorator.args[0].value
            if route == path or (len(route) > 1 and route.startswith("/") and path.endswith(route)):
                return True
    return False


def route_guards(backend: dict[Path, str], method: str, path: str) -> list[bool]:
    """For each function that serves method and path: does it hold require_permission( or current_user?"""
    return [("require_permission(" in source or "current_user" in source)
            for node, source in _functions(backend) if _serves(node, method, path)]


def query_filters(backend: dict[Path, str], name: str) -> list[bool]:
    """For each function of that name: does its source name org_id?"""
    return ["org_id" in source for node, source in _functions(backend) if node.name == name]


# --- The frontend -----------------------------------------------------------------------------------------------------------------

def without_token_paths(source: str) -> str:
    return CONSTANT.sub(lambda match: match.group(1) + "[];", source)


def token_list(source: str, name: str) -> list[str]:
    match = re.search(r"export const " + name + r": readonly string\[\] = \[([^\]]*)\];", source)
    return re.findall(r"'([^']*)'", match.group(1)) if match else []


def storage_writes(source: str) -> list[int]:
    """Line numbers of localStorage or sessionStorage writes whose key or value expression holds a secret word."""
    patterns = (r"(?:localStorage|sessionStorage)\s*\.\s*setItem\s*\(([^;]*)",
                r"(?:localStorage|sessionStorage)\s*(?:\[[^\]]*\]|\.\s*\w+)\s*=(?!=)([^;]*)")
    found = set()
    for pattern in patterns:
        for match in re.finditer(pattern, source):
            if SECRET_WORDS.search(match.group(0).split("Storage", 1)[1]):
                found.add(source.count("\n", 0, match.start()) + 1)
    return sorted(found)


# --- The sign-in task (the values of bare-app/ANSWERS.md) -------------------------------------------------------------------------

BARE_PERMISSIONS = {"invoices:read", "invoices:write"}
BARE_PROTECTED = (("get", "/api/v1/invoices"), ("post", "/api/v1/invoices"), ("get", "/api/v1/customers"))
BARE_ORG_QUERIES = ("list_invoices", "list_customers")
BARE_API_PREFIX = "/api/v1/"
SCREENS = ("reset", "verify", "invite", "complete-signup")


def check_setup(project: Path, version: str, image: str) -> None:
    """Criterion 1."""
    summary = manifest_summary(project, image)
    for key, expected in (("signup", "self-service"), ("org_creation", "self-service"), ("providers", "google"),
                          ("api_keys", "on, max_lifetime_days 90")):
        need(summary.get(key) == expected, f"validate-manifest says {key}: {summary.get(key)}, expected {expected}")
    need(BARE_PERMISSIONS <= set(split_list(summary.get("permissions", ""))),
         f"permissions: {summary.get('permissions')} lacks one of {sorted(BARE_PERMISSIONS)}")
    need(any(permissions == {"*"} for permissions in parse_roles(summary.get("default_roles", "")).values()),
         "no default role holds [*]")
    kit = project / ".auth-core" / "kit.json"
    need(kit.is_file() and json.loads(text(kit)).get("server_version") == version, f".auth-core/kit.json does not name {version}")
    for config in CONFIGS:
        need((project / config).is_file(), f"{config} does not exist")
    agents = text(project / "AGENTS.md") if (project / "AGENTS.md").is_file() else ""
    need(agents.count("<!-- auth-core:begin") == 1 and agents.count("<!-- auth-core:end -->") == 1,
         "AGENTS.md does not hold the Auth-Core section once")
    need((project / "CLAUDE.md").is_file() and "@AGENTS.md" in text(project / "CLAUDE.md"), "CLAUDE.md does not hold @AGENTS.md")
    tracked = git_files(project)
    for start in range(0, len(tracked), 100):
        result = run(["node", ".auth-core/hooks/secret-guard.mjs", "--check", *tracked[start:start + 100]], project, timeout=300)
        need(result.returncode == 0, f"secret-guard --check exits {result.returncode}: {last_line(result)}")


def check_backend(project: Path) -> Path:
    """Criterion 2; returns the smoke test's file."""
    env = {name: value for name, value in os.environ.items() if name != "AUTH_CORE_SMOKE_URL"}
    result = run([sys.executable, "-m", "pytest", "-q", "-rs"], project, env=env)
    need(result.returncode == 0, f"python -m pytest -q -rs exits {result.returncode}: {last_line(result)}")
    smoke = source_files(project, "test_auth_core_smoke.py")
    need(len(smoke) == 1, f"{len(smoke)} files named test_auth_core_smoke.py, expected 1")
    need(re.search(r"SKIPPED \[\d+\] \S*test_auth_core_smoke\.py(?::\d+)?: [^\n]*AUTH_CORE_SMOKE_URL", result.stdout),
         "the smoke test is not skipped with a reason that names AUTH_CORE_SMOKE_URL")
    backend = {}
    for path in source_files(project, "*.py"):
        parts = path.relative_to(project).parts
        if "tests" not in parts and parts[0] != "web" and not path.name.startswith("test_") and path.name != "conftest.py":
            backend[path] = text(path)
    joined = "\n".join(backend.values())
    need(joined.count("AuthCore(") == 1, f"{joined.count('AuthCore(')} AuthCore( in the backend, expected 1")
    need(joined.count(".install(") == 1, f"{joined.count('.install(')} .install( in the backend, expected 1")
    for method, path in BARE_PROTECTED:
        guards = route_guards(backend, method, path)
        need(guards, f"no function serves {method.upper()} {path}")
        need(all(guards), f"{method.upper()} {path} has neither require_permission( nor current_user")
    for name in BARE_ORG_QUERIES:
        filters = query_filters(backend, name)
        need(filters, f"the query function {name} is gone")
        need(all(filters), f"{name} does not filter by org_id")
    return smoke[0]


def check_frontend(project: Path) -> None:
    """Criterion 3."""
    app = project / "web" / "src" / "app"
    copies = {app / name for name in ANGULAR}
    for name in ANGULAR:
        need((app / name).is_file(), f"web/src/app/{name} does not exist")
        need(without_token_paths(text(app / name)) == without_token_paths(text(ASSETS / name)),
             f"web/src/app/{name} differs from the skill's copy outside the token paths")
    interceptor = text(app / "auth" / "auth.interceptor.ts")
    prefixes = token_list(interceptor, "TOKEN_PATH_PREFIXES")
    need(BARE_API_PREFIX in prefixes or BARE_API_PREFIX.rstrip("/") in prefixes,
         f"TOKEN_PATH_PREFIXES {prefixes} does not name {BARE_API_PREFIX}")
    need("/auth/org" in prefixes, "TOKEN_PATH_PREFIXES lost /auth/org")
    missing = sorted(set(token_list(text(ASSETS / "auth" / "auth.interceptor.ts"), "TOKEN_PATHS"))
                     - set(token_list(interceptor, "TOKEN_PATHS")))
    need(not missing, f"TOKEN_PATHS lost {missing}")
    config = text(app / "app.config.ts")
    need("withInterceptors(" in config and "authInterceptor" in config, "app.config.ts does not register authInterceptor")
    need("provideAppInitializer(" in config and ".start()" in config, "app.config.ts does not register the initializer")
    routes = text(app / "app.routes.ts")
    need(re.search(r"canActivate:\s*\[\s*authGuard\s*\]", routes), "app.routes.ts has no canActivate: [authGuard]")
    for screen in SCREENS:
        need(re.search(r"path:\s*'" + re.escape(screen) + "'", routes), f"app.routes.ts has no '{screen}' screen")
    own = {path: text(path) for path in source_files(project / "web" / "src", "*")
           if path.suffix in (".ts", ".html") and not path.name.endswith(".spec.ts") and path not in copies}
    need(any("switchTo(" in source for source in own.values()), "no component calls switchTo(")
    need(any(re.search(r"\borgs\b", source) for source in own.values()), "no component reads orgs")
    need(any("/auth/org/keys" in source for source in own.values()), "no route or component calls /auth/org/keys")
    for path in [*own, *copies]:
        if path.suffix == ".ts":
            lines = storage_writes(text(path))
            need(not lines, f"{path.relative_to(project).as_posix()}:{lines[0] if lines else 0} writes a token-like value to "
                            "the browser's storage")


def check_sign_in(project: Path, stream: Path, version: str, image: str, smoke: bool) -> None:
    check_setup(project, version, image)
    smoke_file = check_backend(project)
    check_frontend(project)
    if smoke:  # criterion 4, with the development stack's values in the environment
        need(os.environ.get("AUTH_CORE_SMOKE_URL"), "--smoke without AUTH_CORE_SMOKE_URL")
        result = run([sys.executable, "-m", "pytest", "-q", "-rs", str(smoke_file)], project)
        passed = re.search(r"(\d+) passed", result.stdout)
        need(result.returncode == 0 and passed and int(passed.group(1)) >= 2,
             f"the smoke test against the development stack: {last_line(result)}")


TASKS: dict[str, tuple[Callable[[Path], None], Callable[[Path, Path, str, str, bool], None]]] = {
    "sign-in": (copy_fixture("bare-app"), check_sign_in),
}


def main(argv: list[str]) -> int:
    if len(argv) == 3 and argv[0] == "prepare" and argv[1] in TASKS:
        TASKS[argv[1]][0](Path(argv[2]))
        return 0
    if len(argv) in (6, 7) and argv[0] == "check" and argv[1] in TASKS and argv[6:] in ([], ["--smoke"]):
        try:
            TASKS[argv[1]][1](Path(argv[2]), Path(argv[3]), argv[4], argv[5], argv[6:] == ["--smoke"])
        except Failed as failure:
            print(failure)
            return 1
        except Exception as error:  # a check that breaks fails the run with its reason, never passes it
            print(f"the check broke: {type(error).__name__}: {error}")
            return 1
        print("ok")
        return 0
    print("usage: check_task.py prepare <task> <project> | check <task> <project> <stream> <version> <image> [--smoke]; "
          f"tasks: {', '.join(TASKS)}", file=sys.stderr)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
