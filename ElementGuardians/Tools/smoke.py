"""Process-level scenarios: one headless dedicated server + separate client processes (bots).

Usage (from ElementGuardians/):
    python Tools/smoke.py <scenario> [--net local|rtt100|rtt200loss2] [--exe dev|release|server] [--port 7770] [--build-root DIR] [--connect-via ADDR]
--exe: which build plays the roles. dev (default) and release are the one exe, as the server (-server) and as the
clients; server is the UNITY_SERVER build with the development exe as the clients. Anything but dev tags the output
folder (<scenario>-<net>-release).
--build-root DIR (T83, with --exe release): the release build is the one unpacked from the package under DIR (its
ElementGuardians.exe, found below DIR); every file under DIR is hashed before and after the run, and none may change.
--connect-via ADDR (T127): the clients ask for the server at ADDR (a tunnel's IP:port or name:port) instead of
127.0.0.1:{port} and {lan}:{port}; the server still listens on --port, where the tunnel forwards. The output folder gets
-via-ip or -via-name, never the address; run.txt (under ../Build, outside git) keeps it for the checker.
Scenarios: basic, thirdclient, cheats, loop3, disconnect, fight, phase, soak, sword, staff, melee-only, ranged-only, switch,
shop, shop-ui (T54: Sword T2 bought and put in hand through the market's and the inventory's windows),
campaign-1 .. campaign-5 (the levels in order, no -arena; each continues from the one before's saves), campaign-1-reload,
campaign-3-reload, solo-ally, npc40, npc40-ai (no clients: two AI players), load-1, load-2 (T78: one or two
players, the NPC count from --server-args "-debug-wave N"); and those where the game starts its own
server (-auto host | solo): single-host, single-solo, orphan (the hosting game is killed), port-busy (7770 is taken),
version (a client of another version), readonly-dir (the game folder may not be written to), unicode-path (the game
folder has spaces and Turkish letters), settings (two starts of the game alone: settings changed while it runs are
applied at once and are there after the restart), rejoin (a client is killed in the level and comes back under the same name),
culture (T83: the hosting game and its server in Turkish, the one joining in English), lan (T83: the one joining types this
computer's LAN address), online-errors (T128: joining by address as a person types it: a name that does not resolve, a
port nobody listens on, localhost), first-run (T83: the game alone, its first start: no PlayerPrefs, a fresh data root);
ml-selftest (no players: the server runs the probe model, T27); ml-melee, ml-ranged, ml-switch, ml-heldout (T33: the
final boss on the arena test bed against a melee, a ranged, a switching and a beam pair; run them with
--server-args "-seed N -boss-policy model|random")
--server-args "-seed 3 -boss-policy random" is passed to the server (its -seed replaces the default) and tags the
output folder (<scenario>-<net>-seed3-random), so seed loops keep every run for Tools/learning_report.py.
Outputs JSONL logs + report.md under ../Build/Reports/<scenario>-<net>/ and exits non-zero on failure.
"""
import argparse
import os
import shutil
import socket
import subprocess
import sys
import time

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
BUILD = os.path.abspath(os.path.join(ROOT, "..", "Build"))
DEV = os.path.join(BUILD, "ClientDev", "ElementGuardians.exe")
RELEASE = os.path.join(BUILD, "Release", "ElementGuardians", "ElementGuardians.exe")
EXES = {"dev": (DEV, DEV), "release": (RELEASE, RELEASE), "server": (os.path.join(BUILD, "Server", "ElementGuardiansServer.exe"), DEV)}   # --exe: (server, client)

# name: (duration seconds, [client specs]) ; client spec = (name, start delay, kill at or None, extra args)
SCENARIOS = {
    "basic": (45, [("c0", 1, None, ["-element", "Fire", "-matches", "1"]),
                   ("c1", 2, None, ["-element", "Water", "-matches", "1"])]),
    "thirdclient": (30, [("c0", 1, None, ["-element", "Earth", "-bot-idle"]),
                         ("c1", 2, None, ["-element", "Air", "-bot-idle"]),
                         ("c2", 10, None, ["-element", "Fire"])]),
    "cheats": (60, [("c0", 1, None, ["-element", "Fire", "-cheat-foreign", "-cheat-speed", "-cheat-nan", "-cheat-replay",
                                     "-cheat-stale", "-cheat-badid", "-cheat-spam", "-cheat-ignore-cooldown", "-cheat-stats", "-cheat-items", "-cheat-free-shop", "-cheat-chest"]),
                    ("c1", 2, None, ["-element", "Earth"])]),
    "loop3": (420, [("c0", 1, None, ["-element", "Fire", "-matches", "3"]),
                    ("c1", 2, None, ["-element", "Fire", "-matches", "3"])]),
    "disconnect": (50, [("c0", 1, None, ["-element", "Air"]),
                        ("c1", 2, 25, ["-element", "Water"])]),
    "fight": (180, [("c0", 1, None, ["-element", "Water", "-matches", "1"]),
                    ("c1", 2, None, ["-element", "Air", "-matches", "1"])]),
    "phase": (150, [("c0", 1, None, ["-element", "Earth", "-matches", "1"]),
                    ("c1", 2, None, ["-element", "Fire", "-matches", "1"])]),
    "sword": (60, [("c0", 1, None, ["-element", "Fire", "-matches", "1"]),
                   ("c1", 2, None, ["-element", "Earth", "-matches", "1", "-weapon", "Sword"])]),
    "staff": (60, [("c0", 1, None, ["-element", "Water", "-matches", "1"]),
                   ("c1", 2, None, ["-element", "Air", "-matches", "1", "-weapon", "Staff"])]),
    # T17 learning scenarios (AC-L1..L4): the tankiest pair, rematching so the boss keeps learning across matches.
    "melee-only": (240, [("c0", 1, None, ["-element", "Earth", "-matches", "99", "-bot-style", "melee"]),
                         ("c1", 2, None, ["-element", "Water", "-matches", "99", "-bot-style", "melee"])]),
    "ranged-only": (240, [("c0", 1, None, ["-element", "Earth", "-matches", "99", "-bot-style", "ranged"]),
                          ("c1", 2, None, ["-element", "Water", "-matches", "99", "-bot-style", "ranged"])]),
    "switch": (300, [("c0", 1, None, ["-element", "Earth", "-matches", "99", "-bot-style", "switch"]),
                     ("c1", 2, None, ["-element", "Water", "-matches", "99", "-bot-style", "switch"])]),
    # T24: one person and the AI ally (server runs with -solo, see SERVER_ARGS).
    "solo-arena": (240, [("c0", 1, None, ["-element", "Water", "-matches", "1"])]),   # the ally takes Fire (complement)
    # T27: both bots walk to the arena altar and buy (the server hands out gold, see SERVER_ARGS).
    "shop": (60, [("c0", 1, None, ["-element", "Fire", "-matches", "1", "-bot-shop"]),
                  ("c1", 2, None, ["-element", "Water", "-matches", "1", "-bot-shop"])]),
    # T54 (AC-K1): c0 uses the windows at the arena's counter (E, the Sword T2 row's button), then the inventory (I, the
    # sword's slot-1 button) and fights with the sword; c1 fights as usual. The server hands out the gold (SERVER_ARGS).
    "shop-ui": (75, [("c0", 1, None, ["-element", "Fire", "-matches", "1", "-bot-shop-ui"]),
                     ("c1", 2, None, ["-element", "Water", "-matches", "1"])]),
    # T28: two named players level up and are saved, a hostile name is refused; save-reload is a fresh server process.
    "save": (40, [("c0", 1, None, ["-element", "Fire", "-matches", "1", "-name", "Kayit_1"]),
                  ("c1", 2, None, ["-element", "Water", "-matches", "1", "-name", "Kayit_2"]),
                  ("c2", 12, None, ["-element", "Earth", "-name", "../x"])]),
    "save-reload": (30, [("c0", 1, None, ["-element", "Fire", "-matches", "1", "-name", "Kayit_1"]),
                         ("c1", 2, None, ["-element", "Water", "-matches", "1", "-name", "Kayit_2"])]),
    # T36: both bots walk the Highland (a pocket rock, its chest, the altar, the arena) and fight its boss.
    "campaign-1": (300, [("c0", 1, None, ["-element", "Fire", "-matches", "1", "-name", "Yayla_1"]),
                         ("c1", 2, None, ["-element", "Water", "-matches", "1", "-name", "Yayla_2"])]),
    # Checkpoint F: a fresh server process continues from campaign-1's saves (opened chest stays open, levels kept);
    # the victory opened the Forest, so the bots ask for the Highland again.
    "campaign-1-reload": (90, [("c0", 1, None, ["-element", "Fire", "-matches", "1", "-name", "Yayla_1", "-level", "1"]),
                               ("c1", 2, None, ["-element", "Water", "-matches", "1", "-name", "Yayla_2", "-level", "1"])]),
    # T45 (AC-M1, AC-L6): the same two characters go on, level by level, from the saves the run before wrote.
    **{f"campaign-{n}": (360, [("c0", 1, None, ["-element", "Fire", "-matches", "1", "-name", "Yayla_1", "-level", str(n)]),
                               ("c1", 2, None, ["-element", "Water", "-matches", "1", "-name", "Yayla_2", "-level", str(n)])]) for n in range(2, 6)},
    # AC-M4: after campaign-3 a fresh server process loads exactly what it wrote, and the bots go on in the Desert.
    "campaign-3-reload": (60, [("c0", 1, None, ["-element", "Fire", "-matches", "1", "-name", "Yayla_1", "-level", "3"]),
                               ("c1", 2, None, ["-element", "Water", "-matches", "1", "-name", "Yayla_2", "-level", "3"])]),
    # T46 (Form2): one person and the AI ally walk the Highland and beat its boss (server -solo, see SERVER_ARGS).
    "solo-ally": (300, [("c0", 1, None, ["-element", "Fire", "-matches", "1", "-name", "Yalniz_1"])]),   # the ally takes Water
    # T48 (AC-M5): 40 live NPCs on the arena (again each rematch) and two players; the clients run uncapped so frame times are the real cost.
    "npc40": (90, [("c0", 1, None, ["-element", "Earth", "-matches", "99", "-fps", "1000"]),
                   ("c1", 2, None, ["-element", "Water", "-matches", "99", "-fps", "1000"])]),
    # T22 (AC-B5): the same wave with nobody at the keys. Two AI players (-autoplay, see SERVER_ARGS) hold the slots, so
    # the server ticks every tree: 40 NPCs, the boss and the AI players' own (npc40's players think in their clients).
    "npc40-ai": (90, []),
    # T78 (AC-R2, AC-R3): the server's tick, memory and CPU under load: one player (and the AI ally, -solo) or two on the arena, the NPC count from
    # --server-args "-debug-wave N" (0 too: it tags the folder); --exe dev | server picks the server build. run_matrix.py's
    # load-sweep rows run every point, Tools/perf_report.py draws them.
    "load-1": (75, [("c0", 1, None, ["-element", "Earth", "-matches", "99"])]),
    "load-2": (75, [("c0", 1, None, ["-element", "Earth", "-matches", "99"]),
                    ("c1", 2, None, ["-element", "Water", "-matches", "99"])]),
    # T8 (AC-A1, AC-A2): no server is started here. c0 is the game with -auto host | solo and starts its own; the others
    # wait until it listens. {port} is the port that server took, {lan} this computer's own LAN address.
    "single-host": (30, [("c0", 0, None, ["-auto", "host", "-element", "Fire"]),
                         ("c1", 1, None, ["-auto", "join", "127.0.0.1:{port}", "-element", "Water"])]),
    # The solo server listens on loopback only: c1, asking for it at the LAN address, must not reach it.
    "single-solo": (30, [("c0", 0, None, ["-auto", "solo", "-element", "Fire"]),
                         ("c1", 1, None, ["-auto", "join", "{lan}:{port}", "-element", "Water"])]),
    # T9 (AC-A3): the game that hosts is killed mid-level. Its server has to notice, save who is connected and end.
    "orphan": (25, [("c0", 0, 15, ["-auto", "host", "-element", "Fire", "-name", "Yetim_1"]),
                    ("c1", 1, None, ["-auto", "join", "127.0.0.1:{port}", "-element", "Water", "-name", "Yetim_2"])]),
    # AC-A4: this script holds the first port itself; the game has to take the next one and show it.
    "port-busy": (25, [("c0", 0, None, ["-auto", "host", "-element", "Fire"]),
                       ("c1", 1, None, ["-auto", "join", "127.0.0.1:{port}", "-element", "Water"])]),
    # AC-A5, AC-P9, AC-P11: c1 says it is 1.1.0, the release before (only a development build can lie).
    "version": (20, [("c0", 0, None, ["-auto", "host", "-element", "Fire"]),
                     ("c1", 1, None, ["-auto", "join", "127.0.0.1:{port}", "-element", "Water", "-fake-version", "1.1.0"])]),
    # AC-A6: the game runs from a copy of its folder that nobody may write to (COPIES); the copy is hashed before and after.
    "readonly-dir": (30, [("c0", 0, None, ["-auto", "solo", "-element", "Fire", "-name", "Salt_1"])]),
    # AC-A9: host, join and single player, from a copy under a path with spaces and Turkish letters.
    "unicode-path": (30, [("c0", 0, None, ["-auto", "host", "-element", "Fire"]),
                          ("c1", 1, None, ["-auto", "join", "127.0.0.1:{port}", "-element", "Water"]),
                          ("c2", 2, None, ["-auto", "solo", "-element", "Earth"])]),
    # T10 (AC-A8): c1 is killed in the level; the AI plays its slot until c1b comes back under the same name.
    "rejoin": (50, [("c0", 0, None, ["-auto", "host", "-element", "Fire", "-name", "Donen_1"]),
                    ("c1", 1, 22, ["-auto", "join", "127.0.0.1:{port}", "-element", "Water", "-name", "Donen_2"]),
                    ("c1b", 26, None, ["-auto", "join", "127.0.0.1:{port}", "-element", "Water", "-name", "Donen_2"])]),
    # T83 (AC-P5): the hosting game and so its server run Turkish (a decimal comma), the one joining English (a point).
    "culture": (30, [("c0", 0, None, ["-auto", "host", "-element", "Fire", "-culture", "tr-TR"]),
                     ("c1", 1, None, ["-auto", "join", "127.0.0.1:{port}", "-element", "Water", "-culture", "en-US"])]),
    # T83 (AC-P1): the one joining types this computer's LAN address, as a friend on the same network would.
    "lan": (30, [("c0", 0, None, ["-auto", "host", "-element", "Fire"]),
                 ("c1", 1, None, ["-auto", "join", "{lan}:{port}", "-element", "Water"])]),
    # T128 (AC-OJ2, AC-OJ3): joining by address as a person types it. c0: a name that does not resolve (.invalid never
    # does); c1: a port nobody listens on (7769, below the game's ports); c2: this computer by its name, which gets in.
    "online-errors": (30, [("c0", 1, None, ["-auto", "join", "nosuchhost.invalid:{port}", "-element", "Fire"]),
                           ("c1", 1, None, ["-auto", "join", "127.0.0.1:7769", "-element", "Water"]),
                           ("c2", 2, None, ["-auto", "join", "localhost:{port}", "-element", "Earth"])]),
    # T83 (AC-P2): the game alone, its first start ever (first_run_scenario).
    "first-run": (15, []),
    # T27: nobody plays. The server answers 1000 times with the probe model and logs how it went (see SERVER_ARGS).
    "ml-selftest": (6, []),
    # T33 (AC-ML1…ML4): the Magma Titan on the arena test bed (see SERVER_ARGS), its first 20 rewarded decisions against
    # a melee, a ranged and a switching Earth + Water pair, and a Fire + Air pair holding beams (the style the model never
    # saw); rematching keeps the same boss brain. Tools/check_events.py measures them and compares sibling runs.
    "ml-melee": (180, [("c0", 1, None, ["-element", "Earth", "-matches", "99", "-bot-style", "melee"]),
                       ("c1", 2, None, ["-element", "Water", "-matches", "99", "-bot-style", "melee"])]),
    "ml-ranged": (180, [("c0", 1, None, ["-element", "Earth", "-matches", "99", "-bot-style", "ranged"]),
                        ("c1", 2, None, ["-element", "Water", "-matches", "99", "-bot-style", "ranged"])]),
    "ml-switch": (300, [("c0", 1, None, ["-element", "Earth", "-matches", "99", "-bot-style", "switch"]),
                        ("c1", 2, None, ["-element", "Water", "-matches", "99", "-bot-style", "switch"])]),
    "ml-heldout": (180, [("c0", 1, None, ["-element", "Fire", "-matches", "99", "-bot-style", "beam"]),
                         ("c1", 2, None, ["-element", "Air", "-matches", "99", "-bot-style", "beam"])]),
    # T40 (AC-U3): no server, no bots; settings_scenario runs the game twice on one data root.
    "settings": (20, []),
    # T46 (AC-U4): one game alone, from the main menu into a solo level and back to the menu, three times (menu_loop_scenario).
    "menu-loop": (100, []),
    "soak": (600, [("c0", 1, None, ["-element", "Fire", "-matches", "99"]),
                   ("c1", 2, None, ["-element", "Water", "-matches", "99"])]),
}

# Server flags a scenario always needs (its --server-args are added after these).
SAVES = os.path.join(BUILD, "Saves")
CAMPAIGN_SAVES = os.path.join(BUILD, "Saves-campaign")
SOLO_SAVES = os.path.join(BUILD, "Saves-solo")
# Every arena scenario plays the v1 test bed (-arena); the campaign scenarios (campaign-*) play the levels.
SERVER_ARGS = {"ml-selftest": ["-ml-selftest"], "cheats": ["-debug-chest"], "solo-arena": ["-solo"], "shop": ["-debug-gold", "100"], "shop-ui": ["-debug-gold", "200"], "npc40": ["-debug-wave", "40", "-debug-give", "phoenix,potions"],
               "npc40-ai": ["-debug-wave", "40", "-debug-give", "phoenix,potions", "-autoplay", "ranged"],
               "load-1": ["-solo", "-debug-give", "phoenix,potions"], "load-2": ["-debug-give", "phoenix,potions"], "save": ["-debug-xp", "700", "-saves", SAVES], "save-reload": ["-saves", SAVES],
               "campaign-1-reload": ["-saves", CAMPAIGN_SAVES], "campaign-3-reload": ["-saves", CAMPAIGN_SAVES],
               **{f"campaign-{n}": ["-debug-boss-hp", "0.3", "-saves", CAMPAIGN_SAVES] for n in range(1, 6)},
               "solo-ally": ["-solo", "-debug-boss-hp", "0.3", "-saves", SOLO_SAVES],
               **{s: ["-debug-boss", "boss.magma_titan"] for s in ("ml-melee", "ml-ranged", "ml-switch", "ml-heldout")}}   # the bots only orbit and shoot: a flow test, not a balance one
# Scenarios whose game runs from a copy of its folder, under the report folder: where the copy goes.
COPIES = {"readonly-dir": "game", "unicode-path": os.path.join("Masaüstü Deneme", "Öğrenci Oyun")}


def last_server_tick(path):
    """Newest server tick in the server log (used to timestamp a kill in server time)."""
    import json
    tick = 0
    with open(path, encoding="utf-8") as f:
        for line in f:
            try:
                tick = max(tick, json.loads(line).get("tick", 0))
            except ValueError:
                pass
    return tick


def out_dir(scenario, net, server_args="", exe="dev", via=None):
    """../Build/Reports/<scenario>-<net>[-seed<N>][-<policy>][-wave<N>][-<boss>][-<exe>][-via-ip|-via-name]: seed loops, load
    points, the debug boss (T104: the Magma Titan's phase rows beside the arena guardian's) and the runs through a tunnel (T127)
    keep every run."""
    extra = server_args.split()
    names = {"-seed": "seed", "-boss-policy": "", "-debug-wave": "wave", "-debug-boss": ""}
    tag = "".join(f"-{names[a]}{extra[i + 1]}" for i, a in enumerate(extra[:-1]) if a in names)
    if via:
        tag += "-via-ip" if all(p.isdigit() for p in via.rsplit(":", 1)[0].split(".")) else "-via-name"
    return os.path.join(BUILD, "Reports", f"{scenario}-{net}{tag}{'' if exe == 'dev' else '-' + exe}")


def lan_address():
    """This computer's own LAN IPv4 address (what a friend would type), or None without a network."""
    s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    try:
        s.connect(("192.0.2.1", 9))   # a UDP connect sends nothing: it only picks the interface that leads out
        return s.getsockname()[0]
    except OSError:
        return None
    finally:
        s.close()


def hosted_server(client_log):
    """(port, pid) of the server a game started for itself, once the game's log says it is ready; else None."""
    import json
    if not os.path.exists(client_log):
        return None
    rows = [json.loads(l) for l in open(client_log, encoding="utf-8") if '"type":"local_server"' in l and l.rstrip().endswith("}")]
    if not any(x["state"] == "ready" for x in rows):
        return None
    return rows[-1]["port"], next(x["pid"] for x in rows if x["state"] == "starting")


def wait_gone(pid, seconds):
    """Seconds until process `pid` was gone, or None when it is still there after `seconds` (Windows)."""
    import ctypes
    kernel = ctypes.windll.kernel32
    begin = time.time()
    handle = kernel.OpenProcess(0x00100000, False, pid)   # SYNCHRONIZE
    if not handle:
        return 0.0
    try:
        return time.time() - begin if kernel.WaitForSingleObject(handle, int(seconds * 1000)) == 0 else None
    finally:
        kernel.CloseHandle(handle)


def folder_hashes(folder):
    """{relative path: sha256} of every file under `folder`."""
    import hashlib
    return {os.path.relpath(os.path.join(d, f), folder): hashlib.sha256(open(os.path.join(d, f), "rb").read()).hexdigest()
            for d, _, files in os.walk(folder) for f in files}


def lock(folder, on):
    """Takes from everybody (or gives back) the right to write in `folder` and under it. Deleting stays allowed,
    so a run that died half way leaves nothing the next one cannot clear."""
    rule = ["/deny", "*S-1-1-0:(OI)(CI)(WD,AD,WEA,WA)"] if on else ["/remove:d", "*S-1-1-0"]
    subprocess.check_call(["icacls", folder] + rule, stdout=subprocess.DEVNULL)


def refused(write):
    """Whether Windows refuses `write()` (a try at the locked folder)."""
    try:
        write().close()
        return False
    except OSError:
        return True


PREFS_KEY = r"HKCU\Software\EnesOzbilgin\ElementGuardians"   # Unity's PlayerPrefs for this company and product


def settings_scenario(out, exe):
    """T40 (AC-U3). Run 1 is a first start on a fresh data root (the desktop's size, a full-screen window), then changes
    settings while it runs (-keys set:...). Run 2 starts on the same root and has to come up as run 1 left it. The window
    is placed by the settings here (no -screen-* flags), so Unity writes its size to the user's PlayerPrefs key on the way
    out: the key is exported first and imported back after."""
    import json
    data = os.path.join(out, "data")
    backup = os.path.join(out, "prefs-before.reg")
    quiet = {"stdout": subprocess.DEVNULL, "stderr": subprocess.DEVNULL}
    had_prefs = subprocess.call(["reg", "export", PREFS_KEY, backup, "/y"], **quiet) == 0
    changes = {"Windowed": "true", "Width": "1280", "Height": "720", "Quality": "0", "FpsCap": "60", "MuteUnfocused": "false",
               "Master": "0.25", "Effects": "0.5", "Lang": "en"}
    runs = [("run1", 18, ["-keys", ",".join(f"set:{k}={v}" for k, v in changes.items()), "-keys-delay", "3"]), ("run2", 8, [])]
    try:
        for name, seconds, extra in runs:
            if had_prefs:   # each run starts on the user's own window memory: run 2's window can come only from settings.json
                subprocess.call(["reg", "import", backup], **quiet)
            print(f"start {name}:", " ".join(extra))
            subprocess.call([exe, "-data-root", data, "-name", "Ayar_1", "-eventlog", os.path.join(out, f"{name}.jsonl"),
                             "-logFile", os.path.join(out, f"{name}.log"), "-autoquit", str(seconds)] + extra, timeout=seconds + 30)
    finally:
        if had_prefs:
            subprocess.call(["reg", "import", backup], **quiet)
    states = {}
    for name, _, _ in runs:
        path = os.path.join(out, f"{name}.jsonl")
        rows = [json.loads(l) for l in open(path, encoding="utf-8")] if os.path.exists(path) else []
        states[name] = [r for r in rows if r.get("type") == "settings_state"]
    lines, ok = [], True

    def check(cond, text):
        nonlocal ok
        ok &= bool(cond)
        lines.append(f"- {'PASS' if cond else 'FAIL'} {text}")

    first = next((s for s in states["run1"] if s["why"] == "start"), None)
    last = states["run1"][-1] if states["run1"] else None
    again = next((s for s in states["run2"] if s["why"] == "start"), None)
    check(first and first["mode"] == "FullScreenWindow" and (first["w"], first["h"]) == (first["desktopW"], first["desktopH"]),
          f"first start: the desktop's size in a full-screen window ({first and (first['w'], first['h'], first['mode'])}, desktop {first and (first['desktopW'], first['desktopH'])})")
    want = {"w": 1280, "h": 720, "mode": "Windowed", "vsync": 0, "fps": 60, "shadows": 0.0, "scale": 0.8, "post": False, "aa": "None",
            "volume": 0.25, "effects": 0.5, "lang": "En"}
    got = {k: last.get(k) for k in want} if last else {}
    applied = bool(last) and all(abs(got[k] - v) < 1e-3 if isinstance(v, float) else got[k] == v for k, v in want.items())
    check(last and last["why"].startswith("set ") and applied, f"applied while running, no restart: {got}")
    saved = json.load(open(os.path.join(data, "settings.json"), encoding="utf-8")) if os.path.exists(os.path.join(data, "settings.json")) else {}
    check(all(str(saved.get(k)).lower() == v for k, v in changes.items()), f"settings.json holds them: { {k: saved.get(k) for k in changes} }")
    same = again and last and all(again.get(k) == last.get(k) for k in want)
    check(same, f"after a restart the game comes up as it was left: {again and {k: again.get(k) for k in want} }")
    errors = [l.strip() for name, _, _ in runs for l in open(os.path.join(out, f"{name}.log"), encoding="utf-8", errors="replace") if "Exception" in l]
    check(not errors, f"no exceptions in the game's logs {errors[:3]}")
    check(had_prefs, "the user's PlayerPrefs key was backed up and restored")
    lines.append(f"RESULT: {'PASS' if ok else 'FAIL'}")
    with open(os.path.join(out, "report.md"), "w", encoding="utf-8") as f:
        f.write("# settings\n\n" + "\n".join(lines) + "\n")
    print("\n".join(lines))
    return 0 if ok else 1


def package_diff(root, before):
    """run.txt's lines on the game's folder (--build-root): how many files it holds, and those changed, added or removed."""
    after = folder_hashes(root)
    diff = sorted(p for p in set(before) | set(after) if before.get(p) != after.get(p))
    return [f"package_root {root}", f"package_files {len(before)}", f"package_diff {' | '.join(diff) or 'none'}"]


def first_run_scenario(out, exe, root):
    """T83 (AC-P2). The game's first start on a computer: no PlayerPrefs (the key is exported, deleted for the run and
    imported back after), a data root nobody wrote (so no settings.json and no saves), no -screen-* flags. It has to come
    up without an error in the desktop's size, the F3 layer off. With --build-root its folder may not change."""
    import json
    data = os.path.join(out, "data")
    backup = os.path.join(out, "prefs-before.reg")
    quiet = {"stdout": subprocess.DEVNULL, "stderr": subprocess.DEVNULL}
    had_prefs = subprocess.call(["reg", "export", PREFS_KEY, backup, "/y"], **quiet) == 0
    before = folder_hashes(root) if root else None
    log, unity_log = os.path.join(out, "c0.jsonl"), os.path.join(out, "c0.log")
    try:
        subprocess.call(["reg", "delete", PREFS_KEY, "/f"], **quiet)
        no_prefs = subprocess.call(["reg", "query", PREFS_KEY], **quiet) != 0
        print("start c0: first start, no PlayerPrefs, a fresh data root")
        subprocess.call([exe, "-data-root", data, "-eventlog", log, "-logFile", unity_log, "-autoquit", "15"], timeout=60)
    finally:
        subprocess.call(["reg", "delete", PREFS_KEY, "/f"], **quiet)
        if had_prefs:
            subprocess.call(["reg", "import", backup], **quiet)
    rows = [json.loads(l) for l in open(log, encoding="utf-8")] if os.path.exists(log) else []
    lines, ok = [], True

    def check(cond, text):
        nonlocal ok
        ok &= bool(cond)
        lines.append(f"- {'PASS' if cond else 'FAIL'} {text}")

    check(no_prefs, "the game started with no PlayerPrefs key")
    first = next((r for r in rows if r.get("type") == "settings_state" and r.get("why") == "start"), None)
    check(first and first["mode"] == "FullScreenWindow" and (first["w"], first["h"]) == (first["desktopW"], first["desktopH"]),
          f"AC-P2: it came up in the desktop's size, a full-screen window ({first and (first['w'], first['h'], first['mode'])}, desktop {first and (first['desktopW'], first['desktopH'])})")
    path = os.path.join(data, "settings.json")
    saved = json.load(open(path, encoding="utf-8")) if os.path.exists(path) else {}
    check(saved.get("NetOverlay") is False, f"the F3 layer is off (settings.json written at the start: {os.path.exists(path)}, NetOverlay={saved.get('NetOverlay')})")
    errors = [r.get("text", "")[:120] for r in rows if r.get("type") == "log_error"]
    errors += [l.strip()[:120] for l in open(unity_log, encoding="utf-8", errors="replace") if "Exception" in l] if os.path.exists(unity_log) else []
    check(bool(rows) and not errors, f"AC-P2: no error and no exception ({len(rows)} event lines; {errors[:3]})")
    culture = next((r for r in rows if r.get("type") == "culture"), {})
    lines.append(f"- INFO the game ran in Windows' own culture: {culture.get('name')!r}, decimal {culture.get('decimal')!r}")
    if root:
        notes = dict(l.split(None, 1) for l in package_diff(root, before))
        check(notes["package_diff"] == "none" and int(notes["package_files"]) > 0,
              f"of the {notes['package_files']} files in the game's folder none changed: {notes['package_diff']} ({root})")
    check(True, f"the user's PlayerPrefs key was {'backed up and restored' if had_prefs else 'not there before and is not there after'}")
    lines.append(f"RESULT: {'PASS' if ok else 'FAIL'}")
    with open(os.path.join(out, "report.md"), "w", encoding="utf-8") as f:
        f.write("# first-run" + chr(10) * 2 + chr(10).join(lines) + chr(10))
    print(chr(10).join(lines))
    return 0 if ok else 1


def menu_loop_scenario(out, exe):
    """T46 (AC-U4). The game walks itself (-keys) three times from the menu into a solo level, opens the pause menu there
    and goes back to the main menu. Then: three servers started and gone, three battles, no game process left, and the mono
    heap on the last return to the menu within 20 % of the first. The user's PlayerPrefs key is restored after."""
    import json
    quiet = {"stdout": subprocess.DEVNULL, "stderr": subprocess.DEVNULL}
    backup = os.path.join(out, "prefs-before.reg")
    had_prefs = subprocess.call(["reg", "export", PREFS_KEY, backup, "/y"], **quiet) == 0
    waits = lambda n: ["wait"] * n
    loop = (["click:Tek oyunculu", "wait", "click:Başla", "click:Devam et"] + waits(7) + ["click:Ateş", "click:Hazır"] + waits(3)
            + ["click:1."] + waits(12) + ["esc", "wait", "click:Ana menüye dön"] + waits(6))
    keys = ",".join(loop * 3 + waits(4))
    log = os.path.join(out, "c0.jsonl")
    print("start c0: menu loop x3")
    try:
        subprocess.call([exe, "-screen-fullscreen", "0", "-screen-width", "1280", "-screen-height", "720", "-data-root", os.path.join(out, "c0-data"),
                         "-name", "Dongu_1", "-eventlog", log, "-logFile", os.path.join(out, "c0.log"), "-autoquit", "100",
                         "-keys", keys, "-keys-delay", "3"], timeout=140)
    finally:
        if had_prefs:
            subprocess.call(["reg", "import", backup], **quiet)
    rows = [json.loads(l) for l in open(log, encoding="utf-8")] if os.path.exists(log) else []
    lines, ok = [], True

    def check(cond, text):
        nonlocal ok
        ok &= bool(cond)
        lines.append(f"- {'PASS' if cond else 'FAIL'} {text}")

    ready = [r for r in rows if r.get("type") == "local_server" and r.get("state") == "ready"]
    stopped = [r for r in rows if r.get("type") == "local_server" and r.get("state") == "stopped"]
    battles, last = 0, None
    for r in rows:
        if r.get("type") == "cstate":
            if r.get("state") == "InBattle" and last != "InBattle":
                battles += 1
            last = r.get("state")
    pauses = [r for r in rows if r.get("type") == "key" and r.get("step") == "esc"]
    memory = [r["monoMB"] for r in rows if r.get("type") == "menu_return"]
    check(len(ready) == 3 and len(stopped) >= 3, f"three games, each with its own server started and stopped ({len(ready)} started, {len(stopped)} stopped)")
    check(battles == 3, f"three battles reached ({battles})")
    check(len(pauses) == 3, f"the pause menu opened in each ({len(pauses)})")
    pids = [r["pid"] for r in rows if r.get("type") == "local_server" and r.get("state") == "starting"]
    left = [pid for pid in pids if wait_gone(pid, 6) is None]
    check(not left, f"no server left running after the game (servers {pids}, left {left})")
    check(len(memory) >= 3 and memory[-1] <= memory[0] * 1.2,
          f"AC-U4: mono heap on returning to the menu: {[round(m, 1) for m in memory]} MB (the last within 20 % of the first)")
    looks = [r["profile"] for r in rows if r.get("type") == "look"]
    # T58, T70: the menu lit by its Highland backdrop; joined, the arena's light till the level brings its biome's; back on the menu, the arena's, then the backdrop's
    check(looks == ["Arena", "Highland"] + ["Arena", "Highland", "Arena", "Highland"] * 3, f"T58/T70: the menu by its backdrop, each level by its biome, the lobby by the arena: {looks}")
    ups = [r for r in rows if r.get("type") == "menu_backdrop" and r.get("state") == "up"]
    downs = [r for r in rows if r.get("type") == "menu_backdrop" and r.get("state") == "down"]
    check(len(ups) == 4 and len(downs) == 3, f"T70: the menu's backdrop up at the start and on each return, down at each game ({len(ups)} up, {len(downs)} down)")
    check(bool(ups) and ups[0]["seconds"] <= 5, f"T70: the menu with its backdrop up {ups[0]['seconds'] if ups else float('nan'):.1f} s after the start (limit 5 s)")
    scenes = [r["scenes"] for r in ups] + [r["scenes"] for r in rows if r.get("type") == "level_scene"]
    check(len(scenes) == 7 and all(s == "Boot,Biome_Highland" for s in scenes), f"T70: no scene left behind: the backdrop's and each level's up with only Boot ({scenes})")
    errors = [l.strip() for l in open(os.path.join(out, "c0.log"), encoding="utf-8", errors="replace") if "Exception" in l] if os.path.exists(os.path.join(out, "c0.log")) else []
    check(not errors, f"no exceptions in the game's log {errors[:3]}")
    check(had_prefs, "the user's PlayerPrefs key was backed up and restored")
    lines.append(f"RESULT: {'PASS' if ok else 'FAIL'}")
    with open(os.path.join(out, "report.md"), "w", encoding="utf-8") as f:
        f.write("# menu-loop" + chr(10) * 2 + chr(10).join(lines) + chr(10))
    print(chr(10).join(lines))
    return 0 if ok else 1


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("scenario", choices=SCENARIOS)
    ap.add_argument("--net", default="local", choices=["local", "rtt100", "rtt200loss2"])
    ap.add_argument("--port", type=int, default=7770)
    ap.add_argument("--duration", type=float, default=None)
    ap.add_argument("--server-args", default="")
    ap.add_argument("--client-args", default="", help="T48: appended to the first client only (the one measured), e.g. \"-quality low -screen-width 1920 -screen-height 1080\"")
    ap.add_argument("--exe", default="dev", choices=EXES)
    ap.add_argument("--build-root", default=None, help="T83: the folder the package was unpacked to (with --exe release)")
    ap.add_argument("--connect-via", default=None, help="T127: the clients ask for the server at this address (a tunnel's IP:port or name:port)")
    args = ap.parse_args()
    root = os.path.abspath(args.build_root) if args.build_root else None
    if root:
        if args.exe != "release":
            ap.error("--build-root is the release package: pass --exe release")
        found = sorted(os.path.join(d, "ElementGuardians.exe") for d, _, files in os.walk(root) if "ElementGuardians.exe" in files)
        if not found:
            ap.error(f"no ElementGuardians.exe under {root}")
        EXES["release"] = (found[0], found[0])

    duration, clients = SCENARIOS[args.scenario]
    duration = args.duration or duration
    extra_server = args.server_args.split()
    server_exe, client_exe = EXES[args.exe]
    host = next((c for c in clients if c[3][:2] in (["-auto", "host"], ["-auto", "solo"])), None)   # the game that starts the server
    if host and (args.net != "local" or extra_server):
        ap.error("the game passes neither -netsim nor --server-args on to the server it starts")
    if args.scenario == "version" and args.exe == "release":
        ap.error("a release build ignores -fake-version: this scenario needs the development build")
    out = out_dir(args.scenario, args.net, args.server_args, args.exe, args.connect_via)
    if args.scenario == "save":
        shutil.rmtree(SAVES, ignore_errors=True)   # start from no saves; save-reload reads what this run wrote
    if args.scenario == "campaign-1":
        shutil.rmtree(CAMPAIGN_SAVES, ignore_errors=True)
    if args.scenario == "solo-ally":
        shutil.rmtree(SOLO_SAVES, ignore_errors=True)
    shutil.rmtree(out, ignore_errors=True)
    os.makedirs(out)
    if args.scenario == "settings":
        sys.exit(settings_scenario(out, client_exe))
    if args.scenario == "menu-loop":
        sys.exit(menu_loop_scenario(out, client_exe))
    if args.scenario == "first-run":
        sys.exit(first_run_scenario(out, client_exe, root))
    package = folder_hashes(root) if root else None   # T83: the game's folder before the run
    common = ["-netsim", args.net]

    notes = [f"via {args.connect_via}"] if args.connect_via else []   # run.txt lines: what the checker cannot read in a log
    game = os.path.join(out, COPIES[args.scenario]) if args.scenario in COPIES else None
    if game:
        shutil.copytree(os.path.dirname(client_exe), game)
        client_exe = os.path.join(game, os.path.basename(client_exe))
        notes.append(f"game_path {game}")
    if args.scenario == "readonly-dir":
        before = folder_hashes(game)
        lock(game, True)
        notes.append(f"folder_locked new_file={'refused' if refused(lambda: open(os.path.join(game, 'probe.tmp'), 'w')) else 'written'} "
                     f"old_file={'refused' if refused(lambda: open(client_exe, 'ab')) else 'opened'}")
    busy = None
    if args.scenario == "port-busy":   # somebody else has the first port
        busy = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        busy.bind(("0.0.0.0", args.port))
        notes.append(f"busy_port {args.port}")

    procs = {}
    port, lan, server_pid = args.port, lan_address(), None
    pending = sorted(clients, key=lambda c: c[1])

    def start_client(spec, autoquit):
        """Every process gets a -data-root of its own: a test never touches the user's saves and settings. -fps 120 is the
        game's own default cap; until T40 FishNet lifted every client to 500 once it connected, whatever -fps said."""
        name, _, _, extra = spec
        if args.client_args and spec is clients[0]:
            extra = extra + args.client_args.split()
        extra = [args.connect_via if args.connect_via and a == "{lan}:{port}" else a.replace("{port}", str(port)).replace("{lan}", str(lan)) for a in extra]
        size = [] if "-screen-width" in extra else ["-screen-width", "640", "-screen-height", "360"]   # a flag given once: the first one counts
        cmd = [client_exe, "-screen-fullscreen", "0"] + size + ["-bot"] + ([] if "-auto" in extra else ["-connect", args.connect_via or f"127.0.0.1:{port}"]) + [
               "-data-root", os.path.join(out, f"{name}-data"), "-eventlog", os.path.join(out, f"{name}.jsonl"),
               "-logFile", os.path.join(out, f"{name}.log"), "-autoquit", str(int(autoquit))] + ([] if "-fps" in extra else ["-fps", "120"]) + common + extra
        print(f"start {name}:", " ".join(extra))
        procs[name] = subprocess.Popen(cmd)
        pending.remove(spec)

    # Client delays count from the moment the server is actually listening.
    boot = time.time()
    if host:
        start_client(host, duration + 20)
        server_log = None
        while time.time() - boot < 60 and server_log is None:
            ready = hosted_server(os.path.join(out, f"{host[0]}.jsonl"))
            if ready:
                port, server_pid = ready
                server_log = os.path.join(out, f"{host[0]}-data", "logs", f"server-{port}.jsonl")   # where the game tells its server to write
            time.sleep(0.25)
    else:
        seed = [] if "-seed" in extra_server else ["-seed", "42"]
        # -data-root: a test server keeps its saves in the report folder, never in the user's own (a scenario's -saves still wins).
        server_cmd = [server_exe, "-server", "-batchmode", "-nographics", "-port", str(port)] + seed + ["-data-root", out,
                      "-eventlog", os.path.join(out, "server.jsonl"), "-logFile", os.path.join(out, "server.log")] + common + ([] if args.scenario.startswith(("campaign", "solo-ally")) else ["-arena"]) + SERVER_ARGS.get(args.scenario, []) + extra_server
        print("start server:", " ".join(server_cmd[1:]))
        procs["server"] = subprocess.Popen(server_cmd)
        server_log = os.path.join(out, "server.jsonl")
        while time.time() - boot < 60:
            if os.path.exists(server_log) and '"type":"server_started"' in open(server_log, encoding="utf-8").read():
                break
            time.sleep(0.25)
    print(f"server listening after {time.time() - boot:.1f}s" if server_log else "the game's own server never got ready")

    def outlived(end_game):
        """Seconds the host's server went on after `end_game()` ended its game; None when it was still there 6 s later."""
        begin = time.time()
        end_game()
        return time.time() - begin if wait_gone(server_pid, 6) is not None else None

    start = time.time()
    killed = set()
    kill_ticks = {}
    ended, gone = None, None   # how the host's game ended (killed | closed), and what `outlived` said
    try:
        while time.time() - start < duration:
            now = time.time() - start
            for spec in list(pending):
                name, delay, kill_at, extra = spec
                if now >= delay:
                    start_client(spec, duration - delay + 5)
            for name, delay, kill_at, _ in clients:
                if kill_at is not None and now >= kill_at and name in procs and name not in killed:
                    kill_tick = last_server_tick(server_log) if server_log else 0
                    print(f"[{now:5.1f}s] KILL {name} at server tick {kill_tick} (simulated crash / leave mid-battle)")
                    if host and name == host[0] and server_pid:   # AC-A3: the game could not say goodbye
                        ended, gone = "killed", outlived(procs[name].kill)
                    else:
                        procs[name].kill()
                    killed.add(name)
                    kill_ticks[name] = kill_tick
            if "server" in procs and procs["server"].poll() is not None:
                print("server exited early with", procs["server"].returncode)
                break
            time.sleep(0.5)
    finally:
        quiet = {"stdout": subprocess.DEVNULL, "stderr": subprocess.DEVNULL}
        # The game that hosts is closed first, the way its window is (WM_CLOSE): a normal exit, the others still connected.
        if host and server_pid and ended is None and procs[host[0]].poll() is None:
            ended, gone = "closed", outlived(lambda: subprocess.call(["taskkill", "/PID", str(procs[host[0]].pid)], **quiet))
            try:
                procs[host[0]].wait(5)   # it writes how its server ended, then ends itself
            except subprocess.TimeoutExpired:
                pass
        for name, p in procs.items():
            if p.poll() is None:
                p.terminate()
        time.sleep(1.5)
        for p in procs.values():
            if p.poll() is None:
                p.kill()
        # No server a game started may be left behind: it would hold the port of the next run.
        leftover = []
        for name in procs:
            own = hosted_server(os.path.join(out, f"{name}.jsonl"))
            if own and wait_gone(own[1], 6) is None:
                subprocess.call(["taskkill", "/F", "/PID", str(own[1])], **quiet)
                leftover.append(name)
        if busy:
            busy.close()

    if root:
        notes += package_diff(root, package)
    if args.scenario == "readonly-dir":
        after = folder_hashes(game)
        lock(game, False)
        diff = sorted(p for p in set(before) | set(after) if before.get(p) != after.get(p))
        notes.append(f"folder_files {len(before)}")
        notes.append(f"folder_diff {' | '.join(diff) or 'none'}")
    with open(os.path.join(out, "run.txt"), "w", encoding="utf-8") as f:
        f.write(f"scenario={args.scenario} net={args.net} exe={args.exe} duration={duration}s killed={sorted(killed)}\n")
        for name, tick in kill_ticks.items():
            f.write(f"kill_tick {name} {tick}\n")
        if host:   # who the host was, and how its server ended
            f.write(f"host {host[0]} pid {procs[host[0]].pid}\nlan {lan}\n")
            f.write(f"hosted_server pid {server_pid} ended {ended} gone_after {'never' if gone is None else f'{gone:.2f}'} leftover {','.join(leftover) or 'none'}\n")
        f.write("".join(n + "\n" for n in notes))
    checker = os.path.join(ROOT, "Tools", "check_events.py")
    rc = subprocess.call([sys.executable, checker, args.scenario, out, args.net])
    sys.exit(rc)


if __name__ == "__main__":
    main()
