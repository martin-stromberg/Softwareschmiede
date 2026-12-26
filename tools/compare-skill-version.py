#!/usr/bin/env python3
"""Vergleicht die Repo-Fassung des Skills mit der hoheitlichen Benutzerverzeichnis-Fassung."""

from __future__ import annotations

import hashlib
import sys
from datetime import datetime
from pathlib import Path

USER_SKILL = Path("~/.agents/skills/softwareschmiede-scm-events/SKILL.md").expanduser()
REPO_ROOT = Path(__file__).resolve().parents[1]
REPO_SKILL = REPO_ROOT / "skills" / "softwareschmiede-scm-events" / "SKILL.md"


def sha256(path: Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest()


def format_mtime(path: Path) -> str:
    return datetime.fromtimestamp(path.stat().st_mtime).astimezone().isoformat(timespec="seconds")


def main() -> int:
    if not USER_SKILL.is_file():
        print(f"FEHLER: Benutzerverzeichnis-Fassung fehlt: {USER_SKILL}", file=sys.stderr)
        return 2

    if not REPO_SKILL.is_file():
        print(f"DIVERGENT: Repo-Fassung fehlt: {REPO_SKILL}")
        print(f"Benutzerverzeichnis-Fassung vorhanden: {USER_SKILL}")
        print("Hoheitlich ist die Benutzerverzeichnis-Fassung; die Repo-Fassung ist nachzuziehen.")
        return 1

    user_hash = sha256(USER_SKILL)
    repo_hash = sha256(REPO_SKILL)

    if user_hash == repo_hash:
        print("IDENTISCH: Benutzerverzeichnis- und Repo-Fassung sind byte-identisch.")
        print(f"SHA256: {user_hash}")
        print(f"Benutzerverzeichnis: {USER_SKILL}")
        print(f"Repo: {REPO_SKILL}")
        return 0

    user_mtime = USER_SKILL.stat().st_mtime
    repo_mtime = REPO_SKILL.stat().st_mtime

    print("DIVERGENT: Benutzerverzeichnis- und Repo-Fassung unterscheiden sich.")
    print(f"Benutzerverzeichnis: {USER_SKILL}")
    print(f"  SHA256: {user_hash}")
    print(f"  mtime:  {format_mtime(USER_SKILL)}")
    print(f"Repo: {REPO_SKILL}")
    print(f"  SHA256: {repo_hash}")
    print(f"  mtime:  {format_mtime(REPO_SKILL)}")

    if user_mtime > repo_mtime:
        print("Neuer laut mtime: Benutzerverzeichnis-Fassung.")
    elif repo_mtime > user_mtime:
        print("Neuer laut mtime: Repo-Fassung.")
    else:
        print("Neuer laut mtime: nicht eindeutig (gleiche mtime).")

    print("Richtungsregel V4: Bei Konflikt gewinnt immer die Benutzerverzeichnis-Fassung.")
    return 1


if __name__ == "__main__":
    sys.exit(main())
