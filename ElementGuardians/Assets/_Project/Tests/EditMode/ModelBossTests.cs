using System;
using System.Collections.Generic;
using System.Linq;
using EG.AI;
using EG.AI.Learning;
using EG.Core;
using NUnit.Framework;

namespace EG.Tests
{
    /// T31 (AC-ML10, plan §3.5): the `Model` chooser takes the reward model's best allowed arm, with a seeded exploration share.
    public class ModelBossTests
    {
        /// Scores that depend on the context only, so the same input always scores the same.
        sealed class FakeModel : IRewardModel
        {
            public float[] LastContext;
            public void Predict(float[] context, float[] scores)
            {
                LastContext = context;
                int h = 17; foreach (float v in context) h = unchecked(h * 31 + v.GetHashCode());
                var rng = new Random(h);
                for (int a = 0; a < scores.Length; a++) scores[a] = (float)rng.NextDouble();
            }
        }

        const int Arms = 7;

        static List<(int arm, bool allowed, bool best)> Run(float explore, int seed, int n = 10000)
        {
            var model = new FakeModel();
            var chooser = new ModelChooser(model, Arms, explore, seed);
            var input = new Random(5);
            var picks = new List<(int, bool, bool)>();
            for (int i = 0; i < n; i++)
            {
                var x = new float[4]; for (int k = 0; k < x.Length; k++) x[k] = (float)input.NextDouble();
                var allowed = new bool[Arms]; for (int a = 0; a < Arms; a++) allowed[a] = input.Next(3) > 0;
                allowed[input.Next(Arms)] = true;
                int arm = chooser.Choose((uint)i, x, allowed, -1);
                var s = chooser.Scores;
                bool best = Enumerable.Range(0, Arms).Where(a => allowed[a]).All(a => s[a] <= s[arm]);
                picks.Add((arm, allowed[arm], best));
            }
            return picks;
        }

        [Test] public void AMaskedArmIsNeverPickedInTenThousandDecisions()
        {
            var picks = Run(explore: 0.2f, seed: 1);
            Assert.IsTrue(picks.All(p => p.allowed));
            Assert.Less(picks.Count(p => p.best), picks.Count, "exploration did pick below the best sometimes");
        }

        [Test] public void TheSameSeedAndInputGiveTheSameSequence()
        {
            CollectionAssert.AreEqual(Run(0.2f, 3).Select(p => p.arm), Run(0.2f, 3).Select(p => p.arm));
            CollectionAssert.AreNotEqual(Run(0.2f, 3).Select(p => p.arm), Run(0.2f, 4).Select(p => p.arm));
        }

        [Test] public void WithNoExplorationItAlwaysTakesTheHighestScore()
        {
            Assert.IsTrue(Run(explore: 0f, seed: 1).All(p => p.best));
        }

        /// In the brain: the model sees the final boss's feature vector and its scores go into the decision record.
        [Test] public void TheBossBrainAsksTheModelWithTheFeatures()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            var def = c.Bosses.Values.Single(b => b.Key == "boss.magma_titan");
            def.Policy = BossPolicy.Model;
            var map = new Campaign(c).Levels.First(m => m.Boss == def.Id);
            var model = new FakeModel();
            var brain = new BossBrain(c, def, 1, model);
            var sim = new CombatSim(c, new[] { Element.Fire, Element.Water }, 1, 100, brain, map: map, respawn: CampaignSim.InsideTheArena(map));
            var d = brain.Decide(sim);
            Assert.AreEqual(Features.Dim, model.LastContext.Length);
            CollectionAssert.AreEqual(d.Features, model.LastContext);
            Assert.AreEqual(brain.Arms.Length, d.Scores.Length);
            Assert.IsTrue(d.Allowed[d.Arm]);
            var s = (ModelChooser)brain.Chooser;
            Assert.AreEqual((double)s.Scores[d.Arm], d.Scores[d.Arm]);
        }

        [Test] public void AModelBossWithoutAModelIsAClearError()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            var def = c.Bosses.Values.Single(b => b.Key == "boss.magma_titan");
            def.Policy = BossPolicy.Model;
            Assert.Throws<InvalidOperationException>(() => new BossBrain(c, def, 1));
        }
    }
}
