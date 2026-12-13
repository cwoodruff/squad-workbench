#!/usr/bin/env python3
"""Redact Copilot SDK event fixtures before they are committed, then scan them.

Usage:
    python3 -I redact.py [--check] [--account NAME ...] PATH [PATH ...]

PATH is a fixture file or a directory. In a directory the script takes every
*.json, *.jsonl and *.txt file (not README.md or this script).

Without --check the files are redacted in place and then scanned. With --check
they are only scanned. The exit code is 0 only when the scan is clean. The
output gives counts per rule and per file, never the redacted text, so it can
be pasted into a pull request.

How it works: the script parses every JSON value and walks EVERY string (and
every object key) in it. It does not trust field names to find secrets. Field
names are used only as an extra check on top of the value patterns.

Account names to look for come from --account, from the REDACT_ACCOUNT_NAMES
environment variable (comma separated) and, always, from the local user name
and host name. They are matched case-insensitively and never printed.

Standard library only. Run it with `python3 -I` from any directory.
"""

from __future__ import annotations

import argparse
import collections
import getpass
import json
import os
import re
import socket
import sys
from pathlib import Path

# ---------------------------------------------------------------------------
# Placeholders
# ---------------------------------------------------------------------------

SYSTEM_PROMPT_PLACEHOLDER = "<system prompt removed: {n} characters>"
QUOTA_PLACEHOLDER = "<removed: Copilot plan and quota data>"
PLAN_PLACEHOLDER = "<removed: Copilot plan data>"
LOCAL_PATH_PLACEHOLDER = "<local-path>"
ACCOUNT_PLACEHOLDER = "<account>"
TOKEN_PLACEHOLDER = "<token removed>"

# Generated UUID placeholders live in the 0001 namespace. The 0000 namespace
# holds the hand-picked ones from the first capture (root session ...0000,
# member owner sessions ...0001/...0002, agent IDs ...00a1/...00a2).
UUID_PLACEHOLDER = "00000000-0000-0000-0001-{n:012x}"

PLACEHOLDER_RE = re.compile(
    r"^(?:"
    r"00000000-0000-0000-000[01]-[0-9a-f]{12}"
    r"|[A-Za-z]+_REDACTED(?:_\d+)?"
    r"|GHREQ_REDACTED_\d+"
    r"|<[^<>]{1,80}>"
    r")$"
)

# ---------------------------------------------------------------------------
# Patterns
# ---------------------------------------------------------------------------

UUID_RE = re.compile(r"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}")
UUID_PLACEHOLDER_RE = re.compile(r"^00000000-0000-0000-000[01]-[0-9a-f]{12}$")
# GitHub service request IDs, for example ABCD:1234:5678AB:9ABCDE:675A1B2C.
GH_REQUEST_ID_RE = re.compile(r"\b[0-9A-F]{3,8}(?::[0-9A-F]{3,12}){3,5}\b")
MSG_ID_RE = re.compile(r"\bmsg_(?!REDACTED\b|REDACTED_\d+\b)[A-Za-z0-9]{6,}")
REQ_ID_RE = re.compile(r"\breq_(?!REDACTED\b|REDACTED_\d+\b)[A-Za-z0-9]{6,}")
TOOLU_ID_RE = re.compile(r"\btoolu_(?!REDACTED_\d+\b)[A-Za-z0-9]{6,}")
CALL_ID_RE = re.compile(r"\bcall_(?!REDACTED_\d+\b)[A-Za-z0-9]{16,}")
TOKEN_RE = re.compile(r"\b(?:gh[pousr]_[A-Za-z0-9]{8,}|github_pat_[A-Za-z0-9_]{8,})")
LOCAL_PATH_RE = re.compile(r"(?:/private)?/(?:Users|var/folders|home)/[^\s\"'<>()\[\]{},;]*")

# Fields that hold request, provider, service or interaction IDs. The value
# patterns above already catch the formats seen so far; these names make sure a
# new format under a known name is not missed.
ID_KEYS = {
    "providercallid", "request_id", "requestid", "github_request_id",
    "githubrequestid", "servicerequestid", "x-request-id", "xrequestid",
    "x-github-request-id", "apicallid", "model_call_id", "modelcallid",
    "usageid", "interactionid", "sourcesessionid",
}

# Objects removed whole, because every value in them is account data.
REMOVE_KEYS = {
    "quotasnapshots": QUOTA_PLACEHOLDER,
    "aicreditsstatus": PLAN_PLACEHOLDER,
}

SYSTEM_EVENT_TYPE = "system.message"
# Objects that describe the system prompt piece by piece (session.usage_checkpoint
# promptCacheBreakState). Every string in them (segment names, hashes) is removed;
# numbers such as token counts are kept.
SYSTEM_PROMPT_CONTAINERS = {"system_segments"}
SEGMENT_PLACEHOLDER = "<removed: system prompt segment>"
SYSTEM_SHORT_LIMIT = 64      # strings longer than this in a system.message event are prompt text
SYSTEM_MAX_STRING = 4000     # the scan fails on any longer string in a system.message event

# Text that must never appear in a committed fixture (checked on the raw file
# and on every decoded string and key).
MARKERS_CASE_SENSITIVE = [
    "<environment_context>",
    "git_commit_trailer",
    "<skill>",
    "You are GitHub Copilot",
    "premium_interactions",
    "/Users/",
    "/private/",
    "/var/folders",
    "github_pat_",
]
MARKERS_CASE_INSENSITIVE = ["entitlement"]
TOKEN_PREFIX_RE = re.compile(r"\bgh[pousr]_")

DATA_SUFFIXES = {".json", ".jsonl", ".txt"}


# ---------------------------------------------------------------------------
# Redaction
# ---------------------------------------------------------------------------

class Redactor:
    def __init__(self, accounts: list[str]):
        self.accounts = [a for a in accounts if a]
        self.account_res = [re.compile(re.escape(a), re.IGNORECASE) for a in self.accounts]
        self.maps: dict[str, dict[str, str]] = collections.defaultdict(dict)
        self.counts: collections.Counter = collections.Counter()

    def _mapped(self, kind: str, value: str, fmt: str) -> str:
        table = self.maps[kind]
        if value not in table:
            table[value] = fmt.format(n=len(table) + 1)
        return table[value]

    def _uuid(self, m: re.Match) -> str:
        v = m.group(0)
        if UUID_PLACEHOLDER_RE.match(v):
            return v
        self.counts["uuid"] += 1
        return self._mapped("uuid", v.lower(), UUID_PLACEHOLDER)

    def _sub(self, kind: str, regex: re.Pattern, fmt: str, s: str) -> str:
        def repl(m: re.Match) -> str:
            self.counts[kind] += 1
            return self._mapped(kind, m.group(0), fmt)
        return regex.sub(repl, s)

    def string(self, s: str, key: str | None, in_system: bool) -> str:
        # 1. System prompt text: everything but short labels in a system.message
        #    event, and every string that describes a system prompt segment.
        old = re.match(r"^<system prompt removed[^>]*?(\d+) characters>$", s)
        if old:
            return SYSTEM_PROMPT_PLACEHOLDER.format(n=old.group(1))
        if in_system == "segments":
            if s != SEGMENT_PLACEHOLDER:
                self.counts["system-prompt-segment"] += 1
            return SEGMENT_PLACEHOLDER
        if in_system and not PLACEHOLDER_RE.match(s):
            if key in ("content", "text", "prompt") or len(s) > SYSTEM_SHORT_LIMIT:
                self.counts["system-prompt"] += 1
                return SYSTEM_PROMPT_PLACEHOLDER.format(n=len(s))

        # 2. Tokens, local paths, account names (anywhere in the string).
        s, n = TOKEN_RE.subn(TOKEN_PLACEHOLDER, s)
        self.counts["token"] += n
        s, n = LOCAL_PATH_RE.subn(LOCAL_PATH_PLACEHOLDER, s)
        self.counts["local-path"] += n
        for r in self.account_res:
            s, n = r.subn(ACCOUNT_PLACEHOLDER, s)
            self.counts["account"] += n

        # 3. IDs by value pattern, consistent across all files.
        s = UUID_RE.sub(self._uuid, s)
        s = self._sub("github-request-id", GH_REQUEST_ID_RE, "GHREQ_REDACTED_{n:02d}", s)
        s = self._sub("msg-id", MSG_ID_RE, "msg_REDACTED_{n:02d}", s)
        s = self._sub("req-id", REQ_ID_RE, "req_REDACTED_{n:02d}", s)
        s = self._sub("toolu-id", TOOLU_ID_RE, "toolu_REDACTED_{n:02d}", s)
        s = self._sub("call-id", CALL_ID_RE, "call_REDACTED_{n:02d}", s)

        # 4. IDs by field name, whatever their format.
        if key is not None and key.lower() in ID_KEYS and s and not PLACEHOLDER_RE.match(s):
            self.counts["id-by-field"] += 1
            s = self._mapped("id-by-field", s, "<redacted-id-{n:02d}>")
        return s

    def value(self, v, key: str | None = None, in_system: bool = False):
        if isinstance(v, dict):
            if v.get("eventType") == SYSTEM_EVENT_TYPE or v.get("type") == SYSTEM_EVENT_TYPE:
                in_system = True
            out = {}
            for k, item in v.items():
                nk = self.string(k, None, False)
                rk = k.lower()
                if rk in REMOVE_KEYS:
                    if item != REMOVE_KEYS[rk]:
                        self.counts[rk] += 1
                    out[nk] = REMOVE_KEYS[rk]
                    continue
                out[nk] = self.value(item, k, "segments" if rk in SYSTEM_PROMPT_CONTAINERS else in_system)
            return out
        if isinstance(v, list):
            return [self.value(item, key, in_system) for item in v]
        if isinstance(v, str):
            return self.string(v, key, in_system)
        return v


# ---------------------------------------------------------------------------
# File handling
# ---------------------------------------------------------------------------

def read_text(path: Path) -> str:
    return path.read_text(encoding="utf-8-sig")


def load(path: Path):
    text = read_text(path)
    if path.suffix == ".jsonl":
        return "jsonl", [json.loads(line) for line in text.splitlines() if line.strip()]
    if path.suffix == ".json":
        return "json", json.loads(text)
    return "text", text


def dump(path: Path, kind: str, data) -> None:
    if kind == "jsonl":
        text = "".join(json.dumps(o, ensure_ascii=False, separators=(",", ":")) + "\n" for o in data)
    elif kind == "json":
        text = json.dumps(data, ensure_ascii=False, indent=2) + "\n"
    else:
        text = data
    path.write_text(text, encoding="utf-8", newline="\n")


def redact_file(path: Path, r: Redactor) -> None:
    kind, data = load(path)
    if kind == "jsonl":
        data = [r.value(o) for o in data]
    elif kind == "json":
        data = r.value(data)
    else:
        data = r.string(data, None, False)
    dump(path, kind, data)


# ---------------------------------------------------------------------------
# Scan
# ---------------------------------------------------------------------------

def scan_file(path: Path, accounts: list[str]) -> collections.Counter:
    found: collections.Counter = collections.Counter()
    raw = read_text(path)
    kind, data = load(path)

    def check_text(s: str, where: str) -> None:
        for m in MARKERS_CASE_SENSITIVE:
            if m in s:
                found[f"marker:{m}"] += 1
        low = s.lower()
        for m in MARKERS_CASE_INSENSITIVE:
            if m in low:
                found[f"marker:{m}"] += 1
        if TOKEN_PREFIX_RE.search(s):
            found["token-prefix"] += 1
        for i, a in enumerate(accounts):
            if a.lower() in low:
                found[f"account-name-{i + 1}"] += 1
        if where == "value":
            for u in UUID_RE.findall(s):
                if not UUID_PLACEHOLDER_RE.match(u):
                    found["unredacted-uuid"] += 1
            for rx, name in ((GH_REQUEST_ID_RE, "github-request-id"), (MSG_ID_RE, "msg-id"),
                             (REQ_ID_RE, "req-id"), (TOOLU_ID_RE, "toolu-id"), (CALL_ID_RE, "call-id")):
                found[name] += len(rx.findall(s))

    check_text(raw, "raw")

    def walk(v, key, in_system):
        if isinstance(v, dict):
            if v.get("eventType") == SYSTEM_EVENT_TYPE or v.get("type") == SYSTEM_EVENT_TYPE:
                in_system = True
            for k, item in v.items():
                check_text(k, "value")
                if k.lower() == "quotasnapshots" and contains_number(item):
                    found["quotaSnapshots-with-numbers"] += 1
                if k.lower() in REMOVE_KEYS and item != REMOVE_KEYS[k.lower()]:
                    found[f"not-removed:{k}"] += 1
                walk(item, k, "segments" if k.lower() in SYSTEM_PROMPT_CONTAINERS else in_system)
        elif isinstance(v, list):
            for item in v:
                walk(item, key, in_system)
        elif isinstance(v, str):
            check_text(v, "value")
            if in_system == "segments" and v != SEGMENT_PLACEHOLDER:
                found["system-prompt-segment-kept"] += 1
            elif in_system:
                if len(v) > SYSTEM_MAX_STRING:
                    found["system-message-string-over-4000"] += 1
                if len(v) > SYSTEM_SHORT_LIMIT and not PLACEHOLDER_RE.match(v):
                    found["system-message-text-kept"] += 1
            if key is not None and key.lower() in ID_KEYS and v and not PLACEHOLDER_RE.match(v):
                found[f"id-field:{key}"] += 1

    if kind == "jsonl":
        for o in data:
            walk(o, None, False)
    elif kind == "json":
        walk(data, None, False)
    else:
        walk(data, None, False)
    return +found


def contains_number(v) -> bool:
    if isinstance(v, bool):
        return False
    if isinstance(v, (int, float)):
        return True
    if isinstance(v, dict):
        return any(contains_number(x) for x in v.values())
    if isinstance(v, list):
        return any(contains_number(x) for x in v)
    if isinstance(v, str):
        return bool(re.search(r"\d", v)) and v not in REMOVE_KEYS.values()
    return False


# ---------------------------------------------------------------------------

def collect(paths: list[str]) -> list[Path]:
    files: list[Path] = []
    for p in map(Path, paths):
        if p.is_dir():
            files.extend(sorted(f for f in p.iterdir()
                                if f.is_file() and f.suffix in DATA_SUFFIXES))
        elif p.is_file():
            files.append(p)
        else:
            sys.exit(f"redact.py: no such file or directory: {p}")
    return files


def account_names(extra: list[str]) -> list[str]:
    names = list(extra)
    names += [n.strip() for n in os.environ.get("REDACT_ACCOUNT_NAMES", "").split(",") if n.strip()]
    for get in (getpass.getuser, lambda: socket.gethostname().split(".")[0]):
        try:
            names.append(get())
        except Exception:
            pass
    # Very short names would match ordinary words; require 4 characters.
    seen, out = set(), []
    for n in names:
        if len(n) >= 4 and n.lower() not in seen:
            seen.add(n.lower())
            out.append(n)
    return out


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("paths", nargs="+")
    ap.add_argument("--check", action="store_true", help="scan only, change nothing")
    ap.add_argument("--account", action="append", default=[], help="account name to remove and scan for")
    args = ap.parse_args()

    files = collect(args.paths)
    accounts = account_names(args.account)

    if not args.check:
        r = Redactor(accounts)
        for f in files:
            redact_file(f, r)
        print("redacted (replacements by rule):")
        for k, n in sorted(r.counts.items()):
            if n:
                print(f"  {k}: {n}")
        print("distinct values replaced:", {k: len(v) for k, v in sorted(r.maps.items())})

    print(f"scan: {len(files)} files, {len(accounts)} account names, "
          f"{len(MARKERS_CASE_SENSITIVE) + len(MARKERS_CASE_INSENSITIVE)} markers")
    failed = False
    for f in files:
        found = scan_file(f, accounts)
        status = "FAIL" if found else "clean"
        print(f"  {f.name}: {status}" + ("" if not found else " " + json.dumps(dict(sorted(found.items())))))
        failed |= bool(found)
    print("RESULT:", "FAIL" if failed else "PASS")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
