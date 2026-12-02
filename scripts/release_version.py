#!/usr/bin/env python3
"""Normalize a GitHub release tag to a four-part assembly version."""

import re
import sys


def normalize_version(tag: str) -> str:
    version = tag.strip()
    if version[:1].lower() == "v":
        version = version[1:]
    if re.fullmatch(r"\d+(?:\.\d+){2}", version):
        version += ".0"
    if not re.fullmatch(r"\d+(?:\.\d+){3}", version):
        raise ValueError(f"Release tag {tag!r} must be vMAJOR.MINOR.PATCH or a four-part version.")
    if any(int(part) > 65534 for part in version.split(".")):
        raise ValueError(f"Release tag {tag!r} contains a version component above 65534.")
    return version


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise SystemExit("Usage: release_version.py RELEASE_TAG")
    try:
        print(normalize_version(sys.argv[1]))
    except ValueError as error:
        print(error, file=sys.stderr)
        raise SystemExit(1) from error
