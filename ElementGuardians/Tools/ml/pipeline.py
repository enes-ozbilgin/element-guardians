"""The final boss's ML pipeline (SPEC-v3 §6.1, AC-ML6), run from ElementGuardians/ with the Unity editor closed.

  python Tools/ml/pipeline.py --seed 1               # data, then training and export (AC-ML6: one command)
  python Tools/ml/pipeline.py --seed 1 --only data   # T29: Unity batch writes ../Build/ML/data/, then this checks it
  python Tools/ml/pipeline.py --seed 1 --only train  # T30: train.py on the data already there

Data: EG.EditorTools.MlData.Generate (boss-only CampaignSim fights, the Magma Titan picking uniformly among the allowed
arms). The summary (rows, held-out rows, each arm's share in each phase, SHA-256, time) goes to summary_seed<N>.json.
Training: train.py (model, model card and weights into Assets/_Project/Resources/ML/, the curve into docs/ml/).
"""
import argparse
import collections
import hashlib
import json
import os
import subprocess
import sys
import time

import train

UNITY = os.environ.get("UNITY", r"C:\Program Files\Unity\Hub\Editor\6000.3.25f1\Editor\Unity.exe")
DATA = "../Build/ML/data"
MIN_ROWS, MIN_SHARE = 100_000, 0.02


def generate(seed, rows):
    os.makedirs("../Build/Logs", exist_ok=True)
    log = f"../Build/Logs/ml-data-seed{seed}.log"
    start = time.time()
    code = subprocess.call([UNITY, "-batchmode", "-nographics", "-quit", "-projectPath", ".",
                            "-executeMethod", "EG.EditorTools.MlData.Generate",
                            "-ml-seed", str(seed), "-ml-rows", str(rows), "-ml-out", DATA, "-logFile", log])
    with open(log, encoding="utf-8", errors="replace") as f:
        for line in f:
            if "error CS" in line or "EG_MLDATA" in line:
                print(line.rstrip())
    if code:
        sys.exit(f"Unity exited with {code}; see {log}")
    return time.time() - start


def summarize(seed, wall):
    path = f"{DATA}/data_seed{seed}.jsonl"
    with open(f"{DATA}/meta_seed{seed}.json") as f:
        meta = json.load(f)
    sha = hashlib.sha256()
    rows = held = 0
    per_phase = collections.Counter()
    picked = collections.Counter()   # (phase, arm)
    allowed = collections.defaultdict(set)   # phase -> arms the mask ever allowed
    bad_holdout = 0
    with open(path, "rb") as f:
        for raw in f:
            sha.update(raw)
            r = json.loads(raw)
            rows += 1
            held += r["heldout"]
            bad_holdout += r["heldout"] != (r["style"] == meta["heldOutStyle"])
            per_phase[r["phase"]] += 1
            picked[r["phase"], r["arm"]] += 1
            allowed[r["phase"]].update(a for a, ok in enumerate(r["mask"]) if ok)
    keys = [a["key"] for a in meta["arms"]]
    shares = {str(p): {keys[a]: round(picked[p, a] / per_phase[p], 4) for a in sorted(allowed[p])} for p in sorted(per_phase)}
    low = [(p, k, s) for p, arms in shares.items() for k, s in arms.items() if s < MIN_SHARE]
    summary = {
        "seed": seed, "rows": rows, "heldOutRows": held, "fights": meta["fights"], "rowsPerPhase": {str(p): n for p, n in sorted(per_phase.items())},
        "armShareByPhase": shares, "sha256": sha.hexdigest(), "generatorSeconds": meta["seconds"], "wallSeconds": round(wall, 1),
        "featureVersion": meta["featureVersion"], "dim": meta["dim"], "arms": meta["arms"],
    }
    with open(f"{DATA}/summary_seed{seed}.json", "w") as f:
        json.dump(summary, f, indent=2)
    print(json.dumps({k: summary[k] for k in ("rows", "heldOutRows", "fights", "rowsPerPhase", "sha256", "generatorSeconds", "wallSeconds")}))
    failures = []
    if rows < MIN_ROWS: failures.append(f"{rows} rows < {MIN_ROWS}")
    if low: failures.append(f"arms under {MIN_SHARE:.0%} of their phase: {low}")
    if bad_holdout or not held: failures.append(f"held-out flag wrong on {bad_holdout} rows, {held} held-out rows")
    for msg in failures: print("FAIL", msg)
    if not failures: print("PASS data")
    return not failures


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--seed", type=int, default=1)
    ap.add_argument("--rows", type=int, default=MIN_ROWS)
    ap.add_argument("--only", choices=["data", "train"], help="run one stage")
    a = ap.parse_args()
    ok = True
    if a.only in (None, "data"): ok = summarize(a.seed, generate(a.seed, a.rows))
    if ok and a.only in (None, "train"): ok = train.main(a.seed)
    sys.exit(0 if ok else 1)


if __name__ == "__main__":
    main()
