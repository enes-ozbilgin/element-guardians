"""T78 (AC-R2, AC-R3): the server's tick time, memory and CPU against load, from the load-sweep runs.

    python Tools/run_matrix.py --only load-sweep     # the 20 points (about 30 min)
    python Tools/perf_report.py                       # docs/perf/load_table.md, tick_vs_load.png, memory_cpu_vs_load.png
    python Tools/perf_report.py --selftest

A point is one run: ../Build/Reports/load-<players>-local-wave<NPCs>[-server]/server.jsonl. Only the perf windows (300 ticks
each) that lie wholly after the first match started are counted: tick p50 is their median p50, tick p95 their worst p95,
memory the largest working set, CPU the mean over the windows (100 % = one core busy).
"""
import glob
import json
import os
import re
import statistics
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
REPORTS = os.path.abspath(os.path.join(ROOT, "..", "Build", "Reports"))
OUT = os.path.abspath(os.path.join(ROOT, "..", "docs", "perf"))
WINDOW = 300
SERVERS = {"dev": "one exe (-server)", "server": "UNITY_SERVER build"}
FOLDER = re.compile(r"load-(\d)-local-wave(\d+)(?:-(server))?$")


def point(rows):
    """What a run's server log says about its load point, or None when no perf window lies in a battle."""
    starts = [x["tick"] for x in rows if x["type"] == "match" and x.get("note") == "Started"]
    perf = [x for x in rows if x["type"] == "perf" and starts and x["tick"] - WINDOW >= starts[0]]
    if not perf:
        return None
    cpu = [x["cpuPct"] for x in perf if "cpuPct" in x]
    return {"npcs": max((x["spawned"] for x in rows if x["type"] == "debug_wave"), default=0),
            "p50": statistics.median(x["p50Ms"] for x in perf), "p95": max(x["p95Ms"] for x in perf),
            "mem": max(x.get("procMB", float("nan")) for x in perf), "cpu": statistics.mean(cpu) if cpu else float("nan"),
            "windows": len(perf)}


def load(path):
    rows = []
    for line in open(path, encoding="utf-8"):
        try:
            rows.append(json.loads(line))
        except ValueError:
            pass   # a line cut by the process's end
    return rows


def collect():
    points = []
    for folder in sorted(glob.glob(os.path.join(REPORTS, "load-*"))):
        m = FOLDER.match(os.path.basename(folder))
        log = os.path.join(folder, "server.jsonl")
        if not m or not os.path.exists(log):
            continue
        p = point(load(log))
        if p is None:
            print("no battle window:", folder)
            continue
        p.update(players=int(m.group(1)), wave=int(m.group(2)), server=m.group(3) or "dev")
        points.append(p)
    return sorted(points, key=lambda p: (p["server"], p["players"], p["wave"]))


def table(points):
    lines = ["# Server load sweep (T78, AC-R2, AC-R3)", "",
             "Server tick time, process memory (working set) and CPU on the arena test bed, two bots or one, the NPC wave from "
             "`-debug-wave`. Only the 10 s perf windows after the first match started count: tick p50 is their median, p95 their "
             "worst, CPU their mean (100 % = one core). The server and the clients share one machine.", "",
             "Reproduce a point: `python Tools/smoke.py load-<players> --server-args \"-debug-wave <NPCs>\" --exe <dev|server>`; "
             "all of them: `python Tools/run_matrix.py --only load-sweep`, then `python Tools/perf_report.py`.", "",
             "| Server | Players | NPCs | Tick p50 (ms) | Tick p95 (ms) | Memory (MB) | CPU (% of a core) | Windows |",
             "|---|---|---|---|---|---|---|---|"]
    for p in points:
        lines.append(f"| {SERVERS[p['server']]} | {p['players']} | {p['npcs']} | {p['p50']:.3f} | {p['p95']:.3f} | {p['mem']:.0f} | {p['cpu']:.1f} | {p['windows']} |")
    lines += ["", "![Tick time against load](tick_vs_load.png)", "", "![Memory and CPU against load](memory_cpu_vs_load.png)", ""]
    return "\n".join(lines)


def charts(points):
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    ink, muted, grid = "#191919", "#666666", "#e7e7e7"
    color = {"dev": "#257de0", "server": "#eb6834"}   # validated categorical slots (dataviz palette); line style = players
    plt.rcParams.update({"font.size": 10, "text.color": ink, "axes.labelcolor": muted, "xtick.color": muted, "ytick.color": muted,
                         "axes.edgecolor": grid, "axes.titlecolor": ink})

    def panel(ax, key, title, unit, limit=None):
        for server in ("dev", "server"):
            for players in (1, 2):
                s = [p for p in points if p["server"] == server and p["players"] == players]
                if s:
                    ax.plot([p["npcs"] for p in s], [p[key] for p in s], color=color[server], lw=2, ls="-" if players == 2 else "--",
                            marker="o" if players == 2 else "s", ms=6, label=f"{SERVERS[server]}, {players} player{'s' * (players > 1)}")
        if limit:
            ax.axhline(limit[0], color=muted, lw=1, ls=":")
            ax.annotate(limit[1], (0, limit[0]), xytext=(2, 3), textcoords="offset points", color=muted, fontsize=9)
        ax.set_title(title, loc="left", fontsize=11)
        ax.set_xlabel("NPCs alive at the start of each match")
        ax.set_ylabel(unit)
        ax.set_xticks(sorted({p["npcs"] for p in points}))
        ax.set_ylim(bottom=0)
        ax.grid(axis="y", color=grid, lw=0.8)
        ax.spines[["top", "right"]].set_visible(False)

    os.makedirs(OUT, exist_ok=True)
    fig, axes = plt.subplots(1, 2, figsize=(11, 4.2))
    panel(axes[0], "p50", "Server tick time, median (p50)", "ms")
    panel(axes[1], "p95", "Server tick time, p95 (worst 10 s window)", "ms", (5, "limit 5 ms (AC-R2)"))
    axes[1].legend(frameon=False, fontsize=9, loc="upper left", bbox_to_anchor=(0, 0.9))
    fig.tight_layout()
    fig.savefig(os.path.join(OUT, "tick_vs_load.png"), dpi=150)
    fig, axes = plt.subplots(1, 2, figsize=(11, 4.2))
    panel(axes[0], "mem", "Server process memory (largest working set)", "MB")
    panel(axes[1], "cpu", "Server CPU (mean over the battle)", "% of one core")
    axes[0].legend(frameon=False, fontsize=9, loc="lower right")
    fig.tight_layout()
    fig.savefig(os.path.join(OUT, "memory_cpu_vs_load.png"), dpi=150)


def selftest():
    rows = [{"type": "perf", "tick": 300, "p50Ms": 9, "p95Ms": 99, "procMB": 9999},   # before the battle: not counted
            {"type": "match", "tick": 385, "note": "Started"}, {"type": "debug_wave", "tick": 385, "spawned": 40},
            {"type": "perf", "tick": 600, "p50Ms": 8, "p95Ms": 88, "procMB": 8888},   # straddles the start: not counted
            {"type": "perf", "tick": 900, "p50Ms": 0.4, "p95Ms": 1.0, "procMB": 300, "cpuPct": 20},
            {"type": "perf", "tick": 1200, "p50Ms": 0.6, "p95Ms": 2.0, "procMB": 310, "cpuPct": 30},
            {"type": "perf", "tick": 1500, "p50Ms": 0.5, "p95Ms": 1.5, "procMB": 305, "cpuPct": 40},
            {"type": "match", "tick": 1400, "note": "Started"}, {"type": "debug_wave", "tick": 1400, "spawned": 40}]
    p = point(rows)
    assert p == {"npcs": 40, "p50": 0.5, "p95": 2.0, "mem": 310, "cpu": 30, "windows": 3}, p
    assert point([{"type": "perf", "tick": 300, "p50Ms": 1, "p95Ms": 1}]) is None, "no match: no point"
    assert point(rows[:1] + rows[1:2]) is None, "no window after the start"
    assert point([r for r in rows if r["type"] != "debug_wave"])["npcs"] == 0, "no wave: 0 NPCs"
    m = FOLDER.match("load-2-local-wave80-server")
    assert m and m.groups() == ("2", "80", "server") and FOLDER.match("load-1-local-wave0").groups() == ("1", "0", None)
    assert not FOLDER.match("load-1-rtt100-wave0")
    print("selftest PASS")


if __name__ == "__main__":
    if "--selftest" in sys.argv:
        selftest()
        sys.exit()
    pts = collect()
    if not pts:
        sys.exit("no load points: run python Tools/run_matrix.py --only load-sweep first")
    charts(pts)
    open(os.path.join(OUT, "load_table.md"), "w", encoding="utf-8").write(table(pts))
    print(f"{len(pts)} points -> {OUT}")
