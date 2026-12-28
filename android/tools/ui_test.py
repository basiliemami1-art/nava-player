"""Opens the real app on a phone or emulator (Android 13 or newer) and walks through it in English and in Persian.

    python3 android/tools/ui_test.py <app.apk> [folder for pictures] [serial] [part]     parts: start fa en play (all of them if none is named)

Starts it fresh, passes the welcome, opens all five pages in both languages, looks for words of the other language on them,
plays a sound, turns the phone, and reads the log for crashes and freezes. The app's data on that phone is erased, so an installed copy
is only touched when it is the debug build under test. Needs adb and nothing but Python.
"""
import io
import math
import os
import re
import shutil
import struct
import subprocess
import sys
import time
import wave
import xml.etree.ElementTree as Xml
from pathlib import Path

from check_texts import read_all, TWINS

APP, ACTIVITY = "io.github.basiliemami1_art.nava", "nava.player.MainActivity"
PAGES = [("خانه", "Home"), ("کتابخانه", "Library"), ("موسیقی", "Music"), ("تلویزیون", "Live TV"), ("تنظیمات", "Settings")]
PERSIAN = re.compile(r"[\u0600-\u06ff]")
# seen in both languages: languages in their own words, the app's name in the greeting, names of files and channels
SHARED = re.compile(r"^(فارسی|English|Nava|نوا|.*nava-test.*)$")

sdk = os.environ.get("ANDROID_HOME") or os.environ.get("ANDROID_SDK_ROOT")
ADB = shutil.which("adb") or str(Path(sdk or ".") / "platform-tools" / ("adb.exe" if os.name == "nt" else "adb"))
apk, out = sys.argv[1], Path(sys.argv[2] if len(sys.argv) > 2 else "ui-test")
serial = ["-s", sys.argv[3]] if len(sys.argv) > 3 else []
parts = sys.argv[4:] or ["start", "fa", "en", "play"]
results = []


def adb(*args, seconds=120):
    return subprocess.run([ADB, *serial, *args], stdin=subprocess.DEVNULL, capture_output=True, timeout=seconds).stdout


def sh(command):
    return adb("shell", command).decode("utf-8", "replace")


def say(what, ok, more=""):
    results.append(bool(ok))
    print("PASS" if ok else "FAIL", what, more, flush=True)


def centre(node):
    x1, y1, x2, y2 = map(int, re.findall(r"-?\d+", node.get("bounds")))
    return (x1 + x2) // 2, (y1 + y2) // 2


def clear_away(all_nodes):
    """Closes the system's message that another app, such as the launcher of a slow emulator, isn't responding: it covers Nava.
    The same message about Nava is closed too, and main() reports it from the log."""
    close = next((n for n in all_nodes if n.get("resource-id") == "android:id/aerr_close"), None)
    if close is None:
        return False
    print("    closed the message:", next((n.get("text") for n in all_nodes if n.get("resource-id") == "android:id/alertTitle"), "?"), flush=True)
    sh("input tap %d %d" % centre(close))
    time.sleep(1.5)
    return True


def nodes():
    """What the screen says: (text or description, centre)."""
    for _ in range(5):
        raw = adb("exec-out", "uiautomator dump /dev/tty 2>/dev/null").decode("utf-8", "replace")
        end = raw.rfind("</hierarchy>")
        if end > 0:
            found, all_nodes = [], list(Xml.fromstring(raw[raw.index("<?xml"):end + 12]).iter("node"))
            if clear_away(all_nodes):
                continue
            for n in all_nodes:
                if n.get("package") != APP:
                    continue
                found += [(w.strip(), centre(n)) for w in (n.get("text"), n.get("content-desc")) if w and w.strip()]
            return found
        time.sleep(1)
    return []


def wait_for(*words, seconds=30):
    limit = time.time() + seconds
    while time.time() < limit:
        seen = nodes()
        for w in words:
            for text, place in seen:
                if text == w:
                    return place
        time.sleep(.5)


def press(*words, seconds=30):
    place = wait_for(*words, seconds=seconds)
    if place:
        sh("input tap %d %d" % place)
        time.sleep(1.2)
    return bool(place)


def picture(name):
    png = adb("exec-out", "screencap -p")
    (out / f"{name}.png").write_bytes(png)


def start():
    sh(f"am start -W -n {APP}/{ACTIVITY}")


def crashes():
    log = adb("logcat", "-d", "-b", "crash").decode("utf-8", "replace")
    return [line for line in log.splitlines() if APP in line or "FATAL EXCEPTION" in line]


def freezes():
    """Nava itself did not answer for five seconds. The system writes this down whether or not it shows a message."""
    log = adb("logcat", "-d", "-b", "events", "-s", "am_anr").decode("utf-8", "replace")
    return [line for line in log.splitlines() if APP in line]


def tone(seconds=20):
    """A quiet sound to play, made here."""
    raw = io.BytesIO()
    with wave.open(raw, "wb") as w:
        w.setnchannels(1), w.setsampwidth(2), w.setframerate(16000)
        w.writeframes(b"".join(struct.pack("<h", int(3000 * math.sin(i * .17))) for i in range(16000 * seconds)))
    return raw.getvalue()


def playing():
    x = sh("dumpsys media_session")
    x = x[x.find("package=" + APP):][:3000] if "package=" + APP in x else ""
    state = re.search(r"state=PlaybackState \{state=(\w+)", x)
    return bool(state) and state[1] in ("PLAYING", "3")


def fresh():
    """The very first start: both languages to choose from, then page after page to the home page."""
    done = adb("install", "-r", "-g", apk, seconds=300).decode()
    say("installs", "Success" in done, "" if "Success" in done else done.strip()[-200:])
    sh(f"pm clear {APP}")
    for name in ("POST_NOTIFICATIONS", "READ_MEDIA_VIDEO", "READ_MEDIA_AUDIO"):
        sh(f"pm grant {APP} android.permission.{name}")
    sh(f'cmd locale set-app-locales {APP} --locales ""')
    start()
    first = [t for t, _ in nodes()] if wait_for("English") else []
    say("the welcome offers both languages", "فارسی" in first and "English" in first)
    picture("welcome")
    for _ in range(6):
        if any(t in PAGES[0] for t, _ in nodes()):
            break
        press("ادامه", "Continue", "شروع", "Begin", "بعداً", "Later", seconds=6)
    say("it leads to the home page", wait_for(*PAGES[0], seconds=15))


def pages(lang):
    """All five pages, without a word of the other language."""
    read_all([])
    theirs = {en for en, fa in TWINS.items() if PERSIAN.search(fa)}  # what the interface says in English
    sh(f"am force-stop {APP}; cmd locale set-app-locales {APP} --locales {lang}")
    start()
    for pair in PAGES:
        name = pair[lang == "en"]
        opened = press(name)
        words = {t for t, _ in nodes()}
        picture(f"{lang}-{pair[1].lower().replace(' ', '')}")
        # names of films and channels keep their own language; a text of the interface must not
        strange = [w for w in words if not SHARED.match(w) and (w in theirs if lang == "fa" else PERSIAN.search(w))]
        say(f"{lang}: {name}", opened and len(words) >= 5 and not strange, strange[:4] or f"{len(words)} texts")


def play():
    """A sound from the phone's own storage."""
    (out / "nava-test.wav").write_bytes(tone())
    adb("push", str(out / "nava-test.wav"), "/sdcard/Music/nava-test.wav")
    sh(f"am force-stop {APP}; content call --uri content://media --method scan_volume --arg external_primary")
    audio = "content://media/external/audio/media"
    row = re.search(r"_id=(\d+)", sh(f"content query --uri {audio} --projection _id:_display_name --where \"_display_name='nava-test.wav'\""))
    say("the phone lists the sound", row)
    sh(f"am start -W -n {APP}/{ACTIVITY} -a android.intent.action.VIEW -t audio/x-wav --grant-read-uri-permission -d {audio}/{row[1] if row else 0}")
    limit = time.time() + 25
    while not playing() and time.time() < limit:
        time.sleep(1)
    say("plays a sound", playing())
    picture("playing")
    sh("settings put system user_rotation 1")
    time.sleep(3)
    say("turned, it goes on", playing())
    picture("turned")
    sh("input keyevent 127")
    time.sleep(1)
    say("pauses", not playing())
    sh(f"settings put system user_rotation 0; am force-stop {APP}; content delete --uri {audio} --where \"_display_name='nava-test.wav'\"; rm -f /sdcard/Music/nava-test.wav")


def main():
    out.mkdir(parents=True, exist_ok=True)
    adb("wait-for-device")
    if APP in sh("pm list packages " + APP) and "DEBUGGABLE" not in sh("dumpsys package " + APP):
        raise SystemExit("This phone has the published Nava on it. The test erases the app's data, so use an emulator.")
    adb("logcat", "-c", "-b", "all")
    sh("settings put system accelerometer_rotation 0; settings put system user_rotation 0")
    for part in parts:
        {"start": fresh, "fa": lambda: pages("fa"), "en": lambda: pages("en"), "play": play}[part]()
    lost = crashes()
    say("no crash", not lost, lost[:5] or "")
    stuck = freezes()
    say("no freeze", not stuck, stuck[:3] or "")
    if not all(results):
        (out / "log.txt").write_bytes(adb("logcat", "-d", "-t", "4000"))
    print(sum(results), "of", len(results))
    sys.exit(0 if all(results) else 1)


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    main()
