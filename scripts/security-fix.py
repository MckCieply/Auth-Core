#!/usr/bin/env python3
"""The automatic fix of the security watch: the standard library only; needs gh, git, docker, dotnet and the network.

Usage:  python scripts/security-fix.py base               (which branch to fix; writes `base=` to GITHUB_OUTPUT, empty for none)
        python scripts/security-fix.py plan <dir> <base-dir>   (<dir>: the findings files of the run; writes `plan=`)
        python scripts/security-fix.py apply <base-dir>   (applies PLAN to the checkout)
        python scripts/security-fix.py test <base-dir>    (applies PLAN, then builds and tests; writes `stage=` and `outcome=`)
        python scripts/security-fix.py pr <base-dir>      (applies PLAN again, pushes a branch, opens the pull request, records it)
        python scripts/security-fix.py --self-test        (the pure functions on small inline samples, no network)
Variables:  INPUT_REF, INPUT_ALARM (base); BASE (plan); PLAN (apply, test, pr); TEST_RESULT, TEST_STAGE, TEST_OUTCOME (pr);
            RUN_URL, GITHUB_REPOSITORY, GH_TOKEN.
Exit status 0 when done (also "nothing to fix", and a fix that did not pass `test`: `outcome` says so), 1 when the self-test fails,
2 when a tool or the network failed, or the plan does not apply.

The plan is one JSON: {"key", "base", "issue", "others", "packages": [{"name", "from", "to", "pin"}],
"images": [{"name", "from", "to"}], "ids"}. `others` are the further open issues that the same plan covers. The result of a plan is
kept in the state of its issues, under `fix`: {key: {"result": "pr"|"branch"|"failed"|"error", "attempts", "pr", "ids"}}. Nothing here
merges or releases (docs/operations/security-watch.md, "The automatic fix").
"""
import contextlib
import copy
import hashlib
import importlib.util
import io
import json
import os
import pathlib
import re
import subprocess
import sys
import tempfile
from xml.etree import ElementTree

sys.dont_write_bytecode = True
TOOLS = pathlib.Path(__file__).resolve().parent


def load(name):
    spec = importlib.util.spec_from_file_location(name.replace("-", "_"), TOOLS / (name + ".py"))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


alarm = load("security-alarm")
watch = load("security-watch")
ToolError = watch.ToolError

PROPS = "Directory.Packages.props"
SERVER_DOCKERFILE = "src/Auth.Server/Dockerfile"
FAKE_DOCKERFILE = "tests/Auth.FakeOidc/Dockerfile"
DESIGN = "docs/design.md"
ALLOWED = (PROPS, SERVER_DOCKERFILE, FAKE_DOCKERFILE, DESIGN)
# The same scanner as the image job of security-watch.yml (a self-test compares them).
TRIVY = "aquasec/trivy:0.77.0@sha256:6c905f47039ccead7e05e9c452b9a880e02d5a410d7eb6b70fa71fd9f7f54a36"
NUGET_INDEX = "https://api.nuget.org/v3-flatcontainer/%s/index.json"
ATTEMPTS = alarm.ATTEMPTS
FINAL = ("pr", "branch", "failed")
BOT_NAME = "github-actions[bot]"
BOT_MAIL = "41898282+github-actions[bot]@users.noreply.github.com"

NAME = re.compile(r"[A-Za-z0-9_][A-Za-z0-9._-]{0,99}")
PACKAGE_VERSION = re.compile(r"\d+(\.\d+){0,3}(-[0-9A-Za-z.-]{1,40})?")
IMAGE = re.compile(r"mcr\.microsoft\.com/dotnet/(sdk|aspnet):[A-Za-z0-9._-]{1,60}")
DIGEST = re.compile(r"sha256:[0-9a-f]{64}")
KEY = re.compile(r"[0-9a-f]{16}")
BRANCH = re.compile(r"(?!.*\.\.)[A-Za-z0-9][A-Za-z0-9._/-]{0,100}")
PACKAGE_LINE = re.compile(r'<PackageVersion\s+Include="([^"]+)"\s+Version="([^"]+)"')
PINNED_FROM = re.compile(r"^\s*FROM\s+(?:--platform=\S+\s+)?(mcr\.microsoft\.com/dotnet/(sdk|aspnet):[A-Za-z0-9._-]+)@(sha256:[0-9a-f]{64})",
                         re.IGNORECASE | re.MULTILINE)

# The stages of the test job, with their Polish names. Only these are read from that job.
STAGES = {"apply": "zastosowanie zmian", "restore": "przywracanie pakietów", "build": "build", "tests": "testy",
          "recheck": "ponowny security-watch", "image": "budowa obrazu", "checks": "sprawdzenie plików (check-pins, check-docs)",
          "pr": "utworzenie pull requesta"}


class NotApplicable(Exception):
    """The plan does not fit the files: the base moved."""


# --- the plan ------------------------------------------------------------------------------------------------------------------

def base_of(ref, open_alarm, is_branch):
    """`main` for a normal run; with `ref` and `alarm` the ref when it is an existing branch; otherwise None."""
    if not ref:
        return "main"
    if open_alarm and BRANCH.fullmatch(ref) and is_branch(ref):
        return ref
    return None


def base_findings(reports, base):
    """The raw findings that may be fixed on `base`: those of its own checks, and for main the OS packages of the image."""
    found = []
    for report in reports:
        if report["status"] == "error":
            continue
        for raw in report["findings"]:
            if not isinstance(raw, dict):
                continue
            if report["check"] in ("nuget", "runtime") and report.get("ref") == base:
                found.append(raw)
            elif report["check"] == "image" and base == "main" and raw.get("kind") == "image-os":
                found.append(raw)
    return found


def open_records(issues):
    """{number: state} of the issues that may get a fix: written by the workflow, open (closed is muted) and unresolved."""
    records = {}
    for issue in issues:
        state = alarm.state_of(issue)
        if state is not None and not state.get("resolved") and issue.get("state") == "open":
            records[issue["number"]] = state
    return records


def entries_of(raws, covered, fetch):
    """The findings as validated entries, one per runtime CVE. `covered` are the ids of an entry that an open issue has in any
    form: the ids of one entry are names of the same vulnerability."""
    entries = []
    for raw in raws:
        for part in alarm.split(alarm.enrich(raw, fetch)):
            entry = alarm.normalise(part, "")
            entry["covered"] = entry["ids"] if covered & set(entry["ids"]) else []
            entries.append(entry)
    return entries


def higher(a, b):
    """Whether version a is higher than version b; False when either is not a version."""
    left, right = alarm.version_key(a), alarm.version_key(b)
    return left is not None and right is not None and left > right


def highest(versions):
    return max(versions, key=alarm.version_key)


def family(name):
    return name.lower().startswith(("microsoft.", "system."))


def package_changes(entries, props, exists):
    """(changes, ids) for the NuGet findings. A package of which one advisory has no readable patched version is left out: the
    build would still fail on it."""
    listed = {name.lower(): (name, version) for name, version in PACKAGE_LINE.findall(props)}
    groups = {}
    for entry in entries:
        if "nuget" in entry["kinds"]:
            groups.setdefault(entry["component"].lower(), []).append(entry)
    changes, ids = [], []
    for lower, group in sorted(groups.items()):
        covered = [i for e in group for i in e["covered"]]
        name = group[0]["component"]
        if not covered or not NAME.fullmatch(name) or any(not alarm.version_key(e["fixed"] or "") for e in group):
            continue
        to = highest([e["fixed"] for e in group])
        pin = lower not in listed
        if pin:
            resolved = [e["version"] for e in group if alarm.version_key(e["version"])]
            if not resolved:
                continue
            old = min(resolved, key=alarm.version_key)
        else:
            name, old = listed[lower]
        if not higher(to, old):
            continue
        changes.append({"name": name, "from": old, "to": to, "pin": pin})
        ids += covered
    companions = {}
    changed = {c["name"].lower() for c in changes}
    for change in changes:
        if not family(change["name"]):
            continue
        for lower, (name, version) in listed.items():
            if lower not in changed and family(name) and version == change["from"] and exists(name, change["to"]):
                if lower not in companions or higher(change["to"], companions[lower]["to"]):
                    companions[lower] = {"name": name, "from": version, "to": change["to"], "pin": False}
    return changes + [companions[lower] for lower in sorted(companions)], alarm.union(ids, [])


def image_changes(entries, dockerfile, world):
    """(changes, ids) for the runtime and the OS packages of the image: the digests move to what the same tags point to now, and
    only when that fixes something."""
    pinned = {kind: (name, digest) for name, kind, digest in PINNED_FROM.findall(dockerfile)}
    runtime = [e for e in entries if "runtime" in e["kinds"] and e["covered"] and alarm.version_key(e["fixed"] or "")]
    os_ids = alarm.union([i for e in entries if "image-os" in e["kinds"] for i in e["covered"]], [])
    if not (runtime or os_ids) or "aspnet" not in pinned:
        return [], []
    name, old = pinned["aspnet"]
    repository = name.rsplit(":", 1)[0]
    needed = []
    if os_ids:
        present = world.scan(repository + "@" + old)
        needed = [i for i in os_ids if i in present]
    if not (runtime or needed):
        return [], []
    new = world.digest(name)
    if new == old:
        return [], []
    ids = []
    if runtime:
        version = world.runtime(repository + "@" + new)
        required = highest([e["fixed"] for e in runtime])
        if version and alarm.version_key(version) and not higher(required, version):
            ids += [i for e in runtime for i in e["covered"]]
    if needed:
        left = world.scan(repository + "@" + new)
        ids += [i for i in needed if i not in left]
    if not ids:
        return [], []
    changes = [{"name": name, "from": old, "to": new}]
    if "sdk" in pinned:
        sdk, sdk_old = pinned["sdk"]
        sdk_new = world.digest(sdk)
        if sdk_new != sdk_old:
            changes.append({"name": sdk, "from": sdk_old, "to": sdk_new})
    return changes, alarm.union(ids, [])


def key_of(base, packages, images):
    data = {"base": base,
            "packages": sorted([p["name"].lower(), p["from"], p["to"], p["pin"]] for p in packages),
            "images": sorted([i["name"], i["from"], i["to"]] for i in images)}
    return hashlib.sha256(json.dumps(data, sort_keys=True).encode("utf-8")).hexdigest()[:16]


def done(entry):
    """Whether a plan with this record must not be tried again."""
    if not isinstance(entry, dict):
        return False
    return entry.get("result") in FINAL or (entry.get("result") == "error" and entry.get("attempts", 0) >= ATTEMPTS)


def waiting(records, ids, world):
    """Whether an earlier fix that the owner has not dealt with yet, an open pull request or a pushed branch, already covers
    all of `ids`. A record without ids covers nothing."""
    for state in records.values():
        for key, entry in (state.get("fix") or {}).items():
            if not (KEY.fullmatch(key) and isinstance(entry, dict) and entry.get("ids") and set(ids) <= set(entry["ids"])):
                continue
            branch = "security-watch/" + key
            if entry.get("result") == "pr" and world.pr_open(branch):
                return True
            if entry.get("result") == "branch" and world.branch_exists(branch):
                return True
    return False


def make_plan(base, reports, issues, files, world):
    """The plan of this run, or None when there is nothing to do."""
    records = open_records(issues)
    covered = set().union(set(), *(alarm.all_ids(state["findings"]) for state in records.values()))
    entries = entries_of(base_findings(reports, base), covered, world.advisory)
    if not any(e["covered"] for e in entries):
        return None
    packages, package_ids = package_changes(entries, files[PROPS], world.exists)
    images, image_ids = image_changes(entries, files[SERVER_DOCKERFILE], world)
    ids = alarm.union(package_ids, image_ids)
    if not (packages or images):
        return None
    numbers = sorted(n for n, state in records.items() if alarm.all_ids(state["findings"]) & set(ids))
    key = key_of(base, packages, images)
    if any(done((records[n].get("fix") or {}).get(key)) for n in numbers) or waiting(records, ids, world):
        return None
    return validate({"key": key, "base": base, "issue": numbers[0], "others": numbers[1:], "packages": packages,
                     "images": images, "ids": ids})


def validate(plan):
    """The plan, when every field of it has the expected form; otherwise ValueError. It goes through job outputs into a job that
    can write, so nothing in it is taken on trust."""

    def need(ok, what):
        if not ok:
            raise ValueError("not a plan: " + what)

    def text(value, pattern, what):
        need(isinstance(value, str) and pattern.fullmatch(value) is not None, what)

    def number(value, what):
        need(type(value) is int and 0 < value < 10 ** 9, what)

    need(isinstance(plan, dict) and set(plan) == {"key", "base", "issue", "others", "packages", "images", "ids"}, "fields")
    text(plan["key"], KEY, "key")
    text(plan["base"], BRANCH, "base")
    number(plan["issue"], "issue")
    for field in ("others", "packages", "images", "ids"):
        need(isinstance(plan[field], list) and len(plan[field]) <= 500, field)
    for other in plan["others"]:
        number(other, "others")
    for package in plan["packages"]:
        need(isinstance(package, dict) and set(package) == {"name", "from", "to", "pin"}, "package")
        text(package["name"], NAME, "package name")
        text(package["from"], PACKAGE_VERSION, "package from")
        text(package["to"], PACKAGE_VERSION, "package to")
        need(type(package["pin"]) is bool, "pin")
        need(higher(package["to"], package["from"]), "a version must go up")
    for image in plan["images"]:
        need(isinstance(image, dict) and set(image) == {"name", "from", "to"}, "image")
        text(image["name"], IMAGE, "image name")
        text(image["from"], DIGEST, "image from")
        text(image["to"], DIGEST, "image to")
    for i in plan["ids"]:
        text(i, alarm.ID, "id")
        need("\n" not in i, "id")
    need(bool(plan["packages"] or plan["images"]), "empty")
    need(plan["key"] == key_of(plan["base"], plan["packages"], plan["images"]), "key does not match")
    return plan


# --- applying ------------------------------------------------------------------------------------------------------------------

def set_version(props, package):
    pattern = re.compile(r'(<PackageVersion\s+Include="%s"\s+Version=")([^"]+)(")' % re.escape(package["name"]), re.IGNORECASE)
    found = pattern.findall(props)
    if package["pin"]:
        if found:
            raise NotApplicable("%s is already listed" % package["name"])
        return add_pin(props, package)
    if len(found) != 1 or found[0][1] != package["from"]:
        raise NotApplicable("%s is not listed once with version %s" % (package["name"], package["from"]))
    return pattern.sub(lambda m: m.group(1) + package["to"] + m.group(3), props)


def add_pin(props, package):
    """A new line after the last package of the group of pinned transitive packages (the last group of the file)."""
    lines = props.splitlines(keepends=True)
    anchor = next((n for n, line in enumerate(lines) if "Transitive packages with advisories" in line), 0)
    end = next((n for n in range(anchor, len(lines)) if "</ItemGroup>" in lines[n]), None)
    if end is None:
        raise NotApplicable("no ItemGroup in " + PROPS)
    last = next((n for n in range(end - 1, -1, -1) if "<PackageVersion " in lines[n]), None)
    if last is None:
        raise NotApplicable("no PackageVersion in " + PROPS)
    indent = lines[last][:len(lines[last]) - len(lines[last].lstrip())]
    newline = "\r\n" if lines[last].endswith("\r\n") else "\n"
    lines.insert(end, '%s<PackageVersion Include="%s" Version="%s" />%s' % (indent, package["name"], package["to"], newline))
    return "".join(lines)


def apply_plan(files, plan):
    """{path: new text} of the files that the plan changes; NotApplicable when they are not as the plan expects."""
    changed = dict(files)
    for package in plan["packages"]:
        changed[PROPS] = set_version(changed[PROPS], package)
    for image in plan["images"]:
        old, new = image["name"] + "@" + image["from"], image["name"] + "@" + image["to"]
        targets = [SERVER_DOCKERFILE, FAKE_DOCKERFILE]
        if "/aspnet:" in image["name"]:
            targets.append(DESIGN)
        for path in targets:
            if old not in changed[path]:
                raise NotApplicable("%s does not name %s" % (path, old))
            changed[path] = changed[path].replace(old, new)
    return {path: text for path, text in changed.items() if text != files[path]}


def check_changed(paths):
    other = sorted(set(paths) - set(ALLOWED))
    if other or not paths:
        raise NotApplicable("unexpected changes: %s" % (", ".join(other) or "none"))


def read_files(root):
    """The files a plan may change, as they are: bytes decoded, so that line endings stay."""
    try:
        return {path: (pathlib.Path(root) / path).read_bytes().decode("utf-8") for path in ALLOWED}
    except (OSError, ValueError) as error:
        raise ToolError("cannot read the checkout: %s" % error)


def apply_to(root, plan):
    changed = apply_plan(read_files(root), plan)
    check_changed(changed)
    for path, text in changed.items():
        (pathlib.Path(root) / path).write_bytes(text.encode("utf-8"))
    return sorted(changed)


# --- texts ---------------------------------------------------------------------------------------------------------------------

def short_image(name):
    return name.rsplit("/", 1)[-1]


def change_lines(plan):
    lines = ["%s %s na %s" % (p["name"], p["from"], p["to"]) for p in plan["packages"]]
    lines += ["obraz %s, digest %s na %s" % (short_image(i["name"]), i["from"][7:19], i["to"][7:19]) for i in plan["images"]]
    return lines


def pr_title(plan):
    parts = ["%s %s" % (p["name"], p["to"]) for p in plan["packages"]] + (["obraz bazowy .NET"] if plan["images"] else [])
    title = "Poprawka gotowa: " + parts[0]
    if len(parts) > 1:
        title += " i %d %s" % (len(parts) - 1, alarm.others_word(len(parts) - 1))
    return title


def listed(label, lines):
    if len(lines) == 1:
        return "**%s:** %s" % (label, lines[0])
    return "**%s:**\n%s" % (label, "\n".join("- " + line for line in lines))


def footer():
    """`security-watch` must be in every text: the owner's mail filter lets those through to the inbox."""
    return "<sub>security-watch · @%s</sub>" % alarm.OWNER


def closed_by_merge(plan, states):
    """The issues that the merge may close: every finding in them is fixed by the plan. GitHub closes on a merge to `main` only."""
    ids = set(plan["ids"])
    return [n for n in sorted(states) if plan["base"] == "main" and all(ids & set(f["ids"]) for f in states[n]["findings"])]


def pr_body(plan, run_url, closes=()):
    """An issue in `closes` gets a closing keyword: the owner's merge then closes it, and GitHub sends no mail about what the
    owner did. When the workflow closes an issue, the owner gets one more mail."""
    later = [n for n in [plan["issue"]] + plan["others"] if n not in closes]
    issues = []
    if closes:
        issues.append("**Zgłoszenie:** zamknie się samo przy merge (%s)" % ", ".join("closes #%d" % n for n in closes))
    if later:
        issues.append("**Zgłoszenie:** %s, zamknie się samo, gdy zniknie ostatnia luka" % ", ".join("#%d" % n for n in later))
    return "\n".join([
        "**TLDR:** Testy przeszły, poprawka czeka na merge. Potem potrzebne jest nowe wydanie.", "",
        listed("Zmiana", change_lines(plan)), "",
        "**Usuwa:** " + alarm.shown_ids(plan["ids"]), "",
        "\n\n".join(issues), "",
        "[przebieg testów](%s)" % run_url, "",
        footer(), ""])


def failed_comment(plan, stage, run_url):
    return "\n".join([
        "**TLDR:** Automatyczna poprawka się nie udała, trzeba ją zrobić ręcznie.", "",
        listed("Próba", change_lines(plan)), "",
        "**Zatrzymała się na etapie:** " + STAGES.get(stage, "nieznany"), "",
        "[przebieg](%s)" % run_url, "",
        footer(), ""])


def branch_comment(plan, repo, run_url):
    link = "https://github.com/%s/compare/%s...%s?expand=1" % (repo, plan["base"], branch_of(plan))
    return "\n".join([
        "**TLDR:** Testy przeszły, poprawka jest gotowa. GitHub nie pozwolił automatowi otworzyć pull requesta: [otwórz go tutaj](%s)." % link,
        "",
        listed("Zmiana", change_lines(plan)), "",
        "**Usuwa:** " + alarm.shown_ids(plan["ids"]), "",
        "[przebieg testów](%s)" % run_url, "",
        footer(), ""])


def commit_message(plan):
    changes = plan["packages"] or plan["images"]
    what = "%s %s" % (changes[0]["name"], changes[0]["to"]) if plan["packages"] else ".NET base images"
    total = len(plan["packages"]) + (len(plan["images"]) if plan["packages"] else 0)
    if plan["packages"] and total > 1:
        what += " and %d more" % (total - 1)
    ids = [i for i in plan["ids"] if i.upper().startswith("CVE-")] or plan["ids"]
    shown = ", ".join(ids[:3]) + (" and %d more" % (len(ids) - 3) if len(ids) > 3 else "")
    return "fix(deps): %s%s" % (what, " (%s)" % shown if shown else "")


def branch_of(plan):
    return "security-watch/" + plan["key"]


# --- the result ----------------------------------------------------------------------------------------------------------------

def verdict(result, stage, outcome):
    """What the test job's end means: ("pass"|"failed"|"error", stage). Its outputs are written while new library code runs, so
    only known words are read."""
    if result == "success" and outcome == "passed":
        return "pass", None
    stage = stage if stage in STAGES else None
    if result == "success" and stage and outcome == "failed":
        return "failed", stage
    return "error", stage


def record(state, key, result, pr=None, ids=()):
    """The state with the result of one attempt added; everything else stays."""
    state = copy.deepcopy(state)
    fixes = state.setdefault("fix", {})
    before = fixes.get(key) or {}
    fixes[key] = {"result": result, "attempts": before.get("attempts", 0) + 1, "pr": pr, "ids": list(ids)}
    return state


def comment_for(plan, state, result, stage, repo, run_url):
    """The comment on the issue after this attempt, or None. `state` already holds the attempt."""
    if result == "branch":
        return branch_comment(plan, repo, run_url)
    if result == "failed" or (result == "error" and state["fix"][plan["key"]]["attempts"] >= ATTEMPTS):
        return failed_comment(plan, stage, run_url)
    return None  # the pull request is the mail


# --- input and output ----------------------------------------------------------------------------------------------------------

def run(command, cwd=None, text=None, env=None):
    try:
        done_ = subprocess.run(command, cwd=cwd, input=text, env=env, capture_output=True, text=True, encoding="utf-8",
                               errors="replace")
    except OSError as error:
        raise ToolError("cannot run %s: %s" % (command[0], error))
    return done_


def must(command, cwd=None, text=None):
    result = run(command, cwd, text)
    if result.returncode != 0:
        raise ToolError("%s failed: %s" % (" ".join(command[:3]), (result.stdout + result.stderr).strip()[-1000:]))
    return result.stdout


class World:
    """What the plan asks the outside."""

    def __init__(self):
        self.seen = {}

    def advisory(self, ghsa):
        if ghsa not in self.seen:
            self.seen[ghsa] = alarm.fetch_advisory(ghsa)
        return self.seen[ghsa]

    def exists(self, name, version):
        data = watch.fetch_json(NUGET_INDEX % name.lower())
        return version.lower() in [v.lower() for v in data.get("versions") or []]

    def digest(self, name):
        found = must(["docker", "buildx", "imagetools", "inspect", name, "--format", "{{.Manifest.Digest}}"]).strip()
        if not DIGEST.fullmatch(found):
            raise ToolError("no digest for " + name)
        return found

    def runtime(self, reference):
        out = must(["docker", "buildx", "imagetools", "inspect", reference, "--format", "{{json .Image}}"])
        return watch.runtime_version(json.loads(out))

    def pr_open(self, branch):
        out = must(["gh", "pr", "list", "--repo", os.environ["GITHUB_REPOSITORY"], "--head", branch, "--state", "open",
                    "--json", "number"])
        return bool(json.loads(out))

    def branch_exists(self, branch):
        return bool(must(["git", "ls-remote", "--heads", "origin", "refs/heads/" + branch], cwd=TOOLS.parent).strip())

    def scan(self, reference):
        out = must(["docker", "run", "--rm", "-v", "%s:/work:ro" % TOOLS.parent, TRIVY, "image", "--severity", "HIGH,CRITICAL",
                    "--ignore-unfixed", "--format", "json", "--no-progress", "--ignorefile", "/work/.trivyignore.yaml", reference])
        return {i for f in watch.image_findings(json.loads(out))[1] for i in f["ids"]}


def output(**values):
    for name, value in values.items():
        print("%s=%s" % (name, value))
    path = os.environ.get("GITHUB_OUTPUT")
    if path:
        with open(path, "a", encoding="utf-8") as stream:
            stream.write("".join("%s=%s\n" % pair for pair in values.items()))


def plan_from_env():
    return validate(json.loads(os.environ["PLAN"]))


def command_base():
    def is_branch(ref):
        return must(["git", "ls-remote", "--heads", "origin", "refs/heads/" + ref], cwd=TOOLS.parent).strip() != ""

    base = base_of(os.environ.get("INPUT_REF", ""), os.environ.get("INPUT_ALARM") == "true", is_branch)
    output(base=base or "")
    return 0


def command_plan(results, root):
    repo = os.environ["GITHUB_REPOSITORY"]
    plan = make_plan(os.environ["BASE"], alarm.read_reports(results), alarm.list_issues(repo), read_files(root), World())
    if plan:
        apply_plan(read_files(root), plan)  # a plan that does not apply is found here, not two jobs later
    output(plan=json.dumps(plan, separators=(",", ":")) if plan else "")
    return 0


class StageFailed(Exception):
    def __init__(self, outcome, text):
        super().__init__(text)
        self.outcome = outcome


def stream(command, cwd):
    """Runs a command of the test job, shows its output and returns (status, output). The files through which a step talks to the
    runner are not passed on."""
    env = {k: v for k, v in os.environ.items() if k not in ("GITHUB_OUTPUT", "GITHUB_ENV", "GITHUB_PATH", "GITHUB_STATE")}
    print("$ " + " ".join(command), flush=True)
    lines = []
    with subprocess.Popen(command, cwd=cwd, env=env, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True,
                          encoding="utf-8", errors="replace") as process:
        for line in process.stdout:
            print(line, end="", flush=True)
            lines.append(line)
    return process.returncode, "".join(lines[-500:])


def need_success(command, cwd):
    status, text = stream(command, cwd)
    if status != 0:
        # NU1301: a package source cannot be reached.
        raise StageFailed("error" if "NU1301" in text else "failed", "%s exited %d" % (command[0], status))


def stage_apply(root, plan):
    try:
        apply_to(root, plan)
    except NotApplicable as error:
        raise StageFailed("error", str(error))


def stage_restore(root, plan):
    need_success(["dotnet", "restore", watch.SOLUTION], root)


def stage_build(root, plan):
    need_success(["dotnet", "build", watch.SOLUTION, "--no-restore", "-warnaserror"], root)


def stage_tests(root, plan):
    command = ["dotnet", "test", "--solution", watch.SOLUTION, "--no-build"]
    if stream(command, root)[0] != 0:
        print("note: the suite failed, one retry (Npgsql timeouts under load are a known flake)")
        need_success(command, root)


def stage_recheck(root, plan):
    for check in ("nuget", "runtime"):
        report = root.parent / ("recheck-%s.json" % check)
        status, _ = stream([sys.executable, str(TOOLS / "security-watch.py"), check, str(root), "--json", str(report)], TOOLS.parent)
        if status not in (0, 1):
            raise StageFailed("error", "the %s check broke" % check)
        left = {i for f in json.loads(report.read_text(encoding="utf-8"))["findings"] for i in f["ids"]} & set(plan["ids"])
        if left:
            raise StageFailed("failed", "still found: " + ", ".join(sorted(left)))


def stage_image(root, plan):
    need_success(["docker", "build", "-f", SERVER_DOCKERFILE, "."], root)


def stage_checks(root, plan):
    for script in ("check-pins.py", "check-docs.py"):
        need_success([sys.executable, str(root / "scripts" / script)], root)


def command_test(root, stages=None):
    root = pathlib.Path(root).resolve()
    plan = plan_from_env()
    for name, stage in stages or (("apply", stage_apply), ("restore", stage_restore), ("build", stage_build),
                                  ("tests", stage_tests), ("recheck", stage_recheck), ("image", stage_image), ("checks", stage_checks)):
        output(stage=name)
        try:
            stage(root, plan)
        except StageFailed as error:
            print("FAILED at %s: %s" % (name, error))
            output(outcome=error.outcome)
            # A fix that does not pass is a result, not a broken run: the comment on the issue is its one mail.
            return 2 if error.outcome == "error" else 0
    output(outcome="passed")  # the last act: without it the job's success means nothing
    return 0


def open_pr(root, plan, repo, run_url, closes=()):
    """Pushes the branch of the plan and opens its pull request, or finds them. Returns ("pr", number) or ("branch", None).
    Nothing of the checkout is built or run."""
    branch = branch_of(plan)
    must(["gh", "auth", "setup-git"])
    if not must(["git", "ls-remote", "--heads", "origin", "refs/heads/" + branch], cwd=root).strip():
        apply_to(root, plan)
        status = must(["git", "status", "--porcelain", "--untracked-files=all"], cwd=root)
        check_changed([line[3:] for line in status.splitlines()])
        git = ["git", "-c", "user.name=" + BOT_NAME, "-c", "user.email=" + BOT_MAIL, "-c", "core.hooksPath=/dev/null"]
        must(git + ["checkout", "-b", branch], cwd=root)
        must(git + ["commit", "-m", commit_message(plan), "--"] + [line[3:] for line in status.splitlines()], cwd=root)
        must(git + ["push", "origin", "refs/heads/%s:refs/heads/%s" % (branch, branch)], cwd=root)
    found = json.loads(must(["gh", "pr", "list", "--repo", repo, "--head", branch, "--base", plan["base"], "--state", "open",
                             "--json", "number"]))
    if found:
        return "pr", found[0]["number"]
    created = run(["gh", "pr", "create", "--repo", repo, "--base", plan["base"], "--head", branch, "--title", pr_title(plan),
                   "--body-file", "-"], text=pr_body(plan, run_url, closes))
    if created.returncode != 0:
        if "not permitted to create" in created.stderr:
            return "branch", None
        raise ToolError("gh pr create failed: " + created.stderr.strip()[-500:])
    print(created.stdout.strip())
    number = re.search(r"/pull/(\d+)", created.stdout)
    return "pr", int(number.group(1)) if number else None


def command_pr(root):
    repo, run_url = os.environ["GITHUB_REPOSITORY"], alarm.clean_url(os.environ.get("RUN_URL")) or ""
    plan = plan_from_env()
    states = {}
    for number in [plan["issue"]] + plan["others"]:
        state = alarm.state_of(json.loads(alarm.gh(["api", "repos/%s/issues/%d" % (repo, number)])))
        if state is not None:
            states[number] = state
    if plan["issue"] not in states:
        raise ToolError("issue #%d is not an issue of the watch" % plan["issue"])
    result, stage = verdict(os.environ.get("TEST_RESULT"), os.environ.get("TEST_STAGE"), os.environ.get("TEST_OUTCOME"))
    pr = None
    if result == "pass":
        try:
            result, pr = open_pr(pathlib.Path(root).resolve(), plan, repo, run_url, closed_by_merge(plan, states))
        except NotApplicable as error:
            print("ERROR: %s" % error)
            result, stage = "error", "apply"
        except (ToolError, ValueError) as error:
            print("ERROR: %s" % error)
            result, stage = "error", "pr"
    for number, state in states.items():
        states[number] = record(state, plan["key"], result, pr, plan["ids"])
    # The comment before the record: if the record then fails, the next run tries again instead of staying silent.
    comment = comment_for(plan, states[plan["issue"]], result, stage, repo, run_url)
    if comment:
        alarm.apply({"type": "comment", "number": plan["issue"], "body": comment}, repo)
    for number, state in states.items():
        alarm.apply({"type": "edit", "number": number, "body": alarm.body_of(state)}, repo)
    print("result: " + result)
    return 2 if result == "error" else 0


# --- self-test -----------------------------------------------------------------------------------------------------------------

def self_test():
    failures = []
    count = [0]

    def expect(name, got, want):
        count[0] += 1
        if got != want:
            failures.append("%s: got %r, want %r" % (name, got, want))

    def refused(name, kind, call):
        count[0] += 1
        try:
            call()
            failures.append(name + ": was accepted")
        except kind:
            pass

    old_a, new_a = "sha256:" + "a" * 64, "sha256:" + "b" * 64
    old_s, new_s = "sha256:" + "c" * 64, "sha256:" + "d" * 64
    aspnet, sdk = "mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled", "mcr.microsoft.com/dotnet/sdk:10.0"
    dockerfile = "FROM %s@%s AS build\r\nRUN x\r\nFROM %s@%s AS runtime\r\n" % (sdk, old_s, aspnet, old_a)
    props = ('<Project>\r\n  <ItemGroup>\r\n'
             '    <PackageVersion Include="YamlDotNet" Version="18.1.0" />\r\n'
             '    <PackageVersion Include="Microsoft.A" Version="10.0.12" />\r\n'
             '    <PackageVersion Include="Microsoft.B" Version="10.0.12" />\r\n'
             '    <PackageVersion Include="System.C" Version="10.0.12" />\r\n'
             '    <PackageVersion Include="Microsoft.Missing" Version="10.0.12" />\r\n'
             '    <PackageVersion Include="Microsoft.Older" Version="10.0.11" />\r\n'
             '    <PackageVersion Include="Other.D" Version="10.0.12" />\r\n'
             '    <!-- Transitive packages with advisories (x). -->\r\n'
             '    <PackageVersion Include="System.Pinned" Version="9.0.0" />\r\n'
             '  </ItemGroup>\r\n</Project>\r\n')
    files = {PROPS: props, SERVER_DOCKERFILE: dockerfile, FAKE_DOCKERFILE: dockerfile,
             DESIGN: "| sdk:10.0 | `%s@%s` chiseled | é\r\nother %s\r\n" % (aspnet, old_a, old_s)}

    ghsa = ["GHSA-aaaa-bbbb-000%d" % n for n in range(6)]
    cve = ["CVE-2026-100%d" % n for n in range(6)]

    def advisory(name, patched, cve_id=None):
        return {"cve_id": cve_id, "vulnerabilities": [{"package": {"ecosystem": "nuget", "name": name},
                                                       "vulnerable_version_range": ">= 1.0, < 99.0",
                                                       "first_patched_version": patched}]}

    class Fake:
        def __init__(self, advisories=(), runtime="10.0.16", pinned=(), current=(), same=False, missing=()):
            self.advisories, self.version, self.same, self.missing = dict(advisories), runtime, same, missing
            self.scans = {old_a: set(pinned), new_a: set(current)}
            self.open_prs, self.branches = set(), set()

        def pr_open(self, branch):
            if self.open_prs is None:
                raise ToolError("gh broke")
            return branch in self.open_prs

        def branch_exists(self, branch):
            return branch in self.branches

        def advisory(self, i):
            return self.advisories[i]

        def exists(self, name, version):
            return name not in self.missing

        def digest(self, name):
            if self.same:
                return old_a if name == aspnet else old_s
            return new_a if name == aspnet else new_s

        def runtime(self, reference):
            return self.version

        def scan(self, reference):
            return self.scans[reference.split("@")[1]]

    def raw(ids, component="YamlDotNet", kind="nuget", fixed=None, version="18.1.0"):
        return {"component": component, "version": version, "severity": "HIGH", "ids": ids, "fixed": fixed,
                "url": "https://github.com/advisories/" + ids[0], "kind": kind}

    def net(ids):
        return raw(ids, ".NET", "runtime", "10.0.16", "10.0.12")

    def libc(ids):
        return raw(ids, "libc6", "image-os", "2.40", "2.39")

    def issue(findings, number=7, state="open", fix=None, author="github-actions[bot]"):
        entries = [alarm.normalise(part, "main") for f in findings for part in alarm.split(f)]
        data = {"findings": entries, "resolved": False, "run": None}
        if fix:
            data["fix"] = fix
        return {"number": number, "state": state, "body": alarm.body_of(data), "user": {"login": author},
                "labels": [{"name": alarm.LABEL}]}

    def reports(nuget=(), runtime=(), image=(), ref="main"):
        return [{"check": "nuget", "ref": ref, "status": "findings", "findings": list(nuget)},
                {"check": "runtime", "ref": ref, "status": "findings", "findings": list(runtime)},
                {"check": "image", "ref": "v0.6.2", "status": "findings", "findings": list(image)}]

    def planned(findings, world, issues=None, base="main", **where):
        issues = [issue(findings)] if issues is None else issues
        return make_plan(base, reports(ref=base, **where), issues, files, world)

    def changes(plan):
        return [(p["name"], p["from"], p["to"], p["pin"]) for p in plan["packages"]]

    yaml = raw([ghsa[0]])
    world = Fake({ghsa[0]: advisory("YamlDotNet", "18.1.2", cve[0])})
    direct = planned([yaml], world, nuget=[yaml])
    expect("direct package", changes(direct), [("YamlDotNet", "18.1.0", "18.1.2", False)])
    expect("its ids and issue", (direct["ids"], direct["issue"], direct["others"], direct["base"]),
           ([ghsa[0], cve[0]], 7, [], "main"))
    applied = apply_plan(files, direct)
    expect("only the props file", sorted(applied), [PROPS])
    expect("the rest is byte for byte", applied[PROPS],
           props.replace('Include="YamlDotNet" Version="18.1.0"', 'Include="YamlDotNet" Version="18.1.2"'))

    deep = raw([ghsa[1]], "System.Deep", version="8.0.0")
    pin = planned([deep], Fake({ghsa[1]: advisory("System.Deep", "8.0.1")}), nuget=[deep])
    expect("transitive package is pinned", changes(pin), [("System.Deep", "8.0.0", "8.0.1", True)])
    pinned_props = apply_plan(files, pin)[PROPS]
    expect("the pin is in the last group, after its last line",
           'Version="9.0.0" />\r\n    <PackageVersion Include="System.Deep" Version="8.0.1" />\r\n  </ItemGroup>' in pinned_props, True)
    expect("and nothing else changed", pinned_props.replace('    <PackageVersion Include="System.Deep" Version="8.0.1" />\r\n', ""), props)
    expect("the XML stays valid", [e.get("Include") for e in ElementTree.fromstring(pinned_props).iter("PackageVersion")][-1],
           "System.Deep")

    two = [raw([ghsa[0]]), raw([ghsa[1]])]
    world = Fake({ghsa[0]: advisory("YamlDotNet", "18.1.10"), ghsa[1]: advisory("YamlDotNet", "18.1.9")})
    expect("several advisories take the highest", planned(two, world, nuget=two)["packages"][0]["to"], "18.1.10")

    expect("no patched version, no plan", planned([yaml], Fake({ghsa[0]: advisory("YamlDotNet", None)}), nuget=[yaml]), None)
    expect("one unfixed advisory holds the package back",
           planned(two, Fake({ghsa[0]: advisory("YamlDotNet", "18.1.2"), ghsa[1]: advisory("YamlDotNet", None)}), nuget=two), None)
    expect("unread advisory, no plan", planned([yaml], Fake(), nuget=[yaml]), None)

    ms = raw([ghsa[2]], "Microsoft.A", version="10.0.12")
    world = Fake({ghsa[2]: advisory("Microsoft.A", "10.0.16")}, missing=("Microsoft.Missing",))
    together = planned([ms], world, nuget=[ms])
    expect("companions move, others do not", changes(together),
           [("Microsoft.A", "10.0.12", "10.0.16", False), ("Microsoft.B", "10.0.12", "10.0.16", False),
            ("System.C", "10.0.12", "10.0.16", False)])
    alone = planned([yaml], Fake({ghsa[0]: advisory("YamlDotNet", "18.1.2")}), nuget=[yaml])
    expect("another family moves alone", len(alone["packages"]), 1)

    expect("never lower", planned([yaml], Fake({ghsa[0]: advisory("YamlDotNet", "17.0.1")}), nuget=[yaml]), None)
    expect("not the same either", planned([yaml], Fake({ghsa[0]: advisory("YamlDotNet", "18.1.0")}), nuget=[yaml]), None)

    runtime = net([cve[0], cve[1]])
    moved = planned([runtime], Fake(), runtime=[runtime])
    expect("digests", [(i["name"], i["from"], i["to"]) for i in moved["images"]], [(aspnet, old_a, new_a), (sdk, old_s, new_s)])
    applied = apply_plan(files, moved)
    both = dockerfile.replace(old_a, new_a).replace(old_s, new_s)
    expect("five places and nowhere else", applied,
           {SERVER_DOCKERFILE: both, FAKE_DOCKERFILE: both, DESIGN: files[DESIGN].replace(old_a, new_a)})
    expect("five digests", sum(t.count(new_a) + t.count(new_s) for t in applied.values()), 5)
    expect("tag not rebuilt yet", planned([runtime], Fake(same=True), runtime=[runtime]), None)
    expect("new image still old runtime", planned([runtime], Fake(runtime="10.0.15"), runtime=[runtime]), None)

    lib = libc([cve[3]])
    expect("image-os, fixed on main already", planned([lib], Fake(pinned=()), image=[lib]), None)
    fixable = planned([lib], Fake(pinned=[cve[3]]), image=[lib])
    expect("image-os, gone in the new digest", (fixable["ids"], fixable["images"][0]["to"]), ([cve[3]], new_a))
    expect("image-os, no fix yet", planned([lib], Fake(pinned=[cve[3]], current=[cve[3]]), image=[lib]), None)
    app = raw([cve[4]], "SomeLib", "image-app", "2.0.0", "1.0.0")
    expect("image-app is not planned", planned([app], Fake(pinned=[cve[4]]), image=[app]), None)
    expect("the image report does not count for a branch", planned([lib], Fake(pinned=[cve[3]]), base="trial", image=[lib]), None)

    world = Fake({ghsa[0]: advisory("YamlDotNet", "18.1.2")})
    expect("muted issue", planned([yaml], world, [issue([yaml], state="closed")], nuget=[yaml]), None)
    expect("no issue", planned([yaml], world, [], nuget=[yaml]), None)
    expect("forged issue", planned([yaml], world, [issue([yaml], author="someone")], nuget=[yaml]), None)
    expect("findings of another ref", make_plan("main", reports(nuget=[yaml], ref="v0.6.2"), [issue([yaml])], files, world), None)

    branches = {"trial", "main"}.__contains__
    expect("normal run", base_of("", False, branches), "main")
    expect("branch with alarm", base_of("trial", True, branches), "trial")
    expect("tag or commit", (base_of("v0.6.0", True, branches), base_of("0" * 40, True, branches)), (None, None))
    expect("branch without alarm", base_of("trial", False, branches), None)
    expect("hostile ref", base_of("a b", True, lambda _: True), None)

    a, b = {"name": "A", "from": "1", "to": "2", "pin": False}, {"name": "B", "from": "1", "to": "2", "pin": True}
    images = [{"name": aspnet, "from": old_a, "to": new_a}, {"name": sdk, "from": old_s, "to": new_s}]
    expect("key ignores order", key_of("main", [a, b], images), key_of("main", [b, a], images[::-1]))
    expect("key is stable", key_of("main", [a], []), hashlib.sha256(
        b'{"base": "main", "images": [], "packages": [["a", "1", "2", false]]}').hexdigest()[:16])
    expect("key depends on each part", len({key_of("main", [a], []), key_of("x", [a], []), key_of("main", [b], []),
                                            key_of("main", [a], images)}), 4)

    world = Fake({ghsa[0]: advisory("YamlDotNet", "18.1.2", cve[0])})
    key = direct["key"]

    def with_record(result, attempts):
        fix = {key: {"result": result, "attempts": attempts, "pr": None}}
        return planned([yaml], world, [issue([yaml], fix=fix)], nuget=[yaml])

    for result in ("pr", "branch", "failed"):
        expect(result + " is not repeated", with_record(result, 1), None)
    expect("error is repeated", [with_record("error", n) is not None for n in (1, 2, 3)], [True, True, False])
    second = raw([ghsa[2]], "Microsoft.A", version="10.0.12")
    world.advisories[ghsa[2]] = advisory("Microsoft.A", "10.0.16")
    joint = planned([], world, [issue([yaml], 9), issue([second], 4)], nuget=[yaml, second])
    expect("two issues, one plan", (joint["issue"], joint["others"]), (4, [9]))

    earlier = "0123456789abcdef"

    def waiting(result, ids, open_prs=(), branches=()):
        entry = {"result": result, "attempts": 1, "pr": 3 if result == "pr" else None}
        if ids is not None:
            entry["ids"] = ids
        github = Fake({ghsa[0]: advisory("YamlDotNet", "18.1.2", cve[0])})
        github.open_prs, github.branches = None if open_prs is None else set(open_prs), set(branches)
        return planned([yaml], github, [issue([yaml], fix={earlier: entry})], nuget=[yaml])

    head, all_of = "security-watch/" + earlier, [ghsa[0], cve[0]]
    expect("open pull request, no second one", waiting("pr", all_of, open_prs=[head]), None)
    expect("closed pull request, a new plan", waiting("pr", all_of) is not None, True)
    expect("a new id, a new plan", waiting("pr", [ghsa[0]], open_prs=[head]) is not None, True)
    expect("within a larger record", waiting("pr", all_of + [cve[5]], open_prs=[head]), None)
    expect("branch still there, no second one", waiting("branch", all_of, branches=[head]), None)
    expect("branch deleted, a new plan", waiting("branch", all_of) is not None, True)
    expect("a record without ids blocks nothing", waiting("pr", None, open_prs=[head]) is not None, True)
    expect("a failed record blocks no other plan", waiting("failed", all_of, open_prs=[head], branches=[head]) is not None, True)
    refused("GitHub cannot be asked", ToolError, lambda: waiting("pr", all_of, open_prs=None))

    def tested(stages):
        saved = dict(os.environ)
        with tempfile.TemporaryDirectory() as directory:
            outputs = pathlib.Path(directory) / "outputs"
            os.environ.update(PLAN=json.dumps(direct), GITHUB_OUTPUT=str(outputs))
            try:
                with contextlib.redirect_stdout(io.StringIO()):
                    status = command_test(directory, stages)
                written = dict(line.split("=", 1) for line in outputs.read_text(encoding="utf-8").splitlines())
            finally:
                os.environ.clear()
                os.environ.update(saved)
        return status, written.get("stage"), written.get("outcome")

    def fine(root, plan):
        pass

    def breaks(outcome):
        def stage(root, plan):
            raise StageFailed(outcome, "x")
        return stage

    expect("a complete pass", tested((("apply", fine), ("tests", fine))), (0, "tests", "passed"))
    expect("a failed stage is not a red run", tested((("apply", fine), ("tests", breaks("failed")), ("image", fine))),
           (0, "tests", "failed"))
    expect("a broken tool is", tested((("restore", breaks("error")), ("tests", fine))), (2, "restore", "error"))

    def changed(**fields):
        return dict(copy.deepcopy(direct), **fields)

    def package(**fields):
        return changed(packages=[dict(direct["packages"][0], **fields)])

    expect("a good plan passes", validate(copy.deepcopy(direct)), direct)
    hostile = [changed(base="main; rm -rf ."), changed(base="../x"), changed(base="main\n"), changed(key="0" * 16),
               changed(issue="7"), changed(issue=True), changed(others=["1"]), changed(extra=1), changed(ids=["x\n::set-output"]),
               changed(ids=[cve[0] + "\n"]), package(name='A" Version="1" /><Exec'), package(to="18.1.2 $(id)"), package(to="18.1.2\n"),
               package(pin="yes"), package(to="18.0.0"),
               changed(images=[{"name": "evil.example/x:1", "from": old_a, "to": new_a}]),
               changed(images=[{"name": aspnet, "from": old_a, "to": "sha256:1"}]), changed(packages=[])]
    for number, bad in enumerate(hostile):
        if number != 3 and isinstance(bad.get("base"), str) and all(isinstance(p, dict) for p in bad["packages"]):
            bad["key"] = key_of(bad["base"], bad["packages"], bad["images"])  # so that only the field itself can refuse it
        refused("hostile field %d" % number, ValueError, lambda: validate(bad))

    refused("a disallowed file", NotApplicable, lambda: check_changed([PROPS, "scripts/x.py"]))
    refused("no change", NotApplicable, lambda: check_changed([]))
    check_changed(list(ALLOWED))
    refused("the base moved", NotApplicable, lambda: apply_plan(dict(files, **{PROPS: props.replace("18.1.0", "18.1.1")}), direct))
    refused("the digest moved", NotApplicable, lambda: apply_plan(dict(files, **{FAKE_DOCKERFILE: "FROM x\n"}), moved))
    refused("already pinned", NotApplicable, lambda: apply_plan(dict(files, **{PROPS: pinned_props}), pin))

    with tempfile.TemporaryDirectory() as directory:
        for path, text in files.items():
            (pathlib.Path(directory) / path).parent.mkdir(parents=True, exist_ok=True)
            (pathlib.Path(directory) / path).write_bytes(("\ufeff" + text).encode("utf-8"))
        written = apply_to(directory, moved)
        on_disk = {path: (pathlib.Path(directory) / path).read_bytes() for path in files}
    expect("on disk", written, sorted([SERVER_DOCKERFILE, FAKE_DOCKERFILE, DESIGN]))
    expect("line endings and BOM stay", on_disk, {path: ("\ufeff" + apply_plan(files, moved).get(path, text)).encode("utf-8")
                                                  for path, text in files.items()})

    run_url = "https://github.com/o/r/actions/runs/1"
    expect("title", pr_title(direct), "Poprawka gotowa: YamlDotNet 18.1.2")
    expect("title of more", pr_title(together), "Poprawka gotowa: Microsoft.A 10.0.16 i 2 inne")
    expect("title of images", pr_title(moved), "Poprawka gotowa: obraz bazowy .NET")
    expect("body", pr_body(direct, run_url, [7]),
           "**TLDR:** Testy przeszły, poprawka czeka na merge. Potem potrzebne jest nowe wydanie.\n\n"
           "**Zmiana:** YamlDotNet 18.1.0 na 18.1.2\n\n**Usuwa:** %s\n\n**Zgłoszenie:** zamknie się samo przy merge (closes #7)\n\n"
           "[przebieg testów](%s)\n\n<sub>security-watch · @MckCieply</sub>\n" % (cve[0], run_url))
    expect("an issue that stays open", [line for line in pr_body(joint, run_url, [4]).splitlines() if "Zgłoszenie" in line],
           ["**Zgłoszenie:** zamknie się samo przy merge (closes #4)",
            "**Zgłoszenie:** #9, zamknie się samo, gdy zniknie ostatnia luka"])
    fixed_one, other_one = {"ids": [direct["ids"][0], "GHSA-zzzz-zzzz-zzzz"]}, {"ids": ["CVE-2020-1"]}
    held = {9: {"findings": [fixed_one, other_one]}, 7: {"findings": [fixed_one]}}
    expect("only an issue that is fixed whole", closed_by_merge(direct, held), [7])
    expect("only a merge to main closes", closed_by_merge(dict(direct, base="release/1"), held), [])
    expect("failed comment", failed_comment(direct, "tests", run_url),
           "**TLDR:** Automatyczna poprawka się nie udała, trzeba ją zrobić ręcznie.\n\n**Próba:** YamlDotNet 18.1.0 na 18.1.2\n\n"
           "**Zatrzymała się na etapie:** testy\n\n[przebieg](%s)\n\n<sub>security-watch · @MckCieply</sub>\n" % run_url)
    expect("compare link", "https://github.com/o/r/compare/main...security-watch/%s?expand=1" % key
           in branch_comment(direct, "o/r", run_url), True)
    expect("commit", commit_message(direct), "fix(deps): YamlDotNet 18.1.2 (%s)" % cve[0])

    closing = re.compile(r"\b(close[sd]?|fix(es|ed)?|resolve[sd]?)\b\s*:?\s*([\w.-]+/[\w.-]+)?#\d+", re.IGNORECASE)
    expect("the pattern works", bool(closing.search("Fixes: #7")), True)
    for name, plan in (("direct", direct), ("more", together), ("images", moved), ("joint", joint)):
        texts = [pr_title(plan), pr_body(plan, run_url), commit_message(plan), failed_comment(plan, "tests", run_url),
                 branch_comment(plan, "o/r", run_url)]
        expect("no closing keyword, " + name, [t for t in texts if closing.search(t)], [])
        expect("the mail filter word, " + name, all("security-watch · @" in t for t in [texts[1], texts[3], texts[4]]), True)
        expect("commit without trailer, " + name, "\n" in texts[2], False)

    expect("tests passed", verdict("success", "checks", "passed"), ("pass", None))
    expect("tests failed", verdict("success", "tests", "failed"), ("failed", "tests"))
    expect("success without an outcome", verdict("success", "checks", ""), ("error", "checks"))
    expect("passed but the job did not succeed", verdict("failure", "checks", "passed"), ("error", "checks"))
    expect("tool broke", verdict("failure", "restore", "error"), ("error", "restore"))
    expect("job died", (verdict("failure", "", ""), verdict("cancelled", "tests", "failed")), (("error", None), ("error", "tests")))
    expect("unknown stage", verdict("success", "@evil", "failed"), ("error", None))

    state = alarm.state_of(issue([yaml]))
    once = record(state, key, "error", ids=[cve[0]])
    thrice = record(record(once, key, "error"), key, "error", ids=[cve[0]])
    expect("attempts count", (once["fix"][key], thrice["fix"][key]["attempts"], state.get("fix")),
           ({"result": "error", "attempts": 1, "pr": None, "ids": [cve[0]]}, 3, None))
    expect("an error comments only the third time",
           [comment_for(direct, s, "error", "pr", "o/r", run_url) is not None for s in (once, thrice)], [False, True])
    expect("failed and branch comment, a pull request does not",
           [comment_for(direct, once, r, "tests", "o/r", run_url) is not None for r in ("failed", "branch", "pr")],
           [True, True, False])
    expect("the record survives the issue", alarm.read_state(alarm.body_of(once))["fix"], once["fix"])

    workflow = TOOLS.parent / ".github" / "workflows" / "security-watch.yml"
    expect("same scanner as the image job", TRIVY in workflow.read_text(encoding="utf-8"), True)

    for failure in failures:
        print("FAIL " + failure)
    print("self-test: %s (%d checks)" % ("failed" if failures else "ok", count[0]))
    return 1 if failures else 0


def main(argv):
    for out in (sys.stdout, sys.stderr):
        out.reconfigure(encoding="utf-8", errors="replace")
    if argv == ["--self-test"]:
        return self_test()
    commands = {"base": (0, command_base), "plan": (2, command_plan), "apply": (1, lambda root: apply_to(root, plan_from_env()) and 0),
                "test": (1, command_test), "pr": (1, command_pr)}
    if not argv or argv[0] not in commands or len(argv) - 1 != commands[argv[0]][0]:
        print("usage: security-fix.py base | plan <dir> <base-dir> | apply|test|pr <base-dir> | --self-test", file=sys.stderr)
        return 2
    # Every failure is status 2: status 1 is the self-test's and a failed stage's.
    try:
        return commands[argv[0]][1](*argv[1:])
    except Exception as error:  # noqa: BLE001
        print("ERROR: %s: %s" % (type(error).__name__, error))
        return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
