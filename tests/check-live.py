"""Smoke the Windows executable against a synthetic live channel. Needs ffmpeg on PATH."""
import argparse
import datetime
import http.server
import json
import os
from pathlib import Path
import re
import subprocess
import tempfile
import threading
import time
from urllib.parse import urlsplit

parser = argparse.ArgumentParser()
parser.add_argument("player", type=Path)
parser.add_argument("--output", type=Path, default=Path("artifacts/live-check"))
parser.add_argument("--highest", action="store_true", help="Pin highest even during congestion")
parser.add_argument("--shift", type=int, default=0, help="Add this to the sequence numbers of the high quality only")
args = parser.parse_args()
exe = args.player.resolve(strict=True)
root = args.output.absolute()
root.mkdir(exist_ok=True, parents=True)
profile = Path(tempfile.mkdtemp(dir=root, prefix="run-"))
print(profile, flush=True)
for label, res, rate in [("high", "1280x720", "2400k"), ("low", "640x360", "450k")]:
    if not (root / f"{label}54.ts").exists():
        subprocess.run(["ffmpeg", "-y", "-v", "error", "-f", "lavfi", "-i", f"testsrc2=size={res}:rate=25",
                        "-f", "lavfi", "-i", "anullsrc=r=48000:cl=stereo", "-t", "110", "-c:v", "libx264",
                        "-preset", "veryfast", "-g", "50", "-keyint_min", "50", "-sc_threshold", "0",
                        "-b:v", rate, "-maxrate", rate, "-bufsize", rate, "-c:a", "aac", "-b:a", "64k",
                        "-f", "hls", "-hls_time", "2", "-hls_list_size", "0", f"{label}.m3u8"], cwd=root, check=True)
master = b"""#EXTM3U
#EXT-X-VERSION:3
#EXT-X-STREAM-INF:BANDWIDTH=2700000,RESOLUTION=1280x720,FRAME-RATE=25.0
high.m3u8
#EXT-X-STREAM-INF:BANDWIDTH=570000,RESOLUTION=640x360,FRAME-RATE=25.0
low.m3u8
"""
started = None
requests = []


def elapsed():
    return time.monotonic() - started if started else 0


class Live(http.server.BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_GET(self):
        global started
        name = urlsplit(self.path).path.strip("/")
        if name == "master.m3u8":
            if started is None:
                started = time.monotonic()
            data = master
        elif name in ("high.m3u8", "low.m3u8"):
            lines = (root / name).read_text().splitlines()
            end = min(55, 7 + int(elapsed() / 2))
            first = max(0, end - 9)
            data = ("\n".join([*lines[:3], f"#EXT-X-MEDIA-SEQUENCE:{first + (args.shift if name == 'high.m3u8' else 0)}",
                               *lines[4 + 2 * first:4 + 2 * end]]) + "\n").encode()
        elif re.fullmatch(r"(high|low)\d+\.ts", name) and (root / name).is_file():
            data = (root / name).read_bytes()
        else:
            self.send_error(404)
            return
        requests.append((round(elapsed(), 2), name, len(data)))
        self.send_response(200)
        self.send_header("Content-Type", "application/vnd.apple.mpegurl" if name.endswith("m3u8") else "video/mp2t")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        try:
            for pos in range(0, len(data), 12000):
                self.wfile.write(data[pos:pos + 12000])
                if name.endswith(".ts") and 5 <= elapsed() < 30:
                    time.sleep(0.12)  # approximately 800 kbit/s per segment connection
        except ConnectionError:
            pass


server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), Live)
threading.Thread(target=server.serve_forever, daemon=True).start()
url = f"http://127.0.0.1:{server.server_port}"
playlist = profile / "test.m3u"
playlist.write_text(f'#EXTM3U\n#EXTINF:-1 tvg-id="test" group-title="Sports",Football HD\n{url}/master.m3u8\n')
settings = dict(IptvSources=[dict(Name="Test", Url=str(playlist))], IptvLastSource=str(playlist), UiLanguage="fa",
                AutoUpdateYtDlp=False, AutoPlayNext=False, MediaRecognition=False, RemoteEnabled=False,
                TranslateEnabled=False, OnlineSubtitles=False, ResumePlayback=False)
(profile / "settings.json").write_text(json.dumps(settings))
cmd = profile / "cmd.txt"
env = dict(os.environ, NAVA_LANG="fa", NAVA_TEST="1", NAVA_TEST_DATA_DIR=str(profile),
           NAVA_TEST_COMMAND_FILE=str(cmd), NAVA_TEST_AO="null")
proc = subprocess.Popen([str(exe)], cwd=exe.parent, env=env, creationflags=subprocess.CREATE_NO_WINDOW)


def send(*commands):
    deadline = time.monotonic() + 12
    while cmd.exists() and time.monotonic() < deadline and proc.poll() is None:
        time.sleep(.04)
    if cmd.exists() or proc.poll() is not None:
        raise RuntimeError("Player is not accepting test commands")
    tmp = profile / "next.txt"
    tmp.write_text("\n".join(commands), encoding="utf8")
    tmp.rename(cmd)


# The rate controller requires 25 stable seconds after the last stall.
# Give it that entire interval after lifting the throttle at t=30.
times = [i / 2 for i in range(6, 41 if args.highest else 171)]
try:
    time.sleep(2)
    send("size 1280x800", "page tv")
    time.sleep(2)
    send("livetv play 0")
    deadline = time.monotonic() + 12
    while started is None and time.monotonic() < deadline:
        time.sleep(.1)
    if started is None:
        raise RuntimeError("Player never requested master manifest")
    for sec in times:
        while elapsed() < sec:
            time.sleep(.05)
        if args.highest and sec == 3:
            send("tvquality -1")
        elif sec == 65:
            send("tvquality 2")
        elif sec == 75:
            send("tvquality -1")
        send("vmget LockedTvTrack", "vmget IsContinuousTv", "mpvget video-params/h", "mpvget aid", "mpvget time-pos", "vmget IsBuffering",
             "vmget HasStreamChoices", "mpvget demuxer-cache-duration", "mpvget avsync", "vmget PictureMonitor")
    send("vmget PreferHighestTv")
    if not args.highest:
        send("tvquality 0", "vmget PreferHighestTv")
    time.sleep(.6)
finally:
    if proc.poll() is None:
        send("close")
        proc.wait(timeout=20)
    server.shutdown()
    server.server_close()
    (profile / "requests.json").write_text(json.dumps(requests))
log = (profile / "logs/nava.log").read_text(encoding="utf8")


def samples(key):
    return re.findall(r"(?:mpvget|vmget) " + re.escape(key) + r" = (.*)", log)


heights = samples("video-params/h")
audio = samples("aid")
results = dict(seconds=times, height=heights, audio=audio, locked=samples("LockedTvTrack"),
               buffering=samples("IsBuffering"), position=samples("time-pos"), buffer=samples("demuxer-cache-duration"),
               avsync=samples("avsync"), choices=samples("HasStreamChoices"))
(profile / "measurements.json").write_text(json.dumps(results, indent=2))
print("transitions", [(t,h) for i,(t,h) in enumerate(zip(times,heights)) if not i or heights[i-1]!=h],
      "buffering samples", results["buffering"].count("True"))
assert heights[0] == "720" and len(heights) == len(times)
assert samples("IsContinuousTv") == ["True"] * len(times)
assert audio == ["1"] * len(times) and results["choices"] == ["True"] * len(times)
assert "Packet corrupt" not in log and "use native stream on retry" not in log
if args.highest:
    assert set(heights) == {"720"} and set(results["locked"]) == {"-1"}
    assert samples("PreferHighestTv") == ["True"]
    print("PASS highest remains pinned despite congestion")
else:
    assert samples("PreferHighestTv") == ["True", "False"]
    assert "360" in heights[:54] and heights[times.index(64)] == "720"
    assert heights[times.index(74)] == "360" and heights[-1] == "720"
    assert results["locked"] == ["0" if t < 65 else "2" if t < 75 else "-1" for t in times]
    stamps = [datetime.datetime.fromisoformat(x) for x in re.findall(r"^([\d.: -]+) \[INFO\] mpvget time-pos =",log,re.M)]
    pos = list(map(float,results["position"]))
    assert len(pos) == len(stamps) == len(times)
    error = [pos[i]-pos[i-1]-(stamps[i]-stamps[i-1]).total_seconds() for i in range(1,len(pos))]
    print("wall-clock residual range (s)", round(min(error),3), round(max(error),3))
    assert max(error) < .35 and min(error) > -.35
    assert log.count("PTS delta 0 ms") >= 4
    print("PASS continuous automatic and manual switching with matching audio")
