using System;
using System.Collections.Generic;
using System.Diagnostics;
using EG.AI.Learning;
using Unity.InferenceEngine;
using UnityEngine;

namespace EG.ML
{
    /// A trained model, run by Unity's Inference Engine (SPEC-v3 §6): a context goes in, one predicted reward per
    /// attack comes out. Always on the CPU backend (Burst): the server runs with -nographics and has no GPU device.
    /// The final boss's model (T32) comes with a model card; ForArms only opens it if the card, the network and the
    /// code agree on the feature version, the sizes and the arms (AC-ML8).
    public sealed class InferenceRewardModel : IRewardModel, IDisposable
    {
        /// The model Tools/ml/export_probe.py writes, and PyTorch's answers for it (Resources paths).
        public const string Probe = "ML/probe", ProbeReference = "ML/probe_reference";
        /// What Tools/ml/train.py writes: the final boss's network, its card and its weights (Resources paths).
        public const string Policy = "ML/boss_policy", Card = "ML/model_card", WeightsFile = "ML/weights";

        public int Inputs { get; }
        public int Outputs { get; }
        /// How long each IRewardModel answer took, in µs, oldest first (the server's perf line takes and clears them).
        public List<float> TimingsUs { get; } = new();

        readonly Worker _worker;
        readonly Tensor<float> _input;

        public InferenceRewardModel(ModelAsset asset)
        {
            var model = ModelLoader.Load(asset);
            var shape = model.inputs[0].shape;   // one row at a time: (1, inputs)
            if (model.inputs.Count != 1 || !shape.IsStatic() || shape.rank != 2 || shape.Get(0) != 1)
                throw new ArgumentException($"The model has to take one input of shape (1, n); this one takes {model.inputs.Count} input(s), the first of shape {shape}.");
            Inputs = shape.Get(1);
            _worker = new Worker(model, BackendType.CPU);
            _input = new Tensor<float>(new TensorShape(1, Inputs), new float[Inputs]);
            Outputs = Predict(new float[Inputs]).Length;   // the first run also pays for whatever is set up once
        }

        public static InferenceRewardModel Load(string resource)
        {
            var asset = Resources.Load<ModelAsset>(resource);
            if (asset == null) throw new ArgumentException($"No model at Resources/{resource}.");
            return new InferenceRewardModel(asset);
        }

        /// The model's answer for one context. Blocking: on the CPU backend the answer is there when this returns.
        public float[] Predict(float[] context)
        {
            if (context.Length != Inputs) throw new ArgumentException($"The model takes {Inputs} values, not {context.Length}.");
            _input.Upload(context);
            _worker.Schedule(_input);
            return ((Tensor<float>)_worker.PeekOutput()).DownloadToArray();
        }

        /// IRewardModel: one predicted reward per arm for the boss's Features vector, timed.
        public void Predict(float[] context, float[] scores)
        {
            long start = Stopwatch.GetTimestamp();
            var y = Predict(context);
            TimingsUs.Add((Stopwatch.GetTimestamp() - start) * 1e6f / Stopwatch.Frequency);
            if (y.Length != scores.Length) throw new ArgumentException($"The model answers for {y.Length} arms, the boss has {scores.Length}.");
            Array.Copy(y, scores, y.Length);
        }

        public void Dispose() { _input.Dispose(); _worker.Dispose(); }

        // ---------- the final boss's model (T32) ----------

        /// Every way the card, the network (`inputs` -> `outputs`) and the code (Features, the boss's `arms` in brain
        /// order) disagree; empty when they fit.
        public static List<string> Mismatches(ModelCard card, int inputs, int outputs, ushort[] arms)
        {
            var bad = new List<string>();
            if (card.featureVersion != Features.Version) bad.Add($"feature version: card {card.featureVersion}, code {Features.Version}");
            if (card.inputDim != Features.Dim || inputs != Features.Dim) bad.Add($"input size: card {card.inputDim}, network {inputs}, code {Features.Dim}");
            if (card.outputDim != arms.Length || outputs != arms.Length) bad.Add($"output size: card {card.outputDim}, network {outputs}, boss arms {arms.Length}");
            int n = card.arms?.Length ?? 0;
            for (int a = 0; a < Math.Max(n, arms.Length); a++)
            {
                int carded = a < n ? card.arms[a].id : -1, coded = a < arms.Length ? arms[a] : -1;
                if (carded != coded) { bad.Add($"arm {a}: card {carded} ({(a < n ? card.arms[a].key : "none")}), code {coded}"); break; }
            }
            return bad;
        }

        /// The trained model for a boss with these arms; `card` defaults to the one shipped next to it. A model that does
        /// not fit is disposed and refused with every mismatch in the message.
        public static InferenceRewardModel ForArms(ushort[] arms, ModelCard card = null)
        {
            if (card == null)
            {
                var text = Resources.Load<TextAsset>(Card);
                if (text == null) throw new InvalidOperationException($"No model card at Resources/{Card}: run Tools/ml/pipeline.py.");
                card = ModelCard.Parse(text.text);
            }
            var model = Load(Policy);
            var bad = Mismatches(card, model.Inputs, model.Outputs, arms);
            if (bad.Count == 0) return model;
            model.Dispose();
            throw new InvalidOperationException($"The boss model does not fit this build ({string.Join("; ", bad)}). Retrain it: python Tools/ml/pipeline.py --seed 1");
        }

        // ---------- the probe (T27): does the road PyTorch → ONNX → this process hold? ----------

        /// What Tools/ml/export_probe.py wrote next to the probe: `x` holds rows of `inputs` values, `y` PyTorch's answers.
        [Serializable] sealed class Reference { public int inputs, outputs; public float[] x, y; }

        public struct Report { public int Count, Rows; public float MaxError, P50Ms, P95Ms; }

        /// Runs the probe model `count` times over its reference rows: the largest difference from PyTorch's answers
        /// and how long one answer takes.
        public static Report SelfTest(int count)
        {
            var reference = JsonUtility.FromJson<Reference>(Resources.Load<TextAsset>(ProbeReference).text);
            using var model = Load(Probe);
            if (model.Inputs != reference.inputs || model.Outputs != reference.outputs)
                throw new InvalidOperationException($"The probe is {model.Inputs} -> {model.Outputs}, its reference {reference.inputs} -> {reference.outputs}: export both again.");
            int rows = reference.x.Length / reference.inputs;
            var x = new float[reference.inputs];
            var ms = new float[count];
            float worst = 0f;
            var clock = new Stopwatch();
            for (int i = 0; i < count; i++)
            {
                int row = i % rows;
                Array.Copy(reference.x, row * reference.inputs, x, 0, x.Length);
                clock.Restart();
                var y = model.Predict(x);
                ms[i] = (float)clock.Elapsed.TotalMilliseconds;
                for (int k = 0; k < y.Length; k++) worst = Math.Max(worst, Math.Abs(y[k] - reference.y[row * reference.outputs + k]));
            }
            Array.Sort(ms);
            return new Report { Count = count, Rows = Math.Min(rows, count), MaxError = worst, P50Ms = ms[count / 2], P95Ms = ms[(int)(count * 0.95f)] };
        }
    }
}
