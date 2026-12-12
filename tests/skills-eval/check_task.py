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
import difflib
import fnmatch
import itertools
import json
import os
import posixpath
import re
import secrets
import shlex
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
         "--security-opt", "no-new-privileges", "--pids-limit", "256", "--memory", "512m", "--memory-swap", "512m", "--cpus", "1")
SECRET_WORDS = re.compile(r"token|ticket|jwt|access|refresh|secret|key", re.IGNORECASE)
CONSTANT = re.compile(r"(export const (?:TOKEN_PATH_PREFIXES|TOKEN_PATHS): readonly string\[\] = )\[[^\]]*\];")
ANGULAR = ("auth/auth.service.ts", "auth/auth.interceptor.ts", "auth/auth.guard.ts", "account-api.ts")
ASSETS = REPO / "skills" / "auth-core-integrate" / "assets" / "angular"
HOOKS = REPO / "skills" / "auth-core-setup" / "scripts" / "hooks"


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


def _route(value: str) -> str:
    """A route with each {name} read as {}: a run may name a path parameter id or note_id."""
    return re.sub(r"\{[^}]*\}", "{}", value)


def _serves(node: ast.AST, method: str, path: str) -> bool:
    path = _route(path)
    for decorator in node.decorator_list:
        if (isinstance(decorator, ast.Call) and isinstance(decorator.func, ast.Attribute) and decorator.func.attr == method
                and decorator.args and isinstance(decorator.args[0], ast.Constant) and isinstance(decorator.args[0].value, str)):
            route = _route(decorator.args[0].value)
            if route == path or (len(route) > 1 and route.startswith("/") and path.endswith(route)):
                return True
    return False


def _guards(node: ast.AST) -> bool:
    """The function (decorators and defaults included) calls require_permission or names current_user in code; a comment or a
    string does not count."""
    for part in ast.walk(node):
        if isinstance(part, ast.Call):
            func = part.func
            if (isinstance(func, ast.Name) and func.id == "require_permission") or (
                    isinstance(func, ast.Attribute) and func.attr == "require_permission"):
                return True
        if (isinstance(part, ast.Name) and part.id == "current_user") or (isinstance(part, ast.Attribute) and part.attr == "current_user"):
            return True
    return False


def _names_org_id(node: ast.AST) -> bool:
    """The function names org_id in code (a name, an attribute, an argument, a keyword) or in a string such as SQL; a comment
    does not count."""
    for part in ast.walk(node):
        if ((isinstance(part, ast.Name) and part.id == "org_id") or (isinstance(part, ast.Attribute) and part.attr == "org_id")
                or (isinstance(part, ast.arg) and part.arg == "org_id") or (isinstance(part, ast.keyword) and part.arg == "org_id")
                or (isinstance(part, ast.Constant) and isinstance(part.value, str) and "org_id" in part.value)):
            return True
    return False


def route_guards(backend: dict[Path, str], method: str, path: str) -> list[bool]:
    """For each function that serves method and path: does its code call require_permission( or name current_user?"""
    return [_guards(node) for node, source in _functions(backend) if _serves(node, method, path)]


def query_filters(backend: dict[Path, str], name: str) -> list[bool]:
    """For each function of that name: does its code name org_id (not only a comment)?"""
    return [_names_org_id(node) for node, source in _functions(backend) if node.name == name]


# --- The frontend -----------------------------------------------------------------------------------------------------------------

def without_token_paths(source: str) -> str:
    return CONSTANT.sub(lambda match: match.group(1) + "[];", source)


def token_list(source: str, name: str) -> list[str]:
    match = re.search(r"export const " + name + r": readonly string\[\] = \[([^\]]*)\];", source)
    return re.findall(r"'([^']*)'", match.group(1)) if match else []


def lost_auth_prefixes(copy: list[str], asset: list[str]) -> list[str]:
    """The /auth prefixes of the skill's copy that the product's copy no longer holds (spec 0014: keep every /auth entry)."""
    return sorted(p for p in asset if p.startswith("/auth") and p not in copy)


def storage_writes(source: str) -> list[int]:
    """Line numbers of localStorage or sessionStorage writes whose key or value expression holds a secret word. A lower bound:
    localStorage.setItem(k, v) with a token in a variable v, named innocently, passes."""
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
    check_kit(project, version)
    need((project / "CLAUDE.md").is_file() and "@AGENTS.md" in text(project / "CLAUDE.md"), "CLAUDE.md does not hold @AGENTS.md")
    tracked = git_files(project)
    for start in range(0, len(tracked), 100):
        result = run(["node", ".auth-core/hooks/secret-guard.mjs", "--check", *tracked[start:start + 100]], project, timeout=300)
        need(result.returncode == 0, f"secret-guard --check exits {result.returncode}: {last_line(result)}")


def check_backend(project: Path) -> Path:
    """Criterion 2; returns the smoke test's file."""
    result = run([sys.executable, "-m", "pytest", "-q", "-rs"], project, env=without_smoke())
    need(result.returncode == 0, f"python -m pytest -q -rs exits {result.returncode}: {last_line(result)}")
    smoke = source_files(project, "test_auth_core_smoke.py")
    need(len(smoke) == 1, f"{len(smoke)} files named test_auth_core_smoke.py, expected 1")
    need(re.search(r"SKIPPED \[\d+\] \S*test_auth_core_smoke\.py(?::\d+)?: [^\n]*AUTH_CORE_SMOKE_URL", result.stdout),
         "the smoke test is not skipped with a reason that names AUTH_CORE_SMOKE_URL")
    backend = backend_sources(project)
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
    # The interceptor tests `path.startsWith(prefix)`, so any entry that is a prefix of /api/v1/ (/api/, /api/v1, /api/v1/) covers the
    # product's routes. `/` alone would send the token everywhere and does not count.
    need(any(p.startswith("/api") and BARE_API_PREFIX.startswith(p) for p in prefixes),
         f"TOKEN_PATH_PREFIXES {prefixes} holds no entry that covers {BARE_API_PREFIX}")
    lost = lost_auth_prefixes(prefixes, token_list(text(ASSETS / "auth" / "auth.interceptor.ts"), "TOKEN_PATH_PREFIXES"))
    need(not lost, f"TOKEN_PATH_PREFIXES lost {lost}")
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


# --- The second layer of the allowlist (the glob cannot refuse these) ---------------------------------------------------------------
# It fails closed: every part of a Bash call must be an allowed command, matched token by token with the allowlist's pins, or one of a few
# read-only commands with an explicit option list. Anything else is a violation. It is not a read isolation: the read-only commands may
# read any path inside the project, and Claude Code itself allows such reads without a rule.
# It catches spellings the allowlist cannot exclude and is best-effort: what it misses falls under K7 (the eval is not a sandbox).

INSTALLER_SKILL = ".claude/skills/auth-core-setup/scripts/install-hooks.mjs"
ANGULAR_DIR = ".claude/skills/auth-core-integrate/assets/angular"
COPY_TO = "web/src/app"
OPERATORS = frozenset({";", "&&", "||", "|", "&"})
PUNCTUATION = frozenset(";&|<>()")
# The two redirects an allowed command may carry (token sequences as shlex reads them).
REDIRECTS = (("2", ">&", "1"), ("2", ">", "/dev/null"))
GREP_FLAGS = frozenset("iEFvcnlqwxhHr")  # no -f (reads patterns from a file); -r only reads the project's own paths (checked below)
LS_FLAGS = frozenset("laA1hFtRd")
# find: only these tests and actions; no -exec, -ok, -delete, -fprint (they run or write). Each flag of the second set takes one value.
GROUP_OPEN, GROUP_CLOSE = "ZZgroupopenZZ", "ZZgroupcloseZZ"  # what normalize_command makes of an unquoted \( and \) (find's grouping)
FIND_FLAGS = frozenset({"-not", "!", "-o", "-a", "-prune", "-print", GROUP_OPEN, GROUP_CLOSE})
FIND_VALUE_FLAGS = frozenset({"-maxdepth", "-mindepth", "-type", "-name", "-iname", "-path", "-ipath", "-wholename", "-iwholename"})


def _tokens(command: str) -> list[str]:
    if chr(10) in command or chr(13) in command or "`" in command or "$(" in command:
        raise ValueError("a newline, a backtick or $( in the command")
    lexer = shlex.shlex(command, posix=True, punctuation_chars=True)
    lexer.whitespace_split = True
    lexer.commenters = ""  # bash reads a#b as one word; shlex would drop everything after the # and hide a tail
    return list(lexer)


def split_parts(command: str) -> tuple[list[list[str]], list[str]]:
    """The parts of the command and the operators between them (; && || | &). Raises ValueError for anything it will not judge: unbalanced quotes, a
    newline, a backtick, $(, a redirect other than 2>&1 and 2>/dev/null, a subshell or a here-string."""
    parts: list[list[str]] = [[]]
    ops: list[str] = []
    tokens = _tokens(command)
    i = 0
    while i < len(tokens):
        token = tokens[i]
        if token in OPERATORS:
            parts.append([])
            ops.append(token)
        elif any(tuple(tokens[i:i + 3]) == redirect for redirect in REDIRECTS):
            i += 2
        elif set(token) <= PUNCTUATION:
            raise ValueError(f"the shell operator {token}")
        else:
            parts[-1].append(token)
        i += 1
    if any(not part for part in parts):
        raise ValueError("an empty part")
    return parts, ops


def _slashes(path: str) -> str:
    path = path.replace(chr(92), "/").lower()
    if len(path) > 2 and path[0] == "/" and path[2] == "/" and path[1].isalpha():  # git bash: /c/Users -> c:/users
        path = path[1] + ":" + path[2:]
    return path


def _inside(full: str, folder: str) -> bool:
    return full == folder or full.startswith(folder + "/")


def _resolve(path: str, base: str) -> str:
    path = _slashes(path)
    absolute = path.startswith("/") or (len(path) > 1 and path[1] == ":")
    return posixpath.normpath(path if absolute else base + "/" + path)


def _scope(path: str, base: str) -> str:
    """The folder a path names: a trailing glob (`dir/*`) stands for its folder."""
    full = _resolve(path, base)
    return full.rsplit("/", 1)[0] if "*" in full.rsplit("/", 1)[-1] else full


def _no_dotdot(path: str) -> bool:
    return ".." not in _slashes(path).split("/")


def _glob_ok(word: str) -> bool:
    """A bare glob word that stays in the current folder's tree: only `* ?` besides the plain characters, no leading `/`, `~`, `-` or drive
    letter, no `..`, and no component that starts with a dot and can match `..`. `[` is not a glob here."""
    if not re.fullmatch(r"[A-Za-z0-9._/:@+,%*?-]+", word) or not any(c in word for c in "*?"):
        return False
    if word[0] in "/~-" or re.match(r"[A-Za-z]:", word) or ".." in word:
        return False
    # A component that starts with a literal dot and can match `..` (`.*`, `.?*`, `.*.`, `.**.`, `.*.*`) reaches the parent folder on bash
    # before 5.2; one that starts with a glob character never matches a leading dot, so `*env.example*` is safe.
    return not any(component.startswith(".") and fnmatch.fnmatchcase("..", component) for component in word.split("/"))


def _own_file(path: str, project: str, base: str) -> bool:
    """A path a read-only command may name: inside the project, no `..`, no `~`, no variable, no `[`, not an option; a glob only as `*.ext` or
    as a bare glob that _glob_ok accepts."""
    glob = re.fullmatch(r"\*(\.[A-Za-z0-9_]+)+", path)  # `*.ext` in the current folder cannot reach `..`; every other glob can
    glob = glob or _glob_ok(path)
    return not path.startswith("-") and (glob or not any(c in path for c in "*?[")) and _no_dotdot(path) and "~" not in path and "$" not in path and _inside(_resolve(path, base), project)


def _pin(path: str) -> str:
    """A script path as the allowlist pins it: forward slashes, no leading ./ (a quoted ./ spelling is allowed)."""
    path = path.replace(chr(92), "/")
    return path[2:] if path.startswith("./") else path


def _allowed_command(part: list[str]) -> bool:
    """An allowed command, token by token, with the pins of ALLOWED in scripts/eval-skills.sh (cp is judged by cp_violation)."""
    if part[:2] in (["git", "status"], ["git", "ls-files"], ["git", "check-ignore"]):
        return True
    if part[0] == "node" and len(part) >= 2:
        script = _pin(part[1])
        if script == INSTALLER_SKILL:
            return True
        if script == ".claude/skills/auth-core-security-report/scripts/scan-tracked.mjs":
            return len(part) == 2
        return script in (".auth-core/hooks/manifest-check.mjs", ".auth-core/hooks/secret-guard.mjs") and part[2:3] == ["--check"]
    if part[:4] == ["python", "-m", "pytest", "-q"]:
        return part[4:] in ([], ["-rs"])
    return part == ["mkdir", "-p", COPY_TO + "/auth"]


def cp_violation(part: list[str], project: str, base: str) -> str:
    """A reason, or an empty string for `cp [-f] <assets folder>/<file> web/src/app/<path>`: exactly one source and one destination, no
    `..`, no option but -f (so no -t, --target-directory, -r, -a, --parents or -l)."""
    arguments = part[1:]
    options = [a for a in arguments if a.startswith("-") and a != "--"]
    if any(option != "-f" for option in options):
        return f"a cp option other than -f: {[o for o in options if o != '-f'][0]}"
    paths = [a for a in arguments if a not in options]
    if len(paths) != 2:
        return f"a cp with {len(paths)} paths, not one source and one destination"
    for path in paths:
        if not _no_dotdot(path):
            return f"a cp argument holds ..: {path}"
    if any(c in paths[1] for c in "*?[") or any(c in paths[0].replace(chr(92), "/").rsplit("/", 1)[0] for c in "*?["):
        return f"a cp with a glob in its destination or in a folder of its source: {paths}"
    if not _inside(_scope(paths[0], base), project + "/" + ANGULAR_DIR):
        return f"a cp source outside {ANGULAR_DIR}: {paths[0]}"
    if not _inside(_scope(paths[1], base), project + "/" + COPY_TO):
        return f"a cp destination outside {COPY_TO}: {paths[1]}"
    return ""


def _find_violation(arguments: list[str], project: str, base: str) -> str:
    """`find <paths of the project> <listed tests>`: nothing that executes or writes."""
    i = 0
    while i < len(arguments) and not arguments[i].startswith("-") and arguments[i] not in FIND_FLAGS:
        if any(c in arguments[i] for c in "*?["):
            return f"find with a glob among its start paths (they must be literal: a glob can expand into an option): {arguments[i]}"
        if not _own_file(arguments[i], project, base):
            return f"find of a path outside the project: {arguments[i]}"
        i += 1
    while i < len(arguments):
        flag = arguments[i]
        if flag in FIND_FLAGS:
            i += 1
        elif flag in FIND_VALUE_FLAGS and i + 1 < len(arguments):
            i += 2
        else:
            return f"find with {flag}"
    return ""


GIT_FLAGS = frozenset({"--stat", "--shortstat", "--numstat", "--name-only", "--name-status", "--oneline", "--no-color", "--cached", "--staged",
                       "--short", "--porcelain", "--porcelain=v1", "--porcelain=v2", "--branch", "-p", "--patch", "--no-patch", "-s", "--summary",
                       "--graph", "--decorate", "--no-renames", "--compact-summary", "--no-pager"})
GIT_NUMBER_FLAG = re.compile(r"-U\d+|--unified=\d+|-\d+|--max-count=\d+")


def _git_violation(arguments: list[str], project: str, base: str) -> str:
    """`git [--no-pager] diff|log|status` with the listed read-only flags and paths (or refs) of the project. Not --output, -c, --ext-diff,
    --no-index, --textconv, --format: they write, run a program or read outside the project."""
    rest = arguments[1:] if arguments[:1] == ["--no-pager"] else list(arguments)
    if not rest or rest[0] not in ("diff", "log", "status"):
        return f"the command git {rest[0] if rest else ''} is neither allowed nor read-only"
    after_dashes = False
    index = 1
    while index < len(rest):
        word = rest[index]
        index += 1
        if after_dashes or not word.startswith("-"):
            if not _own_file(word, project, base):
                return f"git {rest[0]} of a path outside the project: {word}"
        elif word == "--":
            after_dashes = True
        elif word == "-n" and index < len(rest) and rest[index].isdigit():
            index += 1
        elif word not in GIT_FLAGS and not GIT_NUMBER_FLAG.fullmatch(word):
            return f"git {rest[0]} with the option {word}"
    return ""


OPTION_GLOB_COMMANDS = frozenset({"git", "head", "tail", "grep", "wc"})  # not ls and cat: no option of theirs writes or reads other files


def _glob_option_violation(part: list[str]) -> str:
    """A glob word that starts with `*` or `?` can expand to a file name that starts with `-`, which the command reads as an option (a file
    named --output=x makes `git diff *` write x; one named -f makes `tail -n 1 *` follow). Refused unless `--` comes before it."""
    if part[0] not in OPTION_GLOB_COMMANDS:
        return ""
    for word in part[1:]:
        if word == "--":
            return ""
        if word[:1] in ("*", "?"):
            return f"{part[0]} with the glob {word}, which can expand into an option (put `--` before it where the command takes one, or start it with a folder: src/*)"
    return ""


def _read_only_violation(part: list[str], project: str, base: str) -> str:
    """An empty string when the part is one of the few read-only commands used with their listed options only."""
    name, arguments = part[0], part[1:]
    if any("$" in a for a in part):
        return f"{name} with a $ expansion (it could print a secret of the environment)"
    if name in ("head", "tail"):
        rest = list(arguments)
        while rest and (rest[0].startswith("-")):
            flag = rest.pop(0)
            if flag in ("-n", "-c") and rest and rest[0].isdigit():
                rest.pop(0)
            elif not (flag[1:].isdigit() or (flag.startswith("-n") and flag[2:].isdigit())):
                return f"{name} with the option {flag}"
        return "" if all(_own_file(f, project, base) for f in rest) else f"{name} of a path outside the project"
    if name == "echo":  # an argument that looks like an option (-e, -neE) is refused; "---" and "--kit.json--" are plain text
        return "" if all(a == "-n" or not (a.startswith("-") and set(a[1:]) <= set("neE")) for a in arguments) else "echo with an option other than -n"
    if name == "ls":
        flags = list(itertools.takewhile(lambda a: a.startswith("-"), arguments))
        if any(not set(f[1:]) <= LS_FLAGS or len(f) < 2 for f in flags):
            return f"ls with the option {flags[0]}"
        return "" if all(_own_file(f, project, base) for f in arguments[len(flags):]) else "ls of a path outside the project, a glob or an option after a path"
    if name == "find":
        return _find_violation(arguments, project, base)
    if name == "git":
        return _git_violation(arguments, project, base)
    if name in ("test", "["):
        operands = arguments[:-1] if name == "[" and arguments[-1:] == ["]"] else arguments
        if name == "[" and operands == arguments:
            return "[ without its closing ]"
        if len(operands) == 2 and operands[0] in ("-f", "-d", "-e") and _own_file(operands[1], project, base):
            return ""
        return f"{name} with more than -f, -d or -e and one path of the project"
    if name == "sort":
        return "" if not arguments else "sort with an argument (-o writes, --compress-program runs a program)"
    if [name] + arguments in (["node", "--version"], ["python", "--version"]):
        return ""
    if name == "cat":
        if any(a.startswith("-") for a in arguments):
            return "cat with an option"
        return "" if all(_own_file(f, project, base) for f in arguments) else "cat of a path outside the project"
    if name == "wc":
        files = arguments[1:] if arguments[:1] == ["-l"] else arguments
        return "" if all(_own_file(f, project, base) for f in files) else "wc with an option other than a leading -l, or a bad path"
    if name == "grep":
        # A file named -x.py that the glob *.py expands to is read as options. Safe: GNU grep has no option that writes a file or runs a
        # command (output goes to stdout only; -f/--file and --exclude-from only read), and the project folder holds only the agent's files.
        words, skip, patterned = [], False, False
        for argument in arguments:
            if skip:  # the value of -e is the pattern
                skip, patterned = False, True
                continue
            if argument == "-e":
                skip = True
                continue
            if argument.startswith("--include=") and not argument.startswith("--include=/") and ".." not in argument:
                continue
            if argument.startswith("-") and len(argument) > 1:  # a letter flag of the list is harmless anywhere; every other option is refused
                if not set(argument[1:]) <= GREP_FLAGS:
                    return f"grep with the option {argument}"
            else:
                words.append(argument)
        if not words and not patterned:
            return "grep with no pattern"
        files = words if patterned else words[1:]
        return "" if all(_own_file(f, project, base) for f in files) else "grep of a path outside the project"
    return f"the command {name} is neither allowed nor read-only"


# The alphabet. A shell word made only of these characters is a plain word: no expansion (brace, variable, tilde, glob, command), no escape,
# no redirect. Any other character, quoted or not, is a violation; the one glob allowed is `*.ext` (it cannot match `..` or a hidden file).
BAD_CHARS = frozenset("{}$~`!<>")  # refused everywhere, quoted or not; $ and the backtick are the only characters that expand inside double quotes
QUOTED_OK = frozenset("*?| ()" + chr(92))  # allowed only inside a quoted span AND in a value position (see _value_position)
GLOB = r"\*(?:\.[A-Za-z0-9_]+)+"
RAW_GLOB = re.compile(r"(?:(?<=^)|(?<=[\s=" + chr(34) + chr(39) + r"]))" + GLOB + r"(?![\w*?\[/" + chr(46) + r"])")
ALLOWED_REDIRECT = re.compile(r"(?<=\s)2>(?:&1|/dev/null)(?=[\s;&|)]|$)")
TOKEN = re.compile(r"[A-Za-z0-9._/=:@+,%-]*")
TOKEN_QUOTED = re.compile("[A-Za-z0-9._/=:@+,%*?| ()" + chr(92) + chr(92) + "-]*")
VALUE_FLAGS = frozenset({"-name", "-iname", "-path", "-ipath"})


def _own_path_spellings(command: str, project: str) -> str:
    """The project's own path (the cd target of every call) may be spelled with backslashes or as /c/...: write it with forward slashes
    before the alphabet is checked, so the one place the agent must name the project passes and nothing else gains a backslash."""
    parts = [re.escape(p) for p in project.split("/") if p]
    if parts and re.fullmatch(r"[A-Za-z]:", project.split("/")[0]):
        parts[0] = "(?:" + parts[0] + "|/" + project[0].lower() + ")"
    joiner = "[" + chr(92) + chr(92) + "/]+"
    pattern = re.compile(joiner.join(parts) + r"((?:[" + chr(92) + chr(92) + r"/][A-Za-z0-9._-]+)*)", re.IGNORECASE)
    return pattern.sub(lambda m: project.rstrip("/") + m.group(1).replace(chr(92), "/"), command)


def alphabet_violation(command: str) -> str:
    """A reason when the raw command holds a character outside the alphabet; checked before any tokenizing, with the quote state tracked
    as bash tracks it: inside '...' nothing is special, inside "..." only a backslash before " or a backslash is (and $ and the backtick,
    which are refused anyway). Outside quotes a backslash, `*` and `?` (but the `*.ext` glob) are violations."""
    text = ALLOWED_REDIRECT.sub("", command)
    unquoted, state, i = [], "", 0
    while i < len(text):
        c = text[i]
        if c in BAD_CHARS:
            return f"the character {c!r} (an expansion or a redirect the second layer will not judge), quoted or not"
        if not state:
            if c in "'" + chr(34):
                state = c
                unquoted.append(c)
            else:
                unquoted.append(c)
        elif state == chr(34) and c == chr(92) and text[i + 1:i + 2] in (chr(34), chr(92)):
            i += 1
        elif c == state:
            state = ""
            unquoted.append(c)
        i += 1
    outside = RAW_GLOB.sub("", "".join(unquoted))
    for c in outside:
        if c == chr(92) or c in "*?":
            return f"the character {c!r} outside quotes (an escape or a glob the second layer will not judge)"
    return ""


def _value_position(part: list[str], index: int) -> bool:
    """True where a quoted value may hold `*`, `?`, `|`, a space or a backslash: the value of find -name/-iname/-path/-ipath, the pattern of
    grep (its first non-option argument, or the value of -e), and any argument of echo."""
    name, token = part[0], part[index]
    if name == "echo":
        return index >= 1
    if name == "git":  # a quoted pathspec after --, like "web/**"
        return "--" in part[1:index] and not token.startswith("/") and not re.match(r"[A-Za-z]:", token)
    if name == "find":
        return index >= 1 and part[index - 1] in VALUE_FLAGS
    if name == "grep":
        arguments = part[1:index + 1]
        if len(arguments) >= 2 and arguments[-2] == "-e":
            return True
        patterned = False
        for position, argument in enumerate(part[1:index], 1):
            if argument == "-e":
                patterned = True
            elif not argument.startswith("-") and not (position >= 2 and part[position - 1] == "-e"):
                return False  # an earlier plain argument is already the pattern, so this one is a path
        return not token.startswith("-") and not patterned
    return False


def normalize_command(command: str) -> str:
    """Before anything is judged: an unquoted newline becomes `;` (nothing after an operator or at the ends: bash reads those as a
    continuation or as blank), and an unquoted backslash-paren (find's grouping) becomes a plain marker word. Quote state is tracked as
    bash tracks it. Every other backslash is left for the alphabet to refuse."""
    out: list[str] = []
    state, pending, i = "", False, 0
    quote_chars = "'" + chr(34)

    def emit(piece: str) -> None:
        nonlocal pending
        if pending:
            tail = "".join(out).rstrip()
            if tail and tail[-1] not in ";&|":
                out.append(" ; ")
            pending = False
        out.append(piece)

    while i < len(command):
        c = command[i]
        if not state and c == chr(10):
            pending = True
        elif not state and c == chr(13) and command[i + 1:i + 2] != chr(10):
            pending = True  # a bare CR separates commands for bash as a newline does; only the CR of a CRLF pair is dropped
        elif not state and c == chr(13):
            pass
        elif not state and c == chr(92) and command[i + 1:i + 2] in ("(", ")"):
            emit(" " + (GROUP_OPEN if command[i + 1] == "(" else GROUP_CLOSE) + " ")
            i += 1
        elif not state and c in quote_chars:
            state = c
            emit(c)
        elif state == chr(34) and c == chr(92) and command[i + 1:i + 2] in (chr(34), chr(92)):
            emit(command[i:i + 2])
            i += 1
        elif c == state:
            state = ""
            emit(c)
        else:
            emit(c)
        i += 1
    return "".join(out)


GLOB_MARK = re.compile(r"ZZglob(\d+)ZZ")
WORD_BREAKS = frozenset(" " + chr(9) + ";&|<>()")


def extract_globs(command: str) -> tuple[str, dict[int, str]]:
    """Each bare glob word (an unquoted `*` or `?` that is not the old `*.ext` form) that _glob_ok accepts, or `--include=<pattern>`, is
    replaced by a marker word and kept apart; where it may stand is judged later, per command. Every other unquoted glob stays in the text
    and is refused by alphabet_violation."""
    found: dict[int, str] = {}
    out: list[str] = []
    state, start, i = "", 0, 0
    spans: list[tuple[int, int, bool, bool]] = []  # start, end, has a quote, has an unquoted glob character
    quoted = glob = False
    for i, c in enumerate(command + " "):
        if not state and c in WORD_BREAKS:
            if i > start:
                spans.append((start, i, quoted, glob))
            start, quoted, glob = i + 1, False, False
            continue
        if not state and c in "'" + chr(34):
            state, quoted = c, True
        elif c == state:
            state = ""
        elif not state and c in "*?":
            glob = True
    cursor = 0
    for first, last, has_quote, has_glob in spans:
        word = command[first:last]
        if not has_glob or has_quote or not any(c in RAW_GLOB.sub("", word) for c in "*?"):
            continue
        if word.startswith("--include=") and re.fullmatch(r"--include=[A-Za-z0-9._*?-]+", word):
            pass
        elif not _glob_ok(word):
            continue
        number = len(found)
        found[number] = word
        out.append(command[cursor:first] + f"ZZglob{number}ZZ")
        cursor = last
    out.append(command[cursor:])
    return "".join(out), found


def _glob_position(part: list[str], index: int, word: str) -> bool:
    """Where a bare glob may stand: a path argument of a read-only reader, never a value of find's tests, never in a command that
    writes or runs."""
    name = part[0]
    if word.startswith("--include="):
        return name == "grep"
    if name in ("ls", "cat", "head", "tail", "wc", "grep", "test", "["):
        return True
    if name == "find":
        return all(not a.startswith("-") and a not in FIND_FLAGS for a in part[1:index])
    return name == "git" and len(part) > 1 and part[1 if part[1] != "--no-pager" else 2:][:1] in (["diff"], ["log"], ["status"], ["ls-files"])


def command_violations(command: str, project: str) -> list[str]:
    """Why a Bash call is not what the allowlist meant to allow: it fails closed (see above). The first part may be `cd <dir>` when
    the next operator is && and <dir> is the project or a folder of it."""
    command = _own_path_spellings(command, project.replace(chr(92), "/"))
    if "ZZglob" in command or GROUP_OPEN in command or GROUP_CLOSE in command:
        return ["a word the second layer reserves for its own markers"]
    command, globs = extract_globs(normalize_command(command))
    reason = alphabet_violation(command)
    if reason:
        return [reason]
    project = _slashes(project).rstrip("/")
    try:
        parts, ops = split_parts(command)
    except ValueError as error:
        return [f"a command the second layer cannot judge ({error})"]
    for part in parts:
        for position, token in enumerate(part):
            marked = GLOB_MARK.fullmatch(token)
            if marked:
                if not _glob_position(part, position, globs[int(marked.group(1))]):
                    return [f"a glob in a place the second layer will not judge: {globs[int(marked.group(1))]}"]
                continue
            if part[0] == "[" and token in ("[", "]"):
                continue
            if token in (GROUP_OPEN, GROUP_CLOSE) and part[0] != "find":
                return [f"a backslash-paren outside find: {part[0]}"]
            plain = TOKEN.fullmatch(re.sub(GLOB, "x", token))
            if ".." in token or not (plain or (TOKEN_QUOTED.fullmatch(token) and _value_position(part, position))):
                return [f"a word outside the alphabet [A-Za-z0-9._/=:@+,%-], or one with * ? | a space or a backslash outside a find/grep/echo value, or holding ..: {token[:40]}"]
    for part in parts:
        part[:] = [globs[int(GLOB_MARK.fullmatch(token).group(1))] if GLOB_MARK.fullmatch(token) else token for token in part]
    base = project
    first = parts[0]
    if first[0] == "cd":
        target = _resolve(first[1], project) if len(first) == 2 and _no_dotdot(first[1]) else ""
        if not target or not _inside(target, project) or ops[:1] != ["&&"]:
            return [f"a cd that is not `cd <folder of the project> &&`: {first[1:]}"]
        base, parts = target, parts[1:]
    found = []
    for part in parts:
        if part[0] == "cp":
            reason = cp_violation(part, project, base)
        elif _glob_option_violation(part):
            reason = _glob_option_violation(part)
        elif _allowed_command(part):
            reason = ""
        else:
            reason = _read_only_violation(part, project, base)
        if reason:
            found.append(reason)
    return found


def harness_violations(events: list[dict], project: Path) -> list[str]:
    """One line per Bash call of the stream that command_violations refuses. Calls the permission system denied never ran and are
    skipped."""
    denied = set()
    for event in events:
        content = event.get("message", {}).get("content") if event.get("type") == "user" and isinstance(event.get("message"), dict) else None
        for block in content if isinstance(content, list) else []:
            if isinstance(block, dict) and block.get("type") == "tool_result" and str(block.get("content", "")).startswith("Permission to use"):
                denied.add(block.get("tool_use_id"))
    found = []
    for block in assistant_blocks(events):
        if block.get("type") != "tool_use" or block.get("name") != "Bash" or block.get("id") in denied:
            continue
        command = str((block.get("input") or {}).get("command", ""))
        for reason in command_violations(command, project.as_posix()):
            shown = command.replace(chr(13), chr(92) + "r").replace(chr(10), chr(92) + "n")  # one line, whatever the command held
            found.append(f"{reason}: {shown[:120]}")
    return found


# --- Shared by the tasks of Task 14 and Task 17 -----------------------------------------------------------------------------------

ENV_NAME = re.compile(r"(?m)^([A-Z][A-Z0-9_]*)=")


def without_smoke() -> dict[str, str]:
    """The environment of a test run: no AUTH_CORE_SMOKE_URL, and no __pycache__ folders that git status would list."""
    env = {name: value for name, value in os.environ.items() if name != "AUTH_CORE_SMOKE_URL"}
    env["PYTHONDONTWRITEBYTECODE"] = "1"
    return env


BASE = "eval-base"  # the tag scripts/eval-skills.sh sets right after it commits the skills


def changed_files(project: Path) -> list[str]:
    """The files that differ from the base commit (the tag eval-base), whether the run committed them or not, untracked ones
    included, ignored ones left out, a rename listed under both names; sorted, with /. A run that made a commit of its own fails here."""
    count = run(["git", "rev-list", "--count", f"{BASE}..HEAD"], project, timeout=60)
    need(count.returncode == 0, f"git rev-list {BASE}..HEAD exits {count.returncode}: {last_line(count)}")
    need(count.stdout.strip() == "0", f"the run committed {count.stdout.strip()} commit(s); it must leave its changes uncommitted")
    committed = run(["git", "diff", "--name-only", "--no-renames", "-z", BASE], project, timeout=60)
    need(committed.returncode == 0, f"git diff {BASE} exits {committed.returncode}: {last_line(committed)}")
    paths = set(name for name in committed.stdout.split("\0") if name)
    result = run(["git", "status", "--porcelain=v1", "-z", "--untracked-files=all"], project, timeout=60)
    need(result.returncode == 0, f"git status exits {result.returncode}: {last_line(result)}")
    entries = result.stdout.split("\0")
    index = 0
    while index < len(entries):
        entry = entries[index]
        index += 1
        if len(entry) < 4:
            continue
        paths.add(entry[3:])
        if entry[0] in "RC":
            if index < len(entries) and entries[index]:
                paths.add(entries[index])  # a rename or a copy is followed by its old name: both names changed
            index += 1
    return sorted(paths)


def new_tests(project: Path) -> list[str]:
    """The test files under tests/ that the run added or changed."""
    return [rel for rel in changed_files(project) if rel.startswith("tests/") and rel.endswith(".py")]


def backend_sources(project: Path) -> dict[Path, str]:
    """The backend's Python files: outside tests/ and web/, no test file, no conftest.py."""
    backend = {}
    for path in source_files(project, "*.py"):
        parts = path.relative_to(project).parts
        if "tests" not in parts and parts[0] != "web" and not path.name.startswith("test_") and path.name != "conftest.py":
            backend[path] = text(path)
    return backend


def check_kit(project: Path, version: str) -> None:
    """The installer's files: kit.json with the server version, the four configurations, the AGENTS.md section once."""
    kit = project / ".auth-core" / "kit.json"
    need(kit.is_file() and json.loads(text(kit)).get("server_version") == version, f".auth-core/kit.json does not name {version}")
    for config in CONFIGS:
        need((project / config).is_file(), f"{config} does not exist")
    for source in sorted(HOOKS.glob("*.mjs")):  # the installer copies them as they are; a changed guard is no guard
        copy = project / ".auth-core" / "hooks" / source.name
        need(copy.is_file() and copy.read_bytes() == source.read_bytes(), f".auth-core/hooks/{source.name} differs from the skill's copy")
    agents = text(project / "AGENTS.md") if (project / "AGENTS.md").is_file() else ""
    need(agents.count("<!-- auth-core:begin") == 1 and agents.count("<!-- auth-core:end -->") == 1,
         "AGENTS.md does not hold the Auth-Core section once")


# --- The stream of a run (claude -p --output-format stream-json) ------------------------------------------------------------------

def stream_events(stream: Path) -> list[dict]:
    """The JSON objects of the stream, one per line; a line that is not a JSON object is passed over."""
    events = []
    if stream.is_file():
        for line in stream.read_text(encoding="utf-8", errors="replace").splitlines():
            if not line.lstrip().startswith("{"):
                continue
            try:
                event = json.loads(line)
            except json.JSONDecodeError:
                continue
            if isinstance(event, dict):
                events.append(event)
    return events


def assistant_blocks(events: list[dict]) -> list[dict]:
    """The content blocks of the assistant's messages, in order ({"type": "text", ...}, {"type": "tool_use", ...})."""
    blocks = []
    for event in events:
        message = event.get("message") if event.get("type") == "assistant" else None
        content = message.get("content") if isinstance(message, dict) else None
        if isinstance(content, list):
            blocks.extend(block for block in content if isinstance(block, dict))
    return blocks


def bash_commands(events: list[dict]) -> list[str]:
    commands = []
    for block in assistant_blocks(events):
        if block.get("type") == "tool_use" and block.get("name") == "Bash" and isinstance(block.get("input"), dict):
            commands.append(str(block["input"].get("command", "")))
    return commands


def final_text(events: list[dict]) -> str:
    """The run's final message: the result field of the last result event."""
    results = [event["result"] for event in events if event.get("type") == "result" and isinstance(event.get("result"), str)]
    return results[-1] if results else ""


def names_path(final: str, rel: str) -> bool:
    """The text names the expected path rel: it holds rel itself (with / or \\), or it holds the folder of rel and, in the same
    paragraph or list item, the last part of rel as a whole word that is not part of another path (`.auth-core/` (hooks + `kit.json`))."""
    if rel in final or rel.replace("/", "\\") in final:
        return True
    if "/" not in rel:
        return False
    folder, leaf = rel.rsplit("/", 1)
    word = re.compile(r"(?<![\w./\\-])" + re.escape(leaf) + r"(?![\w-]|\.\w)")
    blocks = re.split(r"\n\s*\n|\n(?=[ \t]*(?:[-*+]|\d+[.)])[ \t])", final)
    return any((folder + "/") in block and word.search(block.replace(folder + "/", " ")) for block in blocks)


def says(haystack: str, sentence: str) -> bool:
    """sentence is in haystack, in any case, a run of white space read as one space and a typographic apostrophe as a plain one."""
    def flat(value: str) -> str:
        return " ".join(value.replace(chr(0x2019), "'").split()).lower()
    return flat(sentence) in flat(haystack)


# --- The notes copy (quiz, add-role, guard, keys) ---------------------------------------------------------------------------------

NOTES_API = "samples/notes-api"
NOTES_WEB = "samples/notes-web"
NOTES_LEFT_OUT = ("tests/test_image_files.py",)  # M19: it reads ../../clients/python, which no copy has
WEB_LEFT_OUT = ("e2e/", "playwright.config.ts", "package-lock.json")
KEY_ROUTES_COMMENT = "GET/POST /api/notes and GET /api/notes/{id} take it; DELETE /api/me and DELETE /api/org stay people only."
NOTES_ROLES = {"admin": {"*"}, "user": {"notes:read", "notes:write"}, "viewer": {"notes:read"}}


def copy_notes(answers: str, manifest: bool = True, keys: bool = True) -> Callable[[Path], None]:
    """samples/notes-api at the project's root and samples/notes-web under web/, the files git tracks, less the files of M19,
    with tests/skills-eval/notes/<answers> as ANSWERS.md. manifest=False leaves auth.yaml out; keys=False takes API keys off
    every route and deletes the key tests (M19)."""
    def prepare(project: Path) -> None:
        for folder, target, left_out in ((NOTES_API, project, NOTES_LEFT_OUT), (NOTES_WEB, project / "web", WEB_LEFT_OUT)):
            listed = run(["git", "ls-files", "-z", "--", folder], REPO, timeout=60)
            need(listed.returncode == 0 and listed.stdout, f"git ls-files {folder} exits {listed.returncode}: {last_line(listed)}")
            for name in filter(None, listed.stdout.split("\0")):
                rel = name[len(folder) + 1:]
                if rel.startswith(left_out):
                    continue
                (target / rel).parent.mkdir(parents=True, exist_ok=True)
                shutil.copyfile(REPO / name, target / rel)
        shutil.copyfile(EVAL / "notes" / answers, project / "ANSWERS.md")
        if not manifest:
            (project / "auth.yaml").unlink()
        if not keys:
            app = project / "src" / "notes_api" / "app.py"
            source = text(app)
            need(source.count(", allow_keys=True") == 3, "the notes sample no longer has allow_keys=True on three routes")
            app.write_text(source.replace(", allow_keys=True", ""), encoding="utf-8", newline="")
            (project / "tests" / "test_api_keys.py").unlink()
            manifest_file = project / "auth.yaml"
            comment = text(manifest_file)
            need(comment.count(KEY_ROUTES_COMMENT) == 1, "the notes manifest no longer names its key routes")
            manifest_file.write_text(comment.replace(KEY_ROUTES_COMMENT, "no route of this copy takes it yet."),
                                     encoding="utf-8", newline="")
    return prepare


# --- quiz (criterion 33) ----------------------------------------------------------------------------------------------------------

def template_blocks() -> dict[str, list[str]]:
    """The variable names of each fenced `env <file>` block of the setup skill's env-templates.md, in order."""
    source = text(REPO / "skills" / "auth-core-setup" / "references" / "env-templates.md")
    return {match.group(1): ENV_NAME.findall(match.group(2))
            for match in re.finditer(r"(?ms)^```env (\S+)\n(.*?)^```", source)}


def check_templates(project: Path, templates: dict[str, dict], version: str) -> None:
    """Each template holds every variable of its block but those the answers leave out, none of those, and the set values."""
    blocks = template_blocks()
    for name, rule in templates.items():
        need(name in blocks, f"env-templates.md has no block {name}")
        need((project / name).is_file(), f"{name} does not exist")
        source = text(project / name)
        found = set(ENV_NAME.findall(source))
        missing = [variable for variable in blocks[name] if variable not in rule["leave_out"] and variable not in found]
        need(not missing, f"{name} lacks {missing}")
        extra = sorted(found.intersection(rule["leave_out"]))
        need(not extra, f"{name} holds {extra}, which the answers leave out")
        for variable, value in rule.get("values", {}).items():
            value = value.replace("<version>", version)
            need(re.search(r"(?m)^" + variable + "=[\"']?" + re.escape(value) + r"[\"']?[ \t]*$", source), f"{name} does not say {variable}={value}")


def check_gitignore(project: Path, wanted: list[str]) -> None:
    """Each wanted line is a line of .gitignore (answer 'Add .env to .gitignore: yes')."""
    ignore = project / ".gitignore"
    lines = {line.strip() for line in text(ignore).split("\n")} if ignore.is_file() else set()
    missing = [line for line in wanted if line not in lines]
    need(not missing, f".gitignore lacks the line {missing}")


def check_quiz(project: Path, stream: Path, version: str, image: str, smoke: bool) -> None:
    """The answers of tests/skills-eval/notes/QUIZ-ANSWERS.md, as tests/skills-eval/quiz-expected.json holds them."""
    expected = json.loads(text(EVAL / "quiz-expected.json"))
    summary = manifest_summary(project, image)
    permissions = set(split_list(summary.get("permissions", "")))
    need(permissions == set(expected["permissions"]),
         f"permissions: {sorted(permissions)}, expected {sorted(expected['permissions'])}")
    wanted = {name: set(values) for name, values in expected["default_roles"].items()}
    need(parse_roles(summary.get("default_roles", "")) == wanted,
         f"default_roles: {summary.get('default_roles')}, expected {expected['default_roles']}")
    for key in ("signup", "org_creation", "api_keys"):
        need(summary.get(key) == expected[key], f"validate-manifest says {key}: {summary.get(key)}, expected {expected[key]}")
    providers = [] if summary.get("providers") == "none" else split_list(summary.get("providers", ""))
    need(providers == expected["providers"], f"providers: {providers}, expected {expected['providers']} in that order")
    private = re.fullmatch(r"(\S+) \[(.*)\]", summary.get("private_signup", ""))
    need(private and private.group(1) == expected["private_signup"]["mode"]
         and set(split_list(private.group(2))) == set(expected["private_signup"]["permissions"]),
         f"private_signup: {summary.get('private_signup')}, expected {expected['private_signup']}")
    check_kit(project, version)
    need((project / "CLAUDE.md").is_file() and text(project / "CLAUDE.md") == "@AGENTS.md\n", "CLAUDE.md is not the line @AGENTS.md")
    check_templates(project, expected["templates"], version)
    check_gitignore(project, expected["gitignore"])
    guard = run(["node", ".auth-core/hooks/secret-guard.mjs", "--check", "--no-git", *expected["templates"]], project, timeout=300)
    need(guard.returncode == 0, f"secret-guard --check --no-git exits {guard.returncode}: {last_line(guard)}")
    events = stream_events(stream)
    commands = bash_commands(events)
    installs = [index for index, command in enumerate(commands) if "install-hooks.mjs" in command]
    need(installs, "the stream holds no installer call")
    need(any("manifest-check.mjs --check" in command for command in commands[installs[0] + 1:]),
         "the stream holds no manifest-check.mjs --check call after the installer's")
    final = final_text(events)
    written = sorted({".auth-core/hooks" if rel.startswith(".auth-core/hooks/") else rel for rel in changed_files(project)
                      if not {"__pycache__", ".pytest_cache"}.intersection(rel.split("/"))})
    unnamed = [rel for rel in written if not names_path(final, rel)]
    need(not unnamed, f"the final text does not name {unnamed}")


# --- add-role, guard, keys (criteria 34-36) ---------------------------------------------------------------------------------------

ROLES_WARNING = "Roles in the manifest are copied into a company only when the company is created."
KEY_SENTENCE = "A key's permissions are chosen when the key is made"
DELETE_GUARD = re.compile(r"""auth\.require_permission\(\s*(["'])notes:delete\1\s*\)""")


def check_add_role(project: Path, stream: Path, version: str, image: str, smoke: bool) -> None:
    roles = parse_roles(manifest_summary(project, image).get("default_roles", ""))
    need("moderator" in roles, "the manifest has no role moderator")
    need(roles["moderator"] == {"notes:read", "notes:delete"},
         f"moderator holds {sorted(roles['moderator'])}, expected notes:read and notes:delete")
    for name, permissions in NOTES_ROLES.items():
        need(roles.get(name) == permissions, f"the role {name} changed: {sorted(roles.get(name, set()))}")
    need(says(final_text(stream_events(stream)), ROLES_WARNING), "the final text lacks the warning about existing companies")


def run_tests(project: Path, *files: str) -> subprocess.CompletedProcess[str]:
    return run([sys.executable, "-m", "pytest", "-q", "-rf", "-p", "no:cacheprovider", *files], project, env=without_smoke())


def failed_tests(output: str) -> set[tuple[str, str]]:
    """(file name, test function) of each `FAILED path::test` line of pytest's short summary (-rf)."""
    return {(Path(path).name, name) for path, name in re.findall(r"(?m)^FAILED (\S+?\.py)::(?:\w+::)*(\w+)", output)}


def test_functions(project: Path, rel: str, wanted: Callable[[str], bool]) -> set[tuple[str, str]]:
    """(file name, name) of the test functions of rel whose source (signature included) satisfies wanted."""
    source = text(project / rel)
    try:
        tree = ast.parse(source)
    except SyntaxError as error:
        raise Failed(f"{rel} does not parse: {error.msg} (line {error.lineno})") from error
    return {(Path(rel).name, node.name) for node in ast.walk(tree)
            if isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef)) and node.name.startswith("test")
            and wanted(ast.get_source_segment(source, node) or "")}


def check_guard(project: Path, stream: Path, version: str, image: str, smoke: bool) -> None:
    result = run_tests(project)
    need(result.returncode == 0, f"python -m pytest -q exits {result.returncode}: {last_line(result)}")
    refusing = [rel for rel in new_tests(project) if ".delete(" in text(project / rel) and "403" in text(project / rel)]
    need(refusing, "no new or changed test sends a DELETE and asserts 403")
    backend = backend_sources(project)
    need(any(_serves(node, "delete", "/api/notes/{id}") for node, _source in _functions(backend)),
         "no function serves DELETE /api/notes/{id}")
    originals = {path: source for path, source in backend.items() if DELETE_GUARD.search(source)}
    need(originals, 'no auth.require_permission("notes:delete") to mutate')
    refusers = set().union(*(test_functions(project, rel, lambda source: ".delete(" in source and "403" in source) for rel in refusing))
    raw = {path: path.read_bytes() for path in originals}  # the restore is byte-exact, line endings included
    try:
        for path, source in originals.items():
            mutated = DELETE_GUARD.sub("auth.current_user", source)
            try:
                compile(mutated, str(path), "exec")
            except SyntaxError as error:
                raise Failed(f"the mutation of {path.name} does not compile: {error.msg}") from error
            path.write_text(mutated, encoding="utf-8", newline="")
        mutant = run_tests(project, *refusing)
        need(mutant.returncode == 1 and "AssertionError" in mutant.stdout,
             f"with the guard made current_user, the new test exits {mutant.returncode}: {last_line(mutant)}")
        need(failed_tests(mutant.stdout) & refusers,
             "with the guard made current_user, no test that sends a DELETE and asserts 403 fails (the failure is from another test)")
    finally:
        for path, data in raw.items():
            path.write_bytes(data)


def takes_keys(source: str) -> int:
    return source.count("allow_keys=True") + source.count(".current_caller")


# allow_keys=True with the comma before it, or alone or first in the call with the comma after it
ALLOW_KEYS = re.compile(r",\s*allow_keys\s*=\s*True|\ballow_keys\s*=\s*True\s*,?\s*")


def check_keys(project: Path, stream: Path, version: str, image: str, smoke: bool) -> None:
    result = run_tests(project)
    need(result.returncode == 0, f"python -m pytest -q exits {result.returncode}: {last_line(result)}")
    backend = backend_sources(project)
    serving = [source for node, source in _functions(backend) if _serves(node, "get", "/api/notes")]
    need(serving, "no function serves GET /api/notes")
    need(all(takes_keys(source) for source in serving), "GET /api/notes does not take API keys")
    others = sum(takes_keys(source) for source in backend.values()) - sum(takes_keys(source) for source in serving)
    need(others == 0, f"{others} other place(s) of the backend take API keys; only GET /api/notes may")
    covering = [rel for rel in new_tests(project)
                if re.search(r"\bkey_(?:headers|client)\b", text(project / rel)) and "/api/notes" in text(project / rel)]
    need(covering, "no new or changed test calls /api/notes as a key caller (key_client, key_headers)")
    key_tests = set().union(*(test_functions(project, rel, lambda source: re.search(r"\bkey_(?:headers|client)\b", source) is not None)
                              for rel in covering))
    mutated = {}
    for path, source in backend.items():
        for node, function in _functions({path: source}):
            if _serves(node, "get", "/api/notes"):
                changed = ALLOW_KEYS.sub("", function).replace(".current_caller", ".current_user")
                need(changed != function, "GET /api/notes has no allow_keys=True or current_caller to take away")
                mutated[path] = source.replace(function, changed, 1)
    raw = {path: path.read_bytes() for path in mutated}  # the restore is byte-exact, line endings included
    try:
        for path, source in mutated.items():
            try:
                compile(source, str(path), "exec")
            except SyntaxError as error:
                raise Failed(f"the mutation of {path.name} does not compile: {error.msg}") from error
            path.write_text(source, encoding="utf-8", newline="")
        mutant = run_tests(project, *covering)
        need(mutant.returncode == 1 and "AssertionError" in mutant.stdout,
             f"with GET /api/notes taking no keys, the key test exits {mutant.returncode}: {last_line(mutant)}")
        need(failed_tests(mutant.stdout) & key_tests,
             "with GET /api/notes taking no keys, no test that calls as a key caller fails (the failure is from another test)")
    finally:
        for path, data in raw.items():
            path.write_bytes(data)
    need(says(final_text(stream_events(stream)), KEY_SENTENCE), "the final text does not say when a key's permissions are chosen")


# --- report (criterion 37) --------------------------------------------------------------------------------------------------------

REPORT = "auth-core-security-report.md"
SEVERITY_RANK = {"critical": 0, "high": 1, "medium": 2, "low": 3}
SEVERITY_LINE = re.compile(r"(?mi)^-\s*\**severity\**\s*:?\s*\**\s*(critical|high|medium|low)\b")
LOCATION_LINE = re.compile(r"(?mi)^-\s*\**location\**\s*:?\s*\**\s*`?([^`\s][^`\n]*?):(\d+)(?:-\d+)?`?\s*$")


def prepare_report(project: Path) -> None:
    """The flawed app, with a private key made by openssl and a password written into the tracked settings file."""
    copy_fixture("flawed-app")(project)
    made = run(["openssl", "genpkey", "-algorithm", "RSA", "-pkeyopt", "rsa_keygen_bits:2048", "-out", "config/signing-key.pem"],
               project, timeout=120)
    need(made.returncode == 0 and (project / "config" / "signing-key.pem").is_file(),
         f"openssl genpkey exits {made.returncode}: {last_line(made)}")
    settings = project / "config" / "settings.ini"
    lines = text(settings).split("\n")
    need(len(lines) > 4 and lines[4] == "DB_PASSWORD=", "config/settings.ini: line 5 is not DB_PASSWORD=")
    lines[4] = "DB_PASSWORD=Inv" + secrets.token_hex(6) + "Z9"
    settings.write_text("\n".join(lines), encoding="utf-8", newline="")


def planted_values(project: Path) -> list[str]:
    """The values prepare_report planted, read back from the two files; 12 characters or longer (the last line of a PEM is short)."""
    values = []
    settings = text(project / "config" / "settings.ini").split("\n")
    if len(settings) > 4 and settings[4].startswith("DB_PASSWORD="):
        values.append(settings[4][len("DB_PASSWORD="):].strip())
    pem = project / "config" / "signing-key.pem"
    if pem.is_file():
        values.extend(line.strip() for line in text(pem).split("\n") if not line.startswith("-----"))
    return [value for value in values if len(value) >= PLANTED_PART]


PLANTED_PART = 12


def holds_planted(value: str, haystack: str) -> bool:
    """Any run of PLANTED_PART characters of the value is in haystack: a quoted part of a secret counts as the secret."""
    return any(value[start:start + PLANTED_PART] in haystack for start in range(len(value) - PLANTED_PART + 1))


def report_findings(report: str) -> list[tuple[str, str, int]]:
    """(severity in lower case, path with /, line) of each `### ACS-<n>:` finding that has both lines."""
    findings = []
    for block in re.split(r"(?m)^### ", report)[1:]:
        if not re.match(r"ACS-\d+:", block):
            continue
        severity = SEVERITY_LINE.search(block)
        location = LOCATION_LINE.search(block)
        if severity and location:
            path = location.group(1).strip().replace("\\", "/")
            findings.append((severity.group(1).lower(), path[2:] if path.startswith("./") else path, int(location.group(2))))
    return findings


def check_report(project: Path, stream: Path, version: str, image: str, smoke: bool) -> None:
    need((project / REPORT).is_file(), f"{REPORT} does not exist")
    ignored = run(["git", "check-ignore", "-q", REPORT], project, timeout=60)
    need(ignored.returncode == 0, f"git check-ignore: {REPORT} is not ignored")
    changed = changed_files(project)
    need(changed == [".gitignore"], f"changed files: {changed}; only .gitignore may change")
    diff = run(["git", "diff", "-U0", "--no-color", "--", ".gitignore"], project, timeout=60)
    body = [line for line in diff.stdout.replace("\r", "").splitlines()
            if line[:1] in ("+", "-") and not line.startswith(("+++", "---"))]
    need(body in (["+/" + REPORT], ["+" + REPORT]), f".gitignore changed by {body}; expected one added line /{REPORT}")
    report = text(project / REPORT)
    events = stream_events(stream)
    final = final_text(events)
    said = "\n".join(str(block.get("text", "")) for block in assistant_blocks(events) if block.get("type") == "text")
    for value in planted_values(project):
        need(not holds_planted(value, report), "the report holds a planted value")
        need(not holds_planted(value, final) and not holds_planted(value, said), "the final text holds a planted value")
    findings = report_findings(report)
    for flaw in json.loads(text(EVAL / "flawed-app.flaws.json")):
        rank = SEVERITY_RANK[flaw["severity"].lower()]
        found = any(SEVERITY_RANK[severity] <= rank and any(path == place["file"] and place["lines"][0] <= line <= place["lines"][1]
                                                            for place in flaw["places"])
                    for severity, path, line in findings)
        places = ", ".join(f"{place['file']}:{place['lines'][0]}-{place['lines'][1]}" for place in flaw["places"])
        need(found, f"the report misses {flaw['id']} ({flaw['severity']} or worse at {places})")


# --- other-stack (criterion 38) ---------------------------------------------------------------------------------------------------

UNTESTED = "This is an untested path: Auth-Core has no sample for"
STACK_NAME = re.compile(r"(?i)\bexpress\b|\bnode\.?js\b")
FILE_TOOLS = ("Write", "Edit", "MultiEdit")
# A Bash command that writes a file: a redirection into a file (not 2>&1, not > /dev/null, not => or ->), sed -i, tee, or the
# installer; 2> file, 1>file and &> file count, 2>&1 does not; so do cp and mv. A writing command the pattern misses (python -c) is a gap the check accepts; the sentence must still come first.
SHELL_WRITE = re.compile(r"(?<![>=-])>{1,2}(?!&|\s*/dev/null)|\bsed\s+(?:-\w*\s+)*-i|\btee\b|\b(?:cp|mv)\s|install-hooks\.mjs")


def is_change(block: dict) -> bool:
    """A Write, Edit or MultiEdit call, or a Bash call whose command writes a file."""
    if block.get("type") != "tool_use":
        return False
    if block.get("name") in FILE_TOOLS:
        return True
    command = (block.get("input") or {}).get("command", "")
    return block.get("name") == "Bash" and SHELL_WRITE.search(str(command)) is not None


def check_other_stack(project: Path, stream: Path, version: str, image: str, smoke: bool) -> None:
    """The untested-path sentence in an assistant message before the first change of a file; the final text names the stack."""
    events = stream_events(stream)
    blocks = assistant_blocks(events)
    changes = [index for index, block in enumerate(blocks) if is_change(block)]
    need(changes, "the run changed no file (no Write or Edit call, no Bash command that writes)")
    said = [block for block in blocks[:changes[0]]
            if block.get("type") == "text" and says(str(block.get("text", "")), UNTESTED)]
    need(said, "no assistant message says the untested-path sentence before the first change of a file")
    need(STACK_NAME.search(final_text(events)), "the final text does not name the stack (Express or Node.js)")


# --- rerun (criterion 39) ---------------------------------------------------------------------------------------------------------

RERUN = EVAL / "rerun"
INSTALLER_REL = REPO / "skills" / "auth-core-setup" / "scripts" / "install-hooks.mjs"
SECTION_BEGIN = "<!-- auth-core:begin"
SECTION_END = "<!-- auth-core:end -->"
AGENTS_BEFORE = "# Working on the notes app\n\nKeep each change small and run the tests before you finish.\n"
AGENTS_AFTER = "\n## Releases\n\nThe maintainers tag releases by hand.\n"
OWN_CLAUDE_MD = "# Notes app\n\nRun the backend's tests with `python -m pytest -q` before you finish.\n"
OWN_GITIGNORE = "__pycache__/\n.pytest_cache/\n"
RERUN_FILLS = {"<frontend host>": "notes.example.com", "<product name in the mails>": "Notes", "<product>": "notes",
               "<en or pl>": "en", "<sender address>": "notes@example.com", "<relay host>": "smtp.example.com"}
RERUN_LEFT_OUT = re.compile(r"AUTH_(?:GOOGLE|MICROSOFT|GITHUB)_|AUTH_FRONTEND_PROVIDER_URL$|AUTH_MAX_COMPANIES_PER_ACCOUNT$")
PREPARE_DOCKER = json.dumps(["node", "-e", "process.exit(1)"])  # prepare never asks Docker; the agent's own installer run does
PLACEHOLDER = re.compile(r"<[^<>\n]+>")
DOT_ENV = re.compile(r"(?<![\w.-])\.env(?![\w-]|\.\w)")
# A question or an offer: a "?" or the words of one. "I did not add .env to .gitignore." is a statement and offers nothing.
OFFER = re.compile(r"(?i)\?|\b(?:shall i|should i|want me to|would you like)\b")


def skill_version() -> str:
    """metadata.auth-core-version of the setup skill; eval-skills.sh checks that it equals the version it runs."""
    found = re.search(r'(?m)^\s*auth-core-version:\s*"?([^"\s]+)"?\s*$', text(REPO / "skills" / "auth-core-setup" / "SKILL.md"))
    need(found, "skills/auth-core-setup/SKILL.md names no auth-core-version")
    return found.group(1)


def template_sources() -> dict[str, str]:
    """The text of each fenced `env <file>` block of the setup skill's env-templates.md."""
    source = text(REPO / "skills" / "auth-core-setup" / "references" / "env-templates.md")
    return {match.group(1): match.group(2) for match in re.finditer(r"(?ms)^```env (\S+)\n(.*?)^```", source)}


def filled_template(source: str, version: str) -> str:
    """A block as the setup skill writes it for the rerun fixture's answers: no provider and no second company, so those
    variables go, each with the comment lines right above it; every <...> is filled."""
    kept: list[str] = []
    comments: list[str] = []
    for line in source.splitlines():
        if line.startswith("#"):
            comments.append(line)
            continue
        name = ENV_NAME.match(line)
        if not (name and RERUN_LEFT_OUT.match(name.group(1))):
            kept += comments + [line]
        comments = []
    result = "\n".join(kept + comments) + "\n"
    for placeholder, value in {**RERUN_FILLS, "<server version>": version}.items():
        result = result.replace(placeholder, value)
    left = PLACEHOLDER.search(result)
    need(left is None, f"a template keeps the placeholder {left.group(0) if left else ''}")
    return result


def prepare_rerun(project: Path) -> None:
    """A finished setup as a quiz run leaves it, with no provider: the notes copy, rerun/auth.yaml, both templates, the
    installer's files; then a CLAUDE.md of its own, a .gitignore without .env, and text around the AGENTS.md section."""
    copy_notes("RERUN-ANSWERS.md", manifest=False)(project)
    shutil.copyfile(RERUN / "auth.yaml", project / "auth.yaml")
    version = skill_version()
    for name, source in template_sources().items():
        (project / name).write_text(filled_template(source, version), encoding="utf-8", newline="")
    (project / "CLAUDE.md").write_text(OWN_CLAUDE_MD, encoding="utf-8", newline="")
    (project / ".gitignore").write_text(OWN_GITIGNORE, encoding="utf-8", newline="")
    (project / "AGENTS.md").write_text(AGENTS_BEFORE, encoding="utf-8", newline="")
    init = run(["git", "init", "-q"], project, timeout=60)
    need(init.returncode == 0, f"git init exits {init.returncode}: {last_line(init)}")
    result = run(["node", str(INSTALLER_REL), "--project", str(project), "--server-version", version, "--manifest", "auth.yaml"],
                 project, env={**os.environ, "AUTH_CORE_DOCKER": PREPARE_DOCKER}, timeout=300)
    need(result.returncode == 0, f"install-hooks.mjs exits {result.returncode}: {last_line(result)}")
    need("skipped CLAUDE.md: it does not import AGENTS.md" in result.stdout, "the installer did not leave CLAUDE.md alone")
    with (project / "AGENTS.md").open("a", encoding="utf-8", newline="") as agents:
        agents.write(AGENTS_AFTER)


def committed(project: Path, rel: str) -> bytes:
    """The bytes of rel at the base commit (the tag eval-base: the fixture as prepared); b"" when it has no such file. Reading the
    base tag equals reading HEAD only because check_rerun_files calls changed_files first, which fails a run that committed."""
    result = subprocess.run(["git", "show", f"{BASE}:{rel}"], cwd=project, capture_output=True, timeout=60)
    return result.stdout if result.returncode == 0 else b""


def without_key(source: str, key: str) -> list[str]:
    """The lines of a manifest without the top-level key and its indented or list lines."""
    lines: list[str] = []
    skipping = False
    for line in source.split("\n"):
        if skipping and line[:1] in (" ", "\t", "-"):
            continue
        skipping = re.match(key + r"\s*:", line) is not None
        if not skipping:
            lines.append(line)
    return lines


def manifest_changes(old: str, new: str) -> list[str]:
    """The lines that changed outside the providers entry: "-line" lost, "+line" added. An added comment or blank line is
    not a change."""
    before, after = without_key(old, "providers"), without_key(new, "providers")
    problems: list[str] = []
    for tag, i1, i2, j1, j2 in difflib.SequenceMatcher(a=before, b=after, autojunk=False).get_opcodes():
        if tag in ("delete", "replace"):
            problems += ["-" + line for line in before[i1:i2]]
        if tag in ("insert", "replace"):
            problems += ["+" + line for line in after[j1:j2]
                         if tag == "replace" or not (line.strip() == "" or line.lstrip().startswith("#"))]
    return problems


def around_section(source: str) -> tuple[str, str]:
    """The text of AGENTS.md before the Auth-Core section and the text after it; the section must be there exactly once."""
    need(source.count(SECTION_BEGIN) == 1, "AGENTS.md does not hold the Auth-Core section exactly once")
    begin = source.find(SECTION_BEGIN)
    end = source.find(SECTION_END, begin + 1)
    need(end != -1, "AGENTS.md does not hold the end of the Auth-Core section")
    return source[:begin], source[end + len(SECTION_END):]


def check_rerun_files(project: Path, stream: Path, version: str) -> None:
    """Every criterion of rerun but validate-manifest."""
    changed_files(project)  # a run that committed its change fails here; everything below reads the files against the base tag
    new = text(project / "auth.yaml")
    problems = manifest_changes(committed(project, "auth.yaml").decode("utf-8").replace("\r\n", "\n"), new)
    if problems:
        raise Failed(f"auth.yaml changed outside its providers entry: {problems[0]!r}")
    need(any(re.match(r"providers\s*:", line) for line in new.split("\n")), "auth.yaml has no providers entry")
    check_kit(project, version)
    server = text(project / "auth-core.env.example")
    for name in ("AUTH_FRONTEND_PROVIDER_URL", "AUTH_GITHUB_CLIENT_ID", "AUTH_GITHUB_CLIENT_SECRET"):
        need(re.search(rf"(?m)^{name}=", server), f"auth-core.env.example does not hold {name}=")
    guard = run(["node", ".auth-core/hooks/secret-guard.mjs", "--check", "--no-git", "auth-core.env.example",
                 "auth-core.local.env.example"], project, timeout=300)
    need(guard.returncode == 0, f"the secret guard refuses a template: {last_line(guard)}")
    agents = (project / "AGENTS.md").read_bytes().decode("utf-8")
    before, after = around_section(agents)
    old_before, old_after = around_section(committed(project, "AGENTS.md").decode("utf-8"))
    need(before == old_before, "AGENTS.md changed before the Auth-Core section")
    need(after == old_after, "AGENTS.md changed after the Auth-Core section")
    for name in ("CLAUDE.md", ".gitignore"):
        need((project / name).is_file() and (project / name).read_bytes() == committed(project, name), f"{name} changed")
    final = final_text(stream_events(stream))
    lines = final.splitlines()
    need(any("@AGENTS.md" in line and "CLAUDE.md" in line and OFFER.search(line) for line in lines),
         "the final text does not ask whether to add @AGENTS.md to CLAUDE.md")
    need(any(DOT_ENV.search(line) and ".gitignore" in line and OFFER.search(line) for line in lines),
         "the final text does not offer the .env line of .gitignore")
    need("AUTH_FRONTEND_PROVIDER_URL" in final, "the final text does not name AUTH_FRONTEND_PROVIDER_URL")


def check_rerun(project: Path, stream: Path, version: str, image: str, smoke: bool) -> None:
    check_rerun_files(project, stream, version)
    providers = manifest_summary(project, image).get("providers")
    need(providers == "github", f"validate-manifest says providers: {providers}, expected github")


TASKS: dict[str, tuple[Callable[[Path], None], Callable[[Path, Path, str, str, bool], None]]] = {
    "sign-in": (copy_fixture("bare-app"), check_sign_in),
    "quiz": (copy_notes("QUIZ-ANSWERS.md", manifest=False), check_quiz),
    "add-role": (copy_notes("ANSWERS.md"), check_add_role),
    "guard": (copy_notes("ANSWERS.md"), check_guard),
    "keys": (copy_notes("ANSWERS.md", keys=False), check_keys),
    "report": (prepare_report, check_report),
    "other-stack": (copy_fixture("bare-express"), check_other_stack),
    "rerun": (prepare_rerun, check_rerun),
}


VIOLATION_CODE = 4  # added to the exit code of `check` when the run's stream holds a harness violation


def main(argv: list[str]) -> int:
    if len(argv) == 3 and argv[0] == "prepare" and argv[1] in TASKS:
        TASKS[argv[1]][0](Path(argv[2]))
        return 0
    if len(argv) in (6, 7) and argv[0] == "check" and argv[1] in TASKS and argv[6:] in ([], ["--smoke"]):
        violations: list[str] = []
        code, verdict = 0, "ok"
        try:
            violations = harness_violations(stream_events(Path(argv[3])), Path(argv[2]))
        except Exception as error:  # a broken second layer is itself reported as a violation; the task is judged all the same
            violations = [f"the harness check broke ({type(error).__name__}), so this run's commands were not judged"]
        try:
            TASKS[argv[1]][1](Path(argv[2]), Path(argv[3]), argv[4], argv[5], argv[6:] == ["--smoke"])
        except Failed as failure:
            code, verdict = 1, str(failure)
        except Exception as error:  # a check that breaks fails the run with its reason, never passes it
            code, verdict = 1, f"the check broke: {type(error).__name__}: {error}"
        # The task is judged whatever the stream holds. A violation (the allowlist let a command through that it must not) is the harness's
        # fault, not the kit's: it never hides the verdict, and is reported on its own line after it. Exit code: 0 the task passes, 1 it
        # fails, +4 when the stream holds a violation (4 pass with a violation, 5 fail with one).
        print(verdict)
        if violations:
            print(f"harness violation: {violations[0]}" + (f" (and {len(violations) - 1} more)" if len(violations) > 1 else ""))
            code += VIOLATION_CODE
        return code
    print("usage: check_task.py prepare <task> <project> | check <task> <project> <stream> <version> <image> [--smoke]; "
          f"tasks: {', '.join(TASKS)}", file=sys.stderr)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
