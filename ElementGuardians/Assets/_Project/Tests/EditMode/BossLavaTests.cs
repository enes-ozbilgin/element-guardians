using System.Linq;
using System.Numerics;
using EG.Core;
using NUnit.Framework;
using static EG.Tests.TestContent;

namespace EG.Tests
{
    /// T44: the Magma Titan (SPEC-v2 §6.2, biome 5, the last): meteor rain, lava pools, blast rings, three phases; in the
    /// third the lava creeps in from the arena's rim, and whoever stands in it burns.
    public class BossLavaTests
    {
        internal static Content Magma()
        {
            var c = Build();
            c.Boss = new BossDef
            {
                MaxHp = 1800, BodyRadius = 1.6f, FirstAttackDelay = 1000f, TransitionTime = 1f,
                Phases = new[]
                {
                    new BossPhaseDef { Attacks = new[] { Volley } },
                    new BossPhaseDef { Attacks = new[] { Volley }, AtFraction = 0.66f },
                    new BossPhaseDef { Attacks = new[] { Volley }, AtFraction = 0.33f, LavaSpeed = 1f, LavaMin = 5f, LavaDamage = 10f },
                },
            };
            return c;
        }

        /// Steps without the boss attacking, so only the lava can hurt anyone.
        internal static void Quiet(CombatSim sim, float seconds)
        {
            for (int t = 0; t < seconds * SimConstants.TickRate; t++) { sim.Boss.NextAttackTick = uint.MaxValue; sim.Step(); }
        }

        static CombatSim InPhase(int phase)
        {
            var sim = Sim(content: Magma());
            for (int p = 2; p <= phase; p++)
            {
                sim.Boss.Hp = (int)(sim.Boss.MaxHp * sim.BossRules.Phases[p - 1].AtFraction) - 1;
                Quiet(sim, 1.2f);   // the transition
                Assert.AreEqual(p, sim.Boss.Phase);
            }
            return sim;
        }

        [Test] public void InPhaseThreeTheLavaClosesInAndBurnsWhoeverIsOutside()   // the task's test
        {
            var sim = InPhase(3);
            float r0 = sim.SafeRadius;
            Assert.AreEqual(11f - 0.2f, r0, 0.05f, "it starts at the rim (the phase began 0.2 s ago)");
            sim.Players[0].Pos = new Vector2(0, -8.5f);   // near the rim: the lava reaches it within 3 s
            sim.Players[1].Pos = new Vector2(0, -3f);     // well inside
            int out0 = sim.Players[0].Hp, in0 = sim.Players[1].Hp;
            Quiet(sim, 2f);
            Assert.AreEqual(r0 - 2f, sim.SafeRadius, 0.1f, "1 m/s");
            Quiet(sim, 2f);
            Assert.Less(sim.Players[0].Hp, out0, "the lava burns whoever stands in it");
            Assert.AreEqual(in0, sim.Players[1].Hp, "the ground inside is safe");
            Quiet(sim, 6f);
            Assert.AreEqual(5f, sim.SafeRadius, 1e-4f, "it stops at its minimum");
        }

        [Test] public void NoLavaBeforePhaseThree()
        {
            foreach (int phase in new[] { 1, 2 })
            {
                var sim = InPhase(phase);
                sim.Players[0].Pos = new Vector2(0, -10f);
                int hp = sim.Players[0].Hp;
                Quiet(sim, 4f);
                Assert.AreEqual(11f, sim.SafeRadius, 0.1f);
                Assert.AreEqual(hp, sim.Players[0].Hp);
            }
        }

        [Test] public void TheMagmaTitanIsTheVolcanosBossInThreePhases()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            var map = c.Maps.Values.Single(m => m.Key == "map.volcano");
            var boss = c.BossOf(map.Boss);
            Assert.AreEqual("boss.magma_titan", boss.Key);
            Assert.AreEqual(BossPolicy.Model, boss.Policy);
            Assert.AreEqual(3, boss.Phases.Length);
            Assert.IsTrue(boss.Phases.Take(2).All(p => p.LavaSpeed == 0f), "the lava waits for the last phase");
            Assert.Greater(boss.Phases[2].LavaSpeed, 0f); Assert.Greater(boss.Phases[2].LavaDamage, 0f);
            Assert.That(boss.Phases[2].LavaMin, Is.InRange(4f, 8f), "room left to fight in");
            var own = boss.Phases.SelectMany(p => p.Attacks).Distinct().Where(id => !c.Counters.Contains(id)).ToList();
            var emitters = own.SelectMany(id => c.Attack(id).Emitters).ToList();
            Assert.IsTrue(emitters.Any(e => e.Pattern == PatternKind.Lightning && e.Count > 1), "a meteor rain");
            Assert.IsTrue(emitters.Any(e => e.Pattern == PatternKind.Circles && e.Pulse > 0f && e.Duration >= 4f), "lava pools that linger");
            Assert.IsTrue(emitters.Any(e => e.Pattern == PatternKind.ExpandingRing), "blast rings");
            var sim = new CombatSim(c, new[] { Element.Fire, Element.Water }, 7, 100, null, null, map);
            CollectionAssert.IsSupersetOf(sim.Brain.Arms, own, "its own attacks are arms of the learning brain");
        }
    }
}
