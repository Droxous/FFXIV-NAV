#!/usr/bin/env python3
"""Makes the files of a release from the latest.zip that the GitHub build made.

Usage: tools/release-files.py latest.zip notes.md folder
"""
import hashlib
import json
import shutil
import sys
import zipfile
from pathlib import Path
from time import time

# Always the newest release, so the address in Dalamud's settings never changes.
DOWNLOAD = "https://github.com/Droxous/FFXIV-NAV/releases/latest/download/latest.zip"

if __name__ == "__main__":
    archive, notes, folder = Path(sys.argv[1]), Path(sys.argv[2]), Path(sys.argv[3])
    folder.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(archive) as file:
        manifest = json.loads(file.read("TirelessNavigation.json").decode("utf-8-sig"))
    entry = {
        **manifest,
        "Changelog": notes.read_text(encoding="utf-8").strip(),
        "LastUpdate": str(int(time())),
        "DownloadLinkInstall": DOWNLOAD,
        "DownloadLinkUpdate": DOWNLOAD,
        "DownloadLinkTesting": DOWNLOAD,
        "IsHide": False,
        "IsTestingExclusive": False,
        "DownloadCount": 0,
    }
    shutil.copyfile(archive, folder / "latest.zip")
    shutil.copyfile(Path(__file__).parent.parent / "icon_dalamud.png", folder / "icon.png")
    (folder / "latest.zip.sha256").write_text(f"{hashlib.sha256(archive.read_bytes()).hexdigest()}  latest.zip\n")
    (folder / "repo.json").write_text(json.dumps([entry], indent=2, ensure_ascii=False), encoding="utf-8")
