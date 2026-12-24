using System;
using EG.ML;
using NUnit.Framework;

namespace EG.Tests
{
    /// T27 (SPEC-v3 §6, the precondition of AC-ML7): the model Tools/ml/export_probe.py wrote runs in Unity's
    /// Inference Engine and gives the numbers PyTorch gave. The same check runs in a headless server (-ml-selftest).
    public class MlProbeTests
    {
        [Test] public void TheProbeModelGivesPyTorchsNumbers()
        {
            var report = InferenceRewardModel.SelfTest(100);
            Assert.AreEqual(100, report.Count);
            Assert.AreEqual(16, report.Rows, "every reference row was asked");
            Assert.LessOrEqual(report.MaxError, 1e-4f);
            Assert.Greater(report.P95Ms, 0f);
        }

        [Test] public void AModelAnswersWithOneValuePerOutput()
        {
            using var model = InferenceRewardModel.Load(InferenceRewardModel.Probe);
            Assert.AreEqual((8, 6), (model.Inputs, model.Outputs));
            Assert.AreEqual(6, model.Predict(new float[8]).Length);
        }

        [Test] public void TheSameContextGetsTheSameAnswerEveryTime()
        {
            using var model = InferenceRewardModel.Load(InferenceRewardModel.Probe);
            var x = new[] { 0.1f, -0.2f, 0.3f, -0.4f, 0.5f, -0.6f, 0.7f, -0.8f };
            var first = model.Predict(x);
            model.Predict(new float[8]);
            CollectionAssert.AreEqual(first, model.Predict(x), "nothing of the call before is left in the model");
        }

        [Test] public void AContextOfTheWrongSizeIsRefused()
        {
            using var model = InferenceRewardModel.Load(InferenceRewardModel.Probe);
            Assert.Throws<ArgumentException>(() => model.Predict(new float[7]));
        }
    }
}
