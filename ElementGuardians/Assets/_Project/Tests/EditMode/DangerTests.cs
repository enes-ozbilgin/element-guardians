using System.Linq;
using System.Numerics;
using EG.AI;
using EG.Core;
using NUnit.Framework;

namespace EG.Tests
{
    /// T21 (SPEC-v3 §4.3): the AI player reads every pattern the bosses use and is out of it before it lands. Each case is
    /// one real attack from the content, the ally alone in the arena test bed against that attack's boss.
    public class DangerTests
    {
        /// The ally (slot 1, Water) stands at (2, -4); its partner is down, so the boss's every attack is aimed at it.
        static (CombatSim sim, AllyBrain brain) Alone(string bossKey)
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            c.Boss = c.Bosses.Values.Single(b => b.Key == bossKey);   // like -debug-boss: the test bed fights a level's boss
            c.Boss.FirstAttackDelay = 1000f;                          // only what the test starts
            var sim = new CombatSim(c, new[] { Element.Fire, Element.Water }, 1, 100);
            sim.Players[0].Hp = 0; sim.Step();
            sim.Players[1].Pos = new Vector2(2f, -4f);
            return (sim, new AllyBrain(1));
        }

        static void Think(CombatSim sim, AllyBrain brain) { sim.SetInput(1, brain.Think(sim)); sim.Step(); }

        /// Damage the ally takes from `attack` while it plays out and for a second after everything it left is gone.
        static float Taken(CombatSim sim, AllyBrain brain, ushort attack)
        {
            sim.StartAttack(attack);
            float taken = 0f;
            for (int quiet = 0, t = 0; quiet < SimConstants.TickRate && t < 20 * SimConstants.TickRate; t++)
            {
                Think(sim, brain);
                foreach (var e in sim.Events) if (e.Type == EvType.Damage && e.A == 1 && e.Def == attack) taken += e.F1;
                bool out_ = sim.Boss.Current != null || sim.Areas.Any(z => z.Def == attack) || sim.Projectiles.Any(p => !p.Dead && p.Def == attack) || sim.Beams.Any(b => b.Def == attack);
                quiet = out_ ? 0 : quiet + 1;
            }
            return taken;
        }

        [TestCase("boss.storm_monolith", 1031, TestName = "Tornado")]
        [TestCase("boss.storm_monolith", 1034, TestName = "TornadoPhase2")]
        [TestCase("boss.storm_monolith", 1032, TestName = "Lightning")]
        [TestCase("boss.storm_monolith", 1035, TestName = "LightningPhase2")]
        [TestCase("boss.storm_monolith", 1033, TestName = "WindCone")]
        [TestCase("boss.root_guardian", 1041, TestName = "SpikeLine")]
        [TestCase("boss.root_guardian", 1044, TestName = "SpikeLinesPhase2")]
        [TestCase("boss.root_guardian", 1042, TestName = "SporeCloud")]
        [TestCase("boss.sun_sphinx", 1051, TestName = "SweepingBeam")]
        [TestCase("boss.sun_sphinx", 1052, TestName = "SandWhirl")]
        [TestCase("boss.sun_sphinx", 1053, TestName = "BurrowBurst")]
        [TestCase("boss.frost_giant", 1061, TestName = "IcicleLine")]
        [TestCase("boss.frost_giant", 1062, TestName = "FreezingField")]
        [TestCase("boss.magma_titan", 1071, TestName = "Meteors")]
        [TestCase("boss.magma_titan", 1077, TestName = "MeteorsPhase3")]
        [TestCase("boss.magma_titan", 1072, TestName = "LavaPool")]
        [TestCase("boss.storm_monolith", 1021, TestName = "QuakeWave")]
        [TestCase("boss.storm_monolith", 1022, TestName = "Vortex")]
        public void TheAllyIsOutOfItBeforeItLands(string boss, int attack)
        {
            var (sim, brain) = Alone(boss);
            Assert.AreEqual(0f, Taken(sim, brain, (ushort)attack), $"{boss} {attack}");
        }

        /// T97 (SPEC-v4 §5.1): the AI reads an NPC's swing and charge from the strike its windup announced: a spot on the
        /// strike or within the margin of it costs, one clear of that does not. A ranged NPC's windup is no ground threat
        /// (its shot is, once it flies).
        [TestCase("npc.highland_brute")]
        [TestCase("npc.highland_ram")]
        [TestCase("npc.highland_seer")]
        public void ItReadsAnNpcsStrikeFromItsWindup(string npc)
        {
            var (sim, _) = Alone("boss.storm_monolith");
            var def = sim.C.Enemies.Values.Single(d => d.Key == npc);
            if (def.Archetype == Archetype.Melee) Assert.AreEqual(1.5f, def.Lunge, "a brute lunges EnemyDef's 1.5 m");
            var e = sim.SpawnEnemy(def, new Vector2(-1f, -6f));
            sim.Players[1].Pos = new Vector2(1.5f, -6f);   // within the reach of each
            if (def.Archetype == Archetype.Ranged) sim.Players[1].Pos = new Vector2(-1f + (def.KeepMin + def.KeepMax) * 0.5f, -6f);
            for (int t = 0; t < 3 * SimConstants.TickRate && e.Npc.State != NpcState.Windup; t++) sim.Step();
            Assert.AreEqual(NpcState.Windup, e.Npc.State, "it winds up");
            var danger = new Danger();
            danger.Gather(sim);
            float margin = sim.C.Player.Radius + Danger.Margin;
            int on = 0, clear = 0;
            for (float x = -4f; x <= 10f; x += 0.25f)
                for (float y = -10f; y <= -2f; y += 0.25f)
                {
                    var p = new Vector2(x, y);
                    float depth = def.Archetype == Archetype.Ranged ? float.NegativeInfinity : e.Strike.Depth(p) + margin;
                    if (depth > 1e-3f) { on++; Assert.Greater(danger.Cost(p), 0f, $"{p}: on the strike"); }
                    else if (depth < -1e-3f) { clear++; Assert.AreEqual(0f, danger.Cost(p), $"{p}: clear of it"); }
                }
            if (def.Archetype != Archetype.Ranged) Assert.Greater(on, 50);
            Assert.Greater(clear, 500);
        }

        /// The glacier wall does no damage but shuts the way: the ally is off its line before it rises.
        /// T112 (SPEC-v4 §7.1): where a burrow's burst comes is not known until the Sphinx goes under, so nothing by where it
        /// stands is a danger through the telegraph; from the burrow's start, the band round where it comes up is, as the client draws it.
        [Test] public void ABurrowsBurstIsADangerWhereItComesUpFromTheBurrowsStart()
        {
            var (sim, _) = Alone("boss.sun_sphinx");
            var danger = new Danger();
            var stand = sim.Boss.Pos;
            sim.StartAttack(1053);
            danger.Gather(sim);
            Assert.AreEqual(0f, danger.Cost(stand + new Vector2(3f, 0f)), "through the telegraph: nothing by where it stands");
            for (int t = 0; t < 3 * SimConstants.TickRate && !sim.Burrowed; t++) sim.Step();
            Assert.IsTrue(sim.Burrowed, "it went under");
            danger.Gather(sim);
            Assert.Greater(danger.Cost(sim.Boss.Pos + new Vector2(3f, 0f)), 0f, "from the burrow's start: round where it comes up");
        }

        [Test] public void TheAllyIsOffTheGlacierWallsLineWhenItRises()
        {
            var (sim, brain) = Alone("boss.frost_giant");
            sim.StartAttack(1063);
            while (sim.Walls.Count == 0) Think(sim, brain);
            var w = sim.Walls[0];
            Assert.Greater(Geo.DistanceToSegment(w.A, w.B, sim.Players[1].Pos), w.HalfThickness + sim.C.Player.Radius);
        }

        /// The Magma Titan's last phase: the lava creeps in from the rim, and the ally keeps out of it while it fights.
        [Test] public void TheAllyKeepsInsideTheLavasEdge()
        {
            var (sim, brain) = Alone("boss.magma_titan");
            sim.Boss.Hp = (int)(sim.Boss.MaxHp * 0.3f);
            float lava = 0f;
            for (int t = 0; t < 45 * SimConstants.TickRate && sim.Players[1].Alive; t++)
            {
                Think(sim, brain);
                foreach (var e in sim.Events) if (e.Type == EvType.Damage && e.A == 1 && e.B == Actor.None && e.Def == 0) lava += e.F1;
            }
            Assert.AreEqual(3, sim.Boss.Phase, "the lava phase");
            Assert.Less(sim.SafeRadius, sim.C.Arena.Radius - 4f, "the lava has come in");
            Assert.AreEqual(0f, lava);
        }
    }
}
