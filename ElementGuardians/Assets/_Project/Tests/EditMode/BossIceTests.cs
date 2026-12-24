using System.Linq;
using System.Numerics;
using EG.Core;
using NUnit.Framework;
using static EG.Tests.TestContent;

namespace EG.Tests
{
    /// T42: the Frost Giant (SPEC-v2 §6.2, biome 4): an icicle line, a freezing field that slows, a glacier wall that
    /// shuts the way for a while, and its frozen ground: dashes carry half again as far, but turning round is slow.
    public class BossIceTests
    {
        const ushort Glacier = 1063;

        static Content Ice(float grip = 0f)
        {
            var c = Build();
            c.Add(new BossAttackDef { Id = Glacier, Key = "frost.glacier", Telegraph = 1f, Active = 0.3f, Recovery = 1f,
                Emitters = new[] { new EmitterDef { Pattern = PatternKind.Wall, Length = 6f, MinRange = 2f, Duration = 3f, Power = 60f } } });
            foreach (var ph in c.Boss.Phases) ph.Ice = grip;
            return c;
        }

        static CombatSim Lone(Content c)
        {
            var sim = Sim(content: c);
            sim.Players[1].Hp = 0; sim.Step();
            sim.Players[0].Pos = new Vector2(0, -6);
            return sim;
        }

        static void Walk(CombatSim sim, Vector2 move, float seconds, byte dashes = 0)
        {
            Baseline(sim, 0);
            for (int t = 0; t < seconds * SimConstants.TickRate; t++)
            {
                sim.SetInput(0, new InputIntent { Seq = sim.Tick + 1, ClientTick = sim.Tick, Aim = new Vector2(0, 5), Move = move, DashPresses = dashes });
                sim.Step();
            }
        }

        [Test] public void AGlacierWallBlocksMovementUntilItMelts()   // the task's test
        {
            var sim = Lone(Ice());
            sim.StartAttack(Glacier);   // locked on the player at (0,-6): the wall rises 2 m behind it, across the boss's line
            for (int t = 0; t < Ticks.From(1f) + 1; t++) sim.Step();
            var wall = sim.Walls.Single();
            Assert.AreEqual(Team.Boss, wall.Team);
            Assert.AreEqual(-8f, (wall.A.Y + wall.B.Y) * 0.5f, 1e-3f);
            Assert.AreEqual(6f, System.Math.Abs(wall.A.X - wall.B.X), 1e-3f, "across the line from the boss");

            Walk(sim, new Vector2(0, -1), 1.5f);
            Assert.Greater(sim.Players[0].Pos.Y, -8f - 0.4f, "held at the wall");
            Walk(sim, new Vector2(0, -1), 2f);   // 3 s after it rose, it is gone
            Assert.IsTrue(wall.Dead);
            Assert.Less(sim.Players[0].Pos.Y, -9f, "and the way is open");
        }

        [Test] public void ShotsBreakAGlacierWall()
        {
            var sim = Lone(Ice());
            sim.StartAttack(Glacier);
            for (int t = 0; t < Ticks.From(1f) + 1; t++) sim.Step();
            var wall = sim.Walls.Single();
            byte presses = 0;
            for (int t = 0; t < 2 * SimConstants.TickRate && !wall.Dead; t++)
            {
                if (t % 12 == 0) presses++;
                Hold(sim, 0, EmberBolt, new Vector2(0, -12), presses);
                sim.Players[0].Mana = 100f;
                sim.Step();
            }
            Assert.IsTrue(wall.Dead, "ice breaks under fire");
        }

        [Test] public void OnFrozenGroundADashCarriesHalfAgainAsFar()
        {
            float Dash(float grip)
            {
                var sim = Lone(Ice(grip));
                var from = sim.Players[0].Pos;
                Walk(sim, new Vector2(1, 0), 0.25f, dashes: 1);
                return sim.Players[0].Pos.X - from.X;
            }
            float dry = Dash(0f), ice = Dash(10f);
            Assert.AreEqual(4f, dry, 0.35f, "4 m dash + a step");
            Assert.AreEqual(6f, ice, 0.35f, "x1.5");
        }

        [Test] public void OnFrozenGroundTurningRoundIsSlow()
        {
            float StillGoingRight(float grip)
            {
                var sim = Lone(Ice(grip));
                Walk(sim, new Vector2(1, 0), 1f);
                float x = sim.Players[0].Pos.X;
                Walk(sim, new Vector2(-1, 0), 0.25f);
                return sim.Players[0].Pos.X - x;
            }
            Assert.Less(StillGoingRight(0f), -1f, "dry ground: back at once");
            Assert.Greater(StillGoingRight(10f), 0f, "ice: still sliding the old way");
        }

        [Test] public void TheFrostGiantIsTheTundrasBossOnFrozenGround()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            var map = c.Maps.Values.Single(m => m.Key == "map.tundra");
            var boss = c.BossOf(map.Boss);
            Assert.AreEqual("boss.frost_giant", boss.Key);
            Assert.AreEqual(BossPolicy.Bt, boss.Policy);   // T19: a rule tree (SPEC-v3 §4.3)
            Assert.AreEqual(2, boss.Phases.Length);
            Assert.IsTrue(boss.Phases.All(p => p.Ice > 0f), "the arena is frozen from the start");
            var own = boss.Phases.SelectMany(p => p.Attacks).Distinct().Where(id => !c.Counters.Contains(id)).ToList();
            var emitters = own.SelectMany(id => c.Attack(id).Emitters).ToList();
            Assert.IsTrue(emitters.Any(e => e.Pattern == PatternKind.Spikes), "an icicle line");
            Assert.IsTrue(emitters.Any(e => e.Pattern == PatternKind.Circles && c.Status(e.StatusId)?.Kind == StatusKind.MoveSpeedMultiplier
                                            && c.Status(e.StatusId).Magnitude < 1f), "a freezing field that slows");
            Assert.IsTrue(emitters.Any(e => e.Pattern == PatternKind.Wall && e.Length > 0f && e.Duration > 0f), "a glacier wall");
            var sim = new CombatSim(c, new[] { Element.Fire, Element.Water }, 7, 100, null, null, map);
            CollectionAssert.IsSupersetOf(sim.Brain.Arms, own, "its own attacks are arms of the learning brain");
        }
    }
}
