"""T27 probe: a small MLP goes from PyTorch to ONNX, with the numbers Unity's Inference Engine has to reproduce.

    python Tools/ml/export_probe.py            (from ElementGuardians/; needs Tools/ml/requirements.txt)

Writes Assets/_Project/Resources/ML/probe.onnx and probe_reference.json (inputs and PyTorch's outputs for them).
The server's -ml-selftest and the EditMode test run the .onnx on those inputs and compare. The weights are random
(seeded): this checks the road a trained model will take, not a model.
"""
import json
import os

import numpy as np
import onnx
import onnxruntime
import torch

INPUTS, HIDDEN, OUTPUTS, ROWS = 8, 32, 6, 16   # the boss's context has 8 values; one predicted reward per attack
OUT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", "Assets", "_Project", "Resources", "ML"))


def main():
    torch.manual_seed(27)
    model = torch.nn.Sequential(torch.nn.Linear(INPUTS, HIDDEN), torch.nn.ReLU(), torch.nn.Linear(HIDDEN, HIDDEN), torch.nn.ReLU(),
                                torch.nn.Linear(HIDDEN, OUTPUTS)).eval()
    x = torch.rand(ROWS, INPUTS) * 2 - 1
    with torch.no_grad():
        y = model(x)

    os.makedirs(OUT, exist_ok=True)
    path = os.path.join(OUT, "probe.onnx")
    # dynamo=False: the exporter that needs nothing but `onnx` (the newer one wants onnxscript, a package we do not have).
    # One row at a time (batch 1): that is how the server asks, once per boss decision.
    torch.onnx.export(model, torch.zeros(1, INPUTS), path, input_names=["context"], output_names=["reward"], opset_version=17, dynamo=False)
    onnx.checker.check_model(onnx.load(path))

    session = onnxruntime.InferenceSession(path, providers=["CPUExecutionProvider"])
    again = np.concatenate([session.run(None, {"context": x[i:i + 1].numpy()})[0] for i in range(ROWS)])
    error = float(np.abs(again - y.numpy()).max())
    assert error <= 1e-5, f"onnxruntime and PyTorch disagree by {error}"

    with open(os.path.join(OUT, "probe_reference.json"), "w", newline="\n") as f:
        json.dump({"inputs": INPUTS, "outputs": OUTPUTS, "x": x.flatten().tolist(), "y": y.flatten().tolist()}, f)
    print(f"probe.onnx: {os.path.getsize(path)} bytes, opset 17, {ROWS} reference rows; onnxruntime vs PyTorch max error {error:.2e}")


if __name__ == "__main__":
    main()
