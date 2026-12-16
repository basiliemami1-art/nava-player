"""Refresh only named download links after both stable artifacts are available."""
import json
import re
import sys
from pathlib import Path

release = json.load(sys.stdin)
tag = release["tag_name"]
if release["draft"] or release["prerelease"] or not re.fullmatch(r"v[0-9]+\.[0-9]+\.[0-9]+", tag):
    raise SystemExit("Expected a public stable release")
base = "https://github.com/basiliemami1-art/nava-player/releases/download/"
assets = {a["name"]: a for a in release["assets"]}
files = [Path("README.md"), *Path("docs/lang").glob("*.md")]
pages = {p: p.read_bytes() for p in files}
for kind, ext in [("Setup", "exe"), ("Portable", "zip")]:
    name = f"NavaPlayer-{kind}-{tag[1:]}.{ext}"
    url = f"{base}{tag}/{name}"
    asset = assets[name]
    if asset["state"] != "uploaded" or not asset["size"] or asset["browser_download_url"] != url:
        raise SystemExit(f"Invalid release asset {name}")
    pattern = re.escape(base) + rf"v([0-9]+\.[0-9]+\.[0-9]+)/NavaPlayer-{kind}-\1\.{ext}"
    for path, data in pages.items():
        pages[path], count = re.subn(pattern.encode(), url.encode(), data)
        if count < 1:
            raise SystemExit(f"No {kind} link in {path}")
for path, data in pages.items():
    if data != path.read_bytes():
        path.write_bytes(data)
