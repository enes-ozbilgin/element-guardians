using System.Linq;
using System.Numerics;
using EG.Core;
using NUnit.Framework;
using static EG.Tests.TestContent;

namespace EG.Tests
{
    /// SPEC-v3 §5.1 (AC-E1–E3): the attacker × defender multiplier is read from Content.Affinity, in both directions,
    /// before the resist clamp. Damage is measured in the sim: the HP a target loses to one hit.
    public class AffinityMatrixTests
    {
        static readonly Element[] Four = { Element.Fire, Element.Water, Element.Earth, Element.Air };

        /// The wheel Water › Fire › Air › Earth › Water (×1.5 / ×0.67) as a 6×6 table; None and Arcane stay 1.
        static AffinityDef Wheel()
        {
            var a = new AffinityDef { Size = 6, Table = Enumerable.Repeat(1f, 36).ToArray() };
            void Strong(Element x, Element y) { a.Table[(int)x * 6 + (int)y] = 1.5f; a.Table[(int)y * 6 + (int)x] = 0.67f; }
            Strong(Element.Water, Element.Fire); Strong(Element.Fire, Element.Air); Strong(Element.Air, Element.Earth); Strong(Element.Earth, Element.Water);
            return a;
        }

        static Content With(AffinityDef a) { var c = Build(); c.Affinity = a; return c; }

        static EnemyDef Dummy(Element element) => new() { Id = 900, Key = "dummy", Element = element, MaxHp = 10000, Damage = 20f, Aggro = 0f };

        /// A player of `attacker` lands one 100-damage bolt on a still NPC of `defender`: the HP it took.
        static int PlayerHits(Content c, Element attacker, Element defender)
        {
            var sim = Sim(attacker, attacker, c);
            var e = sim.SpawnEnemy(Dummy(defender), new Vector2(-3, -10));
            sim.SpawnProjectile(Team.Players, 0, EmberBolt, attacker, new Vector2(-3, -8.5f), new Vector2(0, -1), 20f, 0.3f, 20f, 100f, 1f, 10f, 0);
            Run(sim, 10);
            return e.MaxHp - e.Hp;
        }

        /// An NPC of `attacker` hits a player of `defender` once for its 20 damage: the HP the player lost.
        static int NpcHits(Content c, Element attacker, Element defender)
        {
            var sim = Sim(defender, defender, c);
            var e = sim.SpawnEnemy(Dummy(attacker), new Vector2(-3, -10));
            var p = sim.Players[0];
            int before = p.Hp;
            Assert.IsTrue(sim.NpcHit(e, p), $"{attacker} -> {defender}: no hit");
            return before - p.Hp;
        }

        [Test] public void EachOfTheSixteenPairsHitsAnEnemyForBaseTimesTheMatrix()
        {
            var wheel = Wheel();
            int pairs = 0;
            foreach (var a in Four)
                foreach (var d in Four)
                {
                    int base_ = PlayerHits(Build(), a, d), got = PlayerHits(With(wheel), a, d);
                    Assert.AreEqual(100, base_, $"{a} -> {d}: base");
                    Assert.AreEqual(base_ * wheel.Of(a, d), got, 1f, $"{a} -> {d}");
                    pairs++;
                }
            Assert.AreEqual(16, pairs);
            Assert.AreEqual(150, PlayerHits(With(wheel), Element.Water, Element.Fire));
            Assert.AreEqual(67, PlayerHits(With(wheel), Element.Fire, Element.Water));
        }

        [Test] public void APlayerTakesDamageFromTheSameMatrix()
        {
            var wheel = Wheel();
            foreach (var a in Four)
                foreach (var d in Four)
                    Assert.AreEqual(NpcHits(Build(), a, d) * wheel.Of(a, d), NpcHits(With(wheel), a, d), 1f, $"{a} -> {d}");
            Assert.AreEqual(30, NpcHits(With(wheel), Element.Water, Element.Fire), "a Fire player takes x1.5 from a Water enemy");
        }

        [Test] public void ABossPhaseElementMultipliesOnTopOfItsResistAndTheTotalIsClamped()
        {
            int Hit(AffinityDef a, Element spell)
            {
                var c = With(a);
                c.Boss.Phases[0].Element = Element.Water;
                c.Boss.Phases[0].Resist[(int)Element.Fire] = 2f;
                c.Boss.Phases[0].Resist[(int)Element.Earth] = 2f;
                var sim = Sim(content: c);
                int before = sim.Boss.Hp;
                sim.SpawnProjectile(Team.Players, 0, EmberBolt, spell, new Vector2(0, -1), new Vector2(0, 1), 20f, 0.3f, 20f, 100f, 1f, 10f, 0);
                Run(sim, 10);
                return before - sim.Boss.Hp;
            }
            Assert.AreEqual(200, Hit(new AffinityDef(), Element.Fire), "no matrix: the resist alone");
            Assert.AreEqual(134, Hit(Wheel(), Element.Fire), "resist 2 x Fire on Water 0.67");
            Assert.AreEqual(200, Hit(Wheel(), Element.Earth), "resist 2 x Earth on Water 1.5 = 3, clamped to 2");
        }

        [Test] public void ABossHitCarriesItsPhaseElement()
        {
            int Taken(AffinityDef a)
            {
                var c = With(a);
                c.Boss.Phases[0].Element = Element.Water;
                var sim = Sim(Element.Fire, Element.Fire, c);
                sim.StartAttack(Slam);
                Run(sim, 90);
                return sim.Players.Sum(p => p.MaxHp - p.Hp);
            }
            int base_ = Taken(new AffinityDef());
            Assert.Greater(base_, 0, "the slam lands");
            Assert.AreEqual(base_ * 1.5f, Taken(Wheel()), 1f, "Water boss on Fire players");
        }

        [Test] public void AFifthElementWorksFromDataAlone()
        {
            var storm = (Element)6;
            var c = Build();
            c.Add(new ElementDef { Element = storm, Key = "storm", PrimarySpell = EmberBolt, SecondarySpell = FlameStream });
            c.Affinity = new AffinityDef { Size = 7, Table = Enumerable.Repeat(1f, 49).ToArray() };
            c.Affinity.Table[(int)Element.Fire * 7 + 6] = 1.5f;
            c.Affinity.Table[6 * 7 + (int)Element.Water] = 0.5f;
            c.Affinity.Table[6 * 7 + (int)Element.Earth] = 1.25f;

            Assert.AreEqual(150, PlayerHits(c, Element.Fire, storm), "a new column");
            Assert.AreEqual(125, PlayerHits(c, storm, Element.Earth), "a new row, from a player of it");
            Assert.AreEqual(10, NpcHits(c, storm, Element.Water), "a new row, from an enemy of it");
            Assert.AreEqual(100, PlayerHits(c, Element.Water, Element.Fire), "the old pairs keep their 1");
        }

        /// T25 (AC-E5): the damage event says how the matrix took it: Code bit 1 strong, bit 2 weak (bit 0 stays the crit).
        [Test] public void TheDamageEventMarksAStrongOrWeakHit()
        {
            byte EnemyHit(Element attacker, Element defender)
            {
                var sim = Sim(attacker, attacker, With(Wheel()));
                var e = sim.SpawnEnemy(Dummy(defender), new Vector2(-3, -10));
                sim.SpawnProjectile(Team.Players, 0, EmberBolt, attacker, new Vector2(-3, -8.5f), new Vector2(0, -1), 20f, 0.3f, 20f, 100f, 1f, 10f, 0);
                for (int i = 0; i < 10; i++)
                {
                    sim.Step();
                    foreach (var ev in sim.Events) if (ev.Type == EvType.Damage && ev.A == Actor.Enemy(e.Id)) return ev.Code;
                }
                Assert.Fail($"{attacker} -> {defender}: no damage event"); return 0;
            }
            byte PlayerHit(Element attacker, Element defender)
            {
                var sim = Sim(defender, defender, With(Wheel()));
                sim.Step();
                var e = sim.SpawnEnemy(Dummy(attacker), new Vector2(-3, -10));
                sim.NpcHit(e, sim.Players[0]);
                return sim.Events.Last(ev => ev.Type == EvType.Damage && ev.A == 0).Code;
            }
            Assert.AreEqual(Damage.Strong, EnemyHit(Element.Water, Element.Fire));
            Assert.AreEqual(Damage.Weak, EnemyHit(Element.Fire, Element.Water));
            Assert.AreEqual(0, EnemyHit(Element.Fire, Element.Earth));
            Assert.AreEqual(Damage.Strong, PlayerHit(Element.Water, Element.Fire));
            Assert.AreEqual(Damage.Weak, PlayerHit(Element.Fire, Element.Water));
            Assert.AreEqual(0, PlayerHit(Element.Water, Element.Air));
            Assert.AreEqual(1, Damage.Crit, "the crit keeps bit 0");
        }

        [Test] public void WithoutAMatrixEveryMultiplierIsOne()
        {
            Assert.AreEqual(0, new Content().Affinity.Size);
            for (int a = 0; a < 8; a++)
                for (int d = 0; d < 8; d++)
                    Assert.AreEqual(1f, new AffinityDef().Of((Element)a, (Element)d));
            Assert.AreEqual(1f, new AffinityDef { Size = 6, Table = new[] { 2f } }.Of(Element.None, Element.None), "a table of the wrong size is ignored");
        }

        [Test] public void TheMatrixIsPartOfTheContentHash()
        {
            var c = Build();
            uint before = c.ComputeHash();
            c.Affinity = Wheel();
            Assert.AreNotEqual(before, c.ComputeHash());
        }
    }
}
