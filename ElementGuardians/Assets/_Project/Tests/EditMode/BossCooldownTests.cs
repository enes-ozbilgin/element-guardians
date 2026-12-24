using System.Collections.Generic;
using System.Linq;
using EG.AI;
using EG.AI.Learning;
using EG.Core;
using NUnit.Framework;

namespace EG.Tests
{
    /// T101 (SPEC-v4 boss-cooldown, AC-BK1/BK2/BK4): a move that heals or shields the boss (the Root Guardian's saplings, the
    /// Sun Sphinx's burrow, and their phase versions) waits 10 s between two uses whichever method decides; the mask is never
    /// empty; the bosses without such a move decide exactly as before.
    public class BossCooldownTests
    {
        static readonly BossPolicy[] Methods = { BossPolicy.Bt, BossPolicy.Model, BossPolicy.LinUcb, BossPolicy.Random };

        /// Scores from the context alone (ModelBossTests' fake): the same input scores the same.
        sealed class FakeModel : IRewardModel
        {
            public void Predict(float[] context, float[] scores)
            {
                int h = 17; foreach (float v in context) h = unchecked(h * 31 + v.GetHashCode());
                var rng = new System.Random(h);
                for (int a = 0; a < scores.Length; a++) scores[a] = (float)rng.NextDouble();
            }
        }

        /// `n` decisions of boss `key` deciding by `policy`, over random contexts, 1.5–4.5 s apart (an attack's run and the
        /// idle gap), the phase moving on every 50.
        static List<BossDecision> Decisions(string key, BossPolicy policy, int seed, int n)
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            var def = c.Bosses.Values.Single(b => b.Key == key);
            def.Policy = policy;
            var brain = new BossBrain(c, def, seed, policy == BossPolicy.Model ? new FakeModel() : null);
            var rng = new System.Random(seed);
            var list = new List<BossDecision>();
            uint tick = 100;
            for (int i = 0; i < n; i++)
            {
                var x = new float[Telemetry.Dim];
                for (int k = 0; k < Telemetry.Dim - 1; k++) x[k] = (float)rng.NextDouble();
                x[Telemetry.Dim - 1] = 1f;
                list.Add(brain.Decide(tick, x, def.Phases[(i / 50) % def.Phases.Length].Attacks, x));
                tick += (uint)(45 + rng.Next(90));
            }
            return list;
        }

        static IEnumerable<TestCaseData> Moves()
        {
            foreach (var m in Methods)
            {
                yield return new TestCaseData("boss.root_guardian", new[] { "root.saplings", "root.grove_call" }, m);
                yield return new TestCaseData("boss.sun_sphinx", new[] { "sun.burrow", "sun.burrow_p2" }, m);
            }
        }

        /// AC-BK1 and BK2: 10 000 decisions per method (5 000 per boss): two uses of the move or its phase version are at
        /// least 10 s apart; every decision had an allowed arm and took one.
        [TestCaseSource(nameof(Moves))]
        public void AHealingOrShieldingMoveWaitsTenSeconds(string boss, string[] group, BossPolicy method)
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            var ids = group.Select(k => c.Attacks.Values.Single(a => a.Key == k).Id).ToArray();
            uint? last = null; int uses = 0; uint shortest = uint.MaxValue;
            foreach (var d in Decisions(boss, method, seed: 3, n: 5000))
            {
                Assert.IsTrue(d.Allowed.Any(a => a), $"{boss} {method} at {d.Tick}: an empty mask");
                Assert.IsTrue(d.Allowed[d.Arm], $"{boss} {method} at {d.Tick}: a masked arm taken");
                if (!ids.Contains(d.Attack)) continue;
                if (last != null) shortest = System.Math.Min(shortest, d.Tick - last.Value);
                last = d.Tick; uses++;
            }
            TestContext.WriteLine($"{boss} {method}: {uses} uses, shortest gap {shortest * SimConstants.Dt:F1} s");
            Assert.Greater(uses, 20, "the move is still used");
            Assert.GreaterOrEqual(shortest, Ticks.From(10f), "at least 10 s between two uses");
        }

        /// AC-BK4: the bosses without a cooldown decide as they did before T101 (sequences recorded from the code before T101, at c2550a0).
        [TestCase("boss.storm_monolith", 2088051106u, 1403572934u, 1564280476u, 2666906547u)]
        [TestCase("boss.frost_giant", 1134107650u, 3661417681u, 3527378798u, 992664615u)]
        [TestCase("boss.magma_titan", 3062695114u, 491007993u, 323327014u, 2517682689u)]
        public void ABossWithoutACooldownDecidesAsBefore(string boss, uint bt, uint model, uint linUcb, uint random)
        {
            var expected = new[] { bt, model, linUcb, random };
            var got = Methods.Select(m => Hash(Decisions(boss, m, seed: 7, n: 2500))).ToArray();
            TestContext.WriteLine($"{boss}: {string.Join("u, ", got)}u");
            CollectionAssert.AreEqual(expected, got);
        }

        /// The mask's last resort is a phase attack without a cooldown: the validator holds every phase to one.
        [Test] public void APhaseOfCooldownsOnlyIsRefused()
        {
            var registry = EG.Data.ContentRegistry.Load();
            Assert.IsEmpty(EG.Data.ContentValidator.Validate(registry).Where(e => e.Contains("cooldown")), "the shipped bosses");
            var copy = UnityEngine.Object.Instantiate(registry);
            copy.Boss = UnityEngine.Object.Instantiate(registry.Boss);
            var attacks = copy.Boss.Phases[0].Attacks;
            for (int i = 0; i < attacks.Count; i++)
            {
                attacks[i] = UnityEngine.Object.Instantiate(attacks[i]);
                attacks[i].Def = UnityEngine.JsonUtility.FromJson<BossAttackDef>(UnityEngine.JsonUtility.ToJson(attacks[i].Def));
                attacks[i].Def.Cooldown = 10f;
            }
            Assert.IsTrue(EG.Data.ContentValidator.Validate(copy).Any(e => e.Contains("phase 1: every attack has a cooldown")));
        }

        /// FNV-1a over each decision's attack and its mask.
        static uint Hash(List<BossDecision> ds)
        {
            uint h = 2166136261;
            void Add(int v) { h = unchecked((h ^ (uint)v) * 16777619); }
            foreach (var d in ds) { Add(d.Attack); foreach (bool a in d.Allowed) Add(a ? 1 : 0); }
            return h;
        }
    }
}
