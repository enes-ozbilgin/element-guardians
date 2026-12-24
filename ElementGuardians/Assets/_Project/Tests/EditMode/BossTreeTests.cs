using System.Linq;
using EG.AI;
using EG.AI.Learning;
using EG.Core;
using NUnit.Framework;

namespace EG.Tests
{
    /// T19 (SPEC-v3 §4.3, plan §3.5, AC-B7): bosses 1–4 pick with a rule tree: the counter that answers how the
    /// players fight, otherwise the phase's own attacks; the v2 fairness rules hold whatever the chooser.
    public class BossTreeTests
    {
        static readonly string[] TreeBosses = { "boss.storm_monolith", "boss.root_guardian", "boss.sun_sphinx", "boss.frost_giant" };

        [Test] public void TheFirstFourBossesUseTheTreeAndTheTitanStillLearns()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            foreach (var key in TreeBosses) Assert.AreEqual(BossPolicy.Bt, c.Bosses.Values.Single(b => b.Key == key).Policy, key);
            Assert.AreEqual(BossPolicy.Model, c.Bosses.Values.Single(b => b.Key == "boss.magma_titan").Policy, "T32: the trained model");
        }

        /// 10 000 decisions over random contexts: never the same arm three times running, never three counters running,
        /// only the current phase's attacks and the counters.
        [Test] public void TenThousandDecisionsBreakNoFairnessRule()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            var rng = new System.Random(19);
            int counters = 0;
            for (int b = 0; b < TreeBosses.Length; b++)
            {
                var def = c.Bosses.Values.Single(x => x.Key == TreeBosses[b]);
                var brain = new BossBrain(c, def, seed: b + 1);
                ushort[] last = new ushort[2]; bool[] lastCounter = new bool[2];
                for (int i = 0; i < 2500; i++)
                {
                    var phase = def.Phases[(i / 50) % def.Phases.Length].Attacks;
                    var x = new float[Telemetry.Dim];
                    for (int k = 0; k < Telemetry.Dim - 1; k++) x[k] = (float)rng.NextDouble();
                    x[Telemetry.Dim - 1] = 1f;
                    var d = brain.Decide((uint)(100 + i * 60), x, phase);
                    bool counter = c.Counters.Contains(d.Attack);
                    Assert.IsTrue(counter || phase.Contains(d.Attack), $"{def.Key} #{i}: {d.Attack} is not in the phase");
                    if (i >= 2)
                    {
                        Assert.IsFalse(d.Attack == last[0] && d.Attack == last[1], $"{def.Key} #{i}: {d.Attack} three times running");
                        Assert.IsFalse(counter && lastCounter[0] && lastCounter[1], $"{def.Key} #{i}: three counters running");
                    }
                    last[1] = last[0]; last[0] = d.Attack; lastCounter[1] = lastCounter[0]; lastCounter[0] = counter;
                    if (counter) counters++;
                }
            }
            TestContext.WriteLine($"counters {counters} of 10000");
            Assert.Greater(counters, 1000, "the counters get picked");
        }

        const ushort QuakeWave = 1021;
        static readonly ushort[] RangedCounters = { 1022, 1023, 1024 };

        static float Share(LearningSimTests.Run run, System.Func<ushort, bool> good)
        {
            var counters = run.Picks.Skip(5).Where(a => a == QuakeWave || RangedCounters.Contains(a)).ToList();
            return counters.Count == 0 ? 0f : counters.Count(good) / (float)counters.Count;
        }

        [Test] public void AMeleePairIsAnsweredWithTheQuakeWave([Values(1, 2, 3, 4, 5)] int seed)
        {
            var run = LearningSimTests.Play(seed, BossPolicy.Bt, 30, _ => LearningSimTests.Style.Melee);
            Assert.GreaterOrEqual(Share(run, a => a == QuakeWave), 0.7f, string.Join(",", run.Picks));
            CollectionAssert.AreEqual(run.Picks, LearningSimTests.Play(seed, BossPolicy.Bt, 30, _ => LearningSimTests.Style.Melee).Picks, "same seed, same picks");
        }

        [Test] public void ARangedPairIsAnsweredWithTheRangedCounters([Values(1, 2, 3, 4, 5)] int seed)
        {
            var run = LearningSimTests.Play(seed, BossPolicy.Bt, 30, _ => LearningSimTests.Style.Ranged);
            Assert.GreaterOrEqual(Share(run, a => RangedCounters.Contains(a)), 0.7f, string.Join(",", run.Picks));
        }

        /// The tree reads as SPEC-v3 §4.3 orders it.
        [Test] public void TheTreeAsksForACounterBeforeThePhasesOwnAttacks()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            var brain = new BossBrain(c, c.Bosses.Values.Single(x => x.Key == TreeBosses[0]), 1);
            var text = ((BtChooser)brain.Chooser).Tree.Describe();
            TestContext.WriteLine(text);
            var order = new[] { "Selector counter", "Sequence melee", "Sequence ranged", "Sequence far", "Sequence projectiles", "Sequence beams", "own attacks" }
                .Select(n => text.IndexOf(n)).ToArray();
            Assert.IsTrue(order.All(i => i >= 0), text);
            CollectionAssert.IsOrdered(order, text);
        }
    }
}
