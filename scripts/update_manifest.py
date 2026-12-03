#!/usr/bin/env python3
"""Add a released VOE Downloader package to a Jellyfin plugin manifest."""

import hashlib
import json
import re
import sys
from pathlib import Path
from urllib.parse import quote

from release_version import normalize_version


PLUGIN = {
    "guid": "d604b54d-6b83-4e95-a6b8-b2cc4a8b183a",
    "name": "VOE Downloader",
    "description": "Download videos from VOE sources into your Jellyfin library.",
    "overview": "Add VOE URLs to a download queue and save their videos on the Jellyfin server.",
    "owner": "XmlmXmlmX",
    "category": "General",
    "imageUrl": "https://raw.githubusercontent.com/XmlmXmlmX/jellyfin-plugin-voe-dl/refs/heads/master/assets/voe-downloader-gallery.svg",
    "targetAbi": "10.11.0.0",
}


def fail(message: str) -> None:
    print(message, file=sys.stderr)
    raise SystemExit(1)


def package_checksum(package: Path) -> str:
    digest = hashlib.md5(usedforsecurity=False)
    with package.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def update_manifest(
    manifest_path: Path,
    release_path: Path,
    package_path: Path,
    repository: str | None = None,
) -> None:
    release = json.loads(release_path.read_text(encoding="utf-8"))
    package_name = package_path.name
    release_assets = {
        asset["name"]: asset for asset in release.get("assets", [])
    }
    asset = release_assets.get(package_name)
    if asset is None:
        fail(f"Release asset {package_name!r} is not present in the release metadata.")

    try:
        tag_name = release["tagName"]
        version = normalize_version(tag_name)
    except ValueError as error:
        fail(str(error))

    source_url = (
        asset.get("browserDownloadUrl")
        or asset.get("browser_download_url")
        or asset.get("downloadUrl")
        or asset.get("download_url")
    )
    if not source_url and repository and re.fullmatch(r"[^/]+/[^/]+", repository):
        source_url = (
            f"https://github.com/{repository}/releases/download/"
            f"{quote(tag_name, safe='')}/{quote(package_name, safe='')}"
        )
    if not source_url:
        fail(f"Release asset {package_name!r} has no browser download URL.")

    release_body = (release.get("body") or "").strip()
    timestamp = release.get("publishedAt")
    if not timestamp:
        fail("The release has no publishedAt timestamp.")

    version_entry = {
        "version": version,
        "changelog": release_body or f"Release {version}.",
        "targetAbi": PLUGIN["targetAbi"],
        "sourceUrl": source_url,
        "checksum": package_checksum(package_path),
        "timestamp": timestamp,
    }

    if manifest_path.exists():
        manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    else:
        manifest = []
    if not isinstance(manifest, list):
        fail("The manifest root must be a JSON array.")

    plugin_entry = next(
        (
            entry
            for entry in manifest
            if isinstance(entry, dict)
            and entry.get("guid", "").lower() == PLUGIN["guid"]
        ),
        None,
    )
    if plugin_entry is None:
        plugin_entry = {**PLUGIN, "versions": []}
        manifest.append(plugin_entry)
    else:
        plugin_entry.update(PLUGIN)
        if not isinstance(plugin_entry.get("versions"), list):
            fail("The VOE Downloader manifest entry has an invalid versions list.")

    versions = [
        item
        for item in plugin_entry["versions"]
        if item.get("version") != version
    ]
    versions.append(version_entry)
    versions.sort(key=lambda item: item.get("timestamp", ""), reverse=True)
    plugin_entry["versions"] = versions

    manifest_path.parent.mkdir(parents=True, exist_ok=True)
    manifest_path.write_text(
        json.dumps(manifest, indent=2, ensure_ascii=False) + "\n",
        encoding="utf-8",
    )


if __name__ == "__main__":
    if len(sys.argv) not in (4, 5):
        fail("Usage: update_manifest.py MANIFEST RELEASE_JSON ZIP_PACKAGE [OWNER/REPOSITORY]")
    repository = sys.argv[4] if len(sys.argv) == 5 else None
    update_manifest(
        Path(sys.argv[1]),
        Path(sys.argv[2]),
        Path(sys.argv[3]),
        repository,
    )
