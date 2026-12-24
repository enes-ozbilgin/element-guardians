using System.Linq;
using System.Numerics;
using EG.Core;
using NUnit.Framework;
using static EG.Tests.TestContent;

namespace EG.Tests
{
    /// T38: the Root Guardian (SPEC-v2 §6.2, biome 2): root spikes along a line, a lingering spore cloud, and saplings that
    /// stand still and heal the boss for as long as they live.
    public class BossRootTests
    {
        const ushort Spikes = 1041, Spores = 1042, Saplings = 1043;
        static readonly EnemyDef Sapling = new() { Id = 830, Key = "minion.test_sapling", Archetype = Archetype.Melee, MaxHp = 40, Radius = 0.45f,
            Speed = 0f, Damage = 0f, Aggro = 0f, HealBoss = 12f, Gold = 1, Xp = 5 };

        static Content Root()
        {
            var c = Build();
            c.Add(Sapling);
            c.Add(new BossAttackDef { Id = Spikes, Key = "root.spikes", Telegraph = 0.9f, Active = 0.3f, Recovery = 1f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Spikes, Count = 5, Radius = 0.8f, Damage = 20f } } });
            c.Add(new BossAttackDef { Id = Spores, Key = "root.spores", Telegraph = 1f, Active = 4f, Recovery = 1f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Circles, Radius = 2f, Damage = 5f, Duration = 4f, Pulse = 1f } } });
            c.Add(new BossAttackDef { Id = Saplings, Key = "root.saplings", Telegraph = 0.8f, Active = 0.3f, Recovery = 1f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Summon, Count = 3, EnemyIds = new[] { Sapling.Id } } } });
            c.Boss.FirstAttackDelay = 1000f;
            c.Boss.SummonCap = 6;
            return c;
        }

        static CombatSim Lone()
        {
            var sim = Sim(content: Root());
            sim.Players[1].Hp = 0; sim.Step();
            return sim;
        }

        static void Cast(CombatSim sim, ushort id)
        {
            sim.StartAttack(id);
            while (sim.Boss.Current != null) sim.Step();
            sim.Boss.NextAttackTick = uint.MaxValue;   // nothing else from the boss
        }

        [Test] public void SaplingsHealTheBossWhileTheyLiveAndStopWhenTheyDie()   // the signature
        {
            var sim = Lone();
            sim.Players[0].Pos = new Vector2(0, -6);
            Cast(sim, Saplings);
            var saplings = sim.Enemies.Where(e => e.Summoned).ToList();
            Assert.AreEqual(3, saplings.Count);
            var homes = saplings.Select(e => e.Pos).ToList();

            sim.Boss.Hp = 1500;   // above the phase 2 threshold (a transition sends summons away)
            for (int t = 0; t < 2 * SimConstants.TickRate; t++) sim.Step();
            Assert.AreEqual(1500 + 2 * 3 * 12, sim.Boss.Hp, "12 HP a second from each living sapling");
            CollectionAssert.AreEqual(homes, saplings.Select(e => e.Pos), "rooted: they never move");
            Assert.AreEqual(sim.Players[0].MaxHp, sim.Players[0].Hp, "and never attack");

            saplings[0].Hp = 0; sim.Step();
            int hp = sim.Boss.Hp;
            for (int t = 0; t < 2 * SimConstants.TickRate; t++) sim.Step();
            Assert.AreEqual(hp + 2 * 2 * 12, sim.Boss.Hp, "one fewer sapling, less healing");

            foreach (var s in saplings) s.Hp = 0;
            sim.Step();
            hp = sim.Boss.Hp;
            for (int t = 0; t < 3 * SimConstants.TickRate; t++) sim.Step();
            Assert.AreEqual(hp, sim.Boss.Hp, "all dead: the healing stops");
        }

        [Test] public void HealingStopsAtFullHealth()
        {
            var sim = Lone();
            Cast(sim, Saplings);
            sim.Boss.Hp = sim.Boss.MaxHp - 5;
            for (int t = 0; t < 3 * SimConstants.TickRate; t++) sim.Step();
            Assert.AreEqual(sim.Boss.MaxHp, sim.Boss.Hp);
        }

        [Test] public void RootSpikesEruptAlongTheLineToTheTarget()
        {
            int HpAfter(Vector2 standAt)
            {
                var sim = Lone();
                sim.Players[0].Pos = new Vector2(0, -8);
                sim.StartAttack(Spikes);
                sim.Players[0].Pos = standAt;   // the line was locked when the telegraph began
                for (int t = 0; t < 2 * SimConstants.TickRate; t++) sim.Step();
                return sim.Players[0].Hp;
            }
            var c = Root();
            var points = CombatSim.SpikePoints(c.Attack(Spikes).Emitters[0], c.Arena.BossPosition, c.Boss.BodyRadius, new Vector2(0, -8));
            Assert.AreEqual(5, points.Length);
            foreach (var p in points) Assert.AreEqual(0f, p.X - c.Arena.BossPosition.X, 1e-4f, "on the line to the target");
            Assert.Less(points[0].Y, c.Arena.BossPosition.Y - c.Boss.BodyRadius + 1e-4f, "starting at the boss's edge");
            int full = Lone().Players[0].MaxHp;
            Assert.Less(HpAfter(points[2]), full, "on the line");
            Assert.Less(HpAfter(points[4]), full, "at its far end");
            Assert.AreEqual(full, HpAfter(points[2] + new Vector2(2.5f, 0)), "beside the line nothing erupts");
        }

        [Test] public void TheSporeCloudBitesEverySecondItLingers()
        {
            var sim = Lone();
            sim.Players[0].Pos = new Vector2(0, -7);
            sim.StartAttack(Spores);
            int hits = 0;
            for (int t = 0; t < 6 * SimConstants.TickRate; t++)
            {
                sim.Step();
                hits += sim.Events.Count(e => e.Type == EvType.Damage && e.A == 0 && e.Def == Spores);
            }
            Assert.AreEqual(4, hits, "a bite a second for its 4 s");
        }

        [Test] public void TheRootGuardianIsTheForestsBossAndLearnsItsOwnArms()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            var map = c.Maps.Values.Single(m => m.Key == "map.forest");
            var boss = c.BossOf(map.Boss);
            Assert.AreEqual("boss.root_guardian", boss.Key);
            Assert.AreEqual(BossPolicy.Bt, boss.Policy);   // T19: a rule tree (SPEC-v3 §4.3)
            Assert.GreaterOrEqual(boss.Phases.Length, 2);
            var own = boss.Phases.SelectMany(p => p.Attacks).Distinct().Where(id => !c.Counters.Contains(id)).ToList();
            var emitters = own.SelectMany(id => c.Attack(id).Emitters).ToList();
            Assert.IsTrue(emitters.Any(e => e.Pattern == PatternKind.Spikes), "root spikes");
            Assert.IsTrue(emitters.Any(e => e.Pattern == PatternKind.Circles && e.Pulse > 0f), "a lingering spore cloud");
            var called = emitters.Where(e => e.Pattern == PatternKind.Summon).SelectMany(e => e.EnemyIds).Distinct().Select(c.Enemy).ToList();
            Assert.IsTrue(called.Any(e => e.HealBoss > 0f && e.Speed == 0f), "its saplings");
            Assert.IsTrue(called.Any(e => e.Key.StartsWith("npc.forest_")), "and the forest's own NPCs (SPEC-v2 §13.2)");
            Assert.Greater(boss.SummonCap, 0);
            var sim = new CombatSim(c, new[] { Element.Fire, Element.Water }, 7, 100, null, null, map);
            CollectionAssert.IsSupersetOf(sim.Brain.Arms, own, "its own attacks are arms of the learning brain");
        }
    }
}
