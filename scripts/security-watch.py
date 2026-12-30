#!/usr/bin/env python3
"""Looks for new security advisories that touch the .NET side of Auth-Core: the standard library only; needs dotnet, docker and the network.

Usage:  python scripts/security-watch.py nuget <dir>      (NuGet packages of the checkout at <dir>, direct and transitive)
        python scripts/security-watch.py runtime <dir>    (the .NET runtime inside the pinned base image of the Dockerfile)
        python scripts/security-watch.py image <trivy.json>  (the report of `trivy image --format json`, run without --exit-code)
        python scripts/security-watch.py --self-test      (the pure functions on small inline samples, no network)
Exit status 0 when nothing is found (one ok line), 1 when something is found (one line per finding), 2 when a tool or the network
failed, so that an error is never mistaken for "clean". The workflow .github/workflows/security-watch.yml runs this every 2 hours
(issue #41). `--json <file>` after nuget, runtime or image also writes {"check", "status": "clean|findings|error", "findings": [...]}
(and "ref", from the variable REF, when it is set), also on an error. scripts/security-alarm.py turns those files into a GitHub
issue, which is the alarm; a failed run means that a check itself broke.

What it does:
  nuget    runs `dotnet restore Auth-Core.slnx` (it must succeed even when a package is vulnerable), then
           `dotnet list Auth-Core.slnx package --vulnerable --include-transitive --no-restore --format json` (without --no-restore the
           list command restores again and fails on the warnings that vulnerable packages raise), and reports every vulnerable
           package: project, package id, resolved version, severity, advisory URL.
  runtime  reads the `aspnet` base image (with its digest) from src/Auth.Server/Dockerfile, takes the runtime version from the
           ASPNET_VERSION variable of the image config (`docker buildx imagetools inspect`, linux/amd64), then reads Microsoft's
           release metadata of that channel and reports every release newer than the pinned runtime whose `security` is true, with
           its version, date and CVE ids. A newer release without a security fix is only a note.
  image    reads the JSON report of Trivy and reports every vulnerability in it: target, package, version, severity, id, fixed version.
           Trivy exits 1 for findings and for its own errors alike, so the workflow runs it without --exit-code.
"""
import json
import os
import pathlib
import re
import subprocess
import sys
import urllib.request

SOLUTION = "Auth-Core.slnx"
DOCKERFILE = "src/Auth.Server/Dockerfile"
METADATA_URL = "https://dotnetcli.blob.core.windows.net/dotnet/release-metadata/{channel}/releases.json"
ASPNET_FROM = re.compile(r"^\s*FROM\s+(?:--platform=\S+\s+)?(mcr\.microsoft\.com/dotnet/aspnet:\S+@sha256:[0-9a-f]{64})", re.IGNORECASE)
VERSION = re.compile(r"^\d+(\.\d+)*$")
GHSA = re.compile(r"GHSA(?:-[0-9a-z]{4}){3}", re.IGNORECASE)


class ToolError(Exception):
    """A tool or the network failed: the exit status is 2."""


def version_key(text):
    """`10.0.16` as (10, 0, 16), so that 10.0.9 sorts before 10.0.16. A preview or other suffix is not a release and raises."""
    if not VERSION.match(text):
        raise ValueError("not a plain version: " + repr(text))
    return tuple(int(part) for part in text.split("."))


def aspnet_image(dockerfile_text):
    """The reference (name:tag@sha256:digest) of the first `FROM` of the aspnet image, or None."""
    for line in dockerfile_text.splitlines():
        m = ASPNET_FROM.match(line)
        if m:
            return m.group(1)
    return None


def channel_of(version):
    """`10.0.16` gives the channel `10.0`."""
    return ".".join(str(p) for p in version_key(version)[:2])


def runtime_version(image):
    """The ASPNET_VERSION of an image config, for `imagetools inspect --format {{json .Image}}`: a dict per platform for an index,
    or one config for a single image. Returns None when there is none."""
    config = image.get("linux/amd64", image) if isinstance(image, dict) else None
    if not isinstance(config, dict):
        return None
    for entry in (config.get("config") or {}).get("Env") or []:
        if entry.startswith("ASPNET_VERSION="):
            return entry.split("=", 1)[1]
    return None


def newer_security_releases(releases, pinned):
    """Returns (security, notes): the releases newer than `pinned` with security true, and the other newer ones, each as
    (version, date, [cve ids]) sorted from the newest."""
    base = version_key(pinned)
    security, notes = [], []
    for release in releases:
        try:
            number = release["release-version"]
            if version_key(number) <= base:
                continue
        except (KeyError, ValueError):
            continue  # a preview or a malformed entry is not a release to alarm on
        cves = [c.get("cve-id", "?") for c in release.get("cve-list") or []]
        item = (number, release.get("release-date", "?"), cves)
        (security if release.get("security") is True else notes).append(item)
    key = lambda item: version_key(item[0])
    return sorted(security, key=key, reverse=True), sorted(notes, key=key, reverse=True)


def vulnerable_packages(listing):
    """Flattens the JSON of `dotnet list package --vulnerable --format json` into (project, id, version, severity, url) rows.
    Raises ToolError when the JSON carries an error problem (dotnet then prints no packages at all)."""
    for problem in listing.get("problems") or []:
        if problem.get("level") == "error":
            raise ToolError("dotnet list: " + problem.get("text", "unknown error"))
    rows = []
    for project in listing.get("projects") or []:
        name = project.get("path", "?")
        for framework in project.get("frameworks") or []:
            for kind in ("topLevelPackages", "transitivePackages"):
                for package in framework.get(kind) or []:
                    for vuln in package.get("vulnerabilities") or []:
                        rows.append((name, package.get("id", "?"), package.get("resolvedVersion", "?"),
                                     vuln.get("severity", "?"), vuln.get("advisoryurl", "?")))
    return sorted(set(rows))


def cve_text(cves, limit=100):
    """`CVE-A, CVE-B` for a short list, the first `limit` and a count for a long one (a release can fix two dozen)."""
    if not cves:
        return "security issues"
    if len(cves) <= limit:
        return ", ".join(cves)
    return "%s and %d more" % (", ".join(cves[:limit]), len(cves) - limit)


def finding(check, component, version, severity, ids, fixed, url, kind):
    severity = str(severity or "UNKNOWN").upper()
    return {"check": check, "component": component, "version": version, "severity": "MEDIUM" if severity == "MODERATE" else severity,
            "ids": ids, "fixed": fixed, "url": url, "kind": kind}


def nuget_findings(rows):
    """The rows of vulnerable_packages as findings, one per package, version and advisory however many projects use it.
    NuGet names no fixed version."""
    found = {}
    for _, package, version, severity, url in rows:
        ids = GHSA.findall(url or "")[-1:]
        found[(package, version, url)] = finding("nuget", package, version, severity, ids, None, url, "nuget")
    return [found[key] for key in sorted(found)]


def runtime_findings(security, pinned, urls):
    """One finding per newer security release. Microsoft's metadata gives no severity per release; it is reported as HIGH."""
    return [finding("runtime", ".NET", pinned, "HIGH", [c for c in cves if c != "?"], number, urls.get(number), "runtime")
            for number, _, cves in security]


def image_findings(report):
    """Returns (lines, findings) from the JSON of `trivy image --format json`. Anything that is not such a report raises ToolError."""
    if not isinstance(report, dict) or "SchemaVersion" not in report:
        raise ToolError("not a Trivy JSON report")
    found = {}
    for result in report.get("Results") or []:
        kind = "image-os" if result.get("Class") == "os-pkgs" else "image-app"
        for vuln in result.get("Vulnerabilities") or []:
            ids = [vuln.get("VulnerabilityID", "?")] + [i for i in vuln.get("VendorIDs") or [] if GHSA.fullmatch(i)]
            item = finding("image", vuln.get("PkgName", "?"), vuln.get("InstalledVersion", "?"), vuln.get("Severity"),
                           list(dict.fromkeys(ids)), vuln.get("FixedVersion") or None, vuln.get("PrimaryURL"), kind)
            line = "VULNERABLE %s: %s %s, %s, %s, fixed in %s" % (result.get("Target", "?"), item["component"], item["version"],
                                                                  item["severity"], ids[0], item["fixed"] or "none")
            found[line] = item
    return sorted(found), [found[line] for line in sorted(found)]


def check_image(path):
    try:
        report = json.loads(pathlib.Path(path).read_text(encoding="utf-8"))
    except (OSError, ValueError) as error:
        raise ToolError("cannot read the Trivy report %s: %s" % (path, error))
    lines, findings = image_findings(report)
    return lines, "ok: Trivy found nothing to report in the image", findings


def write_json(path, check, status, findings, ref=None):
    data = {"check": check, "status": status, "findings": findings}
    if ref:
        data["ref"] = ref
    pathlib.Path(path).write_text(json.dumps(data, indent=2) + "\n", encoding="utf-8")


def run(command, cwd=None):
    try:
        done = subprocess.run(command, cwd=cwd, capture_output=True, text=True, encoding="utf-8", errors="replace",
                              env=dict(os.environ, DOTNET_CLI_UI_LANGUAGE="en", DOTNET_NOLOGO="1"))
    except OSError as error:
        raise ToolError("cannot run %s: %s" % (command[0], error))
    return done


def check_nuget(directory):
    root = pathlib.Path(directory)
    if not (root / SOLUTION).is_file():
        raise ToolError("no %s in %s" % (SOLUTION, directory))
    restore = run(["dotnet", "restore", SOLUTION, "-p:TreatWarningsAsErrors=false"], cwd=root)
    if restore.returncode != 0:
        raise ToolError("dotnet restore failed:\n" + (restore.stdout + restore.stderr)[-2000:])
    listing = run(["dotnet", "list", SOLUTION, "package", "--vulnerable", "--include-transitive", "--no-restore",
                   "--format", "json"], cwd=root)
    try:
        data = json.loads(listing.stdout)
    except ValueError:
        raise ToolError("dotnet list gave no JSON (exit %d):\n%s" % (listing.returncode, (listing.stdout + listing.stderr)[-2000:]))
    if listing.returncode != 0 and not data.get("problems"):
        raise ToolError("dotnet list failed (exit %d)" % listing.returncode)
    rows = vulnerable_packages(data)
    prefix = str(root.resolve()).replace("\\", "/").rstrip("/") + "/"
    lines = []
    for project, package, version, severity, url in rows:
        lines.append("VULNERABLE %s: %s %s, %s, %s" % (project.replace("\\", "/").replace(prefix, ""), package, version, severity, url))
    return lines, "ok: no vulnerable NuGet package (direct or transitive) in " + SOLUTION, nuget_findings(rows)


def fetch_json(url):
    try:
        with urllib.request.urlopen(url, timeout=60) as response:
            return json.load(response)
    except (OSError, ValueError) as error:
        raise ToolError("cannot read %s: %s" % (url, error))


def check_runtime(directory):
    dockerfile = pathlib.Path(directory) / DOCKERFILE
    try:
        text = dockerfile.read_text(encoding="utf-8")
    except OSError as error:
        raise ToolError("cannot read %s: %s" % (dockerfile, error))
    image = aspnet_image(text)
    if image is None:
        raise ToolError("no pinned aspnet base image (name:tag@sha256:...) in " + str(dockerfile))
    inspect = run(["docker", "buildx", "imagetools", "inspect", image, "--format", "{{json .Image}}"])
    if inspect.returncode != 0:
        raise ToolError("imagetools inspect failed for %s:\n%s" % (image, inspect.stderr[-2000:]))
    try:
        pinned = runtime_version(json.loads(inspect.stdout))
    except ValueError:
        raise ToolError("imagetools inspect gave no JSON for " + image)
    if pinned is None:
        raise ToolError("no ASPNET_VERSION in the config of " + image)
    channel = channel_of(pinned)
    metadata = fetch_json(METADATA_URL.format(channel=channel))
    security, notes = newer_security_releases(metadata.get("releases") or [], pinned)
    for number, date, cves in notes:
        print("note: .NET %s (%s) is newer than the pinned %s but has no security fix" % (number, date, pinned))
    name = image.split("@")[0]
    lines = ["%s runs %s, but .NET %s (%s) fixes %s" % (name, pinned, number, date, cve_text(cves)) for number, date, cves in security]
    urls = {r.get("release-version"): r.get("release-notes") or METADATA_URL.format(channel=channel) for r in metadata.get("releases") or []}
    ok_line = "ok: the pinned runtime %s is the newest with a security fix in channel %s" % (pinned, channel)
    return lines, ok_line, runtime_findings(security, pinned, urls)


def self_test():
    failures = []

    def expect(name, got, want):
        if got != want:
            failures.append("%s: got %r, want %r" % (name, got, want))

    expect("numeric order", version_key("10.0.9") < version_key("10.0.16"), True)
    expect("string order is wrong", "10.0.9" < "10.0.16", False)
    expect("channel", channel_of("10.0.16"), "10.0")
    try:
        version_key("10.0.0-preview.1")
        failures.append("a preview version was accepted")
    except ValueError:
        pass

    dockerfile = "FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:" + "a" * 64 + " AS build\n" \
                 "FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled@sha256:" + "b" * 64 + " AS runtime\n"
    expect("dockerfile", aspnet_image(dockerfile), "mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled@sha256:" + "b" * 64)
    expect("dockerfile without digest", aspnet_image("FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime\n"), None)
    expect("dockerfile without aspnet", aspnet_image("FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:" + "a" * 64 + "\n"), None)

    env = {"config": {"Env": ["PATH=/bin", "ASPNET_VERSION=10.0.16"]}}
    expect("version of an index", runtime_version({"linux/arm64": {"config": {"Env": ["ASPNET_VERSION=1.0.0"]}}, "linux/amd64": env}), "10.0.16")
    expect("version of one image", runtime_version(env), "10.0.16")
    expect("no version", runtime_version({"config": {"Env": ["PATH=/bin"]}}), None)

    releases = [
        {"release-version": "10.0.16", "release-date": "2026-12-08", "security": True,
         "cve-list": [{"cve-id": "CVE-2026-128145"}, {"cve-id": "CVE-2026-133289"}]},
        {"release-version": "10.0.9", "release-date": "2026-06-09", "security": True, "cve-list": [{"cve-id": "CVE-OLD"}]},
        {"release-version": "10.0.10", "release-date": "2026-07-01", "security": True, "cve-list": []},
        {"release-version": "10.0.17", "release-date": "2026-12-20", "security": False, "cve-list": []},
        {"release-version": "10.0.0-preview.1", "release-date": "2025-05-01", "security": True, "cve-list": []},
    ]
    security, notes = newer_security_releases(releases, "10.0.9")
    expect("security after 10.0.9", [r[0] for r in security], ["10.0.16", "10.0.10"])
    expect("cves", security[0][2], ["CVE-2026-128145", "CVE-2026-133289"])
    expect("note", [r[0] for r in notes], ["10.0.17"])
    expect("cve text", cve_text(["A"] * 8, 2), "A, A and 6 more")
    expect("cve text empty", cve_text([]), "security issues")
    expect("pinned is current", newer_security_releases(releases, "10.0.16")[0], [])

    listing = {"projects": [{"path": "C:/x/src/A.csproj", "frameworks": [{"framework": "net10.0", "topLevelPackages": [
        {"id": "P", "resolvedVersion": "1.0.0", "vulnerabilities": [{"severity": "High", "advisoryurl": "https://u/1"}]}],
        "transitivePackages": [{"id": "Q", "resolvedVersion": "2.0.0", "vulnerabilities": [{"severity": "Low", "advisoryurl": "https://u/2"}]}]}]},
        {"path": "C:/x/src/B.csproj"}]}
    expect("packages", vulnerable_packages(listing), [("C:/x/src/A.csproj", "P", "1.0.0", "High", "https://u/1"),
                                                      ("C:/x/src/A.csproj", "Q", "2.0.0", "Low", "https://u/2")])
    expect("clean listing", vulnerable_packages({"projects": [{"path": "x"}]}), [])
    try:
        vulnerable_packages({"problems": [{"text": "Restore failed.", "level": "error"}]})
        failures.append("a dotnet error problem was read as clean")
    except ToolError:
        pass

    rows = [("A.csproj", "P", "1.0.0", "Moderate", "https://github.com/advisories/GHSA-aaaa-bbbb-cccc"),
            ("B.csproj", "P", "1.0.0", "Moderate", "https://github.com/advisories/GHSA-aaaa-bbbb-cccc")]
    expect("one finding over projects", [(f["component"], f["severity"], f["ids"], f["fixed"]) for f in nuget_findings(rows)],
           [("P", "MEDIUM", ["GHSA-aaaa-bbbb-cccc"], None)])
    expect("one finding per runtime release", [(f["component"], f["version"], f["fixed"], f["ids"]) for f in
                                               runtime_findings(security, "10.0.9", {})],
           [(".NET", "10.0.9", "10.0.16", ["CVE-2026-128145", "CVE-2026-133289"]), (".NET", "10.0.9", "10.0.10", [])])
    report = {"SchemaVersion": 2, "Results": [
        {"Target": "os", "Class": "os-pkgs", "Vulnerabilities": [{"VulnerabilityID": "CVE-1", "PkgName": "libc6", "InstalledVersion": "2.39",
                                                                  "FixedVersion": "2.40", "Severity": "HIGH"}]},
        {"Target": "app", "Class": "lang-pkgs", "Vulnerabilities": [{"VulnerabilityID": "CVE-2", "PkgName": "P", "InstalledVersion": "1.0",
                                                                     "Severity": "CRITICAL"}]},
        {"Target": "empty", "Class": "lang-pkgs"}]}
    expect("trivy kinds", sorted((f["component"], f["kind"], f["fixed"]) for f in image_findings(report)[1]),
           [("P", "image-app", None), ("libc6", "image-os", "2.40")])
    expect("clean trivy", image_findings({"SchemaVersion": 2}), ([], []))
    for bad in ({}, []):
        try:
            image_findings(bad)
            failures.append("%r was read as a clean Trivy report" % (bad,))
        except ToolError:
            pass

    for failure in failures:
        print("FAIL " + failure)
    print("self-test: %s" % ("failed" if failures else "ok"))
    return 1 if failures else 0


def main(argv):
    if argv == ["--self-test"]:
        return self_test()
    checks = {"nuget": check_nuget, "runtime": check_runtime, "image": check_image}
    out = None
    if len(argv) == 4 and argv[2] == "--json":
        argv, out = argv[:2], argv[3]
    if len(argv) != 2 or argv[0] not in checks:
        print("usage: security-watch.py nuget <dir> | runtime <dir> | image <trivy.json> [--json <file>] | --self-test", file=sys.stderr)
        return 2
    lines, findings = [], []
    # Every failure is status 2, also an unexpected one: the workflow lets status 1 pass, and a crash exits 1 by itself.
    try:
        lines, ok_line, findings = checks[argv[0]](argv[1])
        status, code = ("findings", 1) if lines else ("clean", 0)
        for line in lines or [ok_line]:
            print(line)
    except ToolError as error:
        status, code = "error", 2
        print("ERROR: %s" % error)
    except Exception as error:  # noqa: BLE001
        status, code = "error", 2
        print("ERROR: unexpected %s: %s" % (type(error).__name__, error))
    if out:
        write_json(out, argv[0], status, findings, os.environ.get("REF"))
    return code


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
