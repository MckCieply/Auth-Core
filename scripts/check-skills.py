#!/usr/bin/env python
"""Keeps the four Agent Skills of skills/ true to the repository (spec 0014, "scripts/check-skills.py").

Standard library only; rule 12 also runs node. No Docker, no network. Run from anywhere:

    python scripts/check-skills.py [--guard <path of secret-guard.mjs>]
    python scripts/check-skills.py --self-test

Exit 0 when every rule holds, 1 otherwise. One line per problem: <file>:<line>: <problem>.
It does not load scripts/check-docs.py (Decision 18).
"""

import hashlib
import json
import pathlib
import posixpath
import re
import shutil
import subprocess
import sys
import tempfile

SKILLS = ("auth-core-setup", "auth-core-integrate", "auth-core-permissions", "auth-core-security-report")
FIELDS = ("name", "description", "license", "compatibility", "metadata")
NAME_RULE = re.compile(r"^[a-z0-9]+(-[a-z0-9]+)*$")
VERSION_RULE = re.compile(r"^[0-9]+\.[0-9]+\.[0-9]+$")
EMOJI = re.compile("[" + chr(0x2600) + "-" + chr(0x27BF) + chr(0x2B00) + "-" + chr(0x2BFF) + chr(0x1F000) + "-" + chr(0x1FAFF) + "]")
MCP_LINE = ("MCP authorization (AI agents signing in to the product on a person's behalf) is not covered by this version of the "
            "skills; a later skill update covers it.")
EXAMPLES = ("invite-only.yaml", "company-self-service.yaml", "private-persons.yaml", "companies-private-and-providers.yaml",
            "several-companies-and-keys.yaml")
ANGULAR = (("auth/auth.service.ts", "auth/auth.service.ts"), ("auth/auth.interceptor.ts", "auth/auth.interceptor.ts"),
           ("auth/auth.guard.ts", "auth/auth.guard.ts"), ("account-api.ts", "account-api.ts"))
KIT_VARIABLES = {"AUTH_CORE_SMOKE_URL", "AUTH_CORE_SMOKE_KEY", "AUTH_CORE_DOCKER", "AUTH_CORE_CHECK_LIMIT_MS", "AUTH_CORE_HOOK_TRACE",
                 "AUTH_KEY_VERIFY_URL", "AUTH_JWKS_URL"}
VARIABLE_SOURCES = ("deploy/.env.prod.example", "deploy/docker-compose.prod.yml", "deploy/docker-compose.yml", ".env.example")
TEMPLATES = ("auth-core.local.env.example", "auth-core.env.example")
SETUP = "skills/auth-core-setup"
GUARD = SETUP + "/scripts/hooks/secret-guard.mjs"
FIXTURES = "tests/skills-hooks/fixtures"
README_TOOLS = (("claude", "Claude Code"), ("codex", "Codex"), ("copilot", "Copilot"), ("cursor", "Cursor"))
SOURCES = {
    "codex": ("https://learn.chatgpt.com/docs/hooks",),
    "copilot": ("https://docs.github.com/en/copilot/reference/hooks-configuration",
                "https://code.visualstudio.com/docs/copilot/customization/hooks"),
    "cursor": ("https://cursor.com/docs/hooks", "https://cursor.com/docs/reference/third-party-hooks"),
}
AGENT_PART = "### With a coding agent"
NOT_VERIFIED = "not verified yet"
TOOL_BULLET = re.compile(r"^- \*\*(Claude Code|Codex|Copilot|Cursor)\*\*")

LINK = re.compile(r"\[[^\]\n]*\]\(([^)\s]+)(?:\s+\"[^\"]*\")?\)")
GITHUB = re.compile(r"https://github\.com/MckCieply/Auth-Core/(blob|tree)/([^/\s)`\"'<>]+)/([^\s)`\"'<>#]*)")
DEV_PAGE = re.compile(r"https://mckcieply\.github\.io/Auth-Core/developers/([A-Za-z0-9_-]+)\.md")
ERROR_URL = re.compile(r"https://mckcieply\.github\.io/Auth-Core/developers/errors/[^\s)`\"'<>]*")
ENDPOINT = re.compile(r"(?<![A-Za-z0-9/._-])/auth(?:/[A-Za-z0-9_.{}*~-]+)*/?(?![A-Za-z0-9_-])")
METHOD_BEFORE = re.compile(r"\b(GET|POST|PUT|PATCH|DELETE)\s+$")
ENV_NAME = re.compile(r"(?<![A-Za-z0-9_])((?:AUTH|POSTGRES)_[A-Z0-9_]+)(\*)?")
SETTING_COLON = re.compile(r"(?<![A-Za-z0-9_])Auth(?::[A-Za-z][A-Za-z0-9]*)+")
SETTING_UNDERSCORE = re.compile(r"(?<![A-Za-z0-9_])Auth(?:__[A-Za-z][A-Za-z0-9]*)+(?:__[0-9]+)?")
DIGEST_REF = re.compile(r"[a-z0-9][a-z0-9./_-]*(?::[A-Za-z0-9._-]+)?@sha256:[0-9a-f]{64}")
PYTHON_TAG = re.compile(r"python-v[0-9]+\.[0-9]+\.[0-9]+")
FENCE = re.compile(r"^```([^\n]*)\n(.*?)^```[ \t\r]*$", re.M | re.S)
PLAIN_BAD_START = tuple("[]{}&*!|>'\"%@`#,?:-")
# Rule 6, the full path of a setting (P2-9): a "Auth:..." literal of a .cs file, or a SectionName and a property of its file.
SETTING_LITERAL = re.compile(r'"(Auth(?::[A-Za-z0-9]+)+)"')
SECTION_NAME = re.compile(r'\bconst\s+string\s+SectionName\s*=\s*"(Auth(?::[A-Za-z0-9]+)+)"')
PROPERTY = re.compile(r"\bpublic\s+[^;{}=()]*?\b([A-Z][A-Za-z0-9]*)\s*\{\s*get;")
# Rule 6, the admin commands and the manifest keys a skill names (P2-10).
ADMIN_ARGUMENTS = "src/Auth.Server/Admin/AdminArguments.cs"
# A one-word command counts only before " --" or a closing backtick, so prose such as "the first admin user)" is not read as one.
ADMIN_COMMAND = re.compile(r"(?<![A-Za-z0-9_-])admin ((?:[a-z]+-)+[a-z]+|[a-z]+(?= --|`))")
MANIFEST_PARSER = "src/Auth.Server/Tenancy/ManifestParser.cs"
DOCUMENT_CLASSES = {"ManifestDocument": "", "PrivateDocument": "private", "ApiKeysDocument": "api_keys"}
DOTTED_KEY = re.compile(r"`((private|api_keys)\.([a-z_]+))`")
YAML_KEY = re.compile(r"^( *)([A-Za-z_][A-Za-z0-9_-]*)[ \t]*:(?:[ \t\r]|$)", re.M)
MANIFEST_SIGN = re.compile(r"^(?:permissions|signup|default_roles)[ \t]*:", re.M)
# Rule 12: a template comment that says the development stack prints a value (P2-1).
PRINTS_CLAIM = re.compile(r"^#.*\bscripts/dev-stack\.sh prints\b")


class Tree:
    """The files of a repository (or a self-test sample): a root folder and the posix paths git knows."""

    def __init__(self, root, files):
        self.root = pathlib.Path(root)
        self.files = sorted(f for f in files if (self.root / f).is_file())
        self.known = set(self.files)

    def exists(self, rel):
        return rel in self.known

    def raw(self, rel):
        return (self.root / rel).read_bytes()

    def text(self, rel):
        with open(self.root / rel, encoding="utf-8", newline="") as handle:
            return handle.read()

    def under(self, prefix):
        return [f for f in self.files if f.startswith(prefix)]


def line_of(text, index):
    return text.count("\n", 0, index) + 1


def blank_code(text):
    """The text with fenced blocks and code spans replaced by spaces (newlines kept), so links in code are not read."""
    def blank(match):
        return re.sub(r"[^\n]", " ", match.group(0))
    text = re.sub(r"^```.*?^```[ \t\r]*$", blank, text, flags=re.M | re.S)
    return re.sub(r"`[^`\n]*`", blank, text)


def scalar(raw):
    """A one-line value as a YAML parser reads it, or an error: a double-quoted string or a safe plain value."""
    if raw.startswith('"'):
        match = re.fullmatch(r'"((?:[^"\\]|\\["\\])*)"', raw)
        if match is None:
            return None, 'a double-quoted value must close on its line, with only \\" and \\\\ inside'
        return re.sub(r'\\(["\\])', r"\1", match.group(1)), None
    if raw == "":
        return None, "has no value"
    if raw.startswith(PLAIN_BAD_START) or ": " in raw or " #" in raw or raw.endswith(":") or raw != raw.strip():
        return None, "a plain value a YAML parser reads otherwise; quote it"
    return raw, None


def read_frontmatter(text):
    """(fields, problems): fields maps a key to (value, line); metadata maps to ({key: (value, line)}, line)."""
    lines = text.split("\n")
    if not lines or lines[0] != "---":
        return {}, [(1, "the file must start with a --- line")]
    try:
        end = lines.index("---", 1)
    except ValueError:
        return {}, [(1, "the frontmatter has no closing --- line")]
    fields, problems, i, in_metadata = {}, [], 1, False
    while i < end:
        line, number = lines[i], i + 1
        if line.strip() == "":
            i += 1
            continue
        if line.lstrip().startswith("#"):
            problems.append((number, "a comment line in the frontmatter"))
            i += 1
            continue
        match = re.match(r"^( *)([A-Za-z0-9_-]+):(?: (.*))?$", line)
        if match is None:
            problems.append((number, "a frontmatter line the reader does not accept"))
            i += 1
            continue
        indent, key, raw = len(match.group(1)), match.group(2), (match.group(3) or "").rstrip()
        if indent == 0:
            in_metadata = False
            if key == "metadata" and raw != "":
                problems.append((number, "metadata must be a block of indented keys, not a value on the key"))
                i += 1
                continue
        elif not in_metadata:
            problems.append((number, f"{key} is indented outside metadata"))
            i += 1
            continue
        target = fields["metadata"][0] if indent > 0 else fields
        if indent == 0 and key == "metadata" and raw == "":
            fields["metadata"] = ({}, number)
            in_metadata = True
            i += 1
            continue
        if raw == ">-":
            parts = []
            i += 1
            while i < end and (lines[i].startswith(" " * (indent + 1)) or lines[i].strip() == ""):
                parts.append(lines[i].strip())
                i += 1
            value = " ".join(p for p in parts if p)
            if value == "":
                problems.append((number, f"{key}: the folded block is empty"))
        else:
            value, error = scalar(raw)
            if error is not None:
                problems.append((number, f"{key}: {error}"))
            i += 1
        if key in target:
            problems.append((number, f"{key} is given twice"))
        target[key] = (value, number)
    return fields, problems


def skill_version(tree):
    rel = f"{SETUP}/SKILL.md"
    if not tree.exists(rel):
        return None
    fields, _ = read_frontmatter(tree.text(rel))
    metadata = fields.get("metadata", ({}, 0))[0]
    return metadata.get("auth-core-version", (None, 0))[0]


def rule_1(tree, guard):
    out = []
    if not tree.exists("skills/LICENSE"):
        out.append("skills/LICENSE:1: missing")
    found = sorted({f.split("/")[1] for f in tree.under("skills/") if f.endswith("/SKILL.md") and f.count("/") == 2})
    for name in SKILLS:
        if name not in found:
            out.append(f"skills/{name}/SKILL.md:1: missing")
    for name in found:
        if name not in SKILLS:
            out.append(f"skills/{name}/SKILL.md:1: {name} is not one of the four skills")
    for rel in tree.files:
        if posixpath.basename(rel) != "SKILL.md":
            continue
        if rel == "SKILL.md":
            out.append("SKILL.md:1: no SKILL.md at the repository root (it would shadow the four)")
        elif not (rel.startswith("skills/") and rel.count("/") == 2):
            # A checkout with autocrlf may hold this file with CRLF; the frontmatter reader wants LF.
            fields, _ = read_frontmatter(tree.text(rel).replace("\r\n", "\n"))
            internal = fields.get("metadata", ({}, 0))[0].get("internal", (None, 0))[0]
            if internal != "true":
                out.append(f"{rel}:1: a SKILL.md outside skills/ needs metadata with internal: true")
    return out


def rule_2(tree, guard):
    out, versions = [], {}
    for name in SKILLS:
        rel = f"skills/{name}/SKILL.md"
        if not tree.exists(rel):
            continue
        fields, problems = read_frontmatter(tree.text(rel))
        out += [f"{rel}:{n}: {p}" for n, p in problems]
        for key, (_, n) in fields.items():
            if key not in FIELDS:
                out.append(f"{rel}:{n}: the field {key} is not allowed")
        for key in FIELDS:
            if key not in fields:
                out.append(f"{rel}:1: the field {key} is missing")
        value = lambda key: fields.get(key, (None, 1))
        got, n = value("name")
        if got is not None and (got != name or not NAME_RULE.match(got) or len(got) > 64):
            out.append(f"{rel}:{n}: name must equal the folder ({name}), 1-64 of a-z, 0-9 and single hyphens")
        got, n = value("description")
        if got is not None and not 1 <= len(got) <= 1024:
            out.append(f"{rel}:{n}: description must be 1-1024 characters")
        got, n = value("license")
        if got is not None and got != "MIT":
            out.append(f"{rel}:{n}: license must be MIT")
        got, n = value("compatibility")
        if got is not None and len(got) > 500:
            out.append(f"{rel}:{n}: compatibility must be at most 500 characters")
        metadata, n = fields.get("metadata", ({}, 1))
        for key, (_, m) in metadata.items():
            if key != "auth-core-version":
                out.append(f"{rel}:{m}: metadata.{key} is not allowed")
        version = metadata.get("auth-core-version", (None, n))[0]
        if version is None or not VERSION_RULE.match(version):
            out.append(f"{rel}:{n}: metadata.auth-core-version must be a version X.Y.Z")
        else:
            versions[rel] = version
    if len(set(versions.values())) > 1:
        out += [f"{rel}:1: metadata.auth-core-version {v} differs between the skills" for rel, v in versions.items()]
    return out


def agents_block(tree):
    rel = f"{SETUP}/references/agents-section.md"
    if not tree.exists(rel):
        return None
    match = re.search(r"^```markdown\n(.*?)\n^```", tree.text(rel).replace("\r\n", "\n"), re.M | re.S)
    return None if match is None else match.group(1)


def rule_3(tree, guard):
    out = []
    for name in SKILLS:
        rel = f"skills/{name}/SKILL.md"
        if tree.exists(rel) and len(tree.text(rel).splitlines()) >= 500:
            out.append(f"{rel}:500: a SKILL.md must stay under 500 lines")
    block = agents_block(tree)
    if block is None:
        out.append(f"{SETUP}/references/agents-section.md:1: missing, or it holds no ```markdown block")
    else:
        filled = block.replace("<manifest path>", "m" * 100).replace("<server_version>", "9" * 20)
        if len(filled.encode("utf-8")) >= 2048:
            out.append(f"{SETUP}/references/agents-section.md:1: the AGENTS.md section is {len(filled.encode('utf-8'))} bytes filled in; it must stay under 2 KiB")
    if not tree.exists("AGENTS.md"):
        out.append("AGENTS.md:1: missing")
    elif len(tree.raw("AGENTS.md")) >= 8192:
        out.append("AGENTS.md:1: the repository's AGENTS.md must stay under 8 KiB")
    return out


def developer_pages(tree):
    rel = "site/src/lib/developer-pages.mjs"
    return set(re.findall(r"slug:\s*['\"]developers/([a-z0-9-]+)['\"]", tree.text(rel))) if tree.exists(rel) else set()


def rule_4(tree, guard):
    out, version, pages = [], skill_version(tree), developer_pages(tree)
    for rel in tree.under("skills/"):
        if not rel.endswith(".md"):
            continue
        text = tree.text(rel)
        skill = "/".join(rel.split("/")[:2]) + "/"
        plain = blank_code(text)
        for match in LINK.finditer(plain):
            target = match.group(1)
            if re.match(r"^(https?:|mailto:|#)", target):
                continue
            resolved = posixpath.normpath(posixpath.join(posixpath.dirname(rel), target.split("#")[0]))
            if not resolved.startswith(skill) or not tree.exists(resolved):
                out.append(f"{rel}:{line_of(text, match.start())}: the link {target} leaves the skill's folder or names no file")
        for match in EMOJI.finditer(text):
            out.append(f"{rel}:{line_of(text, match.start())}: an emoji")
        for match in GITHUB.finditer(text):
            kind, ref, path = match.group(1), match.group(2), match.group(3).rstrip(".,;:")
            number = line_of(text, match.start())
            if version is None:
                out.append(f"{rel}:{number}: the ref {ref} cannot be checked: {SETUP}/SKILL.md has no readable metadata.auth-core-version")
            elif ref != "v" + version:
                out.append(f"{rel}:{number}: the ref {ref} must be v{version} (metadata.auth-core-version)")
            folder = path.rstrip("/")
            if not (tree.exists(path) or (kind == "tree" and any(f.startswith(folder + "/") for f in tree.files))):
                out.append(f"{rel}:{number}: {path} is not a path of this repository")
        for match in DEV_PAGE.finditer(text):
            if match.group(1) not in pages:
                out.append(f"{rel}:{line_of(text, match.start())}: {match.group(1)}.md is not a page of site/src/lib/developer-pages.mjs")
    return out


def operations(tree):
    rel = "docs/api/openapi.json"
    if not tree.exists(rel):
        return None
    paths = json.loads(tree.text(rel)).get("paths", {})
    methods = {"get", "post", "put", "patch", "delete"}
    return [(p.strip("/").split("/"), {m.upper() for m in ops if m in methods}) for p, ops in paths.items()]


def endpoint_matches(text_segments, doc_segments):
    def same(a, b):
        return (b.startswith("{") and b.endswith("}")) or a == b
    if text_segments and text_segments[-1] == "*":
        prefix = text_segments[:-1]
        return len(doc_segments) >= len(prefix) and all(same(a, b) for a, b in zip(prefix, doc_segments))
    return len(text_segments) == len(doc_segments) and all(same(a, b) for a, b in zip(text_segments, doc_segments))


def rule_5(tree, guard):
    out, ops = [], operations(tree)
    if ops is None:
        return ["docs/api/openapi.json:1: missing (spec 0022's snapshot)"]
    for rel in tree.under("skills/"):
        if not rel.endswith(".md"):
            continue
        text = tree.text(rel)
        for match in ENDPOINT.finditer(text):
            path = match.group(0).rstrip(".")
            path = path.rstrip("/") or path
            if path in ("/auth", "/auth/openapi/v1.json", "/auth/scalar") or path.startswith("/auth/scalar/"):
                continue
            before = METHOD_BEFORE.search(text[max(0, match.start() - 10):match.start()].replace("`", ""))
            segments = path.strip("/").split("/")
            hits = [methods for doc, methods in ops if endpoint_matches(segments, doc)]
            number = line_of(text, match.start())
            if not hits:
                out.append(f"{rel}:{number}: {path} is not an operation of docs/api/openapi.json")
            elif before is not None and not any(before.group(1) in methods for methods in hits):
                out.append(f"{rel}:{number}: {before.group(1)} {path}: that method is not the operation's")
    return out


def known_variables(tree):
    names = set(KIT_VARIABLES)
    sources = [rel for rel in VARIABLE_SOURCES if tree.exists(rel)]
    sources += [f for f in tree.files if re.fullmatch(r"samples/[^/]+/compose\.yml", f)]
    for rel in sources:
        names.update(m.group(1) for m in ENV_NAME.finditer(tree.text(rel)))
    return names


def error_codes(tree):
    rel = "docs/integration/errors.md"
    return set(re.findall(r"^### ([a-z0-9_]+)[ \t\r]*$", tree.text(rel), re.M)) if tree.exists(rel) else set()


def known_settings(tree):
    known = set()
    for rel in tree.under("src/"):
        if rel.endswith(".cs"):
            text = tree.text(rel)
            known.update(SETTING_LITERAL.findall(text))
            for section in SECTION_NAME.findall(text):
                known.update(f"{section}:{name}" for name in PROPERTY.findall(text))
    return known


def admin_commands(tree):
    return set(re.findall(r'\["([a-z][a-z-]*)"\]\s*=\s*\(', tree.text(ADMIN_ARGUMENTS))) if tree.exists(ADMIN_ARGUMENTS) else None


def snake(name):
    return re.sub(r"(?<!^)([A-Z])", r"_\1", name).lower()


def manifest_keys(tree):
    if not tree.exists(MANIFEST_PARSER):
        return None
    text, keys = tree.text(MANIFEST_PARSER), {}
    for name, block in DOCUMENT_CLASSES.items():
        start = text.find(f"class {name}")
        if start < 0:
            return None
        end = text.find("class ", start + 6)
        keys[block] = {snake(p) for p in PROPERTY.findall(text[start:end if end > 0 else len(text)])}
    return keys


def manifest_key_problems(rel, text, base, body, keys, always=False):
    # A file of examples/ is a manifest. Another YAML text counts as one when it has a top-level permissions, signup or
    # default_roles line; a compose file has none.
    if not always and not MANIFEST_SIGN.search(body):
        return []
    out, parent = [], None
    for match in YAML_KEY.finditer(body):
        indent, key = len(match.group(1)), match.group(2)
        number = line_of(text, base + match.start())
        if indent == 0:
            parent = key
            if key not in keys[""]:
                out.append(f"{rel}:{number}: {key} is not a key of the manifest ({MANIFEST_PARSER})")
        elif parent in ("private", "api_keys") and key not in keys[parent]:
            out.append(f"{rel}:{number}: {parent}.{key} is not a key of the manifest ({MANIFEST_PARSER})")
    return out


def rule_6(tree, guard):
    out, names, codes, settings = [], known_variables(tree), error_codes(tree), known_settings(tree)
    commands, keys = admin_commands(tree), manifest_keys(tree)
    if commands is None:
        out.append(f"{ADMIN_ARGUMENTS}:1: missing, or rule 6 cannot read the admin commands")
    if keys is None:
        out.append(f"{MANIFEST_PARSER}:1: missing, or rule 6 cannot read the manifest's keys")
    for rel in tree.under("skills/"):
        if not rel.endswith((".md", ".yaml", ".json")):
            continue
        text = tree.text(rel)
        for match in ENV_NAME.finditer(text):
            name, star = match.group(1), match.group(2)
            ok = any(n.startswith(name) for n in names) if star else name in names
            if not ok:
                out.append(f"{rel}:{line_of(text, match.start())}: {name}{star or ''} is not a variable of the repository's files")
        for pattern, separator in ((SETTING_COLON, ":"), (SETTING_UNDERSCORE, "__")):
            for match in pattern.finditer(text):
                parts = [p for p in match.group(0).split(separator) if p and not p.isdigit()]
                path = ":".join(parts)
                if len(parts) < 2 or not (path in settings or any(s.startswith(path + ":") for s in settings)):
                    out.append(f"{rel}:{line_of(text, match.start())}: {match.group(0)}: not a setting of the .cs files under src/"
                               ' (a "Auth:..." literal, or a SectionName and a property of its file)')
        for match in ERROR_URL.finditer(text):
            code = re.fullmatch(r"https://mckcieply\.github\.io/Auth-Core/developers/errors/#([a-z0-9_]+)", match.group(0).rstrip(".,;:"))
            if code is None or code.group(1) not in codes:
                out.append(f"{rel}:{line_of(text, match.start())}: {match.group(0)} is not .../developers/errors/#<a code of docs/integration/errors.md>")
        if commands is not None:
            for match in ADMIN_COMMAND.finditer(text):
                if match.group(1) not in commands:
                    out.append(f"{rel}:{line_of(text, match.start())}: admin {match.group(1)} is not a command of {ADMIN_ARGUMENTS}")
        if keys is not None:
            for match in DOTTED_KEY.finditer(text):
                if match.group(3) not in keys[match.group(2)]:
                    out.append(f"{rel}:{line_of(text, match.start())}: {match.group(1)} is not a key of the manifest ({MANIFEST_PARSER})")
            if rel.endswith(".yaml"):
                out += manifest_key_problems(rel, text, 0, text, keys, "/examples/" in rel)
            elif rel.endswith(".md"):
                for block in FENCE.finditer(text):
                    if block.group(1).strip().startswith("yaml"):
                        out += manifest_key_problems(rel, text, block.start(2), block.group(2), keys)
    return out


def rule_7(tree, guard):
    return [f"{SETUP}/examples/{name}:1: missing (examples)" for name in EXAMPLES if not tree.exists(f"{SETUP}/examples/{name}")]


def hook_commands(value):
    if isinstance(value, dict):
        if "command" in value:
            yield value
        for item in value.values():
            yield from hook_commands(item)
    elif isinstance(value, list):
        for item in value:
            yield from hook_commands(item)


def rule_8(tree, guard):
    out = []
    for rel in tree.under(f"{SETUP}/assets/hook-configs/"):
        try:
            data = json.loads(tree.text(rel))
        except ValueError as error:
            out.append(f"{rel}:1: not valid JSON ({error})")
            continue
        entries = list(hook_commands(data))
        if not entries:
            out.append(f"{rel}:1: holds no hook entry")
        for entry in entries:
            where = entry["command"] + " " + " ".join(entry.get("args", [])) if entry["command"] == "node" else entry["command"]
            if not re.search(r"\.auth-core/hooks/[a-z-]+\.mjs", where):
                out.append(f"{rel}:1: the entry {entry['command']!r} names no .auth-core/hooks/<name>.mjs")
    for name in ("secret-guard.mjs", "manifest-check.mjs"):
        rel = f"{SETUP}/scripts/hooks/{name}"
        if not tree.exists(rel):
            out.append(f"{rel}:1: missing")
            continue
        text = tree.text(rel)
        for match in re.finditer(r"^[ \t]*(import(?![ \t]*\()|export\b)", text, re.M):
            out.append(f"{rel}:{line_of(text, match.start())}: an entry script holds no static import or export")
    secrets = f"{SETUP}/scripts/hooks/secrets.mjs"
    copy = "skills/auth-core-security-report/scripts/secrets.mjs"
    if tree.exists(secrets):
        text = tree.text(secrets)
        for match in re.finditer(r"\bimport\b", text):
            out.append(f"{secrets}:{line_of(text, match.start())}: secrets.mjs holds no import at all")
        if not tree.exists(copy) or tree.raw(copy) != tree.raw(secrets):
            out.append(f"{copy}:1: must be byte for byte {secrets}")
    else:
        out.append(f"{secrets}:1: missing")
    for asset, sample in ANGULAR:
        a = f"skills/auth-core-integrate/assets/angular/{asset}"
        s = f"samples/notes-web/src/app/{sample}"
        if not tree.exists(a) or not tree.exists(s):
            out.append(f"{a}:1: missing, or {s} is missing")
        elif tree.raw(a).replace(b"\r\n", b"\n") != tree.raw(s).replace(b"\r\n", b"\n"):
            out.append(f"{a}:1: differs from {s}")
    return out


def rule_9(tree, guard):
    out = []
    for name in SKILLS:
        rel = f"skills/{name}/SKILL.md"
        if not tree.exists(rel):
            continue
        text = tree.text(rel).replace("\r\n", "\n")
        match = re.search(r"^## Before you start[ \t]*\n(.*?)(?=^## |\Z)", text, re.M | re.S)
        if match is None:
            out.append(f"{rel}:1: no section ## Before you start")
            continue
        section = " ".join(match.group(1).split())
        number = line_of(text, match.start())
        for needed in ("metadata.auth-core-version", ".auth-core/kit.json", "AUTH_CORE_VERSION"):
            if needed not in section:
                out.append(f"{rel}:{number}: Before you start does not name {needed}")
        if MCP_LINE not in section:
            out.append(f"{rel}:{number}: Before you start does not hold the MCP line of spec 0014, Version match")
    return out


def rule_10(tree, guard):
    out = []
    carried = set()
    for rel in tree.files:
        base = posixpath.basename(rel)
        if re.search(r"compose[^/]*\.ya?ml$", base) or base.startswith("Dockerfile"):
            carried.update(DIGEST_REF.findall(tree.text(rel)))
    for rel in tree.under("skills/"):
        if not rel.endswith(".md"):
            continue
        text = tree.text(rel)
        for match in DIGEST_REF.finditer(text):
            if match.group(0) not in carried:
                out.append(f"{rel}:{line_of(text, match.start())}: the image digest {match.group(0)} is in no compose file or Dockerfile of the repository")
    return out


def rule_11(tree, guard):
    out = []
    for rel in tree.under("skills/"):
        data = tree.raw(rel)
        if b"\0" in data:  # a binary asset has no line endings to check
            continue
        if b"\r" in data:
            number = data[:data.index(b"\r")].count(b"\n") + 1
            out.append(f"{rel}:{number}: a carriage return (files under skills/ are LF)")
    return out


def rule_12(tree, guard):
    rel = f"{SETUP}/references/env-templates.md"
    if not tree.exists(rel):
        return [f"{rel}:1: missing"]
    text = tree.text(rel).replace("\r\n", "\n")
    blocks = [(m.group(1).strip(), m.group(2), line_of(text, m.start())) for m in FENCE.finditer(text)]
    wanted = [f"env {name}" for name in TEMPLATES]
    if sorted(b[0] for b in blocks) != sorted(wanted):
        return [f"{rel}:1: must hold exactly two fenced blocks, ```{wanted[0]} and ```{wanted[1]} (found {[b[0] for b in blocks]})"]
    out, printed = [], None
    if tree.exists("scripts/dev-stack.sh"):
        printed = {name for line in tree.text("scripts/dev-stack.sh").splitlines() if "echo" in line
                   for name in re.findall(r"env_get ([A-Z0-9_]+)", line)}
    for _, body, fence_line in blocks:
        body_lines = body.splitlines()
        for index, line in enumerate(body_lines):
            if not PRINTS_CLAIM.match(line):
                continue
            following = next((l for l in body_lines[index + 1:] if not l.startswith("#")), "")
            name = following.split("=", 1)[0]
            if printed is None or name not in printed:
                out.append(f"{rel}:{fence_line + 1 + index}: {name}: the comment says scripts/dev-stack.sh prints it; "
                           "scripts/dev-stack.sh does not print it (say: copy it from the .env of the Auth-Core clone)")
    folder = tempfile.mkdtemp(prefix="check-skills-")
    try:
        for info, body, _ in blocks:
            (pathlib.Path(folder) / info.split(" ", 1)[1]).write_text(body, encoding="utf-8", newline="\n")
        try:
            result = subprocess.run(["node", str(guard), "--check", "--no-git", *TEMPLATES], cwd=folder, capture_output=True,
                                    text=True, encoding="utf-8", errors="replace", timeout=120)
        except (OSError, subprocess.TimeoutExpired) as error:
            return out + [f"{rel}:1: the guard could not be run on the templates: {type(error).__name__}: {error}"]
    finally:
        shutil.rmtree(folder, ignore_errors=True)
    if result.returncode != 0:
        # The guard's own words come first; the last line is a documentation link.
        lines = [line for line in (result.stdout + result.stderr).splitlines() if line.strip()]
        said = " / ".join(lines[:2]) if lines else "no output"
        out.append(f"{rel}:1: the guard refused a template (exit {result.returncode}): {said}")
    return out


def rule_13(tree, guard):
    ours, theirs = f"skills/auth-core-integrate/references/fastapi.md", "docs/integration/python-fastapi.md"
    if not tree.exists(ours) or not tree.exists(theirs):
        return [f"{ours}:1: missing, or {theirs} is missing"]
    tags = set(PYTHON_TAG.findall(tree.text(ours)))
    named = re.search(r"@(python-v[0-9]+\.[0-9]+\.[0-9]+)#subdirectory=clients/python", tree.text(theirs))
    if named is None:
        return [f"{theirs}:1: names no @python-v<X.Y.Z>#subdirectory=clients/python install line"]
    if tags != {named.group(1)}:
        return [f"{ours}:1: names {sorted(tags) or 'no python tag'}; {theirs} names {named.group(1)}"]
    return []


def readme_bullets(text):
    """{tool label: [[bullet text, line], ...]} of the README part "With a coding agent", or None without that part.
    A bullet runs over its indented continuation lines; fenced blocks are skipped; the next heading ends the part."""
    lines = text.replace("\r\n", "\n").split("\n")
    if AGENT_PART not in lines:
        return None
    found, current, fenced = {}, None, False
    for index in range(lines.index(AGENT_PART) + 1, len(lines)):
        line = lines[index]
        if line.startswith("```"):
            fenced, current = not fenced, None
            continue
        if fenced:
            continue
        if re.match(r"^#{1,3} ", line):
            break
        match = TOOL_BULLET.match(line)
        if match is not None:
            current = match.group(1)
            found.setdefault(current, []).append([line, index + 1])
        elif line.startswith("- ") or line.strip() == "":
            current = None
        elif current is not None:
            found[current][-1][0] += " " + line.strip()
    return found


def rule_14(tree, guard):
    out = []
    recorded = {}
    for tool, _ in README_TOOLS:
        folder = f"{FIXTURES}/{tool}/"
        files = [f for f in tree.under(folder) if f.endswith(".json") and "/" not in f[len(folder):]]
        recorded[tool] = f"{folder}RECORDED.json" in files
        fixtures = [f for f in files if not f.endswith("/RECORDED.json")]
        if not fixtures:
            out.append(f"{folder.rstrip('/')}:1: no fixture for {tool}")
        if tool == "claude" and not recorded[tool]:
            out.append(f"{folder}RECORDED.json:1: missing: the Claude Code fixtures are recorded by scripts/record-claude-hook-fixtures.sh")
            continue
        for rel in fixtures:
            try:
                fixture = json.loads(tree.text(rel))
            except ValueError:
                out.append(f"{rel}:1: not valid JSON")
                continue
            if not isinstance(fixture, dict):
                out.append(f"{rel}:1: a fixture is a JSON object")
            elif recorded[tool]:
                if fixture.get("_verified") is not True:
                    out.append(f'{rel}:1: the folder holds RECORDED.json, so the fixture needs "_verified": true')
            else:
                if fixture.get("_verified") is not False:
                    out.append(f'{rel}:1: a hand-written fixture needs "_verified": false')
                if fixture.get("_source") not in SOURCES[tool]:
                    out.append(f"{rel}:1: _source must be one of the documentation pages of {tool}: {', '.join(SOURCES[tool])}")
    if not tree.exists("README.md"):
        return out + ["README.md:1: missing"]
    bullets = readme_bullets(tree.text("README.md"))
    if bullets is None:
        return out + [f"README.md:1: has no line {AGENT_PART!r}"]
    for tool, label in README_TOOLS:
        entries = bullets.get(label, [])
        if len(entries) != 1:
            out.append(f'README.md:1: the part "With a coding agent" must hold one bullet for {label} (found {len(entries)})')
            continue
        text, number = entries[0]
        if (NOT_VERIFIED in text) == recorded[tool]:
            state, want = ("recorded", "must not say") if recorded[tool] else ("hand-written", "must say")
            out.append(f'README.md:{number}: the {label} fixtures are {state}, so its bullet {want} "{NOT_VERIFIED}"')
    return out


RULES = [rule_1, rule_2, rule_3, rule_4, rule_5, rule_6, rule_7, rule_8, rule_9, rule_10, rule_11, rule_12, rule_13, rule_14]


def run_rules(tree, guard, rules=None):
    out = []
    for rule in rules or RULES:
        out += rule(tree, guard)
    return out


# ---- self-test ----------------------------------------------------------------------------------------------------------

DIGEST = "postgres:16-alpine@sha256:" + "a" * 64
STUB_GUARD = ("import { readFileSync } from 'node:fs';\n"
              "const files = process.argv.slice(2).filter((a) => !a.startsWith('--'));\n"
              "process.exitCode = files.some((f) => readFileSync(f, 'utf8').includes('BAD_SECRET')) ? 1 : 0;\n")


def skill_file(name, extra=""):
    return ("---\n"
            f"name: {name}\n"
            "description: >-\n"
            f"  Does the {name} work. Use when the user asks for it.\n"
            "license: MIT\n"
            "compatibility: Auth-Core server 0.7.0.\n"
            "metadata:\n"
            '  auth-core-version: "0.7.0"\n'
            "---\n\n"
            f"# {name}\n\n"
            "## Before you start\n\n"
            "Read metadata.auth-core-version, then .auth-core/kit.json, then AUTH_CORE_VERSION.\n"
            + MCP_LINE + "\n\n## Steps\n\n" + extra)


SAMPLE = {
    "skills/LICENSE": "MIT License\n",
    f"{SETUP}/SKILL.md": skill_file("auth-core-setup", (
        "Read [the quiz](references/quiz.md) and https://github.com/MckCieply/Auth-Core/blob/v0.7.0/deploy/auth.yaml and\n"
        "https://mckcieply.github.io/Auth-Core/developers/errors.md. Call `POST /auth/login` and GET /auth/org/keys/{id}, or\n"
        "anything under /auth/org/keys/*. Set AUTH_ISSUER, AUTH_CORE_SMOKE_URL, Auth:Jwt:Issuer and Auth__Jwt__Issuer. A body\n"
        '{"error":"invalid_token","docs_url":"https://mckcieply.github.io/Auth-Core/developers/errors/#invalid_token"}.\n'
        f"The database image is {DIGEST}.\n"
        "Run `docker compose run --rm auth admin create-org --name X`. Keys need `api_keys.enabled`:\n\n"
        "```yaml\npermissions: [notes:read]\nsignup: invite-only\napi_keys:\n  enabled: true\n```\n")),
    f"{SETUP}/references/quiz.md": "# The questions\n",
    f"{SETUP}/references/agents-section.md": ("# The section\n\n```markdown\n<!-- auth-core:begin -->\n"
                                              "Auth-Core <server_version>, manifest `<manifest path>`.\n<!-- auth-core:end -->\n```\n"),
    f"{SETUP}/references/env-templates.md": ("# Templates\n\n```env auth-core.local.env.example\nAUTH_ISSUER=http://localhost:8080\n"
                                             "# from the .env of your Auth-Core clone (scripts/dev-stack.sh prints it)\n"
                                             "AUTH_DEV_SEED_PASSWORD=\n```\n\n"
                                             "```env auth-core.env.example\nAUTH_ISSUER=\n```\n"),
    "scripts/dev-stack.sh": 'echo "  admin $(env_get AUTH_DEV_SEED_EMAIL) / $(env_get AUTH_DEV_SEED_PASSWORD)"\n',
    **{f"{SETUP}/examples/{name}": "signup: invite-only\n" for name in EXAMPLES},
    f"{SETUP}/assets/hook-configs/claude-settings.json": json.dumps({"hooks": {"PreToolUse": [{"hooks": [
        {"type": "command", "command": "node", "args": ["${CLAUDE_PROJECT_DIR}/.auth-core/hooks/secret-guard.mjs"]}]}]}}) + "\n",
    f"{SETUP}/assets/hook-configs/cursor-hooks.json": json.dumps({"version": 1, "hooks": {"preToolUse": [
        {"command": "node .auth-core/hooks/secret-guard.mjs --tool cursor"}]}}) + "\n",
    f"{SETUP}/scripts/hooks/secret-guard.mjs": "// entry\nconst mod = await import('./secret-guard-run.mjs');\n",
    f"{SETUP}/scripts/hooks/manifest-check.mjs": "// entry\nconst mod = await import('./manifest-check-run.mjs');\n",
    f"{SETUP}/scripts/hooks/secrets.mjs": "// The detectors; this file imports nothing.\nexport const DETECTORS = [];\n",
    "skills/auth-core-security-report/scripts/secrets.mjs": "// The detectors; this file imports nothing.\nexport const DETECTORS = [];\n",
    "skills/auth-core-security-report/SKILL.md": skill_file("auth-core-security-report"),
    "skills/auth-core-permissions/SKILL.md": skill_file("auth-core-permissions"),
    "skills/auth-core-integrate/SKILL.md": skill_file("auth-core-integrate", "See [FastAPI](references/fastapi.md).\n"),
    "skills/auth-core-integrate/references/fastapi.md": "Install python-v0.2.0 of the package.\n",
    **{f"skills/auth-core-integrate/assets/angular/{a}": f"export const A = '{a}';\n" for a, _ in ANGULAR},
    **{f"samples/notes-web/src/app/{s}": f"export const A = '{s}';\r\n" for _, s in ANGULAR},
    ".claude/skills/translate/SKILL.md": "---\nname: translate\ndescription: Translates the site's texts.\nmetadata:\n  internal: true\n---\n".replace("\n", "\r\n"),
    "AGENTS.md": "# Agents\n",
    "docs/api/openapi.json": json.dumps({"paths": {"/auth/login": {"post": {}}, "/auth/org/keys/{keyId}": {"get": {}, "delete": {}}}}),
    "site/src/lib/developer-pages.mjs": "export const DEVELOPER_PAGES = [{ source: 'docs/integration/errors.md', slug: 'developers/errors' }];\n",
    "docs/integration/errors.md": "# Errors\n\n### invalid_token\n",
    "docs/integration/python-fastapi.md": "auth-core-fastapi @ git+https://github.com/MckCieply/Auth-Core@python-v0.2.0#subdirectory=clients/python\n",
    ".env.example": "AUTH_ISSUER=http://localhost:8080\nAUTH_CORE_VERSION=0.7.0\nAUTH_DEV_SEED_EMAIL=\nAUTH_DEV_SEED_PASSWORD=\n",
    "deploy/docker-compose.yml": f"services:\n  db:\n    image: {DIGEST}\n",
    "deploy/auth.yaml": "signup: invite-only\n",
    "src/Auth.Server/JwtOptions.cs": ("public sealed class JwtOptions { public const string SectionName = \"Auth:Jwt\";"
                                     " public string Issuer { get; set; } = \"\"; }\n"),
    "README.md": ("# Product\n\n## How to use it\n\n### With a coding agent\n\n"
                  "- **Claude Code**: tested.\n"
                  "- **Codex**: configured from its documentation,\n  not verified yet.\n"
                  "- **Copilot**: configured from its documentation, not verified yet.\n"
                  "- **Cursor**: configured from its documentation, not verified yet.\n\n"
                  "```bash\n# by hand\nnode .auth-core/hooks/secret-guard.mjs --check\n```\n\n## License\n"),
    "tests/skills-hooks/fixtures/claude/RECORDED.json": '{"tool": "claude", "version": "2.1.259"}\n',
    "tests/skills-hooks/fixtures/claude/write-pre.json": '{"_tool": "claude", "_verified": true, "payload": {}}\n',
    **{f"tests/skills-hooks/fixtures/{tool}/write-pre.json":
       json.dumps({"_tool": tool, "_verified": False, "_source": SOURCES[tool][0], "payload": {}}) + "\n" for tool in SOURCES},
    ADMIN_ARGUMENTS: '        ["create-org"] = (["name"], []),\n',
    MANIFEST_PARSER: ("internal sealed class ManifestDocument\n{\n    public List<string?>? Permissions { get; set; }\n"
                      "    public string? Signup { get; set; }\n    public PrivateDocument? Private { get; set; }\n"
                      "    public ApiKeysDocument? ApiKeys { get; set; }\n}\n\n"
                      "internal sealed class PrivateDocument\n{\n    public string? Signup { get; set; }\n}\n\n"
                      "internal sealed class ApiKeysDocument\n{\n    public string? Enabled { get; set; }\n}\n"),
}


def changed(path, old, new):
    def mutate(files):
        assert old in files[path], f"self-test sample: {old!r} not in {path}"
        files[path] = files[path].replace(old, new, 1)
    return mutate


def added(path, text):
    def mutate(files):
        files[path] = text
    return mutate


def removed(path):
    def mutate(files):
        del files[path]
    return mutate


def padded(path, count):
    """The file with lines added at its end until it has exactly count lines."""
    def mutate(files):
        files[path] += "line\n" * (count - len(files[path].splitlines()))
    return mutate


SETUP_MD = f"{SETUP}/SKILL.md"
BAD_CASES = [
    (1, "a fifth skill folder", added("skills/extra/SKILL.md", skill_file("extra")), "is not one of the four skills"),
    (1, "no skills/LICENSE", removed("skills/LICENSE"), "skills/LICENSE:1: missing"),
    (1, "a missing skill", removed("skills/auth-core-permissions/SKILL.md"), "auth-core-permissions/SKILL.md:1: missing"),
    (1, "a SKILL.md at the root", added("SKILL.md", "---\nname: root\n---\n"), "no SKILL.md at the repository root"),
    (1, "an internal skill without internal: true", changed(".claude/skills/translate/SKILL.md", "  internal: true", "  owner: site"), "internal: true"),
    (2, "a name that is not the folder", changed(SETUP_MD, "name: auth-core-setup", "name: auth-core-set"), "name must equal the folder"),
    (2, "a comment line", changed(SETUP_MD, "license: MIT\n", "license: MIT\n# a note\n"), "a comment line"),
    (2, "a plain value with ': '", changed(SETUP_MD, "compatibility: Auth-Core server 0.7.0.", "compatibility: Auth-Core: 0.7.0"), "quote it"),
    (2, "another field", changed(SETUP_MD, "license: MIT\n", "license: MIT\nallowed-tools: Read\n"), "allowed-tools is not allowed"),
    (2, "a description over 1024 characters", changed(SETUP_MD, "Use when the user asks for it.", "x" * 1100), "description must be 1-1024 characters"),
    (2, "a compatibility over 500 characters", changed(SETUP_MD, "compatibility: Auth-Core server 0.7.0.", "compatibility: " + "x" * 501), "compatibility must be at most 500"),
    (2, "a missing field", changed(SETUP_MD, "license: MIT\n", ""), "the field license is missing"),
    (2, "a version that is not X.Y.Z", changed(SETUP_MD, '"0.7.0"', '"0.7"'), "must be a version X.Y.Z"),
    (2, "another license", changed(SETUP_MD, "license: MIT", "license: GPL"), "license must be MIT"),
    (2, "metadata with a value on the key", changed(SETUP_MD, "metadata:\n  auth-core-version: \"0.7.0\"\n", "metadata: foo\n"), "metadata must be a block"),
    (2, "two versions", changed("skills/auth-core-permissions/SKILL.md", '"0.7.0"', '"0.7.1"'), "differs between the skills"),
    (3, "a SKILL.md of 500 lines", changed(SETUP_MD, "## Steps\n", "## Steps\n" + "line\n" * 500), "under 500 lines"),
    (3, "a SKILL.md of exactly 500 lines", padded(SETUP_MD, 500), "under 500 lines"),
    (3, "an AGENTS.md of 8 KiB", added("AGENTS.md", "x" * 8192), "under 8 KiB"),
    (3, "a long AGENTS.md section", changed(f"{SETUP}/references/agents-section.md", "<!-- auth-core:end -->", "x" * 2100 + "\n<!-- auth-core:end -->"), "under 2 KiB"),
    (4, "a link out of the skill", changed(SETUP_MD, "(references/quiz.md)", "(../../docs/x.md)"), "leaves the skill's folder"),
    (4, "another ref", changed(SETUP_MD, "blob/v0.7.0/", "blob/v0.6.0/"), "must be v0.7.0"),
    (4, "a path that does not exist", changed(SETUP_MD, "deploy/auth.yaml", "deploy/nothing.yaml"), "is not a path of this repository"),
    (4, "a page that does not exist", changed(SETUP_MD, "developers/errors.md", "developers/nope.md"), "is not a page"),
    (4, "no version in the setup skill", changed(SETUP_MD, '  auth-core-version: "0.7.0"\n', "  other: 1\n"), "has no readable metadata.auth-core-version"),
    (4, "an emoji", changed(SETUP_MD, "# auth-core-setup", "# auth-core-setup " + chr(0x2705)), "an emoji"),
    (5, "an unknown endpoint", changed(SETUP_MD, "GET /auth/org/keys/{id}", "GET /auth/org/nope"), "is not an operation"),
    (5, "an unknown path under a star suffix", changed(SETUP_MD, "/auth/org/keys/*", "/auth/nope/*"), "/auth/nope/* is not an operation"),
    (5, "a wrong method", changed(SETUP_MD, "`POST /auth/login`", "`DELETE /auth/login`"), "that method is not the operation's"),
    (6, "an unknown variable", changed(SETUP_MD, "AUTH_ISSUER,", "AUTH_NOPE,"), "AUTH_NOPE is not a variable"),
    (6, "an unknown setting", changed(SETUP_MD, "Auth:Jwt:Issuer", "Auth:Jwt:Nope"), "Auth:Jwt:Nope: not a setting"),
    (6, "a wrong middle key of a setting", changed(SETUP_MD, "Auth:Jwt:Issuer", "Auth:Jot:Issuer"), "Auth:Jot:Issuer: not a setting"),
    (6, "an unknown admin command", changed(SETUP_MD, "admin create-org", "admin make-org"), "admin make-org is not a command"),
    (6, "an unknown key in a manifest block", changed(SETUP_MD, "  enabled: true\n", "  enable: true\n"), "api_keys.enable is not a key of the manifest"),
    (6, "an unknown dotted manifest key", changed(SETUP_MD, "`api_keys.enabled`", "`api_keys.on`"), "api_keys.on is not a key of the manifest"),
    (6, "an unknown top-level key in an example", changed(f"{SETUP}/examples/invite-only.yaml", "signup:", "sign_up:"), "sign_up is not a key of the manifest"),
    (6, "an unknown error code", changed(SETUP_MD, "errors/#invalid_token", "errors/#no_such_code"), "is not .../developers/errors/#"),
    (7, "a missing example", removed(f"{SETUP}/examples/private-persons.yaml"), "private-persons.yaml:1: missing"),
    (8, "a copy that differs", changed("skills/auth-core-security-report/scripts/secrets.mjs", "[]", "[1]"), "byte for byte"),
    (8, "a static import in an entry", changed(f"{SETUP}/scripts/hooks/secret-guard.mjs", "// entry\n", "import { x } from './x.mjs';\n"), "no static import"),
    (8, "an import in secrets.mjs", changed(f"{SETUP}/scripts/hooks/secrets.mjs", "export const", "import './x.mjs';\nexport const"), "holds no import at all"),
    (8, "a hook entry that names no hook", changed(f"{SETUP}/assets/hook-configs/cursor-hooks.json", ".auth-core/hooks/secret-guard.mjs", "guard.mjs"), "names no .auth-core/hooks/"),
    (8, "an Angular copy that differs", changed("skills/auth-core-integrate/assets/angular/account-api.ts", "export", "export  "), "differs from"),
    (9, "a missing file name", changed(SETUP_MD, ".auth-core/kit.json, then", "then"), "does not name .auth-core/kit.json"),
    (9, "no MCP line", changed(SETUP_MD, MCP_LINE, "MCP is later."), "MCP line"),
    (10, "an image digest the repository does not carry", changed(SETUP_MD, DIGEST, DIGEST.replace("a" * 64, "b" * 64)), "in no compose file"),
    (11, "a carriage return", changed(f"{SETUP}/references/quiz.md", "\n", "\r\n"), "a carriage return"),
    (12, "a template the guard refuses", changed(f"{SETUP}/references/env-templates.md", "AUTH_ISSUER=\n", "AUTH_ISSUER=BAD_SECRET\n"), "the guard refused"),
    (12, "a value the stack does not print", changed(f"{SETUP}/references/env-templates.md", "AUTH_DEV_SEED_PASSWORD=\n", "AUTH_API_KEYS_VERIFIER_SECRET=\n"), "scripts/dev-stack.sh does not print it"),
    (12, "a third block", changed(f"{SETUP}/references/env-templates.md", "# Templates\n", "# Templates\n\n```env extra.env\nX=1\n```\n"), "exactly two fenced blocks"),
    (13, "no install line", added("docs/integration/python-fastapi.md", "nothing\n"), "names no @python-v<X.Y.Z>#subdirectory=clients/python install line"),
    (13, "another python tag", changed("skills/auth-core-integrate/references/fastapi.md", "python-v0.2.0", "python-v0.1.1"), "python-fastapi.md names python-v0.2.0"),
    (14, "a hand-written fixture marked verified", changed("tests/skills-hooks/fixtures/codex/write-pre.json", '"_verified": false', '"_verified": true'), 'needs "_verified": false'),
    (14, "a fixture citing another page", changed("tests/skills-hooks/fixtures/cursor/write-pre.json", "https://cursor.com/docs/hooks", "https://example.com/hooks"), "_source must be one of"),
    (14, "a README bullet without the mark", changed("README.md", "- **Copilot**: configured from its documentation, not verified yet.", "- **Copilot**: configured from its documentation."), 'Copilot fixtures are hand-written, so its bullet must say'),
    (14, "a recorded tool still marked", changed("README.md", "- **Claude Code**: tested.", "- **Claude Code**: tested, not verified yet."), 'Claude Code fixtures are recorded, so its bullet must not say'),
]


# (rule, name, mutation, text that must NOT be reported): a boundary the rules accept.
GOOD_CASES = [
    (3, "a SKILL.md of 499 lines", padded(SETUP_MD, 499), "under 500 lines"),
    (11, "a binary asset under skills/", added("skills/auth-core-setup/assets/logo.bin", "a\0b\r\n"), "a carriage return"),
]


def write_tree(folder, files):
    for rel, text in files.items():
        path = pathlib.Path(folder) / rel
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(text.encode("utf-8"))
    return Tree(folder, files.keys())


def real_guard_cases(work):
    """Rule 12 against the real secret guard (the stub of the other cases knows no flag): one clean sample, one with a
    secret-shaped value built here at run time. Returns a failure text, or None; it skips with a message without the guard."""
    guard = pathlib.Path(__file__).resolve().parent.parent / GUARD
    if not guard.is_file():
        print(f"SKIP rule 12 against the real guard: {GUARD} is absent")
        return None
    rel = f"{SETUP}/references/env-templates.md"
    clean = rule_12(write_tree(work / "real-clean", dict(SAMPLE)), guard)
    if clean:
        return f"FAIL rule 12 with the real guard, the clean templates: {clean[0]}"
    files = dict(SAMPLE)
    secret = hashlib.sha256(b"check-skills self-test").hexdigest()
    files[rel] = files[rel].replace("AUTH_ISSUER=\n", "AUTH_API_KEYS_VERIFIER_SECRET=" + secret + "\n")
    refused = rule_12(write_tree(work / "real-secret", files), guard)
    if not any("the guard refused a template" in line for line in refused):
        return "FAIL rule 12 with the real guard: a secret-shaped value in a template was not refused"
    if not any("secret value" in line for line in refused):
        return "FAIL rule 12 with the real guard: the problem line does not carry the guard's own words"
    if any(secret in line for line in refused):
        return "FAIL rule 12 with the real guard: the problem line echoes the secret value"
    return None


def tool_missing_case(work):
    """Rule 12 when node cannot be started or does not answer: a problem line, not a traceback."""
    real = subprocess.run
    for error in (FileNotFoundError("node"), subprocess.TimeoutExpired("node", 120)):
        def broken(*args, **kwargs):
            raise error
        subprocess.run = broken
        try:
            problems = rule_12(write_tree(work / "no-node", dict(SAMPLE)), work / "stub-guard.mjs")
        finally:
            subprocess.run = real
        if not any("the guard could not be run" in line for line in problems):
            return f"FAIL rule 12 when {type(error).__name__} is raised: no problem line"
    return None


def crlf_case(work):
    """docs/integration/errors.md with CRLF line endings (a Windows checkout with core.autocrlf) still gives its codes."""
    crlf = chr(13) + chr(10)
    text = crlf.join(["# Errors", "", "### invalid_token", "", "### expired_token  ", ""])
    tree = write_tree(work / "crlf", {"docs/integration/errors.md": text})
    codes = error_codes(tree)
    if codes != {"invalid_token", "expired_token"}:
        return f"FAIL error_codes on a CRLF errors.md: got {sorted(codes)}"
    # The fence, the YAML key and the blanked code of a SKILL.md with CRLF endings. "permissions:" has no value, so only the
    # carriage return follows its colon.
    fenced = crlf.join(["text", "```yaml", "permissions:", "  roles: x", "```", "[a](http://example.invalid/x)", "```", "[b](http://example.invalid/y)", "```", "tail", ""])
    blocks = list(FENCE.finditer(fenced))
    if len(blocks) != 2 or blocks[0].group(1).strip() != "yaml":
        return f"FAIL FENCE on CRLF text: got {[(b.group(1), b.group(2)) for b in blocks]}"
    keys = [m.group(2) for m in YAML_KEY.finditer(blocks[0].group(2))]
    if keys != ["permissions", "roles"]:
        return f"FAIL YAML_KEY on CRLF text: got {keys}"
    blanked = blank_code(fenced)
    if "example.invalid/y" in blanked or "example.invalid/x" not in blanked or "tail" not in blanked:
        return "FAIL blank_code on CRLF text: the second fence was not blanked, or text outside it was"
    return None


def self_test():
    work = pathlib.Path(tempfile.mkdtemp(prefix="check-skills-self-test-"))
    try:
        guard = work / "stub-guard.mjs"
        guard.write_text(STUB_GUARD, encoding="utf-8", newline="\n")
        good = run_rules(write_tree(work / "good", dict(SAMPLE)), guard)
        if good:
            print(f"FAIL the good sample: {good[0]}")
            return 1
        for index, (number, name, mutate, expected) in enumerate(BAD_CASES):
            files = dict(SAMPLE)
            mutate(files)
            problems = run_rules(write_tree(work / f"bad-{index}", files), guard, [RULES[number - 1]])
            if not any(expected in line for line in problems):
                print(f"FAIL rule {number}, {name}: " + (f"expected {expected!r}, got {problems[0]}" if problems else "no problem was reported"))
                return 1
        for index, (number, name, mutate, absent) in enumerate(GOOD_CASES):
            files = dict(SAMPLE)
            mutate(files)
            problems = run_rules(write_tree(work / f"good-{index}", files), guard, [RULES[number - 1]])
            if any(absent in line for line in problems):
                print(f"FAIL rule {number}, {name}: reported {absent!r}")
                return 1
        failed = crlf_case(work) or tool_missing_case(work) or real_guard_cases(work)
        if failed:
            print(failed)
            return 1
    finally:
        shutil.rmtree(work, ignore_errors=True)
    print(f"PASS the check-skills self-test ({len(BAD_CASES)} bad cases, {len(GOOD_CASES)} good cases, rules 1-{len(RULES)})")
    return 0


def main(arguments):
    # A problem line may echo non-ASCII text (a link target); a console in another encoding must not crash on it.
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    if arguments == ["--self-test"]:
        return self_test()
    root = pathlib.Path(__file__).resolve().parent.parent
    guard = root / GUARD
    if len(arguments) == 2 and arguments[0] == "--guard":
        guard = pathlib.Path(arguments[1]).resolve()
    elif arguments:
        print("usage: python scripts/check-skills.py [--guard <path>] | --self-test", file=sys.stderr)
        return 2
    listed = subprocess.run(["git", "ls-files", "-co", "--exclude-standard", "-z"], cwd=root, capture_output=True, check=True)
    tree = Tree(root, [f for f in listed.stdout.decode("utf-8").split("\0") if f])
    problems = run_rules(tree, guard)
    for line in problems:
        print(line)
    if problems:
        print(f"check-skills: {len(problems)} problem(s)", file=sys.stderr)
        return 1
    print("check-skills: ok")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
