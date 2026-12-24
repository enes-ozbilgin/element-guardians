"""Runs the process scenarios across the three network profiles and writes ../Build/Reports/MATRIX.md.

    python Tools/run_matrix.py [--quick] [--only basic,npc40,...]

--only load-sweep runs the T78 load points (Tools/perf_report.py draws them).

--quick keeps the local rows; --only runs just those scenarios or report folders (switch-local-seed5-random) (run it piece by piece: memory, plan §8). Results are
kept in ../Build/Reports/matrix.json, so MATRIX.md always lists every row: the newest result of each, or NOT RUN.
Each row links to the per-run report.md produced by check_events.py. Nothing is marked passed unless it ran.
"""
import json
import os
import subprocess
import sys
import time

from smoke import BUILD, out_dir

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
REPORTS = os.path.join(BUILD, "Reports")
STORE = os.path.join(REPORTS, "matrix.json")

RUNS = [
    # (scenario, net, extra server args)
    ("thirdclient", "local", ""), ("basic", "local", ""), ("cheats", "local", ""), ("disconnect", "local", ""),
    ("phase", "local", "-debug-boss-hp 0.56"), ("fight", "local", ""), ("loop3", "local", "-debug-boss-hp 0.3"),
    ("thirdclient", "rtt100", ""), ("basic", "rtt100", ""), ("cheats", "rtt100", ""), ("disconnect", "rtt100", ""), ("phase", "rtt100", "-debug-boss-hp 0.56"),
    ("thirdclient", "rtt200loss2", ""), ("basic", "rtt200loss2", ""), ("cheats", "rtt200loss2", ""), ("disconnect", "rtt200loss2", ""),
    ("phase", "rtt200loss2", "-debug-boss-hp 0.56"), ("loop3", "rtt200loss2", "-debug-boss-hp 0.3"),
    # T104 (AC-BM5, AC-BM6): the Magma Titan walks; the boss as drawn and the own character's prediction while it does
    *[("phase", n, "-debug-boss boss.magma_titan") for n in ("local", "rtt100", "rtt200loss2")],
    # v2: weapons, shop, saves, the AI ally, AC-M5 load, the five-level campaign chain (each level goes on from the one before's saves)
    ("sword", "local", ""), ("staff", "local", ""), ("shop", "local", ""), ("save", "local", ""), ("save-reload", "local", ""),
    ("solo-arena", "local", ""), ("npc40", "local", ""), ("npc40", "rtt200loss2", ""),
    ("campaign-1", "local", ""), ("campaign-1-reload", "local", ""), ("campaign-2", "local", ""), ("campaign-3", "local", ""),
    ("campaign-3-reload", "local", ""), ("campaign-4", "local", ""), ("campaign-5", "local", ""), ("solo-ally", "local", ""),
    # AC-L1..L4: 5 seeds, the learning boss and the random one (Tools/learning_report.py reads these)
    *[(s, "local", f"-seed {n} -boss-policy {p}") for s in ("melee-only", "ranged-only", "switch") for n in range(1, 6) for p in ("linucb", "random")],
    # T33 (AC-ML1…ML4): the final boss, the trained model and the random picker, 5 seeds (ml-melee before ml-ranged:
    # the ranged run's report compares the two; the last ml-heldout run sums the five seeds)
    *[(s, "local", f"-seed {n} -boss-policy {p}") for s in ("ml-melee", "ml-ranged", "ml-switch", "ml-heldout") for n in range(1, 6) for p in ("model", "random")],
    # v3 (T79): the one exe (host, single player, lifecycle), the market windows, rejoin, menus and settings, the AI players
    # under load, the 10-minute soak (AC-R9); AC-R1: basic on the UNITY_SERVER build too, in the three profiles
    *[(s, "local", "") for s in ("single-host", "single-solo", "orphan", "port-busy", "version", "readonly-dir", "unicode-path",
                                 "rejoin", "shop-ui", "menu-loop", "settings", "npc40-ai", "soak")],
    *[("basic", n, "", "server") for n in ("local", "rtt100", "rtt200loss2")],
    # T78 (AC-R2, AC-R3): the load sweep, 0..80 NPCs x 1 and 2 players x the one exe's server role (dev) and UNITY_SERVER (server)
    *[(f"load-{c}", "local", f"-debug-wave {n}", exe) for exe in ("dev", "server") for c in (1, 2) for n in (0, 10, 20, 40, 80)],
]


def main():
    quick = "--quick" in sys.argv
    only = sys.argv[sys.argv.index("--only") + 1].split(",") if "--only" in sys.argv else None
    runs = [r for r in RUNS if (not quick or r[1] == "local") and (only is None or r[0] in only or os.path.basename(out_dir(*r)) in only
                                                                   or "load-sweep" in only and r[0].startswith("load-"))]
    try:
        store = json.load(open(STORE, encoding="utf-8"))
    except (OSError, ValueError):
        store = {}
    ok = True
    for scenario, net, server_args, *exe in runs:
        start = time.time()
        cmd = [sys.executable, os.path.join(ROOT, "Tools", "smoke.py"), scenario, "--net", net] + (["--exe", exe[0]] if exe else [])
        if server_args:
            cmd += ["--server-args", server_args]
        rc = subprocess.call(cmd, cwd=ROOT, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        folder = os.path.basename(out_dir(scenario, net, server_args, *exe))
        report = os.path.join(REPORTS, folder, "report.md")
        fails = [l[len("- FAIL "):].strip() for l in open(report, encoding="utf-8") if l.startswith("- FAIL")] if os.path.exists(report) else []
        status = "PASS" if rc == 0 else ("FAIL" if os.path.exists(report) else "NOT RUN")
        ok &= status == "PASS"
        store[folder] = {"status": status, "secs": int(time.time() - start), "fails": fails, "when": time.strftime("%Y-%m-%d %H:%M")}
        json.dump(store, open(STORE, "w", encoding="utf-8"), indent=1)
        print(f"{folder:34s} {status} ({store[folder]['secs']} s) {'; '.join(fails)}", flush=True)

    with open(os.path.join(REPORTS, "MATRIX.md"), "w", encoding="utf-8") as f:
        f.write("# Process test matrix\n\nOne dedicated server process + separate client processes per run. "
                "Network profiles use FishNet LatencySimulator on every process (see plan 7.3). "
                "Reproduce a row: `python Tools/smoke.py <scenario> --net <network> --server-args \"<server args>\"` (default seed 42).\n\n")
        f.write("| Scenario | Network | Server args | Result | Duration | Run at | Failed checks |\n|---|---|---|---|---|---|---|\n")
        for scenario, net, args, *exe in RUNS:
            folder = os.path.basename(out_dir(scenario, net, args, *exe))
            x = store.get(folder, {"status": "NOT RUN", "secs": "-", "fails": [], "when": "-"})
            f.write(f"| [{scenario}]({folder}/report.md) | {net} | {args or '-'}{' (--exe ' + exe[0] + ')' if exe else ''} | {x['status']} | {x['secs']} s | {x['when']} | {'<br>'.join(x['fails']) or '-'} |\n")
    sys.exit(0 if ok else 1)


if __name__ == "__main__":
    main()
