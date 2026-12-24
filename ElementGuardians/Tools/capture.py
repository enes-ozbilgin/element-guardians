"""Captures real game-camera screenshots (and optionally a video) from a running match.

    python Tools/capture.py <name> [--delay 8] [--count 1] [--every 2] [--server-args "-debug-boss-hp 0.55"]
                            [--elements Fire Water] [--video 10] [--bot-idle] [--campaign --level 3] [--tour 5 [--void-check]]
                            [--dir v05] [--size 1280x720] [--exe release]
    python Tools/capture.py --check a.png b.png ...   # the blank-frame check alone (exit 1 if one is blank)
    python Tools/capture.py --selftest                # a blank test frame must be refused
    python Tools/capture.py --floor a.png ...         # T96 (AC-RK4): a tour's last image: its arena floor's and ground's median colour
    python Tools/capture.py ui --ui-sweep             # T48: every screen, four windows, each image UI-audited

Starts a headless server, one 1920x1080 (--size) borderless bot client that takes the screenshots, and a second bot.
Images land in ../Build/Captures/[<dir>/]<name>_NN.png (+ <name>.mp4 when --video is given: frames rendered by the game
itself via FrameRecorder, encoded with ffmpeg — the desktop is never recorded).
--campaign opens every level on the (development) server (-debug-levels 5), so --level N works without saves.
--exe release (T116): the capturing client is the release build (no "Development Build" stamp; -bot, -screenshot and
-record work there); the server and the helper stay development builds. --level 6 names no level: the bots keep asking
and the screen stays on the level select.
--tour N (T35): once the level is up, the camera stops at N points along its main path and takes one image at each;
--void-check takes them with post-processing off and a magenta background and reports the share of magenta (no world).
AC-V7: an image whose most common colour covers >= 98 % of it is a blank frame: it is deleted, reported, and the tool
exits with code 1 (video frames are sampled the same way).
"""
import argparse
import os
import shutil
import subprocess
import sys
import tempfile
import time

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
BUILD = os.path.abspath(os.path.join(ROOT, "..", "Build"))
SERVER = os.path.join(BUILD, "Server", "ElementGuardiansServer.exe")
CLIENT = os.path.join(BUILD, "ClientDev", "ElementGuardians.exe")
RELEASE = os.path.join(BUILD, "Release", "ElementGuardians", "ElementGuardians.exe")   # T116: --exe release
BLANK = 0.98   # AC-V7: one colour on this share of the pixels or more


def top_colour_share(path):
    """The share of the pixels the image's most common colour (RGBA) covers."""
    from PIL import Image
    im = Image.open(path).convert("RGBA")
    n = im.width * im.height
    return max(im.getcolors(maxcolors=n))[0] / n


def check_frames(paths, delete=True):
    """AC-V7: the blank frames among `paths` (deleted when `delete`); prints one line per blank frame."""
    blank = []
    for p in paths:
        share = top_colour_share(p)
        if share >= BLANK:
            blank.append(p)
            print(f"FAIL blank frame ({share:.1%} one colour): {p}" + (" - deleted" if delete else ""))
            if delete:
                os.remove(p)
    return blank


def void_share(path):
    """--void-check: the share of magenta pixels (the camera's background: nothing of the world was drawn there)."""
    from PIL import Image
    im = Image.open(path).convert("RGB")
    n = im.width * im.height
    return sum(c for c, (r, g, b) in im.getcolors(maxcolors=n) if r >= 240 and g <= 15 and b >= 240) / n


# AC-RK4: a tour's last stop is the arena's south gate: the arena's floor above the middle, the biome's ground below it
# (right of the path, clear of the HUD and the hint). Boxes as fractions of the image: left, top, right, bottom.
FLOOR_BOXES = {"arena": (0.30, 0.08, 0.70, 0.38), "ground": (0.62, 0.50, 0.90, 0.68)}


def floor_median(path, box):
    """AC-RK4: the median colour (per channel, sRGB 0-255) of `box` (FLOOR_BOXES) in the image."""
    from PIL import Image
    im = Image.open(path).convert("RGB")
    w, h = im.size
    part = im.crop((int(box[0] * w), int(box[1] * h), int(box[2] * w), int(box[3] * h)))
    return tuple(sorted(part.getdata(band))[part.width * part.height // 2] for band in range(3))


def selftest():
    """A blank test frame is refused and a busy one kept (AC-V7); magenta counts as void."""
    from PIL import Image
    d = tempfile.mkdtemp()
    blank, busy = os.path.join(d, "blank.png"), os.path.join(d, "busy.png")
    Image.new("RGBA", (64, 36), (0, 0, 0, 0)).save(blank)
    im = Image.new("RGB", (64, 36))
    im.putdata([((x * 37) % 256, (y * 53) % 256, (x * y) % 256) for y in range(36) for x in range(64)])
    im.save(busy)
    bad = check_frames([blank, busy])
    ok = bad == [blank] and not os.path.exists(blank) and os.path.exists(busy)
    magenta = os.path.join(d, "void.png")
    Image.new("RGB", (10, 10), (255, 0, 255)).save(magenta)
    ok &= abs(void_share(magenta) - 1.0) < 1e-9 and void_share(busy) < 0.05
    print("selftest", "PASS" if ok else "FAIL")
    return ok


PREFS_KEY = r"HKCU\Software\EnesOzbilgin\ElementGuardians"   # Unity keeps the last window size here, whatever -data-root says
# The canvas is the 1920x1080 reference, scaled to fit (Expand): every 16:9 window is the same 1920x1080 units, so 1920x1080 is
# 2560x1440 too, and a 1728x1080 window is 1920x1200 units, the very layout of 1920x1200 (16:10). Unity will not open a window
# larger than the display, so those two are taken through their twins on a 1080p screen.
SWEEP = [("1280x720", "tr", "1280x720"), ("1920x1080", "tr", "1920x1080, 2560x1440"), ("1728x1080", "tr", "1920x1200"),
         ("1280x720", "en", "1280x720"), ("1728x1080", "en", "1920x1200")]


def sweep_menus(out, logs, size, lang, tag, extra=()):
    """T48 phase A: one client walks the menus the way a player does (-keys, buttons found by their text-table key) into a
    solo level and back. Each shot: an image, and the game's own UI audit of that moment (ui_audit in its event log).
    `extra`: more arguments for the client."""
    shot = lambda name: "shot:" + os.path.join(out, f"{tag}_{name}.png")
    wait = lambda n: ["wait"] * n
    keys = ([shot("01-main"), "click:@menu.solo", "wait", shot("02-solo"), "esc", "wait", "click:@menu.multi"] + wait(3) + [shot("03-multi"),
             "esc", "wait", "click:@menu.settings", "wait", shot("04-settings-display"), "click:@set.sound", "wait", shot("05-settings-sound"),
             "click:@set.controls", "wait", shot("06-settings-controls"), "click:@set.game", "wait", shot("07-settings-game"),
             "click:@set.close", "wait", "click:@menu.credits", "wait", shot("08-credits"), "esc", "wait",
             "click:@menu.solo", "wait", "click:@menu.start"] + wait(8) + [shot("09-lobby"), "click:@element.fire", "wait", shot("10-lobby-fire"),
             "click:@lobby.ready"] + wait(3) + [shot("11-levels"), "click:1."] + wait(10) + [shot("12-hud"), "tab", "wait", shot("13-stats"),
             "tab", "wait", "i", "wait", shot("13b-inventory"), "right", "enter", "wait", shot("13c-inventory-equipped"),   # T53: book to slot 2
             "up", "right", "enter", "wait", shot("13d-inventory-spells"), "i", "wait",
             "esc", "wait", shot("14-pause"), "click:@menu.settings", "wait", shot("15-pause-settings"), "click:@set.close",
             "wait", "click:@pause.main"] + wait(6) + [shot("16-main-again")])
    w, h = size.split("x")
    log = os.path.join(logs, tag + ".jsonl")
    data = os.path.join(logs, tag + "-data")
    shutil.rmtree(data, ignore_errors=True)   # a save left by an earlier sweep turns "start" into "continue": every run starts new
    if os.path.exists(log):
        os.remove(log)
    subprocess.call([CLIENT, "-popupwindow", "-screen-fullscreen", "0", "-screen-width", w, "-screen-height", h, "-lang", lang, "-name", "Tarama_1",
                     "-data-root", data, "-eventlog", log, "-logFile", os.path.join(logs, tag + ".log"),
                     "-autoquit", "90", "-keys", ",".join(keys), "-keys-delay", "4"] + list(extra), timeout=150)
    return log, sum(k.startswith("shot:") for k in keys)


def ui_sweep(rel, client_args=""):
    """T48 (AC-U2): every screen at 1280x720, 1920x1080, 2560x1440 and 1920x1200 (SWEEP: through their twins), in English too,
    an image and the game's UI audit at each: menus through a solo level (phase A), then the arena with bots to the
    result screen (phase B). Report: ../Build/Captures/<rel>/report.md; exit 1 on any fault, missing audit or blank image.
    `client_args` go to the clients of both phases."""
    import json
    out = os.path.join(BUILD, "Captures", rel)
    logs = os.path.join(BUILD, "Captures", "logs", rel)
    os.makedirs(out, exist_ok=True)
    os.makedirs(logs, exist_ok=True)
    for f in os.listdir(out):   # this sweep's images only
        if f.endswith(".png"):
            os.remove(os.path.join(out, f))
    quiet = {"stdout": subprocess.DEVNULL, "stderr": subprocess.DEVNULL}
    backup = os.path.join(logs, "prefs-before.reg")
    had_prefs = subprocess.call(["reg", "export", PREFS_KEY, backup, "/y"], **quiet) == 0
    rows, lines, ok = [], [], True
    try:
        for size, lang, stands in SWEEP:
            tag = f"{size}-{lang}"
            print("sweep", tag)
            log, shots = sweep_menus(out, logs, size, lang, tag, client_args.split())
            arena = tag + "_arena"
            subprocess.call([sys.executable, os.path.abspath(__file__), arena, "--dir", rel, "--size", size, "--matches", "1",
                             "--server-args", "-debug-boss-hp 0.04", "--delay", "12", "--count", "5", "--every", "6",
                             "--client-args", f"-lang {lang} {client_args}".strip()], **quiet)
            audits = []
            for path in (log, os.path.join(BUILD, "Captures", "logs", arena, "main.jsonl")):
                if os.path.exists(path):
                    audits += [r for r in map(json.loads, open(path, encoding="utf-8")) if r.get("type") == "ui_audit"]
            missed = [r["step"] for r in map(json.loads, open(log, encoding="utf-8")) if str(r.get("step", "")).startswith("no button")] if os.path.exists(log) else ["no log"]
            want = shots + 5
            sizes = sorted({f"{r['w']}x{r['h']}" for r in audits})
            faults = [f"{os.path.basename(r['shot'])}: {f}" for r in audits if r["faults"] for f in r["found"].split(" | ")]
            faults += [f"the walk stopped: {m}" for m in missed]   # an audit of the wrong screen passes; the walk itself must get there
            good = len(audits) == want and not faults and sizes == [size]
            ok &= good
            rows.append(f"| {size} | {stands} | {lang} | {len(audits)}/{want} | {', '.join(sizes) or '-'} | {len(faults)} | {'PASS' if good else 'FAIL'} |")
            lines += [f"- {tag} {f}" for f in faults]
    finally:
        if had_prefs:
            subprocess.call(["reg", "delete", PREFS_KEY, "/f"], **quiet)
            subprocess.call(["reg", "import", backup], **quiet)
    stills = sorted(os.path.join(out, f) for f in os.listdir(out) if f.endswith(".png"))
    blank = check_frames(stills, delete=False)
    ok &= not blank
    report = (["# ui-sweep", "", "| window | stands for | language | audited shots | screen seen | faults | result |", "|---|---|---|---|---|---|---|"] + rows
              + ["", f"- {len(stills)} images, {len(blank)} blank (AC-V7)", f"- PlayerPrefs key {'backed up and restored' if had_prefs else 'was not there'}"]
              + (["", "## Faults", ""] + lines if lines else []) + ["", "RESULT: " + ("PASS" if ok else "FAIL")])
    with open(os.path.join(out, "report.md"), "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(report) + "\n")
    print("\n".join(report))
    return ok


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("name", nargs="?")
    ap.add_argument("--delay", type=float, default=8)
    ap.add_argument("--count", type=int, default=1)
    ap.add_argument("--every", type=float, default=2)
    ap.add_argument("--server-args", default="")
    ap.add_argument("--elements", nargs=2, default=["Fire", "Water"])
    ap.add_argument("--video", type=float, default=0)
    ap.add_argument("--port", type=int, default=7790)
    ap.add_argument("--client-args", default="")
    ap.add_argument("--both-args", default="", help="for both bots, e.g. \"-bot-style switch -bot-switch-after 30\" (T33 ml-switch video)")
    ap.add_argument("--matches", default="9", help="bots rematch this many times (1 = stay on the result screen)")
    ap.add_argument("--campaign", action="store_true", help="play the campaign levels (default: the v1 arena test bed, -arena)")
    ap.add_argument("--level", type=int, default=0, help="both bots pick this campaign level (1-5)")
    ap.add_argument("--tour", type=int, default=0, help="stop the camera at N points along the level's main path, one image each")
    ap.add_argument("--void-check", action="store_true", help="the tour with post-processing off on a magenta background")
    ap.add_argument("--dir", default="", help="a folder under ../Build/Captures (the v0.5 sets: v05)")
    ap.add_argument("--exe", choices=("dev", "release"), default="dev", help="the capturing client's build (T116: release, no Development Build stamp)")
    ap.add_argument("--size", default="1920x1080", help="the capturing client's window, WxH (T38: the kit preview at 1280x720 too)")
    ap.add_argument("--check", nargs="+", metavar="PNG", help="only check these images for blank frames")
    ap.add_argument("--selftest", action="store_true")
    ap.add_argument("--floor", nargs="+", metavar="PNG", help="T96 (AC-RK4): print a tour's last image's arena floor and ground median colours")
    ap.add_argument("--ui-sweep", action="store_true", help="T48: every screen in four windows (and English), each image audited; <name> is the folder")
    args = ap.parse_args()
    if args.selftest:
        sys.exit(0 if selftest() else 1)
    if args.ui_sweep:
        sys.exit(0 if ui_sweep(args.name or "ui", args.client_args) else 1)
    if args.floor:
        for p in args.floor:
            for part, box in FLOOR_BOXES.items():
                r, g, b = floor_median(p, box)
                print(f"{os.path.basename(p)} {part}: ({r}, {g}, {b}) #{r:02x}{g:02x}{b:02x}")
        sys.exit(0)
    if args.check:
        sys.exit(1 if check_frames(args.check, delete=False) else 0)
    if not args.name:
        ap.error("a capture name is needed")

    out = os.path.join(BUILD, "Captures", args.dir)
    os.makedirs(out, exist_ok=True)
    logs = os.path.join(BUILD, "Captures", "logs", args.name)
    os.makedirs(logs, exist_ok=True)
    total = args.delay + args.count * args.every + max(args.video, 0) + 6
    if args.tour:
        total = args.delay + 60 + args.tour * 3   # the level has to come up first (ScreenshotTool waits up to 60 s for it)

    # Every process keeps its saves and settings under the capture's log folder: never the user's own (T44 found the
    # clients writing settings.json into the user's data folder since T40).
    server = subprocess.Popen([SERVER, "-batchmode", "-nographics", "-port", str(args.port), "-seed", "7", "-data-root", logs,
                               "-eventlog", os.path.join(logs, "server.jsonl"), "-logFile", os.path.join(logs, "server.log")]
                              + (["-debug-levels", "5"] if args.campaign else ["-arena"]) + args.server_args.split())
    time.sleep(3)
    shot = os.path.join(out, f"{args.name}.png")
    level = ["-level", str(args.level)] if args.level else []
    tour = (["-tour", str(args.tour)] + (["-void-check"] if args.void_check else [])) if args.tour else []
    width, height = args.size.split("x")
    main_client = subprocess.Popen([RELEASE if args.exe == "release" else CLIENT, "-popupwindow", "-screen-fullscreen", "0", "-screen-width", width, "-screen-height", height,
                                    "-bot", "-element", args.elements[0], "-connect", f"127.0.0.1:{args.port}", "-slot-hint", "0",
                                    "-screenshot", shot, "-screenshot-delay", str(args.delay), "-screenshot-count", str(args.count),
                                    "-screenshot-every", str(args.every), "-autoquit", str(int(total)), "-matches", args.matches,
                                    "-data-root", os.path.join(logs, "main-data"), "-eventlog", os.path.join(logs, "main.jsonl"), "-logFile", os.path.join(logs, "main.log"),
                                    # The game records its own rendered frames; the desktop is never captured.
                                    "-record", str(args.video), "-record-delay", str(args.delay), "-record-dir", os.path.join(out, f"{args.name}_frames")]
                                   + level + tour + args.client_args.split() + args.both_args.split())
    time.sleep(1.5)
    helper = subprocess.Popen([CLIENT, "-screen-fullscreen", "0", "-screen-width", "480", "-screen-height", "270", "-bot",
                               "-element", args.elements[1], "-connect", f"127.0.0.1:{args.port}", "-autoquit", str(int(total)), "-matches", args.matches,
                               "-data-root", os.path.join(logs, "helper-data"), "-eventlog", os.path.join(logs, "helper.jsonl"), "-logFile", os.path.join(logs, "helper.log")] + level + args.both_args.split())
    frames_dir = os.path.join(out, f"{args.name}_frames")
    deadline = time.time() + total
    while time.time() < deadline and main_client.poll() is None:
        time.sleep(0.5)
    for p in (helper, main_client, server):
        if p is not None and p.poll() is None:
            p.terminate()
    time.sleep(1)
    blank = []
    if args.video > 0 and os.path.isdir(frames_dir) and os.listdir(frames_dir):
        # Frame indices can skip when a frame took longer than 1/30 s; renumber so ffmpeg reads a gap-free sequence.
        frames = sorted(f for f in os.listdir(frames_dir) if f.startswith("f_"))
        for i, f in enumerate(frames):
            os.replace(os.path.join(frames_dir, f), os.path.join(frames_dir, f"s_{i:05d}.jpg"))
        blank += check_frames([os.path.join(frames_dir, f"s_{i:05d}.jpg") for i in range(0, len(frames), 30)], delete=False)   # one a second
        fps = f"{len(frames) / args.video:.2f}"   # the rate the frames came at: the clip plays in real time, not sped up
        subprocess.call(["ffmpeg", "-y", "-loglevel", "error", "-framerate", fps, "-i", os.path.join(frames_dir, "s_%05d.jpg"),
                         "-c:v", "libx264", "-pix_fmt", "yuv420p", "-crf", "22", os.path.join(out, f"{args.name}.mp4")])
    stills = sorted(os.path.join(out, f) for f in os.listdir(out) if f.startswith(args.name) and f.endswith(".png"))
    blank += check_frames(stills)
    if args.void_check:
        for p in stills:
            if os.path.exists(p):
                print(f"void {void_share(p):.2%}: {os.path.basename(p)}")
    print("captures:", sorted(f for f in os.listdir(out) if f.startswith(args.name)))
    if blank:
        sys.exit(f"{len(blank)} blank frame(s) (AC-V7)")
    if args.tour and len([p for p in stills if os.path.exists(p)]) < args.tour:
        sys.exit(f"the tour took {len(stills)} of {args.tour} images (see {logs})")


if __name__ == "__main__":
    main()
