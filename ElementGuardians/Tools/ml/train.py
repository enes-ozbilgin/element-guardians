"""T30: trains the Magma Titan's reward model and exports it (SPEC-v3 §6.1, plan §3.8, AC-ML6).

  python Tools/ml/train.py --seed 1        (from ElementGuardians/; Tools/ml/pipeline.py calls it after the data)

Reads ../Build/ML/data/data_seed<N>.jsonl and leaves out the held-out style. Fights, not rows, are split into training
and validation (seeded), so no fight is in both. MLP context -> 64 -> 64 -> one predicted reward per arm; the loss is the
MSE of the chosen arm's output only. Adam, early stopping on the validation loss, one thread, fixed seeds.
The bar: validation loss at most 90 % of the "mean reward of the arm in that phase" baseline's.
Writes into Assets/_Project/Resources/ML/: boss_policy.onnx, model_card.json, weights.json; the curve to docs/ml/.
"""
import argparse
import copy
import hashlib
import json
import os

import numpy as np
import onnx
import onnxruntime
import torch

HERE = os.path.dirname(os.path.abspath(__file__))
DATA = os.path.join(HERE, "..", "..", "..", "Build", "ML", "data")
OUT = os.path.join(HERE, "..", "..", "Assets", "_Project", "Resources", "ML")
DOCS = os.path.join(HERE, "..", "..", "..", "docs", "ml")
HIDDEN, OPSET, BASELINE_BAR = 64, 17, 0.9


def load(path):
    rows = [json.loads(line) for line in open(path, "rb")]
    keep = [r for r in rows if not r["heldout"]]
    return dict(x=np.array([r["x"] for r in keep], np.float32), arm=np.array([r["arm"] for r in keep]),
                phase=np.array([r["phase"] for r in keep]), reward=np.array([r["reward"] for r in keep], np.float32),
                episode=np.array([r["episode"] for r in keep]), heldOut=len(rows) - len(keep))


def split(episode, seed, val=0.2):
    """Row indices of training and validation, whole fights to one side, chosen by the seed."""
    fights = np.unique(episode)
    picked = np.random.default_rng(seed).permutation(fights)[: int(round(len(fights) * val))]
    is_val = np.isin(episode, picked)
    return np.flatnonzero(~is_val), np.flatnonzero(is_val)


def masked_mse(out, arm, reward):
    return ((out.gather(1, arm.view(-1, 1)).squeeze(1) - reward) ** 2).mean()


def baseline_loss(d, tr, va):
    """Validation MSE of predicting the training mean reward of the (arm, phase), the overall mean where unseen."""
    mean, overall = {}, float(d["reward"][tr].mean())
    for a, p in set(zip(d["arm"][tr], d["phase"][tr])):
        m = tr[(d["arm"][tr] == a) & (d["phase"][tr] == p)]
        mean[a, p] = float(d["reward"][m].mean())
    guess = np.array([mean.get((a, p), overall) for a, p in zip(d["arm"][va], d["phase"][va])], np.float32)
    return float(((guess - d["reward"][va]) ** 2).mean())


def mlp(dim, arms, hidden):
    return torch.nn.Sequential(torch.nn.Linear(dim, hidden), torch.nn.ReLU(), torch.nn.Linear(hidden, hidden), torch.nn.ReLU(),
                               torch.nn.Linear(hidden, arms))


def fit(d, arms, seed, hidden=HIDDEN, max_epochs=300, patience=15, batch=256, lr=1e-3):
    torch.manual_seed(seed)
    torch.set_num_threads(1)
    torch.use_deterministic_algorithms(True)
    tr, va = split(d["episode"], seed)
    t = {k: torch.from_numpy(d[k]) for k in ("x", "arm", "reward")}
    xt, at, rt = t["x"][tr], t["arm"][tr], t["reward"][tr]
    xv, av, rv = t["x"][va], t["arm"][va], t["reward"][va]
    model = mlp(d["x"].shape[1], arms, hidden)
    opt = torch.optim.Adam(model.parameters(), lr=lr)
    g = torch.Generator().manual_seed(seed)
    curve, best, best_state, best_epoch = [], float("inf"), None, 0
    for epoch in range(max_epochs):
        model.train()
        order = torch.randperm(len(tr), generator=g)
        for k in range(0, len(tr), batch):
            i = order[k:k + batch]
            opt.zero_grad()
            masked_mse(model(xt[i]), at[i], rt[i]).backward()
            opt.step()
        model.eval()
        with torch.no_grad():
            curve.append((masked_mse(model(xt), at, rt).item(), masked_mse(model(xv), av, rv).item()))
        if curve[-1][1] < best:
            best, best_state, best_epoch = curve[-1][1], copy.deepcopy(model.state_dict()), epoch
        elif epoch - best_epoch >= patience:
            break
    model.load_state_dict(best_state)
    return dict(model=model.eval(), trainLoss=curve[best_epoch][0], valLoss=best, baselineValLoss=baseline_loss(d, tr, va),
                bestEpoch=best_epoch, curve=curve, trainRows=len(tr), valRows=len(va), xv=xv)


def export(model, dim, path, check_x):
    """ONNX (one context in, one reward per arm out), then onnxruntime must agree with PyTorch to 1e-5."""
    # dynamo=False: the exporter that needs nothing but `onnx` (T27).
    torch.onnx.export(model, torch.zeros(1, dim), path, input_names=["context"], output_names=["reward"], opset_version=OPSET, dynamo=False)
    onnx.checker.check_model(onnx.load(path))
    session = onnxruntime.InferenceSession(path, providers=["CPUExecutionProvider"])
    x = check_x[:256]
    with torch.no_grad():
        y = model(x).numpy()
    again = np.concatenate([session.run(None, {"context": x[i:i + 1].numpy()})[0] for i in range(len(x))])
    error = float(np.abs(again - y).max())
    assert error <= 1e-5, f"onnxruntime and PyTorch disagree by {error}"
    return error


def sha256(path):
    return hashlib.sha256(open(path, "rb").read()).hexdigest()


def plot(curve, baseline, path):
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    fig, ax = plt.subplots(figsize=(6, 3.6))
    ax.plot([c[0] for c in curve], label="training")
    ax.plot([c[1] for c in curve], label="validation")
    ax.axhline(baseline, color="gray", linestyle="--", label="arm × phase mean (validation)")
    ax.set_xlabel("epoch"); ax.set_ylabel("MSE of the chosen arm's reward"); ax.set_title("Magma Titan reward model")
    ax.legend(loc="center right"); fig.tight_layout(); fig.savefig(path, dpi=110); plt.close(fig)


def main(seed, data=DATA, out=OUT, docs=DOCS):
    data_path = os.path.join(data, f"data_seed{seed}.jsonl")
    meta = json.load(open(os.path.join(data, f"meta_seed{seed}.json")))
    d = load(data_path)
    dim, arms = d["x"].shape[1], len(meta["arms"])
    assert dim == meta["dim"], (dim, meta["dim"])
    r = fit(d, arms, seed)
    os.makedirs(out, exist_ok=True); os.makedirs(docs, exist_ok=True)
    onnx_path = os.path.join(out, "boss_policy.onnx")
    error = export(r["model"], dim, onnx_path, r["xv"])
    layers = [m for m in r["model"] if isinstance(m, torch.nn.Linear)]
    with open(os.path.join(out, "weights.json"), "w", newline="\n") as f:
        # Row-major w (outputs x inputs), flat: Unity's JsonUtility reads no nested arrays. y = relu(w x + b), no relu on the last.
        json.dump({"activation": "relu", "layers": [{"inputs": l.in_features, "outputs": l.out_features, "w": l.weight.detach().flatten().tolist(),
                                                     "b": l.bias.detach().tolist()} for l in layers]}, f)
    plot(r["curve"], r["baselineValLoss"], os.path.join(docs, "training_curve.png"))
    card = {
        "featureVersion": meta["featureVersion"], "inputDim": dim, "outputDim": arms, "hidden": [HIDDEN, HIDDEN],
        "input": "context", "output": "reward", "opset": OPSET, "arms": meta["arms"],
        "seed": seed, "onnxSha256": sha256(onnx_path), "dataSha256": sha256(data_path),
        "rows": {"train": r["trainRows"], "validation": r["valRows"], "heldOut": d["heldOut"]}, "heldOutStyle": meta["heldOutStyle"],
        "loss": {"train": r["trainLoss"], "validation": r["valLoss"], "baselineValidation": r["baselineValLoss"],
                 "ratio": r["valLoss"] / r["baselineValLoss"], "bestEpoch": r["bestEpoch"], "epochs": len(r["curve"])},
        "onnxVsTorchMaxError": error,
    }
    with open(os.path.join(out, "model_card.json"), "w", newline="\n") as f:
        json.dump(card, f, indent=2)
    print(json.dumps({"loss": card["loss"], "rows": card["rows"], "onnxSha256": card["onnxSha256"], "onnxVsTorch": error}))
    ok = r["valLoss"] <= BASELINE_BAR * r["baselineValLoss"]
    print("PASS train" if ok else f"FAIL validation loss {r['valLoss']:.6f} > {BASELINE_BAR} x baseline {r['baselineValLoss']:.6f}")
    return ok


if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("--seed", type=int, default=1)
    raise SystemExit(0 if main(ap.parse_args().seed) else 1)
