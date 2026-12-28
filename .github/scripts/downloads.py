"""Point every download link in the READMEs at the newest release of its system, Windows and Android apart.
File names in commands and the versions between <!--windows--> or <!--android--> and <!--/--> follow.

    gh api "repos/$GITHUB_REPOSITORY/releases?per_page=100" | python3 .github/scripts/downloads.py
    python3 .github/scripts/downloads.py --check     every README has all five links, and shows one version for each system
"""
import json
import re
import sys
from pathlib import Path

BASE = "https://github.com/basiliemami1-art/nava-player/releases/download/"
SYSTEMS = {
    "windows": ("v", ["NavaPlayer-Setup-{}.exe", "NavaPlayer-Portable-{}.zip"]),
    "android": ("android-v", ["Nava-Android-{}-arm64-v8a.apk", "Nava-Android-{}-armeabi-v7a.apk", "Nava-Android-{}-x86_64.apk"]),
}
VERSION = r"([0-9]+\.[0-9]+\.[0-9]+)"


def link(tag, name):
    """A pattern for one file's link in any version. The version stands twice, and both must agree."""
    before, after = name.split("{}")
    return re.escape(BASE + tag) + VERSION + "/" + re.escape(before) + r"\1" + re.escape(after)


def shown(system):
    """The version as a reader sees it, in Latin or in Persian digits."""
    return re.compile(rf"(<!--{system}-->)([0-9.\u06f0-\u06f9\u066b]+)(?=<!--/-->)")


def latin(version):
    return version.translate({0x6F0 + i: str(i) for i in range(10)} | {0x66B: "."})


def persian(version):
    return version.translate({48 + i: 0x6F0 + i for i in range(10)} | {46: 0x66B})


def newest(releases, tag, names):
    """The highest version whose files are all there. GitHub's "latest" is always the Windows one, so it can't be asked."""
    found = []
    for release in releases:
        version = re.fullmatch(re.escape(tag) + VERSION, release["tag_name"])
        if not version or release["draft"] or release["prerelease"]:
            continue
        ready = {a["name"] for a in release["assets"] if a["state"] == "uploaded" and a["size"]}
        if all(n.format(version[1]) in ready for n in names):
            found.append(tuple(map(int, version[1].split("."))))
    return ".".join(map(str, max(found))) if found else None


def rewrite(text, releases):
    for system, (tag, names) in SYSTEMS.items():
        version = newest(releases, tag, names)
        if not version:
            raise SystemExit(f"No complete {system} release")
        for name in names:
            text = re.sub(link(tag, name), f"{BASE}{tag}{version}/{name.format(version)}", text)
            text = re.sub(re.escape(name).replace(r"\{\}", VERSION), name.format(version), text)
        text = shown(system).sub(lambda m: m[1] + (version if m[2].isascii() else persian(version)), text)
    return text


def check(path, text):
    for system, (tag, names) in SYSTEMS.items():
        if path in ANDROID_ONLY and system != "android":
            continue
        links = [set(re.findall(link(tag, name), text)) for name in names]
        seen = {latin(m[2]) for m in shown(system).finditer(text)} | {v for name in names for v in re.findall(re.escape(name).replace(r"\{\}", VERSION), text)}
        if any(len(v) != 1 for v in links) or len(set().union(seen, *links)) != 1:
            raise SystemExit(f"{path}: expected one {system} version in all its links and texts, found {links} {seen}")


ANDROID_ONLY = [Path("docs/ANDROID.md"), Path("docs/ANDROID.fa.md")]

if __name__ == "__main__":
    pages = [Path("README.md"), *sorted(Path("docs/lang").glob("*.md")), *ANDROID_ONLY]
    releases = None if "--check" in sys.argv else json.load(sys.stdin)
    for page in pages:
        old = page.read_text(encoding="utf-8")
        new = rewrite(old, releases) if releases else old
        check(page, new)
        if new != old:
            page.write_text(new, encoding="utf-8", newline="\n")
            print("updated", page)
