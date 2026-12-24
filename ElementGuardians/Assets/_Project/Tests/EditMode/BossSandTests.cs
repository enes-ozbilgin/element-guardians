using System.Linq;
using System.Numerics;
using EG.Core;
using NUnit.Framework;
using static EG.Tests.TestContent;

namespace EG.Tests
{
    /// T40: the Sun Sphinx (SPEC-v2 §6.2, biome 3): a sweeping sun beam, a sand whirl that drags players to its centre,
    /// and a burrow under the sand during which nothing hurts it; its sandstorm (phase 2) narrows the players' sight.
    public class BossSandTests
    {
        const ushort Burrow = 1053, Whirl = 1052;

        static Content Sand()
        {
            var c = Build();
            c.Add(new BossAttackDef { Id = Burrow, Key = "sun.burrow", Telegraph = 0.8f, Active = 3.4f, Recovery = 1f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Burrow, Duration = 3f } } });
            c.Add(new BossAttackDef { Id = Whirl, Key = "sun.whirl", Telegraph = 1f, Active = 4f, Recovery = 1f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Circles, Radius = 3f, Damage = 2f, Duration = 4f, Pulse = 0.5f, Push = -1f } } });
            return c;
        }

        static CombatSim Lone()
        {
            var sim = Sim(content: Sand());
            sim.Players[1].Hp = 0; sim.Step();
            return sim;
        }

        /// Player 0 shoots ember bolts at the boss for `seconds`; returns the boss's HP lost.
        static int Shoot(CombatSim sim, float seconds)
        {
            int before = sim.Boss.Hp;
            sim.Players[0].Pos = sim.Boss.Pos + new Vector2(0, -6f);
            byte presses = 0;
            for (int t = 0; t < seconds * SimConstants.TickRate; t++)
            {
                if (t % 12 == 0) presses++;
                Hold(sim, 0, EmberBolt, sim.Boss.Pos, presses);
                sim.Players[0].Mana = 100f;
                sim.Step();
            }
            return before - sim.Boss.Hp;
        }

        [Test] public void NothingHurtsTheSphinxWhileItIsBuried()   // the task's test
        {
            var sim = Lone();
            sim.StartAttack(Burrow);
            for (int t = 0; t < Ticks.From(0.8f) + 1; t++) sim.Step();   // through the telegraph: it goes under
            Assert.IsTrue(sim.Burrowed);
            Assert.AreEqual(0, Shoot(sim, 2.5f), "bolts find nothing under the sand");
            for (int t = 0; t < SimConstants.TickRate; t++) sim.Step();
            Assert.IsFalse(sim.Burrowed, "it comes back up after 3 s");
            sim.Boss.NextAttackTick = uint.MaxValue; sim.Boss.Current = null;
            Assert.Greater(Shoot(sim, 2.5f), 0, "and can be hurt again");
            Assert.Greater(Shoot(Lone(), 2.5f), 0, "the same volley hurts it above ground");
        }

        [Test] public void APhaseChangeBringsItBackUp()
        {
            var sim = Lone();
            sim.StartAttack(Burrow);
            for (int t = 0; t < Ticks.From(0.8f) + 1; t++) sim.Step();
            Assert.IsTrue(sim.Burrowed);
            sim.Boss.Hp = sim.Boss.MaxHp / 2 - 1; sim.Step();
            Assert.IsTrue(sim.Boss.Transitioning);
            Assert.IsFalse(sim.Burrowed);
        }

        [Test] public void TheSandWhirlDragsPlayersToItsCentre()
        {
            var sim = Lone();
            sim.Players[0].Pos = new Vector2(0, -7);
            sim.StartAttack(Whirl);
            var centre = sim.Players[0].Pos;
            sim.Players[0].Pos = centre + new Vector2(2.5f, 0);   // the mark was locked where it stood; it has stepped aside
            for (int t = 0; t < Ticks.From(1f) + 1; t++) sim.Step();
            float d0 = Vector2.Distance(sim.Players[0].Pos, centre);
            for (int t = 0; t < 2 * SimConstants.TickRate; t++) sim.Step();
            float d1 = Vector2.Distance(sim.Players[0].Pos, centre);
            Assert.Less(d1, d0 - 1f, "pulled in");
            Assert.Less(sim.Players[0].Hp, sim.Players[0].MaxHp, "and ground by the sand");
        }

        [Test] public void TheSunSphinxIsTheDesertsBossAndItsStormNarrowsSight()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            var map = c.Maps.Values.Single(m => m.Key == "map.desert");
            var boss = c.BossOf(map.Boss);
            Assert.AreEqual("boss.sun_sphinx", boss.Key);
            Assert.AreEqual(BossPolicy.Bt, boss.Policy);   // T19: a rule tree (SPEC-v3 §4.3)
            Assert.AreEqual(2, boss.Phases.Length);
            Assert.AreEqual(0f, boss.Phases[0].Sight, "clear sky first");
            Assert.That(boss.Phases[1].Sight, Is.InRange(4f, 9f), "the sandstorm: the players see only a few metres round them");
            var own = boss.Phases.SelectMany(p => p.Attacks).Distinct().Where(id => !c.Counters.Contains(id)).ToList();
            var emitters = own.SelectMany(id => c.Attack(id).Emitters).ToList();
            Assert.IsTrue(emitters.Any(e => e.Pattern == PatternKind.Beam && e.RotateDegPerSec != 0f), "a sweeping sun beam");
            Assert.IsTrue(emitters.Any(e => e.Pattern == PatternKind.Circles && e.Push < 0f && e.Pulse > 0f), "a sand whirl that pulls");
            Assert.IsTrue(emitters.Any(e => e.Pattern == PatternKind.Burrow && e.Duration > 0f), "it burrows");
            var sim = new CombatSim(c, new[] { Element.Fire, Element.Water }, 7, 100, null, null, map);
            CollectionAssert.IsSupersetOf(sim.Brain.Arms, own, "its own attacks are arms of the learning brain");
        }
    }
}
