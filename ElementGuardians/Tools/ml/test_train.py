"""T30 self-check for train.py on synthetic data (no Unity):  python Tools/ml/test_train.py"""
import numpy as np
import torch

import train


def synthetic(n=6000, dim=6, arms=4, seed=0):
    """Reward depends on the context, so a model can beat the arm-and-phase mean."""
    rng = np.random.default_rng(seed)
    x = rng.random((n, dim), dtype=np.float32)
    phase = rng.integers(1, 4, n)
    arm = rng.integers(0, arms, n)
    reward = np.clip(0.5 * x[np.arange(n), arm] + 0.1 * phase / 3 + rng.normal(0, 0.02, n), 0, 1).astype(np.float32)
    episode = np.arange(n) // 20
    return dict(x=x, arm=arm, phase=phase, reward=reward, episode=episode)


def main():
    # Only the chosen arm's output counts.
    out = torch.tensor([[0.2, 9.0], [5.0, 0.4]])
    assert abs(train.masked_mse(out, torch.tensor([0, 1]), torch.tensor([0.0, 0.0])).item() - (0.04 + 0.16) / 2) < 1e-6

    d = synthetic()
    tr, va = train.split(d["episode"], seed=1, val=0.2)
    assert not set(d["episode"][tr]) & set(d["episode"][va]), "a fight is either all training or all validation"
    assert 0.15 < len(va) / len(d["episode"]) < 0.25
    assert (train.split(d["episode"], seed=1, val=0.2)[1] == va).all(), "the same seed splits the same way"

    r = train.fit(d, arms=4, seed=1, hidden=32, max_epochs=60)
    assert r["valLoss"] <= 0.9 * r["baselineValLoss"], r
    again = train.fit(d, arms=4, seed=1, hidden=32, max_epochs=60)
    assert abs(again["valLoss"] - r["valLoss"]) <= 0.01 * r["valLoss"], (again["valLoss"], r["valLoss"])
    print("PASS test_train", {k: round(r[k], 6) for k in ("valLoss", "baselineValLoss")}, "epochs", len(r["curve"]))


if __name__ == "__main__":
    main()
