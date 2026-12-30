#!/usr/bin/env python3
"""Turns the findings of scripts/security-watch.py into one readable GitHub issue per new finding: the standard library only; needs gh.

Usage:  python scripts/security-alarm.py <dir> [--dry-run]   (<dir> holds the files written with `security-watch.py ... --json`)
        python scripts/security-alarm.py --self-test         (the pure functions on small inline samples, no network)
Variables:  REFS        JSON list of the refs that this run checked (the output of the refs job)
            TAG         the latest release tag; empty when the image was not scanned
            ALARM_MODE  `full` (may resolve and close) or `open-only` (opens for new findings, never resolves); default open-only
            RUN_URL     the link to this run, for the issue
            GITHUB_REPOSITORY  owner/name
Exit status 0 when the issues are up to date, 1 when the self-test fails, 2 when the data is incomplete (a check gave no result) or
gh failed. `--dry-run` reads the issues and the advisories, prints the actions and writes nothing.

What it does (docs/operations/security-watch.md):
  - only issues with the label `security-watch` written by github-actions[bot] count; their state is a JSON in a hidden HTML comment;
  - a finding is covered when any of its ids is in an unresolved issue, open or closed; all uncovered findings of a run go into one
    new issue, in Polish, for the owner;
  - an issue closed by hand mutes its findings; an issue none of whose ids is found in a complete run is resolved (and closed);
  - a fixed version that becomes known is written to the issue with one comment;
  - the mail says in one sentence what an attacker can do: ready Polish words, chosen by the impact and the type in the advisory.
"""
import base64
import copy
import hashlib
import json
import os
import pathlib
import re
import subprocess
import sys
import zlib
from concurrent.futures import ThreadPoolExecutor

LABEL = "security-watch"
OWNER = "MckCieply"
BOTS = ("github-actions[bot]", "app/github-actions")
STATE = re.compile(r"<!-- security-watch-state (\{.*\}|z:[A-Za-z0-9+/=]+) -->")
ID = re.compile(r"^(?:CVE-\d{4}-\d{4,}|GHSA(?:-[0-9a-z]{4}){3}|NOID-[0-9a-f]{12}|[A-Z]{2,10}-\d{1,7}-\d{1,7})$", re.IGNORECASE)
GHSA = re.compile(r"^GHSA(?:-[0-9a-z]{4}){3}$", re.IGNORECASE)
VERSION = re.compile(r"^\d[0-9A-Za-z.+:~_-]{0,80}$")
URL = re.compile(r"^https://[A-Za-z0-9.-]+(?:/[A-Za-z0-9._~/%?=&#+-]*)?$")
SEVERITIES = ("CRITICAL", "HIGH", "MEDIUM", "LOW", "UNKNOWN")
# A severity in the title: `Poważna luka`, `Poważne luki`. Nothing for UNKNOWN.
WORDS = {"CRITICAL": ("krytyczna", "krytyczne"), "HIGH": ("poważna", "poważne"), "MEDIUM": ("średnia", "średnie"),
         "LOW": ("drobna", "drobne"), "UNKNOWN": ("", "")}
# What an attacker can do, the worst first: the words for the mail, the phrase of an advisory, and the CWE types that mean it.
THREATS = {
    "code": ("uruchomić własny kod", "remote code execution|arbitrary code|code injection",
             "77 78 88 94 95 119 120 121 122 123 134 190 415 416 502 787 843 1321"),
    "login": ("podszyć się pod kogoś innego", "spoofing|authentication bypass|impersonat", "287 288 289 290 294 295 306 345 347 384 640"),
    "rights": ("zdobyć większe uprawnienia", "(?:elevation of|escalation of) privilege|privilege escalation",
               "59 266 269 276 284 285 379 639 732 862 863"),
    "bypass": ("obejść zabezpieczenie", "security feature bypass", "299 358 693"),
    "leak": ("odczytać cudze dane", "information disclosure", "22 125 200 201 209 522 532 918"),
    "script": ("uruchomić własny skrypt w przeglądarce użytkownika", "cross-site scripting", "79 80"),
    "change": ("zmienić cudze dane", "data tampering", "352 915"),
    "stop": ("wyłączyć aplikację", "denial of service|stack exhaustion", "130 248 400 401 405 407 409 476 674 770 772 776 789 833 834 835 1333"),
}
LOOKUPS = 150  # the most advisories read in one run; the rest is described in a later one
ATTEMPTS = 3  # how often security-fix.py tries a plan that a broken tool stopped
RELEASE = re.compile(r"^(?:obraz |v\d)")  # where a finding was seen: the published image or a release tag, not a branch
KINDS = ("nuget", "runtime", "image-os", "image-app")
BODY_LIMIT = 60000
STATE_PLAIN_LIMIT = 20000  # a longer state is compressed: GitHub refuses a body over 65536 characters


class ToolError(Exception):
    """gh failed: the exit status is 2."""


# --- text from outside ---------------------------------------------------------------------------------------------------------

def clean(text):
    """A name from outside as plain text: no mention, markdown, HTML or link."""
    text = re.sub(r"[^A-Za-z0-9._+/~ -]", "?", str(text))[:100]
    return re.sub(r"(?i)www\.", "www_", text) or "?"


def clean_version(text):
    """A version, or a list of versions with commas (Trivy), when every part matches; otherwise None."""
    parts = [part.strip() for part in str(text or "").split(",")]
    return ", ".join(parts) if all(VERSION.match(part) for part in parts) else None


def clean_url(text):
    return text if isinstance(text, str) and len(text) <= 300 and URL.match(text) else None


def normalise(raw, place):
    """One finding of a check's JSON as an entry of the state: every field validated, `where` naming where it was seen."""
    kind = raw.get("kind") if raw.get("kind") in KINDS else "image-app"
    severity = raw.get("severity") if raw.get("severity") in SEVERITIES else "UNKNOWN"
    component, version = clean(raw.get("component")), clean_version(raw.get("version")) or "?"
    fixed, url = clean_version(raw.get("fixed")), clean_url(raw.get("url"))
    ids = [i for i in raw.get("ids") or [] if isinstance(i, str) and ID.match(i)]
    if not ids:  # without an id it could never be covered, and would alarm on every run
        key = "|".join([component, str(fixed) if kind == "runtime" else version + str(url)])
        ids = ["NOID-" + hashlib.sha256(key.encode("utf-8")).hexdigest()[:12]]
    entry = {"component": component, "version": version, "severity": severity, "ids": ids, "fixed": fixed, "url": url,
             "kinds": [kind], "where": [place]}
    threats = [t for t in THREATS if t in (raw.get("threats") or [])]
    if threats:
        entry["threats"] = threats
    if raw.get("unchecked") and not fixed:  # the advisory was not read: nobody knows whether there is a fix
        entry["unchecked"] = True
    return entry


def split(raw):
    """The ids of a runtime release are different vulnerabilities, not names of one: one finding per id. A release without ids
    stays one finding, and so does a finding of the other kinds."""
    ids = raw.get("ids") or []
    if raw.get("kind") != "runtime" or len(ids) < 2:
        return [raw]
    return [dict(raw, ids=[i]) for i in ids]


def vulnerabilities(entries):
    """How many vulnerabilities the entries are: entries that share an id are one."""
    groups = []
    for entry in entries:
        ids = set(entry["ids"])
        for group in [g for g in groups if g & ids]:
            ids |= group
            groups.remove(group)
        groups.append(ids)
    return len(groups)


def union(first, second):
    return list(dict.fromkeys(list(first) + list(second)))


def same_component(a, b):
    return a["component"].lower() == b["component"].lower()


def merge(entries):
    """One entry for the same component, version and an id in common (the same finding on two refs, or seen by two checks)."""
    merged = []
    for entry in entries:
        for other in merged:
            if same_component(entry, other) and entry["version"] == other["version"] and set(entry["ids"]) & set(other["ids"]):
                for key in ("ids", "kinds", "where"):
                    other[key] = union(other[key], entry[key])
                if entry.get("threats"):
                    other["threats"] = union(other.get("threats") or [], entry["threats"])
                other["fixed"] = other["fixed"] or entry["fixed"]
                other["url"] = other["url"] or entry["url"]
                other["severity"] = min(other["severity"], entry["severity"], key=SEVERITIES.index)
                if other["fixed"] or not entry.get("unchecked"):
                    other.pop("unchecked", None)
                break
        else:
            merged.append(dict(entry))
    return merged


# --- advisories ----------------------------------------------------------------------------------------------------------------

def version_key(text):
    """`1.2.3-rc.1` as a sortable key: numbers padded to four parts, a pre-release before its release. None when not a version."""
    m = re.match(r"^v?(\d+(?:\.\d+){0,3})(?:-([0-9A-Za-z.-]+))?(?:\+.*)?$", str(text).strip())
    if not m:
        return None
    numbers = [int(n) for n in m.group(1).split(".")]
    pre = m.group(2)
    parts = tuple((0, int(p), "") if p.isdigit() else (1, 0, p.lower()) for p in pre.split(".")) if pre else ()
    return tuple(numbers + [0] * (4 - len(numbers))), 0 if pre else 1, parts


def in_range(version, text):
    """Whether `version` is in a range of GitHub's form, such as `>= 1.0, < 18.1.2`."""
    key = version_key(version)
    tests = {">=": lambda a, b: a >= b, ">": lambda a, b: a > b, "<=": lambda a, b: a <= b, "<": lambda a, b: a < b,
             "=": lambda a, b: a == b}
    conditions = [c.strip() for c in str(text or "").split(",") if c.strip()]
    if key is None or not conditions:
        return False
    for condition in conditions:
        m = re.match(r"^(>=|<=|>|<|=)\s*(\S+)$", condition)
        if not m or version_key(m.group(2)) is None or not tests[m.group(1)](key, version_key(m.group(2))):
            return False
    return True


def enrich(finding, fetch):
    """A NuGet finding with the CVE id and the first patched version of its advisory. A failure never costs an alarm; it marks the
    finding `unchecked`, as does an advisory with no range for this package and version."""
    if finding.get("kind") != "nuget":
        return finding
    result = dict(finding, unchecked=True)
    ghsa = next((i for i in finding.get("ids") or [] if isinstance(i, str) and GHSA.match(i)), None)
    if ghsa is None:
        return result
    try:
        advisory = fetch(ghsa)
        if advisory.get("cve_id"):
            result["ids"] = union(result["ids"], [advisory["cve_id"]])
        for vuln in advisory.get("vulnerabilities") or []:
            package = vuln.get("package") or {}
            if (str(package.get("ecosystem", "")).lower() == "nuget"
                    and str(package.get("name", "")).lower() == str(finding.get("component", "")).lower()
                    and in_range(finding.get("version"), vuln.get("vulnerable_version_range"))):
                patched = vuln.get("first_patched_version")
                result["unchecked"] = False
                if patched:
                    result["fixed"] = patched.get("identifier") if isinstance(patched, dict) else patched
    except Exception as error:  # noqa: BLE001
        print("note: no advisory data for %s: %s" % (ghsa, error))
    return result


def threat_of(advisory):
    """What an attacker can do, as a key of THREATS, or None. The impact in the CVSS vector decides first when only one thing is
    hurt, then the words of the summary, then the CWE type, then the words of the description."""
    severities = advisory.get("cvss_severities") or {}
    vectors = [(source or {}).get("vector_string") for source in
               (advisory.get("cvss"), severities.get("cvss_v3"), severities.get("cvss_v4"))]
    impact = {}
    for vector in vectors:
        impact = dict(re.findall(r"/V?([CIA]):([A-Z])", vector or ""))
        if len(impact) == 3:
            break
    hurt = "".join(k for k in "CIA" if impact.get(k, "N") != "N")
    if hurt == "A":
        return "stop"

    def said(text):
        return next((t for t, (_, words, _) in THREATS.items() if re.search(words, str(text or ""), re.IGNORECASE)), None)

    types = {str(cwe.get("cwe_id", "")).upper().replace("CWE-", "") for cwe in advisory.get("cwes") or []}
    typed = next((t for t, (_, _, numbers) in THREATS.items() if types & set(numbers.split())), None)
    return said(advisory.get("summary")) or typed or {"C": "leak", "I": "change"}.get(hurt) or said(advisory.get("description"))


def advisory_id(finding):
    """The id to look a finding up by: the GHSA id, otherwise the CVE id."""
    ids = [i for i in finding.get("ids") or [] if isinstance(i, str) and ID.match(i)]
    return next((i for i in ids if GHSA.match(i)), None) or next((i for i in ids if i.upper().startswith("CVE-")), None)


def describe(finding, fetch):
    """A finding with what an attacker can do. The severity of a .NET release is only assumed by the check, so it comes from here
    too. A failure never costs an alarm: the mail then says that there is no description."""
    runtime = finding.get("kind") == "runtime"
    result = dict(finding, severity="UNKNOWN") if runtime else dict(finding)
    identifier = advisory_id(finding)
    if identifier is None:
        return result
    try:
        advisory = fetch(identifier)
        threat = threat_of(advisory)
        if threat:
            result["threats"] = [threat]
        if runtime:
            severity = str(advisory.get("severity") or "").upper().replace("MODERATE", "MEDIUM")
            result["severity"] = severity if severity in SEVERITIES else "UNKNOWN"
    except Exception as error:  # noqa: BLE001
        print("note: no description of %s: %s" % (identifier, error))
    return result


# --- the issue -----------------------------------------------------------------------------------------------------------------

def shown_ids(ids):
    named = [i for i in ids if i.upper().startswith("CVE-")] or [i for i in ids if not i.startswith("NOID-")]
    if not named:
        return "brak identyfikatora"
    if len(named) <= 5:
        return ", ".join(named)
    return "%s (razem %d)" % (", ".join(named[:5]), len(named))


def fix_key(text):
    return version_key(text.split(",")[0]) or ((0, 0, 0, 0), 0, ())


def fix_note(group, state):
    """One sentence on the fix of a component. `state` tells what the automatic fix (security-fix.py) has done so far."""
    fixes = [e["fixed"] for e in group if e["fixed"]]
    unread = any(e.get("unchecked") for e in group)
    if state.get("resolved"):
        return "Zgłoszenie zakończone."
    if not fixes:
        return ("Nie udało się sprawdzić, czy jest poprawka." if unread
                else "Poprawki jeszcze nie ma, mail przyjdzie, gdy się pojawi.")
    fix = "oprawka (%s)" % max(fixes, key=fix_key)
    if len(fixes) < len(group):
        return "P%s jest, ale %s." % (fix, "nie wszystkie luki udało się sprawdzić" if unread else "tylko dla części luk")
    if all(RELEASE.match(place) for e in group for place in e["where"]):
        return "P%s istnieje, potrzebne jest nowe wydanie." % fix
    records = state.get("fix")
    tried = [r for r in (records.values() if isinstance(records, dict) else ())
             if isinstance(r, dict) and all_ids(group) & set(r.get("ids") or [])]
    numbers = [r["pr"] for r in tried if r.get("result") == "pr" and type(r.get("pr")) is int]
    if numbers:
        return "P%s czeka w #%d." % (fix, max(numbers))
    if any(r.get("result") == "branch" for r in tried):
        return "P%s jest gotowa, link jest w komentarzu." % fix
    if any(r.get("result") == "failed" or (r.get("result") == "error" and (r.get("attempts") or 0) >= ATTEMPTS) for r in tried):
        return "Automatyczna p%s się nie udała, trzeba ją zrobić ręcznie." % fix
    return "P%s jest już przygotowywana." % fix


def gaps_word(count):
    """`luka`, `luki` or `luk`, as Polish counts them."""
    return "luka" if count == 1 else "luki" if count % 10 in (2, 3, 4) and count % 100 not in (12, 13, 14) else "luk"


def tldr(group):
    """What the vulnerability lets an attacker do, in one or two short sentences."""
    name = "%s %s" % (group[0]["component"], group[0]["version"])
    count = vulnerabilities(group)
    threats = [t for t in THREATS if any(t in (e.get("threats") or []) for e in group)]
    if not threats:
        return ("Luka w %s." % name if count == 1 else "%d %s w %s." % (count, gaps_word(count), name)) + " Brak krótkiego opisu."
    if count == 1:
        if threats[0] == "stop":
            return "Spreparowane dane mogą wyłączyć aplikację, która używa %s." % name
        return "Atakujący może %s w aplikacji, która używa %s." % (THREATS[threats[0]][0], name)
    return "%d %s w %s. Atakujący może: %s." % (count, gaps_word(count), name, ", ".join(THREATS[t][0] for t in threats))


def details(group, run):
    """The line with the links. Without a link of the finding, the link of the run."""
    links = {}
    for entry in group:
        if entry["url"]:
            links.setdefault(entry["url"], []).append(entry)
    count = vulnerabilities(group)
    if len(links) > 1:
        shown = ["[%s](%s)" % (shown_ids(alarm_ids(entries)), url) for url, entries in list(links.items())[:5]]
        rest = len(links) - len(shown)
        return "Szczegóły: " + ", ".join(shown) + (" i %d %s" % (rest, others_word(rest)) if rest else "")
    url = next(iter(links), None) or clean_url(run)
    if count > 1:
        label = "Szczegóły %d luk" % count
    else:
        known = shown_ids(alarm_ids(group))
        label = "Szczegóły luki" + (" " + known if ID.match(known) else "")
    return "[%s](%s)" % (label, url) if url else label


def alarm_ids(group):
    return list(dict.fromkeys(i for e in group for i in e["ids"]))


def components(findings):
    """[(entries of one component and version)], the most severe first."""
    groups = {}
    for entry in findings:
        groups.setdefault((entry["component"].lower(), entry["version"]), []).append(entry)
    rank = lambda group: (min(SEVERITIES.index(e["severity"]) for e in group), group[0]["component"].lower(), group[0]["version"])
    return sorted(groups.values(), key=rank)


def severity_of(group):
    return min((e["severity"] for e in group), key=SEVERITIES.index)


def others_word(count):
    """`inny`, `inne` or `innych`, as Polish counts them."""
    return "inny" if count == 1 else "inne" if count % 10 in (2, 3, 4) and count % 100 not in (12, 13, 14) else "innych"


def title_of(findings):
    groups = components(findings)
    first = groups[0]
    others = len(groups) - 1
    one = vulnerabilities(findings) == 1
    words = WORDS[severity_of(first)]
    title = ("%s luka" % words[0] if one else "%s luki" % words[1]).strip().capitalize() + ": " + first[0]["component"]
    if others:
        title += " i %d %s" % (others, others_word(others))
    return title


def state_comment(state):
    text = json.dumps(state, sort_keys=True, separators=(",", ":"))
    if len(text) > STATE_PLAIN_LIMIT:  # base64 cannot end the comment or mention anyone either
        return "<!-- security-watch-state z:%s -->" % base64.b64encode(zlib.compress(text.encode("utf-8"), 9)).decode("ascii")
    for char in "<>@":  # as JSON escapes: nothing inside can end the comment or mention anyone
        text = text.replace(char, chr(92) + "u%04x" % ord(char))
    return "<!-- security-watch-state %s -->" % text


def body_of(state):
    """The mail of the owner. `security-watch` must stay in every text: the owner's mail filter lets those through to the inbox."""
    tail = ["<sub>security-watch · @%s</sub>" % OWNER, "", state_comment(state)]
    blocks = ["**%s**" % state["ending"], ""] if state.get("ending") else []
    head = len(blocks)
    groups = components(state["findings"])
    for number, group in enumerate(groups):
        block = ["---", ""] if number else []
        severity = severity_of(group)
        block += ["**TLDR:** " + tldr(group), "",
                  "**Severity:** " + ("nieznane" if severity == "UNKNOWN" else severity), "",
                  fix_note(group, state), "",
                  details(group, state.get("run")), ""]
        if len("\n".join(blocks + block + tail)) > BODY_LIMIT:
            blocks += ["Pozostałych komponentów (%d) nie pokazano, są w przebiegu." % (len(groups) - len(blocks) + head), ""]
            break
        blocks.append("\n".join(block))
    return "\n".join(blocks + tail) + "\n"


def read_state(body):
    """The state in the hidden comment of a body, plain JSON or `z:` compressed; raises when there is none."""
    text = STATE.findall(body)[-1]
    if text.startswith("z:"):
        text = zlib.decompress(base64.b64decode(text[2:])).decode("utf-8")
    return json.loads(text)


def state_of(issue):
    """The state of an issue that the workflow itself wrote, or None. Anyone can open an issue in a public repository."""
    if (issue.get("user") or {}).get("login") not in BOTS or "pull_request" in issue:
        return None
    if LABEL not in [label.get("name") for label in issue.get("labels") or []]:
        return None
    try:
        state = read_state(issue.get("body") or "")
        assert all(isinstance(e["ids"], list) and isinstance(e["component"], str) for e in state["findings"])
    except (IndexError, ValueError, KeyError, TypeError, AssertionError, zlib.error):
        return None
    return state


def all_ids(entries):
    return {i for entry in entries for i in entry["ids"]}


def ending(state, tag):
    """An issue seen only in the image may be gone because .trivyignore.yaml accepts it, so it must not say "fixed"."""
    several = vulnerabilities(state["findings"]) > 1
    gap = "tych luk" if several else "tej luki"
    version = clean(tag[1:] if tag.startswith("v") else tag)
    places = [p for e in state["findings"] for p in e.get("where") or []]
    if places and all(p.startswith("obraz ") for p in places):
        state_of_fix = ("Są naprawione albo czasowo zaakceptowane" if several else "Jest naprawiona albo czasowo zaakceptowana")
        return ("Koniec alarmu: security-watch nie widzi już %s w obrazie %s. %s w .trivyignore.yaml."
                % (gap, version, state_of_fix))
    return "Naprawione: security-watch nie widzi już %s w main, %s ani w obrazie %s." % (gap, clean(tag), version)


def closing_title(state):
    """The title before the issue is closed. GitHub mails about every closing and that mail has no text of ours, so the title
    says it all, with the word that the owner's mail filter looks for. A comment would be a second mail."""
    only_image = state["ending"].startswith("Koniec")
    groups = components(state["findings"])
    rest = len(groups) - 1
    return "%s: %s%s (security-watch)" % ("Koniec alarmu" if only_image else "Naprawione", groups[0][0]["component"],
                                          " i %d %s" % (rest, others_word(rest)) if rest else "")


def plan(places, complete, mode, issues, run_url="", tag=""):
    """The actions for one run. `places` is [(where, [finding])], `complete` whether every check of the run gave a result, `mode`
    `full` or `open-only`, `issues` the issues of the label as the REST API gives them."""
    current = merge([normalise(part, clean(place)) for place, findings in places for raw in findings for part in split(raw)])
    records = []
    for issue in sorted(issues, key=lambda i: (i.get("state") != "open", i.get("number", 0))):
        state = state_of(issue)
        if state is not None and not state.get("resolved"):
            records.append({"issue": issue, "state": state, "before": copy.deepcopy(state), "news": []})

    pending = list(current)
    progress = True
    while progress:  # ids learned from one finding can cover another
        progress = False
        for entry in list(pending):
            hits = [r for r in records if all_ids(r["state"]["findings"]) & set(entry["ids"])]
            if not hits:
                continue
            pending.remove(entry)
            progress = True
            known = set().union(*(all_ids(r["state"]["findings"]) for r in records))
            for number, record in enumerate(hits):
                matches = [e for e in record["state"]["findings"] if set(e["ids"]) & set(entry["ids"])]
                target = min(matches, key=lambda e: (not same_component(e, entry), e.get("version") != entry["version"]))
                if number == 0:
                    target["ids"] += [i for i in entry["ids"] if i not in known]
                if same_component(target, entry):
                    target["where"] = union(target.get("where") or [], entry["where"])
                    target["kinds"] = union(target.get("kinds") or [], entry["kinds"])
                    if not target.get("fixed") and entry["fixed"]:
                        target["fixed"] = entry["fixed"]
                        record["news"].append((target["component"], entry["fixed"], target["ids"]))
                    if entry.get("threats") and not target.get("threats"):
                        target["threats"] = entry["threats"]
                    if target.get("fixed") or not entry.get("unchecked"):
                        target.pop("unchecked", None)

    actions = []
    for record in records:
        issue, state = record["issue"], record["state"]
        number, is_open = issue["number"], issue.get("state") == "open"
        if complete and mode == "full" and not all_ids(state["findings"]) & all_ids(current):
            state["resolved"] = True
            if is_open:  # closed before the edit: a resolved state on an open issue would never be closed
                state["ending"] = ending(state, tag)
                actions.append({"type": "close", "number": number, "title": closing_title(state)})
            actions.append({"type": "edit", "number": number, "body": body_of(state)})
            continue
        if state != record["before"]:
            actions.append({"type": "edit", "number": number, "body": body_of(state)})
        if record["news"] and is_open:  # a comment on a closed issue would mail about muted findings
            fixes = {}
            for component, fixed, ids in record["news"]:
                fixes.setdefault((component, fixed), []).extend(ids)
            text = ", ".join("%s %s (%s)" % (c, f, shown_ids(list(dict.fromkeys(ids)))) for (c, f), ids in fixes.items())
            actions.append({"type": "comment", "number": number, "body": "**Jest już poprawka:** %s.\n\n<sub>security-watch</sub>\n" % text[:BODY_LIMIT]})

    if pending:
        state = {"findings": pending, "resolved": False, "run": clean_url(run_url)}
        actions.append({"type": "create", "title": title_of(pending), "body": body_of(state)})
    return actions


# --- input and output ----------------------------------------------------------------------------------------------------------

def read_reports(directory):
    reports = []
    for path in sorted(pathlib.Path(directory).rglob("*.json")):
        try:
            data = json.loads(path.read_text(encoding="utf-8"))
            assert data["check"] and data["status"] in ("clean", "findings", "error") and isinstance(data["findings"], list)
        except (OSError, ValueError, KeyError, TypeError, AssertionError):
            print("note: %s is not a result of a check" % path.name)
            continue
        reports.append(data)
    return reports


def collect(reports, refs, tag, mode):
    """Returns (places, missing): the findings by where they were seen, and the checks of this run that gave no result."""
    expected = [(check, ref) for ref in refs for check in ("nuget", "runtime")]
    if tag:
        expected.append(("image", tag))
    good = {(r["check"], r.get("ref")) for r in reports if r["status"] != "error"}
    missing = ["%s of %s" % pair for pair in expected if pair not in good]
    if not refs:
        missing.append("the list of refs")
    if mode == "full" and not tag:
        missing.append("the image scan")
    order = sorted(reports, key=lambda r: (r["check"] == "image", r.get("ref") != "main", str(r.get("ref"))))
    places = []
    for report in order:
        ref = str(report.get("ref") or "?")
        if report["check"] == "image":
            ref = "obraz " + (ref[1:] if ref.startswith("v") else ref)
        places.append((ref, [f for f in report["findings"] if isinstance(f, dict)]))
    return places, missing


def gh(arguments, text=None):
    try:
        done = subprocess.run(["gh"] + arguments, input=text, capture_output=True, text=True, encoding="utf-8", errors="replace")
    except OSError as error:
        raise ToolError("cannot run gh: %s" % error)
    if done.returncode != 0:
        raise ToolError("gh %s failed: %s" % (" ".join(arguments[:2]), done.stderr.strip()[-500:]))
    return done.stdout


def fetch_advisory(identifier):
    """The advisory with this GHSA id, or the best one with this CVE id: not withdrawn, and reviewed by GitHub if there is one."""
    if GHSA.match(identifier):
        return json.loads(gh(["api", "advisories/" + identifier]))
    found = [a for a in json.loads(gh(["api", "advisories?cve_id=" + identifier])) if not a.get("withdrawn_at")]
    if not found:
        raise LookupError("no advisory")
    return min(found, key=lambda a: a.get("type") != "reviewed")


def fetcher(findings):
    """`fetch` over the advisories of these findings, read at the same time and once each. It raises for one that was not read."""
    def read(identifier):
        try:
            return fetch_advisory(identifier)
        except Exception as error:  # noqa: BLE001
            return error

    wanted = list(dict.fromkeys(i for i in map(advisory_id, findings) if i))[:LOOKUPS]
    with ThreadPoolExecutor(8) as pool:
        known = dict(zip(wanted, pool.map(read, wanted)))

    def fetch(identifier):
        advisory = known.get(identifier, LookupError("not read in this run"))
        if isinstance(advisory, Exception):
            raise advisory
        return advisory

    return fetch


def list_issues(repo):
    """The REST list, not the search: an issue of the run before must be there."""
    url = "repos/%s/issues?labels=%s&state=all&creator=github-actions%%5Bbot%%5D&per_page=100" % (repo, LABEL)
    return [issue for page in json.loads(gh(["api", "--paginate", "--slurp", url])) for issue in page]


def apply(action, repo):
    target = ["--repo", repo]
    if action["type"] == "create":
        gh(["label", "create", LABEL, "--force", "--color", "B60205", "--description", "Alarm of the security watch"] + target)
        create = ["issue", "create", "--title", action["title"], "--label", LABEL, "--body-file", "-"] + target
        # No assignee: the assignment can send a second mail, and the mention in the body is enough.
        print(gh(create, action["body"]).strip())
    elif action["type"] == "edit":
        gh(["issue", "edit", str(action["number"]), "--body-file", "-"] + target, action["body"])
    elif action["type"] == "comment":
        gh(["issue", "comment", str(action["number"]), "--body-file", "-"] + target, action["body"])
    else:
        gh(["issue", "edit", str(action["number"]), "--title", action["title"]] + target)
        gh(["issue", "close", str(action["number"]), "--reason", "completed"] + target)


def show(action):
    print("ACTION %s%s" % (action["type"], " #%d" % action["number"] if "number" in action else ""))
    for key in ("title", "body", "comment"):
        if key in action:
            print("%s:\n%s" % (key, action[key]))


# --- self-test -----------------------------------------------------------------------------------------------------------------

def self_test():
    failures = []
    count = [0]

    def expect(name, got, want):
        count[0] += 1
        if got != want:
            failures.append("%s: got %r, want %r" % (name, got, want))

    ghsa, cve, cve2 = "GHSA-aaaa-bbbb-cccc", "CVE-2026-1111", "CVE-2026-2222"
    url = "https://github.com/advisories/" + ghsa

    def raw(ids, component="YamlDotNet", kind="nuget", fixed=None, version="18.1.0", link=url):
        return {"component": component, "version": version, "severity": "HIGH", "ids": ids, "fixed": fixed, "url": link, "kind": kind}

    def issue(body, number=1, state="open", author="github-actions[bot]"):
        return {"number": number, "state": state, "body": body, "user": {"login": author}, "labels": [{"name": LABEL}]}

    def run_plan(findings, issues=(), complete=True, mode="full"):
        return plan([("main", findings)], complete, mode, list(issues), "https://github.com/o/r/actions/runs/1", "v0.6.2")

    def types(actions):
        return [a["type"] for a in actions]

    def state_in(action):
        return read_state(action["body"])

    first = run_plan([raw([ghsa])])
    expect("new finding opens one", types(first), ["create"])
    expect("title", first[0]["title"], "Poważna luka: YamlDotNet")
    told = run_plan([dict(raw([ghsa, cve], fixed="18.1.2"), threats=["stop"])])
    expect("the whole mail", told[0]["body"].split("<!--")[0],
           "**TLDR:** Spreparowane dane mogą wyłączyć aplikację, która używa YamlDotNet 18.1.0.\n\n**Severity:** HIGH\n\n"
           "Poprawka (18.1.2) jest już przygotowywana.\n\n[Szczegóły luki %s](%s)\n\n<sub>security-watch · @MckCieply</sub>\n\n"
           % (cve, url))
    expect("one mention", first[0]["body"].count("@MckCieply"), 1)
    opened = issue(first[0]["body"])
    expect("same again does nothing", run_plan([raw([ghsa])], [opened]), [])

    both = plan([("main", [raw([ghsa, cve])]), ("obraz 0.6.2", [raw([cve], kind="image-app", fixed="18.1.2")])], True, "full", [])
    expect("two checks give one issue", types(both), ["create"])
    expect("and one entry", [(e["ids"], e["where"], e["fixed"]) for e in state_in(both[0])["findings"]],
           [([ghsa, cve], ["main", "obraz 0.6.2"], "18.1.2")])
    expect("covered by the other id", run_plan([raw([cve], kind="image-app")], [issue(both[0]["body"])]), [])

    dozens = ["CVE-2026-%d" % (5000 + n) for n in range(24)]
    many = run_plan([raw([i], component="lib%d" % n, kind="image-os") for n, i in enumerate(dozens)])
    expect("two dozen give one issue", (types(many), len(state_in(many[0])["findings"])), (["create"], 24))
    expect("many in the title", many[0]["title"].endswith(" i 23 inne"), True)
    one = run_plan([raw(dozens, component=".NET", kind="runtime", fixed="10.0.17", version="10.0.16")])
    expect("one link for a release", "\n[Szczegóły 24 luk](%s)\n" % url in one[0]["body"], True)

    next_to = run_plan([raw([ghsa]), raw([cve2], component="Other")], [opened])
    expect("new id next to a covered one", [(types(next_to)), [e["ids"] for e in state_in(next_to[0])["findings"]]],
           [["create"], [[cve2]]])

    muted = issue(first[0]["body"], state="closed")
    expect("closed by hand is muted", run_plan([raw([ghsa])], [muted]), [])
    silent = run_plan([], [muted])
    expect("closed by hand resolves silently", (types(silent), state_in(silent[0])["resolved"]), (["edit"], True))

    gone = run_plan([], [opened])
    expect("complete and clean resolves and closes", types(gone), ["close", "edit"])
    expect("the closing is one mail", gone[0], {"type": "close", "number": 1, "title": "Naprawione: YamlDotNet (security-watch)"})
    expect("the ending in the issue", gone[1]["body"].split("\n\n")[0],
           "**Naprawione: security-watch nie widzi już tej luki w main, v0.6.2 ani w obrazie 0.6.2.**")
    back = run_plan([raw([ghsa])], [issue(gone[1]["body"], state="closed")])
    expect("resolved then back again alarms", types(back), ["create"])
    expect("incomplete does not resolve", run_plan([], [opened], complete=False), [])
    expect("incomplete still opens", types(run_plan([raw([cve2])], [opened], complete=False)), ["create"])
    expect("ref mode never resolves", run_plan([], [opened], mode="open-only"), [])

    forged = issue(first[0]["body"], author="someone")
    expect("another author is ignored", types(run_plan([raw([ghsa])], [forged])), ["create"])
    expect("gh form of the bot", run_plan([raw([ghsa])], [issue(first[0]["body"], author="app/github-actions")]), [])
    unlabelled = dict(opened, labels=[])
    expect("without the label it is ignored", types(run_plan([raw([ghsa])], [unlabelled])), ["create"])

    nasty = "x --> @evil <!-- security-watch-state {} --> [a](http://e) `b` www.evil.com\n# c"
    hostile = run_plan([raw([cve, "CVE-1 @evil"], component=nasty, version="1 @evil", fixed="www.evil.com",
                            link="https://e.com/) @evil")])
    body = hostile[0]["body"]
    expect("hostile text mentions nobody", (body.count("@"), "@" in hostile[0]["title"]), (1, False))
    expect("hostile text keeps one comment", (body.count("<!--"), body.count("-->")), (1, 1))
    expect("hostile text makes no link", ("](http://" in body, "www." in body, "e.com" in body, "\n# c" in body),
           (False, False, False, False))
    expect("hostile state is valid", state_in(hostile[0])["findings"][0]["ids"], [cve])
    expect("only https", clean_url("javascript:alert(1)"), None)
    escaped = state_comment({"a": "--> @x"})
    expect("state cannot end the comment", (escaped.count("-->"), "@" in escaped, json.loads(STATE.findall(escaped)[0])),
           (1, False, {"a": "--> @x"}))

    advisory = {"cve_id": cve, "vulnerabilities": [
        {"package": {"ecosystem": "nuget", "name": "YamlDotNet"}, "vulnerable_version_range": ">= 1.0, < 17.0.1",
         "first_patched_version": "17.0.1"},
        {"package": {"ecosystem": "nuget", "name": "YamlDotNet"}, "vulnerable_version_range": ">= 18.0, < 18.1.2",
         "first_patched_version": "18.1.2"},
        {"package": {"ecosystem": "nuget", "name": "Other"}, "vulnerable_version_range": "<= 99.0",
         "first_patched_version": "99.1"}]}
    rich = enrich(raw([ghsa]), lambda _: advisory)
    expect("range of several", (rich["ids"], rich["fixed"]), ([ghsa, cve], "18.1.2"))
    expect("ranges", [in_range("1.10.0", "< 1.9"), in_range("1.0.0", "= 1.0"), in_range("2.0.0-rc.1", "< 2.0.0"),
                      in_range("4.3.2", "<= 4.3.2"), in_range("1.0", "nonsense")], [False, True, True, True, False])

    def broken(_):
        raise ToolError("rate limit")

    worse = dict(raw([cve2], link=url), severity="MEDIUM")
    expect("one block per component", run_plan([raw([ghsa]), worse])[0]["body"].count("TLDR"), 1)
    failed = run_plan([enrich(raw([ghsa]), broken)])
    expect("failed enrichment still alarms", (types(failed), state_in(failed[0])["findings"][0]["fixed"]), (["create"], None))

    learned = run_plan([rich], [opened])
    expect("fix becoming known comments once", types(learned), ["edit", "comment"])
    expect("fix comment", learned[1]["body"], "**Jest już poprawka:** YamlDotNet 18.1.2 (%s).\n\n<sub>security-watch</sub>\n" % cve)
    expect("more ids are added", state_in(learned[0])["findings"][0]["ids"], [ghsa, cve])
    expect("and not again", run_plan([rich], [issue(learned[0]["body"])]), [])
    expect("no comment on a muted one", types(run_plan([rich], [muted])), ["edit"])

    extra = state_in(first[0])
    extra["fix"] = {"pr": 5}
    kept = run_plan([rich], [issue(body_of(extra))])
    expect("unknown keys survive", state_in(kept[0]).get("fix"), {"pr": 5})

    fixes = {"0123456789abcdef": {"result": "pr", "attempts": 1, "pr": 12, "ids": [ghsa, cve]},
             "fedcba9876543210": {"result": "error", "attempts": 2, "pr": None, "ids": [cve2]}}
    tried = dict(state_in(first[0]), fix=fixes)
    learnt = run_plan([rich], [issue(body_of(tried))])
    expect("the fix record survives a rewrite", state_in(learnt[0]).get("fix"), fixes)
    resolved = run_plan([], [issue(body_of(tried))])
    expect("the fix record survives resolving", state_in(resolved[1]).get("fix"), fixes)

    nameless = run_plan([raw([], component=".NET", kind="runtime", fixed="10.0.17")])
    expect("a finding without ids alarms once", run_plan([raw([], component=".NET", kind="runtime", fixed="10.0.17")],
                                                         [issue(nameless[0]["body"])]), [])

    def report(check, ref, status="clean"):
        return {"check": check, "ref": ref, "status": status, "findings": []}

    whole = [report(c, r) for c in ("nuget", "runtime") for r in ("main", "v1")] + [report("image", "v1")]
    expect("complete", collect(whole, ["main", "v1"], "v1", "full")[1], [])
    expect("missing result", collect(whole[1:], ["main", "v1"], "v1", "full")[1], ["nuget of main"])
    expect("error result", collect(whole[:-1] + [report("image", "v1", "error")], ["main", "v1"], "v1", "full")[1], ["image of v1"])
    expect("no refs", bool(collect([], [], "", "open-only")[1]), True)
    def net(ids):
        return raw(ids, component=".NET", kind="runtime", version="10.0.12", fixed="10.0.16")

    three = ["CVE-2026-3001", "CVE-2026-3002", "CVE-2026-3003"]
    known = issue(run_plan([net(three[:1])])[0]["body"])
    rest = run_plan([net(three)], [known])
    expect("a shared CVE does not silence a release", (types(rest), [e["ids"] for a in rest for e in state_in(a)["findings"]]),
           (["create"], [[three[1]], [three[2]]]))
    block = run_plan([net(three)])[0]["body"]
    expect("one block for the release", (block.count("TLDR"), "3 luki w .NET 10.0.12." in block), (1, True))
    bare = run_plan([net([])])
    expect("a release without ids is one entry", len(state_in(bare[0])["findings"]), 1)

    def package(n):
        return {"component": "libpackage%d-t64" % n, "version": "3.0.13-0ubuntu3.%d" % n, "severity": "HIGH",
                "ids": ["CVE-2026-%d" % (100000 + 7 * n)], "fixed": "3.0.13-0ubuntu3.%d" % (n + 1), "kind": "image-os",
                "url": "https://avd.aquasec.com/nvd/cve-2026-%d" % (100000 + 7 * n)}

    for label, findings in (("300 packages", [package(n) for n in range(300)]),
                            ("300 CVEs of a release", [net(["CVE-2026-%d" % (100000 + 7 * n) for n in range(300)])])):
        big = run_plan(findings)[0]["body"]
        expect(label + " fit", len(big) <= 65536, True)
        expect(label + " are all kept", len(state_in({"body": big})["findings"]), 300)
        expect(label + " stay silent", run_plan(findings, [issue(big)]), [])
        grown = dict(state_in({"body": big}), fix={"pr": 5})
        expect(label + " keep unknown keys", state_in({"body": body_of(grown)}).get("fix"), {"pr": 5})

    unread = enrich(raw([ghsa]), broken)
    no_fix = enrich(raw([ghsa]), lambda _: {"cve_id": cve, "vulnerabilities": [
        {"package": {"ecosystem": "nuget", "name": "YamlDotNet"}, "vulnerable_version_range": "<= 18.1.0",
         "first_patched_version": None}]})
    other = enrich(raw([ghsa]), lambda _: {"cve_id": cve, "vulnerabilities": []})
    unsure = "Nie udało się sprawdzić, czy jest poprawka."
    failed_body = run_plan([unread])[0]["body"]
    expect("failed lookup says so", unsure in failed_body, True)
    expect("no matching range says so", unsure in run_plan([other])[0]["body"], True)
    expect("read without a fix", "Poprawki jeszcze nie ma" in run_plan([no_fix])[0]["body"], True)
    read_later = run_plan([no_fix], [issue(failed_body)])
    expect("corrected silently", (types(read_later), "Poprawki jeszcze nie ma" in read_later[0]["body"]), (["edit"], True))
    expect("still unread is silent", run_plan([unread], [issue(failed_body)]), [])
    expect("fix found later", types(run_plan([rich], [issue(failed_body)])), ["edit", "comment"])

    titles = []

    def closing(places):
        opened_here = issue(plan(places, True, "full", [], "", "v0.6.2")[0]["body"])
        done = plan([], True, "full", [opened_here], "", "v0.6.2")
        titles.append(done[0]["title"])
        return state_in(done[1])["ending"]

    image_one = raw([cve], kind="image-os", component="libc6")
    image_two = raw([cve2], kind="image-os", component="libssl")
    expect("image only, one", closing([("obraz 0.6.2", [image_one])]),
           "Koniec alarmu: security-watch nie widzi już tej luki w obrazie 0.6.2. "
           "Jest naprawiona albo czasowo zaakceptowana w .trivyignore.yaml.")
    expect("image only, two", closing([("obraz 0.6.2", [image_one, image_two])]),
           "Koniec alarmu: security-watch nie widzi już tych luk w obrazie 0.6.2. "
           "Są naprawione albo czasowo zaakceptowane w .trivyignore.yaml.")
    expect("seen elsewhere too", closing([("main", [raw([ghsa])]), ("obraz 0.6.2", [image_one])]),
           "Naprawione: security-watch nie widzi już tych luk w main, v0.6.2 ani w obrazie 0.6.2.")

    expect("closing titles", titles, ["Koniec alarmu: libc6 (security-watch)", "Koniec alarmu: libc6 i 1 inny (security-watch)",
                                      "Naprawione: libc6 i 1 inny (security-watch)"])
    single, double = run_plan([raw([ghsa])])[0]["body"], run_plan([raw([ghsa]), raw([cve2], component="Other")])[0]["body"]
    expect("parted", (single.count("---\n"), double.count("\n\n---\n\n")), (0, 1))

    def note(places, fixed="18.1.2", **state):
        built = plan([(p, [raw([ghsa], fixed=fixed)]) for p in places], True, "full", [])[0]
        return body_of(dict(state_in(built), **state)).split("\n\n")[2]

    def tried(result, pr=None, ids=(ghsa,), attempts=1):
        return {"0123456789abcdef": {"result": result, "attempts": attempts, "pr": pr, "ids": list(ids)}}

    expect("on main it is being prepared", note(["main", "v0.6.2"]), "Poprawka (18.1.2) jest już przygotowywana.")
    expect("only in a release", note(["v0.6.2", "obraz 0.6.2"]), "Poprawka (18.1.2) istnieje, potrzebne jest nowe wydanie.")
    expect("no fix", note(["main"], None), "Poprawki jeszcze nie ma, mail przyjdzie, gdy się pojawi.")
    expect("pull request", note(["main"], fix=tried("pr", 7)), "Poprawka (18.1.2) czeka w #7.")
    expect("branch", note(["main"], fix=tried("branch")), "Poprawka (18.1.2) jest gotowa, link jest w komentarzu.")
    expect("failed fix", note(["main"], fix=tried("failed")),
           "Automatyczna poprawka (18.1.2) się nie udała, trzeba ją zrobić ręcznie.")
    expect("a broken tool is tried again", note(["main"], fix=tried("error")), "Poprawka (18.1.2) jest już przygotowywana.")
    expect("until the last attempt", note(["main"], fix=tried("error", attempts=ATTEMPTS)),
           "Automatyczna poprawka (18.1.2) się nie udała, trzeba ją zrobić ręcznie.")
    expect("a fix of something else", note(["main"], fix=tried("pr", 7, [cve2])), "Poprawka (18.1.2) jest już przygotowywana.")
    expect("resolved", note(["main"], resolved=True), "Zgłoszenie zakończone.")
    several = run_plan([raw([ghsa], fixed="18.1.2"), raw([cve2])])[0]
    expect("a fix for a part", "Poprawka (18.1.2) jest, ale tylko dla części luk." in several["body"], True)
    expect("two in one component", (several["title"], "2 luki w YamlDotNet 18.1.0. Brak krótkiego opisu." in several["body"]),
           ("Poważne luki: YamlDotNet", True))
    expect("counted", [gaps_word(n) for n in (1, 2, 5, 12, 22, 84)], ["luka", "luki", "luk", "luk", "luki", "luki"])
    nothing = run_plan([dict(raw([ghsa]), severity="UNKNOWN")])[0]
    expect("unknown severity", (nothing["title"], "**Severity:** nieznane\n" in nothing["body"]), ("Luka: YamlDotNet", True))

    def bug(vector="", cwe="", summary="", description=""):
        return threat_of({"cvss": {"vector_string": vector}, "cwes": [{"cwe_id": cwe}], "summary": summary, "description": description})

    v3 = "CVSS:3.1/AV:N/AC:L/PR:N/UI:N/S:U/C:%s/I:%s/A:%s"
    expect("only the availability", bug(v3 % ("N", "N", "H"), "CWE-416", "Remote Code Execution"), "stop")
    expect("the summary before the type", bug(v3 % ("H", "H", "N"), "CWE-416", "Security Feature Bypass"), "bypass")
    expect("the type", bug(v3 % ("H", "H", "H"), "CWE-94"), "code")
    expect("only the confidentiality", bug(v3 % ("H", "N", "N")), "leak")
    expect("version 4 of the vector", threat_of({"cvss": {"vector_string": None}, "cvss_severities": {"cvss_v4": {
        "vector_string": "CVSS:4.0/AV:N/AC:L/AT:N/PR:N/UI:N/VC:N/VI:N/VA:H/SC:N/SI:N/SA:N"}}}), "stop")
    expect("the description last", bug(v3 % ("H", "H", "H"), "CWE-1", "x", "resulting in a privilege escalation"), "rights")
    expect("a vague type leaves it to the description", bug(v3 % ("H", "H", "H"), "CWE-184", "x", "resulting in a privilege escalation"),
           "rights")
    expect("nothing known", (bug(), threat_of({})), (None, None))
    repeated = [n for _, _, numbers in THREATS.values() for n in numbers.split()]
    expect("a type means one thing", len(repeated), len(set(repeated)))

    release = [describe(f, lambda i: {"severity": "medium" if i == three[0] else "critical", "summary": "Denial of Service"
                                      if i == three[0] else "Remote Code Execution"}) for f in split(net(three[:2]))]
    mixed = run_plan(release)[0]
    expect("a release by its advisories", (mixed["title"], mixed["body"].split("\n\n")[:2]),
           ("Krytyczne luki: .NET", ["**TLDR:** 2 luki w .NET 10.0.12. Atakujący może: uruchomić własny kod, wyłączyć aplikację.",
                                     "**Severity:** CRITICAL"]))
    expect("an assumed severity is not shown", describe(net(three[:1]), broken)["severity"], "UNKNOWN")
    expect("a severity from the check stays", describe(raw([ghsa]), broken)["severity"], "HIGH")
    later = run_plan([dict(raw([ghsa]), threats=["leak"])], [opened])
    expect("a description that comes later is silent", (types(later), "odczytać cudze dane" in later[0]["body"]), (["edit"], True))
    apart = run_plan([raw([ghsa]), raw([cve2], link="https://e.com/2")])[0]["body"]
    expect("links of several", "\nSzczegóły: [%s](%s), [%s](https://e.com/2)\n" % (ghsa, url, cve2) in apart, True)
    expect("the run when there is no link", "[Szczegóły luki %s](https://github.com/o/r/actions/runs/1)" % ghsa
           in run_plan([raw([ghsa], link=None)])[0]["body"], True)
    expect("an unknown threat is dropped", "threats" in normalise(dict(raw([ghsa]), threats=["@evil"]), "main"), False)

    for failure in failures:
        print("FAIL " + failure)
    print("self-test: %s (%d checks)" % ("failed" if failures else "ok", count[0]))
    return 1 if failures else 0


def main(argv):
    for stream in (sys.stdout, sys.stderr):
        stream.reconfigure(encoding="utf-8", errors="replace")
    if argv == ["--self-test"]:
        return self_test()
    dry = "--dry-run" in argv
    argv = [a for a in argv if a != "--dry-run"]
    if len(argv) != 1:
        print("usage: security-alarm.py <dir> [--dry-run] | --self-test", file=sys.stderr)
        return 2
    # Every failure is status 2: status 1 is the self-test's alone.
    try:
        repo = os.environ["GITHUB_REPOSITORY"]
        refs = json.loads(os.environ.get("REFS") or "[]")
        tag = os.environ.get("TAG", "")
        mode = "full" if os.environ.get("ALARM_MODE") == "full" else "open-only"
        places, missing = collect(read_reports(argv[0]), refs, tag, mode)
        places = [(place, [part for f in findings for part in split(f)]) for place, findings in places]
        fetch = fetcher([f for _, findings in places for f in findings])
        places = [(place, [describe(enrich(f, fetch), fetch) for f in findings]) for place, findings in places]
        actions = plan(places, not missing, mode, list_issues(repo), os.environ.get("RUN_URL", ""), tag)
        for action in actions:
            if dry:
                show(action)
            else:
                print("%s %s" % (action["type"], action.get("number", action.get("title", ""))))
                apply(action, repo)
        if not actions:
            print("ok: nothing to do")
        if missing:
            print("ERROR: no result from: %s. Nothing was resolved." % ", ".join(missing))
            return 2
    except Exception as error:  # noqa: BLE001
        print("ERROR: %s: %s" % (type(error).__name__, error))
        return 2
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
