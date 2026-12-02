#!/usr/bin/env python3
"""Generate release notes from commits since the previous version tag."""

import re
import subprocess
import sys
from pathlib import Path

from release_version import normalize_version


COMMIT_HEADER = re.compile(
    r"^(?P<type>[A-Za-z][A-Za-z0-9-]*)(?:\((?P<scope>[^()\r\n]+)\))?(?P<breaking>!)?:\s+(?P<subject>.+)$"
)
BREAKING_FOOTER = re.compile(r"(?im)^BREAKING CHANGE(?:S)?:")
SECTIONS = (
    "Breaking Changes",
    "Features",
    "Bug Fixes",
    "Performance",
    "Documentation",
    "Other Changes",
)
TYPE_SECTIONS = {
    "feat": "Features",
    "fix": "Bug Fixes",
    "perf": "Performance",
    "docs": "Documentation",
}


def git_output(*arguments: str) -> str:
    return subprocess.run(
        ["git", *arguments],
        check=True,
        capture_output=True,
        text=True,
        encoding="utf-8",
    ).stdout


def previous_version_tag(current_tag: str, target_commit: str) -> str | None:
    candidates = []
    for candidate in git_output("tag", "--list").splitlines():
        if candidate == current_tag:
            continue
        try:
            normalize_version(candidate)
        except ValueError:
            continue

        ancestor = subprocess.run(
            ["git", "merge-base", "--is-ancestor", candidate, target_commit],
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
            check=False,
        )
        if ancestor.returncode == 0:
            distance = int(git_output("rev-list", "--count", f"{candidate}..{target_commit}"))
            if distance:
                candidates.append((distance, candidate))

    return min(candidates)[1] if candidates else None


def commit_entries(revision_range: str) -> list[tuple[str, str, str]]:
    log = git_output(
        "log",
        "--no-merges",
        "--format=%H%x1f%s%x1f%b%x1e",
        revision_range,
    )
    entries = []
    for record in log.split("\x1e"):
        if not record.strip():
            continue
        fields = record.lstrip("\r\n").split("\x1f", 2)
        if len(fields) == 3:
            entries.append((fields[0], fields[1], fields[2]))
    return entries


def generate_changelog(current_tag: str, output_path: Path) -> None:
    normalize_version(current_tag)
    target_commit = git_output("rev-parse", f"{current_tag}^{{commit}}").strip()
    previous_tag = previous_version_tag(current_tag, target_commit)
    revision_range = f"{previous_tag}..{current_tag}" if previous_tag else current_tag
    entries = commit_entries(revision_range)

    sections = {section: [] for section in SECTIONS}
    for commit_hash, subject, body in entries:
        match = COMMIT_HEADER.match(subject)
        is_breaking = bool(
            (match and match.group("breaking")) or BREAKING_FOOTER.search(body)
        )
        if is_breaking:
            section = "Breaking Changes"
        elif match:
            section = TYPE_SECTIONS.get(match.group("type").lower(), "Other Changes")
        else:
            section = "Other Changes"
        sections[section].append(f"- {subject} ({commit_hash[:7]})")

    notes = ["## What's Changed"]
    if previous_tag:
        notes.append(f"\nCommits since `{previous_tag}`:")
    else:
        notes.append("\nCommits included in this release:")
    for section in SECTIONS:
        if sections[section]:
            notes.extend((f"\n### {section}", *sections[section]))
    if not entries:
        notes.append("\n_No commits found since the previous version tag._")

    output_path.write_text("\n".join(notes) + "\n", encoding="utf-8")


if __name__ == "__main__":
    if len(sys.argv) != 3:
        raise SystemExit("Usage: generate_changelog.py RELEASE_TAG OUTPUT_PATH")
    try:
        generate_changelog(sys.argv[1], Path(sys.argv[2]))
    except (OSError, subprocess.CalledProcessError, ValueError) as error:
        print(error, file=sys.stderr)
        raise SystemExit(1) from error
