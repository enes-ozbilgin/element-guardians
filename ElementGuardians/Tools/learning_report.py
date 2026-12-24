"""Learning report for the boss (SPEC-v2 §4.5, AC-L1..L4) from smoke runs of the learning scenarios.

    for s in 1 2 3 4 5; do for p in linucb random; do
        python Tools/smoke.py melee-only --server-args "-seed $s -boss-policy $p"; done; done   # same for ranged-only, switch
    python Tools/learning_report.py [../Build/Reports]

Reads every <scenario>-<net>-seed<N>-<policy>/server.jsonl (boss_decision lines, damage both ways, battle time) and
the bots' bot_style switch tick, prints the AC table and writes <reports>/learning/report.md and <scenario>.png
(per decision: share of seeds picking the quake wave / the ranged counters / an own attack, and the mean cumulative reward).
"""
import glob
import json
import os
import re
import sys
from collections import defaultdict

import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt

QUAKE, RANGED = 1021, {1022, 1023, 1024}
COUNTERS = RANGED | {QUAKE}
TICK_RATE = 30
SCENARIOS = ("melee-only", "ranged-only", "switch")


def load(folder):
    decisions, damage, taken, policy, started, battle_ticks, last_tick = [], 0.0, 0.0, None, None, 0, 0
    with open(os.path.join(folder, "server.jsonl"), encoding="utf-8") as f:
        for line in f:
            try:
                e = json.loads(line)
            except ValueError:
                continue
            last_tick = max(last_tick, e.get("tick", 0))
            t = e["type"]
            if t == "boss_policy":
                policy = e["policy"]
            elif t == "boss_decision":
                decisions.append(e)
            elif t == "ev" and e["ev"] == "Damage" and e["b"] == -100 and e["a"] >= 0:
                damage += e["f1"]
            elif t == "ev" and e["ev"] == "Damage" and e["a"] == -100:
                taken += e["f1"]
            elif t == "match" and e["note"] == "Started":
                started = e["tick"]
            elif t == "match" and e["note"] == "Finished" and started is not None:
                battle_ticks += e["tick"] - started
                started = None
    if started is not None:
        battle_ticks += last_tick - started
    switch = None
    for c in ("c0", "c1"):
        path = os.path.join(folder, f"{c}.jsonl")
        if os.path.exists(path):
            for line in open(path, encoding="utf-8"):
                if '"bot_style"' in line:
                    tick = json.loads(line)["tick"]
                    switch = tick if switch is None else min(switch, tick)
    decisions.sort(key=lambda d: d["tick"])
    return {"policy": policy, "decisions": decisions, "damage": damage, "taken": taken, "battle_s": battle_ticks / TICK_RATE, "switch": switch}


def counter_share(picks, good):
    c = [a for a in picks if a in COUNTERS]
    return sum(1 for a in c if good(a)) / len(c) if c else 0.0


def main():
    reports = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(__file__), "..", "..", "Build", "Reports")
    out = os.path.join(reports, "learning")
    os.makedirs(out, exist_ok=True)
    runs = defaultdict(dict)   # (scenario, policy) -> seed -> run
    for folder in glob.glob(os.path.join(reports, "*-seed*")):
        m = re.match(r"(.+?)-(local|rtt100|rtt200loss2)-seed(\d+)(?:-(\w+))?$", os.path.basename(folder))
        if not m or m.group(1) not in SCENARIOS or not os.path.exists(os.path.join(folder, "server.jsonl")):
            continue
        run = load(folder)
        runs[(m.group(1), (run["policy"] or m.group(4) or "LinUcb").lower())][int(m.group(3))] = run

    lines = ["| AC | Senaryo | Seed sonuçları | Sonuç |", "|---|---|---|---|"]

    def ac(name, scenario, measure):
        seeds = runs.get((scenario, "linucb"), {})
        cells, ok = [], bool(seeds)
        for s in sorted(seeds):
            value, passed = measure(seeds[s])
            cells.append(f"s{s}: {value}")
            ok &= passed
        lines.append(f"| {name} | {scenario} | {', '.join(cells) or 'koşu yok'} | {'GEÇTİ' if ok else 'KALDI'} |")

    def window(run):
        picks = [d["attack"] for d in run["decisions"]]
        return picks[10:30], len(picks)

    def l1(run):
        w, n = window(run)
        v = counter_share(w, lambda a: a == QUAKE)
        return (f"{v:.0%}" if n >= 30 else f"{v:.0%} ({n} karar)"), n >= 30 and v >= 0.7

    def l2(run):
        w, n = window(run)
        v = counter_share(w, lambda a: a in RANGED)
        return (f"{v:.0%}" if n >= 30 else f"{v:.0%} ({n} karar)"), n >= 30 and v >= 0.7

    def l3(run):
        if run["switch"] is None:
            return "geçiş yok", False
        after = [d["attack"] for d in run["decisions"] if d["tick"] >= run["switch"]][:15]
        r, q = sum(a in RANGED for a in after), sum(a == QUAKE for a in after)
        return f"uzak {r} / sarsma {q} ({len(after)} karar)", len(after) == 15 and r > q

    ac("AC-L1", "melee-only", l1)
    ac("AC-L2", "ranged-only", l2)
    ac("AC-L3", "switch", l3)
    for scenario in SCENARIOS:   # AC-L4: damage trade = damage to players / damage the boss took, learner vs random
        trade, info = {}, {}
        for policy in ("linucb", "random"):
            seeds = runs.get((scenario, policy), {}).values()
            dealt, took = sum(r["damage"] for r in seeds), sum(r["taken"] for r in seeds)
            trade[policy] = dealt / took if took else None
            info[policy] = f"{dealt:.0f}/{took:.0f}"
        if trade["linucb"] and trade["random"]:
            gain = trade["linucb"] / trade["random"] - 1
            lines.append(f"| AC-L4 | {scenario} | takas öğrenen {trade['linucb']:.2f} ({info['linucb']}) / rastgele {trade['random']:.2f} ({info['random']}) = {gain:+.0%} | {'GEÇTİ' if gain >= 0.25 else 'KALDI'} |")
        else:
            lines.append(f"| AC-L4 | {scenario} | iki politikanın koşusu da gerekli | KALDI |")

    for scenario in SCENARIOS:
        fig, axes = plt.subplots(1, 3, figsize=(15, 4))
        for ax, policy in zip(axes[:2], ("linucb", "random")):
            seeds = list(runs.get((scenario, policy), {}).values())
            n = max((len(r["decisions"]) for r in seeds), default=0)
            share = {k: [] for k in ("Sarsma", "Uzak karşı hamleler", "Kendi saldırıları")}
            for i in range(n):
                picks = [r["decisions"][i]["attack"] for r in seeds if i < len(r["decisions"])]
                share["Sarsma"].append(sum(a == QUAKE for a in picks) / len(picks))
                share["Uzak karşı hamleler"].append(sum(a in RANGED for a in picks) / len(picks))
                share["Kendi saldırıları"].append(sum(a not in COUNTERS for a in picks) / len(picks))
            if n:
                ax.stackplot(range(1, n + 1), *share.values(), labels=share.keys(), alpha=0.85)
            ax.set_title(f"{scenario} · {policy}: karar başına kol payı ({len(seeds)} seed)")
            ax.set_xlabel("karar"); ax.set_ylim(0, 1)
            ax.legend(loc="upper right", fontsize=7)
        for policy in ("linucb", "random"):
            seeds = list(runs.get((scenario, policy), {}).values())
            n = min((len(r["decisions"]) for r in seeds), default=0)
            if n:
                cum = [sum(sum(d["reward"] for d in r["decisions"][: i + 1]) for r in seeds) / len(seeds) for i in range(n)]
                axes[2].plot(range(1, n + 1), cum, label=policy)
        axes[2].set_title("ortalama kümülatif ödül"); axes[2].set_xlabel("karar"); axes[2].legend()
        fig.tight_layout()
        fig.savefig(os.path.join(out, f"{scenario}.png"), dpi=110)
        plt.close(fig)

    text = "\n".join(lines)
    with open(os.path.join(out, "report.md"), "w", encoding="utf-8") as f:
        f.write("# Öğrenen boss raporu\n\n" + text + "\n")
    print(text)
    print("grafikler:", out)


if __name__ == "__main__":
    main()
