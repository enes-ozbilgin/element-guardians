using System;
using System.Linq;
using EG.AI;
using EG.AI.Learning;
using EG.Core;
using EG.ML;
using NUnit.Framework;
using UnityEngine;

namespace EG.Tests
{
    /// T32 (AC-ML8, AC-ML9): the trained model only runs where it fits the code (feature version, sizes, arms), and the
    /// Inference Engine gives the numbers its own weights give.
    public class FeatureContractTests
    {
        static (Content c, BossDef boss, ushort[] arms) Magma()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            var boss = c.Bosses.Values.Single(b => b.Key == "boss.magma_titan");
            return (c, boss, BossBrain.ArmsOf(c, boss).arms);
        }

        static ModelCard Card() => ModelCard.Parse(Resources.Load<TextAsset>(InferenceRewardModel.Card).text);

        [Test] public void TheShippedModelFitsTheCode()
        {
            var (_, _, arms) = Magma();
            var card = Card();
            Assert.AreEqual((Features.Version, Features.Dim, arms.Length), (card.featureVersion, card.inputDim, card.outputDim));
            using var model = InferenceRewardModel.ForArms(arms);
            Assert.AreEqual((Features.Dim, arms.Length), (model.Inputs, model.Outputs));
            CollectionAssert.IsEmpty(InferenceRewardModel.Mismatches(card, model.Inputs, model.Outputs, arms));
        }

        [TestCase("featureVersion", "feature version")]
        [TestCase("inputDim", "input")]
        [TestCase("outputDim", "output")]
        [TestCase("arms", "arm")]
        public void AMismatchedCardStopsTheLoad(string field, string named)
        {
            var (_, _, arms) = Magma();
            var card = Card();
            switch (field)
            {
                case "featureVersion": card.featureVersion++; break;
                case "inputDim": card.inputDim--; break;
                case "outputDim": card.outputDim++; break;
                default: (card.arms[0], card.arms[1]) = (card.arms[1], card.arms[0]); break;
            }
            var e = Assert.Throws<InvalidOperationException>(() => InferenceRewardModel.ForArms(arms, card).Dispose());
            StringAssert.Contains(named, e.Message);
        }

        [Test] public void ABossWhoseArmsChangedIsRefused()
        {
            var (_, _, arms) = Magma();
            Assert.Throws<InvalidOperationException>(() => InferenceRewardModel.ForArms(arms.Take(arms.Length - 1).ToArray()).Dispose(), "one arm fewer");
            var swapped = (ushort[])arms.Clone(); (swapped[0], swapped[1]) = (swapped[1], swapped[0]);
            Assert.Throws<InvalidOperationException>(() => InferenceRewardModel.ForArms(swapped).Dispose(), "same arms, another order");
        }

        [Serializable] sealed class Layer { public int inputs, outputs; public float[] w, b; }
        [Serializable] sealed class Weights { public string activation; public Layer[] layers; }

        /// AC-ML9: weights.json run by hand in C# and the .onnx run by the Inference Engine agree to 1e-4.
        [Test] public void TheModelGivesWhatItsWeightsGive()
        {
            var (_, _, arms) = Magma();
            var weights = JsonUtility.FromJson<Weights>(Resources.Load<TextAsset>(InferenceRewardModel.WeightsFile).text);
            Assert.AreEqual("relu", weights.activation);
            using var model = InferenceRewardModel.ForArms(arms);
            var rng = new System.Random(32);
            var scores = new float[arms.Length];
            float worst = 0f;
            for (int row = 0; row < 64; row++)
            {
                var x = new float[Features.Dim];
                for (int i = 0; i < x.Length; i++) x[i] = (float)rng.NextDouble();
                model.Predict(x, scores);
                var y = x;
                for (int l = 0; l < weights.layers.Length; l++)
                {
                    var L = weights.layers[l];
                    var next = new float[L.outputs];
                    for (int o = 0; o < L.outputs; o++)
                    {
                        double s = L.b[o];
                        for (int i = 0; i < L.inputs; i++) s += L.w[o * L.inputs + i] * y[i];
                        next[o] = l < weights.layers.Length - 1 ? Math.Max(0f, (float)s) : (float)s;
                    }
                    y = next;
                }
                for (int a = 0; a < arms.Length; a++) worst = Math.Max(worst, Math.Abs(y[a] - scores[a]));
            }
            TestContext.WriteLine($"max difference {worst:E2}");
            Assert.LessOrEqual(worst, 1e-4f);
            Assert.Greater(model.TimingsUs.Count, 0, "every answer is timed");
        }

        /// The final boss decides by the model from its data; in a fight its picks are allowed and scored by the model.
        [Test] public void TheMagmaTitanDecidesByTheModel()
        {
            var (c, boss, arms) = Magma();
            Assert.AreEqual(BossPolicy.Model, boss.Policy);
            using var model = InferenceRewardModel.ForArms(arms);
            var brain = new BossBrain(c, boss, 1, model);
            var map = new Campaign(c).Levels.First(m => m.Boss == boss.Id);
            var sim = new CombatSim(c, new[] { Element.Fire, Element.Water }, 1, 100, brain, map: map, respawn: CampaignSim.InsideTheArena(map));
            for (int i = 0; i < 3; i++)
            {
                var d = brain.Decide(sim);
                Assert.IsTrue(d.Allowed[d.Arm]);
                Assert.AreEqual(arms.Length, d.Scores.Length);
                Assert.IsTrue(d.Scores.All(s => !double.IsNaN(s)));
            }
        }
    }
}
