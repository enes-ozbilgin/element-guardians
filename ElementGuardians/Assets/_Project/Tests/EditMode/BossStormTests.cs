using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using EG.Core;
using NUnit.Framework;
using static EG.Tests.TestContent;

namespace EG.Tests
{
    /// T35: the Storm Monolith (SPEC-v2 §6.2, biome 1): moving tornadoes, lightning marks, a wind fan, and the arena wind
    /// whose direction turns on a fixed period and drags everyone through the same collision as a push.
    public class BossStormTests
    {
        const ushort Tornado = 1031, Lightning = 1032, Gust = 1033;

        static Content Storm(float wind = 1.5f)
        {
            var c = Build();
            c.Add(new BossAttackDef { Id = Tornado, Key = "storm.tornado", Telegraph = 0.8f, Active = 4f, Recovery = 1f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Tornado, Count = 1, Speed = 3f, Radius = 1.2f, Damage = 6f, Duration = 4f } } });
            c.Add(new BossAttackDef { Id = Lightning, Key = "storm.lightning", Telegraph = 1f, Active = 0.3f, Recovery = 1f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Lightning, Count = 3, Radius = 1.5f, MinRange = 3f, Damage = 25f } } });
            c.Add(new BossAttackDef { Id = Gust, Key = "storm.gust", Telegraph = 0.8f, Active = 0.3f, Recovery = 1f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Gust, SpreadDeg = 60f, Radius = 7f, Damage = 8f, Push = 4f, Duration = 0.4f } } });
            c.Boss = new BossDef
            {
                Id = 1201, Key = "boss.test_storm", MaxHp = 1800, BodyRadius = 1.6f, FirstAttackDelay = 1000f, TransitionTime = 1f,
                WindPeriod = 4f, WindTurnDeg = 90f,
                Phases = new[]
                {
                    new BossPhaseDef { Attacks = new[] { Tornado, Lightning, Gust }, Wind = wind },
                    new BossPhaseDef { Attacks = new[] { Tornado, Lightning, Gust }, Wind = wind + 1f, AtFraction = 0.5f },
                },
            };
            return c;
        }

        static CombatSim SimOf(Content c) => new(c, new[] { Element.Fire, Element.Fire }, 7, 100);

        [Test] public void TheWindTurnsOnItsPeriodAndDragsIdlePlayers()
        {
            var sim = SimOf(Storm());
            var turns = new List<(uint tick, Vector2 dir)>();
            var start = sim.Players[0].Pos;
            Vector2 afterOneSecond = default;
            for (int t = 0; t < 9 * SimConstants.TickRate; t++)
            {
                sim.Step();
                foreach (var e in sim.Events.Where(e => e.Type == EvType.Wind)) turns.Add((e.Tick, e.V));
                if (t == SimConstants.TickRate - 1) afterOneSecond = sim.Players[0].Pos;
            }
            Assert.AreEqual(3, turns.Count, "at the start, after 4 s and after 8 s");
            Assert.AreEqual(4 * SimConstants.TickRate, (int)(turns[1].tick - turns[0].tick));
            Assert.AreEqual(4 * SimConstants.TickRate, (int)(turns[2].tick - turns[1].tick));
            for (int i = 1; i < 3; i++) Assert.AreEqual(0f, Vector2.Dot(turns[i].dir, turns[i - 1].dir), 1e-4f, "a quarter turn each time");
            var moved = afterOneSecond - start;
            Assert.AreEqual(1.5f, moved.Length(), 0.06f, "1.5 m/s of drag");
            Assert.Greater(Vector2.Dot(Vector2.Normalize(moved), turns[0].dir), 0.99f, "downwind");
        }

        [Test] public void TheWindMeetsAPillarExactlyLikeAPush()
        {
            Vector2 EndAgainstPillar(bool wind)
            {
                var c = Storm(wind ? 1.5f : 0f);
                c.Arena.Pillars = new[] { new Pillar(new Vector2(-3, -3), 1f) };
                var sim = SimOf(c);
                sim.Players[0].Pos = new Vector2(-3, -6);
                sim.Players[1].Pos = new Vector2(6, -6);
                if (!wind) sim.Displace(0, new Vector2(0, 1), 6f, 3f);   // the same direction as the first wind (0 degrees: +Y)
                for (int t = 0; t < 3 * SimConstants.TickRate; t++) sim.Step();
                return sim.Players[0].Pos;
            }
            var byWind = EndAgainstPillar(true); var byPush = EndAgainstPillar(false);
            Assert.AreEqual(1f + 0.45f, Vector2.Distance(byWind, new Vector2(-3, -3)), 1e-3f, "stopped at the pillar's surface");
            Assert.AreEqual(byPush.X, byWind.X, 1e-3f); Assert.AreEqual(byPush.Y, byWind.Y, 1e-3f);
        }

        [Test] public void PhaseTwoBlowsHarder()
        {
            var sim = SimOf(Storm());
            sim.Step();
            Assert.AreEqual(1.5f, sim.WindSpeed, 1e-5f);
            sim.Boss.Hp = (int)(sim.Boss.MaxHp * 0.49f);
            for (int t = 0; t < 2 * SimConstants.TickRate; t++) sim.Step();
            Assert.AreEqual(2, sim.Boss.Phase);
            Assert.AreEqual(2.5f, sim.WindSpeed, 1e-5f);
        }

        [Test] public void ATornadoTravelsAndHurtsWhatItCrosses()
        {
            var sim = SimOf(Storm(0f));
            sim.Players[1].Hp = 0; sim.Step();
            sim.Players[0].Pos = new Vector2(0, -6);
            sim.StartAttack(Tornado);
            int hp = sim.Players[0].Hp;
            for (int t = 0; t < Ticks.From(0.8f); t++) sim.Step();   // telegraph
            sim.Step();
            var twister = sim.Areas.Single();
            var from = twister.Center;
            for (int t = 0; t < SimConstants.TickRate; t++) sim.Step();
            Assert.AreEqual(3f, Vector2.Distance(from, twister.Center), 0.05f, "3 m/s");
            Assert.Less(twister.Center.Y, from.Y, "towards where the player stood");
            for (int t = 0; t < 2 * SimConstants.TickRate; t++) sim.Step();
            Assert.Less(sim.Players[0].Hp, hp, "it crossed the player");
        }

        [Test] public void LightningStrikesEveryMarkAndNothingElse()
        {
            int HpAfterStrike(Vector2 moveTo)
            {
                var sim = SimOf(Storm(0f));
                sim.Players[1].Hp = 0; sim.Step();
                sim.Players[0].Pos = new Vector2(0, -6);
                sim.StartAttack(Lightning);
                sim.Players[0].Pos = moveTo;   // the marks were locked when the telegraph began
                for (int t = 0; t < 2 * SimConstants.TickRate; t++) sim.Step();
                return sim.Players[0].Hp;
            }
            var marks = CombatSim.LightningPoints(Storm().Attack(Lightning).Emitters[0], new Vector2(0, -6), new Vector2(0, -6), false);
            Assert.AreEqual(3, marks.Length);
            Assert.AreEqual(new Vector2(0, -6), marks[0]);
            foreach (var m in marks.Skip(1)) Assert.AreEqual(3f, Vector2.Distance(m, marks[0]), 1e-4f);
            int full = SimOf(Storm(0f)).Players[0].MaxHp;
            Assert.Less(HpAfterStrike(marks[0]), full, "the player's own mark");
            Assert.Less(HpAfterStrike(marks[2]), full, "a mark beside it");
            Assert.AreEqual(full, HpAfterStrike(new Vector2(2.5f, -6f)), "between the marks nothing falls");
        }

        [Test] public void TheWindFanPushesOnlyInsideItsCone()
        {
            var sim = SimOf(Storm(0f));
            sim.Players[0].Pos = new Vector2(0, -3); sim.Players[1].Pos = new Vector2(0, 6);   // in front of the boss, and behind it
            sim.Players[0].RecentDamage.Enqueue((sim.Tick, 50));                               // the target
            sim.StartAttack(Gust);
            for (int t = 0; t < 2 * SimConstants.TickRate; t++) sim.Step();
            Assert.Less(sim.Players[0].Pos.Y, -3f - 3f, "blown away from the boss");
            Assert.Less(sim.Players[0].Hp, sim.Players[0].MaxHp);
            Assert.AreEqual(new Vector2(0, 6), sim.Players[1].Pos, "behind the boss: untouched");
            Assert.AreEqual(sim.Players[1].MaxHp, sim.Players[1].Hp);
        }

        [Test] public void TheStormMonolithIsTheHighlandsBossAndLearnsItsOwnArms()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            var map = c.Maps.Values.Single(m => m.Key == "map.highland");
            var boss = c.BossOf(map.Boss);
            Assert.AreEqual("boss.storm_monolith", boss.Key);
            Assert.AreEqual(BossPolicy.Bt, boss.Policy);   // T19: a rule tree (SPEC-v3 §4.3)
            Assert.AreEqual(2, boss.Phases.Length);
            Assert.Greater(boss.Phases[0].Wind, 0f); Assert.Greater(boss.Phases[1].Wind, boss.Phases[0].Wind);
            Assert.Greater(boss.WindPeriod, 0f);
            var own = boss.Phases.SelectMany(p => p.Attacks).Distinct().Where(id => !c.Counters.Contains(id)).ToList();
            CollectionAssert.IsSupersetOf(own.SelectMany(id => c.Attack(id).Emitters.Select(e => e.Pattern)).Distinct().ToList(),
                new[] { PatternKind.Tornado, PatternKind.Lightning, PatternKind.Gust });
            var sim = new CombatSim(c, new[] { Element.Fire, Element.Water }, 7, 100, null, null, map);
            Assert.AreSame(boss, sim.BossRules);
            Assert.AreEqual(boss.MaxHp, sim.Boss.MaxHp);
            CollectionAssert.IsSupersetOf(sim.Brain.Arms, own, "its own attacks are arms of the learning brain");
            CollectionAssert.IsSupersetOf(sim.Brain.Arms, c.Counters, "next to the shared counters");
            Assert.AreSame(c.Boss, new CombatSim(c, new[] { Element.Fire, Element.Water }, 7, 100).BossRules, "the arena keeps its guardian");
        }
    }
}
