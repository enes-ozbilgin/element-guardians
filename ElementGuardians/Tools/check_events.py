"""Evidence checker for Tools/smoke.py runs. Compares server and client JSONL logs by event id and server tick.

    python Tools/check_events.py <scenario> <report dir> <net profile>

Writes <report dir>/report.md and exits 1 if any hard check fails. Transient differences caused by latency
(a client showing an older value for a moment) are counted separately from persistent divergence.
"""
import glob
import json
import os
import re
import statistics
import sys
from collections import Counter, defaultdict

DT = 1 / 30
SUMMONS = {829, 823}   # NPCs a boss calls into its own arena (the Root Guardian's saplings and boars)
BIOMES = ("Highland", "Forest", "Desert", "Tundra", "Volcano")   # the campaign's levels in order (their BiomeAssets' names)
LIMITS = {  # plan 7.3: fixed before looking at results. latency_p95: the server's pose drawn (v1 AC-N6; T76: while it is followed)
    "local": {"latency_p95": 100, "rtt": (0, 25)},
    "rtt100": {"latency_p95": 250, "rtt": (80, 120)},
    "rtt200loss2": {"latency_p95": 450, "rtt": (160, 240)},
}
PREDICTED_LATENCY_P95 = 50   # T76 (AC-F1): the own character as predicted, in every profile
TUNNEL_RTT = 100   # T127 (AC-TN2): the median RTT through a tunnel (playit.gg), ms
PREDICTION_ERROR, PREDICTION_SHARE = 0.10, 0.05   # AC-F2: p95 of the walking steps' error <= 0.10 m, i.e. at most 5 % over it
BOSS_DRAWN_P95 = 0.3   # T104 (AC-BM5): the boss as drawn against the server's last word on it, p95 (the client's glide included)


def load(path):
    rows = []
    if not os.path.exists(path):
        return rows
    with open(path, encoding="utf-8") as f:
        for line in f:
            line = line.strip()
            if line:
                try:
                    rows.append(json.loads(line))
                except json.JSONDecodeError:
                    pass   # a line cut off by a killed process
    return rows


ML_SCENARIOS = ("ml-melee", "ml-ranged", "ml-switch", "ml-heldout")
ML_QUAKE, ML_FAR = 1021, {1022, 1023, 1024}   # the quake wave; the vortex, the mirror and the prism
ML_WINDOW, ML_AFTER_SWITCH = 20, 8            # SPEC-v3 §6.2: shares over each run's first 20 decisions; AC-ML3: 8 after the switch


def ml_measure(scenario, by_type, clients):
    """T33: the final boss's first rewarded decisions in this run (20; ml-switch: up to the 8th after the switch), their
    attack shares and the damage trade (boss to players / players to boss) up to the last one's reward."""
    decisions = sorted(by_type.get("boss_decision", []), key=lambda d: d["tick"])
    switch = min((x["tick"] for rows in clients.values() for x in rows if x["type"] == "bot_style"), default=None)
    after = [d for d in decisions if switch is not None and d["tick"] >= switch][:ML_AFTER_SWITCH] if scenario == "ml-switch" else []
    window = [d for d in decisions if d["tick"] <= after[-1]["tick"]] if after else decisions[:ML_WINDOW]
    end = max((d["rewardTick"] for d in window), default=0)
    dealt = sum(e["f1"] for e in by_type["ev"] if e["ev"] == "Damage" and e["b"] == -100 and e["a"] >= 0 and e["tick"] <= end)
    taken = sum(e["f1"] for e in by_type["ev"] if e["ev"] == "Damage" and e["a"] == -100 and e["tick"] <= end)
    picks = [d["attack"] for d in window]
    policy = by_type["boss_policy"][0] if by_type["boss_policy"] else {}
    return {"scenario": scenario, "policy": policy.get("policy"), "boss": policy.get("boss"), "decisions": len(decisions), "picks": picks,
            "quake": sum(a == ML_QUAKE for a in picks) / len(picks) if picks else 0.0,
            "far": sum(a in ML_FAR for a in picks) / len(picks) if picks else 0.0,
            "dealt": dealt, "taken": taken, "switch": switch, "after": [d["attack"] for d in after]}


def ml_checks(r, scenario, out, net, ml):
    """T33: this run's measurement, and the AC that compares it with its siblings (same seed, other scenario or policy)."""
    model = ml["policy"] == "Model"
    r.check(ml["boss"] == "boss.magma_titan" and ml["policy"] in ("Model", "Random"), f"the arena fights {ml['boss']} deciding by {ml['policy']}")
    got, need = (len(ml["after"]), ML_AFTER_SWITCH) if scenario == "ml-switch" else (len(ml["picks"]), ML_WINDOW)
    r.check(got >= need, f"{got} rewarded decisions measured{' after the switch' if scenario == 'ml-switch' else ''} (need {need}; {ml['decisions']} in the run)")
    r.info(f"first decisions: quake wave {ml['quake']:.0%}, far counters {ml['far']:.0%}; trade {ml['dealt']:.0f}/{ml['taken']:.0f}; picks {ml['picks']}")
    def sibling(name):
        path = os.path.join(os.path.dirname(out), os.path.basename(out).replace(scenario, name, 1), "ml.json")
        return json.load(open(path, encoding="utf-8")) if os.path.exists(path) else None
    if scenario == "ml-ranged" and model:
        melee = sibling("ml-melee")
        if melee is None:
            r.info("AC-ML1/ML2: no ml-melee run with this seed yet")
        else:
            r.check(melee["quake"] - ml["quake"] >= 0.25, f"AC-ML1: quake wave {melee['quake']:.0%} against the melee pair, {ml['quake']:.0%} against the ranged pair (at least 25 points apart)")
            r.check(ml["far"] - melee["far"] >= 0.25, f"AC-ML2: far counters {ml['far']:.0%} against the ranged pair, {melee['far']:.0%} against the melee pair (at least 25 points apart)")
    if scenario == "ml-switch" and model:
        far, quake = sum(a in ML_FAR for a in ml["after"]), sum(a == ML_QUAKE for a in ml["after"])
        r.check(len(ml["after"]) >= ML_AFTER_SWITCH and far > quake, f"AC-ML3: first {len(ml['after'])} decisions after the switch: far counters {far} > quake wave {quake}: {ml['after']}")
    if scenario == "ml-heldout":   # AC-ML4: the five seeds together, the model against the random picker
        runs = {}
        for path in glob.glob(os.path.join(os.path.dirname(out), f"ml-heldout-{net}-seed*", "ml.json")):
            m = re.search(r"seed(\d+)-(\w+)$", os.path.basename(os.path.dirname(path)))
            if m:
                runs[(int(m.group(1)), m.group(2))] = json.load(open(path, encoding="utf-8"))
        seeds = [s for s in range(1, 6) if (s, "model") in runs and (s, "random") in runs]
        trade = {p: sum(runs[(s, p)]["dealt"] for s in seeds) / max(1e-9, sum(runs[(s, p)]["taken"] for s in seeds)) for p in ("model", "random")}
        text = f"AC-ML4: trade against the held-out beam pair over seeds {seeds}: model {trade['model']:.3f}, random {trade['random']:.3f}"
        if len(seeds) == 5:
            r.check(trade["model"] >= 1.25 * trade["random"], text + f" ({trade['model'] / max(1e-9, trade['random']) - 1:+.0%}, need +25 %)")
        else:
            r.info(text + f" ({len(seeds)}/5 seeds with both policies so far)")


def pct(values, p):
    if not values:
        return None
    s = sorted(values)
    return s[min(len(s) - 1, int(round((len(s) - 1) * p)))]


class Report:
    def __init__(self):
        self.lines, self.failed = [], False

    def check(self, ok, text):
        self.lines.append(f"- {'PASS' if ok else 'FAIL'} {text}")
        if not ok:
            self.failed = True

    def info(self, text):
        self.lines.append(f"- INFO {text}")


def main():
    scenario, out, net = sys.argv[1], sys.argv[2], sys.argv[3]
    hosted = sorted(glob.glob(os.path.join(out, "*-data", "logs", "server-*.jsonl")))   # a game told its own server to write here (T8)
    server = load(hosted[0] if hosted else os.path.join(out, "server.jsonl"))
    clients = {os.path.splitext(os.path.basename(p))[0]: load(p) for p in sorted(glob.glob(os.path.join(out, "c*.jsonl")))}
    run = open(os.path.join(out, "run.txt"), encoding="utf-8").read().strip() if os.path.exists(os.path.join(out, "run.txt")) else ""
    facts = dict(l.split(None, 1) for l in run.splitlines()[1:] if " " in l)   # what smoke.py saw itself
    host_name = facts["host"].split()[0] if "host" in facts else None        # the game that started the server
    via = facts.get("via")   # T127: the clients asked for the server at a tunnel's address (smoke.py --connect-via)
    tunneled = {name for name in clients if name != host_name} if via else set()   # all but the game that hosts
    # Games that played on a server of their own (unicode-path's single player): not this server's clients.
    elsewhere = {name for name, rows in clients.items() if name != host_name and any(x["type"] == "local_server" for x in rows)}
    r = Report()
    by_type = defaultdict(list)
    for row in server:
        by_type[row["type"]].append(row)

    started = by_type["server_started"]
    r.check(bool(started) and started[0].get("graphics") == "Null", f"dedicated server started headless (graphics={started[0].get('graphics') if started else None})")
    netsim = by_type["netsim"][0] if by_type["netsim"] else {}
    r.info(f"network profile '{net}': per-process one-way delay {netsim.get('latencyMsPerDirection')} ms, packet loss {netsim.get('packetLoss')} (applied on server and every client)")

    if scenario == "ml-selftest":   # T27: nobody plays; can this process run a trained model?
        tests = by_type["ml_selftest"]
        t = tests[0] if tests else {}
        r.check(len(tests) == 1 and "error" not in t, f"the server ran the probe model: {t.get('error', 'no error')[:300] if tests else 'no ml_selftest line'}")
        r.check(t.get("count") == 1000 and t.get("rows") == 16 and float(t.get("maxError", 1)) <= 1e-4,
                f"{t.get('count')} answers over {t.get('rows')} reference rows differ from PyTorch's by at most {t.get('maxError')} (limit 1e-4)")
        r.check(t.get("p95Us", 1e9) <= 1000, f"one answer takes p50 {t.get('p50Us')} us, p95 {t.get('p95Us')} us (AC-ML7 limit: p95 1000 us)")
        finish(r, scenario, out, net, run)

    joined = by_type["player_joined"]
    alone = scenario.startswith("solo-") or scenario in ("single-solo", "version", "readonly-dir", "load-1", "online-errors")   # one person gets a slot
    autoplay = by_type["autoplay"]   # T22: -autoplay, the server's AI players hold every slot and nobody joins
    if autoplay:
        r.check(len(by_type["ally_joined"]) >= 2, f"{len(by_type['ally_joined'])} AI players hold the slots (-autoplay {autoplay[0].get('style')}), {len(joined)} people")
    else:
        r.check(len(joined) >= (1 if alone else 2) or scenario == "thirdclient" and len(joined) == 2, f"{len(joined)} player slot grants (clients: {[j['client'] for j in joined]})")

    # ---------- per-client event delivery ----------
    server_events = {row["id"]: row for row in by_type["ev"]}
    welcomed = {name: rows for name, rows in clients.items() if name not in elsewhere and any(x["type"] == "welcome" for x in rows)}
    for name, rows in welcomed.items():
        rx = [x["id"] for x in rows if x["type"] == "rx"]
        if not rx:
            r.info(f"{name}: no battle events received")
            continue
        counts = Counter(rx)
        dup = sum(c - 1 for c in counts.values() if c > 1)
        lo, hi = min(rx), max(rx)
        missing = [i for i in range(lo, hi + 1) if i in server_events and i not in counts]
        unknown = [i for i in counts if i not in server_events]
        r.check(not missing and not dup and not unknown,
                f"{name}: reliable events {lo}..{hi}: missing={len(missing)} duplicates={dup} unknown={len(unknown)}")

    # ---------- match results agree ----------
    finished = [x for x in by_type["match"] if x.get("note") == "Finished"]
    server_results = [e for e in by_type["ev"] if e["ev"] == "Result"]
    for name, rows in welcomed.items():
        got = [x["code"] for x in rows if x["type"] == "rx" and x["ev"] == "Result"]
        want = [e["code"] for e in server_results if any(x["type"] == "rx" and x["id"] == e["id"] for x in rows)]
        if got or want:
            r.check(got == want and len(got) == len(set(x["id"] for x in rows if x["type"] == "rx" and x["ev"] == "Result")),
                    f"{name}: match results seen {got} match server {want}")
    started_matches = [x for x in by_type["match"] if x.get("note") == "Started"]
    r.info(f"matches started={len(started_matches)} finished={[x.get('outcome') for x in finished]}")
    per_match = Counter()
    match_no = 0
    for row in by_type["match"]:
        if row.get("note") == "Started":
            match_no += 1
        if row.get("note") == "Finished":
            per_match[match_no] += 1
    r.check(all(v == 1 for v in per_match.values()), f"exactly one result per finished match {dict(per_match)}")

    # ---------- state consistency by server tick ----------
    state = {row["tick"]: row for row in by_type["state"]}
    keys = ["bossHp", "hp0", "hp1", "mana0", "mana1"]
    for name, rows in welcomed.items():
        samples = [x for x in rows if x["type"] == "cstate" and x.get("state") == "InBattle"]
        transient = persistent = compared = 0
        pending = {}
        for s in samples:
            t = s["tick"]
            window = [state[k] for k in range(t - 6, t + 1) if k in state]
            if not window:
                continue
            for key in keys:
                if key not in s:
                    continue
                compared += 1
                ok = any(w.get(key) == s[key] for w in window)
                if ok:
                    pending.pop(key, None)
                elif key in pending and t - pending[key] >= 30:
                    persistent += 1
                    if persistent <= 3:
                        r.info(f"{name}: divergence {key} client={s[key]} at tick {t}, server window={[w.get(key) for w in window]}")
                    pending[key] = t
                elif key not in pending:
                    transient += 1
                    pending[key] = t
        r.check(persistent == 0, f"{name}: HP/mana/boss HP vs server at same tick: {compared} comparisons, transient lag={transient}, persistent divergence={persistent}")

    # ---------- position correction when stationary ----------
    for name, rows in welcomed.items():
        errors, nan = [], 0
        for s in (x for x in rows if x["type"] == "cstate" and x.get("state") == "InBattle"):
            t = s["tick"]
            for slot in (0, 1):
                if f"x{slot}" not in s:
                    continue
                if s[f"x{slot}"] is None or s[f"z{slot}"] is None:   # NaN is logged as null (T76 found one)
                    nan += 1
                    continue
                if s.get("self") == slot and s.get("pend", 0) > 0:
                    continue  # T76: the own character is ahead of the server by the moves the server has not taken yet
                hist = [state[k] for k in range(t - 18, t + 1) if k in state]
                if len(hist) < 15:
                    continue
                xs = [(h[f"x{slot}"], h[f"z{slot}"]) for h in hist]
                if max(abs(a[0] - xs[-1][0]) + abs(a[1] - xs[-1][1]) for a in xs) > 1e-3:
                    continue  # moving: interpolation delay is expected
                errors.append(((s[f"x{slot}"] - xs[-1][0]) ** 2 + (s[f"z{slot}"] - xs[-1][1]) ** 2) ** 0.5)
        if errors:
            r.check(max(errors) < 0.05, f"{name}: stationary position error vs server: n={len(errors)} max={max(errors):.3f} m")
        if nan:
            r.check(False, f"{name}: {nan} drawn positions are not numbers (NaN)")

    # ---------- latency ----------
    # The Tundra's sealed arena is the Frost Giant's frozen ground (T42): a step on ice builds up speed by design, so
    # "visible movement" lags behind input there for a reason that is not the network. Those samples are left out: in
    # campaign-4 from the seal on; fighting the Frost Giant on the arena test bed (-debug-boss, T112), every one.
    frozen = any(p.get("boss") == "boss.frost_giant" for p in by_type["boss_policy"])
    seals = [0] if frozen else [e["tick"] for e in by_type["ev"] if e["ev"] == "ArenaSealed"] if scenario == "campaign-4" else []
    for name, rows in welcomed.items():
        # T127: through a tunnel the network is real, up to TUNNEL_RTT: the rtt100 profile's limits, fixed before the first run.
        lim = LIMITS["rtt100" if name in tunneled else net]
        samples = [x for x in rows if x["type"] == "input_latency" and not (seals and x["tick"] >= min(seals))]
        predicted = [x["ms"] for x in samples if x.get("pred")]   # T76: the own character as predicted
        lat = [x["ms"] for x in samples if not x.get("pred")]     # the server's pose drawn (before T76, every sample)
        if seals:
            r.info(f"{name}: {sum(1 for x in rows if x['type'] == 'input_latency') - len(samples)} latency samples on the frozen arena left out")
        rtts = [x["rttMs"] for x in rows if x["type"] == "cstate" and x.get("rttMs", 0) > 0]
        if rtts:
            med = statistics.median(rtts)
            if name in tunneled:
                r.check(med <= TUNNEL_RTT, f"AC-TN2 {name}: measured RTT median through the tunnel {med:.0f} ms (limit {TUNNEL_RTT} ms)")
            elif net == "local":   # no simulated delay: FishNet's tick-aligned RTT is reported, not a calibration target
                r.info(f"{name}: measured RTT median {med:.0f} ms (no simulated delay)")
            else:                # plan 7.3 calibration: measured RTT within +-20 % of the profile target
                r.check(lim["rtt"][0] <= med <= lim["rtt"][1], f"{name}: measured RTT median {med:.0f} ms (calibration target {lim['rtt']})")
        if len(predicted) >= 5:
            p95 = pct(predicted, 0.95)
            r.check(p95 <= PREDICTED_LATENCY_P95, f"AC-F1 {name}: input->visible movement, predicted: p50={pct(predicted, 0.5):.0f} ms p95={p95:.0f} ms "
                                                  f"(limit {PREDICTED_LATENCY_P95} ms, n={len(predicted)})")
        if len(lat) >= 5:
            p95 = pct(lat, 0.95)
            followed = " while the server is followed (a push, ice, wind)" if predicted else ""
            r.check(p95 < lim["latency_p95"], f"{name}: input->visible movement{followed} p50={pct(lat, 0.5):.0f} ms p95={p95:.0f} ms (limit {lim['latency_p95']} ms, n={len(lat)})")
        elif lat:
            r.info(f"{name}: {len(lat)} latency samples while the server is followed (too few to check)")

    # ---------- T127 (AC-TN1, AC-TN2): through a tunnel ----------
    # T132: single-solo's outsider is to stay out (AC-A2, below).
    if via and scenario != "single-solo":   # the address stays out of the report: it lets anyone in while a game is hosted
        only = {name: {x["address"] for x in clients[name] if x["type"] == "connect"} == {via} for name in tunneled}
        # The network's failures; a server's goodbye (host_left when lan closes its host) came through the tunnel.
        errors = {name: [x["reason"] for x in clients[name] if x["type"] == "ui_error" and x["reason"] in
                         ("connection_lost", "timeout", "connect_failed", "start_failed")] for name in tunneled}
        r.check(bool(tunneled) and all(only.values()) and tunneled <= set(welcomed),
                f"AC-TN1: through the tunnel: asked for <tunnel> only {only}, let in {sorted(tunneled & set(welcomed))}")
        r.check(not any(errors.values()), f"AC-TN2: nobody dropped on the way (connection lost, timed out, could not connect): {errors}")
        families = ["IPv4" if x["ip"].count(".") == 3 else "IPv6" if ":" in x["ip"] else "none" for n in tunneled for x in clients[n] if x["type"] == "lookup"]
        if families:   # T128 (AC-OJ2): the tunnel's name, looked up by the game itself
            r.check(set(families) == {"IPv4"}, f"AC-OJ2: the tunnel's name was looked up to an IPv4 address: {families}")

    # ---------- T76 (AC-F2): the own character's prediction against the server's word ----------
    for name, rows in welcomed.items():
        windows = [x for x in rows if x["type"] == "pred"]
        if not windows:
            continue
        n, over = sum(x["n"] for x in windows), sum(x["over"] for x in windows)
        jumps, teleports, switches = (sum(x[k] for x in windows) for k in ("jumps", "teleports", "switches"))
        top = {k: max((x[k] for x in windows if x[k] is not None), default=0.0) for k in ("p95", "max", "maxStep", "maxFix")}
        nan = sum(x[k] is None for x in windows for k in ("p95", "max", "maxStep", "maxFix"))   # NaN is logged as null
        steps = (f"{n} walking steps compared, {over} over {PREDICTION_ERROR} m ({over / max(1, n):.1%}), "
                 f"worst window p95 {top['p95']:.3f} m, max {top['max']:.3f} m")
        drawn = (f"visible jumps {jumps} (largest step in a frame {top['maxStep']:.2f} m, largest correction {top['maxFix']:.2f} m "
                 f"faded over 100 ms), teleports {teleports}, switches to and from following {switches}")
        if nan:
            r.check(False, f"{name}: {nan} prediction figures are not numbers (NaN)")
        if any(x["type"] == "cheats_enabled" for x in rows):   # it sends other intents than the ones it predicts
            r.info(f"{name} (cheating: what it sends is not what it predicts): {steps}; {drawn}")
        elif n < 30:
            r.info(f"{name}: too few walking steps to judge the prediction: {steps}; {drawn}")
        else:
            r.check(over <= PREDICTION_SHARE * n, f"AC-F2 {name}: prediction error while walking p95 <= {PREDICTION_ERROR} m: {steps}")
            r.check(jumps == 0, f"AC-F2 {name}: no visible jump over 0.5 m but teleports: {drawn}")

    # ---------- T104 (AC-BM5): the boss drawn where the server's last word has it, twice a second in battle ----------
    for name, rows in welcomed.items():
        samples = [x for x in rows if x["type"] == "boss_pos"]
        bad = [x for x in samples if None in (x["dx"], x["dz"], x["sx"], x["sz"])]   # NaN is logged as null
        if bad:
            r.check(False, f"{name}: {len(bad)} boss positions are not numbers (NaN)")
        samples = [x for x in samples if x not in bad]
        if not samples:
            continue
        gap = [((x["dx"] - x["sx"]) ** 2 + (x["dz"] - x["sz"]) ** 2) ** 0.5 for x in samples]
        # walking: the snapshot moved since the sample before (half a second earlier)
        walking = [g for g, a, b in zip(gap[1:], samples, samples[1:]) if ((b["sx"] - a["sx"]) ** 2 + (b["sz"] - a["sz"]) ** 2) ** 0.5 > 0.01]
        text = (f"boss drawn vs its last snapshot p95 {pct(gap, 0.95):.3f} m, max {max(gap):.3f} m (n={len(gap)}); "
                f"while it walks p95 {pct(walking, 0.95) or 0:.3f} m (n={len(walking)})")
        if len(walking) < 5:
            r.info(f"{name}: the boss hardly walked: {text}")
        else:
            r.check(pct(gap, 0.95) <= BOSS_DRAWN_P95 and pct(walking, 0.95) <= BOSS_DRAWN_P95, f"AC-BM5 {name}: {text} (limit {BOSS_DRAWN_P95} m)")

    # ---------- bandwidth (Form2, AC-M5): payload + ~32 B/packet UDP/IPv4/LiteNetLib headers ----------
    dummies = by_type["debug_dummies"]
    for name, rows in welcomed.items():
        bw = [x["downKBps"] + x["pps"] * 32 / 1024 for x in rows if x["type"] == "net_bandwidth"]
        if len(bw) >= 5:
            r.check(max(bw) < 100, f"{name}: download p50={pct(bw, 0.5):.1f} max={max(bw):.1f} KB/s incl. header estimate (limit 100 KB/s, n={len(bw)} s"
                                   f"{', ' + str(dummies[0]['count']) + ' debug enemies' if dummies else ''})")
        slot = next((x["slot"] for x in rows if x["type"] == "welcome"), None)   # T79 (AC-R1): the server measures what each player sends
        fights = [(x["tick"], next((f["tick"] for f in finished if f["tick"] > x["tick"]), float("inf"))) for x in started_matches]
        up = [x["upKBps"] + x["pps"] * 32 / 1024 for x in by_type["net_upload"] if x["slot"] == slot and any(a < x["tick"] <= b for a, b in fights)]
        if len(up) >= 5:   # in battle only: in the lobby and on the results screen a client sends next to nothing
            r.info(f"{name}: upload p50={pct(up, 0.5):.1f} max={max(up):.1f} KB/s incl. header estimate (as the server received it, in battle, n={len(up)} s)")

    # T79 (AC-R9): errors, exceptions and failed asserts Unity logged, in every process of the run
    errors = [(name, x) for name, rows in [("server", server)] + sorted(clients.items()) for x in rows if x["type"] == "log_error"]
    seen = ", ".join(f"{n}: {x['kind']} {x['text'][:120]}" for n, x in errors[:3])
    if scenario == "soak":
        r.check(not errors, f"AC-R9: Unity errors and exceptions in the run: {len(errors)}{' (' + seen + ')' if errors else ''}")
    elif errors:
        r.info(f"Unity errors and exceptions in the run: {len(errors)} ({seen})")

    perf = by_type["perf"]
    wave = max((x["spawned"] for x in by_type["debug_wave"]), default=0)
    if scenario.startswith("load-"):   # T78 (AC-R2, AC-R3): a load point; past 40 NPCs the tick limit is measured, not required
        r.info(f"load point: {wave} NPCs, {scenario[-1]} client(s), server {'UNITY_SERVER' if run.split('exe=')[-1].startswith('server') else 'the one exe (-server)'}")
        measured = [p for p in perf if started_matches and p["tick"] - 300 >= started_matches[0]["tick"]]   # what perf_report.py counts
        r.check(len(measured) >= 3, f"{len(measured)} perf windows of 10 s in battle (need 3)")
        mem = [p["procMB"] for p in perf if "procMB" in p]
        r.check(bool(mem) and max(mem) <= 2048, f"AC-R3: server process memory max {max(mem, default=float('nan')):.0f} MB (<= 2048 MB)")
        cpu = [p["cpuPct"] for p in perf if "cpuPct" in p]
        r.info(f"server CPU {min(cpu, default=float('nan')):.0f}-{max(cpu, default=float('nan')):.0f} % of one core over {len(cpu)} windows of 10 s")
    if perf and scenario.startswith("load-") and wave > 40:
        r.info(f"server tick p95 max {max(p['p95Ms'] for p in perf):.3f} ms (past 40 NPCs: no limit)")
    elif perf:
        r.check(max(p["p95Ms"] for p in perf) < 5, f"{'AC-B5: ' if scenario == 'npc40-ai' else ''}server tick p95 max {max(p['p95Ms'] for p in perf):.3f} ms (<5 ms), mono heap {perf[0]['monoMB']:.1f}->{perf[-1]['monoMB']:.1f} MB")
    # T48 (AC-L7): tick p95 while the boss is in phase 2 (perf covers the 300 ticks before its own tick: counted by its midpoint)
    phase_marks = sorted([(e["tick"], e["code"]) for e in by_type["ev"] if e["ev"] == "Phase"] + [(x["tick"], 0) for x in by_type["match"] if x.get("note") == "Finished"])
    two = [(t, next((u for u, c in phase_marks if u > t and c != 2), float("inf"))) for t, c in phase_marks if c == 2]
    in_two = [p for p in perf if any(a <= p["tick"] - 150 <= b for a, b in two)]
    if in_two:
        r.check(max(p["p95Ms"] for p in in_two) < 5, f"AC-L7: server tick p95 in phase 2 max {max(p['p95Ms'] for p in in_two):.3f} ms (<5 ms, {len(in_two)} windows of 10 s)")
    # T32 (AC-ML7): the final boss decides by the trained model: tick p95 in phase 3 and the model's answer time
    three = [(t, next((u for u, c in phase_marks if u > t and c != 3), float("inf"))) for t, c in phase_marks if c == 3]
    in_three = [p for p in perf if any(a <= p["tick"] - 150 <= b for a, b in three)]
    infer = [p for p in perf if "inferP95Us" in p]
    if by_type.get("boss_model") or infer:
        m = by_type.get("boss_model", [{}])[0]
        r.check(bool(m) and not by_type.get("model_error"), f"AC-ML8: model loaded for {m.get('bosses')} ({m.get('inputs')} -> {m.get('outputs')}); model_error {[e['error'][:200] for e in by_type.get('model_error', [])]}")
    if in_three or scenario == "campaign-5":   # the final boss in phase 3 (campaign-5 must get there)
        r.check(bool(in_three) and max(p["p95Ms"] for p in in_three) < 5,
                f"AC-ML7: server tick p95 in phase 3 max {max((p['p95Ms'] for p in in_three), default=float('nan')):.3f} ms (<5 ms, {len(in_three)} windows of 10 s)")
    if infer or scenario == "campaign-5":   # every answer the model gave in the run (T33: each one is on its perf line)
        answers = [float(x) for p in infer for x in str(p.get("inferUs", "")).split(",") if x] or [p["inferP95Us"] for p in infer]
        r.check(bool(answers) and pct(answers, 0.95) <= 1000,
                f"AC-ML7: model answer p95 {pct(answers, 0.95) if answers else float('nan'):.1f} us over {len(answers)} answers (<=1000 us), p50 {pct(answers, 0.5) if answers else float('nan'):.1f} us, max {max(answers, default=float('nan')):.1f} us")

    if scenario in ("npc40", "npc40-ai"):   # T48 (AC-M5): 40 live NPCs and two players; T22 (AC-B5): the two are AI players
        alive, peak = 0, 0
        marks = [{"ev": "Started", "tick": x["tick"]} for x in started_matches]   # each sim (a rematch) starts with no NPCs
        for e in sorted(marks + [e for e in by_type["ev"] if e["ev"] in ("EnemySpawn", "Death")], key=lambda e: e["tick"]):
            if e["ev"] == "Started":
                alive = 0
            elif e["ev"] == "EnemySpawn" and e["def"] != 0:
                alive += 1
            elif e["ev"] == "Death" and e["a"] <= -101:
                alive -= 1
            peak = max(peak, alive)
        r.check(peak >= 40, f"{'AC-B5' if autoplay else 'AC-M5'}: {peak} NPCs alive at once")
        battles = [(x["tick"], next((f["tick"] for f in finished if f["tick"] > x["tick"]), float("inf"))) for x in started_matches]
        for client, rows in welcomed.items():   # a frames row covers the 10 s before its tick
            p95s = [x["p95Ms"] for x in rows if x["type"] == "frames" and any(a < x["tick"] and x["tick"] - 300 < b for a, b in battles)]
            r.check(bool(p95s) and max(p95s) <= 16.7, f"AC-M5 {client}: frame time p95 worst {max(p95s, default=float('nan')):.1f} ms over {len(p95s)} battle windows "
                                                       f"(limit 16.7 ms; uncapped 640x360, two clients and the server on one machine)")
            shown = [x for x in rows if x["type"] == "settings_state"]
            if shown and shown[-1].get("quality") == "Low" and shown[-1]["h"] >= 1080:   # T48 (AC-U6): smoke.py --client-args "-quality low ..."
                r.check(bool(p95s) and max(p95s) <= 8, f"AC-U6 {client}: low quality at {shown[-1]['w']}x{shown[-1]['h']}, frame time p95 worst "
                                                       f"{max(p95s, default=float('nan')):.1f} ms (limit 8 ms)")

    # ---------- scenario specifics ----------
    if "package_diff" in facts:   # T83: smoke.py --build-root hashed the unpacked package before and after
        r.check(facts["package_diff"] == "none" and int(facts.get("package_files", 0)) > 0,
                f"of the {facts.get('package_files')} files in the game's folder none changed: {facts['package_diff']} ({facts.get('package_root')})")
    rejects = Counter(x["reason"] for x in by_type["reject"])
    for x in by_type["reject_summary"]:   # server logs the first 10 per slot/reason/second, then a count
        rejects[x["reason"]] += x["suppressed"]
    if rejects:
        r.info(f"server rejections by reason: {dict(rejects)}")

    if host_name:   # T8, T9: the game started this server itself
        host_pid = int(facts["host"].split()[2])
        began = started[0] if started else {}
        local = [x for x in clients.get(host_name, []) if x["type"] == "local_server"]   # what the game says of its server
        child = next((x["pid"] for x in local if x["state"] == "starting"), None)
        r.check(began.get("hosted") is True and began.get("parentPid") == host_pid and child not in (None, host_pid),
                f"the server is a process of its own, started by the game: server pid {child}, its parentPid {began.get('parentPid')}, the game's pid {host_pid}")
        states = [x["state"] for x in by_type["match"] if x.get("note") == "StateChanged"]
        if scenario != "version":   # there only one player gets in: no level
            r.check("Countdown" in states and bool(started_matches), f"the level's countdown was reached and the level began: {states}")
        end = dict(zip(*[iter(facts.get("hosted_server", "").split())] * 2))   # pid, ended, gone_after, leftover
        gone = float(end["gone_after"]) if end.get("gone_after", "never") != "never" else None
        why = [x["reason"] for x in by_type["server_stopping"]]
        if end.get("ended") == "killed":   # AC-A3: a game that could not say goodbye
            r.check(gone is not None and gone <= 5 and why == ["parent_gone"], f"AC-A3: the game was killed and its server was gone {gone} s later (limit 5 s); the server's reason: {why}")
        else:                              # AC-A3: a normal exit (the window was closed)
            stopped = [x for x in local if x["state"] == "stopped"]
            r.check(gone is not None and gone <= 2 and bool(stopped) and stopped[-1]["killed"] is False,
                    f"AC-A3: the game was {end.get('ended')} and its server was gone {gone} s later (limit 2 s); the server's reason: {why}, "
                    f"the game {'waited ' + str(stopped[-1]['ms']) + ' ms for it, killed=' + str(stopped[-1]['killed']) if stopped else 'never logged its end'}")
        r.check(end.get("leftover") == "none", f"no server was left running after its game (left: {end.get('leftover')})")
        if scenario == "orphan":   # AC-A3: on its way out the server wrote the save of the one still connected
            stop = next((i for i, x in enumerate(server) if x["type"] == "server_stopping"), len(server))
            late = [x["name"] for x in server[stop:] if x["type"] == "save_written"]
            file = os.path.join(out, f"{host_name}-data", "saves", "Yetim_2.json")
            r.check("Yetim_2" in late and os.path.exists(file), f"AC-A3: after the kill the server saved {late}; the connected player's save is on disk: {os.path.exists(file)}")
            r.info(f"the player left behind was shown: {[x['reason'] for x in clients.get('c1', []) if x['type'] == 'ui_error']}")
        if scenario == "port-busy":   # AC-A4: this script held the first port
            busy = int(facts.get("busy_port", 0))
            lines = [x["text"] for x in clients.get(host_name, []) if x["type"] == "ui_host_line"]
            r.check(began.get("port") == busy + 1, f"AC-A4: with {busy} taken, the game's server listens on {began.get('port')}")
            r.check(bool(lines) and f":{busy + 1}" in lines[-1] and f":{busy}" not in lines[-1], f"AC-A4: the lobby tells the host: {lines[-1] if lines else None}")
        if scenario == "version":   # AC-A5, AC-P9, AC-P11: c1 says it is 1.1.0 (smoke.py); the server is the project's version
            refusals = [(x["reason"], x.get("detail")) for x in by_type["conn_rejected"]]
            ours = refusals[0][1] if refusals else None   # the server's version, as it told the client
            settings = open(os.path.join(os.path.dirname(__file__), "..", "ProjectSettings", "ProjectSettings.asset"), encoding="utf-8").read()
            project = re.search(r"^\s*bundleVersion: (\S+)", settings, re.M).group(1)
            shown = [x["text"] for x in clients.get("c1", []) if x["type"] == "ui_error"]
            r.check([x[0] for x in refusals] == ["version_mismatch"] and len(joined) == 1 and "c1" not in welcomed, f"AC-A5: the server refused the other version: {refusals}")
            r.check(ours == project, f"AC-P9: the server says it is {ours}, the project's version is {project}")
            r.check(len(shown) == 1 and ours not in (None, "1.1.0") and "1.1.0" in shown[0] and ours in shown[0], f"AC-A5: the refused game shows both versions: {shown}")
        if scenario == "readonly-dir":   # AC-A6: the game's folder was locked and hashed by smoke.py
            r.check(facts.get("folder_locked") == "new_file=refused old_file=refused", f"nobody could write in the game's folder during the run: {facts.get('folder_locked')}")
            r.check(facts.get("folder_diff") == "none" and int(facts.get("folder_files", 0)) > 0,
                    f"AC-A6: of the {facts.get('folder_files')} files in the game's folder none changed and none was added or removed: {facts.get('folder_diff')}")
            data = os.path.join(out, f"{host_name}-data")
            kept = sorted(os.path.relpath(os.path.join(d, f), data) for d, _, files in os.walk(data) for f in files)
            r.check(os.path.join("saves", "Salt_1.json") in kept, f"AC-A6: what the run wrote is under the data root: {kept}")
        if scenario == "unicode-path":   # AC-A9: host and join are the checks above; single player is c2 with a server of its own
            path = facts.get("game_path", "")
            r.check("Masaüstü Deneme" in path and "Öğrenci Oyun" in path, f"AC-A9: the game ran from {path}")
            solo = [x for p in glob.glob(os.path.join(out, "c2-data", "logs", "server-*.jsonl")) for x in load(p)]
            r.check(any(x["type"] == "welcome" for x in clients.get("c2", [])) and any(x["type"] == "ally_joined" for x in solo)
                    and any(x["type"] == "match" and x.get("note") == "Started" for x in solo),
                    f"AC-A9: single player from that path: its server on port {[x['port'] for x in solo if x['type'] == 'server_started']}, the AI ally joined, the level began")
        if scenario == "rejoin":   # AC-A8: c1 was killed in the level, c1b is the same name coming back
            away = [x for x in by_type["player_left"] if x.get("away")]
            lost = away[0] if away else {"tick": 0, "slot": -1}
            aborted = [x for x in by_type["match"] if x.get("note") == "Aborted"]
            stood = [x for x in by_type["ally_joined"] if x["tick"] >= lost["tick"] and x["slot"] == lost["slot"]]
            kill_tick = next((int(l.split()[2]) for l in run.splitlines() if l.startswith("kill_tick")), lost["tick"])
            r.check(bool(away) and not aborted and bool(stood), f"AC-A8: the level went on without the killed player (aborted: {len(aborted)}); "
                                                                f"the AI took slot {lost['slot']} over {(lost['tick'] - kill_tick) * DT:.1f} s after the kill")
            back = [x for x in joined if x.get("back")]
            came = back[0] if back else {"tick": 0, "slot": -2}
            walk = [(state[k][f"x{lost['slot']}"], state[k][f"z{lost['slot']}"]) for k in sorted(state) if lost["tick"] <= k <= came["tick"]] if away and back else []
            path = sum(((a[0] - b[0]) ** 2 + (a[1] - b[1]) ** 2) ** 0.5 for a, b in zip(walk, walk[1:]))
            r.check(path > 1, f"AC-A8: while its person was away ({(came['tick'] - lost['tick']) * DT:.1f} s) the AI walked the character {path:.1f} m")
            control = [x for x in by_type["player_control"] if x["slot"] == came["slot"]]
            at = control[0]["tick"] if control else 0
            took = (at - came["tick"]) * DT if control else None
            r.check(came["slot"] == lost["slot"] and took is not None and took <= 5,
                    f"AC-A8: the same name got slot {came['slot']} back and its first order was taken {took if took is None else round(took, 2)} s after the server let it in (limit 5 s)")
            again = clients.get("c1b", [])
            moved = [x["ms"] for x in again if x["type"] == "input_latency"]
            r.check(bool(moved), f"AC-A8: the returned player's input moved its character ({len(moved)} input->movement samples)")
            # What it missed: the props broken and the NPCs still alive when it took over (ids restart with each sim).
            since = max([x["tick"] for x in started_matches if x["tick"] <= at], default=0)
            seen = [e for e in by_type["ev"] if since <= e["tick"] <= at]
            alive = {e["a"] for e in seen if e["ev"] == "EnemySpawn" and e["a"] <= -101} - {e["a"] for e in seen if e["ev"] == "Death"}
            missed = sum(1 for e in seen if e["ev"] == "PropBroken") + len(alive)
            recap = [x["events"] for x in again if x["type"] == "recap"]
            r.check(bool(control) and control[0]["recap"] == missed and recap == ([missed] if missed else []),
                    f"AC-A8: it was told what it had missed: {missed} (props broken, NPCs alive); the server sent {control[0]['recap'] if control else None}, it got {recap}")
            r.info(f"the returned game was in the level {next((x['t'] for x in again if x['type'] == 'welcome'), 0) / 1000:.1f} s after its process started")
        if scenario == "single-host":
            r.check(began.get("bind") == "any", f"a hosted game listens on every interface (bind={began.get('bind')})")
        if scenario == "culture":   # T83 (AC-P5): c0 and the server it started run Turkish, c1 English (smoke.py's -culture)
            ran = {name: next(((x["name"], x["decimal"]) for x in rows if x["type"] == "culture"), None) for name, rows in [("server", server), ("c0", clients.get("c0", [])), ("c1", clients.get("c1", []))]}
            r.check(ran == {"server": ("tr-TR", ","), "c0": ("tr-TR", ","), "c1": ("en-US", ".")}, f"AC-P5: the processes ran in {ran}")
            ours = next((x["contentHash"] for x in by_type["match_server_started"]), None)
            seen = {name: [(x.get("hash"), x.get("serverHash")) for x in clients.get(name, []) if x["type"] == "welcome"] for name in ("c0", "c1")}
            r.check(ours is not None and all(v and v[0] == (ours, ours) for v in seen.values()),
                    f"AC-P5: both got in and their content hashes equal the server's {ours}: {seen}")
        if scenario == "lan" and not via:   # T83 (AC-P1): c1 asked for the host at this computer's LAN address (T127: or a tunnel's, above)
            lan = facts.get("lan", "None")
            asked = [x["address"] for x in clients.get("c1", []) if x["type"] == "connect"]
            r.check(lan != "None" and bool(asked) and all(a.startswith(lan + ":") for a in asked) and "c1" in welcomed and began.get("bind") == "any",
                    f"AC-P1: the one joining reached the host at its LAN address {lan} (asked {asked}, let in: {'c1' in welcomed}, the server bound to {began.get('bind')})")
        if scenario == "single-solo":
            # T132: on 7780-7789, off the port a tunnel forwards to (playit: 127.0.0.1:7770).
            r.check(began.get("bind") == "127.0.0.1" and 7780 <= began.get("port", 0) <= 7789 and bool(by_type.get("ally_joined")),
                    f"AC-A2: the solo server listens on loopback only (bind={began.get('bind')}), on port {began.get('port')} (7780-7789), and the AI ally joined ({len(by_type.get('ally_joined', []))})")
            lan = facts.get("lan", "None")
            outsider = clients.get("c1", [])
            errors = [x["reason"] for x in outsider if x["type"] == "ui_error"]
            reached = [x["type"] for x in outsider if x["type"] == "welcome"] + [x["reason"] for x in by_type["conn_rejected"]]
            asked = {x["address"] for x in outsider if x["type"] == "connect"}   # T132: or a tunnel's address, while playit runs
            where = "a tunnel's address (<tunnel>)" if via else f"this computer's LAN address ({lan})"
            r.check((asked == {via} if via else lan != "None") and bool(errors) and set(errors) <= {"timeout", "connect_failed"} and not reached and len(joined) == 1,
                    f"AC-A2: a game asking for the server at {where} never reached it: it showed {errors}, the server saw {reached or 'nothing'}")

    if scenario == "online-errors":   # T128 (AC-OJ2, AC-OJ3): joining by address, as a person types it
        def shown(name):   # what the game said about its connection, and how long after it asked (ms)
            rows = clients.get(name, [])
            asked = next((x["t"] for x in rows if x["type"] == "connect"), None)
            return [(x["reason"], round(x["t"] - asked), x["text"]) for x in rows if x["type"] == "ui_error" and asked is not None]
        dns, closed = shown("c0"), shown("c1")
        r.check([d[0] for d in dns] == ["dns_failed"] and dns[0][1] <= 3000 and "nosuchhost.invalid" in dns[0][2],
                f"AC-OJ3: a name that does not resolve says so in 3 s at most: {dns}")
        r.check([c[0] for c in closed] in (["timeout"], ["connect_failed"]), f"AC-OJ3: a port nobody listens on: {closed}")
        rows = clients.get("c2", [])
        asked = next((x["t"] for x in rows if x["type"] == "connect"), 0)
        looked = [(x["ip"], x["ms"], round(x["t"] - asked)) for x in rows if x["type"] == "lookup"]   # the game's clock, the log's
        r.check(len(looked) == 1 and looked[0][0] == "127.0.0.1" and looked[0][1] <= 3000 and abs(looked[0][1] - looked[0][2]) <= 100 and "c2" in welcomed,
                f"AC-OJ2: localhost was looked up to its IPv4 address in 3 s at most, the game's clock agreeing with the log's (ip, ms, log ms) {looked}; let in: {'c2' in welcomed}")

    if scenario == "thirdclient":
        rej = by_type["conn_rejected"]
        r.check(len(joined) == 2 and any(x["reason"] == "server_full" for x in rej), f"third client refused: {[x['reason'] for x in rej]}")
        late = clients.get("c2", [])
        r.check(any(x["type"] == "ui_error" and x["reason"] == "server_full" for x in late), "late client shows 'server full' message")
        r.check(all(any(x["type"] == "welcome" for x in clients.get(c, [])) for c in ("c0", "c1")), "first two clients own their slots")

    if scenario == "cheats":
        cheat_client = next((c for c, rows in clients.items() if any(x["type"] == "cheats_enabled" for x in rows)), None)
        cheat_slot = next((x["slot"] for x in clients.get(cheat_client, []) if x["type"] == "welcome"), None)
        for reason in ("NotOwner", "NonFinite", "StaleOrDuplicate", "TooOld", "RateLimited", "Cooldown", "UnknownStat", "BadAmount", "NoStatPoints", "NotOwned", "NoItem", "TooFar", "NotForSale"):
            r.check(rejects.get(reason, 0) > 0, f"server rejected {reason}: {rejects.get(reason, 0)}")
        r.check(rejects.get("SpellNotOwned", 0) + rejects.get("UnknownSpell", 0) > 0, f"server rejected bad spell ids: owned={rejects.get('SpellNotOwned', 0)} unknown={rejects.get('UnknownSpell', 0)}")
        stat_tries = sum(1 for x in clients.get(cheat_client, []) if x["type"] == "cheat_stats")
        r.check(stat_tries > 0 and not by_type.get("stat_allocated"), f"bad stat allocations ({stat_tries} attempts) never accepted (AC-P2)")
        item_tries = sum(1 for x in clients.get(cheat_client, []) if x["type"] == "cheat_items")
        r.check(item_tries > 0 and not by_type.get("inventory"), f"bad equips and potions ({item_tries} rounds) never accepted (T25)")
        shop_tries = sum(1 for x in clients.get(cheat_client, []) if x["type"] == "cheat_shop")
        bought = [x for x in by_type.get("inventory", []) if x.get("cmd") == "buy"]
        r.check(shop_tries > 0 and not bought, f"free-shop purchases refused: {shop_tries} rounds, {len(bought)} accepted (AC-S1)")
        chest_tries = sum(1 for x in clients.get(cheat_client, []) if x["type"] == "cheat_chest")
        chest_refused = [x for x in by_type.get("reject", []) if x.get("cmd") == "open_chest"]
        opened = [x for x in by_type.get("inventory", []) if x.get("cmd") == "open_chest"]
        r.check(chest_tries > 0 and chest_refused and not opened,
                f"remote chest opens refused: {chest_tries} tries, {len(chest_refused)} rejects ({sorted({x['reason'] for x in chest_refused})}), {len(opened)} opened (AC-T1)")
        foreign = sum(1 for x in clients.get(cheat_client, []) if x["type"] == "cheat_foreign")
        not_owner = [x for x in by_type["reject"] if x["reason"] == "NotOwner"]
        r.check(foreign > 0 and all(x["slot"] == cheat_slot for x in not_owner), f"foreign commands ({foreign} attempts) all rejected as NotOwner from slot {cheat_slot}")
        lobby_by_cheater = [x for x in by_type["lobby"] if x["slot"] != cheat_slot and x["cmd"] == "Ready" and x["value"] == 0]
        r.check(not lobby_by_cheater, "victim's ready state never changed by the cheater")
        casts = sorted(e["tick"] for e in by_type["ev"] if e["ev"] == "Cast" and e["a"] == cheat_slot and e["def"] == 101)
        gaps = [b - a for a, b in zip(casts, casts[1:])]
        r.check(not gaps or min(gaps) >= 15, f"cheater's Ember Bolt casts respect the 0.5 s cooldown: {len(casts)} casts, min gap {min(gaps) if gaps else '-'} ticks")
        ticks = sorted(state)
        dashes = {e["tick"] for e in by_type["ev"] if e["ev"] == "Dash" and e["a"] == cheat_slot}
        # The learning boss's quake wave (1021) and vortex (1022) push and pull players far faster than they can run.
        shoves = {e["tick"] for e in by_type["ev"] if e["ev"] == "BossAttack" and e["def"] in (1021, 1022) and e["code"] == 1}
        steps = []
        for a, b in zip(ticks, ticks[1:]):
            if b != a + 1 or any(a - 8 <= d <= b for d in dashes) or any(a - 20 <= t <= b for t in shoves):
                continue
            pa, pb = state[a], state[b]
            steps.append(((pb[f"x{cheat_slot}"] - pa[f"x{cheat_slot}"]) ** 2 + (pb[f"z{cheat_slot}"] - pa[f"z{cheat_slot}"]) ** 2) ** 0.5)
        if steps:
            r.check(max(steps) <= 5 * DT * 1.05 + 1e-3, f"cheater speed capped by server: max {max(steps) / DT:.2f} m/s (limit 5.25) over {len(steps)} ticks")

    if scenario == "loop3":
        r.check(len(started_matches) >= 3 and len(finished) >= 3, f"three matches in a row: started={len(started_matches)} finished={len(finished)}")
        first_states = []
        for row in by_type["match"]:
            if row.get("note") == "Started":
                nxt = next((state[k] for k in sorted(state) if k > row["tick"]), None)
                if nxt:
                    first_states.append((nxt["bossHp"], nxt["hp0"], nxt["hp1"]))
        debug = [x["hp"] for x in by_type["debug_boss_hp"]]
        want_boss = debug[0] if debug else 1800
        r.check(len(first_states) >= 3 and first_states[0][0] == want_boss and all(s == first_states[0] for s in first_states[:3]),
                f"every match starts fresh (boss, hp0, hp1) like the first ({want_boss}, full hp){' [debug boss hp]' if debug else ''}: {first_states[:3]}")

    if scenario == "disconnect":
        kill_tick = next((int(l.split()[2]) for l in run.splitlines() if l.startswith("kill_tick")), None)
        left = by_type["player_left"]
        r.check(any(x.get("abortedMatch") for x in left), f"server aborted the match when a player left: {left}")
        if kill_tick is not None and left:
            r.check(left[0]["tick"] - kill_tick <= 150, f"server noticed the dead client {(left[0]['tick'] - kill_tick) * DT:.1f} s after the kill (<5 s)")
        waiting = [x for x in clients.get("c0", []) if x["type"] == "cstate" and kill_tick is not None and x["tick"] > kill_tick and x.get("state") == "WaitingForPlayers"]
        r.check(bool(waiting) and waiting[0]["tick"] - kill_tick <= 150,
                f"remaining client back in the lobby {((waiting[0]['tick'] - kill_tick) * DT) if waiting else float('nan'):.1f} s after the kill (<5 s)")
        r.check(bool(perf) and perf[-1]["tick"] > (left[0]["tick"] if left else 1e9), "server kept running after the disconnect")

    if scenario == "soak":   # T79 (AC-R9): the mono heap after ten minutes against its first battle minute (medians of 3 windows: GC noise)
        heap = [p["monoMB"] for p in perf if started_matches and p["tick"] - 300 >= started_matches[0]["tick"]]
        if len(heap) >= 6:
            first, last = statistics.median(heap[:3]), statistics.median(heap[-3:])
            r.check(last < first * 1.2, f"AC-R9: mono heap {first:.2f} -> {last:.2f} MB (+{(last / first - 1) * 100:.0f} %, limit 20 %, {len(heap)} windows)")
        else:
            r.check(False, f"AC-R9: {len(heap)} perf windows in battle (need 6)")

    if scenario in ("fight", "phase", "loop3", "soak", "melee-only", "ranged-only", "switch") + ML_SCENARIOS:
        phase_two = [e for e in by_type["ev"] if e["ev"] == "Phase" and e["code"] == 2]
        # Phase code 1 = a transition started, N >= 2 = phase N entered. A boss of three phases (the Magma Titan, T33) makes
        # two transitions in a match: each phase is entered at most once a match, and every transition leads into one (the
        # last may still be running when the match ends).
        per_match = defaultdict(Counter)
        for e in by_type["ev"]:
            if e["ev"] == "Phase":
                per_match[sum(1 for x in started_matches if x["tick"] <= e["tick"])][e["code"]] += 1
        entered = {m: sum(n for code, n in c.items() if code >= 2) for m, c in per_match.items()}
        r.check(all(all(n == 1 for code, n in c.items() if code >= 2) and c[1] <= entered[m] + 1 for m, c in per_match.items()),
                f"each phase entered at most once per match, every transition into one: {[dict(sorted(c.items())) for _, c in sorted(per_match.items())]} over {len(started_matches)} matches")
        clashes = Counter(e["code"] for e in by_type["ev"] if e["ev"] == "Clash")
        r.info(f"clashes: projectile={clashes.get(0, 0)} beam={clashes.get(1, 0)}")
        pairs = Counter((sum(1 for x in started_matches if x["tick"] <= e["tick"]), min(e["eid"], e["eid2"]), max(e["eid"], e["eid2"]))   # ids restart each match
                        for e in by_type["ev"] if e["ev"] == "Clash" and e["code"] == 0)
        r.check(all(c == 1 for c in pairs.values()), f"each projectile pair resolved once ({len(pairs)} pairs)")
        if scenario == "phase":
            r.check(len(phase_two) >= 1, "boss reached phase 2 in the run")
        decisions = by_type.get("boss_decision", [])   # T16: the learning boss logs every rewarded decision
        r.check(len(decisions) > 0 and all(len(d["x"].split(",")) == 8 and 0 <= d["reward"] <= 1 for d in decisions),
                f"boss_decision events: {len(decisions)} (x has 8 values, reward in [0,1]); picks {dict(Counter(d['attack'] for d in decisions))}")

    if scenario in ML_SCENARIOS:   # T33 (AC-ML1…ML4)
        ml = ml_measure(scenario, by_type, clients)
        with open(os.path.join(out, "ml.json"), "w", encoding="utf-8") as f:
            json.dump(ml, f)
        ml_checks(r, scenario, out, net, ml)

    if by_type.get("debug_wave"):   # T19: an NPC wave was spawned; it must be visible to both clients and killable
        spawns = {e["id"] for e in by_type["ev"] if e["ev"] == "EnemySpawn" and e["def"] != 0}
        deaths = [e for e in by_type["ev"] if e["ev"] == "Death" and e["a"] <= -101]
        for name, rows in welcomed.items():
            rx = {x["id"] for x in rows if x["type"] == "rx"}
            r.check(spawns <= rx, f"{name}: received all {len(spawns)} NPC spawns")
        windups = Counter(e["def"] for e in by_type["ev"] if e["ev"] == "NpcWindup")
        killed = f"NPCs killed: {len(deaths)} of {len(spawns)}; windups by def {dict(windups)}"
        r.info(killed) if scenario.startswith("load-") else r.check(len(deaths) > 0, killed)   # T78: a load point measures, its bots need not win
        per_npc = Counter((sum(1 for x in started_matches if x["tick"] <= e["tick"]), e["a"]) for e in deaths if e["code"] == 0)   # T20: one paid kill event per NPC (AC-E1); ids restart each match
        r.check(all(n == 1 for n in per_npc.values()) and all(e["f2"] > 0 for e in deaths if e["code"] == 0),
                f"one loot event per kill: {len(per_npc)} kills, gold {sum(e['f1'] for e in deaths if e['code'] == 0):.0f}, xp {sum(e['f2'] for e in deaths if e['code'] == 0):.0f}")

    revives = [e for e in by_type["ev"] if e["ev"] == "Revive" and e.get("code", 0) == 0]   # code 1: a teammate's revive (T47)
    lifted = [e for e in by_type["ev"] if e["ev"] == "Revive" and e.get("code", 0) == 1]
    if lifted:
        r.info(f"teammate revives: {len(lifted)}")
    if revives:   # T23: a Phoenix Rune brings a player back exactly ReviveDelay (1 s) after the death, once per match
        deaths = [e for e in by_type["ev"] if e["ev"] == "Death" and e["a"] >= 0]
        ok = all(any(d["a"] == rv["a"] and rv["tick"] - d["tick"] == 30 for d in deaths) for rv in revives)
        per = Counter((rv["a"], sum(1 for s in started_matches if s["tick"] <= rv["tick"])) for rv in revives)
        r.check(ok and all(n == 1 for n in per.values()), f"Phoenix revives: {len(revives)}, each 1 s after its death, at most one per player per match")

    if scenario == "solo-arena":   # T24: the ally plays the second slot and keeps out of telegraphs (< 1 s per attack)
        reports = by_type.get("ally_report", [])
        r.check(bool(by_type.get("ally_joined")) and bool(reports), f"AI ally joined and reported: {len(reports)} report(s)")
        for rep in reports:
            per = rep["dangerTicks"] / 30 / max(1, rep["attacks"])
            r.info(f"ally in telegraphs {per:.2f} s per boss attack over {rep['attacks']} attacks (AC: mean over the seeds < 1 s)")
        finished = [x for x in by_type["match"] if x.get("note") == "Finished"]
        r.info(f"solo outcome: {[x.get('outcome') for x in finished]}")

    if scenario == "shop":   # T27: both players buy at the arena altar
        bought = [x for x in by_type.get("inventory", []) if x.get("cmd") == "buy"]
        slots = Counter(x["slot"] for x in bought)
        r.check(len(slots) >= 2 and all(n >= 2 for n in slots.values()), f"purchases accepted per slot: {dict(slots)} (each bot buys 2 potions)")

    if scenario == "shop-ui":   # T54 (AC-K1): bought and put in hand from the windows, accepted, then sword hits by that player
        c0 = clients.get("c0", [])
        ui = [x for x in c0 if x["type"] == "ui_intent" and x.get("id") == 705]
        accepted = [x for x in by_type.get("inventory", []) if x.get("id") == 705]
        bought = [x for x in accepted if x.get("cmd") == "buy"]
        equipped = [x for x in accepted if x.get("cmd") == "equip_weapon"]
        r.check(any(x["cmd"] == "buy" for x in ui) and len(bought) == 1,
                f"Sword T2 bought from the market's window: {sum(x['cmd'] == 'buy' for x in ui)} from the window, {len(bought)} accepted")
        r.check(any(x["cmd"] == "equip_weapon" for x in ui) and len(equipped) >= 1,
                f"put in slot {equipped[0]['value'] + 1 if equipped else '?'} from the inventory: {sum(x['cmd'] == 'equip_weapon' for x in ui)} from the window, {len(equipped)} accepted")
        hits = [e for e in by_type["ev"] if e["ev"] == "Damage" and e["def"] in (601, 602) and equipped
                and e["b"] == equipped[0]["slot"] and e["tick"] > equipped[0]["tick"]]
        r.check(len(hits) > 0, f"sword hits by that player after it: combo={sum(e['def'] == 601 for e in hits)} dash={sum(e['def'] == 602 for e in hits)}")
        steps = [x for x in c0 if x["type"] == "bot_ui"]
        r.check(len(steps) == 7 and all(x["ready"] for x in steps), f"the bot's window steps: {[(x['step'], x['ready']) for x in steps]}")

    if scenario == "save":   # T28: saves written under the players' names; a path-like name is refused
        written = {x["name"] for x in by_type.get("save_written", [])}
        r.check({"Kayit_1", "Kayit_2"} <= written, f"saves written: {sorted(written)}")
        refused = [x for x in by_type.get("conn_rejected", []) if x.get("reason") == "bad_name"]
        r.check(len(refused) == 1, f"the client named '../x' was refused: {len(refused)}")
    if scenario == "save-reload":   # a fresh server process: both players come back at the level they reached
        loaded = {x["name"]: x["level"] for x in by_type.get("save_loaded", [])}
        r.check(loaded.get("Kayit_1", 0) >= 3 and loaded.get("Kayit_2", 0) >= 3, f"levels loaded after a server restart: {loaded}")

    if scenario == "sword":   # T9b: one bot draws the sword (slot 2) and lands combo and dash-slash hits
        sword_hits = [e for e in by_type["ev"] if e["ev"] == "Damage" and e["def"] in (601, 602)]
        r.check(len(sword_hits) > 0, f"sword hits landed: combo={sum(e['def'] == 601 for e in sword_hits)} dash={sum(e['def'] == 602 for e in sword_hits)}")

    if scenario == "staff":   # T11: one bot draws the rune staff (slot 3): charged bolts and push waves land
        staff_hits = [e for e in by_type["ev"] if e["ev"] == "Damage" and e["def"] in (603, 604)]
        r.check(len(staff_hits) > 0, f"staff hits landed: bolt={sum(e['def'] == 603 for e in staff_hits)} wave={sum(e['def'] == 604 for e in staff_hits)}")

    # T98 (AC-YB1, AC-YB2): each NPC windup as a client drew it (npc_mark) against the server's strike: a swing's hit at its
    # bar's last tick (the windup's T1), a shot leaving then, a charge's hit while it runs (from the tick after). A windup the
    # client never got (it joined later, or had gone) is not its to draw.
    windups = [e for e in by_type["ev"] if e["ev"] == "NpcWindup"]
    strikes = [e for e in by_type["ev"] if (e["ev"] == "Damage" and e["b"] <= -101 and e["a"] >= 0) or (e["ev"] == "ProjSpawn" and e["a"] <= -101)]
    npc_deaths = defaultdict(list)
    for e in by_type["ev"]:
        if e["ev"] == "Death" and e["a"] <= -101:
            npc_deaths[e["a"]].append(e["tick"])
    for client, rows in (welcomed.items() if windups else ()):
        marks = {(x["a"], x["tick"]): x for x in rows if x["type"] == "npc_mark"}
        got = {x["id"] for x in rows if x["type"] == "rx"}
        lines = [x["w"] for x in marks.values() if x["arch"] == "Ranged"]
        bars = [x for x in marks.values() if x["arch"] != "Ranged"]
        if marks:
            r.check(all(w <= 0.3 for w in lines) and all(x["w"] >= 1.0 for x in bars),
                    f"AC-YB1 {client}: {len(lines)} shots drawn as lines (widest {max(lines, default=0):.2f} m), {len(bars)} swings and charges as bars (narrowest {min((x['w'] for x in bars), default=0):.2f} m)")
        seen, off = Counter(), []
        for e in strikes:
            npc = e["a"] if e["ev"] == "ProjSpawn" else e["b"]
            w = max((x for x in windups if x["a"] == npc and x["def"] == e["def"] and x["tick"] <= e["tick"]), key=lambda x: x["tick"], default=None)
            if w is None or w["id"] not in got:
                continue
            mark = marks.get((npc, w["tick"]))
            if mark is None:
                off.append((e["tick"], e["ev"], npc, "not drawn"))
                continue
            if mark["arch"] == "Ranged":
                if e["ev"] != "ProjSpawn":
                    continue   # the shot's hit comes after its flight
                kind, ok = "shots", e["tick"] == mark["end"]
            elif mark["arch"] == "Charger":
                kind, ok = "charges", mark["end"] < e["tick"] <= mark["end"] + 30
            else:
                kind, ok = "swings", e["tick"] == mark["end"]
            seen[kind] += 1
            if not ok:
                off.append((e["tick"], kind, npc, mark["end"]))
        cut = sum(1 for x in bars if any(x["tick"] <= t < x["end"] for t in npc_deaths[x["a"]]))
        if seen or off:
            r.check(not off, f"AC-YB2 {client}: {seen['swings']} swing hits at their bar's last tick, {seen['shots']} shots left at their line's, "
                             f"{seen['charges']} charge hits within 1 s after their bar's; {cut} bars ended early by their NPC's death"
                             + (f"; off: {off[:5]}" if off else ""))
    level = int(scenario.split("-")[1]) if scenario.startswith("campaign-") and not scenario.endswith("reload") else 1 if scenario == "solo-ally" else 0
    if scenario == "solo-ally":   # T46 (Form2): the AI ally fills the second slot and walks the level with the person
        r.check(bool(by_type.get("ally_joined")), f"AI ally joined: {len(by_type.get('ally_joined', []))}")
    if level:   # T36/T45 (AC-M1, AC-M5, AC-M7, AC-D1, AC-T1): a level walked end to end
        evs = by_type["ev"]
        def kind(name):
            return [e for e in evs if e["ev"] == name]
        for name, what in (("PropBroken", "breakables broken"), ("ChestOpened", "chests opened"), ("Checkpoint", "checkpoints (altar)"), ("ArenaSealed", "arena seals")):
            got = kind(name)
            r.check(len(got) >= 1, f"{what}: {len(got)}")
            for client, rows in welcomed.items():
                rx = {x["id"] for x in rows if x["type"] == "rx"}
                r.check(all(e["id"] in rx for e in got), f"{client}: received all {len(got)} {name} events")
        starts = [x["tick"] for x in by_type["match"] if x.get("note") == "Started"]   # each sim (a respawn too) numbers its enemies anew
        for seal in kind("ArenaSealed"):
            since = max([t for t in starts if t <= seal["tick"]], default=0)
            nxt = min([t for t in starts if t > seal["tick"]], default=float("inf"))
            spawned = {e["a"] for e in kind("EnemySpawn") if since <= e["tick"] <= seal["tick"] and e["a"] <= -101}   # -100 is the boss
            died = {e["a"] for e in kind("Death") if since <= e["tick"] <= seal["tick"]}
            later = [e for e in kind("EnemySpawn") if seal["tick"] < e["tick"] < nxt and e.get("def") not in SUMMONS]   # the boss's own summons are allowed
            r.check(not (spawned - died) and not later, f"AC-M7: at the seal (tick {seal['tick']}) {len(spawned)} NPCs spawned, {len(spawned - died)} still alive, {len(later)} spawned after")
        outcomes = [x.get("outcome") for x in finished]
        r.check("Victory" in outcomes, f"AC-M1: the level's boss beaten: {outcomes} after {len(starts)} sim start(s) (respawns at checkpoints)")
        debug = [x["hp"] for x in by_type["debug_boss_hp"]]
        if debug:
            r.info(f"boss started at {debug[0]} HP (-debug-boss-hp): a flow test, not a balance one")
        for client, rows in welcomed.items():   # AC-M5 on the real level: the bandwidth check above, and frame times here
            p95s = [x["p95Ms"] for x in rows if x["type"] == "frames"]
            if p95s:
                r.info(f"{client}: frame time p95 median {pct(p95s, 0.5):.1f} ms, worst {max(p95s):.1f} ms over {len(p95s)} s "
                       f"(AC-M5 limit 16.7 ms; 640x360 bot windows, two clients and the server on one machine)")
            looks = [x["profile"] for x in rows if x["type"] == "look"]   # T58: the level's biome lights the world
            r.check(BIOMES[level - 1] in looks, f"T58 {client}: the level put its biome's light on the world: {looks}")
            shown = [x for x in rows if x["type"] == "settings_state"]
            if shown and shown[-1]["h"] >= 1080:   # T58: smoke.py campaign-1 --client-args "[-quality low] -screen-width 1920 -screen-height 1080 -fps 1000"
                limit = 8 if shown[-1].get("quality") == "Low" else 16.7
                level_p95 = [x["p95Ms"] for x in rows if x["type"] == "frames" and x["state"] == "InBattle"]
                cap = min((x["fpsCap"] for x in rows if x["type"] == "frames"), default=0)
                text = (f"T58 {client}: {shown[-1].get('quality')} quality at {shown[-1]['w']}x{shown[-1]['h']}, frame time p95 in the level worst "
                        f"{max(level_p95, default=float('nan')):.1f} ms over {len(level_p95)} windows (limit {limit} ms)")
                if 0 < cap and 1000 / cap >= limit:
                    r.info(text + f": not measured, the {cap} fps cap alone takes {1000 / cap:.1f} ms (pass -fps 1000)")
                else:
                    r.check(bool(level_p95) and max(level_p95) <= limit, text)
        npcs = len({(e["tick"], e["a"]) for e in kind("EnemySpawn") if e.get("def", 0) != 0})
        r.info(f"NPCs spawned over the run: {npcs}")
        loaded = {x["name"]: x for x in by_type.get("save_loaded", [])}
        if level >= 2:   # the victory before opened this biome, and the boss's knowledge of the shared counters came along (AC-L6)
            biomes = {n: x.get("biomes", 0) for n, x in loaded.items()}
            r.check(len(biomes) == 2 and min(biomes.values()) >= level, f"biome {level} was opened by the run before: {biomes}")
            known = [x.get("counters", 0) for x in loaded.values()]
            r.check(known and min(known) > 0, f"AC-L6: the shared counters' knowledge came with the saves: {known}")
        if level == 5:
            first = [x.get("counters", 0) for x in load(os.path.join(os.path.dirname(out), f"campaign-1-{net}", "server.jsonl")) if x.get("type") == "save_written"]
            r.check(first and first[-1] > 0 and min(known) >= first[-1],
                    f"AC-L6: what the Highland's boss learned of the shared counters reached the Volcano's: {first[-1] if first else None} -> {known}")

    if scenario == "campaign-3-reload":   # AC-M4: exit in the third biome, come back: everything the save holds is back
        written = {}
        for x in load(os.path.join(os.path.dirname(out), f"campaign-3-{net}", "server.jsonl")):
            if x.get("type") == "save_written":
                written[x["name"]] = x
        keys = ("level", "xp", "gold", "biomes", "stats", "weapons", "spells", "potions", "chests", "counters")
        loaded = {x["name"]: x for x in by_type.get("save_loaded", [])}
        r.check(len(loaded) == 2 and set(loaded) == set(written), f"both characters were written by campaign-3 and loaded again: {sorted(written)} / {sorted(loaded)}")
        for name, x in loaded.items():
            diff = [k for k in keys if x.get(k) != written.get(name, {}).get(k)]
            r.check(not diff, f"AC-M4 {name}: level {x.get('level')}, gold {x.get('gold')}, stats {x.get('stats')}, biomes {x.get('biomes')}, "
                              f"items {x.get('weapons')}/{x.get('spells')}, counters {x.get('counters')} as written" + (f" — differs: {diff}" if diff else ""))

    if scenario == "campaign-1-reload":   # Checkpoint F: save -> server exit -> a fresh process continues
        loaded = {x["name"]: x["level"] for x in by_type.get("save_loaded", [])}
        r.check(loaded.get("Yayla_1", 0) >= 2 and loaded.get("Yayla_2", 0) >= 2, f"levels loaded from campaign-1's saves: {loaded}")
        biomes = {x["name"]: x.get("biomes", 0) for x in by_type.get("save_loaded", [])}
        r.check(all(n >= 2 for n in biomes.values()) and len(biomes) == 2, f"the Highland victory opened the next biome: {biomes}")
        opened = [e for e in by_type["ev"] if e["ev"] == "ChestOpened"]
        again = [x for x in by_type["reject"] if x.get("reason") == "AlreadyOpen"]
        r.check(not opened and not again, f"the chest opened last time stays open: {len(opened)} opened, {len(again)} tries at an open chest")
        altar = [e for e in by_type["ev"] if e["ev"] == "Checkpoint"]
        r.check(len(altar) >= 1, f"the bots skip the open chest and go on to the altar: {len(altar)} checkpoint(s)")

    finish(r, scenario, out, net, run)


def finish(r, scenario, out, net, run):
    """Writes report.md, prints the lines and ends the process: 1 when a check failed."""
    with open(os.path.join(out, "report.md"), "w", encoding="utf-8") as f:
        run = "\n".join("via <tunnel>" if l.startswith("via ") else l for l in run.splitlines())   # T127: the address lets anyone in
        f.write(f"# {scenario} / {net}\n\n{run}\n\n" + "\n".join(r.lines) + "\n")
    sys.stdout.reconfigure(errors="replace")   # the lines quote Turkish UI text; a pipe in another code page must not end the check
    print("\n".join(r.lines))
    print("RESULT:", "FAIL" if r.failed else "PASS")
    sys.exit(1 if r.failed else 0)


if __name__ == "__main__":
    main()
